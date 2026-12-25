using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using NexaGEM.Abstractions;
using NexaOps.Common.Wpf;
using NexaSimulator.Desktop.ViewModels;
using NexaSimulator.Secs;

namespace NexaSimulator.Desktop
{
    /// <summary>메시지 하나를 보낸 결과. 색은 상태 알약의 Tag다.</summary>
    public sealed class SendOutcome
    {
        public SendOutcome(string text, string tone, string? tip = null)
        {
            Text = text;
            Tone = tone;
            Tip = tip;
        }

        public string Text { get; }

        public string Tone { get; }

        public string? Tip { get; }
    }

    /// <summary>로그로 보내기 창이 메인 창에 묻고 시키는 일.</summary>
    internal interface ISendLogHost
    {
        SmdFile Smd { get; }

        /// <summary>이쪽 역할.</summary>
        EquipmentRole Role { get; }

        bool IsStarted { get; }

        bool IsConnected { get; }

        bool StartSession();

        /// <summary>보내고, 답을 바란 요청이면 답까지 기다린다. 통신에서 생긴 일은 예외가 아니라 결과로 돌려준다.</summary>
        Task<SendOutcome> SendAsync(LogEntry entry, string? name);
    }

    /// <summary>보낼 메시지 한 줄(로그 한 건).</summary>
    public sealed class SendLogRow : INotifyPropertyChanged
    {
        private bool _isPicked;
        private bool _touched;
        private SecsLogRow _log;
        private readonly string? _lost;

        internal SendLogRow(LogEntry entry, SmdFile smd, EquipmentRole writer, EquipmentRole role)
        {
            Entry = entry;
            _lost = LostText(entry.Body);
            _log = null!;
            Check(smd, writer, role);
        }

        /// <inheritdoc />
        public event PropertyChangedEventHandler? PropertyChanged;

        public LogEntry Entry { get; }

        public string SxFy => Entry.SxFy;

        /// <summary>SMD의 이름. 없으면 표준 메시지의 설명.</summary>
        public string Title => Name ?? SecsKinds.Find(Entry.Stream, Entry.Function)?.Name ?? string.Empty;

        /// <summary>SMD의 이름. 맞는 정의가 없으면 null.</summary>
        public string? Name => _log.Definition?.Name;

        /// <summary>로그에서 이 메시지를 보낸 쪽. 방향이 없는 로그면 빈 글.</summary>
        public string Sender { get; private set; } = string.Empty;

        /// <summary>본문을 읽었는지. 읽지 못한 것은 보낼 수 없다.</summary>
        public bool CanSend => Entry.Problem is null;

        /// <summary>처음에 골라 두지 않은 까닭. 골라 두었으면 null.</summary>
        public string? LeftOut { get; private set; }

        /// <summary>형식을 확인한 결과.</summary>
        public SecsCheck Format => _lost is null ? _log.Check : SecsCheck.Different;

        public string CheckText => _lost is not null ? "다름 " + (Mismatches.Count + 1) : _log.Check == SecsCheck.None ? "SMD 없음" : _log.CheckText;

        public string CheckTone => _lost is not null ? "warning" : _log.Check == SecsCheck.None ? "muted" : _log.CheckTone;

        public string CheckTip
        {
            get
            {
                if (_lost is not null) return string.Join("\n", new[] { _lost }.Concat(Mismatches));
                switch (_log.Check)
                {
                    case SecsCheck.None: return "비교할 SMD 없음. 로그에 적힌 개수와 본문은 맞음";
                    case SecsCheck.Same: return "SMD 정의와 구조가 같음: " + Name;
                    case SecsCheck.Unknown: return "SMD에 이 방향으로 정의된 메시지 없음. 로그에 적힌 개수와 본문은 맞음";
                    default: return _log.CheckTip ?? string.Empty;
                }
            }
        }

        /// <summary>형식이 다른 곳과 본문.</summary>
        public string BodyText => _lost is null ? _log.BodyText : "! " + _lost + "\n" + (Mismatches.Count == 0 ? "\n" : string.Empty) + _log.BodyText;

        /// <summary>SMD나 적힌 개수와 다른 곳.</summary>
        private IReadOnlyList<string> Mismatches => _log.Differences;

        public string ResultText { get; private set; } = string.Empty;

        public string ResultTone { get; private set; } = string.Empty;

