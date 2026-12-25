using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaOps.Common;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>태그에 변수가 든 쓰기 트리거(PORT_MOVE_REQUEST_{$port}_BLOCK).</summary>
    public class PatternTriggerTests
    {
        private const string Request = "PORT_MOVE_REQUEST_{$port}_BLOCK";

        private static TagCatalog Catalog() => TagCatalog.Load(TestSupport.Sample("ports", "PORT_PLC_MAP.xml"), null, null);

        private static TriggerSpec Trigger(string tag = Request, string value = "1", string? also = null, bool queue = false) =>
            new TriggerSpec { Kind = TriggerKind.Write, Tag = tag, Item = "REQ", Value = value, Also = also, AnySource = true, QueueWhileRunning = queue };

        /// <summary>
        /// 변수를 적고 기다리는 워크플로우로 엔진을 띄운다. <paramref name="delayMs"/>가 null이면 <see cref="Release"/>를 부를 때까지 실행이 끝나지 않는다
        /// (실행 중에 온 트리거를 볼 때 쓴다. 정한 시간만 기다리면 PC가 바쁠 때 다음 신호보다 먼저 끝난다).
        /// </summary>
        private static async Task WithEngineAsync(TriggerSpec trigger, int? delayMs, Func<PlcDevice, WorkflowEngine, Func<Func<RunEvent, bool>, List<RunEvent>>, Task> test)
        {
            await using var device = new PlcDevice("PORT_PLC", IPAddress.Loopback, 0, Catalog());
            var folder = Path.Combine(Path.GetTempPath(), "nexa-pattern-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var model = new WorkflowModel("w", "w") { Trigger = trigger };
                var log = model.AddNode(EmulatorNodeTypes.Find("log")!, 0, 0);
                log.SetText(log.Type!.Properties.Single(p => p.Name == "message"), "{$port}/{$triggerBlock}");
                var hold = model.AddNode(EmulatorNodeTypes.Find(delayMs is null ? "plc.wait" : "delay")!, 0, 0);
                if (delayMs is int ms) hold.SetText(hold.Type!.Properties[0], ms.ToString());
                else
                    foreach (var (name, value) in new[] { ("tag", "PORT_STATE_01_BLOCK"), ("item", "QTY"), ("op", "eq"), ("value", "9"), ("timeoutMs", "60000") })
                        hold.SetText(hold.Type!.Properties.Single(p => p.Name == name), value);
                model.Edges.Add(new EdgeModel(model.NewEdgeId(), log.Id, "out", hold.Id));
                model.Save(Path.Combine(folder, "w.workflow"));

                using var engine = new WorkflowEngine(device, folder);
                var events = new List<RunEvent>();
                engine.Progress += (s, e) => { lock (events) events.Add(e); };
                engine.Reload();
                engine.Start();
                await test(device, engine, filter => { lock (events) return events.Where(filter).ToList(); });
                await engine.StopAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>끝나지 않게 붙잡아 둔 실행을 모두 놓아준다. 그 뒤에 시작한 실행은 바로 끝난다.</summary>
        private static void Release(PlcDevice device) => device.WriteItem("PORT_STATE_01_BLOCK", "QTY", "9");

        private static void Pulse(PlcDevice device, string port)
        {
            device.WriteItem("PORT_MOVE_REQUEST_" + port + "_BLOCK", "REQ", "0");
            device.WriteItem("PORT_MOVE_REQUEST_" + port + "_BLOCK", "REQ", "1");
        }

        [Fact]
        public void Every_matching_block_is_a_target_with_its_own_values()
        {
            var targets = TriggerTarget.Of(Trigger(), Catalog());
            Assert.Equal(new[] { "port=01|PORT_MOVE_REQUEST_01_BLOCK", "port=02|PORT_MOVE_REQUEST_02_BLOCK" }, targets.Select(t => t.Lane + "|" + t.Variables["triggerBlock"]));
            Assert.Equal("02", targets[1].Variables["PORT"]);
            Assert.StartsWith("PORT_MOVE_REQUEST_02_BLOCK.REQ = 1", targets[1].Describe());

            var plain = Assert.Single(TriggerTarget.Of(Trigger("PORT_MOVE_REQUEST_02_BLOCK"), Catalog()));
            Assert.Equal((string.Empty, "PORT_MOVE_REQUEST_02_BLOCK"), (plain.Lane, plain.Variables["triggerBlock"]));
            Assert.Empty(TriggerTarget.Of(Trigger("NONE_{$port}"), Catalog()));
            Assert.Empty(TriggerTarget.Of(Trigger("PORT_{$port"), Catalog()));
            Assert.Empty(TriggerTarget.Of(new TriggerSpec { Kind = TriggerKind.Manual, Tag = Request }, Catalog()));
        }

        [Fact]
        public void Io_names_match_when_the_block_name_does_not()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
            var status = NameTemplate.FindMatches("{$eq}_STATUS", catalog);
            Assert.Equal(new[] { "EQ_STATUS=EQ" }, status.Select(m => m.Name + "=" + m.Values["eq"]));
            var io = NameTemplate.FindMatches("EQ{$no:00}_STATUS", catalog);
            Assert.Equal(new[] { "EQ_STATUS|EQ01_STATUS=01" }, io.Select(m => m.Block.Name + "|" + m.Name + "=" + m.Values["no"]));
        }

        [Fact]
        public void Trigger_problems_name_unknown_variables_and_missing_blocks()
        {
            string[] Check(TriggerSpec trigger)
            {
                var model = new WorkflowModel("w", "w") { Trigger = trigger };
                return model.FindTagProblems(Catalog()).Select(p => p.Property + "|" + p).ToArray();
            }

            Assert.Empty(Check(Trigger(also: "PORT_STATE_{$port}_BLOCK.STATE = 1; $port ≠ 03")));
            Assert.Equal(new[] { "tag|트리거: 'NONE_{$port}'에 맞는 태그(블록)가 없다." }, Check(Trigger("NONE_{$port}")));
            Assert.Equal(new[]
            {
                "value|트리거 값: 변수 $x의 값을 알 수 없어 트리거가 걸리지 않는다. 트리거에는 태그에 넣은 변수와 $triggerBlock만 쓴다.",
                "also|트리거 함께 볼 조건: 변수 $y의 값을 알 수 없어 트리거가 걸리지 않는다. 트리거에는 태그에 넣은 변수와 $triggerBlock만 쓴다.",
                "also|트리거 함께 볼 조건: 변수 $z의 값을 알 수 없어 트리거가 걸리지 않는다. 트리거에는 태그에 넣은 변수와 $triggerBlock만 쓴다.",
            }, Check(Trigger(value: "{$x}", also: "PORT_STATE_{$y}_BLOCK.STATE = 1; $z = 1")));
        }

        [Fact]
        public Task Ports_run_at_the_same_time_and_each_skips_only_its_own() => WithEngineAsync(Trigger(), null, async (device, engine, find) =>
        {
            Pulse(device, "02");
            await TestSupport.EventuallyAsync(() => find(e => e.Kind == RunEventKind.NodeFinished && e.NodeId == "log1").Count == 1, "02가 돈다");
            Pulse(device, "01");
            await TestSupport.EventuallyAsync(() => engine.RunningCount == 2, "01도 같이 돈다");
            Pulse(device, "02");
            await TestSupport.EventuallyAsync(() => find(e => e.Kind == RunEventKind.Notice).Count == 1, "02는 건너뛴다");
            var notice = find(e => e.Kind == RunEventKind.Notice).Single();
            Assert.Equal(("건너뜀", "port=02"), (notice.Status, notice.Lane));
            await TestSupport.EventuallyAsync(() => find(e => e.Kind == RunEventKind.NodeFinished && e.NodeId == "log1").Count == 2, "01도 변수를 적는다");

            Release(device);
            await TestSupport.EventuallyAsync(() => !engine.Workflows.Single().IsRunning, "둘 다 끝난다");
            Assert.Equal(2, find(e => e.Kind == RunEventKind.RunFinished).Count);
            Assert.Equal(new[] { "02/PORT_MOVE_REQUEST_02_BLOCK", "01/PORT_MOVE_REQUEST_01_BLOCK" }, find(e => e.Kind == RunEventKind.NodeFinished && e.NodeId == "log1").Select(e => e.Message));
            var started = find(e => e.Kind == RunEventKind.RunStarted)[0];
            Assert.StartsWith("트리거: PORT_MOVE_REQUEST_02_BLOCK.REQ = 1", started.Message);
            Assert.Equal("#" + started.RunId + " (port=02)", started.RunLabel);
        });

        [Fact]
        public Task Queue_remembers_one_run_for_each_port() => WithEngineAsync(Trigger(queue: true), null, async (device, engine, find) =>
        {
            var sent = 0;
            foreach (var port in new[] { "01", "02", "01", "02", "01" })
            {
                // 실행 등록은 스레드 풀에서 한다. 신호마다 시작하거나 예약한 것을 보고 다음을 보낸다.
                Pulse(device, port);
                sent++;
                await TestSupport.EventuallyAsync(() => find(e => e.Kind == RunEventKind.RunStarted || e.Status == "예약").Count == sent, "신호 " + sent + "번을 받는다");
            }

            Assert.Equal(2, engine.RunningCount);
            Assert.True(engine.Workflows.Single().HasPendingRun);
            Release(device);

            // 이어서 할 실행이 남아 있으면 실행 중으로 남는다. 풀리면 더 돌 것이 없다.
            await TestSupport.EventuallyAsync(() => !engine.Workflows.Single().IsRunning, "포트마다 두 번 돌고 끝난다");
            Assert.Equal(4, find(e => e.Kind == RunEventKind.RunFinished).Count);
            Assert.Equal(new[] { "port=01", "port=01", "port=02", "port=02" }, find(e => e.Kind == RunEventKind.RunStarted).Select(e => e.Lane).OrderBy(l => l));
            Assert.Equal(new[] { "port=01", "port=01", "port=02" }, find(e => e.Status == "예약").Select(e => e.Lane).OrderBy(l => l));
            Assert.False(engine.Workflows.Single().HasPendingRun);
        });

        [Fact]
        public Task Other_conditions_and_the_value_use_the_same_port() => WithEngineAsync(Trigger(value: "{PORT_STATE_{$port}_BLOCK.QTY}", also: "PORT_STATE_{$port}_BLOCK.STATE = 1"), 1, async (device, engine, find) =>
        {
            device.WriteItem("PORT_STATE_01_BLOCK", "QTY", "9");
            device.WriteItem("PORT_STATE_02_BLOCK", "QTY", "3");
            device.WriteItem("PORT_MOVE_REQUEST_01_BLOCK", "REQ", "3");
            device.WriteItem("PORT_MOVE_REQUEST_02_BLOCK", "REQ", "3");
            device.WriteItem("PORT_STATE_01_BLOCK", "STATE", "1");
            await Task.Delay(100);
            Assert.Empty(find(e => e.Kind == RunEventKind.RunStarted));

            device.WriteItem("PORT_STATE_02_BLOCK", "STATE", "1"); // 함께 볼 조건의 블록이 쓰여도 그 포트만 돈다
            await TestSupport.EventuallyAsync(() => find(e => e.Kind == RunEventKind.RunFinished).Count == 1, "02만 돈다");
            Assert.Equal("port=02", find(e => e.Kind == RunEventKind.RunStarted).Single().Lane);
        });

        [Fact]
        public Task Manual_run_uses_the_first_block_and_says_so() => WithEngineAsync(Trigger(), 1, async (device, engine, find) =>
        {
            var summary = await engine.RunAsync(engine.Workflows.Single(), "수동 실행");
            Assert.Null(summary!.Fault);
            Assert.Equal("수동 실행(맞는 첫 블록: port=01)", find(e => e.Kind == RunEventKind.RunStarted).Single().Message);
        });

        [Fact]
        public Task Pausing_stops_the_runs_of_every_port() => WithEngineAsync(Trigger(queue: true), 5000, async (device, engine, find) =>
        {
            Pulse(device, "01");
            Pulse(device, "02");
            await TestSupport.EventuallyAsync(() => engine.RunningCount == 2, "둘 다 돈다");
            engine.Pause(engine.Workflows.Single().FilePath);
            await TestSupport.EventuallyAsync(() => find(e => e.Kind == RunEventKind.RunFinished && e.Status == "Canceled").Count == 2, "둘 다 취소된다");
            Assert.False(engine.Workflows.Single().IsRunning);
        });

        [Fact]
        public async Task Sample_answers_the_port_that_asked()
        {
            await using var device = new PlcDevice("PORT_PLC", IPAddress.Loopback, 0, Catalog());
            await device.StartAsync();
            using var engine = new WorkflowEngine(device, TestSupport.Sample("ports", "workflows", "PORT_PLC"));
            engine.Reload();
            Assert.All(engine.Workflows, w => Assert.Empty(w.Errors.Concat(w.Warnings)));
            engine.Start();
            await TestSupport.EventuallyAsync(() => device.ReadItem("PORT_STATE_02_BLOCK", "STATE") == "1", "시작 초기값");

            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
            device.WriteItem("PORT_MOVE_REQUEST_02_BLOCK", "CARR_ID", "CARR-77");
            await client.WriteWordsAsync(McTestClient.D, 1120, 1);
            await TestSupport.EventuallyAsync(() => device.ReadBlock(device.RequireBlock("PORT_MOVE_REPLY_02_BLOCK")) == "1,1", "02로 답한다");
            Assert.Equal("CARR-77", device.ReadItem("PORT_STATE_02_BLOCK", "CARR_ID"));
            Assert.Equal("0,0", device.ReadBlock(device.RequireBlock("PORT_MOVE_REPLY_01_BLOCK")));
            await client.WriteWordsAsync(McTestClient.D, 1120, 0);
            await TestSupport.EventuallyAsync(() => device.ReadItem("PORT_MOVE_REPLY_02_BLOCK", "REPLY") == "0", "REPLY를 내린다");
            await engine.StopAsync(TimeSpan.FromSeconds(5));
        }
    }
}
