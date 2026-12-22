using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using NexaEmulator.Configuration;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaFramework.Workflow.Runtime;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>블록·항목 이름 안의 변수(PORT_STATE_{$port:00}_BLOCK).</summary>
    public class NameTemplateTests
    {
        private static TagCatalog Catalog() => TagCatalog.Load(TestSupport.Sample("ports", "PORT_PLC_MAP.xml"), null, null);

        private static Dictionary<string, string> Port(string value) => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["port"] = value };

        private static NodeModel Add(WorkflowModel model, string type, params (string Name, string Value)[] values)
        {
            var node = model.AddNode(EmulatorNodeTypes.Find(type)!, 0, 0);
            foreach (var (name, value) in values) node.SetText(node.Type!.Properties.Single(p => p.Name == name), value);
            return node;
        }

        [Fact]
        public void Variables_are_put_into_names_with_leading_zeros()
        {
            Assert.Equal("P_7_X", NameTemplate.Expand("P_{$port}_X", Port("7")));
            Assert.Equal("P_07_X", NameTemplate.Expand("P_{$port:00}_X", Port("7")));
            Assert.Equal("P_07_X", NameTemplate.Expand("P_{$port:00}_X", Port("07")));
            Assert.Equal("P_123_X", NameTemplate.Expand("P_{$port:00}_X", Port("123")));
            Assert.Equal("PLAIN", NameTemplate.Expand("PLAIN", null));
            Assert.Contains("정수가 아니라 자리를", Assert.Throws<FormatException>(() => NameTemplate.Expand("P_{$port:00}", Port("A"))).Message);
            Assert.Contains("변수 $port가 없다", Assert.Throws<FormatException>(() => NameTemplate.Expand("P_{$port}", null)).Message);
            foreach (var wrong in new[] { "P_{A.B}", "P_{$port", "P_$port}", "P_{$1}", "P_{$port:0x}" })
                Assert.Throws<FormatException>(() => NameTemplate.Expand(wrong, Port("1")));
        }

        [Fact]
        public void Matching_blocks_are_found_and_the_variable_part_is_captured()
        {
            var catalog = Catalog();
            Assert.Equal(new[] { "PORT_STATE_01_BLOCK", "PORT_STATE_02_BLOCK" }, NameTemplate.FindBlocks("port_state_{$port}_block", catalog).Select(b => b.Name));
            Assert.Equal(2, NameTemplate.FindBlocks("PORT_STATE_{$port:00}_BLOCK", catalog).Count);
            Assert.Empty(NameTemplate.FindBlocks("PORT_STATE_{$port:000}_BLOCK", catalog));
            Assert.Single(NameTemplate.FindBlocks("PORT_STATE_02_BLOCK", catalog));
            Assert.Equal("맞는 블록 2개: PORT_STATE_01_BLOCK, PORT_STATE_02_BLOCK", NameTemplate.DescribeMatches("PORT_STATE_{$port}_BLOCK", catalog));
            Assert.Equal("맞는 블록 6개: PORT_STATE_01_BLOCK, PORT_STATE_02_BLOCK, PORT_MOVE_REQUEST_01_BLOCK 외 3개", NameTemplate.DescribeMatches("PORT_{$x}_BLOCK", catalog));
            Assert.Equal(string.Empty, NameTemplate.DescribeMatches("PORT_STATE_02_BLOCK", catalog));
            Assert.Equal("02", NameTemplate.ToRegex("PORT_STATE_{$port}_BLOCK").Match("PORT_STATE_02_BLOCK").Groups["v0"].Value);
            Assert.DoesNotMatch(NameTemplate.ToRegex("A{$x}B{$x}"), "A1B2");
            Assert.Matches(NameTemplate.ToRegex("A{$x}B{$x}"), "A1B1");
        }

        /// <summary>항목 칸을 비웠을 때의 설명: 하나뿐인 항목의 이름. 비울 수 없으면 말하지 않는다(경고가 말한다).</summary>
        [Theory]
        [InlineData("EES_MODE_BLOCK", null, "비워 두면 하나뿐인 항목을 본다: MODE")]
        [InlineData("ees_mode_block", "  ", "비워 두면 하나뿐인 항목을 본다: MODE")]
        [InlineData("EES_MODE_BLOCK", "MODE", "")]
        [InlineData("STATE_BLOCK", null, "")]
        [InlineData("NO_SUCH_BLOCK", null, "")]
        [InlineData("", null, "")]
        [InlineData("REQ_{$n}_BLOCK", null, "비워 두면 하나뿐인 항목을 본다: REQ")]
        [InlineData("{$name}_MODE_BLOCK", null, "비워 두면 블록마다 하나뿐인 항목을 본다.")]
        [InlineData("{$name}_BLOCK", null, "비워 두면 블록마다 하나뿐인 항목을 본다. 항목이 여럿인 블록 1개는 항목을 적어야 볼 수 있다.")]
        public void Empty_item_is_explained_with_the_only_item_of_the_block(string tag, string? item, string expected)
        {
            const string map = @"<PLCDriver>
  <ItemGroupCollection>
    <ItemGroup Name=""IG_MODE""><Item Name=""MODE"" Offset=""0"" Points=""1"" Representation=""I"" /></ItemGroup>
    <ItemGroup Name=""IG_APC""><Item Name=""APC"" Offset=""0"" Points=""1"" Representation=""I"" /></ItemGroup>
    <ItemGroup Name=""IG_REQ""><Item Name=""REQ"" Offset=""0"" Points=""1"" Representation=""I"" /></ItemGroup>
    <ItemGroup Name=""IG_STATE""><Item Name=""RUN"" Offset=""0"" Points=""1"" Representation=""I"" /><Item Name=""ALARM"" Offset=""1"" Points=""1"" Representation=""I"" /></ItemGroup>
  </ItemGroupCollection>
  <BlockMap>
    <Block Name=""EES_MODE_BLOCK"" DeviceCode=""D"" HeadDevice=""100"" Points=""1""><ItemGroup Name=""IG_MODE"" /></Block>
    <Block Name=""APC_MODE_BLOCK"" DeviceCode=""D"" HeadDevice=""101"" Points=""1""><ItemGroup Name=""IG_APC"" /></Block>
    <Block Name=""REQ_01_BLOCK"" DeviceCode=""D"" HeadDevice=""102"" Points=""1""><ItemGroup Name=""IG_REQ"" /></Block>
    <Block Name=""REQ_02_BLOCK"" DeviceCode=""D"" HeadDevice=""103"" Points=""1""><ItemGroup Name=""IG_REQ"" /></Block>
    <Block Name=""STATE_BLOCK"" DeviceCode=""D"" HeadDevice=""104"" Points=""2""><ItemGroup Name=""IG_STATE"" /></Block>
  </BlockMap>
</PLCDriver>";
            var path = Path.Combine(Path.GetTempPath(), "nexa-empty-item-" + Guid.NewGuid().ToString("N") + ".xml");
            File.WriteAllText(path, map);
            try
            {
                Assert.Equal(expected, NameTemplate.DescribeEmptyItem(tag, item, TagCatalog.Load(path, null, null)));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public async Task Value_placeholders_take_variables_in_names()
        {
            await using var device = new PlcDevice("PORT_PLC", IPAddress.Loopback, 0, Catalog());
            device.WriteItem("PORT_STATE_02_BLOCK", "QTY", "24");
            device.WriteItem("PORT_STATE_02_BLOCK", "CARR_ID", "C-2");
            string Expand(string text) => ValueTemplate.Expand(text, device, Port("2"));
            Assert.Equal("C-2/25/02/003/{x}", Expand("{PORT_STATE_{$port:00}_BLOCK.CARR_ID}/{PORT_STATE_{$port:00}_BLOCK.QTY+1}/{$port:00}/{$port+1:000}/{{x}}"));
            Assert.Equal("C-2", Expand("{ {$prefix}_{$port:00}_BLOCK.CARR_ID}".Replace("{$prefix}", "PORT_STATE")));
            var missing = Assert.Throws<KeyNotFoundException>(() => ValueTemplate.Expand("{PORT_STATE_{$port:00}_BLOCK.QTY}", device, Port("4")));
            Assert.Contains("'PORT_STATE_04_BLOCK'가 없다 ($port = 4).", missing.Message);
            Assert.Throws<FormatException>(() => Expand("{A{B}.C}"));
            Assert.Throws<FormatException>(() => Expand("{PORT_{$port}"));
        }

        [Fact]
        public void Only_names_that_match_nothing_are_reported()
        {
            var model = new WorkflowModel("w", "w");
            Add(model, "plc.write", ("tag", "PORT_STATE_{$port:00}_BLOCK"), ("writes", "CARR_ID = {PORT_MOVE_REQUEST_{$port:00}_BLOCK.CARR_ID}; PORT_MOVE_REPLY_{$port:00}_BLOCK.REPLY = 1"));
            Add(model, "plc.read", ("reads", "req_ = PORT_MOVE_REQUEST_{$port:00}_BLOCK.*"));
            Add(model, "plc.wait", ("tag", "PORT_MOVE_REQUEST_{$port:00}_BLOCK"), ("item", "REQ"), ("value", "0"), ("timeoutMs", "10"), ("also", "PORT_STATE_{$port:00}_BLOCK.STATE = 1"));
            Assert.Empty(model.CheckTags(Catalog()));

            var wrong = new WorkflowModel("w", "w");
            Add(wrong, "plc.write", ("tag", "PORT_STAT_{$port:00}_BLOCK"), ("item", "QTY"), ("value", "{PORT_STATE_{$port:00}_BLOCK.QTYY}"));
            Add(wrong, "plc.check", ("tag", "PORT_STATE_{$port:00}_BLOCK"), ("value", "0"), ("also", "PORT_STATE_{$1}_BLOCK.STATE = 1"));
            Add(wrong, "plc.write", ("tag", "PORT_STATE_{$port:00}_BLOCK"), ("writes", "QTYY = 1; NONE_{$port}.A = 1"));
            var problems = wrong.FindTagProblems(Catalog());
            Assert.Equal(new[]
            {
                "tag|노드 write1: 'PORT_STAT_{$port:00}_BLOCK'에 맞는 태그(블록)가 없다.",
                "value|노드 write1 값: {PORT_STATE_{$port:00}_BLOCK.QTYY}: 'PORT_STATE_{$port:00}_BLOCK'에 맞는 블록 2개에 항목 'QTYY'가 없다.",
                "item|노드 check1: 'PORT_STATE_{$port:00}_BLOCK'에 맞는 블록 2개에는 항목이 여럿이라 항목을 적어야 한다.",
                "also|노드 check1 함께 볼 조건: PORT_STATE_{$1}_BLOCK.STATE = 1: 이름 'PORT_STATE_{$1}_BLOCK'의 변수 이름 '1'이 틀렸다(글자·숫자·_, 숫자로 시작하지 않음).",
                "writes|노드 write2 쓸 값 목록: QTYY: 'PORT_STATE_{$port:00}_BLOCK'에 맞는 블록 2개에 항목 'QTYY'가 없다.",
                "writes|노드 write2 쓸 값 목록: NONE_{$port}.A: 'NONE_{$port}'에 맞는 태그(블록)가 없다.",
            }, problems.Select(p => p.Property + "|" + p));
        }

        private static async Task<(List<RunSummary> Summaries, List<RunEvent> Events)> RunAsync(PlcDevice device, WorkflowModel model)
        {
            var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nexa-names-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(folder);
            try
            {
                model.Trigger = new TriggerSpec { Kind = TriggerKind.Manual };
                model.Save(System.IO.Path.Combine(folder, "w.workflow"));
                using var engine = new WorkflowEngine(device, folder);
                var events = new List<RunEvent>();
                engine.Progress += (s, e) => { lock (events) events.Add(e); };
                engine.Reload();
                var summary = await engine.RunAsync(engine.Workflows.Single(), "시험");
                lock (events) return (new List<RunSummary> { summary! }, events.ToList());
            }
            finally
            {
                System.IO.Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Every_node_kind_resolves_names()
        {
            await using var device = new PlcDevice("PORT_PLC", IPAddress.Loopback, 0, Catalog());
            device.WriteItem("PORT_MOVE_REQUEST_02_BLOCK", "CARR_ID", "CARR-9");
            var model = new WorkflowModel("w", "w");
            var nodes = new[]
            {
                Add(model, "var.set", ("name", "port"), ("value", "2")),
                Add(model, "var.set", ("name", "field"), ("value", "QTY")),
                Add(model, "plc.write", ("tag", "PORT_STATE_{$port:00}_BLOCK"), ("item", "{$field}"), ("value", "7")),
                Add(model, "plc.write", ("tag", "PORT_STATE_{$port:00}_BLOCK"), ("writes", "STATE = 1; PORT_MOVE_REPLY_{$port:00}_BLOCK.RESULT = {PORT_STATE_{$port:00}_BLOCK.{$field}}")),
                Add(model, "plc.copy", ("fromTag", "PORT_MOVE_REQUEST_{$port:00}_BLOCK"), ("fromItem", "CARR_ID"), ("tag", "PORT_STATE_{$port:00}_BLOCK"), ("item", "CARR_ID")),
                Add(model, "plc.read", ("reads", "s_ = PORT_STATE_{$port:00}_BLOCK.*")),
                Add(model, "plc.wait", ("tag", "PORT_STATE_{$port:00}_BLOCK"), ("item", "STATE"), ("value", "1"), ("timeoutMs", "50"), ("also", "PORT_MOVE_REPLY_{$port:00}_BLOCK.RESULT = {$s_QTY}")),
                Add(model, "plc.check", ("tag", "PORT_STATE_{$port:00}_BLOCK"), ("item", "CARR_ID"), ("value", "{$s_CARR_ID}")),
                Add(model, "log", ("message", "{$s_CARR_ID}")),
            };
            for (var i = 1; i < nodes.Length; i++)
            {
                var from = nodes[i - 1];
                var port = from.TypeId == "plc.wait" ? "matched" : from.TypeId == "plc.check" ? "true" : "out";
                model.Edges.Add(new EdgeModel(model.NewEdgeId(), from.Id, port, nodes[i].Id));
            }

            Assert.Empty(model.CheckTags(device.Catalog));
            var (summaries, events) = await RunAsync(device, model);
            Assert.True(summaries[0].Status == WorkflowRunStatus.Succeeded, summaries[0].Fault);
            string Message(int index) => events.Single(e => e.Kind == RunEventKind.NodeFinished && e.NodeId == nodes[index].Id).Message;
            Assert.Equal("CARR-9", events.Single(e => e.Kind == RunEventKind.NodeFinished && e.NodeId == nodes.Last().Id).Message);
            Assert.Equal("PORT_STATE_02_BLOCK.QTY ← 7 (이름: PORT_STATE_{$port:00}_BLOCK.{$field})", Message(2));
            Assert.Equal("PORT_STATE_02_BLOCK.STATE ← 1; PORT_MOVE_REPLY_02_BLOCK.RESULT ← 7 ({PORT_STATE_{$port:00}_BLOCK.{$field}}) " +
                         "(이름: PORT_STATE_{$port:00}_BLOCK.STATE, PORT_MOVE_REPLY_{$port:00}_BLOCK.RESULT)", Message(3));
            var names = events.Single(e => e.Kind == RunEventKind.NodeFinished && e.NodeId == nodes[3].Id).Names;
            Assert.Equal(new[] { "PORT_STATE_02_BLOCK.STATE D1020", "PORT_MOVE_REPLY_02_BLOCK.RESULT D1221", "PORT_STATE_02_BLOCK.QTY D1031" }, names.Select(n => n.Name + " " + n.Address));
            Assert.Empty(events.Single(e => e.Kind == RunEventKind.NodeFinished && e.NodeId == nodes[0].Id).Names);

            var rows = events.AsEnumerable().Reverse().Select(e => new RunRow(e)).ToList();
            Assert.StartsWith("PORT_STATE_02_BLOCK.QTY  D1031  (PORT_STATE_{$port:00}_BLOCK.{$field})\nPORT_STATE_02_BLOCK.STATE  D1020", RunRow.DescribeNames(rows, rows[0]));
            Assert.Equal(string.Empty, RunRow.DescribeNames(rows, null));
            Assert.Equal("1,CARR-9,7", device.ReadBlock(device.RequireBlock("PORT_STATE_02_BLOCK")));
            Assert.Equal("0,,0", device.ReadBlock(device.RequireBlock("PORT_STATE_01_BLOCK")));
        }

        [Fact]
        public async Task Missing_resolved_name_fails_with_the_variable_value()
        {
            await using var device = new PlcDevice("PORT_PLC", IPAddress.Loopback, 0, Catalog());
            var model = new WorkflowModel("w", "w");
            var set = Add(model, "var.set", ("name", "port"), ("value", "4"));
            var write = Add(model, "plc.write", ("tag", "PORT_STATE_{$port:00}_BLOCK"), ("item", "QTY"), ("value", "7"));
            model.Edges.Add(new EdgeModel(model.NewEdgeId(), set.Id, "out", write.Id));
            var (summaries, _) = await RunAsync(device, model);
            Assert.NotEqual(WorkflowRunStatus.Succeeded, summaries[0].Status);
            Assert.Contains("'PORT_STATE_04_BLOCK'가 없다 ($port = 4)", summaries[0].Fault);
        }

        [Fact]
        public async Task Port_sample_writes_both_ports()
        {
            var settings = EmulatorSettings.Load(TestSupport.Sample("ports", "emulator.yaml")).Devices.Single();
            await using var device = new PlcDevice(settings.Name, IPAddress.Loopback, 0, Catalog());
            using var engine = new WorkflowEngine(device, TestSupport.Sample("ports", "workflows", "PORT_PLC"));
            engine.Reload();
            Assert.All(engine.Workflows, w => Assert.Empty(w.Errors.Concat(w.Warnings)));
            engine.Start();
            await TestSupport.EventuallyAsync(() => device.ReadItem("PORT_STATE_02_BLOCK", "STATE") == "1", "두 포트에 초기값이 들어간다");
            Assert.Equal("1,CARR-001,25", device.ReadBlock(device.RequireBlock("PORT_STATE_01_BLOCK")));
            Assert.Equal("1,CARR-002,25", device.ReadBlock(device.RequireBlock("PORT_STATE_02_BLOCK")));
            Assert.True(await engine.StopAsync(TimeSpan.FromSeconds(5)));
        }
    }
}
