using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NexaEmulator.Configuration;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaFramework.Workflow.Runtime;
using NexaOps.Common;
using NexaOps.Common.Workflows;
using Xunit;

namespace NexaEmulator.Tests
{
    public class WorkflowTests
    {
        private static string[] SampleWorkflows() =>
            Directory.GetFiles(TestSupport.Sample("workflows", "EQ01_PLC"), "*.workflow").OrderBy(p => p, StringComparer.Ordinal).ToArray();

        [Fact]
        public void Sample_workflows_compile_and_use_existing_tags()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
            Assert.Equal(6, SampleWorkflows().Length);
            foreach (var path in SampleWorkflows())
            {
                var model = WorkflowModel.Load(path);
                var (compiled, errors) = model.Compile();
                Assert.True(compiled != null, Path.GetFileName(path) + ": " + string.Join(" / ", errors));
                Assert.Empty(model.CheckTags(catalog));
            }
        }

        [Fact]
        public void Model_round_trips_through_the_workflow_codec()
        {
            var original = WorkflowModel.Load(TestSupport.Sample("workflows", "EQ01_PLC", "lot-start-reply.workflow"));
            Assert.Equal(TriggerKind.Write, original.Trigger.Kind);
            Assert.Equal("LOT_START_REQ", original.Trigger.Tag);
            Assert.Equal(7, original.Nodes.Count);
            Assert.Equal(8, original.Edges.Count);
            Assert.All(original.Nodes, n => Assert.True(n.X > 0, n.Id + ": 위치가 없는 파일은 자동 배치한다"));

            var path = Path.Combine(Path.GetTempPath(), "nexa-emu-" + Guid.NewGuid().ToString("N") + ".workflow");
            try
            {
                original.Nodes[0].X = 111;
                original.Nodes[0].Label = "수량 확인";
                original.Save(path);
                var copy = WorkflowModel.Load(path);

                Assert.Equal(original.Name, copy.Name);
                Assert.Equal(original.Trigger.Describe(), copy.Trigger.Describe());
                Assert.Equal(original.Nodes.Select(n => n.Id + ":" + n.TypeId + ":" + n.Summary()), copy.Nodes.Select(n => n.Id + ":" + n.TypeId + ":" + n.Summary()));
                Assert.Equal(original.Edges.Select(e => e.ToString()), copy.Edges.Select(e => e.ToString()));
                Assert.Equal(111, copy.Nodes[0].X);
                Assert.Equal("수량 확인", copy.Nodes[0].Label);
                Assert.Contains("수량 확인", File.ReadAllText(path)); // 한글을 \uXXXX로 바꾸지 않는다
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void New_model_built_in_code_compiles_and_rejects_bad_input()
        {
            var model = new WorkflowModel("w", "테스트");
            var write = model.AddNode(EmulatorNodeTypes.Find("plc.write")!, 0, 0);
            var wait = model.AddNode(EmulatorNodeTypes.Find("plc.wait")!, 200, 0);
            Assert.Equal("5000", wait.GetText("timeoutMs"));
            Assert.Equal("eq", wait.GetText("op"));
            write.SetText(write.Type!.Properties.Single(p => p.Name == "tag"), "EQ01_STATUS");
            write.SetText(write.Type!.Properties.Single(p => p.Name == "value"), "1");
            foreach (var (name, text) in new[] { ("tag", "EQ01_STATUS"), ("item", "MODE"), ("value", "1") })
                wait.SetText(wait.Type!.Properties.Single(p => p.Name == name), text);
            model.Edges.Add(new EdgeModel(model.NewEdgeId(), write.Id, "out", wait.Id));

            var (compiled, errors) = model.Compile();
            Assert.True(compiled != null, string.Join(" / ", errors));

            Assert.Throws<FormatException>(() => wait.SetText(wait.Type!.Properties.Single(p => p.Name == "timeoutMs"), "-1"));
            model.Edges.Add(new EdgeModel(model.NewEdgeId(), write.Id, "nope", wait.Id));
            Assert.Null(model.Compile().Workflow);

            model.RemoveNode(wait.Id);
            Assert.Empty(model.Edges);
        }

        [Theory]
        [InlineData("1", "eq", "1", true)]
        [InlineData("1.0", "eq", "1", true)]
        [InlineData("5", "gt", "0", true)]
        [InlineData("0", "gt", "0", false)]
        [InlineData("0x10", "eq", "16", true)]
        [InlineData("LOT1", "eq", "LOT1", true)]
        [InlineData("LOT1", "!=", "LOT2", true)]
        public void Condition_compares_numbers_and_text(string actual, string op, string expected, bool result)
        {
            Assert.Equal(result, Condition.Evaluate(actual, op, expected));
        }

        /// <summary>
        /// 흉내 클라이언트가 MC 프레임으로 LOT 시작을 요청하면, 샘플 워크플로우가 응답하고 클라이언트가 요청을 내리면 응답도 내린다.
        /// 시작 트리거(초기값)와 간격 트리거(ALIVE 토글)도 같이 돈다.
        /// </summary>
        [Fact]
        public async Task Sample_handshake_answers_client_over_mc_frames()
        {
            var settings = EmulatorSettings.Load(TestSupport.Sample("emulator.yaml"));
            settings.Devices[0].Port = 0;
            var events = new List<RunEvent>();
            await using var host = await EmulatorHost.StartAsync(settings, engine => engine.Progress += (s, e) => { lock (events) events.Add(e); });

            var runtime = Assert.Single(host.Devices);
            Assert.Null(runtime.Error);
            var device = runtime.Device!;
            Assert.Equal(6, runtime.Engine!.Workflows.Count(w => w.IsRunnable));

            // 시작 트리거: 초기값. 시작 워크플로우는 스레드 풀에서 돌아 장치 시작이 끝난 뒤에 쓸 수 있다.
            await TestSupport.EventuallyAsync(() => device.ReadItem("EQ_STATUS", "MODE") == "1" && device.ReadItem("EQ_SIGNAL", "READY") == "1" &&
                                                    device.ReadItem("PROCESS_DATA", "TEMPERATURE") == "255E-1",
                "시작 워크플로우가 MODE, READY, TEMPERATURE를 쓴다");

            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);

            // 간격 트리거: ALIVE가 1초마다 바뀐다(W1000 비트 0).
            var first = (await client.ReadWordsAsync(McTestClient.W, 0x1000, 1))[0] & 1;
            await TestSupport.EventuallyAsync(async () => (await client.ReadWordsAsync(McTestClient.W, 0x1000, 1))[0] & 1, v => v != first,
                "ALIVE 비트가 바뀐다", 3000);

            // 1) 정상 수량: RESULT=1, REPLY=1
            var request = new List<ushort> { 1 };
            request.AddRange(ItemCodec.Encode(ItemRepresentation.A, "LOT-0001", 10));
            request.Add(25);
            await client.WriteWordsAsync(McTestClient.D, 2000, request.ToArray());
            await TestSupport.EventuallyAsync(() => client.ReadWordsAsync(McTestClient.D, 2100, 2), r => r[0] == 1 && r[1] == 1, "REPLY=1, RESULT=1");

            // 클라이언트가 REQ를 내리면 응답도 0,0
            await client.WriteWordsAsync(McTestClient.D, 2000, 0);
            await TestSupport.EventuallyAsync(() => client.ReadWordsAsync(McTestClient.D, 2100, 2), r => r[0] == 0 && r[1] == 0, "REPLY=0, RESULT=0");

            // 2) 수량 0: RESULT=2
            await client.WriteWordsAsync(McTestClient.D, 2011, 0);
            await client.WriteWordsAsync(McTestClient.D, 2000, 1);
            await TestSupport.EventuallyAsync(() => client.ReadWordsAsync(McTestClient.D, 2100, 2), r => r[0] == 1 && r[1] == 2, "REPLY=1, RESULT=2");
            await client.WriteWordsAsync(McTestClient.D, 2000, 0);
            await TestSupport.EventuallyAsync(() => client.ReadWordsAsync(McTestClient.D, 2100, 2), r => r[0] == 0, "REPLY=0");

            await TestSupport.EventuallyAsync(() =>
            {
                lock (events)
                    return events.Count(e => e.WorkflowId == "lot-start-reply" && e.Kind == RunEventKind.RunFinished && e.Status == WorkflowRunStatus.Succeeded.ToString()) == 2;
            }, "LOT 워크플로우가 두 번 성공한다");

            List<RunEvent> lot;
            lock (events) lot = events.Where(e => e.WorkflowId == "lot-start-reply").ToList();
            Assert.Contains(lot, e => e.Kind == RunEventKind.NodeFinished && e.NodeId == "check1" && e.Status == "true");
            Assert.Contains(lot, e => e.Kind == RunEventKind.NodeFinished && e.NodeId == "check1" && e.Status == "false");
            Assert.Contains(lot, e => e.Kind == RunEventKind.NodeFinished && e.NodeId == "wait_req_off" && e.Status == "matched");
        }

        /// <summary>참고 워크플로우는 모든 노드 종류와 값 모양을 한 번씩 쓴다. 클라이언트가 없으면 값 기다리기는 timeout으로 나간다.</summary>
        [Fact]
        public async Task Reference_workflow_runs_every_node_kind()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
            await using var device = new PlcDevice("EQ01_PLC", System.Net.IPAddress.Loopback, 0, catalog);
            await device.StartAsync();
            using var engine = new WorkflowEngine(device, TestSupport.Sample("workflows", "EQ01_PLC"));
            var events = new List<RunEvent>();
            engine.Progress += (s, e) => { lock (events) events.Add(e); };
            engine.Reload(); // 시작하지 않으므로 다른 트리거는 돌지 않는다

            var entry = engine.Workflows.Single(w => w.Id == "reference");
            Assert.Empty(entry.Warnings);
            var summary = await engine.RunAsync(entry, "시험");

            Assert.NotNull(summary);
            Assert.True(summary!.Status == WorkflowRunStatus.Succeeded, summary.Fault);
            Assert.Equal("125E+1", device.ReadItem("EQ01_PROCESS_DATA", "TEMPERATURE"));
            Assert.Equal("1.5", device.ReadItem("EQ01_PROCESS_DATA", "PRESSURE"));
            Assert.Equal("70000", device.ReadItem("EQ01_PROCESS_DATA", "COUNT"));
            Assert.Equal("2", device.ReadItem("EQ01_STATUS", "MODE"));
            Assert.Equal("1", device.ReadItem("EQ01_STATUS", "RUN"));
            Assert.Equal("LOT-0001", device.ReadItem("EQ01_LOT_START_REQ", "LOT_ID"));
            Assert.Equal("0,0", device.ReadBlock(device.RequireBlock("EQ01_LOT_START_REPLY")));
            Assert.Equal("0", device.ReadItem("EQ01_SIGNAL", "BUSY"));
            Assert.Equal("0", device.ReadItem("EQ01_SIGNAL", "COMPLETE"));

            List<RunEvent> run;
            lock (events) run = events.Where(e => e.Kind == RunEventKind.NodeFinished).ToList();
            // 46개 중 지나지 않는 갈래 9개를 뺀 수
            var skipped = new[] { "small", "lot_diff", "got_req", "alarm", "and_ng", "or_ok", "all_no", "any_no", "both_came" };
            Assert.Equal(37, run.Count);
            string Port(string id) => run.Single(e => e.NodeId == id).Status!;
            Assert.Equal("true", Port("check_count"));
            Assert.Equal("true", Port("check_lot"));
            Assert.Equal("timeout", Port("wait_req"));
            Assert.Equal("false", Port("check_alarm"));
            // 여러 조건: 이어 붙인 또는, 함께 볼 조건(모두·하나라도), 함께 기다리기
            Assert.Equal("true", Port("and_run"));
            Assert.Equal("EQ_STATUS.MODE = 2 (= 2 → 참) 그리고 EQ_STATUS.RUN = 1 (= 1 → 참) → 모두 참", run.Single(e => e.NodeId == "and_run").Message);
            Assert.Equal("false", Port("or_alarm"));
            Assert.Equal("false", Port("or_busy"));
            Assert.Equal("true", Port("also_all"));
            Assert.Equal("EQ_STATUS.MODE = 2 (= 2 → 참) 그리고 EQ_STATUS.RUN = 1 (= 1 → 참) 그리고 EQ_SIGNAL.COMPLETE = 0 (= 0 → 참) 그리고 " +
                         "LOT_START_REPLY.REPLY = 0 (= 0 → 참) → 모두 참", run.Single(e => e.NodeId == "also_all").Message);
            Assert.Equal("true", Port("also_any"));
            Assert.Contains("PROCESS_DATA.COUNT = 70000 (≥ 70000 → 참)", run.Single(e => e.NodeId == "also_any").Message);
            Assert.Equal("timeout", Port("wait_both"));
            Assert.Contains("REPLY ← LOT_START_REQ.REQ (0)", run.Single(e => e.NodeId == "echo").Message);
            Assert.Equal("로트 ID가 맞다: LOT-0001. 값에 {태그.항목}을 넣으면 지금 값으로 바뀐다.", run.Single(e => e.NodeId == "lot_same").Message);
            Assert.Equal("참고 워크플로우가 끝났다. COUNT 70000, 하나 더하면 70001, 폭에 맞춰 돌리면 70001, 중괄호 글자는 { }.", run.Single(e => e.NodeId == "done").Message);
            Assert.Equal("한 번에 읽은 값: 모드 2, 로트 LOT-0001, 수량 0", run.Single(e => e.NodeId == "read_log").Message);
            Assert.DoesNotContain(run, e => skipped.Contains(e.NodeId));
        }

