using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using NexaFramework.Workflow.Definitions;
using NexaEmulator.Configuration;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Presentation;
using NexaEmulator.Runtime;
using NexaEmulator.Workflows;
using NexaLogic.Plc.Simulator;
using Condition = NexaEmulator.Workflows.Condition;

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
        private readonly ICollectionView _workflowView;

        private string? _settingsPath;
        private EmulatorHost? _host;
        private EmulatorLogFiles? _logFiles;

        /// <summary>같은 설정 파일로 다른 창·콘솔·서비스가 돌지 않게 잡은 것. 장치를 닫을 때 놓는다.</summary>
        private InstanceGuard? _guard;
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

        // Windows를 끄거나 로그아웃하는 중. 물음이 끄기를 막지 않게 한다.
        private bool _sessionEnding;

        public MainWindow()
        {
            InitializeComponent();
            ShowSettingsName(null);
            VersionText.Text = BuildInfo.Display;
            System.Windows.Automation.AutomationProperties.SetName(VersionText, "버전 " + BuildInfo.Display);
            VersionText.ToolTip = BuildInfo.ProductLine + "\n어셈블리 정보: " + BuildInfo.Informational;
            LoadLayout();
            Closed += (s, e) => SaveLayout();
            Application.Current.SessionEnding += (s, e) => _sessionEnding = true;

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
            _commView.CollectionChanged += (s, e) => ShowCommEmpty();
            _tagView = CollectionViewSource.GetDefaultView(_tags);
            _tagView.Filter = TagFilter;
            _workflowView = CollectionViewSource.GetDefaultView(_workflowRows);
            _workflowView.Filter = item => item is WorkflowRow row && row.Matches(WorkflowSearchBox.Text);
            _workflowRows.CollectionChanged += (s, e) => ShowWorkflowCount();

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
            TriggerTagBox.CatalogSource = () => EditingCatalog;
            TriggerItemBox.CatalogSource = () => EditingCatalog;
            TriggerAlsoBox.CatalogSource = () => EditingCatalog;
            TriggerItemBox.BlockSource = () => TriggerTagBox.Text;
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
                if (_host is null) ReleaseGuard(); // 아무것도 돌지 않으니 다른 쪽이 띄울 수 있게 한다.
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

        private void ShowSettingsName(string? path)
        {
            var name = path is null ? null : SettingsWindow.ShortName(path);
            SettingsPathText.Text = name ?? "설정 파일 없음 — 설정 편집으로 만들거나 설정 열기로 고른다";
            SettingsChip.ToolTip = path;
            Title = "NexaEmulator " + BuildInfo.Version + " — " + (name ?? "설비 PLC");
        }

        private async Task StartAsync(string? settingsPath)
        {
            await StopAsync();
            _settingsPath = settingsPath;
            ShowSettingsName(settingsPath);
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

            // 둘이 돌면 포트가 겹치고 같은 기록 파일에 섞어 쓴다. 콘솔·서비스와 같은 표시를 잡는다.
            _guard = InstanceGuard.TryAcquire(settingsPath, out var running);
            if (_guard is null)
            {
                Notify(NoticeLevel.Error, "이미 돌고 있는 설정이라 띄우지 않았다: " + Path.GetFileName(settingsPath),
                    running + " 다른 창·콘솔·서비스를 멈춘 뒤 다시 시작을 누른다.");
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
            WatchRemote(_host);
            if (_devices.Count > 0) DeviceList.SelectedIndex = 0;
            UpdateStatusBar();
        }

        /// <summary>원격 제어로 바꾼 것을 장치 알림에 남기고, 통신 이상이 바뀌었으면 카드를 다시 그린다.</summary>
        private void WatchRemote(EmulatorHost host)
        {
            if (host.RemoteError != null) Notify(NoticeLevel.Warning, "원격 제어를 켜지 못했다", host.RemoteError);
            if (host.Settings.Secs?.Any(s => s.Enabled) == true)
                Notify(NoticeLevel.Info, "이 설정의 SECS 연결(secs:)은 화면에서 띄우지 않는다", "콘솔 모드(NexaEmulator.Console.exe)에서만 띄운다. 화면에서는 SECS 창을 쓴다.");
            if (!(host.Remote is RemoteControlServer remote)) return;
            Notify(NoticeLevel.Info, remote.Description);
            _logFiles?.Watch(remote);
            remote.Acted += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_host != host) return;
                var runtime = host.Devices.FirstOrDefault(d => d.Name == e.Device);
                if (runtime is null)
                {
                    SetStatus("원격: " + e.Text);
                    return;
                }

                AddNotice(runtime, "원격: " + e.Text);
                if (e.FaultsChanged && _device == runtime) ShowFaults();
                if (_devices.FirstOrDefault(r => r.Runtime == runtime) is DeviceRow row) row.Refresh();
                UpdateStatusBar();
            }));
        }

        private void ReleaseGuard()
        {
            _guard?.Dispose();
            _guard = null;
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
                ReleaseGuard();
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

            // 끌지를 저장보다 먼저 묻는다. 저장하지 않기로 답한 뒤 끄기를 취소하면, 고친 것이 저장된 것처럼 남는다.
            CommitPendingEdits();
            if (!ConfirmClose() || !ConfirmDiscard() || !CloseSecsWindow())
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
                await StopExpectationsAsync();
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

        /// <summary>접속을 받는 장치가 있으면 끌지 묻는다(실수로 닫으면 클라이언트 연결이 끊긴다). 묻지 않기로 했거나 Windows가 끝나는 중이면 묻지 않는다.</summary>
        private bool ConfirmClose()
        {
            if (_sessionEnding || _layout[CloseWindow.SettingName] == CloseWindow.DontAsk || _host is null) return true;
            var message = CloseWindow.Describe(_host.Devices.Select(d => d.Device).OfType<PlcDevice>());
            if (message is null) return true;
            var question = new CloseWindow(message) { Owner = this };
            if (question.ShowDialog() != true) return false;
            if (question.DontAskAgain) _layout[CloseWindow.SettingName] = CloseWindow.DontAsk;
            return true;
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
    }
}
