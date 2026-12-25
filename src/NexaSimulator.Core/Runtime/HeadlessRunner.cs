using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NexaGEM.Abstractions;
using NexaOps.Common;
using NexaSimulator.Configuration;
using NexaSimulator.Scenarios;
using NexaSimulator.Secs;
using NexaSimulator.Testing;

namespace NexaSimulator.Runtime
{
    /// <summary>콘솔 모드의 종료 코드. 스크립트·CI가 구분해 쓴다. PLC 에뮬레이터의 콘솔과 같은 번호를 같은 뜻으로 쓴다.</summary>
    public static class HeadlessExitCode
    {
        /// <summary>정상으로 끝났다(설정 검사만 했으면 오류가 없다).</summary>
        public const int Ok = 0;

        /// <summary>인자가 틀렸다.</summary>
        public const int Usage = 1;

        /// <summary>설정·SMD·기대 파일을 읽지 못했거나 검사에서 오류가 났다.</summary>
        public const int Settings = 2;

        /// <summary>켜 둔 연결 가운데 띄우지 못한 것이 있다(나머지는 돌렸다). 하나도 못 띄웠으면 바로 끝난다.</summary>
        public const int Link = 3;

        /// <summary>기대 시험(<c>--expect</c>)에서 실패한 단계가 있다.</summary>
        public const int ExpectationFailed = 4;

        /// <summary>기대 시험을 끝내기 전에 멈췄다(Ctrl+C, 창 닫기). 끝까지 보지 않았으므로 통과로 치지 않는다.</summary>
        public const int Stopped = 8;

        /// <summary>기대는 모두 통과했지만 결과 파일(<c>--report</c>)을 쓰지 못했다.</summary>
        public const int ReportFailed = 9;

        /// <summary>종료 코드와 그 뜻(예: "종료 코드 4: 실패한 단계가 있다").</summary>
        public static string Describe(int code) => "종료 코드 " + code.ToString(CultureInfo.InvariantCulture) + ": " + code switch
        {
            Ok => "정상",
            Usage => "인자 오류",
            Settings => "설정·SMD·기대 파일 오류",
            Link => "띄우지 못한 연결이 있다",
            ExpectationFailed => "실패한 단계가 있다",
            Stopped => "끝까지 보기 전에 멈췄다",
            ReportFailed => "결과 파일을 쓰지 못했다",
            _ => "끝나지 못했다",
        };
    }