        public string? ResultTip { get; private set; }

        public bool IsPicked
        {
            get => _isPicked;
            set
            {
                _touched = true;
                Pick(value);
            }
        }

        /// <summary>형식을 다시 확인한다. 사람이 켜고 끈 줄이 아니면 고를지도 다시 정한다.</summary>
        internal void Check(SmdFile smd, EquipmentRole writer, EquipmentRole role)
        {
            _log = new SecsLogRow(Entry, smd, writer);
            var sender = SecsLogRow.SenderOf(Entry.Direction, writer);
            Sender = sender is null ? string.Empty : sender == EquipmentRole.Host ? "호스트" : "장비";
            LeftOut = !CanSend ? "읽지 못함"
                : Format == SecsCheck.Different ? "형식 다름"
                : sender is not null && sender != role ? "상대가 보낸 것"
                : Entry.Function % 2 == 0 ? "응답"
                : null;
            if (!_touched) _isPicked = LeftOut is null;
            Tell();
        }

        private static string? LostText(NamedItem? item)
        {
            if (item is null) return null;
            if (item.HasLostText) return (item.Name.Length > 0 ? item.Name + ": " : string.Empty) + "A 형식에 없는 글자(한글 등)는 ?로 바뀌어 나감. \"" + item.Item.GetString() + "\"";
            return item.Children.Select(LostText).FirstOrDefault(t => t is not null);
        }

