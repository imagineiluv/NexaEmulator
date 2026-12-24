using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaOps.Common;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>왼쪽 워크플로우 카드에 보이는 문제 글.</summary>
    public class WorkflowRowTests
    {
        private static Task WithRowAsync(string tag, Action<WorkflowRow> test) => WithRowAsync(tag, _ => { }, test);

        private static async Task WithRowAsync(string tag, Action<WorkflowModel> change, Action<WorkflowRow> test)
        {
            await using var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, null));
            var folder = Path.Combine(Path.GetTempPath(), "nexa-row-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var model = new WorkflowModel("w", "w");
                var node = model.AddNode(EmulatorNodeTypes.Find("plc.write")!, 0, 0);
                foreach (var (name, value) in new[] { ("tag", tag), ("item", "MODE"), ("value", "1") }) node.SetText(node.Type!.Properties.Single(p => p.Name == name), value);
                change(model);
                model.Save(Path.Combine(folder, "w.workflow"));
                using var engine = new WorkflowEngine(device, folder);
                engine.Reload();
                test(new WorkflowRow(engine.Workflows.Single()));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static RunEvent Event(RunEventKind kind, int runId, string lane, string? status = null, string message = "", string? node = null) =>
            new RunEvent(runId, "EQ01_PLC", "w", "w", kind, node, status, message, new DateTimeOffset(2026, 12, 22, 8, 37, 45, TimeSpan.Zero), null, lane);

        private static RunEvent Finished(string status, string message = "") => Event(RunEventKind.RunFinished, 1, string.Empty, status, message);

        [Fact]
        public Task Failure_shows_why_until_the_next_success() => WithRowAsync("EQ_STATUS", row =>
        {
            Assert.False(row.HasProblem);
            row.NodeFailed(Event(RunEventKind.NodeFinished, 1, string.Empty, "실패", "태그(블록) 'X'가 없다.", "write1"));
            row.Finished(Finished("Faulted", "Node 'write1' returned a failed canonical result: 태그(블록) 'X'가 없다. (write1)"));
            Assert.Equal((WorkflowVisual.Failed, "실패: write1: 태그(블록) 'X'가 없다.", true), (row.Visual, row.Problem, row.IsProblemError));
            Assert.EndsWith("08:37:45 실패", row.Subtitle);

            // 노드 실패 없이 끝난 실패는 실행의 글을 보인다. 앞 실행의 노드 글이 남지 않는다.
            row.Finished(Finished("Faulted", "단계가 너무 많다."));
            Assert.Equal("실패: 단계가 너무 많다.", row.Problem);

            row.Finished(Finished("Succeeded"));
            Assert.Equal((WorkflowVisual.Succeeded, false, false), (row.Visual, row.HasProblem, row.IsProblemError));
        });

        [Fact]
        public Task Runs_of_different_ports_are_counted_and_fail_separately() => WithRowAsync("EQ_STATUS", row =>
        {
            row.Started(Event(RunEventKind.RunStarted, 5, "port=01"));
            Assert.Equal("실행 중 #5 (port=01)", row.Badge);
            row.Started(Event(RunEventKind.RunStarted, 6, "port=02"));
            row.Queued(Event(RunEventKind.Notice, 7, "port=02", "예약"));
            row.Queued(Event(RunEventKind.Notice, 8, "port=02", "예약"));
            Assert.Equal("실행 중 2개 · 예약 1", row.Badge);

            row.NodeFailed(Event(RunEventKind.NodeFinished, 5, "port=01", "실패", "없다.", "a"));
            row.Finished(Event(RunEventKind.RunFinished, 5, "port=01", "Faulted", "Node failed"));
            Assert.Equal((WorkflowVisual.Running, "실행 중 #6 (port=02) · 예약 1", "실패(port=01): a: 없다."), (row.Visual, row.Badge, row.Problem));
            row.Finished(Event(RunEventKind.RunFinished, 6, "port=02", "Succeeded"));
            Assert.Equal((WorkflowVisual.Succeeded, string.Empty, true), (row.Visual, row.Badge, row.IsProblemError));

            row.Finished(Event(RunEventKind.RunFinished, 9, "port=01", "Succeeded"));
            Assert.False(row.HasProblem);
        });

        [Theory]
        [InlineData("", true)]
        [InlineData("  ", true)]
        [InlineData("레시피", true)]
        [InlineData("응답 eq_status", true)] // 낱말마다 다른 곳에 있어도 된다.
        [InlineData("응답 없는낱말", false)]
        [InlineData("LOT_START_REQ", true)] // 트리거
        [InlineData("qty", true)] // 함께 볼 조건
        [InlineData("MODE", true)] // 노드의 항목
        [InlineData("ALARM_CODE", true)] // 값에 넣은 태그
        [InlineData("hello", false)] // 태그가 없는 기록 글
        [InlineData("w", true)] // 파일 이름
        public Task Workflows_are_found_by_name_trigger_and_the_tags_they_use(string text, bool found) => WithRowAsync("EQ_STATUS", model =>
        {
            model.Name = "응답: 레시피 확인";
            model.Trigger = new TriggerSpec { Kind = TriggerKind.Write, Tag = "LOT_START_REQ", Item = "REQ", Op = "eq", Value = "1", Also = "LOT_START_REQ.QTY > 0" };
            foreach (var message in new[] { "hello", "알람 {EQ_STATUS.ALARM_CODE}" })
            {
                var log = model.AddNode(EmulatorNodeTypes.Find("log")!, 0, 0);
                log.SetText(log.Type!.Properties.Single(p => p.Name == "message"), message);
            }
        }, row => Assert.Equal(found, row.Matches(text)));

        [Fact]
        public Task Canceled_run_is_not_a_failure() => WithRowAsync("EQ_STATUS", row =>
        {
            row.Finished(Finished("Canceled", "정지했다."));
            Assert.Equal((WorkflowVisual.Idle, false), (row.Visual, row.HasProblem));
            Assert.EndsWith("08:37:45 취소", row.Subtitle);
        });

        [Fact]
        public Task Warning_is_not_an_error_and_stays_in_the_tooltip_of_a_failure() => WithRowAsync("EQ_STATS", row =>
        {
            Assert.StartsWith("경고: ", row.Problem);
            Assert.Equal((WorkflowVisual.Warning, true, false), (row.Visual, row.HasProblem, row.IsProblemError));
            var warning = row.Problem;
            row.Finished(Finished("Faulted", "없다."));
            Assert.Equal(("실패: 없다.", "실패: 없다.\n\n" + warning, true), (row.Problem, row.ProblemDetail, row.IsProblemError));
            row.Finished(Finished("Succeeded"));
            Assert.Equal((warning, false), (row.Problem, row.IsProblemError));
        });
    }
}
