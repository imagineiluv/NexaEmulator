using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaFramework.Workflow.Runtime;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>워크플로우 변수·무작위·확률 갈림·호출·반복. 무작위 수를 바꾸는 시험이 있어 한 클래스에서 차례로 돈다.</summary>
    public class WorkflowFlowTests
    {
        private static TagCatalog Catalog() =>
            TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");

        private static NodeModel Add(WorkflowModel model, string type, params (string Name, string Value)[] values)
        {
            var node = model.AddNode(EmulatorNodeTypes.Find(type)!, 0, 0);
            foreach (var (name, value) in values) node.SetText(node.Type!.Properties.Single(p => p.Name == name), value);
            return node;
        }

        private static void Link(WorkflowModel model, NodeModel from, string port, NodeModel to) =>
            model.Edges.Add(new EdgeModel(model.NewEdgeId(), from.Id, port, to.Id));

        private static WorkflowModel Manual(string id) => new WorkflowModel(id, id) { Trigger = new TriggerSpec { Kind = TriggerKind.Manual } };

        /// <summary>장치·엔진을 띄우고 워크플로우들을 넣은 뒤 <paramref name="run"/>을 돌린다. 진행 기록을 돌려준다.</summary>
        private static async Task<(RunSummary? Summary, List<RunEvent> Events, PlcDevice Device)> RunAsync(string run, Action<PlcDevice>? prepare, params WorkflowModel[] models) =>
            await RunAsync(run, WorkflowEngine.DefaultMaxRunSteps, prepare, models);

        private static async Task<(RunSummary? Summary, List<RunEvent> Events, PlcDevice Device)> RunAsync(string run, int maxSteps, Action<PlcDevice>? prepare, params WorkflowModel[] models)
        {
            var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, Catalog());
            await device.StartAsync();
            var folder = Path.Combine(Path.GetTempPath(), "nexa-flow-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                foreach (var model in models) model.Save(Path.Combine(folder, model.Id + ".workflow"));
                using var engine = new WorkflowEngine(device, folder) { MaxRunSteps = maxSteps };
                var events = new List<RunEvent>();
                engine.Progress += (s, e) => { lock (events) events.Add(e); };
                engine.Reload();
                prepare?.Invoke(device);
                var summary = await engine.RunAsync(engine.Workflows.Single(w => w.Id == run), "시험");
                lock (events) return (summary, events.ToList(), device);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static RunEvent Finished(IEnumerable<RunEvent> events, string workflowId, string nodeId) =>
            events.Single(e => e.Kind == RunEventKind.NodeFinished && e.WorkflowId == workflowId && e.NodeId == nodeId);

        [Fact]
        public async Task Variables_are_set_drawn_checked_and_used_in_values()
        {
            var main = Manual("main");
            var count = Add(main, "var.set", ("name", "count"), ("value", "{EQ01_LOT_START_REQ.QTY+1}"));
            var draw = Add(main, "var.random", ("name", "$r"), ("min", "5"), ("max", "5"));
            var label = Add(main, "var.set", ("name", "label"), ("value", "LOT-{$count}-{$r}"));
            var write = Add(main, "plc.write", ("tag", "EQ01_LOT_START_REPLY"), ("item", "RESULT"), ("value", "{$count+1}"));
            var check = Add(main, "var.check", ("name", "count"), ("op", "ge"), ("value", "{$r+20}"));
            var log = Add(main, "log", ("message", "{$label}, 응답 {EQ01_LOT_START_REPLY.RESULT}"));
            var missing = Add(main, "log", ("message", "{$nope}"));
            Link(main, count, "out", draw);
            Link(main, draw, "out", label);
            Link(main, label, "out", write);
            Link(main, write, "out", check);
            Link(main, check, "true", log);
            Link(main, log, "out", missing);
            Assert.Empty(main.CheckTags(Catalog()));
            Assert.Equal("$count = {EQ01_LOT_START_REQ.QTY+1}", count.Summary());
            Assert.Equal("$r = 5~5", draw.Summary());
            Assert.Equal("$count ≥ {$r+20} ?", check.Summary());

            var (summary, events, device) = await RunAsync("main", d => d.WriteBlock(d.RequireBlock("EQ01_LOT_START_REQ"), "1,LOT-0001,24"), main);
            await using (device)
            {
                Assert.Equal(WorkflowRunStatus.Faulted, summary!.Status);
                Assert.Equal("26", device.ReadItem("EQ01_LOT_START_REPLY", "RESULT"));
                Assert.Equal("$count = 25 ({EQ01_LOT_START_REQ.QTY+1})", Finished(events, "main", count.Id).Message);
                Assert.Equal("$r = 5 (5~5)", Finished(events, "main", draw.Id).Message);
                Assert.Equal("$label = LOT-25-5 (LOT-{$count}-{$r})", Finished(events, "main", label.Id).Message);
                Assert.Equal("true", Finished(events, "main", check.Id).Status);
                Assert.Equal("$count = 25 (≥ 25 → 참)", Finished(events, "main", check.Id).Message);
                Assert.Equal("LOT-25-5, 응답 26", Finished(events, "main", log.Id).Message);
                Assert.Equal("변수 $nope가 없다. var.set·var.random으로 먼저 정한다.", Finished(events, "main", missing.Id).Message);
            }
        }

        [Fact]
        public async Task Repeat_and_call_run_other_workflows_with_shared_variables()
        {
            var step = Manual("step");
            var reply = Add(step, "plc.write", ("tag", "EQ01_LOT_START_REPLY"), ("item", "RESULT"), ("value", "{$index}"));
            var add = Add(step, "var.set", ("name", "acc"), ("value", "{$acc+1}"));
            Link(step, reply, "out", add);

            var main = Manual("main");
            var zero = Add(main, "var.set", ("name", "acc"), ("value", "0"));
            var repeat = Add(main, "flow.repeat", ("workflow", "step"), ("count", "3"));
            var call = Add(main, "flow.call", ("workflow", "STEP"));
            var check = Add(main, "var.check", ("name", "acc"), ("op", "eq"), ("value", "4"));
            var until = Add(main, "flow.repeat", ("workflow", "step"), ("count", "0"), ("while", "$i <= 2"), ("index", "i"));
            Link(main, zero, "out", repeat);
            Link(main, repeat, "done", call);
            Link(main, call, "out", check);
            Link(main, check, "true", until);
            Assert.Equal("→ step ×3", repeat.Summary());
            Assert.Equal("→ step $i <= 2 동안", until.Summary());
            Assert.Equal("→ STEP", call.Summary());

            var (summary, events, device) = await RunAsync("main", null, main, step);
            await using (device)
            {
                Assert.Equal(WorkflowRunStatus.Succeeded, summary!.Status);
                Assert.Equal("done", Finished(events, "main", repeat.Id).Status);
                Assert.Equal("step 3번 돌았다(횟수를 다 돌았다).", Finished(events, "main", repeat.Id).Message);
                Assert.Equal("out", Finished(events, "main", call.Id).Status);
                Assert.Matches(@"^STEP #\d+: Succeeded$", Finished(events, "main", call.Id).Message);
                Assert.Equal("true", Finished(events, "main", check.Id).Status);
                var whileEnd = Finished(events, "main", until.Id);
                Assert.Equal("done", whileEnd.Status);
                Assert.Equal("step 2번 돌았다(조건이 거짓이 됐다: $i = 3 (≤ 2 → 거짓)).", whileEnd.Message);

                // 부른 실행은 따로 번호를 받고 "호출"로 남는다. index는 차례대로였다(마지막 반복의 {$index}는 앞 반복이 남긴 3).
                var calls = events.Where(e => e.Kind == RunEventKind.RunStarted && e.WorkflowId == "step").ToList();
                Assert.Equal(6, calls.Count);
                Assert.All(calls, e => Assert.StartsWith("호출: main #", e.Message));
                Assert.Equal(6, calls.Select(e => e.RunId).Distinct().Count());
                Assert.Equal(new[] { "1", "2", "3", "3", "3", "3" },
                    events.Where(e => e.Kind == RunEventKind.NodeFinished && e.WorkflowId == "step" && e.NodeId == reply.Id).Select(e => e.Message.Split(' ')[2]).ToArray());
            }
        }

        [Fact]
        public async Task Failed_calls_take_the_failed_port_and_calls_stop_at_the_depth_limit()
        {
            var broken = Manual("broken");
            Add(broken, "log", ("message", "{$nope}"));
            var self = Manual("self");
            Add(self, "flow.call", ("workflow", "self"));
            Assert.Contains(self.CheckTags(Catalog()), p => p.Contains("자기 자신(self)을 부른다"));

            var main = Manual("main");
            var repeat = Add(main, "flow.repeat", ("workflow", "broken"), ("count", "5"));
            var callSelf = Add(main, "flow.call", ("workflow", "self"));
            var missing = Add(main, "flow.call", ("workflow", "nope"));
            Link(main, repeat, "failed", callSelf);
            Link(main, callSelf, "out", missing);

            var (summary, events, device) = await RunAsync("main", null, main, broken, self);
            await using (device)
            {
                Assert.Equal(WorkflowRunStatus.Faulted, summary!.Status);
                var failed = Finished(events, "main", repeat.Id);
                Assert.Equal("failed", failed.Status);
                Assert.Matches(@"^broken 1번째 #\d+: Faulted — .*\(앞의 0번은 성공\)$", failed.Message);

                // 자기 자신을 부르면 8단계에서 멈춘다. 가장 안쪽 호출이 실패하고, 바깥은 failed 포트로 나간다(이어진 곳이 없어 거기서 끝).
                Assert.Contains(events, e => e.Kind == RunEventKind.NodeFinished && e.WorkflowId == "self" && e.Status == "실패" && e.Message.StartsWith("호출이 8단계를 넘었다(self → self)"));
                Assert.Equal(8, events.Count(e => e.Kind == RunEventKind.RunStarted && e.WorkflowId == "self"));
                Assert.Equal("out", Finished(events, "main", callSelf.Id).Status);
                Assert.Equal("부를 워크플로우 'nope'가 없다(id나 이름).", Finished(events, "main", missing.Id).Message);
            }

            var lone = Manual("lone");
            var noWhile = Add(lone, "flow.repeat", ("workflow", "broken"), ("count", "0"));
            Assert.Contains(lone.CheckTags(Catalog()), p => p.Contains("횟수가 0이면 돌 때마다 볼 조건(while)을 적는다"));
            var (_, loneEvents, loneDevice) = await RunAsync("lone", null, lone, broken);
            await using (loneDevice)
                Assert.Equal("노드 " + noWhile.Id + ": 횟수가 0이면 돌 때마다 볼 조건(while)을 적는다.", Finished(loneEvents, "lone", noWhile.Id).Message);
        }

        /// <summary>반복이 겹치면 횟수가 곱해지므로 한 실행의 전체 단계로 막는다. 넘으면 failed 포트로 이어 가지 않는다.</summary>
        [Fact]
        public async Task Nested_repeats_stop_at_the_step_limit_of_the_whole_run()
        {
            var inner = Manual("inner");
            Add(inner, "log", ("message", "안"));
            var outer = Manual("outer");
            Add(outer, "flow.repeat", ("workflow", "inner"), ("count", "100000"));
            var main = Manual("main");
            var repeat = Add(main, "flow.repeat", ("workflow", "outer"), ("count", "100000"));
            var after = Add(main, "log", ("message", "이어 가면 안 된다"));
            Link(main, repeat, "failed", after);

            var (summary, events, device) = await RunAsync("main", 200, null, main, outer, inner);
            await using (device)
            {
                Assert.Equal(WorkflowRunStatus.Faulted, summary!.Status);
                Assert.Contains("노드를 200번 넘게 돌려 멈췄다", summary.Fault);
                Assert.Equal("실패", Finished(events, "main", repeat.Id).Status);
                Assert.DoesNotContain(events, e => e.WorkflowId == "main" && e.NodeId == after.Id);
                Assert.Equal(201, events.Count(e => e.Kind == RunEventKind.NodeStarted));
                Assert.Equal(events.Count(e => e.Kind == RunEventKind.RunStarted), events.Count(e => e.Kind == RunEventKind.RunFinished));
            }
        }

        [Fact]
        public async Task Sample_reference_flow_runs_every_new_node()
        {
            WorkflowRandom.Override = (min, max) => max; // 수량 24, 확률 갈림은 99 → no
            try
            {
                await using var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, Catalog());
                await device.StartAsync();
                using var engine = new WorkflowEngine(device, TestSupport.Sample("workflows", "EQ01_PLC"));
                var events = new List<RunEvent>();
                engine.Progress += (s, e) => { lock (events) events.Add(e); };
                engine.Reload();

                var summary = await engine.RunAsync(engine.Workflows.Single(w => w.Id == "reference-flow"), "시험");

                Assert.Equal(WorkflowRunStatus.Succeeded, summary!.Status);
                Assert.Equal("3", device.ReadItem("EQ01_PROCESS_DATA", "COUNT")); // 조건 반복은 차례를 i에 넣어, 앞 반복이 남긴 index 3을 쓴다
                lock (events)
                {
                    Assert.Equal(6, events.Count(e => e.Kind == RunEventKind.RunStarted && e.WorkflowId == "reference-flow-step"));
                    var logs = events.Where(e => e.Kind == RunEventKind.NodeFinished && e.WorkflowId == "reference-flow").Select(e => e.Message).ToList();
                    Assert.Contains("보통: LOT-24, 수량 24, 합계 6", logs);
                }
            }
            finally
            {
                WorkflowRandom.Override = null;
            }
        }

        [Fact]
        public async Task Chance_branches_by_the_drawn_number()
        {
            var draws = new Queue<int>(new[] { 29, 30, 7 });
            WorkflowRandom.Override = (min, max) => draws.Dequeue();
            try
            {
                var main = Manual("main");
                var first = Add(main, "flow.chance", ("percent", "30"));
                var second = Add(main, "flow.chance", ("percent", "30"));
                var number = Add(main, "var.random", ("name", "n"), ("min", "1"), ("max", "6"));
                Link(main, first, "yes", second);
                Link(main, second, "no", number);
                Assert.Equal("30%", first.Summary());

                var (summary, events, device) = await RunAsync("main", null, main);
                await using (device)
                {
                    Assert.Equal(WorkflowRunStatus.Succeeded, summary!.Status);
                    Assert.Equal(("yes", "뽑은 수 29 < 30% → yes"), (Finished(events, "main", first.Id).Status, Finished(events, "main", first.Id).Message));
                    Assert.Equal(("no", "뽑은 수 30 ≥ 30% → no"), (Finished(events, "main", second.Id).Status, Finished(events, "main", second.Id).Message));
                    Assert.Equal("$n = 7 (1~6)", Finished(events, "main", number.Id).Message);
                }
            }
            finally
            {
                WorkflowRandom.Override = null;
            }

            for (var i = 0; i < 200; i++) Assert.InRange(WorkflowRandom.Next(1, 6), 1, 6);
            Assert.InRange(WorkflowRandom.Next(0, int.MaxValue), 0, int.MaxValue);
            Assert.Equal(4, WorkflowRandom.Next(4, 4));
        }

        [Fact]
        public void Arguments_are_read_checked_and_only_tag_names_are_renamed()
        {
            Assert.Equal(new[] { "port=02", "lot={EQ_STATUS.MODE}; x" }, ArgumentList.Parse("$port = 02\nlot = \"{EQ_STATUS.MODE}; x\"").Select(a => a.Key + "=" + a.Value));
            Assert.Contains("변수 이름 '1x'이 틀렸다", Assert.Throws<FormatException>(() => ArgumentList.Parse("1x = 1")).Message);
            Assert.Equal("a = {NEW.X}; b = A.X", ArgumentList.Rewrite("a = {A.X}; b = A.X", (tag, item) => (tag == "A" ? "NEW" : tag, item)));

            var variables = new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" };
            Assert.Equal("a = 2, b = 1", ArgumentList.Apply(ArgumentList.Parse("a = {$b}; b = {$a}"), t => t == "{$b}" ? variables["b"] : variables["a"], variables));
            Assert.Equal("2 1", variables["a"] + " " + variables["b"]);

            var model = Manual("main");
            var call = Add(model, "flow.call", ("workflow", "step"), ("args", "a = 1; a = {EQ_STATUS.MOED}"));
            var repeat = Add(model, "flow.repeat", ("workflow", "step"), ("count", ""), ("items", "01,{NONE.X}"));
            Assert.Equal(new[]
            {
                "노드 call1 넘길 값: 변수 $a를 두 번 정한다. 뒤의 값만 남는다.",
                "노드 call1 넘길 값 a: {EQ_STATUS.MOED}의 블록 EQ_STATUS에 항목 'MOED'가 없다. 혹시 MODE?",
                "노드 repeat1 돌 값: {NONE.X}의 태그(블록) 'NONE'가 없다.",
            }, model.CheckTags(TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, null)));
            Assert.Equal("→ step (a = 1, a = {EQ_STATUS.MOED})", call.Summary());
            Assert.Equal("→ step [01,{NONE.X}]", repeat.Summary());
            Assert.DoesNotContain(model.Compile().Errors, e => e.Contains("돌 값"));
            repeat.SetText(repeat.Type!.Properties.Single(p => p.Name == "items"), string.Empty);
            Assert.Contains(model.Compile().Errors, e => e.Contains("횟수나 돌 값을 적어야 한다. (repeat1)"));
        }

        [Fact]
        public async Task Call_passes_arguments_and_repeat_walks_the_items()
        {
            var step = Manual("step");
            Add(step, "log", ("message", "{$port}/{$lot}"));
            var main = Manual("main");
            var list = Add(main, "var.set", ("name", "ports"), ("value", "01, 02,,07"));
            var call = Add(main, "flow.call", ("workflow", "step"), ("args", "port = 99\nlot = \"A;{$ports}\""));
            var each = Add(main, "flow.repeat", ("workflow", "step"), ("count", "1"), ("items", "{$ports}"), ("index", "port"), ("args", "lot = L-{$port}"));
            var none = Add(main, "flow.repeat", ("workflow", "step"), ("items", ","), ("index", "port"));
            Link(main, list, "out", call);
            Link(main, call, "out", each);
            Link(main, each, "done", none);

            var (summary, events, device) = await RunAsync("main", null, main, step);
            await using (device)
            {
                Assert.True(summary!.Status == WorkflowRunStatus.Succeeded, summary.Fault);
                Assert.Equal(new[] { "99/A;01, 02,,07", "01/L-01", "02/L-02", "07/L-07" },
                    events.Where(e => e.Kind == RunEventKind.NodeFinished && e.WorkflowId == "step").Select(e => e.Message));
                Assert.StartsWith("step (port = 99, lot = A;01, 02,,07) #", Finished(events, "main", call.Id).Message);
                Assert.Equal("step 3번 돌았다(값을 다 돌았다).", Finished(events, "main", each.Id).Message);
                Assert.Equal("step 0번 돌았다(값을 다 돌았다).", Finished(events, "main", none.Id).Message);
            }
        }

        [Fact]
        public async Task Variable_names_are_checked_in_templates_conditions_and_nodes()
        {
            var catalog = Catalog();
            Assert.True(RunVariables.IsValidName("lot_수량2"));
            Assert.False(RunVariables.IsValidName("2lot"));
            Assert.False(RunVariables.IsValidName("a-b"));
            Assert.Empty(ValueTemplate.Check("값", "{$count+1} / {$한글}", catalog));
            Assert.Equal(new[]
            {
                "값: {$1x}의 변수 이름 '1x'이 틀렸다(글자·숫자·_, 숫자로 시작하지 않음).",
                "값: {$a.b}: 변수에는 항목이 없다.",
                "값: {$a+1%}: 변수에는 폭에 맞춰 돌리기(%)를 쓰지 않는다.",
            }, ValueTemplate.Check("값", "{$1x}{$a.b}{$a+1%}", catalog));
            Assert.Empty(ConditionList.Check("조건", "$i <= 3; EQ_STATUS.MODE = 1", null, catalog).Where(p => p.Contains("$")));
            Assert.Contains(ConditionList.Check("조건", "$1i = 3", null, catalog), p => p.Contains("변수 이름 '1i'"));

            var model = Manual("m");
            Add(model, "var.set", ("name", "bad name"));
            Add(model, "var.random", ("name", "n"), ("min", "9"), ("max", "1"));
            Add(model, "flow.chance", ("percent", "101"));
            Add(model, "flow.repeat", ("workflow", "x"), ("index", "9i"));
            var problems = model.CheckTags(catalog);
            Assert.Contains(problems, p => p.EndsWith("변수 이름 'bad name'이 틀렸다(글자·숫자·_, 숫자로 시작하지 않음)."));
            Assert.Contains(problems, p => p.EndsWith("최소 9가 최대 1보다 크다."));
            Assert.Contains(problems, p => p.EndsWith("확률 101는 0~100%다."));
            Assert.Contains(problems, p => p.EndsWith("차례 변수 이름 '9i'이 틀렸다."));

            var variables = RunVariables.Create();
            variables["Count"] = "7";
            var conditions = ConditionList.Parse("$count >= 7; $count < {$count+1}");
            await using var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, catalog);
            var (ok, text) = ConditionList.Evaluate(ConditionList.Expand(conditions, device, variables), null, device, variables);
            Assert.True(ok, text);
            Assert.Equal("$count = 7 (≥ 7 → 참) 그리고 $count = 7 (< 8 → 참)", text);
            Assert.Equal("7/8", ValueTemplate.Expand("{$COUNT}/{$count+1}", device, variables));
        }
    }
}
