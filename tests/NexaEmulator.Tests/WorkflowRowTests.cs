using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>왼쪽 워크플로우 카드에 보이는 문제 글.</summary>
    public class WorkflowRowTests
    {
        private static async Task WithRowAsync(string tag, Action<WorkflowRow> test)
        {
            await using var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, null));
            var folder = Path.Combine(Path.GetTempPath(), "nexa-row-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var model = new WorkflowModel("w", "w");
                var node = model.AddNode(EmulatorNodeTypes.Find("plc.write")!, 0, 0);
                foreach (var (name, value) in new[] { ("tag", tag), ("item", "MODE"), ("value", "1") }) node.SetText(node.Type!.Properties.Single(p => p.Name == name), value);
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

        private static RunEvent Finished(string status, string message = "") =>
            new RunEvent(1, "EQ01_PLC", "w", "w", RunEventKind.RunFinished, null, status, message, new DateTimeOffset(2026, 12, 22, 8, 37, 45, TimeSpan.Zero));

        [Fact]
        public Task Failure_shows_why_until_the_next_success() => WithRowAsync("EQ_STATUS", row =>
        {
            Assert.False(row.HasProblem);
            row.NodeFailed("write1", "태그(블록) 'X'가 없다.");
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