    /// <summary>콘솔 모드의 선택. <see cref="Parse"/>가 명령줄 인자에서 만든다.</summary>
    public sealed class HeadlessOptions
    {
        public const string Usage =
            "사용법: NexaSimulator.Console.exe <설정 파일.yaml> [--check [--strict]] [--verbose] [--seconds N] [--remote 포트]\n" +
            "        NexaSimulator.Console.exe <설정 파일.yaml> --run <시나리오 이름> [--verbose] [--seconds N]\n" +
            "        NexaSimulator.Console.exe <설정 파일.yaml> --expect <기대 파일.yaml> [--report <결과.xml|.trx>]\n" +
            "        NexaSimulator.Console.exe --smd-from-log <SECS 로그> [--out <파일.smd>] [--log-format 이름] [--log-writer host] [--names <기존.smd>] [--formats 폴더]\n" +
            "        NexaSimulator.Console.exe --version\n" +
            "\n" +
            "  창 없이 설정 파일의 SECS 연결(HSMS)을 띄운다. Ctrl+C(또는 창 닫기)로 끝낸다.\n" +
            "  받은 요청에는 연결의 SMD로 답하고, 오간 메시지는 기록 폴더의 secs-이름-날짜.log에 남긴다.\n" +
            "\n" +
            "  --check       띄우지 않고 설정과 SMD, 시나리오를 검사한다(없는 파일, 읽지 못한 SMD, 겹치는 포트). 오류가 있으면 종료 코드 2.\n" +
            "  --strict      --check에서 경고가 있어도 종료 코드 2로 끝낸다.\n" +
            "  --verbose, -v 오간 메시지를 모두 보인다. 없으면 연결 상태와, SMD 정의와 형식이 다른 메시지만.\n" +
            "  --seconds N   N초 돌고 끝낸다(시험·스크립트용). --expect와 같이 쓰면 기대 파일의 timeout보다 짧을 때 그만큼만 본다.\n" +
            "  --run N       이름(또는 확장자를 뺀 파일 이름)이 N인 시나리오를, 붙은 뒤 한 번 돌리고 끝낸다. 저절로 시작하는 시나리오는 돌리지 않는다.\n" +
            "                실패하거나 --seconds 안에 끝나지 않으면 종료 코드 4, 그 전에 멈추면 8.\n" +
            "  --expect F    기대 시험: 띄운 뒤 기대 파일 F의 secs 단계(붙을 때까지 기다리기, 보내고 답 보기, 받을 때까지 기다리기)를 차례로 한다.\n" +
            "                F에 * ?를 쓰면(예: \"*.expect.yaml\") 맞는 파일을 이름 순으로 하나씩 돌린다(파일마다 새로 띄운다).\n" +
            "                끝나면 닫고, 실패한 단계가 있으면 종료 코드 4, 그 전에 멈추면 8.\n" +
            "  --report F    기대 시험 결과 파일. 확장자 .trx면 TRX, 아니면 JUnit XML(기대 파일이 여럿이면 모두 한 파일에). 쓰지 못하면 종료 코드 9.\n" +
            "  --remote P    원격 제어(HTTP, JSON)를 127.0.0.1:P에서 켠다(설정의 remote보다 앞선다). GET /api가 목록을 보인다.\n" +
            "\n" +
            "  SECS 도구(설정 파일 없이):\n" +
            "  --smd-from-log F  SECS 로그 F의 메시지에서 SMD 정의를 만들어 파일로 쓴다(화면의 \"로그로 SMD 만들기\"와 같다).\n" +
            "                    같은 구조는 정의 하나로 합치고, 요청과 응답이 로그에 다 있으면 그 SMD로 자동 응답이 된다.\n" +
            "  --out F           만들 SMD 파일. 없으면 로그 옆에 같은 이름의 .smd. 있는 파일은 덮어쓰지 않는다(종료 코드 2).\n" +
            "  --log-format N    로그 형식을 이름으로 고른다. 없으면 가장 잘 읽히는 형식을 고른다.\n" +
            "  --log-writer W    로그를 남긴 쪽: equipment(기본) 또는 host. 보냄·받음을 H->E, H<-E로 바꿀 때 쓴다.\n" +
            "  --names F         메시지와 항목 이름을 가져올 SMD(구조가 같은 정의의 이름을 쓴다).\n" +
            "  --formats D       로그 형식 파일(*.json)이 있는 폴더. 사용자 폴더와 프로그램 옆 예제 폴더보다 먼저 본다.\n" +
            "\n" +
            "  종료 코드: 0 정상, 1 인자 오류, 2 설정·SMD·기대 파일 오류, 3 띄우지 못한 연결이 있다, 4 실패한 단계가 있다,\n" +
            "             8 끝까지 보기 전에 멈췄다, 9 결과 파일을 쓰지 못했다.";

        public string SettingsPath { get; set; } = string.Empty;

        public bool Help { get; set; }

        public bool ShowVersion { get; set; }

        /// <summary><c>--check</c>: 띄우지 않고 검사만 한다.</summary>
        public bool CheckOnly { get; set; }

        /// <summary><c>--strict</c>: 검사에서 경고도 오류로 친다.</summary>
        public bool Strict { get; set; }

        /// <summary><c>--verbose</c>: 오간 메시지를 모두 보인다.</summary>
        public bool Verbose { get; set; }

        /// <summary><c>--seconds</c>: 이만큼 돌고 끝낸다. 없으면 멈추라고 할 때까지.</summary>
        public TimeSpan? Duration { get; set; }

        /// <summary><c>--run</c>: 한 번 돌리고 끝낼 시나리오의 이름.</summary>
        public string? RunName { get; set; }

        /// <summary><c>--expect</c>: 기대 파일(파일 이름에 * ?를 쓸 수 있다).</summary>
        public string? ExpectPath { get; set; }

        /// <summary><c>--report</c>: 기대 시험 결과 파일.</summary>
        public string? ReportPath { get; set; }

        /// <summary><c>--remote</c>: 원격 제어 포트(설정의 remote보다 앞선다).</summary>
        public int? RemotePort { get; set; }

