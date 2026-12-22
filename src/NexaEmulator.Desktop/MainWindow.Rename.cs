using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls.Primitives;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Presentation;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;

namespace NexaEmulator.Desktop
{
    /// <summary>메인 창: 여러 워크플로우의 이름 한꺼번에 바꾸기, 번호 바꿔 복제.</summary>
    public partial class MainWindow
    {
        private void OnWorkflowTools(object sender, RoutedEventArgs e)
        {
            RenameIoNamesItem.IsEnabled = UsesIoNames;
            RenameIoNamesItem.InputGestureText = UsesIoNames ? string.Empty : "IOConfig 없음";
            var menu = WorkflowToolsButton.ContextMenu;
            menu.PlacementTarget = WorkflowToolsButton;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private void OnRenameIoNames(object sender, RoutedEventArgs e)
        {
            if (!(EditingCatalog is TagCatalog catalog)) return;
            RenameInFiles((workflows, expectations, ofDevice, backup) => new RenameWindow("IOName을 블록 이름으로 바꾸기",
                "워크플로우와 기대 시험 파일에 적은 IOName을 MAP의 블록 이름으로 바꾼다. 조건·목록·값의 자리표시까지 바꾸고 뜻은 그대로다. 모두 바꾸면 설정에서 IOConfig를 빼도 된다.",
                RenamePlan.Create(workflows, expectations, ofDevice, skipped => TagRenamer.ToBlockNames(catalog, skipped)), backup, _layout));
        }

        private void OnFixMissingNames(object sender, RoutedEventArgs e)
        {
            if (!(EditingCatalog is TagCatalog catalog)) return;
            RenameInFiles((workflows, expectations, ofDevice, backup) =>
            {
                var fixes = new NameFixes(workflows, expectations, ofDevice, catalog);
                var missing = new MissingNameList(fixes, catalog);
                if (missing.Rows.Count > 0)
                    return new RenameWindow("MAP에 없는 이름 고치기",
                        "워크플로우와 기대 시험 파일에 적혔지만 MAP에 없는 블록과 항목이다. 대신 쓸 이름을 고르면 그 이름을 쓰는 모든 파일에서 바꾼다.", missing, backup, _layout);
                if (fixes.Notes.Count == 0) Notify(NoticeLevel.Success, "워크플로우에 적은 이름이 모두 MAP에 있다");
                else Notify(NoticeLevel.Warning, "MAP에 없는 이름은 없지만 읽지 못한 파일이 있다", string.Join(Environment.NewLine, fixes.Notes));
                return null;
            });
        }

        /// <summary>고른 장치의 워크플로우 모두와 설정 폴더의 기대 파일에서 이름을 바꾼다. 미리 보여 주고, 바꾸기를 눌러야 쓴다.</summary>
        /// <param name="preview">워크플로우 파일, 기대 파일, 기대의 device가 이 장치인지, 백업 폴더를 받아 보여 줄 창을 만든다. 보여 줄 것이 없으면 null.</param>
        private void RenameInFiles(Func<IReadOnlyList<string>, IReadOnlyList<string>, Func<string?, bool>, string, RenameWindow?> preview)
        {
            var runtime = _device;
            var engine = runtime?.Engine;
            if (runtime is null || engine is null || _host is null)
            {
                Notify(NoticeLevel.Warning, "떠 있는 장치가 없어 워크플로우의 이름을 바꾸지 못한다.");
                return;
            }

            if (!SettleEditing()) return;

            var onlyDevice = _host.Devices.Count == 1;
            var backup = Path.Combine(Path.GetDirectoryName(LayoutFile)!, "backup", DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + runtime.Name);
            var window = preview(engine.Workflows.Select(w => w.FilePath).ToList(), ExpectationFiles(),
                device => device is null ? onlyDevice : string.Equals(device, runtime.Name, StringComparison.OrdinalIgnoreCase), backup);
            if (window is null) return;
            window.Owner = this;
            if (window.ShowDialog() != true)
            {
                SetStatus("이름 바꾸기를 취소했다. 아무것도 바꾸지 않았다.");
                return;
            }

            var report = window.Plan.Apply(backup);
            engine.Reload();
            ReopenEditing();
            var done = "파일 " + report.Written.Count + "개의 이름을 바꿨다";
            var kept = report.Written.Count > 0 ? "바꾸기 전 파일: " + backup : string.Empty;
            if (report.Problems.Count == 0) Notify(NoticeLevel.Success, done, kept);
            else Notify(NoticeLevel.Warning, done + ", " + report.Problems.Count + "개는 바꾸지 못했다", string.Join(Environment.NewLine, report.Problems.Concat(new[] { kept })));
        }

        /// <summary>파일을 읽고 쓰기 전에, 고치던 것을 저장하거나 버린다. 그만두면 거짓.</summary>
        private bool SettleEditing()
        {
            CommitPendingEdits();
            var wasDirty = _dirty;
            if (!ConfirmDiscard()) return false;
            if (wasDirty) ReopenEditing();
            return true;
        }

        private void OnDuplicateWorkflowMenu(object sender, RoutedEventArgs e)
        {
            var engine = _device?.Engine;
            if (engine is null || !(EditingCatalog is TagCatalog catalog) || !((sender as FrameworkElement)?.DataContext is WorkflowRow row) || !SettleEditing()) return;
            var path = row.Entry.FilePath;
            try
            {
                var source = WorkflowModel.Load(path);
                var (from, to) = WorkflowCopy.Suggest(source, path, catalog, engine.Workflows);
                var window = new RenameWindow("번호 바꿔 복제: " + source.Name,
                    "이름, id, 설명, 블록 이름에 든 글을 새 글로 바꾼 사본을 만든다. 번호가 여럿이면 앞 글까지 적는다(PORT01 → PORT02). 값이나 기록 글은 바꾸지 않는다.",
                    from, to, (a, b) => WorkflowCopy.Create(source, path, a, b, catalog, engine.Workflows), _layout) { Owner = this };
                if (window.ShowDialog() != true) return;
                var report = window.Plan.Apply(engine.Folder);
                if (report.Written.Count == 0)
                {
                    Notify(NoticeLevel.Error, "사본을 만들지 못했다", string.Join(Environment.NewLine, report.Problems));
                    return;
                }

                engine.Reload();
                var made = report.Written[0];
                WorkflowSearchBox.Clear(); // 사본의 카드가 걸러져 안 보이지 않게 한다.
                ShowEditor(WorkflowModel.Load(made), made);
                ShowWorkflows();
                Tabs.SelectedIndex = 0;
                SetStatus("사본을 만들었다: " + made);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                Notify(NoticeLevel.Error, "워크플로우를 복제하지 못했다: " + Path.GetFileName(path), ex.Message);
            }
        }

        /// <summary>설정 파일과 같은 폴더의 기대 파일(*.expect.yaml).</summary>
        private IReadOnlyList<string> ExpectationFiles()
        {
            var folder = _settingsPath is null ? null : Path.GetDirectoryName(Path.GetFullPath(_settingsPath));
            if (folder is null || !Directory.Exists(folder)) return Array.Empty<string>();
            return Directory.GetFiles(folder, "*.expect.yaml").Concat(Directory.GetFiles(folder, "*.expect.yml")).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>열어 둔 워크플로우를 파일 내용으로 다시 연다. 고르던 노드는 그대로 고른다.</summary>
        private void ReopenEditing()
        {
            var path = _editingPath;
            if (path is null) return;
            var selected = FlowCanvas.SelectedNodeId;
            try
            {
                ShowEditor(WorkflowModel.Load(path), path);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                ShowEditor(null, null);
                Notify(NoticeLevel.Error, "워크플로우를 열지 못했다: " + Path.GetFileName(path), ex.Message);
                return;
            }

            if (selected is null || _editing?.FindNode(selected) is null) return;
            FlowCanvas.Select(selected);
            ShowSelectedNode();
        }
    }
}
