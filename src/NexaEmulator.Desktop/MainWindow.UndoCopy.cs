using System;
using System.Windows;
using System.Windows.Controls;

namespace NexaEmulator.Desktop
{
    /// <summary>메인 창: 되돌리기·복사.</summary>
    public partial class MainWindow
    {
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
                SetStatus(redo ? "다시 할 것 없음" : "되돌릴 것 없음");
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
            SetStatus((redo ? "다시 하기 완료" : "되돌리기 완료") + (_dirty ? " (저장 안 함)" : " (저장한 내용과 같음)"));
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
            SetStatus("노드 복사됨: " + (node.Label ?? node.Id) + ". Ctrl+V로 붙이기(다른 워크플로우에도 가능).");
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
            SetStatus("노드 붙임: " + node.Id + " (연결은 제외)");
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
    }
}
