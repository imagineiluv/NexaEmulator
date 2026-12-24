using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Configuration;
using NexaOps.Common;

namespace NexaEmulator.Runtime
{
    /// <summary>
    /// 콘솔 모드를 Windows 서비스로 돌린다(<c>--service</c>, 서비스 관리자가 띄운다). 시작하면 <see cref="HeadlessRunner"/>를 돌리고,
    /// 멈추면(서비스 중지·시스템 종료) 장치를 닫는다. 콘솔에 쓰던 줄은 기록 폴더의 <c>service-날짜.log</c>에 쓴다.
    /// 실행기가 스스로 끝나면(설정 오류 등) 그 종료 코드로 서비스를 멈춘다(복구 설정이 다시 띄운다).
    /// </summary>
    public sealed class HeadlessService : ServiceBase
    {
        private readonly HeadlessOptions _options;
        private CancellationTokenSource? _stop;
        private Task<int>? _run;
        private TextWriter? _log;
        private int _stopping;

        public HeadlessService(HeadlessOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            ServiceName = options.ServiceName;
            CanStop = true;
            CanShutdown = true;
            CanPauseAndContinue = false;
            AutoLog = true;
        }

        /// <summary>실행기가 쓰는 기록 파일 경로(시작한 뒤).</summary>
        public string? LogPath { get; private set; }

        /// <summary>실행기가 끝나면 끝나는 작업(시험용).</summary>
        internal Task<int>? Running => _run;

        /// <summary>실행기가 스스로 끝났을 때 서비스를 멈추는 방법(시험이 바꾼다).</summary>
        internal Action<HeadlessService>? StopSelf { get; set; }

        protected override void OnStart(string[] args) => Begin();

        protected override void OnStop() => End();

        protected override void OnShutdown() => End();

        /// <summary>기록 파일을 열고 실행기를 띄운다(바로 돌아온다).</summary>
        internal void Begin()
        {
            LogPath = Path.Combine(LogFolder(_options.SettingsPath), "service-" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            var stream = new FileStream(LogPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            _log = TextWriter.Synchronized(new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true });
            _log.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " 서비스 " + ServiceName + " 시작: " + EmulatorProduct.Line);
            _stop = new CancellationTokenSource();
            var log = _log;
            _run = Task.Run(() => HeadlessRunner.RunAsync(_options, log, _stop.Token));
            _run.ContinueWith(t =>
            {
                if (Volatile.Read(ref _stopping) != 0) return;
                ExitCode = t.Status == TaskStatus.RanToCompletion ? t.Result : 1;
                log.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " 실행기가 스스로 끝났다(종료 코드 " +
                              ExitCode.ToString(CultureInfo.InvariantCulture) + "). 서비스를 멈춘다." + (t.Exception != null ? " " + t.Exception.GetBaseException().Message : string.Empty));
                (StopSelf ?? (s => s.Stop()))(this);
            }, TaskScheduler.Default);
        }

