using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using NexaFramework.Workflow.Definitions;
using NexaEmulator.Configuration;
using NexaEmulator.Desktop.Controls;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaLogic.Plc.Simulator;
using Condition = NexaEmulator.Workflows.Condition;

namespace NexaEmulator.Desktop
{
    public partial class MainWindow : Window
    {
        private const int MaxRunRows = 3000;
        private const int MaxCommRows = 2000;

        private readonly ObservableCollection<DeviceRow> _devices = new ObservableCollection<DeviceRow>();
        private readonly ObservableCollection<WorkflowRow> _workflowRows = new ObservableCollection<WorkflowRow>();
        private readonly ObservableCollection<RunRow> _runs = new ObservableCollection<RunRow>();
        private readonly ObservableCollection<TagRow> _tags = new ObservableCollection<TagRow>();
        private readonly ObservableCollection<string> _comm = new ObservableCollection<string>();
        private readonly ObservableCollection<PropertyRow> _properties = new ObservableCollection<PropertyRow>();
        private readonly DispatcherTimer _refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };

        private string? _settingsPath;
        private EmulatorHost? _host;
        private DeviceRuntime? _device;
        private WorkflowModel? _editing;
        private string? _editingPath;
        private bool _dirty;
        private bool _loading;
        private bool _tagEditing;
        private bool _closed;

        public MainWindow()
        {
            InitializeComponent();

            DeviceList.ItemsSource = _devices;
            WorkflowList.ItemsSource = _workflowRows;
            RunGrid.ItemsSource = _runs;
            TagGrid.ItemsSource = _tags;
            CommList.ItemsSource = _comm;
            PropertyGrid.ItemsSource = _properties;

            TriggerKindBox.ItemsSource = new[]
            {
                new Choice<TriggerKind>(TriggerKind.Manual, "수동(실행 버튼)"),
                new Choice<TriggerKind>(TriggerKind.Startup, "시작할 때 한 번"),
                new Choice<TriggerKind>(TriggerKind.Write, "태그 값이 조건을 만족하게 바뀔 때"),
                new Choice<TriggerKind>(TriggerKind.Interval, "일정 간격마다"),
            };
            TriggerOpBox.ItemsSource = Condition.Operators.Select(o => new Choice<string>(o, Condition.Describe(o))).ToList();
            NodeTypeBox.ItemsSource = EmulatorNodeTypes.All;
            NodeTypeBox.SelectedIndex = 0;
            NodeJoinBox.ItemsSource = new[]
            {
                new Choice<WorkflowJoinPolicy>(WorkflowJoinPolicy.All, "모두 기다림"),
                new Choice<WorkflowJoinPolicy>(WorkflowJoinPolicy.Any, "하나만 와도"),
                new Choice<WorkflowJoinPolicy>(WorkflowJoinPolicy.FirstCompleted, "먼저 온 하나"),
            };

            FlowCanvas.SelectionChanged += (s, id) => ShowSelectedNode();
            FlowCanvas.NodeMoved += (s, e) => MarkDirty();
            TriggerTagBox.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((s, e) => FillTriggerItems()));
            TagGrid.BeginningEdit += (s, e) => _tagEditing = true;

            _refresh.Tick += (s, e) => RefreshLive();
            _refresh.Start();
            Loaded += async (s, e) => await StartAsync(FindInitialSettings());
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
                    if (File.Exists(last)) return last;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            foreach (var candidate in new[] { Path.Combine(baseDir, "emulator.json"), Path.Combine(baseDir, "samples", "emulator.json") })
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

