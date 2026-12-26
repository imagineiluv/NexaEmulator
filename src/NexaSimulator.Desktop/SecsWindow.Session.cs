using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using NexaGEM.Abstractions;
using NexaGEM.Abstractions.Exceptions;
using NexaOps.Common;
using NexaOps.Common.Wpf;
using NexaSimulator.Desktop.ViewModels;
using NexaSimulator.Secs;

namespace NexaSimulator.Desktop
{
    /// <summary>SECS 창: 연결, 보내기, 주고받은 메시지.</summary>
    public partial class SecsWindow
    {
        /// <summary>주고받은 메시지 목록에 이만큼만 둔다(기록 파일에는 모두 남는다).</summary>
        private const int MaxLiveRows = 5000;

        /// <summary>응답 지연으로 적을 수 있는 가장 큰 값(10분).</summary>
        private const int MaxReplyDelayMs = 600000;

        private readonly ObservableCollection<SecsLogRow> _live = new ObservableCollection<SecsLogRow>();
        private SecsSession? _session;
        private bool _connected;
        private string _stateText = string.Empty;
        private int _sentCount;
        private int _receivedCount;

        /// <summary>주고받은 메시지 가운데 SMD 정의와 구조가 달랐던 것의 수.</summary>
        private int _differentCount;

        /// <summary>구조가 다르다고 이미 알린 메시지(방향과 SxFy). 같은 것을 되풀이해 알리지 않는다.</summary>
        private readonly HashSet<string> _toldDifferent = new HashSet<string>();

        /// <summary>HSMS가 연결되어 있는지(Selected).</summary>
        public bool IsConnected => _session is not null && _connected;

        /// <summary>연결을 시작했는지(기다리는 중도 참).</summary>
        public bool IsStarted => _session is not null;

        /// <summary>주고받은 메시지 목록의 줄 수.</summary>
        public int LiveCount => _live.Count;

        private void InitSession()
        {
            var defaults = new SecsSessionSettings();
            RoleBox.SelectedIndex = _layout["secs.role"] == "host" ? 1 : 0;
            ModeBox.SelectedIndex = _layout["secs.mode"] == "active" ? 1 : 0;
            AddressBox.Text = _layout["secs.address"] ?? defaults.Address;
            PortBox.Text = _layout["secs.port"] ?? Text(defaults.Port);
            DeviceIdBox.Text = _layout["secs.device"] ?? Text(defaults.DeviceId);
            T3Box.Text = _layout["secs.t3"] ?? Text(defaults.T3);
            T5Box.Text = _layout["secs.t5"] ?? Text(defaults.T5);
            T6Box.Text = _layout["secs.t6"] ?? Text(defaults.T6);
            T7Box.Text = _layout["secs.t7"] ?? Text(defaults.T7);
            T8Box.Text = _layout["secs.t8"] ?? Text(defaults.T8);
            LinkTestBox.Text = _layout["secs.linktest"] ?? Text(defaults.LinkTest);
            AutoReplyBox.SelectedIndex = _layout["secs.autoreply"] == "marked" ? 1 : _layout["secs.autoreply"] == "off" ? 2 : 0;
            S1F13Box.IsChecked = _layout["secs.s1f13"] == "1";
            ReplyDelayBox.Text = _layout["secs.replydelay"] ?? "0";
            ReplyFaultBox.SelectedIndex = int.TryParse(_layout["secs.replyfault"], NumberStyles.None, CultureInfo.InvariantCulture, out var fault) && fault < ReplyFaultBox.Items.Count ? fault : 0;
            HoldSelectBox.IsChecked = _layout["secs.holdselect"] == "1";
            MoreBox.IsChecked = _layout["secs.more"] == "1";
            _linkOpen = _layout["secs.link"] is string link ? link == "1" : (bool?)null;
            ShowMore();
            ShowFaultChips();
            // 두 칸의 비율로 기억한다. 높이로 기억하면 창을 줄였을 때 아래가 잘린다. 0.4.x가 적은 높이(secs.live)는 쓰지 않는다.
            if (double.TryParse(_layout["secs.liveshare"], NumberStyles.Float, CultureInfo.InvariantCulture, out var share) && share > 0.05 && share < 0.95)
            {
                EditorRow.Height = new GridLength(1 - share, GridUnitType.Star);
                LiveRow.Height = new GridLength(share, GridUnitType.Star);
            }

            if (double.TryParse(_layout["secs.livebody"], NumberStyles.Float, CultureInfo.InvariantCulture, out var width) && width >= LiveBodyColumn.MinWidth)
                LiveBodyColumn.Width = new GridLength(Math.Min(width, 900));

            LiveGrid.ItemsSource = _live;
            ShowLiveFile();
            ShowState();
        }

