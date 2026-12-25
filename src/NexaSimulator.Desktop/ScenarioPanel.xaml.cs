using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using NexaGEM.Abstractions;
using NexaOps.Common;
using NexaOps.Common.Wpf;
using NexaSimulator.Desktop.ViewModels;
using NexaSimulator.Scenarios;
using NexaSimulator.Secs;

namespace NexaSimulator.Desktop
{
    /// <summary>
    /// 시나리오 탭: 폴더의 시나리오 목록, 고른 시나리오의 단계 표, 고른 단계의 설정, 실행과 결과.
    /// 고치면 바로 다음 실행부터 쓰이고(도는 것은 시작할 때의 단계로 끝까지 간다), 파일에는 저장할 때 쓴다.
    /// </summary>
    public partial class ScenarioPanel : UserControl
    {
        private const string FileFilter = "시나리오 (*" + Scenario.Extension + ")|*" + Scenario.Extension;

        private readonly ObservableCollection<ScenarioRow> _rows = new ObservableCollection<ScenarioRow>();
        private readonly ObservableCollection<ScenarioStepRow> _steps = new ObservableCollection<ScenarioStepRow>();
        private IScenarioHost? _host;
        private ScenarioEngine _engine = null!;
        private IStepLink _link = null!;
        private string _folder = string.Empty;

        /// <summary>칸을 코드로 채우는 동안 참이다. 그동안의 변경 사건은 사람이 고친 것으로 보지 않는다.</summary>
        private bool _loading;

        /// <summary>SMD가 바뀌어 다시 볼 차례를 잡아 두었는지.</summary>
        private bool _checkQueued;

        public ScenarioPanel() => InitializeComponent();

        /// <summary>시나리오 폴더.</summary>
        public string Folder => _folder;

        /// <summary>목록의 줄.</summary>
        public IReadOnlyList<ScenarioRow> Rows => _rows;

        /// <summary>저장하지 않은 변경이 있는지.</summary>
        public bool IsDirty => _rows.Any(r => r.IsDirty);

        private ScenarioRow? Row => ScenarioGrid.SelectedItem as ScenarioRow;

        /// <summary>하나만 골랐을 때 그 단계.</summary>
        private SecsStep? Step => StepGrid.SelectedItems.Count == 1 ? ((ScenarioStepRow)StepGrid.SelectedItems[0]!).Step : null;

        /// <summary>고칠 수 없는 글이 칸에 남아 있는지. 단계에는 앞의 값이 그대로 있다.</summary>
        private bool HasFieldProblem => new[] { StartProblem, RepeatProblem, WithinProblem, DelayProblem }.Any(t => t.Tag != null);

        internal void Init(IScenarioHost host, ScenarioEngine engine, IStepLink link, string folder, LayoutStore layout)
        {
            _host = host;
            _engine = engine;
            _link = link;
            ScenarioGrid.ItemsSource = _rows;
            StepGrid.ItemsSource = _steps;
            // 창을 줄여도 고른 시나리오가 보이게 한다.
            ScenarioGrid.SizeChanged += (s, e) =>
            {
                if (Row is { } row) ScenarioGrid.ScrollIntoView(row);
            };
            _engine.Started += OnStarted;
            _engine.Stepped += OnStepped;
            _engine.Ended += OnEnded;
            _engine.Skipped += (scenario, reason) => _host.Notify(NoticeLevel.Info, "시나리오 건너뜀: " + scenario.DisplayName + ". 앞의 실행이 아직 끝나지 않음(" + reason + ").");
            if (double.TryParse(layout["secs.scenarioshare"], NumberStyles.Float, CultureInfo.InvariantCulture, out var share) && share > 0.05 && share < 0.95)
            {
                ListRow.Height = new GridLength(share, GridUnitType.Star);
                EditorRow.Height = new GridLength(1 - share, GridUnitType.Star);
            }

            var last = layout["secs.scenarios"];
            OpenFolder(!string.IsNullOrEmpty(last) && Directory.Exists(last) ? last! : folder);
        }

        internal void SaveLayout(LayoutStore layout)
        {
            layout["secs.scenarios"] = _folder;
            var rows = ListRow.ActualHeight + EditorRow.ActualHeight;
            if (rows > 0) layout["secs.scenarioshare"] = Math.Round(ListRow.ActualHeight / rows, 3).ToString(CultureInfo.InvariantCulture);
        }

        // ───── 목록과 파일 ─────