        private async Task StartAsync(string? settingsPath)
        {
            await StopAsync();
            _settingsPath = settingsPath;
            SettingsPathText.Text = settingsPath ?? "설정 파일 없음 — [설정 열기]로 emulator.json을 고른다";
            if (settingsPath is null) return;

            EmulatorSettings settings;
            try
            {
                settings = EmulatorSettings.Load(settingsPath);
            }
            catch (Exception ex)
            {
                SetStatus("설정을 읽지 못했다: " + ex.Message);
                MessageBox.Show(this, ex.Message, "설정 오류", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            RememberSettings(settingsPath);
            _host = await EmulatorHost.StartAsync(settings, engine =>
            {
                engine.Progress += OnProgress;
                engine.WorkflowsChanged += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_device?.Engine == engine) ShowWorkflows();
                }));
            });

            foreach (var runtime in _host.Devices)
            {
                if (runtime.Device is PlcDevice device)
                {
                    device.Written += (s, e) => OnWritten(runtime, e);
                    device.ClientConnected += (s, e) => AddComm(runtime.Name, "클라이언트 연결 #" + e.ConnectionId + " " + e.RemoteEndPoint, false);
                    device.ClientDisconnected += (s, e) => AddComm(runtime.Name, "클라이언트 끊김 #" + e.ConnectionId + " " + e.RemoteEndPoint, false);
                }

                _devices.Add(new DeviceRow(runtime));
            }

            var failed = _host.Devices.Count(d => d.Error != null);
            SetStatus(_host.Devices.Count + "개 장치 시작" + (failed > 0 ? ", " + failed + "개 실패(장치 목록에 이유)" : string.Empty));
            if (_devices.Count > 0) DeviceList.SelectedIndex = 0;
        }

        private async Task StopAsync()
        {
            ShowEditor(null, null);
            _workflowRows.Clear();
            _tags.Clear();
            _devices.Clear();
            _device = null;
            var host = _host;
            _host = null;
            if (host != null) await host.DisposeAsync();
        }

        protected override async void OnClosing(CancelEventArgs e)
        {
            if (_closed)
            {
                base.OnClosing(e);
                return;
            }

            e.Cancel = true;
            if (!ConfirmDiscard()) return;
            _dirty = false;
            _refresh.Stop();
            await StopAsync();
            _closed = true;
            Close();
        }

        private async void OnOpenSettings(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDiscard()) return;
            var dialog = new OpenFileDialog { Filter = "에뮬레이터 설정 (*.json)|*.json|모든 파일 (*.*)|*.*", Title = "emulator.json 고르기" };
            if (_settingsPath != null) dialog.InitialDirectory = Path.GetDirectoryName(_settingsPath);
            if (dialog.ShowDialog(this) != true) return;
            _dirty = false;
            await StartAsync(dialog.FileName);
        }

        private async void OnRestart(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDiscard()) return;
            _dirty = false;
            await StartAsync(_settingsPath);
        }

        private void SetStatus(string text) => StatusText.Text = DateTime.Now.ToString("HH:mm:ss ", CultureInfo.InvariantCulture) + text;

        // ───────────────────────── 장치 ─────────────────────────

        private void OnDeviceSelected(object sender, SelectionChangedEventArgs e)
        {
            var row = DeviceList.SelectedItem as DeviceRow;
            if (row?.Runtime == _device) return;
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
            UpdateSuspendButton();
        }

        private void OnSuspendResume(object sender, RoutedEventArgs e)
        {
            var device = _device?.Device;
            if (device is null) return;
            if (device.IsListening) device.Suspend();
            else device.Resume();
            UpdateSuspendButton();
            AddComm(device.Name, device.IsListening ? "다시 받기 시작" : "연결을 끊고 새 접속을 막음", false);
        }

        private void UpdateSuspendButton()
        {
            var device = _device?.Device;
            SuspendButton.IsEnabled = device != null;
            SuspendButton.Content = device is null || device.IsListening ? "연결 끊기" : "다시 받기";
        }

        private void RefreshLive()
        {
            foreach (var row in _devices) row.Refresh();
            if (!_tagEditing && Tabs.SelectedIndex == 2) RefreshTagValues();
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
            }
            catch (Exception ex)
            {
                ShowEditor(null, null);
                MessageBox.Show(this, row.Entry.FilePath + Environment.NewLine + ex.Message, "워크플로우를 열지 못했다", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OnNewWorkflow(object sender, RoutedEventArgs e)
        {
            var engine = _device?.Engine;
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
            SetStatus("새 워크플로우: " + path);
        }

        private void OnReloadWorkflows(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDiscard()) return;
            _dirty = false;
            var path = _editingPath;
            _device?.Engine?.Reload();
            if (path != null && File.Exists(path)) ShowEditor(WorkflowModel.Load(path), path);
        }

        private static bool PathEquals(string? a, string? b) =>
            a != null && b != null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

        // ───────────────────────── 편집기 ─────────────────────────

        private void ShowEditor(WorkflowModel? model, string? path)
        {
            _editing = model;
            _editingPath = path;
            _dirty = false;
            _loading = true;
            try
            {
                EditorPanel.IsEnabled = model != null;
                FlowCanvas.Model = model;
                WorkflowNameBox.Text = model?.Name ?? string.Empty;
                FillTriggerTags();
                ShowTrigger();
                ShowSelectedNode();
            }
            finally
            {
                _loading = false;
            }
        }

        private void MarkDirty()
        {
            if (_editing is null || _loading) return;
            _dirty = true;
            SetStatus("저장 안 한 변경: " + _editing.Name);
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
                MessageBox.Show(this, ex.Message, "저장하지 못했다", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            _dirty = false;
            _device?.Engine?.Reload();
            var (_, errors) = _editing.Compile();
            SetStatus("저장: " + _editingPath + (errors.Count > 0 ? " — 오류 " + errors.Count + "개(실행 안 됨)" : string.Empty));
            return true;
        }

        /// <summary>글 상자에 남아 있는 입력을 모델에 넣는다(포커스를 잃기 전에 저장을 누른 경우).</summary>
        private void CommitPendingEdits()
        {
            PropertyGrid.CommitEdit(DataGridEditingUnit.Row, true);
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
            var text = new StringBuilder();
            foreach (var error in errors) text.AppendLine("오류: " + error);
            foreach (var warning in warnings) text.AppendLine("경고: " + warning);
            MessageBox.Show(this, text.Length == 0 ? "문제 없음" : text.ToString(), "검사: " + _editing.Name, MessageBoxButton.OK,
                errors.Count > 0 ? MessageBoxImage.Error : warnings.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
        }

        private async void OnRunWorkflow(object sender, RoutedEventArgs e)
        {
            var engine = _device?.Engine;
            if (engine is null || _editingPath is null) return;
            if (_dirty)
            {
                var answer = MessageBox.Show(this, "실행은 저장된 파일로 한다. 먼저 저장할까?", "실행", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (answer == MessageBoxResult.Cancel) return;
                if (answer == MessageBoxResult.Yes && !SaveEditing()) return;
            }

            var entry = engine.Workflows.FirstOrDefault(w => PathEquals(w.FilePath, _editingPath));
            if (entry is null) return;
            Tabs.SelectedIndex = 0;
            var summary = await engine.RunAsync(entry, "수동 실행");
            if (summary != null) SetStatus(entry.Name + " 실행 #" + summary.RunId + ": " + summary.Status + (summary.Fault is null ? string.Empty : " — " + summary.Fault));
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
            MarkDirty();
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
            if (_editing is null) return;
            var trigger = _editing.Trigger.Clone();
            trigger.Kind = (TriggerKindBox.SelectedItem as Choice<TriggerKind>)?.Value ?? TriggerKind.Manual;
            trigger.Tag = Blank(TriggerTagBox.Text);
            trigger.Item = Blank(TriggerItemBox.Text);
            trigger.Op = (TriggerOpBox.SelectedItem as Choice<string>)?.Value ?? "eq";
            trigger.Value = Blank(TriggerValueBox.Text);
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
            if (problem != null) SetStatus("트리거: " + problem);
        }

        private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text!.Trim();

        // ── 노드

        private NodeModel? SelectedNode => FlowCanvas.SelectedNodeId is string id ? _editing?.FindNode(id) : null;

        private void ShowSelectedNode()
        {
            var wasLoading = _loading;
            _loading = true;
            try
            {
                var node = SelectedNode;
                _properties.Clear();
                NodeLabelBox.Text = node?.Label ?? string.Empty;
                NodeLabelBox.IsEnabled = node != null;
                NodeJoinBox.IsEnabled = node != null;
                NodeJoinBox.SelectedItem = node is null ? null : NodeJoinBox.Items.Cast<Choice<WorkflowJoinPolicy>>().FirstOrDefault(c => c.Value == node.JoinPolicy);
                SelectedNodeText.Text = node is null
                    ? "노드를 누르면 여기서 고친다. 상자는 끌어서 옮긴다."
                    : node.Id + " · " + (node.Type?.Description ?? "알 수 없는 노드 형식 " + node.TypeId);
                if (node?.Type != null)
                {
                    foreach (var property in node.Type.Properties) _properties.Add(new PropertyRow(property, node.GetText(property.Name)));
                }

                EdgePortBox.ItemsSource = node?.OutputPorts ?? (IReadOnlyList<string>)Array.Empty<string>();
                EdgePortBox.SelectedIndex = node is null ? -1 : 0;
                EdgeTargetBox.ItemsSource = _editing?.Nodes.Where(n => n != node).Select(n => n.Id).ToList() ?? new List<string>();
                ShowEdges();
            }
            finally
            {
                _loading = wasLoading;
            }
        }

        private void ShowEdges()
        {
            var node = SelectedNode;
            EdgeList.ItemsSource = node is null || _editing is null
                ? new List<EdgeModel>()
                : _editing.Edges.Where(e => e.FromNode == node.Id || e.ToNode == node.Id).ToList();
        }

        private void OnAddNode(object sender, RoutedEventArgs e)
        {
            if (_editing is null || !(NodeTypeBox.SelectedItem is NodeTypeInfo type)) return;
            var from = SelectedNode;
            var x = from != null ? from.X + WorkflowCanvas.NodeWidth + 60 : _editing.Nodes.Select(n => n.X + WorkflowCanvas.NodeWidth + 60).DefaultIfEmpty(40).Max();
            var y = from?.Y ?? 40;
            while (_editing.Nodes.Any(n => Math.Abs(n.X - x) < 20 && Math.Abs(n.Y - y) < WorkflowCanvas.NodeHeight)) y += WorkflowCanvas.NodeHeight + 30;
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
        }

        private void OnDeleteNode(object sender, RoutedEventArgs e)
        {
            var node = SelectedNode;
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
            var node = SelectedNode;
            if (node is null) return;
            var label = Blank(NodeLabelBox.Text);
            if (label == node.Label) return;
            node.Label = label;
            MarkDirty();
            FlowCanvas.Redraw();
        }

        private void OnNodeJoinChanged(object sender, SelectionChangedEventArgs e)
        {
            var node = SelectedNode;
            if (_loading || node is null || !(NodeJoinBox.SelectedItem is Choice<WorkflowJoinPolicy> choice) || choice.Value == node.JoinPolicy) return;
            node.JoinPolicy = choice.Value;
            MarkDirty();
        }

        private void OnPropertyEdited(object sender, DataGridCellEditEndingEventArgs e)
        {
            var node = SelectedNode;
            if (e.EditAction != DataGridEditAction.Commit || node is null || !(e.Row.Item is PropertyRow row) || !(e.EditingElement is TextBox box)) return;
            if (box.Text == node.GetText(row.Info.Name)) return;
            try
            {
                node.SetText(row.Info, box.Text);
            }
            catch (FormatException ex)
            {
                MessageBox.Show(this, ex.Message, row.Info.DisplayName, MessageBoxButton.OK, MessageBoxImage.Warning);
                box.Text = node.GetText(row.Info.Name);
                return;
            }

            MarkDirty();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                row.Value = node.GetText(row.Info.Name);
                FlowCanvas.Redraw();
            }));
        }

        // ── 연결

        private void OnAddEdge(object sender, RoutedEventArgs e)
        {
            var node = SelectedNode;
            if (_editing is null || node is null || !(EdgePortBox.SelectedItem is string port) || !(EdgeTargetBox.SelectedItem is string target)) return;
            if (_editing.Edges.Any(ed => ed.FromNode == node.Id && ed.FromPort == port && ed.ToNode == target)) return;
            _editing.Edges.Add(new EdgeModel(_editing.NewEdgeId(), node.Id, port, target));
            MarkDirty();
            FlowCanvas.Redraw();
            ShowEdges();
        }

        private void OnDeleteEdge(object sender, RoutedEventArgs e)
        {
            if (_editing is null || !(EdgeList.SelectedItem is EdgeModel edge)) return;
            _editing.Edges.Remove(edge);
            MarkDirty();
            FlowCanvas.Redraw();
            ShowEdges();
        }

        // ───────────────────────── 진행 ─────────────────────────

        private void OnProgress(object? sender, RunEvent e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var engine = sender as WorkflowEngine;
                var interval = engine?.Workflows.FirstOrDefault(w => w.Id == e.WorkflowId)?.Trigger.Kind == TriggerKind.Interval;
                if (!(interval && HideIntervalRunsBox.IsChecked == true))
                {
                    _runs.Insert(0, new RunRow(e));
                    while (_runs.Count > MaxRunRows) _runs.RemoveAt(_runs.Count - 1);
                }

                if (engine == null || engine != _device?.Engine) return;
                UpdateWorkflowRow(e);
                if (_editing?.Id == e.WorkflowId) UpdateCanvas(e);
            }));
        }

        private void UpdateWorkflowRow(RunEvent e)
        {
            var row = _workflowRows.FirstOrDefault(r => r.Entry.Id == e.WorkflowId);
            if (row is null || !row.Entry.IsRunnable) return;
            switch (e.Kind)
            {
                case RunEventKind.RunStarted:
                    row.State = "실행 중 #" + e.RunId + " (" + e.Message + ")";
                    row.StateBrush = Brushes.RoyalBlue;
                    break;
                case RunEventKind.NodeStarted:
                    row.State = "실행 중 #" + e.RunId + " → " + e.NodeId;
                    break;
                case RunEventKind.RunFinished:
                    var ok = e.Status == WorkflowRunStatusText.Succeeded;
                    row.State = e.Timestamp.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " " + (ok ? "성공" : e.Status + " " + e.Message);
                    row.StateBrush = ok ? Brushes.ForestGreen : Brushes.DarkRed;
                    break;
            }
        }

        private void UpdateCanvas(RunEvent e)
        {
            switch (e.Kind)
            {
                case RunEventKind.RunStarted:
                    FlowCanvas.ClearStates();
                    break;
                case RunEventKind.NodeStarted when e.NodeId != null:
                    FlowCanvas.SetNodeState(e.NodeId, NodeVisualState.Running);
                    break;
                case RunEventKind.NodeFinished when e.NodeId != null:
                    var failed = e.Status == "실패" || e.Status == "취소";
                    FlowCanvas.SetNodeState(e.NodeId, failed ? NodeVisualState.Failed : NodeVisualState.Succeeded, failed ? e.Status : e.Status == "out" ? null : e.Status);
                    break;
            }
        }

        private void OnClearRuns(object sender, RoutedEventArgs e)
        {
            _runs.Clear();
            FlowCanvas.ClearStates();
        }

        // ───────────────────────── 태그 ─────────────────────────

        private void ShowTags()
        {
            _tags.Clear();
            var device = _device?.Device;
            if (device is null)
            {
                TagWarningsBox.Text = _device?.Error ?? string.Empty;
                return;
            }

            foreach (var block in device.Catalog.Blocks)
            {
                var ioTags = device.Catalog.IoTagsOf(block).ToList();
                foreach (var item in block.Items) _tags.Add(new TagRow(block, item, ioTags));
            }

            TagWarningsBox.Text = device.Catalog.Warnings.Count == 0
                ? "MAP " + device.Catalog.Blocks.Count + "블록, IOConfig " + device.Catalog.IoTags.Count + "태그. 경고 없음."
                : string.Join(Environment.NewLine, device.Catalog.Warnings);
            RefreshTagValues();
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
                MessageBox.Show(this, ex.Message, row.BlockName + "." + row.ItemName, MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            Dispatcher.BeginInvoke(new Action(RefreshTagValues));
        }

        // ───────────────────────── 통신 ─────────────────────────

        private void OnWritten(DeviceRuntime runtime, McDeviceWrittenEventArgs e)
        {
            var device = runtime.Device!;
            var blocks = device.Catalog.Blocks.Where(b => b.Overlaps(e.Device, e.StartNumber, e.Count)).Select(b => b.Name).ToList();
            var values = e.Unit == McAccessUnit.Word
                ? string.Join(" ", e.Words.Take(16).Select(w => w.ToString("X4", CultureInfo.InvariantCulture))) + (e.Words.Count > 16 ? " …" : string.Empty)
                : string.Concat(e.Bits.Take(64).Select(b => b ? '1' : '0')) + (e.Bits.Count > 64 ? " …" : string.Empty);
            var text = (e.Source == McWriteSource.Client ? "클라이언트 쓰기 " : "에뮬레이터 쓰기 ") + DeviceAddress.Format(e.Device, e.StartNumber) +
                       " ×" + e.Count + (blocks.Count > 0 ? " [" + string.Join(", ", blocks) + "]" : string.Empty) + "  " + values;
            AddComm(runtime.Name, text, e.Source == McWriteSource.Host);
        }

        private void AddComm(string device, string text, bool hostWrite)
        {
            var line = DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " [" + device + "] " + text;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (hostWrite && ShowHostWritesBox.IsChecked != true) return;
                _comm.Insert(0, line);
                while (_comm.Count > MaxCommRows) _comm.RemoveAt(_comm.Count - 1);
            }));
        }

        private void OnClearComm(object sender, RoutedEventArgs e) => _comm.Clear();

        private static class WorkflowRunStatusText
        {
            public static readonly string Succeeded = NexaFramework.Workflow.Runtime.WorkflowRunStatus.Succeeded.ToString();
        }
    }
}
