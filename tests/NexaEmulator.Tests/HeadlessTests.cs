using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>콘솔 모드(NexaEmulator.Console.exe): 인자, 설정 검사, 띄우고 연결을 보이고 취소되면 닫기, 종료 코드.</summary>
    public class HeadlessTests
    {
        [Fact]
        public void Arguments_are_read_and_mistakes_explained()
        {
            var options = HeadlessOptions.Parse(new[] { "emulator.yaml", "-v", "--seconds", "2.5" });
            Assert.Equal("emulator.yaml", options.SettingsPath);
            Assert.True(options.Verbose);
            Assert.False(options.CheckOnly);
            Assert.Equal(TimeSpan.FromSeconds(2.5), options.Duration);

            Assert.True(HeadlessOptions.Parse(new[] { "--CHECK", "a.yaml" }).CheckOnly);
            Assert.True(HeadlessOptions.Parse(new[] { "/?" }).Help);

            Assert.Contains("설정 파일을 준다", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new string[0])).Message);
            Assert.Contains("'--port'", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "--port" })).Message);
            Assert.Contains("하나만", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "b.yaml" })).Message);
            Assert.Contains("뒤에 초", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "--seconds" })).Message);
            Assert.Contains("'0'", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "--seconds", "0" })).Message);
        }

        [Fact]
        public async Task Check_only_reads_the_settings_and_reports_through_the_exit_code()
        {
            var output = new SafeWriter();
            var code = await HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = TestSupport.Sample("emulator.yaml"), CheckOnly = true }, output, CancellationToken.None);
            Assert.Equal(HeadlessExitCode.Ok, code);
            Assert.Contains("[EQ01_PLC] 참고: IOConfig 초기값이 1개 있다.", output.ToString());
            Assert.Contains(" 문제 없음.", output.ToString());

            output = new SafeWriter();
            code = await HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = Path.Combine(Path.GetTempPath(), "no-such-" + Guid.NewGuid().ToString("N") + ".yaml") }, output, CancellationToken.None);
            Assert.Equal(HeadlessExitCode.Settings, code);
            Assert.Contains("오류: 설정을 읽지 못했다(", output.ToString());
        }

        [Fact]
        public async Task Runs_until_cancelled_shows_connections_and_flushes_the_log_files()
        {
            var folder = NewFolder();
            try
            {
                var yaml = WriteSettings(folder, "EQ01_PLC_MAP.xml");
                var output = new SafeWriter();
                using var stop = new CancellationTokenSource();
                var run = HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = yaml }, output, stop.Token);

                var listening = await TestSupport.EventuallyAsync(() => Task.FromResult(Regex.Match(output.ToString(), @"\[EQ01_PLC\] 받는 중 127\.0\.0\.1:(\d+) · 워크플로우 0개")),
                    m => m.Success, "장치를 띄워야 한다:\n" + output);
                Assert.Contains("기록 파일 " + Path.Combine(folder, "logs"), output.ToString());
                Assert.Contains("Ctrl+C로 끝낸다.", output.ToString());

                using (await McTestClient.ConnectAsync(int.Parse(listening.Groups[1].Value, CultureInfo.InvariantCulture)))
                {
                    await TestSupport.EventuallyAsync(() => output.ToString().Contains("[EQ01_PLC] 연결 127.0.0.1:"), "연결을 보여야 한다:\n" + output);
                }

                await TestSupport.EventuallyAsync(() => output.ToString().Contains("[EQ01_PLC] 끊김 127.0.0.1:"), "끊김을 보여야 한다:\n" + output);
                stop.Cancel();
                Assert.Equal(HeadlessExitCode.Ok, await run);

                var lines = output.ToString().Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);
                Assert.EndsWith(" 닫는 중…", lines[lines.Length - 2]);
                Assert.EndsWith(" 끝.", lines[lines.Length - 1]);
                Assert.All(lines, l => Assert.Matches(@"^\d\d:\d\d:\d\d\.\d{3} ", l));
                var comm = File.ReadAllText(Directory.GetFiles(Path.Combine(folder, "logs"), EmulatorLogFiles.CommPrefix + "-*.log").Single());
                Assert.Contains("\t연결\t", comm);
                Assert.Contains("\t끊김\t", comm);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Ends_at_once_with_code_3_when_no_device_starts()
        {
            var folder = NewFolder();
            try
            {
                var yaml = WriteSettings(folder, "missing_MAP.xml");
                var output = new SafeWriter();
                var run = HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = yaml }, output, CancellationToken.None);
                Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(10))));
                var code = await run;

                Assert.Equal(HeadlessExitCode.Device, code);
                Assert.Contains("[EQ01_PLC] 오류: 띄우지 못했다: ", output.ToString());
                Assert.Contains("오류: 띄운 장치가 없어 끝낸다.", output.ToString());
                Assert.DoesNotContain("Ctrl+C", output.ToString());
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static string NewFolder()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-headless-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }

        private static string WriteSettings(string folder, string mapFile)
        {
            File.Copy(TestSupport.Sample("EQ01_PLC_MAP.xml"), Path.Combine(folder, "EQ01_PLC_MAP.xml"));
            var yaml = Path.Combine(folder, "emulator.yaml");
            File.WriteAllText(yaml,
                "devices:\n  - name: EQ01_PLC\n    listenAddress: 127.0.0.1\n    port: 0\n    mapFile: " + mapFile + "\n    workflowFolder: workflows\n" +
                "logs:\n  folder: logs\n");
            return yaml;
        }

        /// <summary>실행기는 여러 스레드에서 쓰고 시험은 그동안 읽는다.</summary>
        private sealed class SafeWriter : StringWriter
        {
            private readonly object _gate = new object();

            public override void WriteLine(string? value)
            {
                lock (_gate) base.WriteLine(value);
            }

            public override string ToString()
            {
                lock (_gate) return base.ToString();
            }
        }
    }
}
