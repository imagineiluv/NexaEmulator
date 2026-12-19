using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Configuration;
using NexaEmulator.Tags;
using NexaEmulator.Testing;
using NexaEmulator.Workflows;
using NexaLogic.Plc.Simulator;

namespace NexaEmulator.Runtime
{
    /// <summary>콘솔 모드가 돌려주는 종료 코드. 스크립트·작업 스케줄러가 본다.</summary>
    public static class HeadlessExitCode
    {
        /// <summary>정상으로 끝났다(설정 검사만 했으면 오류가 없다).</summary>
        public const int Ok = 0;

        /// <summary>인자가 틀렸다.</summary>
        public const int Usage = 1;

        /// <summary>설정 파일을 읽지 못했거나 검사에서 오류가 났다.</summary>
        public const int Settings = 2;

        /// <summary>켜 둔 장치 가운데 띄우지 못한 것이 있다(나머지는 돌렸다). 하나도 못 띄웠으면 바로 끝난다.</summary>
        public const int Device = 3;

        /// <summary>기대 시험(<c>--expect</c>)에서 실패한 기대가 있다.</summary>
        public const int ExpectationFailed = 4;
    }

    /// <summary>콘솔 모드의 선택. <see cref="Parse"/>가 명령줄 인자에서 만든다.</summary>
    public sealed class HeadlessOptions
    {
        public const string Usage =
            "사용법: NexaEmulator.Console.exe <설정 파일.yaml> [--check] [--verbose] [--seconds N] [--remote 포트]\n" +
            "        NexaEmulator.Console.exe <설정 파일.yaml> --expect <기대 파일.yaml> [--report <결과.xml|.trx>]\n" +
            "        NexaEmulator.Console.exe --version\n" +
            "\n" +
            "  창 없이 설정 파일의 장치를 띄운다. Ctrl+C(또는 창 닫기)로 끝낸다. 기록 파일은 화면과 같이 남는다.\n" +
            "\n" +
            "  --check       띄우지 않고 설정만 검사한다(설정 편집 화면의 검사와 같다). 오류가 있으면 종료 코드 2.\n" +
            "  --verbose, -v 받은 쓰기와 잘 끝난 워크플로우 진행도 모두 보인다.\n" +
            "                없으면 연결·끊김, 끝난 실행(간격 트리거 제외), 실패·알림, 오류만.\n" +
            "  --seconds N   N초 돌고 끝낸다(시험·스크립트용). --expect와 같이 쓰면 기대 파일의 timeout보다 짧을 때 그만큼만 본다.\n" +
            "  --expect F    기대 시험: 띄운 뒤 기대 파일 F의 조건(예: REQ 뒤 3초 안에 REPLY 1)을 본다.\n" +
            "                모두 정해지면(또는 timeout에) 닫고, 실패한 기대가 있으면 종료 코드 4.\n" +
            "  --report F    기대 시험 결과 파일. 확장자 .trx면 TRX, 아니면 JUnit XML.\n" +
            "  --remote P    원격 제어(HTTP, JSON)를 127.0.0.1:P에서 켠다(설정의 remote보다 앞선다). GET /api가 목록을 보인다.\n" +
            "  --version     버전과 커밋을 보이고 끝낸다.\n" +
            "  --help, -h    이 글을 보인다.\n" +
            "\n" +
            "  종료 코드: 0 정상(기대 시험은 모두 통과), 1 인자 오류, 2 설정·기대 파일 오류, 3 띄우지 못한 장치가 있다, 4 실패한 기대가 있다.";

        /// <summary>설정 파일 경로.</summary>
        public string SettingsPath { get; set; } = string.Empty;

        /// <summary>띄우지 않고 설정만 검사한다.</summary>
        public bool CheckOnly { get; set; }

        /// <summary>받은 쓰기와 잘 끝난 진행도 모두 보인다.</summary>
        public bool Verbose { get; set; }

