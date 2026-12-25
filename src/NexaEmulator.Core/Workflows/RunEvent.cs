using System;
using System.Collections.Generic;
using System.Globalization;
using NexaOps.Common;

namespace NexaEmulator.Workflows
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
            string? nodeId, string? status, string message, DateTimeOffset timestamp, IReadOnlyList<ResolvedName>? names = null, string lane = "")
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
            Names = names ?? Array.Empty<ResolvedName>();
            Lane = lane;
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

        /// <summary>NodeFinished: 이 노드가 이름 안의 변수를 푼 것. 없으면 빈 목록.</summary>
        public IReadOnlyList<ResolvedName> Names { get; }

        /// <summary>쓰기 트리거 태그의 변수에 들어간 값(<c>port=02</c>). 값마다 따로 돈다. 없으면 빈 글.</summary>
        public string Lane { get; }

        /// <summary>실행을 가리키는 글: <c>#12</c> 또는 <c>#12 (port=02)</c>.</summary>
        public string RunLabel => "#" + RunId.ToString(CultureInfo.InvariantCulture) + (Lane.Length == 0 ? string.Empty : " (" + Lane + ")");

        public override string ToString() =>
            Timestamp.ToString("HH:mm:ss.fff") + " [" + DeviceName + "] " + WorkflowName + RunLabel + " " + Kind +
            (NodeId is null ? string.Empty : " " + NodeId) + (Status is null ? string.Empty : " → " + Status) +
            (Message.Length == 0 ? string.Empty : ": " + Message);
    }
}
