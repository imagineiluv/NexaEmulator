using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Presentation;
using NexaEmulator.Desktop.Controls;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using Path = System.IO.Path;

namespace NexaEmulator.Desktop
{
    /// <summary>메인 창: 워크플로우 편집기.</summary>
    public partial class MainWindow
    {
        // ───────────────────────── 편집기 ─────────────────────────

        private void ShowEditor(WorkflowModel? model, string? path)
        {
            _editing = model;
            _editingPath = path;
            _canvasRun = null;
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
            if (!TagPicker.CommitFocused(Keyboard.FocusedElement as DependencyObject) && Keyboard.FocusedElement is TextBox box) box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            ApplyNodeLabel();
            ApplyTrigger();
        }

        private void OnSaveWorkflow(object sender, RoutedEventArgs e) => SaveEditing();

        private void OnCheckWorkflow(object sender, RoutedEventArgs e)
        {
            if (_editing is null) return;
            CommitPendingEdits();
            var (_, errors) = _editing.Compile();
            var warnings = EditingCatalog is TagCatalog catalog ? _editing.CheckTags(catalog) : new[] { "태그는 검사하지 못했다: " + (_editorCatalog.Error ?? "고른 장치가 없다.") };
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
            var ran = entry.Name + " 실행 #" + summary.RunId + ": " + RunRow.DescribeStatus(summary.Status.ToString());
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
    }
}
