using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using NexaEmulator.Configuration;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaFramework.Design;
using NexaFramework.Design.Wpf;
using NexaOps.Common.Wpf;

namespace NexaEmulator.Desktop
{
    /// <summary>
    /// 에뮬레이터 설정(emulator.yaml)을 만들고 고치는 창. 장치마다 이름·주소·포트·MAP·IOConfig·워크플로우 폴더를 적고,
    /// 고칠 때마다 파일을 실제로 읽어 검사한다. "저장하고 적용"으로 닫으면 주 창이 그 설정으로 장치를 다시 띄운다.
    /// </summary>
    public partial class SettingsWindow : Window
    {
        private const string NewFileText = "새 설정. 저장 전.";

        private readonly ObservableCollection<DeviceEditRow> _rows = new ObservableCollection<DeviceEditRow>();
        private readonly DispatcherTimer _checkTimer;
        private readonly Dictionary<string, (DateTime Stamp, IReadOnlyList<string> Names)> _driverNames =
            new Dictionary<string, (DateTime, IReadOnlyList<string>)>(StringComparer.OrdinalIgnoreCase);

        private string? _path;
        private string _folder;
        private bool _dirty;
        private bool _hasComments;
        private bool _closeConfirmed;

        /// <summary>읽은 파일의 logs 절. 이 창은 고치지 않고 저장할 때 그대로 적는다.</summary>
        private LogSettings? _logs;
        private RemoteSettings? _remote;

        /// <param name="path">고칠 설정 파일. null이거나 읽지 못하면 새 설정으로 시작한다.</param>
        /// <param name="folder">새 설정을 저장할 때 처음 보일 폴더.</param>
        public SettingsWindow(string? path, string? folder = null)
        {
            InitializeComponent();
            _folder = folder ?? (path != null ? Path.GetDirectoryName(Path.GetFullPath(path))! : AppDomain.CurrentDomain.BaseDirectory);
            DeviceList.ItemsSource = _rows;
            _checkTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _checkTimer.Tick += (s, e) =>
            {
                _checkTimer.Stop();
                RunCheck();
            };
            FollowTheme(null, EventArgs.Empty);
            ThemeManager.Changed += FollowTheme;
            Closed += (s, e) => ThemeManager.Changed -= FollowTheme;
            PreviewKeyDown += OnPreviewKey;
            Closing += OnClosing;

            if (path is null || !TryLoad(path)) NewSettings();
        }

        /// <summary>이 창의 테마를 제품의 밝게/어둡게에 맞춘다. 고대비는 테마가 스스로 따라간다.</summary>
        private void FollowTheme(object? sender, EventArgs e) =>
            Resources.MergedDictionaries.OfType<NexaTheme>().Single().Mode = ThemeManager.IsDark ? NexaThemeMode.Dark : NexaThemeMode.Light;

        /// <summary>이 창에서 마지막으로 저장한 파일. 저장하지 않았으면 null.</summary>
        public string? SavedPath { get; private set; }

        /// <summary>"저장하고 적용"으로 닫았으면 그 파일.</summary>
        public string? AppliedPath { get; private set; }

        /// <summary>상대 경로를 풀 폴더. 저장하지 않은 새 설정은 저장할 폴더로 짐작한 곳.</summary>
        private string BaseDirectory => _path != null ? Path.GetDirectoryName(_path)! : _folder;

        private DeviceEditRow? Selected => DeviceList.SelectedItem as DeviceEditRow;

        /// <summary>창의 자리가 정해진 뒤, 보이기 전에 작업 영역 안에 넣는다. 아래쪽 저장 단추가 화면 밖으로 나가지 않는다.</summary>
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            ScreenFit.Apply(this);
        }

        // ───────── 불러오기 ─────────

        private bool TryLoad(string path)
        {
            EmulatorSettings settings;
            string text;
            try
            {
                var full = Path.GetFullPath(path);
                text = File.ReadAllText(full);
                settings = EmulatorSettings.Load(full);
                path = full;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
                                       ex is ArgumentException || ex is NotSupportedException)
            {
                NoticeBar.Show(VisualTone.Danger, "설정 읽기 실패: " + Path.GetFileName(path), ex.Message);
                return false;
            }

            _path = path;
            _folder = Path.GetDirectoryName(path)!;
            _hasComments = HasOwnComments(text);
            _logs = settings.Logs?.Clone();
            _remote = settings.Remote?.Clone();
            SetRows(settings.Devices);
            return true;
        }