        /// <summary>폴더의 시나리오를 모두 읽어 보인다. 저장하지 않은 변경은 버린다(부르는 쪽이 먼저 묻는다).</summary>
        /// <param name="select">고를 파일. 비우면 첫 줄.</param>
        public void OpenFolder(string folder, string? select = null)
        {
            var full = Path.GetFullPath(folder);
            IReadOnlyList<ScenarioFile> files;
            try
            {
                files = ScenarioFile.LoadFolder(full);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                _host!.Notify(NoticeLevel.Error, "시나리오 폴더를 읽지 못함.", ex.Message);
                files = new ScenarioFile[0];
            }

            foreach (var run in _engine.Running) run.Stop("다른 폴더의 시나리오를 열었다.");
            _folder = full;
            FolderText.Text = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar)) + " 폴더";
            FolderText.ToolTip = full;
            _loading = true;
            _rows.Clear();
            foreach (var file in files) _rows.Add(new ScenarioRow(file.Scenario, file.Path, file.Error));
            _loading = false;
            Select(_rows.FirstOrDefault(r => string.Equals(r.Path, select, StringComparison.OrdinalIgnoreCase)) ?? _rows.FirstOrDefault());
        }

        /// <summary>새 시나리오를 목록에 넣고 고른다. 파일은 저장할 때 생긴다.</summary>
        public void AddNew(IEnumerable<SecsStep> steps) => Add(new Scenario { Name = UniqueName("새 시나리오"), Steps = steps.ToList() });

        private void Add(Scenario scenario)
        {
            var row = new ScenarioRow(scenario, null);
            row.MarkChanged(steps: false);
            _rows.Add(row);
            Select(row);
        }

        private void Select(ScenarioRow? row)
        {
            _loading = true;
            ScenarioGrid.SelectedItem = row;
            if (row != null) ScenarioGrid.ScrollIntoView(row);
            _loading = false;
            ShowScenario();
        }

        private string UniqueName(string name)
        {
            for (var i = 1; ; i++)
            {
                var candidate = i == 1 ? name : name + " " + i.ToString(CultureInfo.InvariantCulture);
                if (_rows.All(r => !string.Equals(r.Name, candidate, StringComparison.OrdinalIgnoreCase))) return candidate;
            }
        }

        private void OnNew(object sender, RoutedEventArgs e)
        {
            AddNew(new SecsStep[0]);
            NameBox.Focus();
            NameBox.SelectAll();
        }

        private void OnCopy(object sender, RoutedEventArgs e)
        {
            if (!(Row?.Scenario is { } scenario)) return;
            var copy = scenario.Clone();
            copy.Path = null;
            copy.Name = UniqueName(scenario.DisplayName + " 사본");
            // 원래 것과 함께 저절로 시작하면 같은 메시지가 두 번 나간다.
            if (copy.IsAutomatic) copy.Enabled = false;
            Add(copy);
        }

        private void OnOpen(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = FileFilter, Title = "시나리오 열기", InitialDirectory = Directory.Exists(_folder) ? _folder : string.Empty };
            if (dialog.ShowDialog(_host!.DialogOwner) != true || !ConfirmDiscard()) return;
            OpenFolder(Path.GetDirectoryName(dialog.FileName)!, dialog.FileName);
        }

        private void OnFolder(object sender, RoutedEventArgs e)
        {
            try
            {
                Directory.CreateDirectory(_folder);
                System.Diagnostics.Process.Start(_folder);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.ComponentModel.Win32Exception)
            {
                _host!.Notify(NoticeLevel.Warning, "시나리오 폴더를 열지 못함.", ex.Message);
            }
        }

        private void OnDelete(object sender, RoutedEventArgs e) => DeleteSelected();

        /// <summary>고른 시나리오를 목록과 디스크에서 지운다. 먼저 묻는다. 지웠으면 참.</summary>
        public bool DeleteSelected()
        {
            if (!(Row is { } row)) return false;
            var file = row.Path is null ? string.Empty : "\n파일도 함께 삭제: " + Path.GetFileName(row.Path);
            if (!_host!.AskYesNo("시나리오 '" + row.Name + "' 삭제?" + file, "시나리오 삭제")) return false;
            try
            {
                if (row.Path != null) File.Delete(row.Path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                _host.Notify(NoticeLevel.Error, "시나리오를 삭제하지 못함: " + row.Name, ex.Message);
                return false;
            }

            if (row.IsRunning) row.Run!.Stop("시나리오를 삭제했다.");
            var index = _rows.IndexOf(row);
            _loading = true;
            _rows.Remove(row);
            _loading = false;
            Select(_rows.Count == 0 ? null : _rows[Math.Min(index, _rows.Count - 1)]);
            _host.Notify(NoticeLevel.Info, "시나리오 삭제: " + row.Name);
            return true;
        }

        private void OnSave(object sender, RoutedEventArgs e) => Save();

        /// <summary>고친 시나리오를 모두 저장한다. 하나라도 저장하지 못하면 알리고 거짓.</summary>
        public bool Save()
        {
            if (HasFieldProblem)
            {
                _host!.Notify(NoticeLevel.Error, "시나리오를 저장하지 못함: " + Row?.Name, "빨간 글이 보이는 칸 수정 필요.");
                return false;
            }

            var saved = new List<string>();
            foreach (var row in _rows.Where(r => r.IsDirty).ToList())
            {
                if (!SaveOne(row)) return false;
                saved.Add(row.Name);
            }

            if (saved.Count == 0) _host!.Notify(NoticeLevel.Info, "저장할 변경 없음.");
            else _host!.Notify(NoticeLevel.Success, "시나리오 저장: " + string.Join(", ", saved));
            return true;
        }

        private bool SaveOne(ScenarioRow row)
        {
            var scenario = row.Scenario!;
            try
            {
                scenario.Validate();
            }
            catch (FormatException ex)
            {
                Select(row);
                _host!.Notify(NoticeLevel.Error, "시나리오를 저장하지 못함: " + row.Name, row.Problems.FirstOrDefault()?.Text ?? ex.Message);
                return false;
            }

            try
            {
                var path = row.Path ?? NewPath(row.Name);
                if (File.Exists(path))
                {
                    var warning = row.Stamp != ScenarioRow.StampOf(path) ? "연 뒤에 다른 곳에서 바뀐 파일. 저장하면 그 내용은 지워짐."
                        : HasComment(File.ReadAllText(path)) ? "파일에 적힌 주석(#)은 저장하면 지워짐."
                        : null;
                    if (warning != null && !_host!.AskYesNo(Path.GetFileName(path) + ": " + warning + "\n저장?", "시나리오 저장")) return false;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                scenario.Save(path);
                row.MarkSaved(path);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                _host!.Notify(NoticeLevel.Error, "시나리오를 저장하지 못함: " + row.Name, ex.Message);
                return false;
            }
        }

        /// <summary>이름으로 지은, 아직 없는 파일 이름.</summary>
        private string NewPath(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var safe = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
            if (safe.Length == 0) safe = "scenario";
            for (var i = 1; ; i++)
            {
                var path = Path.Combine(_folder, safe + (i == 1 ? string.Empty : "_" + i.ToString(CultureInfo.InvariantCulture)) + Scenario.Extension);
                if (!File.Exists(path)) return path;
            }
        }

        private static bool HasComment(string yaml) => yaml.Split('\n').Any(line => line.TrimStart().StartsWith("#", StringComparison.Ordinal) || line.Contains(" #"));

        /// <summary>저장 안 한 변경이 있으면 저장할지 묻는다. 그만두면 거짓.</summary>
        internal bool ConfirmDiscard()
        {
            var dirty = _rows.Where(r => r.IsDirty).Select(r => r.Name).ToList();
            if (dirty.Count == 0) return true;
            var answer = _host!.AskSave("저장 안 한 시나리오 " + dirty.Count.ToString(CultureInfo.InvariantCulture) + "개 저장?\n" + string.Join("\n", dirty.Take(10)));
            if (answer == MessageBoxResult.Cancel) return false;
            return answer != MessageBoxResult.Yes || Save();
        }

        /// <summary>변경을 버리기로 했다. 닫을 때 다시 묻지 않는다.</summary>
        internal void ForgetChanges()
        {
            foreach (var row in _rows) row.ForgetChanges();
        }

        // ───── 고른 시나리오 ─────

        private void OnScenarioSelected(object sender, SelectionChangedEventArgs e)
        {
            if (!_loading) ShowScenario();
        }

        private void ShowScenario()
        {
            var row = Row;
            var scenario = row?.Scenario;
            EditorPanel.Visibility = scenario is null ? Visibility.Collapsed : Visibility.Visible;
            EmptyPanel.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EditorEmptyText.Visibility = scenario is null && _rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            EditorEmptyText.Text = row?.Error is { } error ? "시나리오를 읽지 못함.\n" + error : "위에서 시나리오 선택.";
            CopyButton.IsEnabled = scenario != null;
            DeleteButton.IsEnabled = row != null;
            _loading = true;
            try
            {
                NameBox.Text = scenario?.DisplayName ?? string.Empty;
                StartBox.SelectedIndex = scenario is null ? 0 : (int)scenario.StartKind;
                EveryBox.Text = scenario?.StartKind == ScenarioStart.Every ? DurationText.Format(scenario.EveryValue) : "10s";
                ShowFieldProblem(StartProblem, null);
            }
            finally
            {
                _loading = false;
            }

            ShowSteps(scenario?.Steps.Take(1) ?? new SecsStep[0]);
            Check();
        }

        /// <summary>시작하는 때에 맞는 칸만 보인다.</summary>
        private void ShowStart(Scenario scenario)
        {
            EveryField.Visibility = scenario.StartKind == ScenarioStart.Every ? Visibility.Visible : Visibility.Collapsed;
            EnabledBox.Visibility = scenario.StartKind == ScenarioStart.Manual ? Visibility.Collapsed : Visibility.Visible;
            EnabledBox.IsChecked = scenario.Enabled;
        }

        /// <summary>고쳤다고 적고, 표와 고칠 곳을 다시 보인다.</summary>
        /// <param name="steps">단계나 시작하는 때를 고쳤는지. 그러면 앞 실행의 결과를 지운다.</param>
        private void Edited(bool steps)
        {
            Row!.MarkChanged(steps);
            foreach (var step in _steps) step.Refresh();
            Check();
        }

        private void OnNameChanged(object sender, TextChangedEventArgs e)
        {
            if (_loading || !(Row?.Scenario is { } scenario)) return;
            scenario.Name = NameBox.Text.Trim().Length == 0 ? null : NameBox.Text.Trim();
            Edited(steps: false);
        }

        private void OnStartChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !(Row?.Scenario is { } scenario)) return;
            var kind = (ScenarioStart)StartBox.SelectedIndex;
            _loading = true;
            EveryBox.Text = "10s";
            _loading = false;
            ShowFieldProblem(StartProblem, null);
            scenario.Start = kind == ScenarioStart.Connected ? "connected" : kind == ScenarioStart.Received ? "received" : kind == ScenarioStart.Every ? "every 10s" : null;
            scenario.Enabled = true;
            Edited(steps: false);
        }

        private void OnEveryChanged(object sender, TextChangedEventArgs e)
        {
            if (_loading || !(Row?.Scenario is { } scenario)) return;
            if (!TryTime(EveryBox, StartProblem, out var every) || every is null) return;
            if (every.Value < Scenario.MinEvery)
            {
                ShowFieldProblem(StartProblem, DurationText.Words(Scenario.MinEvery) + " 이상 필요");
                return;
            }

            scenario.Start = "every " + EveryBox.Text.Trim();
            Edited(steps: false);
        }

        private void OnEnabledChanged(object sender, RoutedEventArgs e) => SetEnabled(EnabledBox.IsChecked == true);

        private void OnToggleEnabled(object sender, RoutedEventArgs e) => SetEnabled(Row?.Scenario?.Enabled == false);

        private void SetEnabled(bool enabled)
        {
            if (!(Row?.Scenario is { } scenario)) return;
            scenario.Enabled = enabled;
            Edited(steps: false);
        }

        // ───── 고칠 곳 ─────

        /// <summary>SMD나 맡은 쪽이 바뀌었다. 고르는 목록과 고칠 곳을 곧 다시 본다(글자를 칠 때마다 보지 않게 모은다).</summary>
        internal void SmdChanged()
        {
            if (_host is null || _checkQueued) return;
            _checkQueued = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                _checkQueued = false;
                ShowStep();
                Check();
            }));
        }

        /// <summary>모든 시나리오의 고칠 곳을 찾고, 고칠 곳이 없는 것만 실행기에 준다.</summary>
        private void Check()
        {
            foreach (var row in _rows.Where(r => r.Scenario != null))
            {
                row.Problems = ProblemsOf(row.Scenario!);
                row.ShowStatus();
            }

            _engine.Use(_rows.Where(r => r.Scenario != null && r.Problems.Count == 0).Select(r => r.Scenario!));
            if (!(Row?.Scenario is { } scenario)) return;
            ShowStart(scenario);
            ShowResults();
            ShowRun();
        }

        private IReadOnlyList<ScenarioProblem> ProblemsOf(Scenario scenario)
        {
            var problems = new List<ScenarioProblem>();
            if (scenario.Steps.Count == 0)
            {
                problems.Add(new ScenarioProblem(null, "단계 없음"));
                return problems;
            }

            foreach (var row in ScenarioEdit.Flatten(scenario.Steps))
                if (row.Step.Steps?.Count == 0) problems.Add(new ScenarioProblem(row.Step, "되풀이할 단계 없음"));
            if (scenario.StartKind == ScenarioStart.Received)
            {
                var first = scenario.Steps[0];
                if (!first.IsReceive) problems.Add(new ScenarioProblem(first, "첫 단계는 '받기' 필요"));
                else if (first.DelayValue > TimeSpan.Zero) problems.Add(new ScenarioProblem(first, "첫 단계는 쉬는 시간 없이 시작 필요"));
            }

            problems.AddRange(scenario.Problems(_link.Smd).Select(p => new ScenarioProblem(p.Step, p.ShortText)));
            if (problems.Count > 0) return problems;
            try
            {
                scenario.Validate();
            }
            catch (FormatException ex)
            {
                problems.Add(new ScenarioProblem(null, ex.Message));
            }

            return problems;
        }

        /// <summary>칸 아래에 고칠 곳을 보인다. 없으면 숨긴다.</summary>
        private static void ShowFieldProblem(TextBlock block, string? text)
        {
            block.Text = text ?? string.Empty;
            block.Tag = text;
            block.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>시간 칸을 읽는다. 비었으면 null을 준다. 시간이 아니면 칸 아래에 알리고 거짓.</summary>
        private static bool TryTime(TextBox box, TextBlock problem, out TimeSpan? value)
        {
            value = null;
            ShowFieldProblem(problem, null);
            var text = box.Text.Trim();
            if (text.Length == 0) return true;
            try
            {
                value = DurationText.Parse(text, TimeSpan.Zero, string.Empty);
                return true;
            }
            catch (FormatException)
            {
                ShowFieldProblem(problem, "시간이 아님. 예: 500ms, 10s, 1m");
                return false;
            }
        }

        // ───── 단계 표 ─────

        private void ShowSteps(IEnumerable<SecsStep> select)
        {
            var chosen = new HashSet<SecsStep>(select);
            var focused = StepGrid.IsKeyboardFocusWithin;
            _loading = true;
            try
            {
                _steps.Clear();
                foreach (var (step, number, depth) in ScenarioEdit.Flatten(Row?.Scenario?.Steps ?? new List<SecsStep>())) _steps.Add(new ScenarioStepRow(step, number, depth));
                StepGrid.SelectedItems.Clear();
                foreach (var row in _steps.Where(r => chosen.Contains(r.Step))) StepGrid.SelectedItems.Add(row);
                if (StepGrid.SelectedItems.Count > 0)
                {
                    var first = StepGrid.SelectedItems[0]!;
                    StepGrid.ScrollIntoView(first);
                    // 줄을 새로 만들었으므로 키보드 자리도 다시 준다(Alt+↓를 이어 누를 수 있게).
                    if (focused)
                    {
                        StepGrid.CurrentCell = new DataGridCellInfo(first, StepGrid.Columns[0]);
                        StepGrid.Focus();
                    }
                }
            }
            finally
            {
                _loading = false;
            }

            StepEmptyText.Visibility = _steps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowStep();
        }

        private void OnStepSelected(object sender, SelectionChangedEventArgs e)
        {
            if (!_loading) ShowStep();
        }

        private List<SecsStep> ChosenSteps() => _steps.Where(r => StepGrid.SelectedItems.Contains(r)).Select(r => r.Step).ToList();

        private void AddStep(SecsStep step)
        {
            if (!(Row?.Scenario is { } scenario)) return;
            ScenarioEdit.Insert(scenario.Steps, ChosenSteps().LastOrDefault(), step);
            ShowSteps(new[] { step });
            Edited(steps: true);
        }

        private void OnAddSend(object sender, RoutedEventArgs e)
        {
            if (Sendable(_link.Role).FirstOrDefault() is { } message) AddStep(new SecsStep { Send = message.Name });
            else _host!.Notify(NoticeLevel.Warning, "보낼 메시지 없음.", "'SMD 열기'로 정의를 열거나 왼쪽 목록에 메시지 추가 필요.");
        }

        private void OnAddReceive(object sender, RoutedEventArgs e)
        {
            if (Sendable(Other(_link.Role)).FirstOrDefault() is { } message) AddStep(new SecsStep { Receive = message.Name });
            else _host!.Notify(NoticeLevel.Warning, "받을 메시지 없음.", "'SMD 열기'로 정의를 열거나 왼쪽 목록에 메시지 추가 필요.");
        }

        private void OnAddDelay(object sender, RoutedEventArgs e) => AddStep(new SecsStep { Delay = "1s" });

        private void OnAddWait(object sender, RoutedEventArgs e) => AddStep(new SecsStep { Wait = "connected" });

        private void OnGroup(object sender, RoutedEventArgs e)
        {
            var chosen = ChosenSteps();
            if (!(Row?.Scenario is { } scenario) || chosen.Count == 0) return;
            if (!(ScenarioEdit.Group(scenario.Steps, chosen, 2) is { } group))
            {
                _host!.Notify(NoticeLevel.Warning, "되풀이로 묶지 못함.", "같은 묶음 안에서 이어진 단계만 선택. 되풀이는 " + SecsStep.MaxDepth.ToString(CultureInfo.InvariantCulture) + "겹까지.");
                return;
            }

            ShowSteps(new[] { group });
            Edited(steps: true);
            RepeatBox.Focus();
            RepeatBox.SelectAll();
        }

        private void OnUngroup(object sender, RoutedEventArgs e)
        {
            if (!(Row?.Scenario is { } scenario) || !(Step is { IsRepeat: true } group)) return;
            var inside = group.Steps!.ToList();
            ScenarioEdit.Ungroup(scenario.Steps, group);
            ShowSteps(inside);
            Edited(steps: true);
        }

        private void OnDuplicateStep(object sender, RoutedEventArgs e)
        {
            if (!(Row?.Scenario is { } scenario) || !(Step is { } step)) return;
            ShowSteps(new[] { ScenarioEdit.Duplicate(scenario.Steps, step)! });
            Edited(steps: true);
        }

        private void OnMoveUp(object sender, RoutedEventArgs e) => MoveStep(down: false);

        private void OnMoveDown(object sender, RoutedEventArgs e) => MoveStep(down: true);

        private void MoveStep(bool down)
        {
            if (!(Row?.Scenario is { } scenario) || !(Step is { } step) || !ScenarioEdit.Move(scenario.Steps, step, down)) return;
            ShowSteps(new[] { step });
            Edited(steps: true);
        }

        private void OnDeleteStep(object sender, RoutedEventArgs e)
        {
            var chosen = ChosenSteps();
            if (!(Row?.Scenario is { } scenario) || chosen.Count == 0) return;
            var index = _steps.ToList().FindIndex(r => ReferenceEquals(r.Step, chosen[0]));
            ScenarioEdit.Remove(scenario.Steps, chosen);
            var left = ScenarioEdit.Flatten(scenario.Steps);
            ShowSteps(left.Skip(Math.Min(index, left.Count - 1)).Take(1).Select(r => r.Step));
            Edited(steps: true);
        }

        private void OnGridRightButtonDown(object sender, MouseButtonEventArgs e) => SecsWindow.SelectRowUnderMouse(sender, e);

        private void OnScenarioMenuOpened(object sender, RoutedEventArgs e)
        {
            var scenario = Row?.Scenario;
            RunMenuItem.Header = Row?.IsRunning == true ? "중지" : "실행";
            RunMenuItem.IsEnabled = scenario != null && RunButton.IsEnabled;
            EnableMenuItem.Header = scenario?.Enabled == false ? "자동 시작 켜기" : "자동 시작 끄기";
            EnableMenuItem.IsEnabled = scenario != null && scenario.StartKind != ScenarioStart.Manual;
            CopyMenuItem.IsEnabled = scenario != null;
            DeleteMenuItem.IsEnabled = Row != null;
        }

        private void OnStepMenuOpened(object sender, RoutedEventArgs e)
        {
            GroupMenuItem.IsEnabled = GroupButton.IsEnabled;
            UngroupMenuItem.IsEnabled = Step?.IsRepeat == true;
            DuplicateStepMenuItem.IsEnabled = DuplicateStepButton.IsEnabled;
            MoveUpMenuItem.IsEnabled = MoveUpButton.IsEnabled;
            MoveDownMenuItem.IsEnabled = MoveDownButton.IsEnabled;
            DeleteStepMenuItem.IsEnabled = DeleteStepButton.IsEnabled;
        }

        // ───── 고른 단계의 설정 ─────

        private void ShowStep()
        {
            var count = StepGrid.SelectedItems.Count;
            var step = Step;
            GroupButton.IsEnabled = DeleteStepButton.IsEnabled = count > 0;
            DuplicateStepButton.IsEnabled = MoveUpButton.IsEnabled = MoveDownButton.IsEnabled = step != null;
            StepTitle.Text = step != null ? ((ScenarioStepRow)StepGrid.SelectedItems[0]!).Number + "번 " + ScenarioStepRow.KindOf(step)
                : count > 1 ? "단계 " + count.ToString(CultureInfo.InvariantCulture) + "개 선택" : string.Empty;

            void Show(UIElement field, bool visible) => field.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            Show(MessageField, step?.UsesLink == true && !step.IsWait);
            Show(RepeatField, step?.IsRepeat == true);
            Show(UngroupButton, step?.IsRepeat == true);
            Show(WithinField, step != null && (step.IsReceive || step.IsWait));
            // 되풀이에는 쉬는 시간을 거의 쓰지 않는다. 파일에 적혀 있을 때만 보인다.
            Show(DelayField, step != null && (!step.IsRepeat || step.DelayValue > TimeSpan.Zero));
            foreach (var problem in new[] { RepeatProblem, WithinProblem, DelayProblem }) ShowFieldProblem(problem, null);

            _loading = true;
            try
            {
                if (step != null)
                {
                    MessageCaption.Text = step.IsReceive ? "받을 메시지" : "보낼 메시지";
                    if (step.IsSend) Fill(MessageBox, Sendable(_link.Role).Select(ChoiceOf), step.Send);
                    if (step.IsReceive) Fill(MessageBox, ReceiveChoices(), step.Receive);
                    RepeatBox.Text = (step.Repeat ?? 0).ToString(CultureInfo.InvariantCulture);
                    WithinBox.Text = DurationText.Format(step.WithinValue);
                    DelayBox.Text = step.IsDelay || step.DelayValue > TimeSpan.Zero ? DurationText.Format(step.DelayValue) : string.Empty;
                    DelayCaption.Text = step.IsDelay ? "쉬는 시간" : "시작 전 쉬는 시간";
                }
            }
            finally
            {
                _loading = false;
            }

            ShowAnswers();
        }

        /// <summary>메시지에 따라 달라지는 칸: 답, 값까지 비교, 보낼 값.</summary>
        private void ShowAnswers()
        {
            var step = Step;
            var smd = _link.Smd;
            var sending = step is { IsSend: true } ? Find(step.Send) : null;
            var numbered = step is { IsReceive: true } ? NumberOf(step.Receive) : null;
            _loading = true;
            try
            {
                ReplyField.Visibility = sending?.Wait == true ? Visibility.Visible : Visibility.Collapsed;
                if (sending?.Wait == true)
                {
                    var replies = smd.Messages.Where(m => m.Stream == sending.Stream && m.Function == sending.Function + 1).Select(ChoiceOf);
                    var number = "S" + sending.Stream + "F" + (sending.Function + 1);
                    Fill(ReplyBox, new[] { new ScenarioChoice(null, "아무 답이나"), new ScenarioChoice(number, number + " (번호만 확인)") }.Concat(replies), step!.Reply);
                }

                var answers = numbered is { } request
                    ? smd.Messages.Where(m => m.Stream == request.Stream && (m.Function == request.Function + 1 || m.Function == 0)).ToList()
                    : new List<SmdMessage>();
                AnswerField.Visibility = numbered != null && Find(step!.Receive)?.Wait != false ? Visibility.Visible : Visibility.Collapsed;
                if (numbered != null) Fill(AnswerBox, new[] { new ScenarioChoice(null, "자동 응답에 맡김") }.Concat(answers.Select(ChoiceOf)), step!.Answer);

                // 정의에 적힌 값과 견주는 것은 SMD의 이름으로 골랐을 때만 된다.
                var compared = step is null ? null : step.IsReceive ? step.Receive : step.Reply;
                ValuesBox.Visibility = !string.IsNullOrWhiteSpace(compared) && !SecsStep.TrySxFy(compared, out _, out _) ? Visibility.Visible : Visibility.Collapsed;
                ValuesBox.IsChecked = step?.Values == true;
            }
            finally
            {
                _loading = false;
            }

            ShowValues();
        }

        /// <summary>보낼 메시지(또는 보낼 답)의 값 칸.</summary>
        private void ShowValues()
        {
            var step = Step;
            var message = step is null ? null : Find(step.IsSend ? step.Send : step.Answer);
            var rows = new List<ScenarioValueRow>();
            if (step != null && message != null)
            {
                var left = new Dictionary<string, string>(step.Set ?? new Dictionary<string, string>());
                foreach (var item in StepValues.Leaves(message).ToList())
                {
                    var key = left.Keys.FirstOrDefault(k => ReferenceEquals(StepValues.Find(message, k, out _), item));
                    rows.Add(new ScenarioValueRow(key ?? StepValues.KeyOf(message, item), item, key is null ? string.Empty : left[key], OnValueChanged));
                    if (key != null) left.Remove(key);
                }

                rows.AddRange(left.Select(p => new ScenarioValueRow(p.Key, p.Value, OnValueChanged)));
            }

            ValueList.ItemsSource = rows;
            SetField.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private SmdMessage? Find(string? name) =>
            string.IsNullOrWhiteSpace(name) ? null : _link.Smd.Messages.FirstOrDefault(m => string.Equals(m.Name, name!.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>받을 메시지의 번호. SMD의 이름이면 그 정의의 번호.</summary>
        private (byte Stream, byte Function)? NumberOf(string? text) =>
            SecsStep.TrySxFy(text, out var stream, out var function) ? (stream, function) : Find(text) is { } message ? (message.Stream, message.Function) : ((byte, byte)?)null;

        private static EquipmentRole Other(EquipmentRole role) => role == EquipmentRole.Host ? EquipmentRole.Equipment : EquipmentRole.Host;

        /// <summary>그쪽이 먼저 보내는 메시지(홀수 Function).</summary>
        private IEnumerable<SmdMessage> Sendable(EquipmentRole role) => _link.Smd.Messages.Where(m => m.IsPrimary && m.IsSentBy(role));

        private static ScenarioChoice ChoiceOf(SmdMessage message) =>
            new ScenarioChoice(message.Name, message.Name.StartsWith(message.SxFy, StringComparison.OrdinalIgnoreCase) ? message.Name : message.SxFy + " " + message.Name);

        private IEnumerable<ScenarioChoice> ReceiveChoices()
        {
            var messages = Sendable(Other(_link.Role)).ToList();
            return messages.Select(ChoiceOf).Concat(messages.Select(m => m.SxFy).Distinct().Select(s => new ScenarioChoice(s, s + " (번호만 확인)")));
        }

        /// <summary>고를 것을 채우고 지금 값을 고른다. 목록에 없는 값(지운 메시지, 반대쪽 메시지)도 그대로 보인다.</summary>
        private void Fill(ComboBox box, IEnumerable<ScenarioChoice> choices, string? value)
        {
            var wanted = string.IsNullOrWhiteSpace(value) ? null : value!.Trim();
            var all = choices.ToList();
            var chosen = all.FirstOrDefault(c => string.Equals(c.Value, wanted, StringComparison.OrdinalIgnoreCase));
            if (chosen is null)
            {
                var known = Find(wanted) != null;
                chosen = new ScenarioChoice(wanted, wanted + (known ? string.Empty : SecsStep.TrySxFy(wanted, out _, out _) ? " (번호만 확인)" : " (SMD에 없음)"));
                all.Insert(0, chosen);
            }

            box.ItemsSource = all;
            box.SelectedItem = chosen;
        }

        private void OnMessageChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !(Step is { } step) || !(MessageBox.SelectedItem is ScenarioChoice { Value: { } value })) return;
            if (step.IsSend)
            {
                step.Send = value;
                // 앞 메시지의 답과 값은 새 메시지에 맞지 않는다.
                step.Reply = null;
                step.Set = null;
            }
            else
            {
                step.Receive = value;
                if (NumberOf(value) is { } request && Find(step.Answer) is { } answer && (answer.Stream != request.Stream || answer.Function != request.Function + 1)) (step.Answer, step.Set) = (null, null);
            }

            if (step.IsSend || SecsStep.TrySxFy(value, out _, out _)) step.Values = false;
            ShowAnswers();
            Edited(steps: true);
        }

        private void OnReplyChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !(Step is { } step) || !(ReplyBox.SelectedItem is ScenarioChoice choice)) return;
            step.Reply = choice.Value;
            if (choice.Value is null || SecsStep.TrySxFy(choice.Value, out _, out _)) step.Values = false;
            ShowAnswers();
            Edited(steps: true);
        }

        private void OnAnswerChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !(Step is { } step) || !(AnswerBox.SelectedItem is ScenarioChoice choice)) return;
            step.Answer = choice.Value;
            step.Set = null;
            ShowValues();
            Edited(steps: true);
        }

        private void OnValuesChanged(object sender, RoutedEventArgs e)
        {
            if (!(Step is { } step)) return;
            step.Values = ValuesBox.IsChecked == true;
            Edited(steps: true);
        }

        private void OnValueChanged(string key, string value)
        {
            if (!(Step is { } step)) return;
            var set = step.Set ?? new Dictionary<string, string>();
            if (value.Length == 0) set.Remove(key);
            else set[key] = value;
            step.Set = set.Count == 0 ? null : set;
            Edited(steps: true);
        }

        /// <summary>앞 단계에서 받은 값을 골라 칸에 넣는다.</summary>
        private void OnPickReceived(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            if (!(ReceivedMenu(button) is { } menu)) return;
            button.ContextMenu = menu;
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.Closed += (_, _) => button.ContextMenu = null;
            menu.IsOpen = true;
        }

        /// <summary>메시지마다 고를 항목을 늘어놓은 메뉴. 가까운 단계의 것이 위다.</summary>
        private ContextMenu? ReceivedMenu(Button button)
        {
            if (!(Step is { } step) || !(Row?.Scenario is { } scenario) || !(button.Parent is Grid line)) return null;
            var box = line.Children.OfType<TextBox>().Single();
            var menu = new ContextMenu { Style = (Style)FindResource("Nx.ContextMenu") };
            // 이름의 밑줄을 단축키 표시로 읽지 않게 글 상자에 넣는다.
            void Add(string text, string example, Action? pick)
            {
                var item = new MenuItem { Header = new TextBlock { Text = text }, InputGestureText = example, IsEnabled = pick != null };
                AutomationProperties.SetName(item, text);
                if (pick != null) item.Click += (_, _) => pick();
                menu.Items.Add(item);
            }

            foreach (var message in StepChecker.ReceivedBefore(scenario.Steps, step, _link.Smd))
            {
                var choices = ReceivedValues.Choices(message);
                if (choices.Count == 0) continue;
                if (menu.Items.Count > 0) menu.Items.Add(new Separator());
                Add(message.Name, string.Empty, null);
                foreach (var (key, item) in choices) Add(key, item.Value.Length > 24 ? item.Value.Substring(0, 24) + "…" : item.Value, () => Put(box, ReceivedValues.Reference(message.Name, key)));
            }

            if (menu.Items.Count == 0) Add("앞에 메시지 이름으로 받는 단계 없음", string.Empty, null);
            return menu;
        }

        /// <summary>커서 자리에 넣는다. 받은 값 하나만 적혀 있으면 그것을 바꾼다.</summary>
        private static void Put(TextBox box, string reference)
        {
            if (ReceivedValues.IsWhole(box.Text)) box.SelectAll();
            box.SelectedText = reference;
            box.CaretIndex = box.SelectionStart + box.SelectionLength;
            box.Focus();
        }

        private void OnRepeatChanged(object sender, TextChangedEventArgs e)
        {
            if (_loading || !(Step is { } step)) return;
            var valid = int.TryParse(RepeatBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var repeat) && repeat <= SecsStep.MaxRepeat;
            ShowFieldProblem(RepeatProblem, valid ? null : "0~" + SecsStep.MaxRepeat.ToString(CultureInfo.InvariantCulture) + " 사이의 수 필요");
            if (!valid) return;
            step.Repeat = repeat;
            Edited(steps: true);
        }

        private void OnWithinChanged(object sender, TextChangedEventArgs e)
        {
            if (_loading || !(Step is { } step) || !TryTime(WithinBox, WithinProblem, out var time)) return;
            step.Within = time is null ? null : WithinBox.Text.Trim();
            Edited(steps: true);
        }

        private void OnDelayChanged(object sender, TextChangedEventArgs e)
        {
            if (_loading || !(Step is { } step) || !TryTime(DelayBox, DelayProblem, out var time)) return;
            if (step.IsDelay && time is null)
            {
                ShowFieldProblem(DelayProblem, "시간 입력 필요. 예: 500ms, 10s, 1m");
                return;
            }

            step.Delay = time is null || (time == TimeSpan.Zero && !step.IsDelay) ? null : DelayBox.Text.Trim();
            Edited(steps: true);
        }

        // ───── 실행 ─────

        private void OnRun(object sender, RoutedEventArgs e) => RunOrStop();

        /// <summary>고른 시나리오를 실행한다. 도는 중이면 중지한다. 실행할 수 없으면 까닭을 알리고 거짓.</summary>
        public bool RunOrStop()
        {
            if (!(Row?.Scenario is { } scenario)) return false;
            if (Row.IsRunning)
            {
                Row.Run!.Stop("사람이 중지했다.");
                return true;
            }

            if (WhyNot() is { } why)
            {
                _host!.Notify(NoticeLevel.Warning, "실행하지 못함: " + Row.Name, why);
                return false;
            }

            return _engine.Start(scenario) != null;
        }

        /// <summary>지금 실행할 수 없는 까닭. 실행할 수 있으면 null.</summary>
        private string? WhyNot()
        {
            var row = Row!;
            if (HasFieldProblem) return "빨간 글이 보이는 칸 수정 필요.";
            if (row.Problems.Count > 0)
            {
                var first = row.Problems[0];
                var number = first.Step is null ? null : _steps.FirstOrDefault(s => ReferenceEquals(s.Step, first.Step))?.Number;
                return (number is null ? string.Empty : number + "번 단계: ") + first.Text + (row.Problems.Count > 1 ? " (외 " + (row.Problems.Count - 1).ToString(CultureInfo.InvariantCulture) + "곳)" : string.Empty);
            }

            return _link.IsConnected || row.Scenario!.Steps[0].IsWait ? null : "연결 안 됨. 왼쪽의 '연결 시작' 필요.";
        }

        /// <summary>실행 단추와 그 옆의 글. 연결 상태가 바뀌어도 부른다.</summary>
        internal void ShowRun()
        {
            if (_host is null || !(Row is { Scenario: { } } row)) return;
            var why = row.IsRunning ? null : WhyNot();
            RunText.Text = row.IsRunning ? "중지" : "실행";
            RunIcon.Text = row.IsRunning ? "\uE71A" : "\uE768";
            System.Windows.Automation.AutomationProperties.SetName(RunButton, RunText.Text);
            RunButton.IsEnabled = why is null;
            RunHint.Text = why ?? string.Empty;
        }

        private ScenarioRow? RowOf(ScenarioRun run) => _rows.FirstOrDefault(r => ReferenceEquals(r.Scenario, run.Scenario));

        private void OnStarted(ScenarioRun run)
        {
            if (!(RowOf(run) is { } row)) return;
            row.MarkRun(run);
            row.ShowStatus();
            if (!ReferenceEquals(row, Row)) return;
            ShowResults();
            ShowRun();
        }

        private void OnStepped(ScenarioRun run, StepProgress progress)
        {
            if (!(RowOf(run) is { } row) || !ReferenceEquals(row.Run, run)) return;
            if (!progress.Step.IsRepeat)
            {
                row.At = progress;
                row.ShowStatus();
            }

            // 도는 동안 단계를 고쳤으면 번호가 맞지 않는다.
            if (row.RunVersion != row.Version) return;
            row.Results[progress.Number] = progress;
            var shown = ReferenceEquals(row, Row);
            if (progress.Step.IsRepeat && progress.State == StepState.Running)
            {
                // 되풀이가 다시 돌면 안의 단계도 처음부터 보인다.
                foreach (var number in row.Results.Keys.Where(n => n.StartsWith(progress.Number + "-", StringComparison.Ordinal)).ToList())
                {
                    row.Results.Remove(number);
                    if (shown) _steps.FirstOrDefault(s => s.Number == number)?.ShowResult(null, true);
                }
            }

            if (shown) _steps.FirstOrDefault(s => s.Number == progress.Number)?.ShowResult(progress, true);
        }

        private void OnEnded(ScenarioRun run)
        {
            if (!(RowOf(run) is { } row) || !ReferenceEquals(row.Run, run)) return;
            row.ShowStatus();
            if (run.State == ScenarioRunState.Failed && (!run.IsAutomatic || run.Problem != row.LastProblem))
                _host!.Notify(NoticeLevel.Warning, "시나리오 " + row.StateText + ". " + row.Name, run.Problem);
            else if (run.State == ScenarioRunState.Done && !run.IsAutomatic)
                _host!.Notify(NoticeLevel.Info, "시나리오 " + row.StateText + ". " + row.Name);
            if (run.State != ScenarioRunState.Stopped) row.LastProblem = run.Problem;
            if (!ReferenceEquals(row, Row)) return;
            ShowResults();
            ShowRun();
        }

        /// <summary>단계 표의 결과 칸. 고칠 곳이 있는 단계는 그것을 먼저 보인다.</summary>
        private void ShowResults()
        {
            if (!(Row is { } row)) return;
            foreach (var step in _steps)
            {
                var problem = row.IsRunning ? null : row.Problems.FirstOrDefault(p => ReferenceEquals(p.Step, step.Step));
                if (problem != null) step.ShowProblem(problem.Text);
                else step.ShowResult(row.Results.TryGetValue(step.Number, out var result) ? result : null, row.IsRunning);
            }

            var chosen = Step;
            var wrong = chosen is null ? null : row.Problems.FirstOrDefault(p => ReferenceEquals(p.Step, chosen));
            ShowFieldProblem(StepProblem, wrong?.Text);
        }

        // ───── 단축키 ─────

        /// <summary>시나리오 탭의 단축키. 처리했으면 참.</summary>
        internal bool HandleKey(Key key, ModifierKeys modifiers, DependencyObject? focus)
        {
            var click = new RoutedEventArgs();
            var inSteps = SecsWindow.IsWithin(focus, StepGrid);
            var inList = SecsWindow.IsWithin(focus, ScenarioGrid);
            switch (modifiers)
            {
                case ModifierKeys.None when key == Key.F5:
                    RunOrStop();
                    return true;
                case ModifierKeys.None when key == Key.Delete && inSteps:
                    OnDeleteStep(this, click);
                    return true;
                case ModifierKeys.None when key == Key.Delete && inList:
                    DeleteSelected();
                    return true;
                case ModifierKeys.Control when key == Key.S:
                    Save();
                    return true;
                case ModifierKeys.Control when key == Key.N:
                    OnNew(this, click);
                    return true;
                case ModifierKeys.Control when key == Key.O:
                    OnOpen(this, click);
                    return true;
                case ModifierKeys.Control when key == Key.D && inSteps:
                    OnDuplicateStep(this, click);
                    return true;
                case ModifierKeys.Control when key == Key.D && inList:
                    OnCopy(this, click);
                    return true;
                case ModifierKeys.Alt when inSteps && (key == Key.Up || key == Key.Down):
                    MoveStep(key == Key.Down);
                    return true;
                default:
                    return false;
            }
        }
    }
}