        private void SaveSessionLayout()
        {
            _layout["secs.role"] = RoleBox.SelectedIndex == 1 ? "host" : "equipment";
            _layout["secs.mode"] = ModeBox.SelectedIndex == 1 ? "active" : "passive";
            _layout["secs.address"] = AddressBox.Text.Trim();
            _layout["secs.port"] = PortBox.Text.Trim();
            _layout["secs.device"] = DeviceIdBox.Text.Trim();
            _layout["secs.t3"] = T3Box.Text.Trim();
            _layout["secs.t5"] = T5Box.Text.Trim();
            _layout["secs.t6"] = T6Box.Text.Trim();
            _layout["secs.t7"] = T7Box.Text.Trim();
            _layout["secs.t8"] = T8Box.Text.Trim();
            _layout["secs.linktest"] = LinkTestBox.Text.Trim();
            _layout["secs.autoreply"] = AutoReplyBox.SelectedIndex == 1 ? "marked" : AutoReplyBox.SelectedIndex == 2 ? "off" : "all";
            _layout["secs.s1f13"] = S1F13Box.IsChecked == true ? "1" : "0";
            _layout["secs.replydelay"] = ReplyDelay() is TimeSpan delay ? Text((int)delay.TotalMilliseconds) : null;
            _layout["secs.replyfault"] = Text(Math.Max(ReplyFaultBox.SelectedIndex, 0));
            _layout["secs.holdselect"] = HoldSelectBox.IsChecked == true ? "1" : "0";
            _layout["secs.more"] = MoreBox.IsChecked == true ? "1" : "0";
            _layout["secs.link"] = _linkOpen is bool open ? open ? "1" : "0" : null;
            var rows = EditorRow.ActualHeight + LiveRow.ActualHeight;
            if (rows > 0) _layout["secs.liveshare"] = Math.Round(LiveRow.ActualHeight / rows, 3).ToString(CultureInfo.InvariantCulture);
            _layout["secs.livebody"] = Math.Round(LiveBodyColumn.ActualWidth).ToString(CultureInfo.InvariantCulture);
        }

        private EquipmentRole SelectedRole() => RoleBox.SelectedIndex == 1 ? EquipmentRole.Host : EquipmentRole.Equipment;

        private AutoReplyMode SelectedAutoReply() =>
            AutoReplyBox.SelectedIndex == 1 ? AutoReplyMode.Marked : AutoReplyBox.SelectedIndex == 2 ? AutoReplyMode.Off : AutoReplyMode.All;

        /// <summary>칸에 적힌 연결 설정. 수가 아닌 칸이 있으면 까닭을 적은 예외를 던진다.</summary>
        private SecsSessionSettings ReadSettings()
        {
            var settings = new SecsSessionSettings
            {
                Role = SelectedRole(),
                Mode = ModeBox.SelectedIndex == 1 ? ConnectionMode.Active : ConnectionMode.Passive,
                Address = AddressBox.Text.Trim(),
                Port = Number(PortBox, "포트"),
                T3 = Number(T3Box, "T3"),
                T5 = Number(T5Box, "T5"),
                T6 = Number(T6Box, "T6"),
                T7 = Number(T7Box, "T7"),
                T8 = Number(T8Box, "T8"),
                LinkTest = Number(LinkTestBox, "링크 테스트 간격"),
                SendS1F13 = S1F13Box.IsChecked == true,
            };
            if (!ushort.TryParse(DeviceIdBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var device))
                throw new ArgumentException("Device ID는 0~65535 사이의 수여야 한다.");
            settings.DeviceId = device;
            var problem = settings.Problem();
            if (problem is not null) throw new ArgumentException(problem);
            return settings;
        }

