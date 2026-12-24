using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Testing;
using NexaLogic.Plc.Simulator;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>클라이언트로 붙는 도구: MC 클라이언트, 통신 기록 재생(--replay), 부하 시험(--bench).</summary>
    public class ClientToolTests
    {
        private static async Task<PlcDevice> StartAsync()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
            var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, catalog);
            await device.StartAsync();
            return device;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Client_reads_and_writes_words_and_bits(bool ascii)
        {
            await using var device = await StartAsync();
            using var client = await McClient.ConnectAsync("127.0.0.1", device.LocalEndPoint!.Port, ascii, TimeSpan.FromSeconds(5), CancellationToken.None);

            Assert.True((await client.WriteWordsAsync(McDevice.D, 2000, new ushort[] { 1, 0xBEEF, 3 }, CancellationToken.None)).Ok);
            Assert.Equal(new ushort[] { 1, 0xBEEF, 3 }, device.Memory.ReadWords(McDevice.D, 2000, 3));
            Assert.True((await client.WriteWordsAsync(McDevice.W, 0x1A0, new ushort[] { 0x55 }, CancellationToken.None)).Ok);
            Assert.Equal(0x55, device.Memory.ReadWords(McDevice.W, 0x1A0, 1)[0]);
            Assert.True((await client.WriteWordsAsync(McDevice.ZR, 100, new ushort[] { 7 }, CancellationToken.None)).Ok);
            Assert.Equal(7, device.Memory.ReadWords(McDevice.ZR, 100, 1)[0]);

            Assert.True((await client.WriteBitsAsync(McDevice.M, 101, new[] { true, false, true }, CancellationToken.None)).Ok);
            Assert.Equal(new[] { true, false, true }, device.Memory.ReadBits(McDevice.M, 101, 3));
            Assert.True((await client.WriteBitsAsync(McDevice.B, 0x1A0, new[] { true }, CancellationToken.None)).Ok);
            Assert.True(device.Memory.ReadBits(McDevice.B, 0x1A0, 1)[0]);

            var read = await client.ReadWordsAsync(McDevice.D, 2000, 3, CancellationToken.None);
            Assert.True(read.Ok);
            Assert.Equal(new ushort[] { 1, 0xBEEF, 3 }, client.Words(read));
            Assert.True(read.Elapsed > TimeSpan.Zero);
        }

        [Fact]
        public async Task Client_times_out_when_nobody_answers()
        {
            var mute = new TcpListener(IPAddress.Loopback, 0);
            mute.Start();
            try
            {
                var accepting = mute.AcceptTcpClientAsync();
                using var client = await McClient.ConnectAsync("127.0.0.1", ((IPEndPoint)mute.LocalEndpoint).Port, false, TimeSpan.FromMilliseconds(300), CancellationToken.None);
                using var held = await accepting;
                var clock = Stopwatch.StartNew();
                var ex = await Assert.ThrowsAsync<TimeoutException>(() => client.ReadWordsAsync(McDevice.D, 0, 1, CancellationToken.None));
                Assert.Contains("0.3초 안에 오지 않았다", ex.Message);
                Assert.InRange(clock.ElapsedMilliseconds, 250, 3000);
            }
            finally
            {
                mute.Stop();
            }
        }

        [Theory]
        [InlineData("D2000", McDevice.D, 2000)]
        [InlineData("W1A0", McDevice.W, 0x1A0)]
        [InlineData("B1A0", McDevice.B, 0x1A0)]
        [InlineData("BB00", McDevice.B, 0xB00)]
        [InlineData("ZR100", McDevice.ZR, 100)]
        [InlineData("SB10", McDevice.SB, 0x10)]
        [InlineData("SW1F", McDevice.SW, 0x1F)]
        [InlineData("X1F", McDevice.X, 0x1F)]
        [InlineData(" m100 ", McDevice.M, 100)]
        public void Addresses_are_read_in_the_device_radix(string text, McDevice device, int number)
        {
            Assert.True(DeviceAddress.TryParse(text, out var parsed, out var start));
            Assert.Equal(device, parsed);
            Assert.Equal(number, start);
            Assert.Equal(text.Trim().ToUpperInvariant(), DeviceAddress.Format(parsed, start));
        }

        [Theory]
        [InlineData("Q100")]
        [InlineData("D")]
        [InlineData("D-1")]
        [InlineData("D1A")]
        [InlineData("")]
        public void Bad_addresses_are_refused(string text) => Assert.False(DeviceAddress.TryParse(text, out _, out _));

        private const string Header = "시각\t장치\t구분\t주소\t크기\t태그\t데이터";

        private static CommLogFile Log(params string[] lines) =>
            CommLogFile.Parse(new StringReader(Header + "\n" + string.Join("\n", lines)), "comm-test.log");

        [Fact]
        public void Comm_log_keeps_only_client_writes_and_reports_bad_lines()
        {
            var file = Log(
                "2026-12-19 10:00:00.000\tEQ01_PLC\t연결\t127.0.0.1:5000\t-\t#1\t-",
                "2026-12-19 10:00:00.100\tEQ01_PLC\t내부 쓰기\tW1001\t×1\tEQ_STATUS\t0001",
                "2026-12-19 10:00:00.200\tEQ01_PLC\t쓰기\tD2000\t×2\tLOT_START_REQ\t0001 00FF",
                "2026-12-19 10:00:00.300\tEQ01_PLC\t읽기\tD2100\t×1\tLOT_START_REPLY\t0000",
                "2026-12-19 10:00:01.000\tEQ01_PLC\t쓰기\tB1A0\t×3점\tEQ_SIGNAL\t101",
                "2026-12-19 10:00:02.000\tEQ01_PLC\t쓰기\tD2000\t×2\tLOT_START_REQ\t0001",
                "2026-12-19 10:00:03.000\tEQ01_PLC\t쓰기\tQ10\t×1\t-\t0001",
                "2026-12-19 10:00:04.000\tEQ01_PLC\t쓰기\tM10\t×2점\t-\t12",
                "2026-12-19 10:00:05.000\tEQ02_PLC\t쓰기\tD10\t×1\t-\t000A");

            Assert.Equal(new[] { "EQ01_PLC", "EQ02_PLC" }, file.Devices);
            Assert.Equal(3, file.Writes.Count);
            var words = file.Writes[0];
            Assert.Equal((McDevice.D, 2000, false, 4), (words.Target, words.Start, words.IsBits, words.Line));
            Assert.Equal(new ushort[] { 1, 0xFF }, words.Words);
            Assert.Equal("D2000×2 = 0001 00FF (LOT_START_REQ)", words.Describe());
            var bits = file.Writes[1];
            Assert.Equal((McDevice.B, 0x1A0, true), (bits.Target, bits.Start, bits.IsBits));
            Assert.Equal(new[] { true, false, true }, bits.Bits);
            Assert.Equal("B1A0×3점 = 101 (EQ_SIGNAL)", bits.Describe());
            Assert.Equal(new[]
            {
                "7행: 워드 2개라고 적혔는데 데이터는 1개다.",
                "8행: 주소 'Q10'를 읽지 못했다.",
                "9행: 비트 2점의 데이터 '12'가 0·1 2글자가 아니다.",
            }, file.Problems);

            Assert.Contains("장치가 여럿이다(EQ01_PLC, EQ02_PLC)", Assert.Throws<ArgumentException>(() => file.Select(null, null, null)).Message);
            Assert.Contains("장치 'EQ09'의 쓰기가 없다", Assert.Throws<ArgumentException>(() => file.Select("EQ09", null, null)).Message);
            Assert.Equal(2, file.Select("EQ01_PLC", null, null).Count);
            Assert.Single(file.Select("EQ01_PLC", "10:00:00.500", null));
            Assert.Single(file.Select("EQ01_PLC", null, "2026-12-19 10:00:00.500"));
            Assert.Contains("고른 시간 안에", Assert.Throws<ArgumentException>(() => file.Select("EQ01_PLC", "11:00", null)).Message);
            Assert.Contains("--from 'noon'를 읽지 못했다", Assert.Throws<ArgumentException>(() => file.Select("EQ01_PLC", "noon", null)).Message);
            Assert.Contains("클라이언트 쓰기", Assert.Throws<ArgumentException>(() => Log().Select(null, null, null)).Message);
        }

        private static string WriteLog(params string[] lines)
        {
            var path = Path.Combine(Path.GetTempPath(), "nexa-replay-" + Guid.NewGuid().ToString("N") + ".log");
            File.WriteAllText(path, Header + "\r\n" + string.Join("\r\n", lines) + "\r\n", new UTF8Encoding(true));
            return path;
        }

        [Fact]
        public async Task Replay_sends_the_writes_at_the_recorded_intervals()
        {
            await using var device = await StartAsync();
            var file = Log(
                "2026-12-19 10:00:00.000\tEQ01_PLC\t쓰기\tD2000\t×1\t-\t0001",
                "2026-12-19 10:00:00.300\tEQ01_PLC\t쓰기\tD2001\t×2\t-\t0002 0003",
                "2026-12-19 10:00:00.600\tEQ01_PLC\t쓰기\tM10\t×2점\t-\t11");
            var lines = new List<string>();
            var options = new ReplayOptions { Port = device.LocalEndPoint!.Port, Verbose = true };

            var report = await CommLogReplayer.RunAsync(file.Select(null, null, null), options, lines.Add, CancellationToken.None);
            Assert.True(report.Passed, report.Summary);
            Assert.Equal((3, 3, 0, 0), (report.Total, report.Sent, report.Rejected, report.Failed));
            Assert.InRange(report.Elapsed.TotalMilliseconds, 550, 5000);
            Assert.Equal(new ushort[] { 1, 2, 3 }, device.Memory.ReadWords(McDevice.D, 2000, 3));
            Assert.Equal(new[] { true, true }, device.Memory.ReadBits(McDevice.M, 10, 2));
            Assert.Equal("[10:00:00.300 3행] 보냄: D2001×2 = 0002 0003", lines[1]);

            // 기다리지 않으면(max) 바로 끝난다. ASCII로도 같다.
            device.Memory.WriteWords(McDevice.D, 2000, new ushort[] { 0, 0, 0 });
            var fast = await CommLogReplayer.RunAsync(file.Writes, new ReplayOptions { Port = options.Port, Speed = 0, Ascii = true }, _ => { }, CancellationToken.None);
            Assert.True(fast.Passed);
            Assert.True(fast.Elapsed.TotalMilliseconds < 300, fast.Elapsed.TotalMilliseconds + "ms");
            Assert.Equal(new ushort[] { 1, 2, 3 }, device.Memory.ReadWords(McDevice.D, 2000, 3));
        }

        [Fact]
        public async Task Replay_console_reports_rejected_writes_with_exit_code_5()
        {
            await using var device = await StartAsync();
            device.SetFaults(new CommFaults { Scope = FaultScope.Writes, Response = FaultResponse.ErrorEndCode, Count = 1 });
            var path = WriteLog(
                "2026-12-19 10:00:00.000\tEQ01_PLC\t내부 쓰기\tW1001\t×1\tEQ_STATUS\t0001",
                "2026-12-19 10:00:00.000\tEQ01_PLC\t쓰기\tD2000\t×1\t-\t0001",
                "2026-12-19 10:00:00.100\tEQ01_PLC\t쓰기\tD2001\t×1\t-\t0002",
                "2026-12-19 10:00:00.200\tEQ01_PLC\t쓰기\tD2002\t×1\t-\t00");
            try
            {
                var options = HeadlessOptions.Parse(new[] { "--replay", path, "--target", "127.0.0.1:" + device.LocalEndPoint!.Port, "--speed", "4" });
                var output = new StringWriter();
                var code = await HeadlessRunner.RunAsync(options, output, CancellationToken.None);
                var text = output.ToString();
                Assert.Equal(HeadlessExitCode.ClientFailed, code);
                Assert.Contains("경고: 읽지 못한 쓰기 줄 5행: 워드 데이터 '00'가 16진 4자리가 아니다.", text);
                Assert.Contains("의 EQ01_PLC 쓰기 2개(10:00:00~10:00:00, 0.1초) → 127.0.0.1:", text);
                Assert.Contains(", 바이너리, 4배속", text);
                Assert.Contains("[10:00:00.000 3행] 거절 C059: D2000×1 = 0001", text);
                Assert.Contains("재생 끝: 쓰기 2개 중 정상 1, 거절 1, 실패 0", text);
                Assert.Equal(new ushort[] { 0, 2 }, device.Memory.ReadWords(McDevice.D, 2000, 2));

                // 아무도 받지 않는 곳: 첫 쓰기에서 멈춘다.
                var closed = new TcpListener(IPAddress.Loopback, 0);
                closed.Start();
                var port = ((IPEndPoint)closed.LocalEndpoint).Port;
                closed.Stop();
                output = new StringWriter();
                code = await HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { "--replay", path, "--target", "127.0.0.1:" + port, "--speed", "max", "--timeout", "1" }), output, CancellationToken.None);
                Assert.Equal(HeadlessExitCode.ClientFailed, code);
                Assert.Contains("재생 멈춤: 쓰기 2개 중 정상 0, 거절 0, 실패 1, 보내지 않음 1", output.ToString());

                // 없는 파일은 종료 코드 2.
                output = new StringWriter();
                code = await HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { "--replay", path + ".none", "--target", "127.0.0.1:1" }), output, CancellationToken.None);
                Assert.Equal(HeadlessExitCode.Settings, code);
                Assert.Contains("통신 기록 오류: 통신 기록 파일", output.ToString());
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public async Task Bench_measures_reads_and_writes_over_several_connections()
        {
            await using var device = await StartAsync();
            var port = device.LocalEndPoint!.Port;
            var reads = await McBench.RunAsync(new BenchOptions { Port = port, Device = McDevice.D, Start = 2000, Count = 10, Connections = 3, Requests = 60 }, _ => { }, CancellationToken.None);
            Assert.True(reads.Passed, reads.Summary);
            Assert.Equal((60, 60, 0, 0), (reads.Total, reads.Ok, reads.Rejected, reads.Failed));
            Assert.Equal(60, reads.Latencies.Count);
            Assert.True(reads.Percentile(50) <= reads.Percentile(99));
            Assert.True(reads.Throughput > 0);
            Assert.StartsWith("응답 시간(ms): 최소 ", reads.LatencyLine);

            var writes = await McBench.RunAsync(new BenchOptions { Port = port, Device = McDevice.D, Start = 100, Count = 2, Write = true, Ascii = true, Requests = 20 }, _ => { }, CancellationToken.None);
            Assert.True(writes.Passed, writes.Summary);
            Assert.Equal(new ushort[] { 20, 20 }, device.Memory.ReadWords(McDevice.D, 100, 2));

            var timed = await McBench.RunAsync(new BenchOptions { Port = port, Duration = TimeSpan.FromMilliseconds(400), Interval = TimeSpan.FromMilliseconds(50), Connections = 2 }, _ => { }, CancellationToken.None);
            Assert.True(timed.Passed, timed.Summary);
            Assert.InRange(timed.Total, 4, 40);
            Assert.InRange(timed.Elapsed.TotalMilliseconds, 350, 3000);
        }

        [Fact]
        public async Task Bench_console_counts_rejections_with_exit_code_5()
        {
            await using var device = await StartAsync();
            device.SetFaults(new CommFaults { Scope = FaultScope.Reads, Response = FaultResponse.ErrorEndCode, EndCode = 0xC05B, Probability = 100 });
            var output = new StringWriter();
            var options = HeadlessOptions.Parse(new[] { "--bench", "127.0.0.1:" + device.LocalEndPoint!.Port, "--address", "W1A0", "--count", "4", "--requests", "10", "--connections", "2" });
            var code = await HeadlessRunner.RunAsync(options, output, CancellationToken.None);
            var text = output.ToString();
            Assert.Equal(HeadlessExitCode.ClientFailed, code);
            Assert.Contains("부하 시험: 127.0.0.1:" + device.LocalEndPoint.Port + ", 읽기 W1A0×4, 연결 2, 요청 10개, 바이너리", text);
            Assert.Contains("거절 C05B", text);
            Assert.Contains("요청 10개, 정상 0, 거절 10, 실패 0", text);

            device.SetFaults(new CommFaults());
            output = new StringWriter();
            code = await HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { "--bench", "127.0.0.1:" + device.LocalEndPoint.Port, "--requests", "5" }), output, CancellationToken.None);
            Assert.Equal(HeadlessExitCode.Ok, code);
            Assert.Contains("요청 5개, 정상 5, 거절 0, 실패 0", output.ToString());
        }

        [Fact]
        public void Bench_percentiles_use_the_nearest_rank()
        {
            var report = new BenchReport(100, 0, 0, TimeSpan.FromSeconds(2), Enumerable.Range(1, 100).Select(x => (double)x).Reverse().ToList(), false);
            Assert.Equal((50.0, 90.0, 99.0, 100.0), (report.Percentile(50), report.Percentile(90), report.Percentile(99), report.Percentile(100)));
            Assert.Equal(50, report.Throughput);
            Assert.Equal("응답 시간(ms): 최소 1.00, 평균 50.50, 중간 50.00, 90% 90.00, 99% 99.00, 최대 100.00", report.LatencyLine);
            Assert.Equal("응답 시간: 받은 응답이 없다.", new BenchReport(0, 0, 3, TimeSpan.FromSeconds(1), new double[0], false).LatencyLine);
        }

        [Fact]
        public void Client_options_are_parsed()
        {
            var replay = HeadlessOptions.Parse(new[] { "--replay", "comm.log", "--target", "10.0.0.5:5000", "--device", "EQ01_PLC", "--speed", "2.5", "--from", "09:00", "--to", "10:00", "--ascii", "--timeout", "2", "-v" });
            Assert.True(replay.IsClientMode);
            Assert.Equal(("comm.log", "10.0.0.5", 5000, "EQ01_PLC", 2.5), (replay.ReplayPath, replay.Target!.Host, replay.Target.Port, replay.ReplayDevice, replay.Speed));
            Assert.Equal(("09:00", "10:00", true, 2.0, true), (replay.ReplayFrom, replay.ReplayTo, replay.Ascii, replay.ClientTimeout.TotalSeconds, replay.Verbose));
            Assert.Equal(0, HeadlessOptions.Parse(new[] { "--replay", "c.log", "--target", "h:1", "--speed", "MAX" }).Speed);

            var bench = HeadlessOptions.Parse(new[] { "--bench", "localhost:5000", "--address", "ZR100", "--count", "960", "--write", "--connections", "64", "--requests", "5", "--interval", "10", "--seconds", "3" });
            Assert.Equal(("localhost", McDevice.ZR, 100, 960, true), (bench.Target!.Host, bench.BenchDevice, bench.BenchStart, bench.BenchCount, bench.BenchWrite));
            Assert.Equal((64, (int?)5, 10.0, 3.0), (bench.BenchConnections, bench.BenchRequests, bench.BenchInterval.TotalMilliseconds, bench.Duration!.Value.TotalSeconds));
            Assert.Contains("--bench", HeadlessOptions.Usage);
            Assert.Contains("5 재생·부하 시험", HeadlessOptions.Usage);
        }

        [Theory]
        [InlineData("--replay|c.log", "--replay는 --target 호스트:포트와 같이 쓴다.")]
        [InlineData("--replay|c.log|--target|h", "--target 'h'는 호스트:포트가 아니다")]
        [InlineData("--replay|c.log|--target|h:0", "--target 'h:0'는 호스트:포트가 아니다")]
        [InlineData("--replay|c.log|--target|h:1|--speed|0", "--speed '0'는 0보다 크고")]
        [InlineData("--replay|c.log|--target|h:1|--seconds|3", "--seconds는 --replay와 같이 쓰지 않는다")]
        [InlineData("--replay|c.log|--target|h:1|--write", "--write는 --bench와 같이 쓴다.")]
        [InlineData("--replay|c.log|--bench|h:1|--target|h:1", "--replay와 --bench는 같이 쓰지 않는다.")]
        [InlineData("s.yaml|--replay|c.log|--target|h:1", "설정 파일 없이 쓴다('s.yaml'")]
        [InlineData("--bench|h:1|--expect|e.yaml", "--expect는 --replay·--bench와 같이 쓰지 않는다.")]
        [InlineData("--bench|h:1|--remote|8790", "--remote는 --replay·--bench와 같이 쓰지 않는다.")]
        [InlineData("--bench|h:1|--address|Q1", "--address 'Q1'를 읽지 못했다")]
        [InlineData("--bench|h:1|--count|961", "--count '961'는 1~960 안의 정수가 아니다.")]
        [InlineData("--bench|h:1|--connections|0", "--connections '0'는 1~64 안의 정수가 아니다.")]
        [InlineData("--bench|h:1|--device|EQ01", "--device는 --replay와 같이 쓴다.")]
        [InlineData("s.yaml|--ascii", "--ascii는 --replay나 --bench와 같이 쓴다.")]
        [InlineData("s.yaml|--target|h:1", "--target는 --replay와 같이 쓴다.")]
        [InlineData("--bench", "--bench 뒤에 값을 적는다(예: --bench 127.0.0.1:5000).")]
        public void Bad_client_options_are_refused(string args, string message)
        {
            var ex = Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(args.Split('|')));
            Assert.Contains(message, ex.Message);
        }
    }
}
