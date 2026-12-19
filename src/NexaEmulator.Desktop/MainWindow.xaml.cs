using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using NexaFramework.Workflow.Definitions;
using NexaEmulator.Configuration;
using NexaEmulator.Desktop.Controls;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Presentation;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaLogic.Plc.Simulator;
using Condition = NexaEmulator.Workflows.Condition;
using Path = System.IO.Path;

namespace NexaEmulator.Desktop
{
    public partial class MainWindow : Window
    {
        private const int MaxRunRows = 3000;
        private const int MaxCommRows = 2000;

        /// <summary>한 번의 디스패처 작업에서 처리할 화면 갱신 수. 넘으면 다음 차례로 넘겨 입력·그리기가 끼어들 수 있게 한다.</summary>
        private const int MaxPostedPerFlush = 2000;

        private const int WorkflowTab = 0;
        private const int TagTab = 2;
        private const int CommTab = 3;

        private static readonly string[] ToneKeys = { "Nx.Accent", "Nx.Success", "Nx.Purple", "Nx.Warning" };
        private static readonly string[] ToneSoftKeys = { "Nx.AccentSoft", "Nx.SuccessSoft", "Nx.PurpleSoft", "Nx.WarningSoft" };

        private readonly ObservableCollection<DeviceRow> _devices = new ObservableCollection<DeviceRow>();
        private readonly ObservableCollection<WorkflowRow> _workflowRows = new ObservableCollection<WorkflowRow>();
        private readonly ObservableCollection<RunRow> _runs = new ObservableCollection<RunRow>();
        private readonly ObservableCollection<TagRow> _tags = new ObservableCollection<TagRow>();
        private readonly ObservableCollection<CommRow> _comm = new ObservableCollection<CommRow>();
        private readonly List<CommRow> _commPending = new List<CommRow>();
        private readonly Dictionary<DeviceRuntime, CommStats> _commStats = new Dictionary<DeviceRuntime, CommStats>();
        private readonly ObservableCollection<WatchRow> _watch = new ObservableCollection<WatchRow>();
        private readonly NoticeLog _notices = new NoticeLog();
        private DateTime _noticeClosedAt;
        private readonly Dictionary<DeviceRuntime, TagWatch> _tagWatches = new Dictionary<DeviceRuntime, TagWatch>();

        /// <summary>장치 이름마다 고정한 "블록.항목". 다시 시작해도 같은 이름의 장치에 다시 고정한다.</summary>
        private readonly Dictionary<string, HashSet<string>> _pins = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<PlcDevice, EventHandler<McDeviceReadEventArgs>> _readWatches = new Dictionary<PlcDevice, EventHandler<McDeviceReadEventArgs>>();
        private readonly ObservableCollection<PropertyRow> _properties = new ObservableCollection<PropertyRow>();
        private readonly DispatcherTimer _refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly ConcurrentQueue<Action> _posted = new ConcurrentQueue<Action>();
        private int _flushScheduled;
        private readonly ICollectionView _commView;
        private readonly ICollectionView _tagView;

        private string? _settingsPath;
        private EmulatorHost? _host;
        private EmulatorLogFiles? _logFiles;
        private DeviceRuntime? _device;
        private WorkflowModel? _editing;
        private string? _editingPath;
        private NodeModel? _shownNode;
        private DateTimeOffset? _lastEvent;
        private bool _dirty;

        /// <summary>편집 중인 워크플로우의 되돌리기 기록. 워크플로우를 열 때 새로 만든다.</summary>
        private WorkflowHistory? _history;

        /// <summary>Ctrl+C로 복사한 노드(복사할 때의 모양). 다른 워크플로우에도 붙인다.</summary>
        private static NodeModel? s_copiedNode;
        private bool _loading;
        private bool _tagEditing;
        private bool _commPaused;
        private bool _closed;

        // 장치를 띄우거나 닫는 중. 그동안 다시 시작·설정 열기를 또 누르면 받지 않는다(두 호스트가 겹쳐 포트가 열린 채 남는다).
        private bool _busy;
        private bool _closeWhenIdle;

        public MainWindow()
        {
            InitializeComponent();
            LoadLayout();
            Closed += (s, e) => SaveLayout();

            ThemeManager.LoadSaved();
            _loading = true;
            (ThemeManager.IsDark ? DarkThemeButton : LightThemeButton).IsChecked = true;
            _loading = false;
            ThemeManager.Changed += OnThemeApplied;
            SourceInitialized += (s, e) => ThemeManager.ApplyTitleBar(this);

            DeviceList.ItemsSource = _devices;
            WorkflowList.ItemsSource = _workflowRows;
            RunGrid.ItemsSource = _runs;
            TagGrid.ItemsSource = _tags;
            WatchGrid.ItemsSource = _watch;
            CommGrid.ItemsSource = _comm;
            PropertyItems.ItemsSource = _properties;
            _notices.Changed += (s, e) => UpdateNoticeBadge();
            NoticeBar.MoreRequested += (s, e) => OpenNotices();
            NodeTypeList.ItemsSource = EmulatorNodeTypes.All.Select(t => new NodeTypeChoice(t)).ToList();

            _commView = CollectionViewSource.GetDefaultView(_comm);
            _commView.Filter = CommFilter;
            _tagView = CollectionViewSource.GetDefaultView(_tags);
            _tagView.Filter = TagFilter;

            TriggerKindBox.ItemsSource = new[]
            {
                new Choice<TriggerKind>(TriggerKind.Manual, "수동(실행 버튼)"),
                new Choice<TriggerKind>(TriggerKind.Startup, "시작할 때 한 번"),
                new Choice<TriggerKind>(TriggerKind.Write, "태그 값이 조건을 만족하게 바뀔 때"),
                new Choice<TriggerKind>(TriggerKind.Interval, "일정 간격마다"),
            };
            TriggerOpBox.ItemsSource = Condition.Operators.Select(o => new Choice<string>(o, Condition.Describe(o))).ToList();
            TriggerMatchBox.ItemsSource = new[] { new Choice<string>(ConditionList.All, "모두 (그리고)"), new Choice<string>(ConditionList.Any, "하나라도 (또는)") };
            NodeJoinBox.ItemsSource = new[]
            {
                new Choice<WorkflowJoinPolicy>(WorkflowJoinPolicy.All, "모두 기다림"),
                new Choice<WorkflowJoinPolicy>(WorkflowJoinPolicy.Any, "하나만 와도"),
                new Choice<WorkflowJoinPolicy>(WorkflowJoinPolicy.FirstCompleted, "먼저 온 하나"),
            };

            FlowCanvas.SelectionChanged += (s, id) => ShowSelectedNode();
            FlowCanvas.NodeMoved += (s, e) => MarkDirty();
            FlowCanvas.ZoomChanged += (s, e) => ZoomText.Text = (FlowCanvas.Zoom * 100).ToString("0", CultureInfo.InvariantCulture) + "%";
            FlowCanvas.KeyDown += OnCanvasKeyDown;
            TriggerTagBox.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((s, e) => FillTriggerItems()));
            TagGrid.BeginningEdit += (s, e) => _tagEditing = true;
            PreviewKeyDown += OnWindowKeyDown;
            EmulatorLog.Logged += OnEmulatorLog;

            ShowEditor(null, null);
            ShowPacket(null);
            UpdateStatusBar();

            _refresh.Tick += (s, e) => RefreshLive();
            _refresh.Start();
            Loaded += async (s, e) => await RestartAsync(FindInitialSettings());
        }

        // ───────────────────────── 시작·종료 ─────────────────────────

        private static string LastSettingsFile =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexaEmulator", "last-settings.txt");

        // ───── 칸 너비(끌어서 바꾸고 %LOCALAPPDATA%\NexaEmulator\layout.txt에 기억한다) ─────

        private const double DefaultSideWidth = 264;
        private const double DefaultInspectorWidth = 320;

        private static string LayoutFile =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexaEmulator", "layout.txt");

        private void LoadLayout()
        {
            try
            {
                if (!File.Exists(LayoutFile)) return;
                foreach (var line in File.ReadAllLines(LayoutFile))
                {
                    var parts = line.Split('=');
                    if (parts.Length != 2 || !double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var width)) continue;
                    if (parts[0].Trim() == "side") SetColumnWidth(SideColumn, width);
                    else if (parts[0].Trim() == "inspector") SetColumnWidth(InspectorColumn, width);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // 기억한 너비를 못 읽으면 처음 너비로 둔다.
            }
        }

