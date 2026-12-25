using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaFramework.Workflow.Runtime;
using Xunit;
using NexaOps.Common.Workflows;

namespace NexaEmulator.Tests
{
    /// <summary>여러 태그를 묶은 조건: 값 확인·값 기다리기 노드와 쓰기 트리거의 "함께 볼 조건"(모두·하나라도).</summary>
    public class ConditionListTests
    {
        [Fact]
        public void Conditions_are_read_from_symbols_or_words_and_mistakes_explained()
        {
            var conditions = ConditionList.Parse("EQ_STATUS.MODE = 1; EQ_SIGNAL.READY ≠ 0\nPROCESS_DATA.COUNT ge {EQ_STATUS.ALARM_CODE+1};;  LOT_START_REQ.LOT_ID == LOT-NG");
            Assert.Equal(new[] { "EQ_STATUS.MODE = 1", "EQ_SIGNAL.READY ≠ 0", "PROCESS_DATA.COUNT ≥ {EQ_STATUS.ALARM_CODE+1}", "LOT_START_REQ.LOT_ID = LOT-NG" },
                conditions.Select(c => c.ToString()));
            Assert.Equal("EQ_SIGNAL", conditions[1].Tag);
            Assert.Equal("READY", conditions[1].Item);
            Assert.Null(ConditionList.Parse("EQ01_ALARM <> 0").Single().Item);
            Assert.Equal(string.Empty, ConditionList.Parse("EQ_STATUS.MODE eq").Single().Value);
            Assert.Empty(ConditionList.Parse("  ;\n "));

            Assert.Contains("2번째 'MODE'", Assert.Throws<FormatException>(() => ConditionList.Parse("A.B = 1; MODE")).Message);
            Assert.Contains("태그 이름이 없다", Assert.Throws<FormatException>(() => ConditionList.Parse(".MODE = 1")).Message);

            Assert.Equal(ConditionList.All, ConditionList.NormalizeMatch(null));
            Assert.Equal(ConditionList.Any, ConditionList.NormalizeMatch(" OR "));
            Assert.Equal(ConditionList.Any, ConditionList.NormalizeMatch("하나라도"));
            Assert.Throws<FormatException>(() => ConditionList.NormalizeMatch("both"));
            Assert.Equal("ne", Condition.Normalize("≠"));
        }

        [Fact]
        public async Task Check_node_joins_conditions_with_all_or_any()
        {
            var catalog = Catalog();
            await using var device = new PlcDevice("EQ01_PLC", System.Net.IPAddress.Loopback, 0, catalog);
            await device.StartAsync();
            device.WriteItem("EQ_STATUS", "MODE", "1");
            device.WriteItem("EQ_SIGNAL", "READY", "1");

            async Task<RunEvent> Check(string also, string match)
            {
                var model = new WorkflowModel("check", "확인");
                Add(model, "plc.check", ("tag", "EQ01_STATUS"), ("item", "MODE"), ("op", "eq"), ("value", "1"), ("also", also), ("match", match));
                Assert.Empty(model.CheckTags(catalog));
                return (await RunOnce(device, model)).Single(e => e.Kind == RunEventKind.NodeFinished);
            }

            var all = await Check("EQ_SIGNAL.READY = 1; EQ_STATUS.ALARM_CODE ≠ 0", "all");
            Assert.Equal("false", all.Status);
            Assert.Equal("EQ01_STATUS.MODE = 1 (= 1 → 참) 그리고 EQ_SIGNAL.READY = 1 (= 1 → 참) 그리고 EQ_STATUS.ALARM_CODE = 0 (≠ 0 → 거짓) → 모두 거짓", all.Message);

            var any = await Check("EQ_SIGNAL.READY = 1; EQ_STATUS.ALARM_CODE ≠ 0", "any");
            Assert.Equal("true", any.Status);
            Assert.EndsWith("→ 하나라도 참", any.Message);
            Assert.Contains(" 또는 ", any.Message);

            // 다른 태그와 비교: 값에 {태그.항목}
            Assert.Equal("true", (await Check("EQ_SIGNAL.READY = {EQ_STATUS.MODE}", "")).Status);
        }