        private void NewSettings()
        {
            _path = null;
            _hasComments = false;
            _logs = null;
            _remote = null;
            SetRows(new[] { NewDevice("EQ01_PLC", 5000, "0.0.0.0") });
        }

        private void SetRows(IEnumerable<DeviceSettings> devices)
        {
            foreach (var row in _rows) row.Edited -= OnRowEdited;
            _rows.Clear();
            foreach (var device in devices) AddRow(new DeviceEditRow(device));
            DeviceList.SelectedIndex = _rows.Count > 0 ? 0 : -1;
            UpdateForm();
            MarkClean();
            RunCheck();
        }

        private void AddRow(DeviceEditRow row, int index = -1)
        {
            row.Edited += OnRowEdited;
            if (index < 0 || index > _rows.Count) _rows.Add(row);
            else _rows.Insert(index, row);
        }

        /// <summary>안내 머리말 말고 사람이 적은 주석이 있는지(저장하면 없어지므로 묻는다).</summary>
        private static bool HasOwnComments(string text) =>
            text.Replace("\r\n", "\n").Split('\n').Any(line => line.Contains("#") && !line.TrimStart().StartsWith("# NexaEmulator 설정.", StringComparison.Ordinal) &&
                                                                !line.TrimStart().StartsWith("# listenAddress가 0.0.0.0이면", StringComparison.Ordinal));

        // ───────── 장치 목록 ─────────

        private void OnDeviceSelected(object sender, SelectionChangedEventArgs e) => UpdateForm();

        private void UpdateForm()
        {
            var row = Selected;
            DeviceForm.DataContext = row;
            FormScroll.Visibility = row is null ? Visibility.Collapsed : Visibility.Visible;
            NoDeviceText.Visibility = row is null ? Visibility.Visible : Visibility.Collapsed;
            // IOConfig를 쓰는 장치면 펴 둔다.
            IoConfigExpander.IsExpanded = row?.UsesIoConfig == true;
            DuplicateDeviceButton.IsEnabled = row != null;
            RemoveDeviceButton.IsEnabled = row != null;
        }

        private void OnAddDevice(object sender, RoutedEventArgs e)
        {
            var from = Selected;
            var name = UniqueName("EQ" + (_rows.Count + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture) + "_PLC");
            var device = NewDevice(name, NextPort(), from?.ListenAddress);
            var row = new DeviceEditRow(device);
            AddRow(row);
            Edited();
            SelectAndEdit(row);
        }

        private void OnDuplicateDevice(object sender, RoutedEventArgs e)
        {
            var from = Selected;
            if (from is null) return;
            var device = from.ToSettings();
            device.Name = UniqueName(from.DisplayName + "_2");
            device.Port = NextPort();
            device.WorkflowFolder = DeviceEditRow.DefaultFolder(device.Name);
            var row = new DeviceEditRow(device);
            AddRow(row, _rows.IndexOf(from) + 1);
            Edited();
            SelectAndEdit(row);
        }

        private void OnRemoveDevice(object sender, RoutedEventArgs e)
        {
            var row = Selected;
            if (row is null) return;
            var index = _rows.IndexOf(row);
            row.Edited -= OnRowEdited;
            _rows.Remove(row);
            DeviceList.SelectedIndex = Math.Min(index, _rows.Count - 1);
            UpdateForm();
            Edited();
        }

