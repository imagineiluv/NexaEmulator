using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using NexaEmulator.Desktop.Controls;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Workflows;
using NexaOps.Common;

namespace NexaEmulator.Desktop
{
    /// <summary>메인 창: 진행.</summary>
    public partial class MainWindow
    {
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
                    row.Started(e);
                    break;
                case RunEventKind.NodeFinished when e.Status == "실패" && e.NodeId != null:
                    row.NodeFailed(e);
                    return;
                case RunEventKind.RunFinished:
                    row.Finished(e);
                    break;
                case RunEventKind.Notice when e.Status == "예약":
                    row.Queued(e);
                    break;
                case RunEventKind.Notice when e.Status == "정지" || e.Status == "재개":
                    row.IsPaused = e.Status == "정지";
                    break;
            }

            UpdateWorkflowPauseButton();
        }

        // 캔버스에 보이는 실행. 트리거 변수 값마다 같은 워크플로우가 동시에 돌 수 있어, 마지막에 시작한 것만 보인다.
        private int? _canvasRun;

        private void UpdateCanvas(RunEvent e)
        {
            if (e.Kind == RunEventKind.RunStarted) _canvasRun = e.RunId;
            else if (e.Kind == RunEventKind.Notice || e.RunId != (_canvasRun ??= e.RunId)) return;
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

        /// <summary>고른 줄의 실행에서 풀린 이름과 주소를 표 아래에 보인다.</summary>
        private void OnRunSelected(object sender, SelectionChangedEventArgs e)
        {
            var row = RunGrid.SelectedItem as RunRow;
            var names = RunRow.DescribeNames(_runs, row);
            RunNamesPanel.Visibility = names.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            RunNamesTitle.Text = row is null ? string.Empty : row.Workflow + " " + row.RunId + "에서 풀린 이름";
            RunNamesText.Text = names;
        }

        private void OnClearRuns(object sender, RoutedEventArgs e)
        {
            _runs.Clear();
            RunCountText.Text = string.Empty;
            FlowCanvas.ClearStates();
        }
    }
}
