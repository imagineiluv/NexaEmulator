using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Workflows;
using NexaOps.Common;
using NexaOps.Common.Workflows;

namespace NexaEmulator.Desktop
{
    /// <summary>메인 창: 워크플로우 목록.</summary>
    public partial class MainWindow
    {
        // ───────────────────────── 워크플로우 목록 ─────────────────────────

        private void ShowWorkflows()
        {
            var selectedPath = (WorkflowList.SelectedItem as WorkflowRow)?.Entry.FilePath ?? _editingPath;
            _loading = true;
            try
            {
                _workflowRows.Clear();
                var engine = _device?.Engine;
                ShowWorkflowCount();
                if (engine is null) return;
                foreach (var entry in engine.Workflows) _workflowRows.Add(new WorkflowRow(entry));
                WorkflowList.SelectedItem = _workflowRows.FirstOrDefault(r => PathEquals(r.Entry.FilePath, selectedPath));
            }
            finally
            {
                _loading = false;
            }
        }

        // ── 목록에서 찾기

        private void OnWorkflowSearchChanged(object sender, TextChangedEventArgs e)
        {
            // 거르면 숨은 카드의 고르기가 풀린다. 열어 둔 워크플로우가 다시 보이면 다시 고른 것으로 둔다(열지는 않는다).
            var loading = _loading;
            _loading = true;
            try
            {
                _workflowView.Refresh();
                WorkflowList.SelectedItem = _workflowRows.FirstOrDefault(r => PathEquals(r.Entry.FilePath, _editingPath));
            }
            finally
            {
                _loading = loading;
            }

            ShowWorkflowCount();
        }

        private void OnWorkflowSearchKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape || WorkflowSearchBox.Text.Length == 0) return;
            WorkflowSearchBox.Clear();
            e.Handled = true;
        }

        /// <summary>찾는 중이면 맞는 수와 모두 몇 개인지, 보일 카드가 없으면 그 까닭을 적는다.</summary>
        private void ShowWorkflowCount()
        {
            var text = WorkflowSearchBox.Text;
            var searching = text.Trim().Length > 0;
            var shown = _workflowRows.Count(r => r.Matches(text));
            WorkflowSearchHint.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            WorkflowCountText.Text = searching ? shown + " / " + _workflowRows.Count : string.Empty;
            WorkflowEmptyText.Text = _workflowRows.Count == 0 ? "워크플로우가 없다. + 로 새로 만든다." : "맞는 워크플로우가 없다.";
            WorkflowEmptyText.Visibility = shown == 0 && _device?.Engine != null ? Visibility.Visible : Visibility.Collapsed;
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
            WorkflowSearchBox.Clear(); // 새 카드가 걸러져 안 보이지 않게 한다.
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
                var target = WorkflowList.SelectedItem ?? WorkflowList.Items.Cast<object>().FirstOrDefault();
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
    }
}