        private void SaveLayout()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LayoutFile)!);
                File.WriteAllText(LayoutFile, "side=" + ColumnWidth(SideColumn) + "\ninspector=" + ColumnWidth(InspectorColumn) + "\n");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                EmulatorLog.Warning("칸 너비 저장", ex.Message);
            }
        }

        private static void SetColumnWidth(ColumnDefinition column, double width)
        {
            if (double.IsNaN(width) || double.IsInfinity(width)) return;
            column.Width = new GridLength(Math.Max(column.MinWidth, Math.Min(column.MaxWidth, width)));
        }

        private static string ColumnWidth(ColumnDefinition column) =>
            Math.Round(column.Width.IsAbsolute ? column.Width.Value : column.ActualWidth).ToString(CultureInfo.InvariantCulture);

        private void OnSideSplitterReset(object sender, MouseButtonEventArgs e) => SideColumn.Width = new GridLength(DefaultSideWidth);

        private void OnInspectorSplitterReset(object sender, MouseButtonEventArgs e) => InspectorColumn.Width = new GridLength(DefaultInspectorWidth);

        private static string? FindInitialSettings()
        {
            var args = Environment.GetCommandLineArgs();
            if (args.Length > 1 && File.Exists(args[1])) return Path.GetFullPath(args[1]);

            try
            {
                if (File.Exists(LastSettingsFile))
                {
                    var last = File.ReadAllText(LastSettingsFile).Trim();
                    if (EmulatorSettings.IsSettingsFile(last) && File.Exists(last)) return last;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            foreach (var candidate in new[] { Path.Combine(baseDir, EmulatorSettings.DefaultFileName), Path.Combine(baseDir, "samples", EmulatorSettings.DefaultFileName) })
            {
                if (File.Exists(candidate)) return candidate;
            }

            return null;
        }

        private static void RememberSettings(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LastSettingsFile)!);
                File.WriteAllText(LastSettingsFile, path);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        /// <summary>
        /// 장치를 닫고 설정대로 다시 띄운다. 한 번에 하나만 돈다: 도는 동안 시작 단추들을 끄고, 그사이 누른 것은 받지 않는다.
        /// 띄운 뒤 false를 돌려주면 이미 다른 시작이 돌고 있어 아무것도 하지 않았다는 뜻이다.
        /// </summary>
        private async Task<bool> RestartAsync(string? settingsPath)
        {
            if (_busy)
            {
                SetStatus("장치를 띄우거나 닫는 중이다. 끝난 뒤 다시 누른다.");
                return false;
            }

            _busy = true;
            SetStartButtonsEnabled(false);
            try
            {
                await StartAsync(settingsPath);
            }
            catch (Exception ex)
            {
                Notify(NoticeLevel.Error, "장치를 띄우지 못했다", ex.Message);
            }
            finally
            {
                _busy = false;
                SetStartButtonsEnabled(true);
            }

            if (_closeWhenIdle) CloseLater();
            return true;
        }

        private void SetStartButtonsEnabled(bool enabled)
        {
            OpenSettingsButton.IsEnabled = enabled;
            EditSettingsButton.IsEnabled = enabled;
            RestartButton.IsEnabled = enabled;
        }

        private async Task StartAsync(string? settingsPath)
        {
            await StopAsync();
            _settingsPath = settingsPath;
            SettingsPathText.Text = settingsPath is null ? "설정 파일 없음 — 설정 편집으로 만들거나 설정 열기로 고른다" : Path.GetFileName(settingsPath);
            SettingsChip.ToolTip = settingsPath;
            if (settingsPath is null) return;

            EmulatorSettings settings;
            try
            {
                settings = EmulatorSettings.Load(settingsPath);
            }
            catch (Exception ex)
            {
                Notify(NoticeLevel.Error, "설정을 읽지 못했다: " + Path.GetFileName(settingsPath), ex.Message);
                return;
            }

            RememberSettings(settingsPath);
            _logFiles = EmulatorLogFiles.Open(settings);
            UpdateLogFolderButton();
            var logFiles = _logFiles;
            _host = await EmulatorHost.StartAsync(settings, engine =>
            {
                logFiles?.Watch(engine.Device, engine);
                engine.Progress += OnProgress;
                engine.WorkflowsChanged += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_device?.Engine == engine) ShowWorkflows();
                }));
                engine.FilesChanged += (s, e) => Dispatcher.BeginInvoke(new Action(() => OnWorkflowFilesChanged(engine, e)));
            });

            foreach (var runtime in _host.Devices)
            {
                _commStats[runtime] = new CommStats();
                if (runtime.Device is PlcDevice device)
                {
                    var watch = new TagWatch(device);
                    if (_pins.TryGetValue(runtime.Name, out var pins))
                    {
                        foreach (var key in pins.ToList())
                            if (!watch.Pin(key)) pins.Remove(key);
                    }

                    _tagWatches[runtime] = watch;
                    device.Written += (s, e) =>
                    {
                        OnWritten(runtime, e);
                        OnWatchedWrite(runtime, watch, e);
                    };
                    device.ClientConnected += (s, e) => AddComm(runtime, CommRow.ForConnection(runtime.Name, true, e));
                    device.ClientDisconnected += (s, e) => AddComm(runtime, CommRow.ForConnection(runtime.Name, false, e));
                    device.FaultInjected += (s, e) => AddComm(runtime, CommRow.ForFault(runtime.Name, e));
                }

                _devices.Add(new DeviceRow(runtime));
            }

            WatchReads();

            var failed = _host.Devices.Where(d => d.Error != null).ToList();
            if (failed.Count > 0)
                Notify(NoticeLevel.Error, _host.Devices.Count + "개 장치 가운데 " + failed.Count + "개를 띄우지 못했다(장치 카드에 이유)",
                    string.Join(Environment.NewLine, failed.Select(d => d.Name + ": " + d.Error)));
            else SetStatus(_host.Devices.Count + "개 장치 시작");

            // 띄울 때 쓰지 못한 IOConfig 초기값·메모리 상태(태그 탭 아래에도 보인다).
            var skipped = _host.Devices.SelectMany(d => d.InitValues.Problems.Concat(d.Snapshot.Problems).Select(p => d.Name + ": " + p)).ToList();
            if (skipped.Count > 0) Notify(NoticeLevel.Warning, "띄울 때 쓰지 못한 값이 " + skipped.Count + "개 있다", string.Join(Environment.NewLine, skipped));
            if (_devices.Count > 0) DeviceList.SelectedIndex = 0;
            UpdateStatusBar();
        }

        private async Task StopAsync()
        {
            ShowEditor(null, null);
            _workflowRows.Clear();
            _tags.Clear();
            _devices.Clear();
            _commStats.Clear();
            _tagWatches.Clear();
            UnwatchReads();
            _device = null;
            var host = _host;
            _host = null;
            try
            {
                if (host != null) await host.DisposeAsync();
            }
            finally
            {
                // 장치를 다 닫은 뒤에 닫는다(닫히며 난 끊김까지 남게). 남은 줄을 쓰는 동안 화면이 멈추지 않게 다른 스레드에서.
                var logFiles = _logFiles;
                _logFiles = null;
                if (logFiles != null) await Task.Run(logFiles.Dispose);
            }
        }

        protected override async void OnClosing(CancelEventArgs e)
        {
            if (_closed)
            {
                base.OnClosing(e);
                return;
            }

            e.Cancel = true;
            if (_busy)
            {
                // 장치를 띄우는 중에 닫으면 띄운 장치를 아무도 닫지 않는다. 끝나면 닫는다.
                _closeWhenIdle = true;
                SetStatus("장치를 띄우는 중이다. 끝나면 창을 닫는다.");
                return;
            }

            CommitPendingEdits();
            if (!ConfirmDiscard())
            {
                _closeWhenIdle = false;
                return;
            }

            _dirty = false;
            _busy = true;
            SetStartButtonsEnabled(false);
            _refresh.Stop();
            ThemeManager.Changed -= OnThemeApplied;
            EmulatorLog.Logged -= OnEmulatorLog;
            try
            {
                await StopAsync();
            }
            catch (Exception ex)
            {
                // 닫다가 난 예외 때문에 창이 안 닫히지 않게 한다. 흔적은 남긴다.
                EmulatorLog.HandlerFailed("끝낼 때 장치 닫기", ex);
            }

            _closed = true;
            CloseLater();
        }

        /// <summary>
        /// 닫기를 디스패처 다음 차례로 미룬다. 장치 닫기가 바로 끝나면(기다릴 것이 없으면) await 뒤가 같은 OnClosing 안에서
        /// 돌고, 닫는 중인 창에서 Close()를 부르면 InvalidOperationException이 난다.
        /// </summary>
        private void CloseLater() => Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(Close));

        private async void OnOpenSettings(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            CommitPendingEdits();
            if (!ConfirmDiscard()) return;
            var dialog = new OpenFileDialog { Filter = EmulatorSettings.DialogFilter, Title = "에뮬레이터 설정(.yaml) 고르기" };
            if (_settingsPath != null) dialog.InitialDirectory = Path.GetDirectoryName(_settingsPath);
            if (dialog.ShowDialog(this) != true) return;
            _dirty = false;
            await RestartAsync(dialog.FileName);
        }

        private async void OnEditSettings(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            var editor = new SettingsWindow(_settingsPath, _settingsPath is null ? AppDomain.CurrentDomain.BaseDirectory : null) { Owner = this };
            editor.ShowDialog();
            if (editor.AppliedPath is null)
            {
                if (editor.SavedPath != null)
                    SetStatus("설정을 저장했다: " + Path.GetFileName(editor.SavedPath) + " — 다시 시작하면 적용한다.");
                return;
            }

            CommitPendingEdits();
            if (!ConfirmDiscard())
            {
                SetStatus("설정을 저장했다. 워크플로우를 저장한 뒤 다시 시작하면 적용한다.");
                return;
            }

            _dirty = false;
            if (await RestartAsync(editor.AppliedPath))
                SetStatus("설정을 저장하고 장치를 다시 띄웠다: " + Path.GetFileName(editor.AppliedPath));
        }

        private async void OnRestart(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            CommitPendingEdits();
            if (!ConfirmDiscard()) return;
            _dirty = false;
            await RestartAsync(_settingsPath);
        }

        /// <summary>상태 줄에 보이고 알림 목록에 남긴다(정보).</summary>
        private void SetStatus(string text) => Notify(NoticeLevel.Info, text);

        /// <summary>
        /// 알린다(메시지 상자 대신). 상태 줄에 보이고 알림 목록에 남는다. 성공·경고·오류는 창 위 알림 막대에도 띄운다.
        /// 경고·오류는 알림 목록을 열어 볼 때까지 상태 줄의 알림 배지에 센다.
        /// </summary>
        private void Notify(NoticeLevel level, string title, string? detail = null)
        {
            var notice = _notices.Add(level, title, detail);
            StatusText.Text = notice.Time.ToString("HH:mm:ss ", CultureInfo.InvariantCulture) + title;
            StatusText.SetResourceReference(TextBlock.ForegroundProperty,
                level == NoticeLevel.Error ? "Nx.Danger" : level == NoticeLevel.Warning ? "Nx.Warning" : "Nx.TextMuted");
            if (notice.ShowsBar) NoticeBar.Show(notice);
            if (NoticePopup.IsOpen) ShowNoticeList();
        }

        private void UpdateNoticeBadge()
        {
            var text = _notices.BadgeText();
            NoticeBadge.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            NoticeBadgeText.Text = text;
            NoticeBadge.SetResourceReference(Border.BackgroundProperty, _notices.UnreadErrors > 0 ? "Nx.Danger" : "Nx.Warning");
            AutomationProperties.SetName(NoticeButton, text.Length == 0 ? "알림 목록" : "알림 목록, 안 본 " + text);
        }

        private void OnNoticeButton(object sender, RoutedEventArgs e)
        {
            // 열린 목록 밖(이 단추)을 누르면 목록이 먼저 닫힌다. 그 누름으로 다시 열지 않는다.
            if ((DateTime.UtcNow - _noticeClosedAt).TotalMilliseconds < 300) return;
            OpenNotices();
        }

        private void OpenNotices()
        {
            ShowNoticeList();
            NoticePopup.IsOpen = true;
            _notices.MarkAllRead();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (NoticeList.Items.Count > 0 && NoticeList.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem first) first.Focus();
                else ClearNoticesButton.Focus();
            }), DispatcherPriority.Input);
        }

        private void ShowNoticeList()
        {
            var count = _notices.Items.Count;
            NoticeList.ItemsSource = _notices.Items.Select(n => new NoticeRow(n)).ToList();
            var problems = _notices.Problems;
            NoticeCountText.Text = count == 0 ? string.Empty : count + "개" + (problems > 0 ? " · 경고·오류 " + problems + "개" : string.Empty);
            NoNoticeText.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            NoticeList.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnClearNotices(object sender, RoutedEventArgs e)
        {
            _notices.Clear();
            ShowNoticeList();
            NoticeBar.Hide();
            ClearNoticesButton.Focus();
        }

        private void OnNoticePopupKey(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            NoticePopup.IsOpen = false;
            NoticeButton.Focus();
            e.Handled = true;
        }

        private void OnNoticePopupClosed(object? sender, EventArgs e)
        {
            _noticeClosedAt = DateTime.UtcNow;
            // 목록을 연 동안 온 경고·오류도 본 것으로 한다.
            _notices.MarkAllRead();
        }

        /// <summary>에뮬레이터가 삼킨 예외(처리기 오류 등)를 통신 기록에 알림으로 남긴다.</summary>
        private void OnEmulatorLog(object? sender, EmulatorLogEventArgs e)
        {
            Post(() =>
            {
                InsertComm(CommRow.ForNotice("에뮬레이터", "오류 — " + e.Source + ": " + e.Message));
                Notify(NoticeLevel.Error, "에뮬레이터 오류: " + e.Source, e.Message + Environment.NewLine + "통신 기록과 기록 파일에도 남겼다.");
            });
        }

        /// <summary>
        /// 다른 스레드(통신·워크플로우)에서 온 화면 갱신을 모아 한 번의 디스패처 작업으로 처리한다.
        /// 이벤트마다 디스패처에 올리면 간격 트리거나 클라이언트 쓰기가 몰릴 때 대기열이 쌓여 화면이 멈춘다.
        /// 몰리는 동안에는 입력·그리기가 먼저 돌고(Background 우선순위) 그동안 온 것을 한 번에 처리한다. 창을 닫은 뒤 온 것은 버린다.
        /// </summary>
        private void Post(Action update)
        {
            _posted.Enqueue(update);
            ScheduleFlush();
        }

        private void ScheduleFlush()
        {
            if (Interlocked.Exchange(ref _flushScheduled, 1) == 0) Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(FlushPosted));
        }

        private void FlushPosted()
        {
            Interlocked.Exchange(ref _flushScheduled, 0);
            var budget = MaxPostedPerFlush;
            try
            {
                while (budget-- > 0 && _posted.TryDequeue(out var update))
                {
                    if (!_closed) update();
                }
            }
            finally
            {
                // 다 못 했거나(한 번에 너무 많다) 갱신 하나가 예외를 냈으면 남은 것은 다음 차례에 한다.
                if (!_posted.IsEmpty) ScheduleFlush();
            }
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control && _editing != null)
            {
                SaveEditing();
                e.Handled = true;
                return;
            }

            // 글 칸 안에서는 글 칸의 되돌리기·복사를 쓴다. 워크플로우 탭에서 편집 중일 때만 노드에 쓴다.
            if (_editing is null || Tabs.SelectedIndex != WorkflowTab || Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase) return;
            if (Keyboard.FocusedElement is ComboBox combo && combo.IsEditable) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var modifiers = Keyboard.Modifiers;
            if (modifiers == ModifierKeys.Control && key == Key.Z) UndoRedo(redo: false);
            else if ((modifiers == ModifierKeys.Control && key == Key.Y) || (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.Z)) UndoRedo(redo: true);
            else if (modifiers == ModifierKeys.Control && key == Key.C && _shownNode != null) CopyNode();
            else if (modifiers == ModifierKeys.Control && key == Key.V && s_copiedNode != null) PasteNode();
            else if (modifiers == ModifierKeys.Control && key == Key.D && _shownNode != null) DuplicateNode();
            else return;
            e.Handled = true;
        }

        // ───────────────────────── 되돌리기·복사 ─────────────────────────

        private void OnUndo(object sender, RoutedEventArgs e) => UndoRedo(redo: false);

        private void OnRedo(object sender, RoutedEventArgs e) => UndoRedo(redo: true);

        private void OnCopyNode(object sender, RoutedEventArgs e) => CopyNode();

        private void OnPasteNode(object sender, RoutedEventArgs e) => PasteNode();

        private void OnDuplicateNode(object sender, RoutedEventArgs e) => DuplicateNode();

        private void UndoRedo(bool redo)
        {
            if (_editing is null || _history is null) return;
            CommitPendingEdits();
            var selected = FlowCanvas.SelectedNodeId;
            if (!(redo ? _history.Redo(_editing) : _history.Undo(_editing)))
            {
                SetStatus(redo ? "다시 할 것이 없다." : "되돌릴 것이 없다.");
                return;
            }

            _loading = true;
            try
            {
                WorkflowNameBox.Text = _editing.Name;
                ShowTrigger();
            }
            finally
            {
                _loading = false;
            }

            _dirty = !_history.IsAtSaved;
            FlowCanvas.Redraw();
            // 노드 객체가 새로 만들어졌으므로 같은 id라도 속성 칸을 다시 채운다.
            FlowCanvas.Select(selected != null && _editing.FindNode(selected) != null ? selected : null);
            ShowSelectedNode();
            ShowWorkflowInfo();
            UpdateUndoButtons();
            SetStatus((redo ? "다시 했다" : "되돌렸다") + (_dirty ? " (저장 안 함)" : " (저장한 내용과 같다)"));
        }

        private void UpdateUndoButtons()
        {
            UndoButton.IsEnabled = _history?.CanUndo == true;
            RedoButton.IsEnabled = _history?.CanRedo == true;
        }

        private void CopyNode()
        {
            var node = _shownNode;
            if (node is null) return;
            CommitPendingEdits();
            s_copiedNode = node.CloneAs(node.Id);
            SetStatus("노드를 복사했다: " + (node.Label ?? node.Id) + ". Ctrl+V로 붙인다(다른 워크플로우에도).");
        }

        private void PasteNode()
        {
            var source = s_copiedNode;
            if (_editing is null || source is null) return;
            CommitPendingEdits();
            var node = _editing.PasteNode(source, source.X + 30, source.Y + 30);
            MarkDirty();
            FlowCanvas.Redraw();
            FlowCanvas.Select(node.Id);
            FlowCanvas.ScrollToNode(node.Id);
            SetStatus("노드를 붙였다: " + node.Id + " (연결은 따라오지 않는다)");
        }

        private void DuplicateNode()
        {
            CopyNode();
            PasteNode();
        }

        private void OnCanvasMenuOpening(object sender, ContextMenuEventArgs e)
        {
            if (_editing is null)
            {
                e.Handled = true;
                return;
            }

            CanvasUndoItem.IsEnabled = _history?.CanUndo == true;
            CanvasRedoItem.IsEnabled = _history?.CanRedo == true;
            CanvasCopyItem.IsEnabled = _shownNode != null;
            CanvasDuplicateItem.IsEnabled = _shownNode != null;
            CanvasDeleteItem.IsEnabled = _shownNode != null;
            CanvasPasteItem.IsEnabled = s_copiedNode != null;
        }

        // ───────────────────────── 테마 ─────────────────────────

        private void OnThemeChecked(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            ThemeManager.Apply(sender == DarkThemeButton);
        }

        private void OnThemeApplied(object? sender, EventArgs e)
        {
            FlowCanvas.Redraw();
            ShowPacket(CommGrid.SelectedItem as CommRow);
            UpdateStatusBar();
        }

        // ───────────────────────── 장치 ─────────────────────────

        private void OnDeviceSelected(object sender, SelectionChangedEventArgs e)
        {
            var row = DeviceList.SelectedItem as DeviceRow;
            if (row?.Runtime == _device) return;
            CommitPendingEdits();
            if (!ConfirmDiscard())
            {
                _loading = true;
                DeviceList.SelectedItem = _devices.FirstOrDefault(d => d.Runtime == _device);
                _loading = false;
                return;
            }

            _dirty = false;
            _device = row?.Runtime;
            ShowEditor(null, null);
            ShowWorkflows();
            ShowTags();
            ShowFaults();
            UpdateCommSummary();
            UpdateStatusBar();
        }

        // ───────────────────────── 통신 이상 ─────────────────────────

        /// <summary>고른 장치에 지금 넣고 있는 통신 이상을 입력 칸에 보인다.</summary>
        private void ShowFaults()
        {
            var device = _device?.Device;
            FaultCard.IsEnabled = device != null;
            FaultToggleButton.IsEnabled = device != null;
            var faults = device?.Faults ?? new CommFaults();
            FaultScopeBox.SelectedIndex = (int)faults.Scope;
            FaultTagBox.Text = faults.Tag ?? string.Empty;
            FaultDelayBox.Text = faults.DelayMs.ToString(CultureInfo.InvariantCulture);
            FaultResponseBox.SelectedIndex = (int)faults.Response;
            FaultEndCodeBox.Text = faults.EndCode.ToString("X4", CultureInfo.InvariantCulture);
            FaultCountBox.Text = faults.Count.ToString(CultureInfo.InvariantCulture);
            FaultDisconnectBox.Text = faults.DisconnectEverySeconds.ToString(CultureInfo.InvariantCulture);
            ShowFaultState(faults, null);
        }

        private void ShowFaultState(CommFaults faults, string? error)
        {
            // 접어 둬도 켜져 있는 것이 보이게 도구 줄 단추에 적는다.
            FaultToggleText.Text = faults.IsActive ? "통신 이상 켜짐" : "통신 이상";
            AutomationProperties.SetName(FaultToggleButton, FaultToggleText.Text);
            if (faults.IsActive) FaultToggleIcon.SetResourceReference(TextBlock.ForegroundProperty, "Nx.Warning");
            else FaultToggleIcon.ClearValue(TextBlock.ForegroundProperty);
            if (faults.IsActive) FaultCard.Visibility = Visibility.Visible;
            FaultStateText.SetResourceReference(TextBlock.ForegroundProperty, error is null ? "Nx.TextMuted" : "Nx.Danger");
            FaultStateText.Text = error != null ? "! " + error : faults.IsActive ? "지금: " + faults.Describe() : "지금 넣는 이상이 없다.";
        }

        private void OnApplyFaults(object sender, RoutedEventArgs e)
        {
            var runtime = _device;
            var device = runtime?.Device;
            if (runtime is null || device is null) return;
            try
            {
                var faults = new CommFaults
                {
                    Scope = (FaultScope)Math.Max(0, FaultScopeBox.SelectedIndex),
                    Tag = FaultTagBox.Text,
                    DelayMs = ParseFaultNumber(FaultDelayBox.Text, "지연"),
                    Response = (FaultResponse)Math.Max(0, FaultResponseBox.SelectedIndex),
                    Count = ParseFaultNumber(FaultCountBox.Text, "횟수"),
                    DisconnectEverySeconds = ParseFaultNumber(FaultDisconnectBox.Text, "끊기"),
                };
                if (faults.Response == FaultResponse.ErrorEndCode)
                {
                    if (!CommFaults.TryParseEndCode(FaultEndCodeBox.Text, out var code)) throw new FormatException("오류 코드는 C059 같은 16진수다.");
                    faults.EndCode = code;
                }

                device.SetFaults(faults);
                var applied = device.Faults;
                ShowFaultState(applied, null);
                AddNotice(runtime, applied.IsActive ? "통신 이상을 켰다: " + applied.Describe() : "통신 이상을 모두 껐다.");
                SetStatus(runtime.Name + " 통신 이상: " + applied.Describe());
            }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is KeyNotFoundException)
            {
                // 메시지 상자 대신 카드에 바로 보인다(입력을 고치면서 볼 수 있게).
                ShowFaultState(device.Faults, ex.Message);
            }
        }

        private static int ParseFaultNumber(string text, string what)
        {
            var trimmed = text.Trim();
            if (trimmed.Length == 0) return 0;
            if (!int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                throw new FormatException(what + "는 정수로 적는다: '" + text + "'");
            return value;
        }

        private void OnToggleFaultPanel(object sender, RoutedEventArgs e) =>
            FaultCard.Visibility = FaultCard.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

        private void OnClearFaults(object sender, RoutedEventArgs e)
        {
            var runtime = _device;
            var device = runtime?.Device;
            if (runtime is null || device is null) return;
            var wasActive = device.Faults.IsActive;
            device.SetFaults(new CommFaults());
            ShowFaults();
            if (wasActive) AddNotice(runtime, "통신 이상을 모두 껐다.");
            SetStatus(runtime.Name + " 통신 이상을 모두 껐다.");
        }

        private void OnDisconnectClients(object sender, RoutedEventArgs e)
        {
            var device = _device?.Device;
            if (device is null) return;
            var count = device.ConnectedClientCount;
            device.DisconnectClients();
            SetStatus(device.Name + " 클라이언트 연결 " + count + "개를 끊었다(새 접속은 받는다).");
        }

        private void OnSuspendResume(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is DeviceRow row) || !(row.Runtime.Device is PlcDevice device)) return;
            if (device.IsListening) device.Suspend();
            else device.Resume();
            row.Refresh();
            UpdateStatusBar();
            AddNotice(row.Runtime, device.IsListening ? "다시 받기 시작" : "연결을 끊고 새 접속을 막음");
        }

        private void RefreshLive()
        {
            foreach (var row in _devices) row.Refresh();
            if (!_tagEditing && Tabs.SelectedIndex == TagTab) RefreshTagValues();
            if (Tabs.SelectedIndex == CommTab) UpdateCommSummary();
            UpdateStatusBar();
        }

        private void UpdateStatusBar()
        {
            var runtime = _device;
            var device = runtime?.Device;
            string dotKey;
            if (runtime is null)
            {
                dotKey = "Nx.TextSubtle";
                DeviceSummaryText.Text = _host is null ? "장치 없음" : "장치를 고른다";
            }
            else if (device is null)
            {
                dotKey = "Nx.Danger";
                DeviceSummaryText.Text = runtime.Name + " 시작하지 못했다";
            }
            else
            {
                dotKey = device.IsListening ? "Nx.Success" : "Nx.Warning";
                var endpoint = device.LocalEndPoint;
                var running = runtime.Engine?.Workflows.Count(w => w.IsRunning) ?? 0;
                UpdateWorkflowPauseButton();
                DeviceSummaryText.Text = runtime.Name + (device.IsListening ? " 받는 중" : " 끊음") +
                                         (endpoint is null ? string.Empty : " (" + endpoint.Address + ":" + endpoint.Port + ")") +
                                         " · 클라이언트 연결 " + device.ConnectedClientCount + " · 실행 중 워크플로우 " + running;
            }

            StatusDot.SetResourceReference(Shape.FillProperty, dotKey);
            LastEventText.Text = _lastEvent is DateTimeOffset at ? "마지막 이벤트 " + at.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) : string.Empty;
        }

        private void OnTabChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.OriginalSource != Tabs || WorkflowSidePanel is null) return;
            var comm = Tabs.SelectedIndex == CommTab;
            WorkflowSidePanel.Visibility = comm ? Visibility.Collapsed : Visibility.Visible;
            CommSidePanel.Visibility = comm ? Visibility.Visible : Visibility.Collapsed;
            if (Tabs.SelectedIndex == TagTab) RefreshTagValues();
            if (comm) UpdateCommSummary();
        }

        // ───────────────────────── 워크플로우 목록 ─────────────────────────

        private void ShowWorkflows()
        {
            var selectedPath = (WorkflowList.SelectedItem as WorkflowRow)?.Entry.FilePath ?? _editingPath;
            _loading = true;
            try
            {
                _workflowRows.Clear();
                var engine = _device?.Engine;
                WorkflowEmptyText.Visibility = engine != null && engine.Workflows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (engine is null) return;
                foreach (var entry in engine.Workflows) _workflowRows.Add(new WorkflowRow(entry));
                WorkflowList.SelectedItem = _workflowRows.FirstOrDefault(r => PathEquals(r.Entry.FilePath, selectedPath));
            }
            finally
            {
                _loading = false;
            }
        }

        private void OnWorkflowSelected(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            var row = WorkflowList.SelectedItem as WorkflowRow;
            if (row is null || PathEquals(row.Entry.FilePath, _editingPath)) return;
            CommitPendingEdits();
            if (!ConfirmDiscard())
            {
                _loading = true;
                WorkflowList.SelectedItem = _workflowRows.FirstOrDefault(r => PathEquals(r.Entry.FilePath, _editingPath));
                _loading = false;
                return;
            }

            try
            {
                ShowEditor(WorkflowModel.Load(row.Entry.FilePath), row.Entry.FilePath);
                if (Tabs.SelectedIndex != 0) Tabs.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                ShowEditor(null, null);
                Notify(NoticeLevel.Error, "워크플로우를 열지 못했다: " + Path.GetFileName(row.Entry.FilePath), row.Entry.FilePath + Environment.NewLine + ex.Message);
            }
        }

        private void OnNewWorkflow(object sender, RoutedEventArgs e)
        {
            var engine = _device?.Engine;
            CommitPendingEdits();
            if (engine is null || !ConfirmDiscard()) return;
            Directory.CreateDirectory(engine.Folder);
            var number = 1;
            string id;
            do
            {
                id = "workflow-" + number++;
            }
            while (File.Exists(Path.Combine(engine.Folder, id + ".workflow")));

            var model = new WorkflowModel(id, "새 워크플로우 " + (number - 1));
            model.AddNode(EmulatorNodeTypes.Find("log")!, 40, 40).Properties["message"] = JsonValues.String("시작");
            var path = Path.Combine(engine.Folder, id + ".workflow");
            model.Save(path);
            _dirty = false;
            _editingPath = path;
            engine.Reload();
            ShowEditor(WorkflowModel.Load(path), path);
            Tabs.SelectedIndex = 0;
            SetStatus("새 워크플로우: " + path);
        }

        /// <summary>
        /// 다른 편집기 등이 워크플로우 폴더를 바꿔 엔진이 다시 읽었다(목록은 WorkflowsChanged로 이미 다시 그렸다).
        /// 열어 둔 워크플로우가 바뀌었으면, 고친 것이 없을 때만 파일 내용으로 다시 연다. 고친 것이 있으면 그대로 두고 알린다.
        /// </summary>
        private void OnWorkflowFilesChanged(WorkflowEngine engine, WorkflowFilesChangedEventArgs e)
        {
            if (_device?.Engine != engine) return;
            var path = _editingPath;
            if (path is null || !e.Touches(path))
            {
                SetStatus("워크플로우 폴더가 바뀌어 다시 읽었다(파일 " + e.Count + "개).");
                return;
            }

            var name = Path.GetFileName(path);
            if (e.IsRemoved(path))
            {
                if (_dirty)
                {
                    Notify(NoticeLevel.Warning, "폴더에서 없어졌다: " + name + ". 고친 내용은 남아 있고, 저장하면 다시 만든다.");
                    return;
                }

                ShowEditor(null, null);
                SetStatus("폴더에서 없어져 편집기를 닫았다: " + name);
                return;
            }

            if (_dirty)
            {
                Notify(NoticeLevel.Warning, "밖에서 바뀌었다: " + name + ". 고친 내용은 그대로 두었다. 저장하면 덮어쓰고, 다시 읽기(↻)를 누르면 파일 내용으로 바꾼다.");
                return;
            }

            WorkflowModel model;
            try
            {
                model = WorkflowModel.Load(path);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                Notify(NoticeLevel.Warning, "밖에서 바뀌었는데 읽지 못했다: " + name + " — " + ex.Message);
                return;
            }

            // 이 화면이 막 저장한 것과 같으면 되돌리기 기록을 지우지 않도록 그대로 둔다.
            if (_editing != null && model.Snapshot().SequenceEqual(_editing.Snapshot())) return;

            var selected = FlowCanvas.SelectedNodeId;
            ShowEditor(model, path);
            if (selected != null && model.FindNode(selected) != null)
            {
                FlowCanvas.Select(selected);
                ShowSelectedNode();
            }

            SetStatus("밖에서 바뀌어 다시 열었다: " + name);
        }

        private void OnReloadWorkflows(object sender, RoutedEventArgs e)
        {
            CommitPendingEdits();
            if (!ConfirmDiscard()) return;
            _dirty = false;
            var path = _editingPath;
            _device?.Engine?.Reload();
            if (path != null && File.Exists(path)) ShowEditor(WorkflowModel.Load(path), path);
        }

        // ── 워크플로우 지우기

        private void OnDeleteWorkflow(object sender, RoutedEventArgs e)
        {
            if (_editingPath != null) DeleteWorkflow(_editingPath);
        }

        private void OnDeleteWorkflowMenu(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is WorkflowRow row) DeleteWorkflow(row.Entry.FilePath);
        }

        private void OnOpenWorkflowMenu(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is WorkflowRow row) WorkflowList.SelectedItem = row;
        }

        private void OnWorkflowListKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Delete || !(WorkflowList.SelectedItem is WorkflowRow row)) return;
            DeleteWorkflow(row.Entry.FilePath);
            e.Handled = true;
        }

        // 오른쪽 단추는 카드를 고르지(열지) 않고 메뉴만 연다. 열려 있는 편집을 건드리지 않는다.
        private void OnWorkflowListRightButtonDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

        /// <summary>
        /// 묻고 나서 워크플로우를 지운다. 파일은 휴지통으로 옮기고, 엔진은 그 워크플로우의 트리거를 풀고 돌고 있는 실행을 멈춘다.
        /// 열어 둔 워크플로우를 지우면 편집기를 비운다(저장 안 한 변경도 버린다고 물을 때 알린다).
        /// </summary>
        private void DeleteWorkflow(string path)
        {
            var engine = _device?.Engine;
            if (engine is null) return;
            var entry = engine.Workflows.FirstOrDefault(w => PathEquals(w.FilePath, path));
            var name = entry?.Name ?? Path.GetFileNameWithoutExtension(path);
            var editingThis = PathEquals(path, _editingPath);
            if (editingThis) CommitPendingEdits();

            var message = new StringBuilder();
            message.AppendLine("'" + name + "' 워크플로우를 지울까?");
            message.AppendLine();
            message.AppendLine("파일은 휴지통으로 옮긴다(휴지통에서 되살릴 수 있다).");
            message.AppendLine(path);
            if (entry != null && (entry.IsRunning || entry.HasPendingRun))
            {
                message.AppendLine();
                message.AppendLine("지금 돌고 있는 실행은 멈춘다.");
            }

            if (editingThis && _dirty)
            {
                message.AppendLine();
                message.AppendLine("저장하지 않은 변경도 함께 버린다.");
            }

            var answer = MessageBox.Show(this, message.ToString().TrimEnd(), "워크플로우 삭제", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;

            try
            {
                engine.Delete(path, MoveToRecycleBin);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is OperationCanceledException)
            {
                Notify(NoticeLevel.Error, "워크플로우를 지우지 못했다: " + Path.GetFileName(path), path + Environment.NewLine + ex.Message);
                return;
            }

            if (editingThis)
            {
                _dirty = false;
                ShowEditor(null, null);
            }

            ShowWorkflows();
            SetStatus("워크플로우를 지웠다(휴지통): " + path);

            // 지운 카드에 있던 포커스를 남은 카드로 돌린다(키보드로 이어서 고르거나 지울 수 있게). 고르지는 않는다.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                var target = WorkflowList.SelectedItem ?? _workflowRows.FirstOrDefault();
                if (target != null && WorkflowList.ItemContainerGenerator.ContainerFromItem(target) is ListBoxItem item) item.Focus();
                else WorkflowList.Focus();
            }));
        }

        /// <summary>파일을 휴지통으로 옮긴다. 이미 없으면 그냥 넘어간다.</summary>
        private static void MoveToRecycleBin(string path)
        {
            if (!File.Exists(path)) return;
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }

        private static bool PathEquals(string? a, string? b) =>
            a != null && b != null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

        // ───────────────────────── 편집기 ─────────────────────────

        private void ShowEditor(WorkflowModel? model, string? path)
        {
            _editing = model;
            _editingPath = path;
            _dirty = false;
            _history = model is null ? null : new WorkflowHistory(model);
            _loading = true;
            try
            {
                var open = model != null;
                foreach (var element in new UIElement[] { WorkflowNameBox, DeleteWorkflowButton, CheckButton, SaveButton, RunButton, InspectorPanel, CanvasToolbar })
                    element.IsEnabled = open;
                CanvasToolbar.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                UpdateWorkflowPauseButton();
                EmptyEditorText.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
                FlowCanvas.Model = model;
                WorkflowNameBox.Text = model?.Name ?? string.Empty;
                FillTriggerTags();
                ShowTrigger();
                ShowWorkflowInfo();
                ShowSelectedNode();
                UpdateUndoButtons();
            }
            finally
            {
                _loading = false;
            }

            if (model != null)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    FlowCanvas.Zoom = 1.0;
                    CanvasScroll.ScrollToHome();
                }));
            }
        }

        private void ShowWorkflowInfo()
        {
            WorkflowInfoText.Text = _editing is null || _editingPath is null
                ? string.Empty
                : _editing.Trigger.Describe() + " · " + Path.GetFileName(_editingPath) + (_dirty ? " · 저장 안 함" : string.Empty);
        }

        /// <param name="mergeKey">잇달아 오는 같은 종류의 변경(이름 칸 글자 등)을 되돌리기 한 단계로 합칠 열쇠.</param>
        private void MarkDirty(string? mergeKey = null)
        {
            if (_editing is null || _loading) return;
            _history?.Record(_editing, mergeKey);
            _dirty = _history is null || !_history.IsAtSaved;
            UpdateUndoButtons();
            ShowWorkflowInfo();
            SetStatus((_dirty ? "저장 안 한 변경: " : "저장한 내용과 같다: ") + _editing.Name);
        }

        private bool ConfirmDiscard()
        {
            if (!_dirty || _editing is null || _editingPath is null) return true;
            var answer = MessageBox.Show(this, "'" + _editing.Name + "'의 변경을 저장할까?", "저장 안 한 변경", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) return false;
            if (answer == MessageBoxResult.Yes) return SaveEditing();
            _dirty = false;
            return true;
        }

        private bool SaveEditing()
        {
            if (_editing is null || _editingPath is null) return false;
            CommitPendingEdits();
            try
            {
                _editing.Save(_editingPath);
            }
            catch (Exception ex)
            {
                Notify(NoticeLevel.Error, "저장하지 못했다: " + _editing.Name, _editingPath + Environment.NewLine + ex.Message);
                return false;
            }

            _dirty = false;
            _history?.MarkSaved();
            ShowWorkflowInfo();
            _device?.Engine?.Reload();
            var (_, errors) = _editing.Compile();
            if (errors.Count > 0)
                Notify(NoticeLevel.Warning, "저장했지만 오류가 " + errors.Count + "개 있어 실행되지 않는다: " + _editing.Name, string.Join(Environment.NewLine, errors));
            else SetStatus("저장: " + _editingPath);
            return true;
        }

        /// <summary>글 상자에 남아 있는 입력을 모델에 넣는다(포커스를 잃기 전에 저장을 누른 경우).</summary>
        private void CommitPendingEdits()
        {
            if (Keyboard.FocusedElement is TextBox box) box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            ApplyNodeLabel();
            ApplyTrigger();
        }

        private void OnSaveWorkflow(object sender, RoutedEventArgs e) => SaveEditing();

        private void OnCheckWorkflow(object sender, RoutedEventArgs e)
        {
            if (_editing is null) return;
            CommitPendingEdits();
            var (_, errors) = _editing.Compile();
            var warnings = _device?.Device is PlcDevice device ? _editing.CheckTags(device.Catalog) : Array.Empty<string>();
            var lines = errors.Select(error => "오류: " + error).Concat(warnings.Select(warning => "경고: " + warning)).ToList();
            if (lines.Count == 0) Notify(NoticeLevel.Success, "검사: " + _editing.Name + " — 문제 없음");
            else
                Notify(errors.Count > 0 ? NoticeLevel.Error : NoticeLevel.Warning,
                    "검사: " + _editing.Name + " — " + (errors.Count > 0 ? "오류 " + errors.Count + "개" : string.Empty) +
                    (errors.Count > 0 && warnings.Count > 0 ? ", " : string.Empty) + (warnings.Count > 0 ? "경고 " + warnings.Count + "개" : string.Empty),
                    string.Join(Environment.NewLine, lines));
        }

        private async void OnRunWorkflow(object sender, RoutedEventArgs e)
        {
            var engine = _device?.Engine;
            if (engine is null || _editingPath is null) return;
            CommitPendingEdits();
            if (_dirty)
            {
                var answer = MessageBox.Show(this, "실행은 저장된 파일로 한다. 먼저 저장할까?", "실행", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (answer == MessageBoxResult.Cancel) return;
                if (answer == MessageBoxResult.Yes && !SaveEditing()) return;
            }

            var entry = engine.Workflows.FirstOrDefault(w => PathEquals(w.FilePath, _editingPath));
            if (entry is null) return;
            var summary = await engine.RunAsync(entry, "수동 실행");
            if (summary is null) return;
            var ran = entry.Name + " 실행 #" + summary.RunId + ": " + summary.Status;
            if (summary.Fault is null) SetStatus(ran);
            else Notify(NoticeLevel.Warning, ran, summary.Fault);
        }

        // ── 정지·재개

        private WorkflowEntry? EditingEntry =>
            _editingPath is null ? null : _device?.Engine?.Workflows.FirstOrDefault(w => PathEquals(w.FilePath, _editingPath));

        /// <summary>
        /// 머리의 정지·재개 단추. 정지했으면 "재개", 아니면 "정지"다. 정지는 돌고 있거나 자동 트리거(시작·쓰기·간격)가 있을 때만 켠다
        /// (수동 실행 워크플로우는 돌고 있을 때만 멈출 것이 있다).
        /// </summary>
        private void UpdateWorkflowPauseButton()
        {
            var entry = EditingEntry;
            var paused = entry?.IsPaused == true;
            PauseWorkflowIcon.Text = paused ? IconGlyphs.Play : IconGlyphs.Stop;
            PauseWorkflowText.Text = paused ? "재개" : "정지";
            AutomationProperties.SetName(PauseWorkflowButton, paused ? "워크플로우 재개" : "워크플로우 정지");
            PauseWorkflowButton.ToolTip = paused
                ? "자동 실행(트리거)을 다시 켠다"
                : "돌고 있는 실행을 멈추고 자동 실행(트리거)도 멈춘다";
            PauseWorkflowButton.IsEnabled = entry != null && entry.IsRunnable &&
                                            (paused || entry.IsRunning || entry.HasPendingRun || entry.Trigger.Kind != TriggerKind.Manual);
        }

        private void OnTogglePauseWorkflow(object sender, RoutedEventArgs e)
        {
            if (_editingPath != null) TogglePause(_editingPath);
        }

        private void OnTogglePauseWorkflowMenu(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is WorkflowRow row) TogglePause(row.Entry.FilePath);
        }

        private void TogglePause(string path)
        {
            var engine = _device?.Engine;
            var entry = engine?.Workflows.FirstOrDefault(w => PathEquals(w.FilePath, path));
            if (engine is null || entry is null || !entry.IsRunnable) return;
            if (entry.IsPaused)
            {
                engine.Resume(path);
                SetStatus("재개했다: " + entry.Name + " — 자동 실행을 다시 켰다.");
            }
            else
            {
                engine.Pause(path);
                SetStatus("정지했다: " + entry.Name + " — 자동 실행을 멈췄다. 재개하면 다시 켠다.");
            }

            var row = _workflowRows.FirstOrDefault(r => PathEquals(r.Entry.FilePath, path));
            if (row != null) row.IsPaused = entry.IsPaused;
            UpdateWorkflowPauseButton();
        }

        private void OnLayout(object sender, RoutedEventArgs e)
        {
            if (_editing is null) return;
            _editing.Layout();
            FlowCanvas.Redraw();
            MarkDirty();
        }

        private void OnWorkflowNameChanged(object sender, TextChangedEventArgs e)
        {
            if (_editing is null || _loading) return;
            _editing.Name = WorkflowNameBox.Text;
            MarkDirty("name");
        }

        // ── 캔버스 확대·축소

        private void OnZoomIn(object sender, RoutedEventArgs e) => FlowCanvas.ZoomAround(FlowCanvas.Zoom + 0.1);

        private void OnZoomOut(object sender, RoutedEventArgs e) => FlowCanvas.ZoomAround(FlowCanvas.Zoom - 0.1);

        private void OnFitCanvas(object sender, RoutedEventArgs e) => FlowCanvas.FitToViewport(1.25);

        /// <summary>휠은 마우스 자리를 중심으로 확대·축소한다. Shift+휠은 옆으로 스크롤한다. 화면 이동은 빈 곳을 끈다.</summary>
        private void OnCanvasWheel(object sender, MouseWheelEventArgs e)
        {
            e.Handled = true;
            if (Keyboard.Modifiers == ModifierKeys.Shift)
            {
                CanvasScroll.ScrollToHorizontalOffset(CanvasScroll.HorizontalOffset - e.Delta);
                return;
            }

            FlowCanvas.ZoomAround(FlowCanvas.Zoom + (e.Delta > 0 ? 0.1 : -0.1), e.GetPosition(CanvasScroll));
        }

        private void OnCanvasScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.ViewportWidthChange != 0 || e.ViewportHeightChange != 0)
                FlowCanvas.Viewport = new Size(CanvasScroll.ViewportWidth, CanvasScroll.ViewportHeight);
        }

        private void OnCanvasKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Delete || _shownNode is null) return;
            OnDeleteNode(sender, e);
            e.Handled = true;
        }

        // ── 트리거

        private void FillTriggerTags()
        {
            var catalog = _device?.Device?.Catalog;
            TriggerTagBox.ItemsSource = catalog is null
                ? new List<string>()
                : catalog.IoTags.Select(t => t.IoName).Concat(catalog.Blocks.Select(b => b.Name)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private void FillTriggerItems()
        {
            var block = _device?.Device?.Catalog.FindBlock(TriggerTagBox.Text);
            var items = new List<string> { string.Empty };
            if (block != null) items.AddRange(block.Items.Select(i => i.Name));
            var text = TriggerItemBox.Text;
            TriggerItemBox.ItemsSource = items;
            TriggerItemBox.Text = text;
        }

        private void ShowTrigger()
        {
            var trigger = _editing?.Trigger ?? new TriggerSpec();
            TriggerKindBox.SelectedItem = TriggerKindBox.Items.Cast<Choice<TriggerKind>>().First(c => c.Value == trigger.Kind);
            TriggerTagBox.Text = trigger.Tag ?? string.Empty;
            FillTriggerItems();
            TriggerItemBox.Text = trigger.Item ?? string.Empty;
            TriggerOpBox.SelectedItem = TriggerOpBox.Items.Cast<Choice<string>>().FirstOrDefault(c => c.Value == Condition.Normalize(trigger.Op));
            TriggerValueBox.Text = trigger.Value ?? string.Empty;
            TriggerAlsoBox.Text = trigger.Also ?? string.Empty;
            TriggerMatchBox.SelectedItem = TriggerMatchBox.Items.Cast<Choice<string>>().FirstOrDefault(c => c.Value == MatchOf(trigger.Match));
            TriggerIntervalBox.Text = trigger.IntervalMs.ToString(CultureInfo.InvariantCulture);
            TriggerAnySourceBox.IsChecked = trigger.AnySource;
            TriggerQueueBox.IsChecked = trigger.QueueWhileRunning;
            EnableTriggerFields(trigger.Kind);
        }

        private void EnableTriggerFields(TriggerKind kind)
        {
            var write = kind == TriggerKind.Write;
            TriggerTagBox.IsEnabled = write;
            TriggerItemBox.IsEnabled = write;
            TriggerOpBox.IsEnabled = write;
            TriggerValueBox.IsEnabled = write;
            TriggerAlsoBox.IsEnabled = write;
            TriggerMatchBox.IsEnabled = write;
            TriggerAnySourceBox.IsEnabled = write;
            TriggerIntervalBox.IsEnabled = kind == TriggerKind.Interval;
            TriggerQueueBox.IsEnabled = write || kind == TriggerKind.Manual;
        }

        private void OnTriggerChanged(object sender, RoutedEventArgs e)
        {
            if (_loading || _editing is null) return;
            ApplyTrigger();
        }

        private void ApplyTrigger()
        {
            if (_editing is null || _loading) return;
            var trigger = _editing.Trigger.Clone();
            trigger.Kind = (TriggerKindBox.SelectedItem as Choice<TriggerKind>)?.Value ?? TriggerKind.Manual;
            trigger.Tag = Blank(TriggerTagBox.Text);
            trigger.Item = Blank(TriggerItemBox.Text);
            trigger.Op = (TriggerOpBox.SelectedItem as Choice<string>)?.Value ?? "eq";
            trigger.Value = Blank(TriggerValueBox.Text);
            trigger.Also = Blank(TriggerAlsoBox.Text);
            trigger.Match = (TriggerMatchBox.SelectedItem as Choice<string>)?.Value ?? ConditionList.All;
            trigger.AnySource = TriggerAnySourceBox.IsChecked == true;
            trigger.QueueWhileRunning = TriggerQueueBox.IsChecked == true;
            if (int.TryParse(TriggerIntervalBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var interval) && interval > 0)
                trigger.IntervalMs = interval;
            else
                TriggerIntervalBox.Text = trigger.IntervalMs.ToString(CultureInfo.InvariantCulture);

            EnableTriggerFields(trigger.Kind);
            if (trigger.Describe() == _editing.Trigger.Describe() && trigger.AnySource == _editing.Trigger.AnySource && trigger.IntervalMs == _editing.Trigger.IntervalMs &&
                trigger.QueueWhileRunning == _editing.Trigger.QueueWhileRunning)
                return;
            _editing.Trigger = trigger;
            MarkDirty();
            var problem = trigger.Problem();
            if (problem != null) Notify(NoticeLevel.Warning, "트리거: " + problem);
        }

        private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text!.Trim();

        /// <summary>파일의 조건 묶기 글을 all·any로. 모르는 글이면 all로 보인다(트리거 검사가 알린다).</summary>
        private static string MatchOf(string? match)
        {
            try
            {
                return ConditionList.NormalizeMatch(match);
            }
            catch (FormatException)
            {
                return ConditionList.All;
            }
        }

        // ── 노드

        private NodeModel? SelectedNode => FlowCanvas.SelectedNodeId is string id ? _editing?.FindNode(id) : null;

        private string NodeName(string nodeId)
        {
            var node = _editing?.FindNode(nodeId);
            return node is null || string.IsNullOrWhiteSpace(node.Label) ? nodeId : node.Label + " (" + nodeId + ")";
        }

        private void ShowSelectedNode()
        {
            var wasLoading = _loading;
            _loading = true;
            try
            {
                var node = SelectedNode;
                _shownNode = node;
                foreach (var row in _properties) row.PropertyChanged -= OnPropertyRowChanged;
                _properties.Clear();

                NodeEmptyText.Visibility = node is null ? Visibility.Visible : Visibility.Collapsed;
                NodeDetails.Visibility = node is null ? Visibility.Collapsed : Visibility.Visible;
                NodeLabelBox.Text = node?.Label ?? string.Empty;
                NodeJoinBox.SelectedItem = node is null ? null : NodeJoinBox.Items.Cast<Choice<WorkflowJoinPolicy>>().FirstOrDefault(c => c.Value == node.JoinPolicy);
                ShowNodeHeader();
                if (node?.Type != null)
                {
                    foreach (var property in node.Type.Properties)
                    {
                        var row = new PropertyRow(property, node.GetText(property.Name));
                        row.PropertyChanged += OnPropertyRowChanged;
                        _properties.Add(row);
                    }
                }

                ShowPorts();
                EdgeHintText.Text = node is null
                    ? "캔버스에서 노드를 고르면 그 노드에서 나가는 연결을 만든다."
                    : NodeName(node.Id) + "에서 나가는 연결을 만든다. 포트에 연결이 없으면 그 갈래는 거기서 끝난다.";
                EdgePortBox.ItemsSource = node?.OutputPorts ?? (IReadOnlyList<string>)Array.Empty<string>();
                EdgePortBox.SelectedIndex = node is null ? -1 : 0;
                EdgeTargetBox.ItemsSource = _editing?.Nodes.Where(n => n != node).Select(n => n.Id).ToList() ?? new List<string>();
                ShowEdges();
                if (node != null && InspectorTabs.SelectedIndex == 1) InspectorTabs.SelectedIndex = 0;
            }
            finally
            {
                _loading = wasLoading;
            }
        }

        private void ShowNodeHeader()
        {
            var node = _shownNode;
            if (node is null) return;
            NodeIconText.Text = IconGlyphs.OfNodeType(node.TypeId);
            NodeTitleText.Text = string.IsNullOrWhiteSpace(node.Label) ? node.Id : node.Label;
            NodeIdText.Text = node.Id;
            NodeTypeText.Text = node.Type is null ? "알 수 없는 노드 형식 " + node.TypeId : node.Type.DisplayName + "  (" + node.TypeId + ")";
            NodeDescriptionText.Text = node.Type?.Description ?? string.Empty;
        }

        private void ShowPorts()
        {
            var node = _shownNode;
            PortList.ItemsSource = node is null || _editing is null
                ? new List<PortRow>()
                : node.OutputPorts.Select(p => new PortRow(p, _editing.Edges.Where(e => e.FromNode == node.Id && e.FromPort == p).Select(e => NodeName(e.ToNode)))).ToList();
        }

        private void ShowEdges()
        {
            var node = _shownNode;
            EdgeList.ItemsSource = node is null || _editing is null
                ? new List<EdgeModel>()
                : _editing.Edges.Where(e => e.FromNode == node.Id || e.ToNode == node.Id).ToList();
        }

        private void OnShowNodeTypes(object sender, RoutedEventArgs e) => AddNodePopup.IsOpen = true;

        private void OnAddNodeOfType(object sender, RoutedEventArgs e)
        {
            AddNodePopup.IsOpen = false;
            if (_editing is null || !((sender as FrameworkElement)?.DataContext is NodeTypeChoice choice)) return;
            var type = choice.Info;
            var from = _shownNode;
            var x = from != null ? from.X + WorkflowCanvas.NodeWidth + 70 : _editing.Nodes.Select(n => n.X + WorkflowCanvas.NodeWidth + 70).DefaultIfEmpty(40).Max();
            var y = from?.Y ?? 40;
            while (_editing.Nodes.Any(n => Math.Abs(n.X - x) < 20 && Math.Abs(n.Y - y) < WorkflowCanvas.NodeHeight)) y += WorkflowCanvas.NodeHeight + 40;
            var node = _editing.AddNode(type, x, y);

            // 고른 노드에서 비어 있는 첫 출력 포트를 새 노드로 잇는다.
            if (from != null)
            {
                var port = from.OutputPorts.FirstOrDefault(p => !_editing.Edges.Any(ed => ed.FromNode == from.Id && ed.FromPort == p));
                if (port != null) _editing.Edges.Add(new EdgeModel(_editing.NewEdgeId(), from.Id, port, node.Id));
            }

            MarkDirty();
            FlowCanvas.Redraw();
            FlowCanvas.Select(node.Id);
            FlowCanvas.ScrollToNode(node.Id);
        }

        private void OnDeleteNode(object sender, RoutedEventArgs e)
        {
            var node = _shownNode;
            if (_editing is null || node is null) return;
            _editing.RemoveNode(node.Id);
            MarkDirty();
            FlowCanvas.Select(null);
            FlowCanvas.Redraw();
        }

        private void OnNodeLabelChanged(object sender, RoutedEventArgs e)
        {
            if (!_loading) ApplyNodeLabel();
        }

        private void ApplyNodeLabel()
        {
            var node = _shownNode;
            if (node is null || _loading) return;
            var label = Blank(NodeLabelBox.Text);
            if (label == node.Label) return;
            node.Label = label;
            MarkDirty();
            ShowNodeHeader();
            FlowCanvas.Redraw();
        }

        private void OnNodeJoinChanged(object sender, SelectionChangedEventArgs e)
        {
            var node = _shownNode;
            if (_loading || node is null || !(NodeJoinBox.SelectedItem is Choice<WorkflowJoinPolicy> choice) || choice.Value == node.JoinPolicy) return;
            node.JoinPolicy = choice.Value;
            MarkDirty();
        }

        private void OnPropertyRowChanged(object? sender, PropertyChangedEventArgs e)
        {
            var node = _shownNode;
            if (_loading || node is null || e.PropertyName != nameof(PropertyRow.Value) || !(sender is PropertyRow row)) return;
            if (row.Value == node.GetText(row.Info.Name))
            {
                row.Error = null;
                return;
            }

            try
            {
                node.SetText(row.Info, row.Value);
            }
            catch (FormatException ex)
            {
                // 고칠 수 있게 친 글은 두고, 칸 아래에 이유를 보인다(모델은 앞 값 그대로).
                row.Error = ex.Message;
                return;
            }

            row.Error = null;
            MarkDirty();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                row.Reset(node.GetText(row.Info.Name));
                FlowCanvas.Redraw();
            }));
        }

        // ── 연결

        private void OnAddEdge(object sender, RoutedEventArgs e)
        {
            var node = _shownNode;
            if (_editing is null || node is null || !(EdgePortBox.SelectedItem is string port) || !(EdgeTargetBox.SelectedItem is string target)) return;
            if (_editing.Edges.Any(ed => ed.FromNode == node.Id && ed.FromPort == port && ed.ToNode == target)) return;
            _editing.Edges.Add(new EdgeModel(_editing.NewEdgeId(), node.Id, port, target));
            MarkDirty();
            FlowCanvas.Redraw();
            ShowEdges();
            ShowPorts();
        }

        private void OnDeleteEdge(object sender, RoutedEventArgs e)
        {
            if (_editing is null || !((sender as FrameworkElement)?.DataContext is EdgeModel edge)) return;
            _editing.Edges.Remove(edge);
            MarkDirty();
            FlowCanvas.Redraw();
            ShowEdges();
            ShowPorts();
        }

        // ───────────────────────── 진행 ─────────────────────────

        private void OnProgress(object? sender, RunEvent e)
        {
            Post(() =>
            {
                _lastEvent = e.Timestamp;
                var engine = sender as WorkflowEngine;
                var interval = engine?.Workflows.FirstOrDefault(w => w.Id == e.WorkflowId)?.Trigger.Kind == TriggerKind.Interval;
                if (!(interval && HideIntervalRunsBox.IsChecked == true))
                {
                    _runs.Insert(0, new RunRow(e));
                    while (_runs.Count > MaxRunRows) _runs.RemoveAt(_runs.Count - 1);
                    RunCountText.Text = _runs.Count + "줄";
                }

                if (engine == null || engine != _device?.Engine) return;
                UpdateWorkflowRow(e);
                if (_editing?.Id == e.WorkflowId) UpdateCanvas(e);
            });
        }

        private void UpdateWorkflowRow(RunEvent e)
        {
            var row = _workflowRows.FirstOrDefault(r => r.Entry.Id == e.WorkflowId);
            if (row is null || !row.Entry.IsRunnable) return;
            switch (e.Kind)
            {
                case RunEventKind.RunStarted:
                    row.Started(e.RunId);
                    break;
                case RunEventKind.RunFinished:
                    row.Finished(e.Status == WorkflowRunStatusText.Succeeded, e.Timestamp, e.Status ?? string.Empty);
                    break;
                case RunEventKind.Notice when e.Status == "예약":
                    row.Queued();
                    break;
                case RunEventKind.Notice when e.Status == "정지" || e.Status == "재개":
                    row.IsPaused = e.Status == "정지";
                    break;
            }

            UpdateWorkflowPauseButton();
        }

        private void UpdateCanvas(RunEvent e)
        {
            switch (e.Kind)
            {
                case RunEventKind.RunStarted:
                    FlowCanvas.ClearStates();
                    break;
                case RunEventKind.NodeStarted when e.NodeId != null:
                    FlowCanvas.SetNodeState(e.NodeId, NodeVisualState.Running, null, e.Timestamp);
                    break;
                case RunEventKind.NodeFinished when e.NodeId != null:
                    var failed = e.Status == "실패" || e.Status == "취소";
                    FlowCanvas.SetNodeState(e.NodeId, failed ? NodeVisualState.Failed : NodeVisualState.Succeeded, failed ? null : e.Status, e.Timestamp);
                    break;
            }
        }

        private void OnClearRuns(object sender, RoutedEventArgs e)
        {
            _runs.Clear();
            RunCountText.Text = string.Empty;
            FlowCanvas.ClearStates();
        }

        // ───────────────────────── 태그 ─────────────────────────

        private void ShowTags()
        {
            _tags.Clear();
            var device = _device?.Device;
            var watch = _device != null && _tagWatches.TryGetValue(_device, out var w) ? w : null;
            UpdateWatchSummary();
            if (device is null)
            {
                ShowTagWarnings(_device?.Error ?? string.Empty, _device?.Error != null);
                return;
            }

            foreach (var block in device.Catalog.Blocks)
            {
                var ioTags = device.Catalog.IoTagsOf(block).ToList();
                foreach (var item in block.Items) _tags.Add(new TagRow(block, item, ioTags) { Pinned = watch?.IsPinned(item) == true });
            }

            var summary = "MAP " + device.Catalog.Blocks.Count + "블록, IOConfig " + device.Catalog.IoTags.Count + "태그.";
            var initValues = _device!.InitValues;
            var snapshot = _device.Snapshot;
            if (initValues.Written.Count > 0) summary += " 띄울 때 IOConfig 초기값 " + initValues.Written.Count + "개를 썼다.";
            if (snapshot.Written.Count > 0) summary += " 띄울 때 메모리 상태 파일에서 블록 " + snapshot.Written.Count + "개를 썼다.";
            var warnings = device.Catalog.Warnings.Concat(initValues.Problems).Concat(snapshot.Problems).ToList();
            if (warnings.Count == 0)
                ShowTagWarnings(summary + " 경고 없음.", false);
            else
                ShowTagWarnings(summary + " 경고 " + warnings.Count + "개" + Environment.NewLine + string.Join(Environment.NewLine, warnings), true);
            RefreshTagValues();
        }

        private void ShowTagWarnings(string text, bool warning)
        {
            TagWarningsBox.Text = text;
            TagWarningsIcon.Text = warning ? "" : "";
            TagWarningsIcon.SetResourceReference(TextBlock.ForegroundProperty, warning ? "Nx.Warning" : "Nx.TextMuted");
            TagWarningsBox.SetResourceReference(ForegroundProperty, warning ? "Nx.Warning" : "Nx.TextMuted");
        }

        private void RefreshTagValues()
        {
            var device = _device?.Device;
            if (device is null) return;
            foreach (var row in _tags)
            {
                try
                {
                    row.Value = device.ReadItem(row.Block, row.Item);
                }
                catch (Exception ex)
                {
                    row.Value = "! " + ex.Message;
                }
            }
        }

        private void OnTagEdited(object sender, DataGridCellEditEndingEventArgs e)
        {
            _tagEditing = false;
            var device = _device?.Device;
            if (e.EditAction != DataGridEditAction.Commit || device is null || !(e.Row.Item is TagRow row) || !(e.EditingElement is TextBox box)) return;
            try
            {
                device.WriteItem(row.Block, row.Item, box.Text);
                SetStatus(row.BlockName + "." + row.ItemName + " = " + box.Text);
            }
            catch (Exception ex)
            {
                // 칸을 닫지 않고 빨갛게 둔다. Esc로 되돌린다.
                e.Cancel = true;
                _tagEditing = true;
                box.SetResourceReference(BackgroundProperty, "Nx.DangerSoft");
                box.ToolTip = ex.Message;
                AutomationProperties.SetItemStatus(box, "오류: " + ex.Message);
                Notify(NoticeLevel.Warning, row.BlockName + "." + row.ItemName + " 값을 쓰지 못했다: " + ex.Message, "칸을 고치거나 Esc로 되돌린다.");
                return;
            }

            Dispatcher.BeginInvoke(new Action(RefreshTagValues));
        }

        private void OnSaveMemory(object sender, RoutedEventArgs e)
        {
            var device = _device?.Device;
            if (device is null)
            {
                Notify(NoticeLevel.Warning, "떠 있는 장치가 없어 상태를 저장하지 못한다.");
                return;
            }

            var dialog = new SaveFileDialog
            {
                Filter = SettingsWindow.MemoryStateFilter,
                FileName = device.Name + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + MemorySnapshot.Extension,
                Title = device.Name + " 메모리 상태 저장",
            };
            if (_settingsPath != null) dialog.InitialDirectory = Path.GetDirectoryName(_settingsPath);
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                var snapshot = MemorySnapshot.Capture(device);
                snapshot.Save(dialog.FileName);
                SetStatus(device.Name + " 블록 " + snapshot.Blocks.Count + "개 저장: " + dialog.FileName);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Notify(NoticeLevel.Error, "메모리 상태를 저장하지 못했다", dialog.FileName + Environment.NewLine + ex.Message);
            }
        }

        private void OnLoadMemory(object sender, RoutedEventArgs e)
        {
            var device = _device?.Device;
            if (device is null)
            {
                Notify(NoticeLevel.Warning, "떠 있는 장치가 없어 상태를 불러오지 못한다.");
                return;
            }

            var dialog = new OpenFileDialog { Filter = SettingsWindow.MemoryStateFilter, Title = device.Name + "에 메모리 상태 불러오기" };
            if (_settingsPath != null) dialog.InitialDirectory = Path.GetDirectoryName(_settingsPath);
            if (dialog.ShowDialog(this) != true) return;
            WriteReport report;
            try
            {
                report = MemorySnapshot.Load(dialog.FileName).Apply(device);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is System.Text.Json.JsonException)
            {
                Notify(NoticeLevel.Error, "메모리 상태를 불러오지 못했다", dialog.FileName + Environment.NewLine + ex.Message);
                return;
            }

            RefreshTagValues();
            var text = device.Name + "에 블록 " + report.Written.Count + "개를 썼다: " + Path.GetFileName(dialog.FileName);
            if (report.Problems.Count == 0)
            {
                SetStatus(text);
                return;
            }

            Notify(NoticeLevel.Warning, text + ", " + report.Problems.Count + "개는 건너뜀", "쓰지 못한 블록" + Environment.NewLine + string.Join(Environment.NewLine, report.Problems));
        }

        /// <summary>핀을 누르거나 화면 읽기 프로그램이 바꿀 때. 줄을 다시 쓸 때 바인딩이 바꾼 것은 값이 같아 그냥 지나간다.</summary>
        private void OnTagPinChanged(object sender, RoutedEventArgs e)
        {
            if (!(sender is CheckBox box) || !(box.DataContext is TagRow row)) return;
            var pin = box.IsChecked == true;
            if (row.Pinned == pin) return;
            if (_device is null || !_tagWatches.TryGetValue(_device, out var watch))
            {
                box.SetCurrentValue(CheckBox.IsCheckedProperty, row.Pinned);
                return;
            }

            var key = TagWatch.Key(row.Block, row.Item);
            if (!_pins.TryGetValue(_device.Name, out var pins)) _pins[_device.Name] = pins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (pin)
            {
                watch.Pin(row.Block, row.Item);
                pins.Add(key);
            }
            else
            {
                watch.Unpin(row.Item);
                pins.Remove(key);
            }

            row.Pinned = pin;
            UpdateWatchSummary();
        }

        /// <summary>통신 스레드에서도 불린다. 바뀐 값만 화면 스레드로 넘긴다.</summary>
        private void OnWatchedWrite(DeviceRuntime runtime, TagWatch watch, McDeviceWrittenEventArgs e)
        {
            var changes = watch.OnWritten(e);
            if (changes.Count == 0) return;
            var rows = changes.Select(c => new WatchRow(c, string.Join(", ", watch.Device.Catalog.IoTagsOf(c.Block).Select(t => t.IoName)))).ToList();
            Post(() =>
            {
                foreach (var row in rows)
                {
                    _watch.Insert(0, row);
                    if (_watch.Count > MaxWatchRows) _watch.RemoveAt(_watch.Count - 1);
                }

                UpdateWatchSummary();
            });
        }

        private const int MaxWatchRows = 2000;

        private void UpdateWatchSummary()
        {
            var pinned = _device != null && _tagWatches.TryGetValue(_device, out var watch) ? watch.Count : 0;
            WatchSummary.Text = pinned == 0
                ? "위 표의 핀(고정)을 누른 항목의 값이 바뀔 때마다 한 줄씩 남는다(최근 " + MaxWatchRows.ToString("N0", CultureInfo.InvariantCulture) + "줄)."
                : "이 장치에서 " + pinned + "개 고정 · " + _watch.Count.ToString("N0", CultureInfo.InvariantCulture) + "줄 · 같은 값을 다시 쓴 것은 남기지 않는다.";
        }

        private void OnClearWatch(object sender, RoutedEventArgs e)
        {
            _watch.Clear();
            UpdateWatchSummary();
        }

        private void OnExportWatch(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Filter = "CSV (*.csv)|*.csv",
                FileName = "values-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".csv",
                Title = "값 기록 내보내기",
            };
            if (dialog.ShowDialog(this) != true) return;
            var rows = _watch.Reverse().ToList();
            try
            {
                var text = new StringBuilder();
                text.AppendLine("\"시각\",\"장치\",\"항목\",\"IOName\",\"이전 값\",\"새 값\",\"쓴 쪽\"");
                foreach (var row in rows) text.AppendLine(row.ToCsv());
                File.WriteAllText(dialog.FileName, text.ToString(), new UTF8Encoding(true));
                SetStatus("값 기록 " + rows.Count + "줄 저장: " + dialog.FileName);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Notify(NoticeLevel.Error, "내보내지 못했다", dialog.FileName + Environment.NewLine + ex.Message);
            }
        }

        private bool TagFilter(object item)
        {
            var text = TagSearchBox?.Text.Trim();
            if (string.IsNullOrEmpty(text) || !(item is TagRow row)) return true;
            return Contains(row.IoNames, text!) || Contains(row.BlockName, text!) || Contains(row.ItemName, text!) || Contains(row.Address, text!);
        }

        private static bool Contains(string value, string text) => value.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;

        private void OnTagSearchChanged(object sender, TextChangedEventArgs e)
        {
            TagSearchHint.Visibility = TagSearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _tagView?.Refresh();
        }

        // ───────────────────────── 통신 ─────────────────────────

        private void OnWritten(DeviceRuntime runtime, McDeviceWrittenEventArgs e)
        {
            var device = runtime.Device!;
            var blocks = device.Catalog.Blocks.Where(b => b.Overlaps(e)).Select(b => b.Name).ToList();
            AddComm(runtime, CommRow.ForWrite(runtime.Name, e, blocks));
        }

        /// <summary>"읽기" 스위치가 켜져 있으면 띄운 장치마다 읽기 알림을 받는다. 꺼져 있으면 받지 않아 시뮬레이터도 알림을 만들지 않는다.</summary>
        private void WatchReads()
        {
            if (ShowReadsBox.IsChecked != true || _host is null) return;
            foreach (var runtime in _host.Devices)
            {
                if (!(runtime.Device is PlcDevice device) || _readWatches.ContainsKey(device)) continue;
                EventHandler<McDeviceReadEventArgs> handler = (s, e) => OnRead(runtime, device, e);
                _readWatches[device] = handler;
                device.Read += handler;
            }
        }

        private void UnwatchReads()
        {
            foreach (var watch in _readWatches) watch.Key.Read -= watch.Value;
            _readWatches.Clear();
        }

        private void OnShowReadsChanged(object sender, RoutedEventArgs e)
        {
            if (ShowReadsBox.IsChecked == true) WatchReads();
            else UnwatchReads();
            OnCommFilterChanged(sender, e);
        }

        private void OnRead(DeviceRuntime runtime, PlcDevice device, McDeviceReadEventArgs e)
        {
            foreach (var block in e.Blocks)
            {
                var names = device.Catalog.Blocks.Where(b => b.Overlaps(block)).Select(b => b.Name).ToList();
                AddComm(runtime, CommRow.ForRead(runtime.Name, e, block, names));
            }
        }

        /// <summary>화면에서 한 일(통신 이상 켜기, 받기 멈춤 등)을 통신 기록과 기록 파일에 남긴다.</summary>
        private void AddNotice(DeviceRuntime runtime, string message)
        {
            _logFiles?.Note(runtime.Name, message);
            AddComm(runtime, CommRow.ForNotice(runtime.Name, message));
        }

        private void UpdateLogFolderButton()
        {
            var text = _logFiles is null ? "기록 파일 꺼짐(설정의 logs)" : "기록 파일 폴더 열기 — " + _logFiles.Folder;
            LogFolderButton.ToolTip = text;
            AutomationProperties.SetName(LogFolderButton, text);
        }

        private void OnOpenLogFolder(object sender, RoutedEventArgs e)
        {
            var folder = _logFiles?.Folder;
            if (folder is null)
            {
                SetStatus("기록 파일을 쓰지 않는다. 장치를 띄우지 않았거나 설정에서 logs.enabled가 false다.");
                return;
            }

            try
            {
                Process.Start("explorer.exe", "\"" + folder + "\"");
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
            {
                Notify(NoticeLevel.Error, "기록 폴더를 열지 못했다", folder + Environment.NewLine + ex.Message);
            }
        }

        private void AddComm(DeviceRuntime runtime, CommRow row)
        {
            Post(() =>
            {
                if (_commStats.TryGetValue(runtime, out var stats))
                {
                    if (row.Kind == CommKind.Write) stats.ClientWrites++;
                    if (row.Kind == CommKind.Connect) stats.Connects++;
                }

                _lastEvent = row.Timestamp;
                if (_commPaused)
                {
                    _commPending.Add(row);
                    if (_commPending.Count > MaxCommRows) _commPending.RemoveAt(0);
                    UpdatePauseButton();
                    return;
                }

                InsertComm(row);
            });
        }

        private void InsertComm(CommRow row)
        {
            _comm.Insert(0, row);
            while (_comm.Count > MaxCommRows) _comm.RemoveAt(_comm.Count - 1);
        }

        private bool CommFilter(object item)
        {
            if (!(item is CommRow row)) return false;
            if (row.Kind == CommKind.HostWrite && ShowHostWritesBox.IsChecked != true) return false;
            if (row.Kind == CommKind.Read && ShowReadsBox.IsChecked != true) return false;
            if (CommWriteChip.IsChecked == true && row.Kind != CommKind.Write && row.Kind != CommKind.HostWrite) return false;
            if (CommConnectChip.IsChecked == true && row.Kind != CommKind.Connect) return false;
            if (CommDisconnectChip.IsChecked == true && row.Kind != CommKind.Disconnect) return false;
            var text = CommSearchBox.Text.Trim().ToUpperInvariant();
            if (text.Length == 0) return true;
            return row.SearchText.Contains(text) || row.SearchText.Replace(" ", string.Empty).Contains(text.Replace(" ", string.Empty));
        }

        private void OnCommFilterChanged(object sender, RoutedEventArgs e)
        {
            if (_commView is null) return;
            CommSearchHint.Visibility = CommSearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _commView.Refresh();
        }

        private void OnPauseComm(object sender, RoutedEventArgs e)
        {
            _commPaused = !_commPaused;
            if (!_commPaused)
            {
                foreach (var row in _commPending) InsertComm(row);
                _commPending.Clear();
            }

            UpdatePauseButton();
        }

        private void UpdatePauseButton()
        {
            PauseCommIcon.Text = _commPaused ? IconGlyphs.Play : IconGlyphs.Pause;
            PauseCommText.Text = _commPaused ? "다시 보기" + (_commPending.Count > 0 ? " (" + _commPending.Count + "줄 대기)" : string.Empty) : "일시정지";
            AutomationProperties.SetName(PauseCommButton, PauseCommText.Text);
        }

        private void OnExportComm(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Filter = "CSV (*.csv)|*.csv",
                FileName = "comm-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".csv",
                Title = "통신 기록 내보내기",
            };
            if (dialog.ShowDialog(this) != true) return;
            var rows = _commView.Cast<CommRow>().Reverse().ToList();
            try
            {
                var text = new StringBuilder();
                text.AppendLine("\"시각\",\"장치\",\"구분\",\"주소\",\"태그\",\"크기\",\"데이터\"");
                foreach (var row in rows) text.AppendLine(row.ToCsv());
                File.WriteAllText(dialog.FileName, text.ToString(), new UTF8Encoding(true));
                SetStatus("통신 기록 " + rows.Count + "줄 저장: " + dialog.FileName);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Notify(NoticeLevel.Error, "내보내지 못했다", dialog.FileName + Environment.NewLine + ex.Message);
            }
        }

        private void OnClearComm(object sender, RoutedEventArgs e)
        {
            _comm.Clear();
            _commPending.Clear();
            UpdatePauseButton();
            ShowPacket(null);
        }

        private void UpdateCommSummary()
        {
            var runtime = _device;
            var device = runtime?.Device;
            var stats = runtime != null && _commStats.TryGetValue(runtime, out var s) ? s : null;
            ReadRequestsText.Text = device is null ? "-" : ((long)device.Memory.ReadWordRequests + device.Memory.ReadBitRequests).ToString("N0", CultureInfo.InvariantCulture);
            ClientWritesText.Text = stats is null ? "-" : stats.ClientWrites.ToString("N0", CultureInfo.InvariantCulture);
            ConnectionsText.Text = device is null ? "-" : device.ConnectedClientCount.ToString(CultureInfo.InvariantCulture);
            ReconnectsText.Text = stats is null ? "-" : Math.Max(0, stats.Connects - 1).ToString(CultureInfo.InvariantCulture);
        }

        private void OnCommSelected(object sender, SelectionChangedEventArgs e) => ShowPacket(CommGrid.SelectedItem as CommRow);

        /// <summary>패킷 상세: 쓰거나 읽은 값의 원본 HEX/ASCII와 MAP 항목별 값을 보인다. 항목마다 같은 색을 칠한다.</summary>
        private void ShowPacket(CommRow? row)
        {
            HexText.Inlines.Clear();
            ParseGrid.ItemsSource = null;
            PacketChip.Visibility = Visibility.Collapsed;
            var muted = Res("Nx.TextMuted");
            if (row is null)
            {
                HexText.Inlines.Add(new Run("위 표에서 줄을 고르면 쓰거나 읽은 값을 보인다.") { Foreground = muted, FontFamily = FontFamily });
                return;
            }

            if (!row.HasData)
            {
                HexText.Inlines.Add(new Run(row.Time + "  " + row.DeviceName + "  " + row.KindText) { Foreground = Res("Nx.Text") });
                HexText.Inlines.Add(new LineBreak());
                HexText.Inlines.Add(new Run(row.Kind == CommKind.Notice ? row.Preview : "클라이언트 " + row.Tags + "  " + row.Address) { Foreground = muted });
                return;
            }

            var catalog = _host?.Devices.FirstOrDefault(d => d.Name == row.DeviceName)?.Device?.Catalog;
            var words = row.Words;
            var bits = row.Bits;
            var decoded = catalog is null ? new List<DecodedItem>() : WriteDecoder.Decode(catalog, row.DataDevice, row.DataStart, words, bits).ToList();
            ParseGrid.ItemsSource = decoded.Select((d, i) => new ParseRow(d, i % ToneKeys.Length)).ToList();

            var count = words?.Count ?? bits?.Count ?? 0;
            var tones = Enumerable.Repeat(-1, count).ToArray();
            for (var i = 0; i < decoded.Count; i++)
            {
                for (var k = decoded[i].DataStart; k < decoded[i].DataStart + decoded[i].DataLength && k < count; k++)
                    if (tones[k] < 0) tones[k] = i % ToneKeys.Length;
            }

            var blockNames = decoded.Select(d => d.Block.Name).Distinct().ToList();
            PacketChipText.Text = DeviceAddress.Format(row.DataDevice, row.DataStart) + " | " +
                                  (blockNames.Count == 0 ? "MAP에 없는 주소" : string.Join(", ", blockNames)) +
                                  " (" + count + (words != null ? " 워드" : " 점") + ")";
            PacketChip.Visibility = Visibility.Visible;

            if (words != null) RenderWords(row.DataDevice, row.DataStart, words, tones);
            else if (bits != null) RenderBits(row.DataDevice, row.DataStart, bits, tones);
        }

        private void RenderWords(McDevice device, int start, IReadOnlyList<ushort> words, int[] tones)
        {
            const int perLine = 8;
            var muted = Res("Nx.TextSubtle");
            var text = Res("Nx.Text");
            for (var line = 0; line * perLine < words.Count; line++)
            {
                if (line > 0) HexText.Inlines.Add(new LineBreak());
                var first = line * perLine;
                HexText.Inlines.Add(new Run(DeviceAddress.Format(device, start + first).PadRight(9)) { Foreground = muted });
                for (var j = 0; j < perLine; j++)
                {
                    var index = first + j;
                    if (index >= words.Count)
                    {
                        HexText.Inlines.Add(new Run("     "));
                        continue;
                    }

                    HexText.Inlines.Add(new Run(" "));
                    HexText.Inlines.Add(Chip(words[index].ToString("X4", CultureInfo.InvariantCulture), tones[index], text));
                }

                HexText.Inlines.Add(new Run("   "));
                for (var j = 0; j < perLine && first + j < words.Count; j++)
                {
                    var word = words[first + j];
                    HexText.Inlines.Add(Colored(Printable((byte)(word & 0xFF)) + Printable((byte)(word >> 8)), tones[first + j], text));
                }
            }
        }

        private void RenderBits(McDevice device, int start, IReadOnlyList<bool> bits, int[] tones)
        {
            const int perLine = 16;
            var muted = Res("Nx.TextSubtle");
            var text = Res("Nx.Text");
            for (var line = 0; line * perLine < bits.Count; line++)
            {
                if (line > 0) HexText.Inlines.Add(new LineBreak());
                var first = line * perLine;
                HexText.Inlines.Add(new Run(DeviceAddress.Format(device, start + first).PadRight(9)) { Foreground = muted });
                for (var j = 0; j < perLine && first + j < bits.Count; j++)
                {
                    HexText.Inlines.Add(new Run(j % 4 == 0 ? "  " : " "));
                    HexText.Inlines.Add(Colored(bits[first + j] ? "1" : "0", tones[first + j], text));
                }
            }
        }

        private Run Colored(string value, int tone, Brush plain)
        {
            var run = new Run(value) { Foreground = plain };
            if (tone < 0) return run;
            run.Foreground = Res(ToneKeys[tone]);
            run.Background = Res(ToneSoftKeys[tone]);
            run.FontWeight = FontWeights.SemiBold;
            return run;
        }

        /// <summary>HEX 워드 하나를 항목 색의 둥근 칸으로 보인다(항목에 속하지 않으면 그냥 글자).</summary>
        private Inline Chip(string value, int tone, Brush plain)
        {
            if (tone < 0) return new Run(value) { Foreground = plain };
            var chip = new Border
            {
                Background = Res(ToneSoftKeys[tone]),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(2, 0, 2, 0),
                Margin = new Thickness(-2, 0, -2, 0),
                Child = new TextBlock
                {
                    Text = value,
                    Foreground = Res(ToneKeys[tone]),
                    FontWeight = FontWeights.SemiBold,
                    FontFamily = HexText.FontFamily,
                    FontSize = HexText.FontSize,
                },
            };
            return new InlineUIContainer(chip) { BaselineAlignment = BaselineAlignment.Center };
        }

        private static string Printable(byte value) => value >= 0x20 && value < 0x7F ? ((char)value).ToString() : ".";

        private Brush Res(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;

        private sealed class CommStats
        {
            public int ClientWrites { get; set; }

            public int Connects { get; set; }
        }

        private static class WorkflowRunStatusText
        {
            public static readonly string Succeeded = NexaFramework.Workflow.Runtime.WorkflowRunStatus.Succeeded.ToString();
        }
    }
}