        /// <summary><c>--smd-from-log</c>: SMD를 만들 SECS 로그 파일.</summary>
        public string? SmdFromLogPath { get; set; }

        /// <summary><c>--out</c>: 만들 SMD 파일. 없으면 로그 옆에 같은 이름의 .smd.</summary>
        public string? SmdOutPath { get; set; }

        /// <summary><c>--log-format</c>: 로그 형식 이름. 없으면 가장 잘 읽히는 형식.</summary>
        public string? LogFormatName { get; set; }

        /// <summary><c>--log-writer host</c>: 로그를 남긴 쪽이 호스트다(기본은 장비).</summary>
        public bool LogWriterIsHost { get; set; }

        /// <summary><c>--names</c>: 이름을 가져올 SMD.</summary>
        public string? SmdNamesPath { get; set; }

        /// <summary><c>--formats</c>: 로그 형식 파일 폴더.</summary>
        public string? LogFormatFolder { get; set; }

        /// <summary>연결을 띄운 뒤 한 번 부른다(시험이 포트·원격 제어 주소를 알 때 쓴다).</summary>
        public Action<SimulatorHost>? Started { get; set; }

        /// <summary>명령줄 인자를 읽는다. 틀리면 이유를 담은 <see cref="ArgumentException"/>.</summary>
        public static HeadlessOptions Parse(IReadOnlyList<string> args)
        {
            if (args is null) throw new ArgumentNullException(nameof(args));
            var options = new HeadlessOptions();
            var given = new HashSet<string>(StringComparer.Ordinal);
            string Value(ref int index, string option, string example)
            {
                if (index + 1 >= args.Count) throw new ArgumentException(option + " 뒤에 값을 적는다(예: " + option + " " + example + ").");
                return args[++index];
            }

            for (var i = 0; i < args.Count; i++)
            {
                var arg = args[i];
                var key = arg.ToLowerInvariant();
                if (key.StartsWith("--", StringComparison.Ordinal)) given.Add(key);
                switch (key)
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
                    case "--strict":
                        options.Strict = true;
                        break;
                    case "--verbose":
                    case "-v":
                        options.Verbose = true;
                        break;
                    case "--seconds":
                    {
                        var text = Value(ref i, arg, "30");
                        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) || seconds <= 0 || seconds > TimeSpan.MaxValue.TotalSeconds / 2)
                            throw new ArgumentException("--seconds '" + text + "'는 0보다 큰 초가 아니다.");
                        options.Duration = TimeSpan.FromSeconds(seconds);
                        break;
                    }

                    case "--run":
                        options.RunName = Value(ref i, arg, "\"LOT 진행\"");
                        break;
                    case "--expect":
                        options.ExpectPath = Value(ref i, arg, "lot.expect.yaml");
                        break;
                    case "--report":
                        options.ReportPath = Value(ref i, arg, "result.xml");
                        break;
                    case "--remote":
                    {
                        var text = Value(ref i, arg, RemoteSettings.DefaultPort.ToString(CultureInfo.InvariantCulture));
                        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port > 65535)
                            throw new ArgumentException("--remote '" + text + "'는 0~65535 포트가 아니다.");
                        options.RemotePort = port;
                        break;
                    }

                    case "--smd-from-log":
                        options.SmdFromLogPath = Value(ref i, arg, "equipment.log");
                        break;
                    case "--out":
                        options.SmdOutPath = Value(ref i, arg, "equipment.smd");
                        break;
                    case "--log-format":
                        options.LogFormatName = Value(ref i, arg, "\"예제 업체\"");
                        break;
                    case "--log-writer":
                    {
                        var writer = Value(ref i, arg, "host").ToLowerInvariant();
                        if (writer != "host" && writer != "equipment") throw new ArgumentException("--log-writer는 equipment 또는 host다('" + args[i] + "').");
                        options.LogWriterIsHost = writer == "host";
                        break;
                    }