        private static int Number(TextBox box, string name)
        {
            if (int.TryParse(box.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)) return value;
            throw new ArgumentException(name + "에는 수를 적는다.");
        }

        // ───── 연결 ─────

        private void OnConnect(object sender, RoutedEventArgs e)
        {
            if (_session is null) StartSession();
            else StopSession();
        }

        /// <summary>칸에 적힌 설정으로 연결을 시작한다. 설정이 틀리면 알리고 거짓을 돌려준다.</summary>
        public bool StartSession()
        {
            if (_session is not null) return true;
            SecsSessionSettings settings;
            try
            {
                settings = ReadSettings();
            }
            catch (ArgumentException ex)
            {
                Notify(NoticeLevel.Error, "연결 설정이 틀렸다.", ex.Message);
                return false;
            }

            var session = new SecsSession(settings);
            // 통신 스레드에서 오는 사건이다. 화면 스레드로 넘기고, 그사이 멈췄으면 버린다.
            session.StateChanged += (connected, text) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ReferenceEquals(_session, session)) OnSessionState(connected, text);
            }));
            // 오간 메시지는 멈춘 뒤에 도착해도 남긴다(실제로 오간 것이다). 창을 닫은 뒤에만 버린다.
            session.Message += entry => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_closed) return;
                AddLive(entry, settings.Role);
                if (ReferenceEquals(_session, session)) TellScenarios(entry);
            }));
            session.NoReply += systemBytes => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_closed) MarkNoReply(systemBytes, settings.T3);
            }));
            // SMD는 화면 스레드에서만 만지므로 답도 화면 스레드에서 고른다. 도는 시나리오가 답할 것이 있으면 그것이 먼저다.
            session.ReplyPicker = async request =>
            {
                var picked = await Dispatcher.InvokeAsync(() => ReferenceEquals(_session, session)
                    ? (Reply: _engine.AnswerFor(request) ?? ReplyFinder.Find(_smd, request, settings.Role, SelectedAutoReply()), Delay: ReplyFinder.DelayFor(_smd, request, settings.Role))
                    : (Reply: (SecsMessage?)null, Delay: TimeSpan.Zero)).Task.ConfigureAwait(false);
                // 그 요청의 정의에 적힌 응답 지연. 연결 설정의 응답 지연은 세션이 더한다.
                if (picked.Reply is not null && picked.Delay > TimeSpan.Zero) await Task.Delay(picked.Delay).ConfigureAwait(false);
                return picked.Reply;
            };

            session.ReplyDelay = ReplyDelay() ?? TimeSpan.Zero;
            session.ReplyFault = SelectedReplyFault();
            session.HoldSelect = HoldSelectBox.IsChecked == true;
            _session = session;
            _connected = false;
            _stateText = string.Empty;
            _toldDifferent.Clear();
            NoticeBar.Hide();
            session.Start();
            ShowState();
            return true;
        }

        /// <summary>연결을 멈춘다.</summary>
        public void StopSession()
        {
            var session = _session;
            if (session is null) return;
            _session = null;
            _connected = false;
            _stateText = string.Empty;
            _engine.StopAll("연결을 멈췄다.");
            // 기다리지 않는다. 멈추는 중의 예외는 세션이 삼킨다.
            _ = session.DisposeAsync().AsTask();
            ShowState();
            Notify(NoticeLevel.Info, "연결을 멈췄다.");
        }

        private void OnSessionState(bool connected, string text)
        {
            // 연결된 채로 오는 말은 문제 보고다(S1F13에 답이 없다, 자동으로 답하지 못했다).
            var problem = connected && _connected;
            var changed = connected != _connected;
            _connected = connected;
            if (changed) _engine.OnConnected(connected);
            if (problem)
            {
                Notify(NoticeLevel.Warning, text);
                return;
            }

            if (text == _stateText && !changed) return;
            _stateText = text;
            ShowState();
            Notify(text.StartsWith("포트 ", StringComparison.Ordinal) ? NoticeLevel.Warning : NoticeLevel.Info, text);
        }

        private void ShowState()
        {
            var started = _session is not null;
            foreach (var box in new Control[] { RoleBox, ModeBox, AddressBox, PortBox, DeviceIdBox, T3Box, T5Box, T6Box, T7Box, T8Box, LinkTestBox, S1F13Box })
                box.IsEnabled = !started;

            ConnectText.Text = started ? "연결 중지" : "연결 시작";
            ConnectIcon.Text = started ? "\uE71A" : "\uE768";
            System.Windows.Automation.AutomationProperties.SetName(ConnectButton, ConnectText.Text);
            StateText.Text = !started ? "연결 안 함" : _connected ? "연결됨" : "연결 중";
            StateDot.SetResourceReference(Shape.FillProperty, !started ? "Nx.TextSubtle" : _connected ? "Nx.Success" : "Nx.Warning");
            DropButton.IsEnabled = started && _connected;
            ShowLiveTools();
            StateDetailText.ToolTip = started && _stateText.Length > 0 ? _stateText : null;
            ShowLinkFields();
            ShowLinkSummary();
            ShowSendHint();
            ScenarioPane.ShowRun();
            _sendLog?.ShowState();
        }

        /// <summary>옆 칸이 이보다 낮으면 연결 설정을 스스로 접어 메시지 목록에 자리를 준다.</summary>
        private const double RoomySideHeight = 560;

        /// <summary>사람이 연결 설정을 펴거나 접은 것. 건드리지 않았으면 null이고 창 높이를 따른다.</summary>
        private bool? _linkOpen;

        /// <summary>연결 설정 칸을 펴고 접는다. 연결하는 동안에는 바꿀 수 없으므로 늘 접는다(위의 요약 두 줄이 대신 보인다).</summary>
        private void ShowLinkFields()
        {
            var open = _session is null && (_linkOpen ?? (SidePanel.ActualHeight <= 0 || SidePanel.ActualHeight >= RoomySideHeight));
            LinkFoldBox.IsChecked = open;
            LinkFoldBox.Visibility = _session is null ? Visibility.Visible : Visibility.Collapsed;
            ConnectionFields.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnLinkFoldChanged(object sender, RoutedEventArgs e)
        {
            _linkOpen = LinkFoldBox.IsChecked == true;
            ShowLinkFields();
        }

        private void OnSideSizeChanged(object sender, SizeChangedEventArgs e)
        {
            // 칸에 적는 중에는 접지 않는다.
            if (e.HeightChanged && !ConnectionFields.IsKeyboardFocusWithin) ShowLinkFields();
        }

        /// <summary>연결 요약: 역할과 방식, 주소·포트·Device ID. 옆 칸과 상태 줄에 보인다.</summary>
        private void ShowLinkSummary()
        {
            var title = (SelectedRole() == EquipmentRole.Host ? "호스트" : "장비") + " · " + (ModeBox.SelectedIndex == 1 ? "Active" : "Passive");
            var endpoint = AddressBox.Text.Trim() + ":" + PortBox.Text.Trim();
            LinkTitleText.Text = title;
            LinkEndpointText.Text = endpoint + " · ID " + DeviceIdBox.Text.Trim();
            StateDetailText.Text = StateText.Text + " · " + title + " (" + endpoint + ")";
        }

        private void OnModeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_loading) ShowLinkSummary();
        }

        private void OnEndpointChanged(object sender, TextChangedEventArgs e)
        {
            if (!_loading) ShowLinkSummary();
        }

        private void OnRoleChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            ShowLinkSummary();
            RefreshMessages(null);
            _sendLog?.SmdChanged();
            ScenarioPane.SmdChanged();
        }

        private void OnAutoReplyChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_loading) ShowSendHint();
        }

        // ───── 보내기 ─────

        private async void OnSend(object sender, RoutedEventArgs e) => await SendSelectedAsync();

        /// <summary>고른 메시지를 보낸다. 결과는 알림으로 보인다.</summary>
        public async Task SendSelectedAsync()
        {
            var message = _message;
            var session = _session;
            if (message is null) return;
            if (session is null || !_connected)
            {
                Notify(NoticeLevel.Warning, "연결되어 있지 않다.", "먼저 '연결 시작'을 누르고 상대가 붙기를 기다린다.");
                return;
            }

            if (!ApplyPendingBodyText())
            {
                Notify(NoticeLevel.Error, message.SxFy + " " + message.Name + "을 보내지 못했다.", EditorErrorText.Text);
                return;
            }

            Item? body;
            try
            {
                body = message.Body?.ToItem(sending: true);
                ShowEditorError(null);
            }
            catch (SmdException ex)
            {
                ShowEditorError(ex.Message);
                Notify(NoticeLevel.Error, message.SxFy + " " + message.Name + "을 보내지 못했다.", ex.Message);
                return;
            }

            await SendAndTellAsync(session, message.SxFy + " " + message.Name, message.Stream, message.Function, message.Wait, body, message.Name);
            ShowSendHint();
        }

        /// <summary>보내고 결과를 알린다. 보내지 못한 까닭도 알림으로 보인다.</summary>
        private async Task SendAndTellAsync(SecsSession session, string what, byte stream, byte function, bool wait, Item? body, string? name)
        {
            try
            {
                var reply = await session.SendAsync(stream, function, wait, body, name);
                if (reply is null) Notify(NoticeLevel.Info, what + "을 보냈다.");
                else if (reply.Function == 0) Notify(NoticeLevel.Warning, what + "을 보냈고, 상대가 S" + reply.Stream + "F0(중단)으로 답했다.");
                else Notify(NoticeLevel.Info, what + "을 보냈고 S" + reply.Stream + "F" + reply.Function + "을 받았다.");
            }
            catch (InvalidOperationException ex)
            {
                Notify(NoticeLevel.Warning, what + "을 보내지 못했다.", ex.Message);
            }
            catch (OperationCanceledException)
            {
                Notify(NoticeLevel.Warning, what + ": 연결을 멈춰서 그만뒀다.");
            }
            catch (SecsTimeoutException ex) when (SecsSession.IsNoReply(ex))
            {
                // 요청은 이미 나갔다. 보내지 못했다고 하면 같은 명령을 다시 보내게 된다.
                Notify(NoticeLevel.Warning, what + " 답 없음.", "T3 " + session.Settings.T3 + "초 지남. 상대 상태 확인.");
            }
            catch (Exception ex) when (ex is SecsException || ex is System.IO.IOException || ex is ObjectDisposedException)
            {
                Notify(NoticeLevel.Error, what + "을 보내지 못했다.", SecsSession.Explain(ex));
            }
        }

        // ───── 통신 이상 흉내 ─────

        /// <summary>칸에 적힌 응답 지연. 비었으면 0이고, 수가 아니거나 범위를 벗어나면 null.</summary>
        private TimeSpan? ReplyDelay()
        {
            var text = ReplyDelayBox.Text.Trim();
            if (text.Length == 0) return TimeSpan.Zero;
            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var ms) && ms <= MaxReplyDelayMs ? TimeSpan.FromMilliseconds(ms) : (TimeSpan?)null;
        }

        private void OnReplyDelayChanged(object sender, TextChangedEventArgs e)
        {
            if (_loading) return;
            var delay = ReplyDelay();
            if (delay is null)
            {
                Notify(NoticeLevel.Info, "응답 지연은 0~" + Text(MaxReplyDelayMs) + " 사이의 수(밀리초)다. 고칠 때까지 앞의 값을 쓴다.");
                return;
            }

            if (_session is not null) _session.ReplyDelay = delay.Value;
            ShowFaultChips();
            Notify(NoticeLevel.Info, delay.Value == TimeSpan.Zero ? "자동 응답을 바로 보낸다." : "자동 응답을 " + Text((int)delay.Value.TotalMilliseconds) + "ms 늦춘다.");
        }

        private ReplyFault SelectedReplyFault() => (ReplyFault)Math.Max(ReplyFaultBox.SelectedIndex, 0);

        private void OnReplyFaultChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            var fault = SelectedReplyFault();
            if (_session is not null) _session.ReplyFault = fault;
            ShowFaultChips();
            Notify(NoticeLevel.Info, fault == ReplyFault.None ? "자동 응답을 바르게 보낸다."
                : fault == ReplyFault.WrongSystemBytes ? "자동 응답을 틀린 SystemBytes로 보낸다."
                : "자동 응답 대신 " + fault + "을 보낸다.");
        }

        private void OnHoldSelectChanged(object sender, RoutedEventArgs e)
        {
            var hold = HoldSelectBox.IsChecked == true;
            if (_session is not null) _session.HoldSelect = hold;
            ShowFaultChips();
            Notify(NoticeLevel.Info, hold ? "다음 연결부터 Select를 하지 않는다. 지금 연결은 그대로다('끊기'를 누르면 바로 본다)." : "다음 연결부터 Select를 한다.");
        }

        private void OnMoreChanged(object sender, RoutedEventArgs e) => ShowMore();

        /// <summary>덜 쓰는 설정(타이머, 통신 이상 흉내)을 펴거나 접는다.</summary>
        private void ShowMore() => MorePanel.Visibility = MoreBox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        /// <summary>켜 둔 통신 이상을 칩으로 보인다. 설정을 접어 두어도 켜져 있는 것을 잊지 않게 한다.</summary>
        private void ShowFaultChips()
        {
            var delay = ReplyDelay();
            DelayChip.Visibility = delay is TimeSpan wait && wait > TimeSpan.Zero ? Visibility.Visible : Visibility.Collapsed;
            if (delay is TimeSpan shown) DelayChipText.Text = "응답 지연 " + Text((int)shown.TotalMilliseconds) + "ms";
            var fault = ReplyFaultBox.SelectedIndex > 0 ? (ReplyFaultBox.SelectedItem as ComboBoxItem)?.Content as string : null;
            FaultChip.Visibility = fault is null ? Visibility.Collapsed : Visibility.Visible;
            FaultChipText.Text = fault is null ? string.Empty : "틀린 응답: " + fault;
            HoldChip.Visibility = HoldSelectBox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>오늘의 기록 파일. 이름만 보이고 전체 경로는 풍선 도움말에 둔다.</summary>
        private void ShowLiveFile()
        {
            var path = _logWriter.PathFor(DateTime.Now);
            LiveFileText.Text = "기록 파일: " + System.IO.Path.GetFileName(path);
            LiveFileText.ToolTip = path;
        }

        private void OnOpenLogFolder(object sender, RoutedEventArgs e)
        {
            try
            {
                System.IO.Directory.CreateDirectory(_logWriter.Folder);
                System.Diagnostics.Process.Start(_logWriter.Folder);
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is System.ComponentModel.Win32Exception)
            {
                Notify(NoticeLevel.Warning, "기록 폴더를 열지 못했다.", ex.Message);
            }
        }

        private void OnDrop(object sender, RoutedEventArgs e) => DropConnection();

        /// <summary>지금 연결을 끊는다. 멈추지는 않아서 곧 다시 붙는다. 연결이 없으면 거짓.</summary>
        public bool DropConnection()
        {
            if (_session?.Drop() != true) return false;
            Notify(NoticeLevel.Info, "연결을 끊었다. 멈추지 않았으므로 곧 다시 붙는다.");
            return true;
        }

        // ───── 주고받은 메시지를 다시 쓰기 ─────

        private void ShowLiveTools()
        {
            var row = LiveGrid.SelectedItem as SecsLogRow;
            var readable = row is not null && row.Entry.Problem is null;
            ResendButton.IsEnabled = readable && _session is not null && _connected;
            LiveToSmdButton.IsEnabled = readable;
            LiveToScenarioButton.IsEnabled = LiveGrid.SelectedItems.Count > 0;
        }

        private void OnLiveMenuOpened(object sender, RoutedEventArgs e)
        {
            ResendMenuItem.IsEnabled = ResendButton.IsEnabled;
            LiveToSmdMenuItem.IsEnabled = LiveToSmdButton.IsEnabled;
            LiveToScenarioMenuItem.IsEnabled = LiveToScenarioButton.IsEnabled;
            LiveToViewerMenuItem.IsEnabled = _live.Count > 0;
        }

        private async void OnResend(object sender, RoutedEventArgs e) => await ResendSelectedAsync();

        /// <summary>주고받은 목록에서 고른 메시지를 그대로 다시 보낸다(받은 메시지도 이쪽에서 보낸다).</summary>
        public async Task ResendSelectedAsync()
        {
            var session = _session;
            if (!(LiveGrid.SelectedItem is SecsLogRow row) || row.Entry.Problem is not null) return;
            if (session is null || !_connected)
            {
                Notify(NoticeLevel.Warning, "연결되어 있지 않다.", "먼저 '연결 시작'을 누르고 상대가 붙기를 기다린다.");
                return;
            }

            var entry = row.Entry;
            var what = ("S" + entry.Stream + "F" + entry.Function + " " + row.Name).Trim();
            await SendAndTellAsync(session, what, entry.Stream, entry.Function, entry.Wait, entry.Body?.Item, row.Name.Length == 0 ? null : row.Name);
        }

        private void OnLiveToSmd(object sender, RoutedEventArgs e) => AddSelectedLiveToSmd();

        /// <summary>주고받은 목록에서 고른 메시지를 SMD의 새 정의로 넣는다. 넣었으면 참.</summary>
        public bool AddSelectedLiveToSmd()
        {
            if (!(LiveGrid.SelectedItem is SecsLogRow row) || row.Entry.Problem is not null) return false;
            var made = SmdFromLog.Build(new[] { row.Entry }, SelectedRole(), _smd).File.Messages.FirstOrDefault();
            if (made is null)
            {
                Notify(NoticeLevel.Warning, "이 메시지로는 정의를 만들지 못했다.");
                return false;
            }

            var added = _smd.AddCopy(made, _smd.UniqueName(made.Name));
            AfterMessageAdded(added, added.SxFy + " " + added.Name + "을 SMD에 넣었다. 이름과 값을 확인한다.");
            return true;
        }

        /// <summary>보내기 단추 옆의 설명. 고른 메시지를 지금 보낼 수 있는지와 보내면 어떻게 되는지.</summary>
        private void ShowSendHint()
        {
            var message = _message;
            var connected = IsConnected;
            SendButton.IsEnabled = connected && message is not null;
            if (message is null)
            {
                SendHintText.Text = string.Empty;
                return;
            }

            var role = _session?.Settings.Role ?? SelectedRole();
            var text = !connected ? "연결되면 보낼 수 있다."
                : message.IsPrimary
                    ? message.Wait ? "요청을 보내고 T3(" + _session!.Settings.T3 + "초) 동안 답을 기다린다." : "답을 기다리지 않고 보낸다."
                    : _session!.CanReply(message.Stream, message.Function)
                        ? message.Function == 0 ? "받은 S" + message.Stream + " 요청을 중단(F0)으로 답한다." : "받은 S" + message.Stream + "F" + (message.Function - 1) + " 요청에 이 메시지로 답한다."
                        : "응답 메시지다. 상대가 S" + message.Stream + (message.Function == 0 ? string.Empty : "F" + (message.Function - 1)) + " 요청을 보낸 뒤에 보낼 수 있다" +
                          (SelectedAutoReply() == AutoReplyMode.Off ? "." : "(자동 응답이 먼저 답했으면 보낼 요청이 없다).");
            if (!message.IsSentBy(role)) text += " 이 메시지의 방향(" + message.Direction + ")은 " + RoleName(role) + "가 보내는 쪽이 아니다.";
            SendHintText.Text = text;
        }

        // ───── 주고받은 메시지 ─────

        private void AddLive(LogEntry entry, EquipmentRole role)
        {
            var row = new SecsLogRow(entry, _smd, role);
            if (row.Definition?.NoLogging == true) return;

            _logWriter.Write(entry, row.Check == SecsCheck.Same ? row.Definition?.Body : null);
            if (entry.Direction == LogDirection.Sent) _sentCount++;
            else _receivedCount++;

            // 형식 검사: 정의와 구조(형식, 길이, 리스트의 항목 수)가 다르면 센다. 처음 본 것은 알린다.
            if (row.Check == SecsCheck.Different)
            {
                _differentCount++;
                var sent = entry.Direction == LogDirection.Sent;
                if (_toldDifferent.Add((sent ? "S " : "R ") + row.SxFy))
                {
                    Notify(NoticeLevel.Warning,
                        (sent ? "보낸 " : "받은 ") + ("S" + entry.Stream + "F" + entry.Function + " " + row.Name).Trim() + "의 형식이 SMD 정의와 다르다.",
                        string.Join("\n", row.Differences));
                }
            }

            // 맨 아래를 보고 있을 때만 따라 내려간다. 위의 줄이나 여러 줄을 골라 두었으면 그대로 둔다.
            var follow = LiveGrid.SelectedItem is null || (LiveGrid.SelectedItems.Count == 1 && ReferenceEquals(LiveGrid.SelectedItem, _live.LastOrDefault()));
            _live.Add(row);
            while (_live.Count > MaxLiveRows) _live.RemoveAt(0);
            if (follow)
            {
                LiveGrid.SelectedItem = row;
                LiveGrid.ScrollIntoView(row);
            }

            ShowLiveCount();
            ShowSendHint();
        }

        /// <summary>답을 받지 못한 요청의 줄에 표시한다. '기록 안 함'이거나 이미 지운 줄이면 없다.</summary>
        private void MarkNoReply(uint systemBytes, int t3)
        {
            var row = _live.LastOrDefault(r => r.IsSent && r.Entry.Wait && r.Entry.SystemBytes == systemBytes);
            row?.MarkNoReply("요청은 보냄. T3 " + t3 + "초 안에 답 없음.");
        }

        private void ShowLiveCount()
        {
            LiveCountText.Text = "보냄 " + _sentCount + " · 받음 " + _receivedCount;
            LiveDifferentText.Text = "형식 다름 " + _differentCount;
            LiveDifferentPill.Visibility = _differentCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            LiveEmptyText.Visibility = _live.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowLiveFile();
        }

        private void OnLiveSelected(object sender, SelectionChangedEventArgs e)
        {
            LiveBodyBox.Text = (LiveGrid.SelectedItem as SecsLogRow)?.BodyText ?? string.Empty;
            ShowLiveTools();
        }

        private void OnClearLive(object sender, RoutedEventArgs e)
        {
            _live.Clear();
            _sentCount = 0;
            _receivedCount = 0;
            _differentCount = 0;
            _toldDifferent.Clear();
            ShowLiveCount();
        }

        private void OnLiveToViewer(object sender, RoutedEventArgs e)
        {
            if (_live.Count == 0)
            {
                Notify(NoticeLevel.Info, "보낼 메시지가 없다. 연결해서 메시지를 주고받은 뒤에 누른다.");
                return;
            }

            ShowViewerEntries(_live.Select(r => r.Entry).ToList(), "주고받은 메시지", _session?.Settings.Role ?? SelectedRole());
            Tabs.SelectedItem = ViewerTab;
        }
    }
}
