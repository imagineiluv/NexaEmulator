using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Configuration;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaOps.Common;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>진행·통신 기록 파일: 설정(logs 절), 줄 모양, 날짜 파일, 오래된 파일 지우기.</summary>
    public class LogFileTests
    {
        private static string NewFolder() => Path.Combine(Path.GetTempPath(), "nexa-emu-" + Guid.NewGuid().ToString("N"));

        /// <summary>기록기가 연 채로 읽는다(쓰기 공유).</summary>
        private static string ReadShared(string path)
        {
            if (!File.Exists(path)) return string.Empty;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        [Fact]
        public void Logs_section_is_optional_and_resolves_against_the_settings_folder()
        {
            var plain = EmulatorSettings.Parse("devices: []\n");
            Assert.Null(plain.Logs);
            Assert.Equal(LogSettings.DefaultFolder, plain.LogFolder());

            var settings = EmulatorSettings.Parse("logs:\n  folder: out/logs\n  keepDays: 3\ndevices: []\n");
            settings.BaseDirectory = @"C:\emu";
            Assert.Equal(@"C:\emu\out\logs", settings.LogFolder());
            Assert.Equal(3, settings.Logs!.KeepDays);
            Assert.True(settings.Logs.Enabled);

            var back = EmulatorSettings.Parse(settings.ToYaml());
            Assert.Equal("out/logs", back.Logs!.Folder);
            Assert.Equal(3, back.Logs.KeepDays);
            Assert.False(back.Logs.Reads);

            var reads = EmulatorSettings.Parse("logs:\n  reads: true\ndevices: []\n");
            Assert.True(reads.Logs!.Reads);
            Assert.True(EmulatorSettings.Parse(reads.ToYaml()).Logs!.Reads);

            var ex = Assert.Throws<InvalidDataException>(() => EmulatorSettings.Parse("logs:\n  keepDays: -1\n"));
            Assert.Contains("keepDays", ex.Message);
            Assert.Null(EmulatorLogFiles.Open(EmulatorSettings.Parse("logs:\n  enabled: false\n")));
        }

        [Fact]
        public async Task Writes_connections_and_runs_go_to_dated_files()
        {
            var folder = NewFolder();
            try
            {
                var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
                using (var logs = new EmulatorLogFiles(folder))
                {
                    await using (var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, catalog))
                    {
                        logs.Watch(device, null);
                        await device.StartAsync();
                        using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
                        await client.ReadWordsAsync(McTestClient.W, 0x1000, 1); // 읽기는 기본으로 남기지 않는다
                        await client.WriteWordsAsync(McTestClient.D, 2000, 0x1234, 0xABCD);

                        var comm = logs.PathFor(EmulatorLogFiles.CommPrefix, DateTime.Now.Date);
                        await TestSupport.EventuallyAsync(() => ReadShared(comm).Contains("D2000"), "쓰기 줄이 파일에 남는다");
                        var text = ReadShared(comm);
                        Assert.StartsWith("시각\t장치\t구분", text);
                        Assert.Contains("\tEQ01_PLC\t연결\t", text);
                        Assert.Contains("\tEQ01_PLC\t쓰기\tD2000\t×2\t", text);
                        Assert.Contains("\t1234 ABCD", text);
                        Assert.Contains("\tLOT_START_REQ\t", text);
                        Assert.DoesNotContain("\t읽기\t", text);
                    }

                    logs.Note("EQ01_PLC", "통신 이상을 켰다:\t탭\n줄바꿈");
                    logs.AddRun(new RunEvent(7, "EQ01_PLC", "wf", "LOT 시작", RunEventKind.RunFinished, null, "Succeeded", "끝", DateTimeOffset.Now));
                }

                var commText = File.ReadAllText(Path.Combine(folder, "comm-" + DateTime.Now.ToString("yyyyMMdd") + ".log"));
                Assert.Contains("\tEQ01_PLC\t끊김\t", commText);
                Assert.Contains("\t알림\t-\t-\t-\t통신 이상을 켰다: 탭 줄바꿈", commText);

                var runLines = File.ReadAllLines(Path.Combine(folder, "run-" + DateTime.Now.ToString("yyyyMMdd") + ".log"));
                // 다른 테스트가 동시에 남긴 경고가 섞일 수 있어 줄 수는 보지 않는다.
                Assert.StartsWith("시각\t장치\t워크플로우", runLines[0]);
                Assert.Contains(runLines, l => l.EndsWith("\tEQ01_PLC\tLOT 시작\t#7\t실행 끝\t-\tSucceeded\t끝", StringComparison.Ordinal));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Client_reads_go_to_the_comm_file_when_asked()
        {
            var folder = NewFolder();
            try
            {
                var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
                using var logs = new EmulatorLogFiles(folder, reads: true);
                await using var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, catalog);
                logs.Watch(device, null);
                await device.StartAsync();
                device.Memory.WriteWords(NexaLogic.Plc.Simulator.McDevice.W, 0x1000, new ushort[] { 0x0003, 0x0005 });
                using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
                await client.ReadWordsAsync(McTestClient.W, 0x1000, 2);

                var comm = logs.PathFor(EmulatorLogFiles.CommPrefix, DateTime.Now.Date);
                await TestSupport.EventuallyAsync(() => ReadShared(comm).Contains("\t읽기\t"), "읽기 줄이 파일에 남는다");
                Assert.Contains("\tEQ01_PLC\t읽기\tW1000\t×2\tEQ_STATUS\t0003 0005", ReadShared(comm));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void Swallowed_errors_go_to_the_run_file_and_reopening_appends()
        {
            var folder = NewFolder();
            try
            {
                using (new EmulatorLogFiles(folder))
                {
                    AppLog.Warning("테스트 처리기", "한 번");
                }

                using (var logs = new EmulatorLogFiles(folder))
                {
                    logs.AddRun(new RunEvent(1, "EQ01_PLC", "wf", "두 번째", RunEventKind.Notice, null, null, "다시 열었다", DateTimeOffset.Now));
                }

                var lines = File.ReadAllLines(Path.Combine(folder, "run-" + DateTime.Now.ToString("yyyyMMdd") + ".log"));
                // 다시 열면 머리줄 없이 이어 쓴다. 다른 테스트의 경고가 섞일 수 있어 순서만 본다.
                Assert.Single(lines, l => l.StartsWith("시각\t", StringComparison.Ordinal));
                var first = Array.FindIndex(lines, l => l.Contains("\t에뮬레이터\t테스트 처리기\t-\t오류\t-\t-\t한 번"));
                var second = Array.FindIndex(lines, l => l.Contains("다시 열었다"));
                Assert.True(first > 0 && second > first, "경고 줄 " + first + ", 다시 연 뒤 줄 " + second);
                // 열 때마다 어느 빌드가 남긴 기록인지 적는다.
                Assert.Equal(2, lines.Count(l => l.Contains("\t에뮬레이터\t기록 파일\t-\t알림\t-\t-\t열었다: " + EmulatorProduct.Line)));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Dispose_that_times_out_leaves_the_queue_to_the_writer_and_counts_what_is_left()
        {
            var folder = NewFolder();
            using var gate = new ManualResetEventSlim();
            try
            {
                var logs = new EmulatorLogFiles(folder) { DisposeWait = TimeSpan.FromMilliseconds(100) };
                // 기록 스레드가 첫 줄을 만들다 멈춘 사이에 닫는다.
                logs.Defer(EmulatorLogFiles.CommPrefix, DateTimeOffset.Now, () =>
                {
                    gate.Wait(TimeSpan.FromSeconds(10));
                    return new[] { "EQ01_PLC", "알림", null, null, null, "막힌 줄" };
                });
                logs.Note("EQ01_PLC", "뒤에 남은 줄");
                logs.Dispose();
                Assert.Equal(1, logs.Unwritten);
                logs.Note("EQ01_PLC", "닫은 뒤 줄");

                // 큐를 닫지 않았으니 기록 스레드는 예외 없이 남은 줄을 쓰고 끝난다.
                gate.Set();
                var comm = logs.PathFor(EmulatorLogFiles.CommPrefix, DateTime.Now.Date);
                var text = string.Empty;
                for (var i = 0; i < 100 && !text.Contains("뒤에 남은 줄"); i++)
                {
                    await Task.Delay(50);
                    text = ReadShared(comm);
                }

                Assert.Contains("막힌 줄", text);
                Assert.Contains("뒤에 남은 줄", text);
                Assert.DoesNotContain("닫은 뒤 줄", text);
            }
            finally
            {
                gate.Set();
                for (var i = 0; i < 50 && Directory.Exists(folder); i++)
                {
                    try
                    {
                        Directory.Delete(folder, true);
                    }
                    catch (IOException)
                    {
                        await Task.Delay(50);
                    }
                }
            }
        }

        [Fact]
        public void Old_dated_files_are_deleted_and_other_files_are_kept()
        {
            var folder = NewFolder();
            Directory.CreateDirectory(folder);
            try
            {
                var old = DateTime.Now.Date.AddDays(-15).ToString("yyyyMMdd");
                var recent = DateTime.Now.Date.AddDays(-13).ToString("yyyyMMdd");
                foreach (var name in new[] { "comm-" + old + ".log", "run-" + old + ".log", "comm-" + recent + ".log", "comm-old.log", "notes-" + old + ".log", "keep.txt" })
                    File.WriteAllText(Path.Combine(folder, name), "x");

                using (new EmulatorLogFiles(folder, 14))
                {
                }

                Assert.False(File.Exists(Path.Combine(folder, "comm-" + old + ".log")));
                Assert.False(File.Exists(Path.Combine(folder, "run-" + old + ".log")));
                Assert.True(File.Exists(Path.Combine(folder, "comm-" + recent + ".log")));
                Assert.True(File.Exists(Path.Combine(folder, "comm-old.log")));
                Assert.True(File.Exists(Path.Combine(folder, "notes-" + old + ".log")));
                Assert.True(File.Exists(Path.Combine(folder, "keep.txt")));

                // 0이면 지우지 않는다.
                using (new EmulatorLogFiles(folder, 0))
                {
                }

                Assert.True(File.Exists(Path.Combine(folder, "comm-" + recent + ".log")));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Theory]
        [InlineData(RunEventKind.RunStarted, null, true)]
        [InlineData(RunEventKind.NodeStarted, null, true)]
        [InlineData(RunEventKind.NodeFinished, "out", true)]
        [InlineData(RunEventKind.NodeFinished, "실패", false)]
        [InlineData(RunEventKind.NodeFinished, "취소", false)]
        [InlineData(RunEventKind.RunFinished, "Succeeded", true)]
        [InlineData(RunEventKind.RunFinished, "Faulted", false)]
        [InlineData(RunEventKind.Notice, "건너뜀", false)]
        public void Interval_runs_keep_only_failures_and_notices(RunEventKind kind, string? status, bool routine) =>
            Assert.Equal(routine, EmulatorLogFiles.IsRoutine(new RunEvent(1, "D", "wf", "W", kind, null, status, string.Empty, DateTimeOffset.Now)));

        [Theory]
        [InlineData("comm-20261219.log", true)]
        [InlineData("RUN-20261219.LOG", true)]
        [InlineData("comm-2026121.log", false)]
        [InlineData("comm-20261340.log", false)]
        [InlineData("remote-20261219.log", true)]
        [InlineData("other-20261219.log", false)]
        public void Only_dated_log_names_count(string name, bool expected) =>
            Assert.Equal(expected, EmulatorLogFiles.TryParseDay(name, out _));
    }
}