                    case "--names":
                        options.SmdNamesPath = Value(ref i, arg, "equipment.smd");
                        break;
                    case "--formats":
                        options.LogFormatFolder = Value(ref i, arg, "log-formats");
                        break;
                    default:
                        if (arg.StartsWith("-", StringComparison.Ordinal)) throw new ArgumentException("알 수 없는 옵션 '" + arg + "'.");
                        if (options.SettingsPath.Length > 0) throw new ArgumentException("설정 파일은 하나만 준다('" + options.SettingsPath + "', '" + arg + "').");
                        options.SettingsPath = arg;
                        break;
                }
            }

            var smdOptions = new[] { "--smd-from-log", "--out", "--log-format", "--log-writer", "--names", "--formats" };
            foreach (var option in smdOptions)
                if (given.Contains(option) && options.SmdFromLogPath is null) throw new ArgumentException(option + "는 --smd-from-log와 같이 쓴다.");
            if (options.SmdFromLogPath != null)
            {
                if (options.SettingsPath.Length > 0) throw new ArgumentException("--smd-from-log는 설정 파일 없이 쓴다('" + options.SettingsPath + "'는 뺀다).");
                var other = given.FirstOrDefault(o => !smdOptions.Contains(o));
                if (other != null) throw new ArgumentException(other + "는 --smd-from-log와 같이 쓰지 않는다.");
                return options;
            }

            if (!options.Help && !options.ShowVersion && options.SettingsPath.Length == 0) throw new ArgumentException("설정 파일을 준다.");
            if (options.Strict && !options.CheckOnly) throw new ArgumentException("--strict는 --check와 같이 쓴다.");
            if (options.ReportPath != null && options.ExpectPath is null) throw new ArgumentException("--report는 --expect와 같이 쓴다.");
            if (options.RunName != null && (options.CheckOnly || options.ExpectPath != null)) throw new ArgumentException("--run은 --check나 --expect와 같이 쓰지 않는다.");
            if (options.ExpectPath != null && options.CheckOnly) throw new ArgumentException("--expect는 --check와 같이 쓰지 않는다(띄워야 본다).");
            return options;
        }
    }

    /// <summary>
    /// 창 없이 SECS 연결을 띄운다(콘솔 모드). 연결 상태와, SMD 정의와 형식이 다른 메시지를 한 줄씩 <c>output</c>에 쓴다.
    /// 취소되면 연결을 닫고 끝난다.
    /// </summary>
    public static class HeadlessRunner
    {
        public static async Task<int> RunAsync(HeadlessOptions options, TextWriter output, CancellationToken stop)
        {
            if (options is null) throw new ArgumentNullException(nameof(options));
            if (output is null) throw new ArgumentNullException(nameof(output));
            if (options.SmdFromLogPath != null) return SecsCommands.SmdFromLog(options, TextWriter.Synchronized(output));
            var console = new ConsoleLines(output);

            SimulatorSettings settings;
            var path = Path.GetFullPath(options.SettingsPath);
            try
            {
                settings = SimulatorSettings.Load(path);
            }
            catch (Exception ex)
            {
                console.Write(null, "오류", "설정을 읽지 못했다(" + path + "): " + ex.Message);
                return HeadlessExitCode.Settings;
            }

            if (options.CheckOnly) return Check(settings, path, options.Strict, console);

            // 기대 파일은 띄우기 전에 모두 읽는다(틀린 파일로 연결을 띄웠다 닫지 않게).
            List<ExpectationFile>? expectations = null;
            if (options.ExpectPath != null)
            {
                IReadOnlyList<string> expectPaths;
                try
                {
                    expectPaths = ExpectationPaths.Resolve(options.ExpectPath);
                }
                catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
                {
                    console.Write(null, "오류", "기대 파일을 찾지 못했다(" + options.ExpectPath + "): " + ex.Message);
                    return HeadlessExitCode.Settings;
                }

                if (expectPaths.Count == 0)
                {
                    console.Write(null, "오류", "기대 파일이 없다(" + ExpectationPaths.FullPath(options.ExpectPath) + "에 맞는 파일).");
                    return HeadlessExitCode.Settings;
                }

                expectations = new List<ExpectationFile>();
                foreach (var expectPath in expectPaths)
                {
                    try
                    {
                        expectations.Add(ExpectationFile.Load(expectPath));
                    }
                    catch (Exception ex)
                    {
                        console.Write(null, "오류", "기대 파일을 읽지 못했다(" + expectPath + "): " + ex.Message);
                        return HeadlessExitCode.Settings;
                    }
                }
            }

            if (options.RemotePort is int remotePort)
            {
                // 포트만 바꾼다. 설정의 토큰은 그대로 쓴다.
                settings.Remote ??= new RemoteSettings();
                settings.Remote.Enabled = true;
                settings.Remote.Port = remotePort;
            }

            console.Write(null, null, SimulatorProduct.Line + " · 설정 " + path);
            void OnLogged(object? sender, AppLogEventArgs e) => console.Write(null, e.Exception is null ? "경고" : "오류", e.Source + ": " + e.Message, e.Timestamp);
            AppLog.Logged += OnLogged;
            try
            {
                if (options.RunName != null)
                    return await RunHostAsync(settings, options, console, (host, failed) => RunScenarioAsync(options, console, stop, host)).ConfigureAwait(false);
                if (expectations is null)
                    return await RunHostAsync(settings, options, console, (host, failed) => WaitAsync(options, console, failed, stop, host)).ConfigureAwait(false);
                if (expectations.Count == 1)
                {
                    return await RunHostAsync(settings, options, console, async (host, failed) =>
                    {
                        options.Started?.Invoke(host);
                        var report = await ExecuteExpectationsAsync(expectations[0], options, host, console, stop).ConfigureAwait(false);
                        if (report is null) return HeadlessExitCode.Settings;
                        var reportFailed = options.ReportPath != null && !WriteReport(new[] { report }, options.ReportPath, console);
                        console.Write(null, null, "닫는 중…");
                        return ExitCode(report, reportFailed, failed);
                    }).ConfigureAwait(false);
                }

                return await RunExpectationSetAsync(expectations, settings, options, console, stop).ConfigureAwait(false);
            }
            finally
            {
                AppLog.Logged -= OnLogged;
            }
        }

        private static async Task<int> RunHostAsync(SimulatorSettings settings, HeadlessOptions options, ConsoleLines console, Func<SimulatorHost, bool, Task<int>> body)
        {
            SimulatorHost? host = null;
            try
            {
                try
                {
                    host = SimulatorHost.Start(settings, link =>
                    {
                        link.Scenarios.AutoStart = options.RunName is null;
                        Watch(link, console, options.Verbose, options.Verbose || options.RunName != null);
                    });
                }
                catch (Exception ex)
                {
                    console.Write(null, "오류", "띄우지 못했다: " + ex.Message);
                    return HeadlessExitCode.Settings;
                }

                var failed = Report(host, console);
                if (settings.Logs?.Enabled != false) console.Write(null, null, "기록 파일 " + settings.LogFolder());
                if (host.Remote != null)
                {
                    console.Write(null, null, host.Remote.Description);
                    host.Remote.Acted += (s, e) => console.Write(e.Device, null, "원격: " + e.Text, e.Timestamp);
                }

                if (host.RemoteError != null) console.Write(null, "경고", host.RemoteError);
                if (host.Secs.All(s => s.Link is null))
                {
                    console.Write(null, "오류", "띄운 연결이 없어 끝낸다.");
                    return HeadlessExitCode.Link;
                }

                return await body(host, failed).ConfigureAwait(false);
            }
            finally
            {
                try
                {
                    if (host != null) await host.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    console.Write(null, "오류", "연결을 닫다가: " + ex.Message);
                }
            }
        }

        private static async Task<int> WaitAsync(HeadlessOptions options, ConsoleLines console, bool failed, CancellationToken stop, SimulatorHost host)
        {
            console.Write(null, null, options.Duration is TimeSpan d
                ? d.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + "초 돌고 끝낸다(Ctrl+C로 먼저 끝낼 수 있다)."
                : options.Started != null ? "멈추라고 할 때까지 돈다." : "Ctrl+C로 끝낸다.");
            options.Started?.Invoke(host);
            try
            {
                await Task.Delay(options.Duration ?? Timeout.InfiniteTimeSpan, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Ctrl+C
            }

            console.Write(null, null, "닫는 중…");
            return failed ? HeadlessExitCode.Link : HeadlessExitCode.Ok;
        }

        /// <summary><c>--run</c>: 붙기를 기다려 시나리오를 한 번 돌리고 결과를 종료 코드로 낸다. 같은 이름이 여러 연결에 있으면 모두 돌린다.</summary>
        private static async Task<int> RunScenarioAsync(HeadlessOptions options, ConsoleLines console, CancellationToken stop, SimulatorHost host)
        {
            var name = options.RunName!.Trim();
            bool Same(string text) => string.Equals(text, name, StringComparison.OrdinalIgnoreCase);
            var all = host.Secs.Where(s => s.Link != null).SelectMany(s => s.Link!.Scenarios.Scenarios.Select(x => (Link: s.Link!, Scenario: x))).ToList();
            var chosen = all.Where(x => Same(x.Scenario.DisplayName)).ToList();
            if (chosen.Count == 0) chosen = all.Where(x => x.Scenario.Path != null && Same(Scenario.NameOf(x.Scenario.Path))).ToList();
            if (chosen.Count == 0)
            {
                console.Write(null, "오류", "시나리오 '" + name + "'가 없다. " + (all.Count == 0
                    ? "설정의 연결에 scenarioFolder를 적는다."
                    : "있는 시나리오: " + string.Join(", ", all.Select(x => x.Scenario.DisplayName).Distinct())));
                return HeadlessExitCode.Settings;
            }

            options.Started?.Invoke(host);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            if (options.Duration is TimeSpan duration) limit.CancelAfter(duration);
            var runs = await Task.WhenAll(chosen.Select(x => RunOnceAsync(x.Link, x.Scenario, limit.Token))).ConfigureAwait(false);
            console.Write(null, null, "닫는 중…");
            if (stop.IsCancellationRequested) return HeadlessExitCode.Stopped;
            if (runs.All(r => r?.State == ScenarioRunState.Done)) return HeadlessExitCode.Ok;
            if (limit.IsCancellationRequested) console.Write(null, "실패", options.Duration!.Value.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + "초 안에 끝나지 않았다.");
            return HeadlessExitCode.ExpectationFailed;
        }

        private static async Task<ScenarioRun?> RunOnceAsync(SecsLink link, Scenario scenario, CancellationToken stop)
        {
            try
            {
                while (!link.IsConnected) await Task.Delay(StepSequence.PollInterval, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return null;
            }

            var run = link.Scenarios.Start(scenario, "--run");
            if (run is null) return null;
            using (stop.Register(() => run.Stop())) await run.Completion.ConfigureAwait(false);
            return run;
        }

        /// <summary>
        /// 기대 파일 여럿을 이름 순으로 하나씩 돌린다. 파일마다 연결을 새로 띄운다(앞 파일이 주고받은 것이 뒤 파일에 섞이지 않게).
        /// 결과 파일(<c>--report</c>)에는 모두 넣는다. 멈추면(Ctrl+C) 남은 파일은 돌리지 않는다.
        /// </summary>
        private static async Task<int> RunExpectationSetAsync(IReadOnlyList<ExpectationFile> files, SimulatorSettings settings, HeadlessOptions options, ConsoleLines console, CancellationToken stop)
        {
            console.Write(null, null, "기대 파일 " + files.Count + "개를 이름 순으로 하나씩 돌린다(파일마다 연결을 새로 띄운다): " + string.Join(", ", files.Select(f => f.DisplayName)));
            var reports = new List<ExpectationReport>();
            var outcomes = new List<(string File, int Code, ExpectationReport? Report)>();
            for (var i = 0; i < files.Count; i++)
            {
                var file = files[i];
                console.Write(null, null, "── 기대 파일 " + (i + 1) + "/" + files.Count + ": " + file.DisplayName);
                ExpectationReport? report = null;
                var code = await RunHostAsync(settings, options, console, async (host, failed) =>
                {
                    options.Started?.Invoke(host);
                    report = await ExecuteExpectationsAsync(file, options, host, console, stop).ConfigureAwait(false);
                    console.Write(null, null, "닫는 중…");
                    return report is null ? HeadlessExitCode.Settings : ExitCode(report, false, failed);
                }).ConfigureAwait(false);
                outcomes.Add((file.DisplayName, code, report));

                // 돌리지 못한 파일도 결과 파일에 오류로 남긴다(보고 도구가 통과로 읽지 않게).
                var now = DateTimeOffset.Now;
                reports.Add(report ?? new ExpectationReport(file.DisplayName, now, now, "돌리지 못했다(종료 코드 " + code + ")", Array.Empty<ExpectationResult>(), stopped: true) { Product = SimulatorProduct.Name });
                if (code == HeadlessExitCode.Stopped || stop.IsCancellationRequested) break;
            }

            var passed = outcomes.Count(o => o.Code == HeadlessExitCode.Ok || o.Code == HeadlessExitCode.Link && o.Report is { Passed: true });
            console.Write(null, passed == files.Count ? null : "실패", "기대 파일 " + files.Count + "개 중 " + passed + "개 통과" +
                (outcomes.Count < files.Count ? ", " + (files.Count - outcomes.Count) + "개는 멈춰서 돌리지 않았다" : string.Empty));
            foreach (var (name, code, report) in outcomes)
                console.Write(null, code == HeadlessExitCode.Ok ? null : "실패", "  " + name + ": " + (report is { } r ? r.Summary : "돌리지 못했다(종료 코드 " + code + ")"));

            var reportFailed = options.ReportPath != null && !WriteReport(reports, options.ReportPath, console);
            var codes = outcomes.Select(o => o.Code).ToList();
            if (outcomes.Count < files.Count || codes.Contains(HeadlessExitCode.Stopped)) return HeadlessExitCode.Stopped;
            foreach (var worst in new[] { HeadlessExitCode.Settings, HeadlessExitCode.ExpectationFailed })
                if (codes.Contains(worst)) return worst;
            if (reportFailed) return HeadlessExitCode.ReportFailed;
            return codes.Any(c => c != HeadlessExitCode.Ok) ? codes.First(c => c != HeadlessExitCode.Ok) : HeadlessExitCode.Ok;
        }

        /// <summary>기대 파일 하나를 띄운 연결에 돌리고 결과 줄을 적는다. 기대 파일이 연결·SMD와 맞지 않으면 null.</summary>
        private static async Task<ExpectationReport?> ExecuteExpectationsAsync(ExpectationFile file, HeadlessOptions options, SimulatorHost host, ConsoleLines console, CancellationToken stop)
        {
            using var runner = new ExpectationRunner(file, host);
            var problems = runner.Check();
            if (problems.Count > 0)
            {
                foreach (var problem in problems) console.Write(null, "오류", "기대 파일: " + problem);
                return null;
            }

            runner.Message += (link, text) => console.Write(link, null, text);
            var limit = options.Duration is TimeSpan d && d < file.TimeoutValue ? d : file.TimeoutValue;
            console.Write(null, null, "기대 시험 " + file.DisplayName + ": SECS 단계 " + file.Secs.Count + "개, 길어도 " + DurationText.Format(limit) + " 본다(Ctrl+C로 멈춘다).");
            var report = await runner.RunAsync(options.Duration, stop).ConfigureAwait(false);
            foreach (var result in report.Results)
            {
                console.Write(result.Device.Length == 0 ? null : result.Device, result.Passed ? null : "실패", result.Summary);
                foreach (var failure in result.Failures.Skip(1)) console.Write(result.Device.Length == 0 ? null : result.Device, "실패", "  " + failure);
            }

            console.Write(null, report.Passed ? null : "실패", report.Summary);
            return report;
        }

        private static int ExitCode(ExpectationReport report, bool reportFailed, bool linkFailed)
        {
            if (report.Stopped) return HeadlessExitCode.Stopped;
            if (!report.Passed) return HeadlessExitCode.ExpectationFailed;
            if (reportFailed) return HeadlessExitCode.ReportFailed;
            return linkFailed ? HeadlessExitCode.Link : HeadlessExitCode.Ok;
        }

        /// <summary>결과 파일을 쓴다. 쓰지 못하면 오류 줄을 적고 false.</summary>
        private static bool WriteReport(IReadOnlyList<ExpectationReport> reports, string path, ConsoleLines console)
        {
            var reportPath = Path.GetFullPath(path);
            try
            {
                ExpectationReportWriter.Write(reports, reportPath);
                console.Write(null, null, (ExpectationReportWriter.IsTrx(reportPath) ? "TRX" : "JUnit XML") + " 결과 " + reportPath);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                console.Write(null, "오류", "결과 파일을 쓰지 못했다(" + reportPath + "): " + ex.Message);
                return false;
            }
        }

        private static int Check(SimulatorSettings settings, string path, bool strict, ConsoleLines console)
        {
            console.Write(null, null, "검사 " + path);
            var findings = SettingsChecker.Check(settings);
            foreach (var finding in findings)
                console.Write(finding.Link?.Name.Trim(), finding.Level == CheckLevel.Error ? "오류" : finding.Level == CheckLevel.Warning ? "경고" : "참고", finding.Message);
            var errors = findings.Count(f => f.Level == CheckLevel.Error);
            var warnings = findings.Count(f => f.Level == CheckLevel.Warning);
            console.Write(null, null, errors == 0 && warnings == 0 ? "문제 없음." : "오류 " + errors + "개, 경고 " + warnings + "개.");
            return errors == 0 && !(strict && warnings > 0) ? HeadlessExitCode.Ok : HeadlessExitCode.Settings;
        }

        /// <summary>연결마다 한 줄. 켜 둔 연결을 띄우지 못했으면 true.</summary>
        private static bool Report(SimulatorHost host, ConsoleLines console)
        {
            var failed = false;
            foreach (var runtime in host.Secs)
            {
                var settings = runtime.Settings;
                if (runtime.Link is null)
                {
                    if (settings.Enabled) failed = true;
                    console.Write(runtime.Name, settings.Enabled ? "오류" : null, (settings.Enabled ? "띄우지 못했다: " : "띄우지 않았다: ") + runtime.Error);
                    continue;
                }

                var session = settings.ToSession();
                console.Write(runtime.Name, null,
                    (settings.IsHost ? "호스트" : "장비") + " · " +
                    (session.Mode == ConnectionMode.Active ? "접속할 곳 " : "받는 곳 ") + session.Address + ":" + session.Port.ToString(CultureInfo.InvariantCulture) +
                    " · 정의 " + runtime.Link.Smd.Messages.Count + "개" +
                    (runtime.Link.Scenarios.Scenarios.Count == 0 ? string.Empty : " · 시나리오 " + runtime.Link.Scenarios.Scenarios.Count + "개(저절로 시작 " + runtime.Link.Scenarios.Scenarios.Count(s => s.IsAutomatic) + "개)"));
                foreach (var warning in runtime.Warnings) console.Write(runtime.Name, "경고", warning);
            }

            return failed;
        }

        /// <summary>
        /// 연결의 상태와, 정의와 형식이 다른 메시지와, 시나리오의 시작·끝을 적는다. <paramref name="verbose"/>면 오간 메시지를 모두,
        /// <paramref name="steps"/>면 시나리오가 끝낸 단계도 적는다.
        /// </summary>
        private static void Watch(SecsLink link, ConsoleLines console, bool verbose, bool steps)
        {
            var name = link.Name;
            link.Scenarios.Started += run => console.Write(name, null, "시나리오 " + run.Scenario.DisplayName + " 시작(" + run.Reason + ")");
            link.Scenarios.Skipped += (scenario, reason) => console.Write(name, null, "시나리오 " + scenario.DisplayName + ": 아직 돌고 있어 건너뛰었다(" + reason + ")");
            link.Scenarios.Ended += run => console.Write(name, run.State == ScenarioRunState.Failed ? "실패" : null, "시나리오 " + run.Scenario.DisplayName +
                (run.State == ScenarioRunState.Done ? " 끝(" + run.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "초)" : ": " + run.Problem));
            if (steps)
            {
                link.Scenarios.Stepped += (run, step) =>
                {
                    if (step.State == StepState.Done) console.Write(name, null, "  " + step.Number + ". " + step.Text);
                };
            }

            link.StateChanged += (l, connected, text) => console.Write(name, null, text);
            link.Message += (l, message) =>
            {
                var entry = message.Entry;
                var title = entry.DirectionText + " " + entry.SxFy + (message.Name.Length > 0 ? " " + message.Name : string.Empty);
                if (message.Differences.Count > 0)
                    console.Write(name, "경고", title + "의 형식이 SMD 정의와 다르다: " + string.Join(" / ", message.Differences));
                else if (entry.Problem != null)
                    console.Write(name, "경고", title + "의 본문을 읽지 못했다: " + entry.Problem);
                else if (verbose)
                    console.Write(name, null, title);
            };
        }
    }
}
