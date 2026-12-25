using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using NexaOps.Common;
using NexaSimulator.Configuration;
using NexaSimulator.Scenarios;
using NexaSimulator.Secs;

namespace NexaSimulator.Runtime
{
    /// <summary>설정의 SECS 연결 하나와, 띄운 결과.</summary>
    public sealed class SecsRuntime
    {
        internal SecsRuntime(SecsLinkSettings settings, SecsLink? link, string? error, IReadOnlyList<string>? warnings = null)
        {
            Settings = settings;
            Link = link;
            Error = error;
            Warnings = warnings ?? new string[0];
        }

        public SecsLinkSettings Settings { get; }

        /// <summary>띄우지 못했으면 null(<see cref="Error"/>에 이유).</summary>
        public SecsLink? Link { get; }

        public string? Error { get; }

        /// <summary>띄웠지만 알릴 것(SMD에 고칠 곳이 있다, 기록 파일을 쓰지 못한다).</summary>
        public IReadOnlyList<string> Warnings { get; }

        public string Name => Settings.Name.Trim();

        public override string ToString() => Name;
    }

    /// <summary>
    /// 설정 파일의 SECS 연결들을 창 없이 띄운 것. 콘솔 모드(<see cref="HeadlessRunner"/>)와 시험이 쓴다.
    /// 연결 하나의 실패는 그 연결의 <see cref="SecsRuntime.Error"/>에 담고 나머지를 띄운다.
    /// </summary>
    public sealed class SimulatorHost : IAsyncDisposable
    {
        private int _disposed;

        private SimulatorHost(SimulatorSettings settings, IReadOnlyList<SecsRuntime> secs)
        {
            Settings = settings;
            Secs = secs;
        }

        public SimulatorSettings Settings { get; }

        /// <summary>설정의 <c>secs:</c> 연결(설정에 적힌 차례).</summary>
        public IReadOnlyList<SecsRuntime> Secs { get; }

        /// <summary>원격 제어 서버(설정의 remote가 켜져 있고 포트를 열었으면). 못 열었으면 null이고 <see cref="RemoteError"/>에 이유.</summary>
        public RemoteControlServer? Remote { get; private set; }

        /// <summary>원격 제어를 켜려 했는데 못 켰을 때 이유.</summary>
        public string? RemoteError { get; private set; }

        /// <summary>연결을 차례로 띄운다.</summary>
        /// <param name="beforeStart">연결마다 시작하기 전에 부른다(사건을 놓치지 않게 여기서 붙인다).</param>
        public static SimulatorHost Start(SimulatorSettings settings, Action<SecsLink>? beforeStart = null)
        {
            if (settings is null) throw new ArgumentNullException(nameof(settings));
            var host = new SimulatorHost(settings, settings.Secs.Select(s => StartLink(settings, s, beforeStart)).ToList());
            if (settings.Remote is RemoteSettings remote && remote.Enabled)
            {
                try
                {
                    host.Remote = RemoteControlServer.Start(host, remote.Port, remote.Token);
                }
                catch (SocketException ex)
                {
                    // 연결은 그대로 돌린다(원격 제어만 못 쓴다).
                    host.RemoteError = "원격 제어 포트 127.0.0.1:" + KoreanText.Object(remote.Port) + " 열지 못했다: " + ex.Message;
                }
            }

            return host;
        }

        /// <summary>원격 제어를 닫고 연결을 닫는다. 한 연결에서 예외가 나도 나머지는 닫고, 예외는 모아서 끝에 던진다. 두 번 불러도 된다.</summary>
        public async ValueTask DisposeAsync()
        {
            if (System.Threading.Interlocked.Exchange(ref _disposed, 1) != 0) return;

            // 원격 요청이 닫는 연결을 건드리지 않게 먼저 닫는다.
            Remote?.Dispose();

            var errors = new List<Exception>();
            foreach (var runtime in Secs)
            {
                try
                {
                    if (runtime.Link != null) await runtime.Link.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    errors.Add(ex);
                }
            }

            if (errors.Count == 1) throw errors[0];
            if (errors.Count > 1) throw new AggregateException("연결을 닫다가 예외가 " + errors.Count + "개 났다.", errors);
        }

        /// <summary>SECS 연결 하나를 띄운다. SMD를 읽지 못하면 띄우지 않고 이유를 담는다. 포트는 연결이 스스로 열고, 못 열면 상태로 알린다.</summary>
        private static SecsRuntime StartLink(SimulatorSettings root, SecsLinkSettings settings, Action<SecsLink>? beforeStart)
        {
            if (!settings.Enabled) return new SecsRuntime(settings, null, "설정에서 꺼져 있다(enabled: false).");
            var warnings = new List<string>();
            SmdFile smd;
            var smdPath = root.Resolve(settings.SmdFile);
            if (smdPath is null)
            {
                smd = SmdFile.Create();
            }
            else
            {
                try
                {
                    smd = SmdFile.Load(smdPath);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SmdException || ex is System.Xml.XmlException)
                {
                    return new SecsRuntime(settings, null, "SMD를 읽지 못했다(" + smdPath + "): " + ex.Message);
                }

                var toFix = SmdLint.Check(smd).Count(p => !p.IsNote);
                if (toFix > 0) warnings.Add("SMD 정의에 고칠 곳이 " + toFix + "군데 있다(" + smdPath + "). 화면의 \"SMD 검사\"로 본다.");
            }

            var scenarios = new List<Scenario>();
            if (root.Resolve(settings.ScenarioFolder) is string folder)
            {
                // 시나리오가 하나라도 틀리면 띄우지 않는다. 빠진 채로 돌면 알아채기 어렵다.
                var problems = ScenarioSet.Load(folder, smd, scenarios);
                if (problems.Count > 0) return new SecsRuntime(settings, null, "시나리오에 고칠 곳이 있다. " + string.Join(" / ", problems));
            }

            SecsLogWriter? log = null;
            if (root.Logs?.Enabled != false)
            {
                log = new SecsLogWriter(root.LogFolder(), root.Logs?.KeepDays ?? LogSettings.DefaultKeepDays, settings.Name);
                log.Failed += text => AppLog.Warning("SECS " + settings.Name.Trim(), text);
            }

            var link = new SecsLink(settings, smd, log);
            link.Scenarios.Use(scenarios);
            beforeStart?.Invoke(link);
            link.Start();
            return new SecsRuntime(settings, link, null, warnings);
        }
    }
}