        /// <summary>값 복사, 빈 값 쓰기(글자 항목 지우기), 그리고 실행 전에 알려 주는 태그 경고.</summary>
        [Fact]
        public async Task Copy_and_empty_value_write_run_and_bad_targets_are_warned()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
            var model = new WorkflowModel("copy", "복사");
            NodeModel Add(string type, params (string Name, string Value)[] properties)
            {
                var info = EmulatorNodeTypes.Find(type)!;
                var node = model.AddNode(info, 0, 0);
                foreach (var (name, value) in properties) node.SetText(info.Properties.Single(p => p.Name == name), value);
                return node;
            }

            void Link(NodeModel from, NodeModel to) => model.Edges.Add(new EdgeModel(model.NewEdgeId(), from.Id, "out", to.Id));

            var lot = Add("plc.write", ("tag", "EQ01_LOT_START_REQ"), ("item", "LOT_ID"), ("value", "LOT-0007"));
            var qty = Add("plc.write", ("tag", "EQ01_LOT_START_REQ"), ("item", "QTY"), ("value", "42"));
            var copy = Add("plc.copy", ("fromTag", "EQ01_LOT_START_REQ"), ("fromItem", "QTY"), ("tag", "EQ01_STATUS"), ("item", "ALARM_CODE"));
            var clear = Add("plc.write", ("tag", "EQ01_LOT_START_REQ"), ("item", "LOT_ID"));
            Link(lot, qty);
            Link(qty, copy);
            Link(copy, clear);
            Assert.Empty(model.CheckTags(catalog));
            Assert.Equal("EQ01_STATUS.ALARM_CODE ← EQ01_LOT_START_REQ.QTY", copy.Summary());
            Assert.Equal("EQ01_LOT_START_REQ.LOT_ID ← (빈 값)", clear.Summary());