        private void SelectAndEdit(DeviceEditRow row)
        {
            DeviceList.SelectedItem = row;
            DeviceList.ScrollIntoView(row);
            UpdateForm();
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                NameBox.Focus();
                NameBox.SelectAll();
            }));
        }

        private static DeviceSettings NewDevice(string name, int port, string? address) => new DeviceSettings
        {
            Name = name,
            ListenAddress = string.IsNullOrWhiteSpace(address) ? "0.0.0.0" : address!.Trim(),
            Port = port,
            MapFile = string.Empty,
            WorkflowFolder = DeviceEditRow.DefaultFolder(name),
            Enabled = true,
        };

        private string UniqueName(string wanted)
        {
            var name = wanted;
            for (var i = 2; _rows.Any(r => string.Equals(r.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)); i++) name = wanted + "_" + i;
            return name;
        }

        private int NextPort()
        {
            var used = _rows.Select(r => r.TryGetPort(out var p) ? p : 0).Where(p => p > 0).ToList();
            var port = used.Count == 0 ? 5000 : used.Max() + 1;
            return port > 65535 ? 5000 : port;
        }

        // ───────── 찾아보기 ─────────

        private void OnBrowseMap(object sender, RoutedEventArgs e)
        {
            var row = Selected;
            if (row is null) return;
            var picked = PickFile("MAP 파일 고르기", "MAP XML (*.xml)|*.xml|모든 파일 (*.*)|*.*", row.MapFile);
            if (picked != null) row.MapFile = ForField(picked);
        }

        private void OnBrowseIoConfig(object sender, RoutedEventArgs e)
        {
            var row = Selected;
            if (row is null) return;
            var picked = PickFile("IOConfig.json 고르기", "IOConfig (*.json)|*.json|모든 파일 (*.*)|*.*", row.IoConfigFile);
            if (picked is null) return;
            row.IoConfigFile = ForField(picked);
            // 드라이버 이름이 비어 있고 IOConfig에 이름이 하나뿐이면 그것을 쓴다. 장치 이름과 같은 것이 있으면 그것.
            if (string.IsNullOrWhiteSpace(row.IoDriverName))
            {
                var names = DriverNamesOf(picked);
                var match = names.FirstOrDefault(n => string.Equals(n, row.Name.Trim(), StringComparison.OrdinalIgnoreCase));
                if (match != null) row.IoDriverName = match;
                else if (names.Count == 1) row.IoDriverName = names[0];
            }
        }

        private void OnBrowseSnapshot(object sender, RoutedEventArgs e)
        {
            var row = Selected;
            if (row is null) return;
            var picked = PickFile("메모리 상태 파일 고르기", MemoryStateFilter, row.SnapshotFile);
            if (picked != null) row.SnapshotFile = ForField(picked);
        }

        internal const string MemoryStateFilter = "메모리 상태 (*" + MemorySnapshot.Extension + ")|*" + MemorySnapshot.Extension + "|JSON (*.json)|*.json|모든 파일 (*.*)|*.*";

        private void OnBrowseWorkflowFolder(object sender, RoutedEventArgs e)
        {
            var row = Selected;
            if (row is null) return;
            var picked = FolderPicker.Pick(this, "워크플로우 폴더 고르기", Resolve(row.WorkflowFolder) ?? BaseDirectory);
            if (picked != null) row.WorkflowFolder = ForField(picked);
        }

        private string? PickFile(string title, string filter, string? current)
        {
            var dialog = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
            var resolved = Resolve(current);
            var start = resolved != null && File.Exists(resolved) ? Path.GetDirectoryName(resolved) : BaseDirectory;
            if (start != null && Directory.Exists(start)) dialog.InitialDirectory = start;
            if (resolved != null && File.Exists(resolved)) dialog.FileName = Path.GetFileName(resolved);
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }

        /// <summary>고른 경로를 칸에 적을 모양으로. 설정 폴더 아래면 상대 경로.</summary>
        private string ForField(string path) => SettingsChecker.MakeRelative(BaseDirectory, path);

        private string? Resolve(string? path)
        {
            try
            {
                return new EmulatorSettings { BaseDirectory = BaseDirectory }.Resolve(path);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return null;
            }
        }

        // ───────── 검사 ─────────

        private void OnRowEdited(object? sender, EventArgs e) => Edited();

        private void Edited()
        {
            MarkDirty();
            _checkTimer.Stop();
            _checkTimer.Start();
        }

        private EmulatorSettings BuildSettings(string? baseDirectory = null) => new EmulatorSettings
        {
            Devices = _rows.Select(r => r.ToSettings()).ToList(),
            Logs = _logs?.Clone(),
            Remote = _remote?.Clone(),
            BaseDirectory = baseDirectory ?? BaseDirectory,
        };

        private void RunCheck()
        {
            var settings = BuildSettings();
            IReadOnlyList<SettingsFinding> findings;
            try
            {
                findings = SettingsChecker.Check(settings);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                findings = new[] { new SettingsFinding(null, CheckLevel.Error, "잘못된 경로: " + ex.Message) };
            }

            for (var i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                var device = settings.Devices[i];
                var list = findings.Where(f => ReferenceEquals(f.Device, device)).Select(f => new FindingRow(f.Level, f.Message)).ToList();
                if (!row.TryGetPort(out _))
                {
                    list.RemoveAll(f => f.Message.StartsWith("포트 0", StringComparison.Ordinal));
                    list.Add(new FindingRow(CheckLevel.Error, "포트 '" + row.PortText.Trim() + "' 사용 불가. " + row.PortError));
                }

                row.SetFindings(list);
                string? ioPath = null;
                try
                {
                    ioPath = settings.Resolve(device.IoConfigFile);
                }
                catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
                {
                }

                row.SetDriverNames(ioPath is null ? Array.Empty<string>() : DriverNamesOf(ioPath));
            }

            var errors = _rows.Sum(r => r.Findings.Count(f => f.Level == CheckLevel.Error));
            var warnings = _rows.Sum(r => r.Findings.Count(f => f.Level == CheckLevel.Warning));
            var general = findings.Where(f => f.Device is null).ToList();
            errors += general.Count(f => f.Level == CheckLevel.Error);

            string text;
            if (errors > 0) text = "오류 " + errors + "개" + (warnings > 0 ? ", 경고 " + warnings + "개" : string.Empty) + ". 오류가 있는 장치는 시작 안 됨.";
            else if (warnings > 0) text = "경고 " + warnings + "개. 시작은 가능.";
            else text = "문제 없음. 장치 " + _rows.Count + "개.";

            if (general.Count > 0) text = string.Join(" ", general.Select(f => f.Message)) + " " + text;
            if (_path is null) text += " 저장 전.";
            SummaryText.Text = text;
            SummaryIcon.Tone = errors > 0 ? VisualTone.Danger : warnings > 0 ? VisualTone.Warning : VisualTone.Success;
        }

        private IReadOnlyList<string> DriverNamesOf(string path)
        {
            try
            {
                if (!File.Exists(path)) return Array.Empty<string>();
                var stamp = File.GetLastWriteTimeUtc(path);
                if (_driverNames.TryGetValue(path, out var cached) && cached.Stamp == stamp) return cached.Names;
                var names = IoConfigReader.DriverNames(File.ReadAllText(path));
                _driverNames[path] = (stamp, names);
                return names;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Text.Json.JsonException ||
                                       ex is ArgumentException || ex is NotSupportedException)
            {
                return Array.Empty<string>();
            }
        }

        // ───────── 저장 ─────────

        private void OnSave(object sender, RoutedEventArgs e) => Save();

        private void OnSaveAs(object sender, RoutedEventArgs e) => SaveAs();

        private void OnApply(object sender, RoutedEventArgs e)
        {
            if ((_dirty || _path is null) && !Save()) return;
            AppliedPath = _path;
            _closeConfirmed = true;
            Close();
        }

        private bool Save() => _path is null ? SaveAs() : SaveTo(_path);

        private bool SaveAs()
        {
            var dialog = new SaveFileDialog
            {
                Title = "설정 저장",
                Filter = EmulatorSettings.DialogFilter,
                DefaultExt = ".yaml",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = _path != null ? Path.GetFileName(_path) : EmulatorSettings.DefaultFileName,
            };
            if (Directory.Exists(BaseDirectory)) dialog.InitialDirectory = BaseDirectory;
            return dialog.ShowDialog(this) == true && SaveTo(dialog.FileName);
        }

        private bool SaveTo(string path)
        {
            path = Path.GetFullPath(path);
            if (!EmulatorSettings.IsSettingsFile(path)) path = Path.ChangeExtension(path, ".yaml");

            var badPort = _rows.FirstOrDefault(r => !r.TryGetPort(out _));
            if (badPort != null)
            {
                // 포트 칸 아래에 이미 빨갛게 보인다. 그 장치를 골라 칸으로 간다.
                DeviceList.SelectedItem = badPort;
                NoticeBar.Show(VisualTone.Warning, "저장 안 됨. " + badPort.DisplayName + " 포트 확인.", badPort.PortError);
                PortBox.Focus();
                return false;
            }

            var target = Path.GetDirectoryName(path)!;
            var moved = _path != null && !string.Equals(Path.GetFullPath(BaseDirectory).TrimEnd('\\'), target.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            var settings = BuildSettings(target);
            for (var i = 0; i < settings.Devices.Count; i++)
            {
                var device = settings.Devices[i];
                device.MapFile = Rebase(device.MapFile, target, moved) ?? string.Empty;
                device.IoConfigFile = Rebase(device.IoConfigFile, target, moved);
                device.WorkflowFolder = Rebase(device.WorkflowFolder, target, moved) ?? "workflows";
            }

            try
            {
                settings.Validate();
            }
            catch (InvalidDataException ex)
            {
                NoticeBar.Show(VisualTone.Warning, "저장 안 됨. 설정 확인.", ex.Message);
                return false;
            }

            var errors = SettingsChecker.Check(settings).Where(f => f.Level == CheckLevel.Error).ToList();
            if (errors.Count > 0)
            {
                var lines = errors.Take(6).Select(f => "• " + (f.Device != null ? f.Device.Name + ": " : string.Empty) + f.Message);
                var answer = MessageBox.Show(this,
                    "오류 " + errors.Count + "개.\n\n" + string.Join("\n", lines) + (errors.Count > 6 ? "\n…" : string.Empty) +
                    "\n\n그래도 저장? 오류가 있는 장치는 시작 안 됨.",
                    "설정 저장", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes) return false;
            }

            if (_hasComments)
            {
                var answer = MessageBox.Show(this, "저장하면 이 파일의 주석(#)이 없어짐. 저장?", "설정 저장",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
                if (answer != MessageBoxResult.Yes) return false;
            }

            foreach (var device in settings.Devices)
            {
                try
                {
                    var folder = settings.Resolve(device.WorkflowFolder);
                    if (folder != null && !Directory.Exists(folder) && !File.Exists(folder)) Directory.CreateDirectory(folder);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
                {
                }
            }

            try
            {
                settings.Save(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                NoticeBar.Show(VisualTone.Danger, "저장 실패: " + Path.GetFileName(path), ex.Message);
                return false;
            }

            _path = path;
            _folder = target;
            _hasComments = false;
            SavedPath = path;
            for (var i = 0; i < _rows.Count; i++)
            {
                _rows[i].MapFile = settings.Devices[i].MapFile;
                _rows[i].IoConfigFile = settings.Devices[i].IoConfigFile ?? string.Empty;
                _rows[i].WorkflowFolder = settings.Devices[i].WorkflowFolder;
            }

            _checkTimer.Stop();
            MarkClean();
            RunCheck();
            NoticeBar.Show(VisualTone.Success, "저장됨: " + Path.GetFileName(path));
            return true;
        }

        /// <summary>
        /// 저장할 때 경로를 고친다. 절대 경로가 설정 폴더 아래면 상대 경로로 바꾸고,
        /// 다른 폴더로 저장하면(다른 이름으로) 예전 폴더 기준 상대 경로를 새 폴더 기준으로 옮긴다. 환경 변수(%...%)는 그대로 둔다.
        /// </summary>
        private string? Rebase(string? path, string target, bool moved)
        {
            if (string.IsNullOrWhiteSpace(path) || path!.Contains("%")) return path;
            try
            {
                if (Path.IsPathRooted(path)) return SettingsChecker.MakeRelative(target, path);
                return moved ? SettingsChecker.MakeRelative(target, Path.GetFullPath(Path.Combine(BaseDirectory, path))) : path;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return path;
            }
        }

        // ───────── 새로·열기·닫기 ─────────

        private void OnNew(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDiscard()) return;
            NewSettings();
            SelectAndEdit(_rows[0]);
        }

        private void OnOpen(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDiscard()) return;
            var dialog = new OpenFileDialog { Title = "에뮬레이터 설정(.yaml) 고르기", Filter = EmulatorSettings.DialogFilter };
            if (Directory.Exists(BaseDirectory)) dialog.InitialDirectory = BaseDirectory;
            if (dialog.ShowDialog(this) == true) TryLoad(dialog.FileName);
        }

        private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

        private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_closeConfirmed) return;
            if (!ConfirmDiscard()) e.Cancel = true;
        }

        private bool ConfirmDiscard()
        {
            if (!_dirty) return true;
            var answer = MessageBox.Show(this, "저장 안 한 변경 있음. 저장?", "에뮬레이터 설정",
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
            if (answer == MessageBoxResult.Cancel) return false;
            if (answer == MessageBoxResult.Yes) return Save();
            MarkClean();
            return true;
        }

        private void OnPreviewKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
            {
                // 글 상자에서 바로 저장해도 마지막 글자가 들어가게 한다(PropertyChanged 바인딩이라 이미 들어가 있다).
                Save();
                e.Handled = true;
            }
        }

        private void MarkDirty()
        {
            _dirty = true;
            UpdateTitle();
        }

        private void MarkClean()
        {
            _dirty = false;
            UpdateTitle();
        }

        /// <summary>설정 파일을 바로 위 폴더까지 적은 이름. 파일 이름이 거의 emulator.yaml이라 이름만으로는 어느 설정인지 알 수 없다.</summary>
        public static string ShortName(string path) =>
            Path.Combine(Path.GetFileName(Path.GetDirectoryName(path)) ?? string.Empty, Path.GetFileName(path));

        private void UpdateTitle()
        {
            FilePathText.Text = _path is null ? NewFileText : ShortName(_path);
            FilePathText.ToolTip = _path;
            DirtyBadge.Visibility = _dirty ? Visibility.Visible : Visibility.Collapsed;
            Title = "에뮬레이터 설정 - " + (_path != null ? Path.GetFileName(_path) : "새 설정") + (_dirty ? " *" : string.Empty);
        }
    }
}
