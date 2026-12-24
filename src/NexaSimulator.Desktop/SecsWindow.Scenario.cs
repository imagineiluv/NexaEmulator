using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using NexaGEM.Abstractions;
using NexaOps.Common;
using NexaSimulator.Desktop.ViewModels;
using NexaSimulator.Scenarios;
using NexaSimulator.Secs;

namespace NexaSimulator.Desktop
{
    /// <summary>시나리오 탭이 창에 부탁하는 일.</summary>
    internal interface IScenarioHost
    {
        Window DialogOwner { get; }

        void Notify(NoticeLevel level, string title, string? detail = null);

        MessageBoxResult AskSave(string message);

        bool AskYesNo(string message, string title);
    }

    // 시나리오: 화면의 연결로 단계를 돌리고, 주고받은 메시지로 시나리오를 만든다.
    public partial class SecsWindow : IScenarioHost
    {
        private WindowLink _stepLink = null!;
        private ScenarioEngine _engine = null!;

        /// <summary>시나리오를 돌리는 것. 화면 스레드에서만 쓴다.</summary>
        public ScenarioEngine Scenarios => _engine;

        Window IScenarioHost.DialogOwner => DialogOwner;

        /// <summary>시나리오 폴더의 기본값.</summary>
        public static string DefaultScenarioFolder => Path.Combine(SimulatorProduct.DataFolder, "scenarios");

        void IScenarioHost.Notify(NoticeLevel level, string title, string? detail) => Notify(level, title, detail);

        MessageBoxResult IScenarioHost.AskSave(string message) => AskSave(message);

        bool IScenarioHost.AskYesNo(string message, string title) => AskYesNo(message, title);

        private void InitScenarios(string? folder)
        {
            _stepLink = new WindowLink(this);
            _engine = new ScenarioEngine(_stepLink);
            ScenarioPane.Init(this, _engine, _stepLink, folder ?? DefaultScenarioFolder, _layout);
        }

        /// <summary>받은 메시지를 시나리오에 알린다. 답을 고르기 전에 불러야 한다.</summary>
        private void TellScenarios(LogEntry entry)
        {
            if (entry.Direction == LogDirection.Received) _engine.OnReceived(_stepLink.Received.Add(entry));
        }

        private void OnLiveToScenario(object sender, RoutedEventArgs e) => MakeScenarioFromLive();

        /// <summary>
        /// 주고받은 목록에서 고른 메시지로 시나리오를 만들고 시나리오 탭에 보인다. SMD에 없는 메시지는 SMD에도 넣는다. 만들었으면 참.
        /// </summary>
        public bool MakeScenarioFromLive()
        {
            var chosen = new HashSet<object>(LiveGrid.SelectedItems.Cast<object>());
            var rows = _live.Where(chosen.Contains).ToList();
            if (rows.Count == 0) return false;
            var role = _session?.Settings.Role ?? SelectedRole();
            var added = new List<string>();
            var steps = ScenarioFromMessages.Build(
                rows.Select(r => r.Entry).ToList(),
                _live.Select(r => r.Entry).ToList(),
                role,
                _smd,
                entry =>
                {
                    var made = SmdFromLog.Build(new[] { entry }, role, _smd).File.Messages.FirstOrDefault();
                    if (made is null) return null;
                    var message = _smd.AddCopy(made, _smd.UniqueName(made.Name));
                    added.Add(message.Name);
                    return message;
                });
            if (steps.Count == 0)
            {
                Notify(NoticeLevel.Warning, "시나리오로 만들 메시지 없음.", "홀수 Function 메시지(요청, 보고) 선택 필요. 답은 요청에 맞춰 저절로 포함.");
                return false;
            }

            if (added.Count > 0)
            {
                Changed();
                RefreshMessages(_message);
            }

            ScenarioPane.AddNew(steps);
            Tabs.SelectedItem = ScenarioTab;
            Notify(NoticeLevel.Success, "시나리오 추가: 단계 " + Text(steps.Count) + "개." + (added.Count == 0 ? string.Empty : " SMD에 메시지 " + Text(added.Count) + "개 추가."),
                added.Count == 0 ? null : string.Join(", ", added));
            return true;
        }

        /// <summary>화면의 연결. 연결을 멈췄다 다시 시작해도 시나리오에는 같은 연결로 보인다.</summary>
        private sealed class WindowLink : IStepLink
        {
            private readonly SecsWindow _window;

            public WindowLink(SecsWindow window) => _window = window;

            public string Name => string.Empty;

            public bool IsConnected => _window.IsConnected;

            public string StateText => _window._stateText.Length > 0 ? _window._stateText : _window.StateText.Text;

            public EquipmentRole Role => _window._session?.Settings.Role ?? _window.SelectedRole();

            public SmdFile Smd => _window._smd;

            public ReceivedMessages Received { get; } = new ReceivedMessages();

            public async Task<SecsMessage?> SendAsync(byte stream, byte function, bool wait, Item? body, string? name = null)
            {
                var session = _window._session;
                if (session is null || !_window._connected) throw new InvalidOperationException("연결되어 있지 않다.");
                return await session.SendAsync(stream, function, wait, body, name);
            }
        }
    }
}