        /// <summary>실행기에 멈추라고 알리고 끝날 때까지(최대 60초) 기다린 뒤 기록 파일을 닫는다.</summary>
        internal void End()
        {
            if (Interlocked.Exchange(ref _stopping, 1) != 0) return;
            _stop?.Cancel();
            var run = _run;
            if (run != null)
            {
                try
                {
                    if (!run.Wait(TimeSpan.FromSeconds(60))) _log?.WriteLine("60초 안에 닫지 못했다. 그대로 끝낸다.");
                }
                catch (AggregateException ex)
                {
                    _log?.WriteLine("닫다가 오류: " + ex.GetBaseException().Message);
                }
            }

            _log?.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " 서비스 " + ServiceName + " 멈춤.");
            _log?.Dispose();
            _log = null;
        }

        /// <summary>설정의 기록 폴더. 설정을 읽지 못하면 설정 파일 폴더 아래 logs.</summary>
        internal static string LogFolder(string settingsPath)
        {
            var full = Path.GetFullPath(settingsPath);
            try
            {
                return EmulatorSettings.Load(full).LogFolder();
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                return Path.Combine(Path.GetDirectoryName(full) ?? ".", "logs");
            }
        }
    }

    /// <summary>서비스 설치·제거에 쓰는 sc.exe 명령(관리자 권한이 필요하다).</summary>
    public static class ServiceCommands
    {
        public const string DefaultName = "NexaEmulator";

        private static readonly Regex ValidName = new Regex("^[A-Za-z0-9_.-]{1,80}$", RegexOptions.CultureInvariant);

        public static bool IsValidName(string? name) => name != null && ValidName.IsMatch(name);

        /// <summary>설치 명령들: 만들기(LocalService 계정, 자동 시작 지연), 설명, 실패하면 다시 띄우기.</summary>
        public static IReadOnlyList<string> Install(string exePath, HeadlessOptions options)
        {
            var settings = Path.GetFullPath(options.SettingsPath);
            var command = Quote(exePath) + " --service " + Quote(settings) + " --service-name " + options.ServiceName +
                          (options.RemotePort.HasValue ? " --remote " + options.RemotePort.Value.ToString(CultureInfo.InvariantCulture) : string.Empty) +
                          (options.Verbose ? " --verbose" : string.Empty);
            return new[]
            {
                "create " + options.ServiceName + " binPath= " + Quote(command) + " obj= " + Quote(ServiceAccess.Account) + " start= delayed-auto DisplayName= " + Quote("NexaEmulator (" + options.ServiceName + ")"),
                "description " + options.ServiceName + " " + Quote("설비 쪽 PLC 에뮬레이터 콘솔 모드: " + settings),
                "failure " + options.ServiceName + " reset= 86400 actions= restart/5000/restart/5000/restart/60000",
            };
        }

        public static IReadOnlyList<string> Uninstall(string name) => new[] { "stop " + name, "delete " + name };

        /// <summary>sc.exe 인자에 넣을 따옴표. 안쪽 따옴표는 \"로.</summary>
        internal static string Quote(string text) => "\"" + text.Replace("\"", "\\\"") + "\"";

        /// <summary>콘솔 모드의 <c>--install-service</c>·<c>--uninstall-service</c>. sc.exe를 차례로 돌리고 종료 코드를 돌려준다.</summary>
        public static int Run(HeadlessOptions options, string exePath, TextWriter output, Func<string, (int ExitCode, string Output)>? runSc = null)
        {
            runSc ??= RunSc;
            var install = options.InstallService;
            EmulatorSettings? settings = null;
            if (install)
            {
                var path = Path.GetFullPath(options.SettingsPath);
                try
                {
                    settings = EmulatorSettings.Load(path);
                }
                catch (Exception ex)
                {
                    output.WriteLine("설정을 읽지 못해 설치하지 않았다(" + path + "): " + ex.Message);
                    return HeadlessExitCode.Settings;
                }

                if (!CheckReadable(exePath, path, settings, output)) return HeadlessExitCode.Service;
            }

            var commands = install ? Install(exePath, options) : Uninstall(options.ServiceName);
            for (var i = 0; i < commands.Count; i++)
            {
                var (code, text) = runSc(commands[i]);
                var stopStep = !install && i == 0;
                if (code == 0 || stopStep && code == 1062)
                {
                    continue; // 1062: 서비스가 돌고 있지 않다(멈출 것이 없다).
                }

                output.WriteLine("sc.exe " + commands[i].Split(' ')[0] + " 실패(" + code.ToString(CultureInfo.InvariantCulture) + "): " + text.Trim());
                if (code == 5) output.WriteLine("관리자 권한이 필요하다. 관리자 PowerShell에서 다시 실행한다.");
                if (stopStep) continue; // 멈추지 못해도 지우기는 해 본다.
                return HeadlessExitCode.Service;
            }

            if (install)
            {
                output.WriteLine("서비스 " + options.ServiceName + "를 설치했다(LocalService 계정, 자동 시작, 지연). 지금 시작: sc.exe start " + options.ServiceName);
                if (settings!.Resolve(settings.Logs?.Folder) is null)
                {
                    output.WriteLine(@"logs.folder가 비어 있어 기록은 LocalService 프로필 아래(%WINDIR%\ServiceProfiles\LocalService\AppData\Local\NexaEmulator\logs)에 남는다.");
                    return HeadlessExitCode.Ok;
                }

                var logs = settings.LogFolder();
                try
                {
                    ServiceAccess.GrantModify(logs);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException || ex is InvalidOperationException)
                {
                    output.WriteLine("기록 폴더에 LocalService 쓰기 권한을 주지 못했다(" + ex.Message + "). 시작하기 전에 직접 준다:");
                    output.WriteLine("  icacls " + Quote(logs) + " /grant \"*" + ServiceAccess.AccountSid + ":(OI)(CI)M\"");
                    return HeadlessExitCode.Service;
                }

                output.WriteLine("콘솔 줄은 기록 폴더의 service-날짜.log에 남는다(LocalService에 쓰기 권한을 주었다): " + logs);
            }
            else
            {
                output.WriteLine("서비스 " + options.ServiceName + "를 지웠다.");
            }

            return HeadlessExitCode.Ok;
        }

        /// <summary>서비스 계정이 읽지 못할 파일이 있으면 알리고 false. 읽기 권한은 사용자가 정할 일이라 대신 주지 않는다.</summary>
        private static bool CheckReadable(string exePath, string settingsPath, EmulatorSettings settings, TextWriter output)
        {
            var blocked = ServiceAccess.FilesToRead(exePath, settingsPath, settings).Where(f => !ServiceAccess.CanRead(f)).ToList();
            if (blocked.Count == 0) return true;
            output.WriteLine("서비스는 LocalService 계정으로 도는데, 이 계정이 읽지 못하는 파일이 " + blocked.Count + "개 있어 설치하지 않았다:");
            foreach (var file in blocked.Take(5)) output.WriteLine("  " + file);
            if (blocked.Count > 5) output.WriteLine("  … 외 " + (blocked.Count - 5) + "개");
            output.WriteLine(@"사용자 폴더나 네트워크가 아닌 곳(예: C:\Nexa)으로 옮기거나, 폴더에 읽기 권한을 준 뒤 다시 설치한다:");
            foreach (var folder in blocked.Select(f => Path.GetDirectoryName(f)!).Distinct(StringComparer.OrdinalIgnoreCase))
                output.WriteLine("  icacls " + Quote(folder) + " /grant \"*" + ServiceAccess.AccountSid + ":(OI)(CI)RX\"");
            return false;
        }

        private static (int, string) RunSc(string arguments)
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), arguments)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage),
                StandardErrorEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage),
            };
            using var process = Process.Start(start)!;
            var text = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit();
            return (process.ExitCode, text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty);
        }
    }
}