        [Fact]
        public async Task Wait_node_waits_until_the_conditions_hold_at_the_same_time()
        {
            var catalog = Catalog();
            await using var device = new PlcDevice("EQ01_PLC", System.Net.IPAddress.Loopback, 0, catalog);
            await device.StartAsync();
            var model = new WorkflowModel("wait", "기다리기");
            // 시간 제한은 넉넉히 둔다. 조건이 맞으면 바로 끝나 시험이 길어지지 않고, CI 기계가 몇 초 멈춰도 "아직 기다린다"를 시간 초과로 잘못 보지 않는다.
            Add(model, "plc.wait", ("tag", "EQ_STATUS"), ("item", "MODE"), ("op", "eq"), ("value", "1"), ("timeoutMs", "30000"),
                ("also", "EQ_SIGNAL.READY = 1"), ("match", "all"));
            Assert.Equal("EQ_STATUS.MODE = 1 그리고 EQ_SIGNAL.READY = 1 (30000ms)", model.Nodes.Single().Summary());
            Assert.False(model.Nodes.Single().Properties.ContainsKey("match")); // 기본(all)은 적지 않는다

            var run = RunOnce(device, model);
            await Task.Delay(150);
            device.WriteItem("EQ_SIGNAL", "READY", "1");
            await Task.Delay(150);
            StillWaiting(run, "MODE가 아직 0이다");
            device.WriteItem("EQ_SIGNAL", "READY", "0");
            device.WriteItem("EQ_STATUS", "MODE", "1");
            await Task.Delay(150);
            StillWaiting(run, "READY가 다시 0이 됐다: 두 조건이 같은 순간에 맞아야 한다");
            device.WriteItem("EQ_SIGNAL", "READY", "1");

            var done = (await run).Single(e => e.Kind == RunEventKind.NodeFinished);
            Assert.Equal("matched", done.Status);
            Assert.Equal("EQ_STATUS.MODE = 1 (= 1 → 참) 그리고 EQ_SIGNAL.READY = 1 (= 1 → 참) → 모두 참", done.Message);

            var late = new WorkflowModel("late", "늦음");
            Add(late, "plc.wait", ("tag", "EQ_STATUS"), ("item", "MODE"), ("op", "eq"), ("value", "5"), ("timeoutMs", "100"), ("also", "EQ_SIGNAL.READY = 0"));
            var timeout = (await RunOnce(device, late)).Single(e => e.Kind == RunEventKind.NodeFinished);
            Assert.Equal("timeout", timeout.Status);
            Assert.StartsWith("조건(모두)을 100ms 동안 기다렸지만 오지 않았다. 지금: EQ_STATUS.MODE = 1 (= 5 → 거짓)", timeout.Message);
        }