        /// <summary>이만큼 돌고 끝낸다. null이면 취소될 때까지.</summary>
        public TimeSpan? Duration { get; set; }

        /// <summary>도움말을 달라고 했다.</summary>
        public bool Help { get; set; }

        /// <summary>버전을 달라고 했다.</summary>
        public bool ShowVersion { get; set; }

        /// <summary>기대 파일 경로. 있으면 기대 시험으로 돈다.</summary>
        public string? ExpectPath { get; set; }

        /// <summary>기대 시험 결과 파일(JUnit XML 또는 .trx).</summary>
        public string? ReportPath { get; set; }

        /// <summary>원격 제어 포트(127.0.0.1). 주면 설정의 remote보다 앞선다.</summary>
        public int? RemotePort { get; set; }

        /// <summary>명령줄 인자를 읽는다. 틀리면 이유를 담은 <see cref="ArgumentException"/>.</summary>
        public static HeadlessOptions Parse(IReadOnlyList<string> args)
        {
            if (args is null) throw new ArgumentNullException(nameof(args));
            var options = new HeadlessOptions();
            for (var i = 0; i < args.Count; i++)
            {
                var arg = args[i];
                switch (arg.ToLowerInvariant())
                {
                    case "--help":
                    case "-h":
                    case "/?":
                        options.Help = true;
                        break;
                    case "--version":
                        options.ShowVersion = true;
                        break;
                    case "--check":
                        options.CheckOnly = true;
                        break;
                    case "--verbose":
                    case "-v":
                        options.Verbose = true;
                        break;
                    case "--seconds":
                        if (i + 1 >= args.Count) throw new ArgumentException("--seconds 뒤에 초를 적는다(예: --seconds 30).");
                        if (!double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) || seconds <= 0 || seconds > TimeSpan.MaxValue.TotalSeconds / 2)
                            throw new ArgumentException("--seconds '" + args[i] + "'는 0보다 큰 초가 아니다.");
                        options.Duration = TimeSpan.FromSeconds(seconds);
                        break;
                    case "--expect":
                        if (i + 1 >= args.Count) throw new ArgumentException("--expect 뒤에 기대 파일을 적는다(예: --expect lot.expect.yaml).");
                        options.ExpectPath = args[++i];
                        break;
                    case "--remote":
                        if (i + 1 >= args.Count) throw new ArgumentException("--remote 뒤에 포트를 적는다(예: --remote 8790).");
                        if (!int.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port > 65535)
                            throw new ArgumentException("--remote '" + args[i] + "'는 0~65535 포트가 아니다.");
                        options.RemotePort = port;
                        break;
                    case "--report":
                        if (i + 1 >= args.Count) throw new ArgumentException("--report 뒤에 결과 파일을 적는다(예: --report result.xml).");
                        options.ReportPath = args[++i];
                        break;
                    default:
                        if (arg.StartsWith("-", StringComparison.Ordinal)) throw new ArgumentException("알 수 없는 옵션 '" + arg + "'.");
                        if (options.SettingsPath.Length > 0) throw new ArgumentException("설정 파일은 하나만 준다('" + options.SettingsPath + "', '" + arg + "').");
                        options.SettingsPath = arg;
                        break;
                }
            }

