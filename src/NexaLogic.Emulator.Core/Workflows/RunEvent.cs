using System;

namespace NexaLogic.Emulator.Workflows
{
    public enum RunEventKind
    {
        RunStarted,
        NodeStarted,
        NodeFinished,
        RunFinished,
        /// <summary>실행하지 못했거나(앞 실행 중, 컴파일 실패) 엔진이 남기는 글.</summary>
        Notice,
    }

    /// <summary>워크플로우 진행 기록 한 줄.</summary>
    public sealed class RunEvent
    {
        public RunEvent(int runId, string deviceName, string workflowId, string workflowName, RunEventKind kind,
            string? nodeId, string? status, string message, DateTimeOffset timestamp)
        {
            RunId = runId;
            DeviceName = deviceName;
            WorkflowId = workflowId;
            WorkflowName = workflowName;
            Kind = kind;
            NodeId = nodeId;
            Status = status;
            Message = message;
            Timestamp = timestamp;
        }

        public int RunId { get; }

        public string DeviceName { get; }

        public string WorkflowId { get; }

        public string WorkflowName { get; }

        public RunEventKind Kind { get; }

        public string? NodeId { get; }

        /// <summary>NodeFinished: 나간 포트 또는 "실패"/"취소". RunFinished: 실행 결과.</summary>
        public string? Status { get; }

        public string Message { get; }

        public DateTimeOffset Timestamp { get; }

        public override string ToString() =>
            Timestamp.ToString("HH:mm:ss.fff") + " [" + DeviceName + "] " + WorkflowName + "#" + RunId + " " + Kind +
            (NodeId is null ? string.Empty : " " + NodeId) + (Status is null ? string.Empty : " → " + Status) +
            (Message.Length == 0 ? string.Empty : ": " + Message);
    }
}