        [Fact]
        public async Task Write_trigger_runs_when_the_joined_condition_turns_true_by_any_of_its_tags()
        {
            var catalog = Catalog();
            await using var device = new PlcDevice("EQ01_PLC", System.Net.IPAddress.Loopback, 0, catalog);
            await device.StartAsync();
            var folder = NewFolder();
            try
            {
                var model = new WorkflowModel("joined", "묶은 트리거")
                {
                    Trigger = new TriggerSpec
                    {
                        Kind = TriggerKind.Write, Tag = "EQ_STATUS", Item = "ALARM_CODE", Op = "ne", Value = "0", AnySource = true,
                        Also = "EQ_STATUS.RUN = 1; EQ_SIGNAL.BUSY = 1", Match = "all",
                    },
                };
                Add(model, "log", ("message", "알람 {EQ_STATUS.ALARM_CODE}"));
                Assert.Null(model.Trigger.Problem());
                Assert.Equal("EQ_STATUS.ALARM_CODE ≠ 0 그리고 EQ_STATUS.RUN = 1 그리고 EQ_SIGNAL.BUSY = 1 (모든 쓰기)", model.Trigger.Describe());
                model.Save(Path.Combine(folder, "joined.workflow"));

                using var engine = new WorkflowEngine(device, folder);
                var events = new List<RunEvent>();
                engine.Progress += (s, e) => { lock (events) events.Add(e); };
                engine.Reload();
                Assert.Empty(engine.Workflows.Single().Warnings);
                Assert.Equal(model.Trigger.Describe(), engine.Workflows.Single().Trigger.Describe());
                engine.Start();

                int Runs()
                {
                    lock (events) return events.Count(e => e.Kind == RunEventKind.RunFinished);
                }

                device.WriteItem("EQ_STATUS", "ALARM_CODE", "12");
                device.WriteItem("EQ_STATUS", "RUN", "1");
                await Task.Delay(150);
                Assert.Equal(0, Runs()); // BUSY가 아직 0

                device.WriteItem("EQ_SIGNAL", "BUSY", "1"); // 마지막 조건이 다른 블록에서 참이 된다
                await TestSupport.EventuallyAsync(() => Runs() == 1, "묶은 조건이 참이 되면 한 번 실행한다");
                lock (events) Assert.Contains(events, e => e.Kind == RunEventKind.NodeFinished && e.Message == "알람 12");

                device.WriteItem("EQ_STATUS", "ALARM_CODE", "13"); // 이미 참: 다시 실행하지 않는다
                await Task.Delay(150);
                Assert.Equal(1, Runs());

                device.WriteItem("EQ_SIGNAL", "BUSY", "0");
                device.WriteItem("EQ_SIGNAL", "BUSY", "1"); // 거짓 → 참
                await TestSupport.EventuallyAsync(() => Runs() == 2, "거짓에서 다시 참이 되면 또 실행한다");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void Joined_conditions_round_trip_and_bad_ones_are_warned()
        {
            var catalog = Catalog();
            var model = new WorkflowModel("joined", "묶은 조건")
            {
                Trigger = new TriggerSpec { Kind = TriggerKind.Write, Tag = "EQ_STATUS", Item = "MODE", Value = "1", Also = "EQ_SIGNAL.READY = 1", Match = "any" },
            };
            var node = Add(model, "plc.check", ("tag", "EQ_STATUS"), ("item", "MODE"), ("value", "1"), ("also", "EQ_SIGNAL.READY = 1"), ("match", "any"));
            Assert.Equal("any", node.GetText("match"));
            Assert.Equal("EQ_STATUS.MODE = 1 또는 EQ_SIGNAL.READY = 1 ?", node.Summary());

            var folder = NewFolder();
            try
            {
                var path = Path.Combine(folder, "joined.workflow");
                model.Save(path);
                var text = File.ReadAllText(path);
                Assert.Contains("\"also\": \"EQ_SIGNAL.READY = 1\"", text);
                var loaded = WorkflowModel.Load(path);
                Assert.Equal("EQ_SIGNAL.READY = 1", loaded.Trigger.Also);
                Assert.Equal("any", loaded.Trigger.Match);
                Assert.Equal("any", loaded.Nodes.Single().GetText("match"));

                // 함께 볼 조건이 없는 트리거는 전처럼 적는다.
                var plain = new TriggerSpec { Kind = TriggerKind.Write, Tag = "EQ_STATUS", Item = "MODE", Value = "1" }.ToExtensions(null)[TriggerSpec.ExtensionKey].GetProperty("trigger");
                Assert.False(plain.TryGetProperty("also", out _));
                Assert.False(plain.TryGetProperty("match", out _));
            }
            finally
            {
                Directory.Delete(folder, true);
            }

            model.Trigger = new TriggerSpec { Kind = TriggerKind.Write, Tag = "EQ_STATUS", Item = "MODE", Value = "1", Also = "EQ_SIGNAL.READY" };
            Assert.Contains("1번째 'EQ_SIGNAL.READY'", model.Trigger.Problem());
            model.Trigger.Also = "NO_SUCH.X = 1";
            model.Trigger.Match = "both";
            Assert.Contains("both", model.Trigger.Problem());
            node.SetText(EmulatorNodeTypes.Find("plc.check")!.Properties.Single(p => p.Name == "also"), "EQ_STATUS = 1; EQ_SIGNAL.NOPE = 1; EQ_SIGNAL.READY = {NO_SUCH.A}");
            var problems = model.CheckTags(catalog);
            Assert.Contains(problems, p => p.StartsWith("트리거 함께 볼 조건: ") && p.Contains("'NO_SUCH'"));
            Assert.Contains(problems, p => p.StartsWith("트리거 함께 볼 조건: ") && p.Contains("both"));
            Assert.Contains(problems, p => p.StartsWith("노드 " + node.Id + " 함께 볼 조건: ") && p.Contains("항목이 4개라"));
            Assert.Contains(problems, p => p.StartsWith("노드 " + node.Id + " 함께 볼 조건: ") && p.Contains("'NOPE'"));
            Assert.Contains(problems, p => p.StartsWith("노드 " + node.Id + " 함께 볼 조건 EQ_SIGNAL.READY 값: ") && p.Contains("NO_SUCH"));
        }

        private static TagCatalog Catalog() =>
            TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");

        private static NodeModel Add(WorkflowModel model, string type, params (string Name, string Value)[] properties)
        {
            var info = EmulatorNodeTypes.Find(type)!;
            var node = model.AddNode(info, 0, 0);
            foreach (var (name, value) in properties) node.SetText(info.Properties.Single(p => p.Name == name), value);
            return node;
        }

        /// <summary>워크플로우 하나를 임시 폴더에 저장하고 엔진으로 한 번 돌린다(트리거는 켜지 않는다).</summary>
        /// <summary>실행이 아직 기다리는지 본다. 벌써 끝났으면 어떻게 끝났는지(시간 초과인지, 잘못 맞았는지) 적는다.</summary>
        private static void StillWaiting(Task<List<RunEvent>> run, string why)
        {
            if (!run.IsCompleted) return;
            var how = run.Status == TaskStatus.RanToCompletion
                ? string.Join(" / ", run.Result.Where(e => e.Kind == RunEventKind.NodeFinished).Select(e => e.Status + ": " + e.Message))
                : run.Exception?.GetBaseException().Message;
            Assert.True(false, why + " (벌써 끝났다: " + how + ")");
        }

        private static async Task<List<RunEvent>> RunOnce(PlcDevice device, WorkflowModel model)
        {
            var folder = NewFolder();
            try
            {
                model.Save(Path.Combine(folder, model.Id + ".workflow"));
                using var engine = new WorkflowEngine(device, folder);
                var events = new List<RunEvent>();
                engine.Progress += (s, e) => { lock (events) events.Add(e); };
                engine.Reload();
                var summary = await engine.RunAsync(engine.Workflows.Single(), "시험");
                Assert.True(summary != null && summary.Status == WorkflowRunStatus.Succeeded, summary?.Fault);
                lock (events) return events.ToList();
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static string NewFolder()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-cond-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }
    }
}
