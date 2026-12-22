using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NexaEmulator.Tags;
using NexaEmulator.Testing;
using NexaEmulator.Workflows;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>태그 이름을 한꺼번에 바꾸기: IOName → 블록 이름.</summary>
    public sealed class RenameTests : IDisposable
    {
        private readonly TagCatalog _catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
        private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "nexaemu-rename-" + Guid.NewGuid().ToString("N"))).FullName;

        public void Dispose() => Directory.Delete(_folder, true);

        private string InFolder(string name) => Path.Combine(_folder, name);

        private static NodeModel Add(WorkflowModel model, string type, params (string Name, string Text)[] values)
        {
            var node = model.AddNode(EmulatorNodeTypes.Find(type)!, 0, 0);
            foreach (var (name, text) in values) node.SetText(node.Type!.Properties.Single(p => p.Name == name), text);
            return node;
        }

        private static WorkflowModel IoNameWorkflow()
        {
            var model = new WorkflowModel("w", "EQ01_STATUS 보기")
            {
                Trigger = new TriggerSpec { Kind = TriggerKind.Write, Tag = "EQ01_LOT_START_REQ", Item = "REQ", Value = "1", Also = "EQ01_STATUS.MODE = 1; EQ_SIGNAL.READY = 1" },
            };
            Add(model, "plc.write", ("tag", "EQ01_LOT_START_REPLY"), ("writes", "RESULT = {EQ01_STATUS.MODE+1}\nEQ01_SIGNAL.BUSY = 0"));
            Add(model, "plc.wait", ("tag", "EQ01_LOT_START_REQ"), ("item", "REQ"), ("value", "0"), ("also", "EQ01_STATUS.MODE != {EQ01_STATUS.ALARM_CODE}"));
            Add(model, "plc.copy", ("fromTag", "EQ01_STATUS"), ("fromItem", "MODE"), ("tag", "LOT_START_REPLY"), ("item", "RESULT"));
            Add(model, "plc.read", ("reads", "mode = EQ01_STATUS.MODE\nqty = EQ01_LOT_START_REQ.QTY"));
            Add(model, "log", ("message", "EQ01_STATUS는 {EQ01_STATUS.MODE}, {{EQ01_STATUS}}"));
            Add(model, "flow.repeat", ("workflow", "x"), ("while", "EQ01_STATUS.MODE = 1"), ("args", "mode = {EQ01_STATUS.MODE}"));
            return model;
        }

        [Fact]
        public void Every_place_with_a_name_is_changed_and_nothing_else()
        {
            var model = IoNameWorkflow();
            var before = model.CheckTags(_catalog);
            var changes = TagRenamer.Rewrite(model, TagRenamer.ToBlockNames(_catalog, s => throw new InvalidOperationException(s)));

            Assert.Equal(("LOT_START_REQ", "REQ", "1", "EQ_STATUS.MODE = 1; EQ_SIGNAL.READY = 1"), (model.Trigger.Tag, model.Trigger.Item, model.Trigger.Value, model.Trigger.Also));
            string All(string type) => string.Join(" | ", model.Nodes.Single(n => n.TypeId == type) is NodeModel n ? n.Type!.Properties.Select(p => n.GetText(p.Name)).Where(t => t.Length > 0) : new string[0]);
            Assert.Equal("LOT_START_REPLY | RESULT = {EQ_STATUS.MODE+1}\nEQ_SIGNAL.BUSY = 0", All("plc.write"));
            Assert.Equal("LOT_START_REQ | REQ | eq | 0 | 5000 | EQ_STATUS.MODE != {EQ_STATUS.ALARM_CODE}", All("plc.wait"));
            Assert.Equal("EQ_STATUS | MODE | LOT_START_REPLY | RESULT", All("plc.copy"));
            Assert.Equal("mode = EQ_STATUS.MODE\nqty = LOT_START_REQ.QTY", All("plc.read"));
            Assert.Equal("EQ01_STATUS는 {EQ_STATUS.MODE}, {{EQ01_STATUS}}", All("log"));
            Assert.Contains("EQ_STATUS.MODE = 1", All("flow.repeat"));
            Assert.Contains("mode = {EQ_STATUS.MODE}", All("flow.repeat"));
            Assert.Equal("EQ01_STATUS 보기", model.Name);

            Assert.Equal("트리거 · 태그: EQ01_LOT_START_REQ → LOT_START_REQ", changes[0].ToString());
            Assert.Contains(changes, c => c.Where == "노드 " + model.Nodes[2].Id + " · 읽을 태그");
            Assert.Equal(11, changes.Count);

            // 뜻이 같다: 경고도 그대로고, IOConfig 없이도 이름을 찾는다.
            Assert.Equal(before, model.CheckTags(_catalog));
            Assert.Equal(before, model.CheckTags(TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, null)));
            Assert.Empty(TagRenamer.Rewrite(model, TagRenamer.ToBlockNames(_catalog)));
        }

        [Fact]
        public void Names_that_cannot_be_changed_safely_are_told()
        {
            PlcBlock Block(string name) => new PlcBlock(name, _catalog.Blocks[0].Device, 0, _catalog.Blocks[0].Points, _catalog.Blocks[0].Items);
            var catalog = new TagCatalog(new[] { Block("A"), Block("B"), Block("P_01") }, new[] { NewTag("X", "A"), NewTag("A", "B"), NewTag("IO_1", "P_01") });
            var skipped = new List<string>();
            var rename = TagRenamer.ToBlockNames(catalog, skipped.Add);

            // X는 블록 A인데 A는 블록 B의 IOName이다. A로 바꾸면 블록 B를 가리킨다.
            Assert.Equal(("X", "I"), rename("X", "I"));
            Assert.Equal(("B", "I"), rename("A", "I"));
            Assert.Equal(("IO_{$n}", "I"), rename("IO_{$n}", "I"));
            Assert.Equal(("P_{$n}", "I"), rename("P_{$n}", "I"));
            Assert.Equal(("없는것", "I"), rename("없는것", "I"));
            Assert.Equal(2, skipped.Count);
            Assert.Contains("다른 블록의 IOName과 같아", skipped[0]);
            Assert.Contains("변수가 든 IOName", skipped[1]);
        }

        private static IoTag NewTag(string ioName, string block) => new IoTag(ioName, "PLC", block, null, null, null, true);

        [Fact]
        public void Expectation_text_keeps_comments_and_quotes()
        {
            const string yaml = "# EQ01_STATUS 시험\r\nexpectations:\r\n  - name: EQ01_STATUS   # 이름은 그대로\r\n    when: EQ01_LOT_START_REQ.REQ = 1   # EQ01_LOT_START_REQ를 본다\r\n" +
                "    then: \"EQ01_LOT_START_REPLY.REPLY = 1; EQ01_STATUS.MODE = {EQ01_STATUS.ALARM_CODE}\"\r\n  - device: OTHER\r\n    never: 'EQ01_STATUS.MODE = 2'\r\n" +
                "  - never: |\r\n      EQ01_STATUS.MODE = 3\r\n      EQ01_SIGNAL.BUSY = 1\r\n";
            var changes = new List<NameChange>();
            var text = ExpectationText.Rewrite(yaml, "a.expect.yaml", d => d is null, TagRenamer.ToBlockNames(_catalog), changes);
            Assert.Equal("# EQ01_STATUS 시험\r\nexpectations:\r\n  - name: EQ01_STATUS   # 이름은 그대로\r\n    when: LOT_START_REQ.REQ = 1   # EQ01_LOT_START_REQ를 본다\r\n" +
                "    then: \"LOT_START_REPLY.REPLY = 1; EQ_STATUS.MODE = {EQ_STATUS.ALARM_CODE}\"\r\n  - device: OTHER\r\n    never: 'EQ01_STATUS.MODE = 2'\r\n" +
                "  - never: |\r\n      EQ_STATUS.MODE = 3\r\n      EQ_SIGNAL.BUSY = 1\r\n", text);
            Assert.Equal(new[] { "기대 1번째 · when", "기대 1번째 · then", "기대 3번째 · never" }, changes.Select(c => c.Where));
        }

        [Fact]
        public void Expectation_text_renames_client_writes_and_waits_too()
        {
            const string yaml = "client:\n  - write: EQ01_LOT_START_REQ.QTY = 25; EQ01_LOT_START_REQ.REQ = 1   # 요청\n" +
                "  - wait: \"EQ01_LOT_START_REPLY.REPLY = 1\"\n    within: 3s\n  - device: OTHER\n    write: EQ01_STATUS.MODE = 2\n" +
                "  - write: |\n      EQ01_LOT_START_REPLY.RESULT = {EQ01_STATUS.MODE}\n  - delay: 1s\n";
            var changes = new List<NameChange>();
            var text = ExpectationText.Rewrite(yaml, "a.expect.yaml", d => d is null, TagRenamer.ToBlockNames(_catalog), changes);
            Assert.Equal("client:\n  - write: LOT_START_REQ.QTY = 25; LOT_START_REQ.REQ = 1   # 요청\n" +
                "  - wait: \"LOT_START_REPLY.REPLY = 1\"\n    within: 3s\n  - device: OTHER\n    write: EQ01_STATUS.MODE = 2\n" +
                "  - write: |\n      LOT_START_REPLY.RESULT = {EQ_STATUS.MODE}\n  - delay: 1s\n", text);
            Assert.Equal(new[] { "client 1번째 · write", "client 2번째 · wait", "client 4번째 · write" }, changes.Select(c => c.Where));
        }

        [Fact]
        public void A_plan_reads_first_and_writes_with_a_backup()
        {
            IoNameWorkflow().Save(InFolder("a.workflow"));
            var clean = new WorkflowModel("b", "b");
            Add(clean, "log", ("message", "그대로"));
            clean.Save(InFolder("b.workflow"));
            File.WriteAllText(InFolder("c.workflow"), "{ 깨진 파일");
            File.WriteAllText(InFolder("t.expect.yaml"), "expectations:\n  - then: EQ01_STATUS.MODE = 1 # 원격\n", new UTF8Encoding(true));
            RenamePlan Plan() => RenamePlan.Create(Directory.GetFiles(_folder, "*.workflow").OrderBy(f => f), new[] { InFolder("t.expect.yaml") }, d => true, skipped => TagRenamer.ToBlockNames(_catalog, skipped));

            var plan = Plan();
            Assert.Equal(new[] { "a.workflow", "t.expect.yaml" }, plan.Files.Select(Path.GetFileName));
            Assert.Equal(12, plan.Rows.Count);
            Assert.StartsWith("c.workflow: 읽지 못해 건너뛴다.", Assert.Single(plan.Notes));
            Assert.Contains("EQ01_STATUS", File.ReadAllText(InFolder("a.workflow")));

            // 미리 보는 동안 바뀐 파일은 건드리지 않는다.
            var old = File.ReadAllBytes(InFolder("a.workflow"));
            File.WriteAllText(InFolder("t.expect.yaml"), "expectations:\n  - then: EQ01_STATUS.MODE = 2\n");
            var report = plan.Apply(InFolder("backup"));
            Assert.Equal(new[] { InFolder("a.workflow") }, report.Written);
            Assert.Contains("파일이 바뀌어", Assert.Single(report.Problems));
            Assert.Equal(old, File.ReadAllBytes(InFolder("backup/a.workflow")));
            Assert.Equal("LOT_START_REQ", WorkflowModel.Load(InFolder("a.workflow")).Trigger.Tag);
            Assert.Contains("EQ01_STATUS.MODE = 2", File.ReadAllText(InFolder("t.expect.yaml")));

            Plan().Apply(InFolder("backup2"));
            Assert.Equal("expectations:\n  - then: EQ_STATUS.MODE = 2\n", File.ReadAllText(InFolder("t.expect.yaml")));
            Assert.Empty(Plan().Files);
        }
    }
}