            if (!options.Help && !options.ShowVersion && options.SettingsPath.Length == 0) throw new ArgumentException("설정 파일을 준다.");
            if (options.ReportPath != null && options.ExpectPath is null) throw new ArgumentException("--report는 --expect와 같이 쓴다.");
            if (options.ExpectPath != null && options.CheckOnly) throw new ArgumentException("--expect는 --check와 같이 쓰지 않는다(띄워야 본다).");
            return options;
        }
    }

    /// <summary>
    /// 창 없이 장치를 띄운다(콘솔 모드). 화면과 같은 <see cref="EmulatorHost"/>·<see cref="EmulatorLogFiles"/>를 쓰고,
    /// 장치 상태·연결·워크플로우 실패·에뮬레이터 오류를 한 줄씩 <c>output</c>에 쓴다. 취소되면 장치를 닫고 기록 파일을 비운 뒤 끝난다.
    /// </summary>
    public static class HeadlessRunner
    {
        public static async Task<int> RunAsync(HeadlessOptions options, TextWriter output, CancellationToken stop)
        {
            if (options is null) throw new ArgumentNullException(nameof(options));
            if (output is null) throw new ArgumentNullException(nameof(output));
            var console = new Lines(output);

            EmulatorSettings settings;
            var path = Path.GetFullPath(options.SettingsPath);
            try
            {
                settings = EmulatorSettings.Load(path);
            }
            catch (Exception ex)
            {
                console.Write(null, "오류", "설정을 읽지 못했다(" + path + "): " + ex.Message);
                return HeadlessExitCode.Settings;
            }

            if (options.CheckOnly) return Check(settings, path, console);

            ExpectationFile? expectations = null;
            if (options.ExpectPath != null)
            {
                var expectPath = Path.GetFullPath(options.ExpectPath);
                try
                {
                    expectations = ExpectationFile.Load(expectPath);
                }
                catch (Exception ex)
                {
                    console.Write(null, "오류", "기대 파일을 읽지 못했다(" + expectPath + "): " + ex.Message);
                    return HeadlessExitCode.Settings;
                }
            }

            if (options.RemotePort is int remotePort) settings.Remote = new RemoteSettings { Port = remotePort };
            console.Write(null, null, BuildInfo.ProductLine + " · 설정 " + path);
            EventHandler<EmulatorLogEventArgs> onLog = (s, e) => console.Write(null, "오류", e.Source + ": " + e.Message, e.Timestamp);
            EmulatorLog.Logged += onLog;
            var logFiles = EmulatorLogFiles.Open(settings);
            EmulatorHost? host = null;
            try
            {
                try
                {
                    host = await EmulatorHost.StartAsync(settings, engine =>
                    {
                        logFiles?.Watch(engine.Device, engine);
                        Watch(engine, console, options.Verbose);
                    }).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    console.Write(null, "오류", "띄우지 못했다: " + ex.Message);
                    return HeadlessExitCode.Settings;
                }

                var failed = Report(host, console);
                if (logFiles != null) console.Write(null, null, "기록 파일 " + logFiles.Folder);
                if (host.Remote != null)
                {
                    console.Write(null, null, "원격 제어 " + host.Remote.BaseUrl + " (127.0.0.1만, 인증 없음)");
                    host.Remote.Acted += (s, e) => console.Write(e.Device, null, "원격: " + e.Text, e.Timestamp);
                }

                if (host.RemoteError != null) console.Write(null, "경고", host.RemoteError);
                if (host.Devices.All(d => d.Device is null))
                {
                    console.Write(null, "오류", "띄운 장치가 없어 끝낸다.");
                    return HeadlessExitCode.Device;
                }

                if (expectations != null) return await RunExpectationsAsync(expectations, options, host, console, failed, stop).ConfigureAwait(false);

                console.Write(null, null, options.Duration is TimeSpan d
                    ? d.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + "초 돌고 끝낸다(Ctrl+C로 먼저 끝낼 수 있다)."
                    : "Ctrl+C로 끝낸다.");
                try
                {
                    await Task.Delay(options.Duration ?? Timeout.InfiniteTimeSpan, stop).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Ctrl+C
                }

                console.Write(null, null, "닫는 중…");
                return failed ? HeadlessExitCode.Device : HeadlessExitCode.Ok;
            }
            finally
            {
                try
                {
                    if (host != null) await host.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    console.Write(null, "오류", "장치를 닫다가: " + ex.Message);
                }

                // 장치를 다 닫은 뒤에 닫는다(닫히며 난 끊김까지 남게).
                logFiles?.Dispose();
                EmulatorLog.Logged -= onLog;
                if (logFiles?.Dropped > 0) console.Write(null, "경고", "기록 파일에 못 남긴 줄 " + logFiles.Dropped + "개(너무 몰렸다).");
                if (host != null) console.Write(null, null, "끝.");
            }
        }

        private static async Task<int> RunExpectationsAsync(ExpectationFile file, HeadlessOptions options, EmulatorHost host, Lines console, bool deviceFailed, CancellationToken stop)
        {
            using var runner = new ExpectationRunner(file, host);
            var problems = runner.Check();
            if (problems.Count > 0)
            {
                foreach (var problem in problems) console.Write(null, "오류", "기대 파일: " + problem);
                return HeadlessExitCode.Settings;
            }

            runner.Message += (device, text) => console.Write(device, null, text);
            var limit = options.Duration is TimeSpan d && d < file.TimeoutValue ? d : file.TimeoutValue;
            console.Write(null, null, "기대 시험 " + file.DisplayName + ": 기대 " + file.Expectations.Count + "개, 길어도 " + DurationText.Format(limit) + " 본다(Ctrl+C로 멈춘다).");
            var report = await runner.RunAsync(options.Duration, stop).ConfigureAwait(false);
            foreach (var result in report.Results)
            {
                console.Write(result.Device, result.Passed ? null : "실패", result.Summary);
                foreach (var failure in result.Failures.Skip(1)) console.Write(result.Device, "실패", "  " + failure);
            }

            console.Write(null, report.Passed ? null : "실패", report.Summary);
            if (options.ReportPath != null)
            {
                var reportPath = Path.GetFullPath(options.ReportPath);
                try
                {
                    ExpectationReportWriter.Write(report, reportPath);
                    console.Write(null, null, (ExpectationReportWriter.IsTrx(reportPath) ? "TRX" : "JUnit XML") + " 결과 " + reportPath);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
                {
                    console.Write(null, "오류", "결과 파일을 쓰지 못했다(" + reportPath + "): " + ex.Message);
                }
            }

            console.Write(null, null, "닫는 중…");
            return !report.Passed ? HeadlessExitCode.ExpectationFailed : deviceFailed ? HeadlessExitCode.Device : HeadlessExitCode.Ok;
        }

        private static int Check(EmulatorSettings settings, string path, Lines console)
        {
            console.Write(null, null, "검사 " + path);
            var findings = SettingsChecker.Check(settings);
            foreach (var finding in findings.Where(f => f.Level != CheckLevel.Ok))
                console.Write(finding.Device?.Name, LevelText(finding.Level), finding.Message);
            var errors = findings.Count(f => f.Level == CheckLevel.Error);
            var warnings = findings.Count(f => f.Level == CheckLevel.Warning);
            console.Write(null, null, errors == 0 && warnings == 0 ? "문제 없음." : "오류 " + errors + "개, 경고 " + warnings + "개.");
            return errors == 0 ? HeadlessExitCode.Ok : HeadlessExitCode.Settings;
        }

        private static string? LevelText(CheckLevel level) => level switch
        {
            CheckLevel.Error => "오류",
            CheckLevel.Warning => "경고",
            CheckLevel.Info => "참고",
            _ => null,
        };

        /// <summary>장치마다 한 줄. 켜 둔 장치를 띄우지 못했으면 true.</summary>
        private static bool Report(EmulatorHost host, Lines console)
        {
            var failed = false;
            foreach (var runtime in host.Devices)
            {
                if (runtime.Device is null)
                {
                    if (runtime.Settings.Enabled) failed = true;
                    console.Write(runtime.Name, runtime.Settings.Enabled ? "오류" : null,
                        (runtime.Settings.Enabled ? "띄우지 못했다: " : "띄우지 않았다: ") + runtime.Error);
                    continue;
                }

                var workflows = runtime.Engine?.Workflows.Count ?? 0;
                console.Write(runtime.Name, null, "받는 중 " + runtime.Device.LocalEndPoint + " · 워크플로우 " + workflows + "개");
                if (runtime.InitValues.Written.Count > 0) console.Write(runtime.Name, null, "IOConfig 초기값 " + runtime.InitValues.Written.Count + "개를 썼다.");
                if (runtime.Snapshot.Written.Count > 0) console.Write(runtime.Name, null, "메모리 상태 파일에서 블록 " + runtime.Snapshot.Written.Count + "개를 썼다.");
                foreach (var problem in runtime.InitValues.Problems.Concat(runtime.Snapshot.Problems)) console.Write(runtime.Name, "경고", problem);
            }

            return failed;
        }

        private static void Watch(WorkflowEngine engine, Lines console, bool verbose)
        {
            var device = engine.Device;
            var name = device.Name;
            device.ClientConnected += (s, e) => console.Write(name, null, "연결 " + e.RemoteEndPoint + " (#" + e.ConnectionId + ")", e.Timestamp);
            device.ClientDisconnected += (s, e) => console.Write(name, null, "끊김 " + e.RemoteEndPoint + " (#" + e.ConnectionId + ")", e.Timestamp);
            device.FaultInjected += (s, e) => console.Write(name, "경고", "통신 이상 " + e.RemoteEndPoint + " (#" + e.ConnectionId + "): " + e.Message, e.Timestamp);
            if (verbose)
            {
                device.Written += (s, e) =>
                {
                    if (e.Source != McWriteSource.Client) return;
                    var blocks = string.Join(", ", device.Catalog.Blocks.Where(b => b.Overlaps(e)).Select(b => b.Name));
                    console.Write(name, null, "받은 쓰기 " + DeviceAddress.Format(e.Device, e.StartNumber) + " ×" + e.Count +
                                              (e.Unit == McAccessUnit.Bit ? "점" : string.Empty) + (blocks.Length == 0 ? string.Empty : " " + blocks), e.Timestamp);
                };
            }

            engine.Progress += (s, e) =>
            {
                if (!verbose && EmulatorLogFiles.IsRoutine(e))
                {
                    // 잘 끝난 실행은 끝 줄만, 간격 트리거는 1초에 몇 번씩 돌므로 그것도 뺀다.
                    if (e.Kind != RunEventKind.RunFinished) return;
                    if (engine.Workflows.Any(w => w.Id == e.WorkflowId && w.Trigger.Kind == TriggerKind.Interval)) return;
                }

                var problem = !EmulatorLogFiles.IsRoutine(e) && e.Kind != RunEventKind.Notice;
                console.Write(name, problem ? "경고" : null, RunText(e), e.Timestamp);
            };
        }

        internal static string RunText(RunEvent e)
        {
            var text = e.WorkflowName + " #" + e.RunId.ToString(CultureInfo.InvariantCulture) + " " + EmulatorLogFiles.KindText(e.Kind);
            if (e.NodeId != null) text += " " + e.NodeId;
            if (e.Status != null) text += " → " + e.Status;
            if (e.Message.Length > 0) text += ": " + e.Message;
            return text;
        }

        /// <summary>
        /// 여러 스레드(통신·워크플로우·기록)에서 오는 줄을 섞이지 않게 쓴다.
        /// 형식: <c>HH:mm:ss.fff [장치] 수준: 내용</c>. 장치·수준은 없으면 뺀다.
        /// </summary>
        private sealed class Lines
        {
            private readonly TextWriter _output;
            private readonly object _gate = new object();

            public Lines(TextWriter output) => _output = output;

            public void Write(string? device, string? level, string text, DateTimeOffset? at = null)
            {
                var line = (at ?? DateTimeOffset.Now).ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) +
                           (device is null ? string.Empty : " [" + device + "]") +
                           " " + (level is null ? string.Empty : level + ": ") + text.Replace('\r', ' ').Replace('\n', ' ');
                lock (_gate)
                {
                    try
                    {
                        _output.WriteLine(line);
                        _output.Flush();
                    }
                    catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
                    {
                        // 출력이 닫혔어도(파이프가 끊기는 등) 장치는 계속 돌린다.
                    }
                }
            }
        }
    }
}