            await using var device = new PlcDevice("EQ01_PLC", System.Net.IPAddress.Loopback, 0, catalog);
            await device.StartAsync();
            var folder = Path.Combine(Path.GetTempPath(), "nexa-emu-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(folder);
                model.Save(Path.Combine(folder, "copy.workflow"));
                using var engine = new WorkflowEngine(device, folder);
                engine.Reload();
                var summary = await engine.RunAsync(engine.Workflows.Single(), "시험");
                Assert.True(summary != null && summary.Status == WorkflowRunStatus.Succeeded, summary?.Fault);
                Assert.Equal("42", device.ReadItem("EQ01_STATUS", "ALARM_CODE"));
                Assert.Equal(string.Empty, device.ReadItem("EQ01_LOT_START_REQ", "LOT_ID"));
            }
            finally
            {
                Directory.Delete(folder, true);
            }

            // 숫자 항목에 빈 값, 항목이 여럿인 블록에서 항목 비우기, 없는 읽을 블록
            var empty = Add("plc.write", ("tag", "EQ01_STATUS"), ("item", "MODE"));
            var check = Add("plc.check", ("tag", "EQ01_STATUS"), ("op", "eq"), ("value", "1"));
            var missing = Add("plc.copy", ("fromTag", "NO_SUCH_BLOCK"), ("tag", "EQ01_STATUS"), ("item", "MODE"));
            var problems = model.CheckTags(catalog);
            Assert.Equal(3, problems.Count);
            Assert.Contains(problems, p => p.StartsWith("노드 " + empty.Id + ":") && p.Contains("빈 값은 글자(A) 항목에만"));
            Assert.Contains(problems, p => p.StartsWith("노드 " + check.Id + ":") && p.Contains("항목을 적어야 한다"));
            Assert.Contains(problems, p => p.StartsWith("노드 " + missing.Id + "(읽을 쪽):") && p.Contains("NO_SUCH_BLOCK"));
            Assert.Throws<KeyNotFoundException>(() => PlcDevice.RequireItem(catalog.FindBlock("EQ01_STATUS")!, null));
        }

        [Fact]
        public async Task Trigger_ignores_emulator_writes_unless_any_source_and_skips_while_running()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
            await using var device = new PlcDevice("EQ01_PLC", System.Net.IPAddress.Loopback, 0, catalog);
            await device.StartAsync();
            var folder = Path.Combine(Path.GetTempPath(), "nexa-emu-" + Guid.NewGuid().ToString("N"));
            try
            {
                var model = new WorkflowModel("slow", "느린 응답")
                {
                    Trigger = new TriggerSpec { Kind = TriggerKind.Write, Tag = "EQ01_STATUS", Item = "MODE", Op = "eq", Value = "7" },
                };
                var delay = model.AddNode(EmulatorNodeTypes.Find("delay")!, 0, 0);
                delay.SetText(delay.Type!.Properties[0], "300");
                model.Save(Path.Combine(folder, "slow.workflow"));

                using var engine = new WorkflowEngine(device, folder);
                var events = new List<RunEvent>();
                engine.Progress += (s, e) => { lock (events) events.Add(e); };
                engine.Reload();
                engine.Start();

                device.WriteItem("EQ01_STATUS", "MODE", "7"); // 에뮬레이터 자신의 쓰기: 기본 트리거는 무시
                await Task.Delay(100);
                lock (events) Assert.Empty(events);

                using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
                await client.WriteWordsAsync(McTestClient.W, 0x1001, 0);
                await client.WriteWordsAsync(McTestClient.W, 0x1001, 7); // 거짓 → 참: 실행
                await client.WriteWordsAsync(McTestClient.W, 0x1001, 0);
                await client.WriteWordsAsync(McTestClient.W, 0x1001, 7); // 실행 중: 건너뜀
                await TestSupport.EventuallyAsync(() => { lock (events) return events.Any(e => e.Kind == RunEventKind.RunFinished); }, "실행이 끝난다");

                lock (events)
                {
                    Assert.Equal(1, events.Count(e => e.Kind == RunEventKind.RunStarted));
                    Assert.Contains(events, e => e.Kind == RunEventKind.Notice && e.Message.Contains("앞 실행"));
                }
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Queue_while_running_runs_once_more_after_the_current_run()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
            await using var device = new PlcDevice("EQ01_PLC", System.Net.IPAddress.Loopback, 0, catalog);
            await device.StartAsync();
            var folder = Path.Combine(Path.GetTempPath(), "nexa-emu-" + Guid.NewGuid().ToString("N"));
            try
            {
                var model = new WorkflowModel("slow", "느린 응답")
                {
                    Trigger = new TriggerSpec { Kind = TriggerKind.Write, Tag = "EQ01_STATUS", Item = "MODE", Op = "eq", Value = "7", QueueWhileRunning = true },
                };
                var delay = model.AddNode(EmulatorNodeTypes.Find("delay")!, 0, 0);
                delay.SetText(delay.Type!.Properties[0], "300");
                model.Save(Path.Combine(folder, "slow.workflow"));

                using var engine = new WorkflowEngine(device, folder);
                var events = new List<RunEvent>();
                engine.Progress += (s, e) => { lock (events) events.Add(e); };
                engine.Reload();
                Assert.True(engine.Workflows.Single().Trigger.QueuesWhileRunning); // 파일에서 다시 읽어도 켜져 있다
                engine.Start();

                using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
                await client.WriteWordsAsync(McTestClient.W, 0x1001, 0);
                await client.WriteWordsAsync(McTestClient.W, 0x1001, 7); // 실행
                await client.WriteWordsAsync(McTestClient.W, 0x1001, 0);
                await client.WriteWordsAsync(McTestClient.W, 0x1001, 7); // 실행 중: 기억한다
                await client.WriteWordsAsync(McTestClient.W, 0x1001, 0);
                await client.WriteWordsAsync(McTestClient.W, 0x1001, 7); // 실행 중: 하나로 합친다
                await TestSupport.EventuallyAsync(() => { lock (events) return events.Count(e => e.Kind == RunEventKind.RunFinished) == 2; }, "두 번 실행된다");
                await Task.Delay(400); // 세 번째 실행은 없다

                var entry = engine.Workflows.Single();
                Assert.False(entry.IsRunning);
                Assert.False(entry.HasPendingRun);
                lock (events)
                {
                    var runs = events.Where(e => e.Kind == RunEventKind.RunStarted || e.Kind == RunEventKind.RunFinished).ToList();
                    Assert.Equal(new[] { RunEventKind.RunStarted, RunEventKind.RunFinished, RunEventKind.RunStarted, RunEventKind.RunFinished }, runs.Select(e => e.Kind));
                    Assert.Contains("이어서 실행", runs[2].Message);
                    Assert.Contains(events, e => e.Kind == RunEventKind.Notice && e.Status == "예약" && e.Message.Contains("이어서 실행한다"));
                    Assert.Contains(events, e => e.Kind == RunEventKind.Notice && e.Message.Contains("하나로 합친다"));
                    Assert.DoesNotContain(events, e => e.Kind == RunEventKind.Notice && e.Status == "건너뜀");
                }
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Stopping_the_engine_drops_a_queued_run()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
            await using var device = new PlcDevice("EQ01_PLC", System.Net.IPAddress.Loopback, 0, catalog);
            await device.StartAsync();
            var folder = Path.Combine(Path.GetTempPath(), "nexa-emu-" + Guid.NewGuid().ToString("N"));
            try
            {
                var model = new WorkflowModel("manual", "수동") { Trigger = new TriggerSpec { Kind = TriggerKind.Manual, QueueWhileRunning = true } };
                var delay = model.AddNode(EmulatorNodeTypes.Find("delay")!, 0, 0);
                delay.SetText(delay.Type!.Properties[0], "5000");
                model.Save(Path.Combine(folder, "manual.workflow"));

                using var engine = new WorkflowEngine(device, folder);
                var events = new List<RunEvent>();
                engine.Progress += (s, e) => { lock (events) events.Add(e); };
                engine.Reload();
                engine.Start();
                var entry = engine.Workflows.Single();

                var first = engine.RunAsync(entry, "수동 실행");
                await TestSupport.EventuallyAsync(() => entry.IsRunning, "실행 중");
                Assert.Null(await engine.RunAsync(entry, "수동 실행"));
                Assert.True(entry.HasPendingRun);

                engine.Stop();
                var summary = await first;
                Assert.Equal(WorkflowRunStatus.Canceled, summary!.Status);
                await Task.Delay(300);
                Assert.False(entry.HasPendingRun);
                Assert.False(entry.IsRunning);
                lock (events) Assert.Equal(1, events.Count(e => e.Kind == RunEventKind.RunStarted));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Deleting_a_workflow_cancels_its_run_drops_the_queued_one_and_keeps_the_others()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
            await using var device = new PlcDevice("EQ01_PLC", System.Net.IPAddress.Loopback, 0, catalog);
            await device.StartAsync();
            var folder = Path.Combine(Path.GetTempPath(), "nexa-emu-" + Guid.NewGuid().ToString("N"));
            try
            {
                foreach (var id in new[] { "gone", "keep" })
                {
                    var model = new WorkflowModel(id, id) { Trigger = new TriggerSpec { Kind = TriggerKind.Manual, QueueWhileRunning = true } };
                    var delay = model.AddNode(EmulatorNodeTypes.Find("delay")!, 0, 0);
                    delay.SetText(delay.Type!.Properties[0], "5000");
                    model.Save(Path.Combine(folder, id + ".workflow"));
                }

                using var engine = new WorkflowEngine(device, folder);
                var events = new List<RunEvent>();
                engine.Progress += (s, e) => { lock (events) events.Add(e); };
                engine.Reload();
                engine.Start();
                var gone = engine.Workflows.Single(w => w.Id == "gone");

                var first = engine.RunAsync(gone, "수동 실행");
                await TestSupport.EventuallyAsync(() => gone.IsRunning, "실행 중");
                Assert.Null(await engine.RunAsync(gone, "수동 실행"));
                Assert.True(gone.HasPendingRun);

                // 저장하면 목록을 다시 읽는다. 앞 판(gone)으로 도는 실행도 지울 때 멈춰야 한다.
                engine.Reload();
                Assert.NotSame(gone, engine.Workflows.Single(w => w.Id == "gone"));

                var deleted = new List<string>();
                engine.Delete(Path.Combine(folder, ".", "gone.workflow"), path =>
                {
                    deleted.Add(path);
                    File.Delete(path);
                });

                var summary = await first;
                Assert.Equal(WorkflowRunStatus.Canceled, summary!.Status);
                Assert.Equal("워크플로우를 지웠다.", summary.Fault);
                Assert.Equal(new[] { Path.Combine(folder, "gone.workflow") }, deleted);
                Assert.False(File.Exists(deleted[0]));
                Assert.Equal(new[] { "keep" }, engine.Workflows.Select(w => w.Id).ToArray());
                Assert.True(gone.IsRemoved);
                Assert.Null(await engine.RunAsync(gone, "수동 실행"));

                await Task.Delay(300);
                Assert.False(gone.IsRunning);
                Assert.False(gone.HasPendingRun);
                lock (events) Assert.Equal(1, events.Count(e => e.Kind == RunEventKind.RunStarted));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Pausing_cancels_the_run_and_stops_automatic_triggers_until_resumed()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
            await using var device = new PlcDevice("EQ01_PLC", System.Net.IPAddress.Loopback, 0, catalog);
            await device.StartAsync();
            var folder = Path.Combine(Path.GetTempPath(), "nexa-emu-" + Guid.NewGuid().ToString("N"));
            try
            {
                var tick = new WorkflowModel("tick", "간격") { Trigger = new TriggerSpec { Kind = TriggerKind.Interval, IntervalMs = 60 } };
                tick.AddNode(EmulatorNodeTypes.Find("log")!, 0, 0).Properties["message"] = JsonValues.String("tick");
                tick.Save(Path.Combine(folder, "tick.workflow"));

                var slow = new WorkflowModel("slow", "느린 응답")
                {
                    Trigger = new TriggerSpec { Kind = TriggerKind.Write, Tag = "EQ01_STATUS", Item = "MODE", Op = "eq", Value = "7", AnySource = true, QueueWhileRunning = true },
                };
                var delay = slow.AddNode(EmulatorNodeTypes.Find("delay")!, 0, 0);
                delay.SetText(delay.Type!.Properties[0], "5000");
                var slowPath = Path.Combine(folder, "slow.workflow");
                slow.Save(slowPath);

                using var engine = new WorkflowEngine(device, folder);
                var events = new List<RunEvent>();
                engine.Progress += (s, e) => { lock (events) events.Add(e); };
                engine.Reload();
                engine.Start();
                int Started(string id) { lock (events) return events.Count(e => e.Kind == RunEventKind.RunStarted && e.WorkflowId == id); }

                // 쓰기 트리거로 돌고 있는 실행과 기억해 둔 다음 실행을 정지한다.
                device.WriteItem("EQ01_STATUS", "MODE", "7");
                var entry = engine.Workflows.Single(w => w.Id == "slow");
                await TestSupport.EventuallyAsync(() => entry.IsRunning, "실행 중");
                device.WriteItem("EQ01_STATUS", "MODE", "0");
                device.WriteItem("EQ01_STATUS", "MODE", "7");
                await TestSupport.EventuallyAsync(() => entry.HasPendingRun, "다음 실행을 기억한다");

                engine.Pause(Path.Combine(folder, ".", "slow.workflow"));
                Assert.True(entry.IsPaused);
                await TestSupport.EventuallyAsync(() => !entry.IsRunning, "실행이 멈춘다");
                await Task.Delay(200);
                Assert.Equal(1, Started("slow"));
                lock (events)
                {
                    Assert.Contains(events, e => e.Kind == RunEventKind.RunFinished && e.WorkflowId == "slow" && e.Message == "정지했다.");
                    Assert.Contains(events, e => e.Kind == RunEventKind.Notice && e.WorkflowId == "slow" && e.Status == "정지");
                }

                // 정지한 동안에는 트리거가 와도 돌지 않는다. 다시 읽어도 정지는 남는다.
                device.WriteItem("EQ01_STATUS", "MODE", "0");
                device.WriteItem("EQ01_STATUS", "MODE", "7");
                engine.Reload();
                entry = engine.Workflows.Single(w => w.Id == "slow");
                Assert.True(entry.IsPaused);
                device.WriteItem("EQ01_STATUS", "MODE", "0");
                device.WriteItem("EQ01_STATUS", "MODE", "7");
                await Task.Delay(200);
                Assert.Equal(1, Started("slow"));
                Assert.False(engine.Workflows.Single(w => w.Id == "tick").IsPaused); // 다른 워크플로우는 그대로

                // 간격 트리거도 정지하면 멈추고, 화면 실행은 된다.
                var tickPath = Path.Combine(folder, "tick.workflow");
                await TestSupport.EventuallyAsync(() => Started("tick") > 0, "간격 실행");
                engine.Pause(tickPath);
                await Task.Delay(150);
                var ticks = Started("tick");
                await Task.Delay(300);
                Assert.Equal(ticks, Started("tick"));
                var manual = await engine.RunAsync(engine.Workflows.Single(w => w.Id == "tick"), "수동 실행");
                Assert.Equal(WorkflowRunStatus.Succeeded, manual!.Status);
                Assert.Equal(ticks + 1, Started("tick"));

                // 재개하면 다시 돈다. 정지한 동안 온 트리거는 실행하지 않는다.
                engine.Resume(tickPath);
                engine.Resume(slowPath);
                Assert.False(entry.IsPaused);
                await TestSupport.EventuallyAsync(() => Started("tick") > ticks + 1, "간격 실행이 다시 돈다");
                await Task.Delay(100);
                Assert.Equal(1, Started("slow"));
                device.WriteItem("EQ01_STATUS", "MODE", "0");
                device.WriteItem("EQ01_STATUS", "MODE", "7");
                await TestSupport.EventuallyAsync(() => Started("slow") == 2, "쓰기 트리거가 다시 돈다");
                lock (events) Assert.Contains(events, e => e.Kind == RunEventKind.Notice && e.Status == "재개");
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Deleting_fails_without_changing_anything_when_the_file_cannot_be_removed()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
            await using var device = new PlcDevice("EQ01_PLC", System.Net.IPAddress.Loopback, 0, catalog);
            await device.StartAsync();
            var folder = Path.Combine(Path.GetTempPath(), "nexa-emu-" + Guid.NewGuid().ToString("N"));
            try
            {
                var model = new WorkflowModel("locked", "잠김") { Trigger = new TriggerSpec { Kind = TriggerKind.Manual } };
                model.AddNode(EmulatorNodeTypes.Find("log")!, 0, 0).Properties["message"] = JsonValues.String("x");
                var path = Path.Combine(folder, "locked.workflow");
                model.Save(path);

                using var engine = new WorkflowEngine(device, folder);
                engine.Reload();
                var entry = engine.Workflows.Single();

                Assert.Throws<IOException>(() => engine.Delete(path, _ => throw new IOException("다른 프로그램이 쓰고 있다")));

                Assert.True(File.Exists(path));
                Assert.Same(entry, engine.Workflows.Single());
                Assert.False(entry.IsRemoved);
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void Queue_option_is_saved_only_where_it_applies()
        {
            var write = new TriggerSpec { Kind = TriggerKind.Write, Tag = "T", Item = "I", Value = "1", QueueWhileRunning = true };
            var saved = write.ToExtensions(null)[TriggerSpec.ExtensionKey].GetProperty("trigger");
            Assert.Equal("queue", saved.GetProperty("whileRunning").GetString());
            Assert.True(TriggerSpec.FromExtensions(write.ToExtensions(null)).QueuesWhileRunning);
            Assert.EndsWith("실행 중이면 이어서)", write.Describe());

            var plain = new TriggerSpec { Kind = TriggerKind.Write, Tag = "T", Item = "I", Value = "1" };
            Assert.False(plain.ToExtensions(null)[TriggerSpec.ExtensionKey].GetProperty("trigger").TryGetProperty("whileRunning", out _));

            // 간격 트리거는 늘 건너뛴다.
            var interval = new TriggerSpec { Kind = TriggerKind.Interval, IntervalMs = 100, QueueWhileRunning = true };
            Assert.False(interval.QueuesWhileRunning);
            Assert.False(interval.ToExtensions(null)[TriggerSpec.ExtensionKey].GetProperty("trigger").TryGetProperty("whileRunning", out _));
        }

        [Fact]
        public void Layout_puts_columns_by_depth_and_centres_them()
        {
            // check → (true) ok, (false) ng → reply → (log 하나 더 갈래)
            //   열 0: check / 열 1: ok, ng / 열 2: reply / 열 3: done
            var model = new WorkflowModel("w", "배치");
            var check = model.AddNode(EmulatorNodeTypes.Find("plc.check")!, 0, 0);
            // false 쪽을 먼저 만들어, 줄 순서가 만든 순서가 아니라 포트 순서를 따르는지 본다.
            var ng = model.AddNode(EmulatorNodeTypes.Find("plc.write")!, 0, 0);
            var ok = model.AddNode(EmulatorNodeTypes.Find("plc.write")!, 0, 0);
            var reply = model.AddNode(EmulatorNodeTypes.Find("plc.write")!, 0, 0);
            var done = model.AddNode(EmulatorNodeTypes.Find("log")!, 0, 0);
            model.Edges.Add(new EdgeModel(model.NewEdgeId(), check.Id, "false", ng.Id));
            model.Edges.Add(new EdgeModel(model.NewEdgeId(), check.Id, "true", ok.Id));
            model.Edges.Add(new EdgeModel(model.NewEdgeId(), ok.Id, "out", reply.Id));
            model.Edges.Add(new EdgeModel(model.NewEdgeId(), ng.Id, "out", reply.Id));
            model.Edges.Add(new EdgeModel(model.NewEdgeId(), reply.Id, "out", done.Id));

            model.Layout();

            double Column(NodeModel n) => (n.X - WorkflowModel.LayoutMargin) / WorkflowModel.LayoutColumnStep;
            double Row(NodeModel n) => (n.Y - WorkflowModel.LayoutMargin) / WorkflowModel.LayoutRowStep;

            Assert.Equal(new double[] { 0, 1, 1, 2, 3 }, new[] { check, ok, ng, reply, done }.Select(Column).ToArray());

            // 가장 긴 열(ok, ng)은 0, 1줄. true가 위, false가 아래.
            Assert.Equal(0, Row(ok));
            Assert.Equal(1, Row(ng));

            // 노드가 하나뿐인 열은 그 가운데(0.5줄)에 온다.
            Assert.Equal(0.5, Row(check));
            Assert.Equal(0.5, Row(reply));
            Assert.Equal(0.5, Row(done));
        }

        [Fact]
        public void Layout_keeps_unconnected_nodes_in_creation_order_and_ignores_an_empty_model()
        {
            new WorkflowModel("empty", "빈 것").Layout();

            var model = new WorkflowModel("w", "따로");
            var a = model.AddNode(EmulatorNodeTypes.Find("delay")!, 500, 500);
            var b = model.AddNode(EmulatorNodeTypes.Find("delay")!, 900, 10);
            model.Layout();

            Assert.Equal(WorkflowModel.LayoutMargin, a.X);
            Assert.Equal(WorkflowModel.LayoutMargin, b.X);
            Assert.Equal(WorkflowModel.LayoutMargin, a.Y);
            Assert.Equal(WorkflowModel.LayoutMargin + WorkflowModel.LayoutRowStep, b.Y);
        }
    }
}