        /// <summary>사람이 고른 것으로 치지 않고 켜고 끈다.</summary>
        internal void Pick(bool value)
        {
            value &= CanSend;
            if (_isPicked == value) return;
            _isPicked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsPicked)));
        }

        internal void Show(SendOutcome? outcome)
        {
            ResultText = outcome?.Text ?? string.Empty;
            ResultTone = outcome?.Tone ?? string.Empty;
            ResultTip = outcome?.Tip;
            Tell();
        }

        private void Tell() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    /// <summary>로그로 보내기 창: 로그 글이나 파일을 넣으면 메시지마다 형식을 확인해 보이고, 고른 것을 로그 순서대로 보낸다.</summary>
    public partial class SendLogWindow : Window
    {
        private readonly ISendLogHost _host;
        private List<SendLogRow> _rows = new List<SendLogRow>();

        /// <summary>보내는 중이면 있다. 끝내면 남은 것을 보내지 않는다.</summary>
        private TaskCompletionSource<bool>? _stop;

        /// <summary>마지막 보내기의 요약. 새로 읽거나 보내면 지운다.</summary>
        private string? _summary;

        private bool _bulk;
        private bool _stale;

        internal SendLogWindow(ISendLogHost host, IReadOnlyList<LogFormat> formats, EquipmentRole writer)
        {
            _host = host;
            InitializeComponent();
            Input.Setup(formats, writer);
            Input.Changed += Build;
            Input.Failed += text =>
            {
                _summary = text;
                ShowState();
            };
            SourceInitialized += (s, e) =>
            {
                ThemeManager.ApplyTitleBar(this);
                ScreenFit.Apply(this);
            };
            Loaded += (s, e) => Input.FocusText();
            Activated += (s, e) => Recheck();
            Closed += (s, e) =>
            {
                Input.Stop();
                StopSending();
            };
            Build();
        }

        public IReadOnlyList<SendLogRow> Rows => _rows;

        /// <summary>보내는 중인지.</summary>
        public bool IsSending => _stop is not null;

        /// <summary>글을 읽는다. 형식은 가장 잘 읽히는 것을 고른다.</summary>
        public void LoadText(string text, string? title = null) => Input.LoadText(text, title);

        /// <summary>고른 메시지를 로그 순서대로 보낸다.</summary>
        public Task SendPickedAsync()
        {
            Input.Flush();
            return SendAsync(_rows.Where(r => r.IsPicked).ToList());
        }

        /// <summary>표에서 줄로 고른 메시지만 보낸다.</summary>
        public Task SendSelectedRowsAsync()
        {
            Input.Flush();
            return SendAsync(SelectedRows());
        }

        /// <summary>남은 메시지를 보내지 않는다. 이미 나간 요청의 답도 더 기다리지 않는다.</summary>
        public void StopSending() => _stop?.TrySetResult(true);

        /// <summary>SMD나 역할이 바뀌었다. 이 창을 다시 볼 때 형식을 다시 확인한다.</summary>
        public void SmdChanged() => _stale = true;

        /// <summary>바뀐 SMD로 형식을 다시 확인한다. 결과와 사람이 고른 것은 그대로 둔다.</summary>
        public void Recheck()
        {
            if (!_stale || IsSending) return;
            _stale = false;
            _bulk = true;
            foreach (var row in _rows) row.Check(_host.Smd, Input.Writer, _host.Role);
            _bulk = false;
            PickOnlyOne();
            BodyBox.Text = (RowGrid.SelectedItem as SendLogRow)?.BodyText ?? string.Empty;
            ShowPicked();
        }

        /// <summary>연결 상태와 보내기 단추를 다시 보인다. 메인 창이 연결 상태가 바뀔 때 부른다.</summary>
        internal void ShowState()
        {
            var picked = _rows.Count(r => r.IsPicked);
            var connected = _host.IsConnected;
            SendButtonText.Text = picked == 0 ? "보내기" : "보내기 (" + picked + "건)";
            SendButton.IsEnabled = connected && !IsSending && picked > 0;
            ConnectButton.Visibility = _host.IsStarted ? Visibility.Collapsed : Visibility.Visible;
            StopButton.Visibility = IsSending ? Visibility.Visible : Visibility.Collapsed;
            StateDot.SetResourceReference(Shape.FillProperty, connected ? "Nx.Success" : _host.IsStarted ? "Nx.Warning" : "Nx.TextSubtle");
            StateText.Text = (connected ? "연결됨" : _host.IsStarted ? "연결 중 · 상대 기다림" : "연결 안 함") + (_summary is null ? string.Empty : " · " + _summary);
            StateText.ToolTip = _summary;
        }

        private async Task SendAsync(IReadOnlyList<SendLogRow> rows)
        {
            rows = rows.Where(r => r.CanSend).ToList();
            if (IsSending || rows.Count == 0 || !_host.IsConnected) return;
            var stop = _stop = new TaskCompletionSource<bool>();
            Input.IsLocked = true;
            foreach (var row in _rows) row.Show(null);
            int done = 0, trouble = 0;
            try
            {
                foreach (var row in rows)
                {
                    if (stop.Task.IsCompleted || !_host.IsConnected) break;
                    _summary = rows.Count + "건 중 " + (done + 1) + "번째 보내는 중";
                    ShowState();
                    row.Show(new SendOutcome(row.Entry.Wait ? "답 기다림" : "보내는 중", "accent"));
                    RowGrid.ScrollIntoView(row);
                    var send = _host.SendAsync(row.Entry, row.Name);
                    await Task.WhenAny(send, stop.Task);
                    var outcome = send.IsCompleted ? await send : new SendOutcome("중지", "muted", "답을 기다리다 중지. 요청은 이미 나갔을 수 있음");
                    row.Show(outcome);
                    done++;
                    if (outcome.Tone != "success") trouble++;
                }
            }
            finally
            {
                _stop = null;
                Input.IsLocked = false;
                _summary = (done == rows.Count ? done + "건 보내기 끝" : rows.Count + "건 중 " + done + "건에서 멈춤") + (trouble > 0 ? ", 확인 필요 " + trouble + "건" : string.Empty);
                ShowState();
                if (IsActive) Recheck();
            }
        }

        private void Build()
        {
            foreach (var row in _rows) row.PropertyChanged -= OnRowChanged;
            _stale = false;
            _summary = null;
            _rows = Input.Entries.Select(e => new SendLogRow(e, _host.Smd, Input.Writer, _host.Role)).ToList();
            PickOnlyOne();
            foreach (var row in _rows) row.PropertyChanged += OnRowChanged;
            RowGrid.ItemsSource = _rows;
            RowGrid.SelectedItem = _rows.FirstOrDefault(r => r.IsPicked) ?? _rows.FirstOrDefault();
            BodyBox.Text = (RowGrid.SelectedItem as SendLogRow)?.BodyText ?? string.Empty;
            EmptyText.Text = Input.IsEmpty ? "로그를 넣으면 형식 확인 결과를 여기에 표시." : "보낼 메시지 없음. S6F11 같은 표기가 있는 줄 필요.\n표기가 다른 로그는 로그 형식 변경.";
            EmptyText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowPicked();
        }

        /// <summary>메시지를 하나만 넣었으면 방향이나 응답인 것과 관계없이 그것을 보내려는 것이다. 형식이 다르면 고르지 않는다.</summary>
        private void PickOnlyOne()
        {
            if (_rows.Count == 1 && _rows[0].Format != SecsCheck.Different) _rows[0].Pick(true);
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (!_bulk && e.PropertyName == nameof(SendLogRow.IsPicked)) ShowPicked();
        }

        private void ShowPicked()
        {
            var ready = _rows.Count(r => r.CanSend);
            var picked = _rows.Count(r => r.IsPicked);
            AllBox.Visibility = ready > 0 ? Visibility.Visible : Visibility.Collapsed;
            AllBox.IsChecked = ready > 0 && picked == ready;

            var left = _rows.Where(r => !r.IsPicked).GroupBy(r => r.LeftOut ?? "직접 끔").Select(g => g.Key + " " + g.Count()).ToList();
            var notes = new List<string>();
            if (_rows.Count > 0) notes.Add("로그 " + _rows.Count + "건 중 " + picked + "건 선택" + (left.Count > 0 ? " (제외: " + string.Join(", ", left) + ")" : string.Empty));
            if (_rows.Count > 0 && _host.Smd.Messages.Count == 0) notes.Add("SMD를 열면 정의와도 비교");
            NotesText.Text = string.Join(". ", notes);
            NotesText.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowState();
        }

        private List<SendLogRow> SelectedRows() => _rows.Where(r => r.CanSend && RowGrid.SelectedItems.Contains(r)).ToList();

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (!HandleKey(e.Key, Keyboard.Modifiers)) return;
            e.Handled = true;
        }

        /// <summary>F5와 Ctrl+Enter는 어느 칸에서나 보내기다. 처리했으면 참.</summary>
        public bool HandleKey(Key key, ModifierKeys modifiers)
        {
            if (!(key == Key.F5 && modifiers == ModifierKeys.None) && !(key == Key.Enter && modifiers == ModifierKeys.Control)) return false;
            OnSend(this, new RoutedEventArgs());
            return true;
        }

        /// <summary>빈칸 키는 고른 줄을 한꺼번에 켜고 끄고, Enter는 고른 줄만 보낸다.</summary>
        private void OnGridKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            if (e.Key == Key.Enter)
            {
                OnSendRows(sender, e);
                e.Handled = true;
            }
            else if (e.Key == Key.Space)
            {
                var selected = SelectedRows();
                if (selected.Count > 0) PickAll(selected, !selected.All(r => r.IsPicked));
                e.Handled = true;
            }
        }

        private void PickAll(IEnumerable<SendLogRow> rows, bool pick)
        {
            _bulk = true;
            foreach (var row in rows) row.IsPicked = pick;
            _bulk = false;
            ShowPicked();
        }

        private void OnAllClicked(object sender, RoutedEventArgs e) => PickAll(_rows.Where(r => r.CanSend), AllBox.IsChecked == true);

        private void OnRowSelected(object sender, SelectionChangedEventArgs e) => BodyBox.Text = (RowGrid.SelectedItem as SendLogRow)?.BodyText ?? string.Empty;

        private void OnGridRightButtonDown(object sender, MouseButtonEventArgs e) => SecsWindow.SelectRowUnderMouse(sender, e);

        private void OnMenuOpened(object sender, RoutedEventArgs e)
        {
            var count = SelectedRows().Count;
            SendRowsMenuItem.IsEnabled = count > 0 && _host.IsConnected && !IsSending;
            SendRowsMenuItem.Header = count > 1 ? "이 줄만 보내기(" + count + "건)" : "이 줄만 보내기";
        }

        private async void OnSend(object sender, RoutedEventArgs e) => await SendPickedAsync();

        private async void OnSendRows(object sender, RoutedEventArgs e) => await SendSelectedRowsAsync();

        private void OnStop(object sender, RoutedEventArgs e) => StopSending();

        private void OnConnect(object sender, RoutedEventArgs e)
        {
            if (!_host.StartSession()) _summary = "연결 설정 오류. 메인 창에서 확인";
            ShowState();
        }

        private void OnDragOver(object sender, DragEventArgs e) => Input.TakeDragOver(e);

        private void OnDrop(object sender, DragEventArgs e) => Input.TakeDrop(e);

        private void OnClose(object sender, RoutedEventArgs e) => Close();
    }
}
