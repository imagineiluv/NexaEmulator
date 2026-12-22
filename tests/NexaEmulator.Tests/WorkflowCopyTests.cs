using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>번호 바꿔 복제: 01 → 02로 이름·id·블록 이름을 바꾼 사본.</summary>
    public sealed class WorkflowCopyTests : IDisposable
    {
        private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "nexaemu-copy-" + Guid.NewGuid().ToString("N"))).FullName;
        private readonly TagCatalog _catalog;

        public WorkflowCopyTests()
        {
            var sample = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, null).Blocks.First(b => !b.IsBitDevice);
            PlcItem Item(string name) => new PlcItem(name, 0, -1, 1, ItemRepresentation.I);
            var head = 0;
            PlcBlock Block(string name, params string[] items) => new PlcBlock(name, sample.Device, head += 10, 1, items.Select(Item));
            _catalog = new TagCatalog(new[]
            {
                Block("PORT_REQ_01_BLOCK", "REQ", "PORT_REQ_01"), Block("PORT_REQ_02_BLOCK", "REQ", "PORT_REQ_02"), Block("PORT_REQ_03_BLOCK", "REQ"),
                Block("PORT_REPLY_01_BLOCK", "REPLY", "LOT_01", "LOT_02"), Block("PORT_REPLY_02_BLOCK", "REPLY", "LOT_01", "LOT_02"),
                Block("SIGNALS", "READY_01", "READY_02", "BUSY"),
            }, new IoTag[0]);
        }

        public void Dispose() => Directory.Delete(_folder, true);

        private static NodeModel Add(WorkflowModel model, string type, params (string Name, string Text)[] values)
        {
            var node = model.AddNode(EmulatorNodeTypes.Find(type)!, 0, 0);
            foreach (var (name, text) in values) node.SetText(node.Type!.Properties.Single(p => p.Name == name), text);
            return node;
        }

        private static WorkflowModel Port01()
        {
            var model = new WorkflowModel("port01-move", "포트 01 이동")
            {
                Trigger = new TriggerSpec { Kind = TriggerKind.Write, Tag = "PORT_REQ_01_BLOCK", Item = "PORT_REQ_01", Value = "1", Also = "SIGNALS.READY_01 = 1; SIGNALS.BUSY = 0" },
            };
            Add(model, "plc.write", ("tag", "PORT_REPLY_01_BLOCK"), ("writes", "LOT_01 = {PORT_REQ_01_BLOCK.PORT_REQ_01+1}\nREPLY = 1"));
            Add(model, "log", ("message", "포트 01: {SIGNALS.READY_01}, 1010"));
            Add(model, "flow.call", ("workflow", "port01-end"), ("args", "port = 01"));
            return model;
        }

        private WorkflowEntry Entry(string id) => new WorkflowEntry(Path.Combine(_folder, id + ".workflow"), new WorkflowModel(id, id), null, new string[0], new string[0]);

        private RenamePlan Create(WorkflowModel model, string from, string to, params string[] others) =>
            WorkflowCopy.Create(model, Path.Combine(_folder, "port01-move.workflow"), from, to, _catalog, others.Append(model.Id).Select(Entry).ToList());

        [Theory]
        [InlineData("PORT_01_STATE", "01", "02", "PORT_02_STATE")]
        [InlineData("P101_010_01", "01", "02", "P101_010_02")]
        [InlineData("PORT_{$p01}_01", "01", "02", "PORT_{$p01}_02")]
        [InlineData("port01-move", "PORT01", "PORT02", "port02-move")]
        [InlineData("L1_PORT1", "PORT1", "PORT12", "L1_PORT12")]
        [InlineData("LEFT_REQ", "LEFT", "RIGHT", "RIGHT_REQ")]
        [InlineData("STATE", "01", "02", "STATE")]
        public void Only_whole_numbers_outside_variables_are_replaced(string text, string from, string to, string expected) =>
            Assert.Equal(expected, WorkflowCopy.Replace(text, from, to));

        [Fact]
        public void The_copy_has_its_own_name_id_file_and_blocks()
        {
            var source = Port01();
            var before = source.Snapshot();
            var plan = Create(source, "01", "02", "port01-end", "port02-end");
            Assert.Null(plan.Problem);
            Assert.Equal(before, source.Snapshot());

            var path = Assert.Single(plan.Apply(_folder).Written);
            Assert.Equal("port02-move.workflow", Path.GetFileName(path));
            var copy = WorkflowModel.Load(path);
            Assert.Equal(("port02-move", "포트 02 이동"), (copy.Id, copy.Name));
            // 항목은 바꾼 이름이라야 맞을 때만 바꾼다: 블록과 이름이 같은 항목, 한 블록에 포트마다 있는 항목.
            Assert.Equal(("PORT_REQ_02_BLOCK", "PORT_REQ_02", "SIGNALS.READY_02 = 1; SIGNALS.BUSY = 0"), (copy.Trigger.Tag, copy.Trigger.Item, copy.Trigger.Also));
            Assert.Equal(("PORT_REPLY_02_BLOCK", "LOT_01 = {PORT_REQ_02_BLOCK.PORT_REQ_02+1}\nREPLY = 1"), (copy.Nodes[0].GetText("tag"), copy.Nodes[0].GetText("writes")));
            Assert.Equal("포트 01: {SIGNALS.READY_02}, 1010", copy.Nodes[1].GetText("message"));
            Assert.Equal(("port02-end", "port = 01"), (copy.Nodes[2].GetText("workflow"), copy.Nodes[2].GetText("args")));

            Assert.Equal(new[] { "이름: 포트 01 이동 → 포트 02 이동", "id: port01-move → port02-move" }, plan.Rows.Take(2).Select(r => r.Change.ToString()));
            Assert.Contains("모두 MAP에 있다", plan.Summary);
            Assert.Equal(3, plan.Notes.Count);
            Assert.Contains(plan.Notes, n => n.Contains("'port = 01'은 그대로"));

            // 같은 사본을 또 만들지 않는다.
            Assert.Contains("파일이 이미 있다", Create(source, "01", "02").Problem);
            Assert.Contains("파일이 생겨", Assert.Single(plan.Apply(_folder).Problems));
        }

        [Fact]
        public void Names_missing_from_the_map_are_shown_but_do_not_stop()
        {
            var plan = Create(Port01(), "01", "03");
            Assert.True(plan.CanApply);
            Assert.Contains(plan.Notes, n => n.Contains("PORT_REPLY_03_BLOCK"));
            Assert.Contains("맞지 않는 이름이나 값이", plan.Summary);
        }

        [Theory]
        [InlineData("", "02", "바꿀 글과 새 글을")]
        [InlineData("01", "01", "같다")]
        [InlineData("01", "0/2", "쓸 수 없다")]
        [InlineData("07", "08", "든 블록 이름이 없다")]
        [InlineData("01", "02", "이미 있다")]
        public void What_cannot_be_copied_says_why(string from, string to, string problem)
        {
            var plan = Create(Port01(), from, to, "port02-move");
            Assert.False(plan.CanApply);
            Assert.Contains(problem, plan.Problem);
        }

        [Fact]
        public void A_name_without_the_number_gets_it_at_the_end()
        {
            var model = new WorkflowModel("move", "이동");
            Add(model, "plc.write", ("tag", "PORT_REQ_01_BLOCK"), ("item", "REQ"), ("value", "1"));
            var plan = WorkflowCopy.Create(model, Path.Combine(_folder, "move.workflow"), "01", "02", _catalog, new[] { Entry("move") });
            Assert.Equal(new[] { "이름: 이동 → 이동 (02)", "id: move → move-02" }, plan.Rows.Take(2).Select(r => r.Change.ToString()));
            Assert.Equal("move-02.workflow", Path.GetFileName(plan.Files.Single()));
        }

        [Fact]
        public void The_next_free_number_in_the_map_is_suggested()
        {
            (string, string) Suggest(WorkflowModel model, params string[] others) =>
                WorkflowCopy.Suggest(model, Path.Combine(_folder, model.Id + ".workflow"), _catalog, others.Append(model.Id).Select(Entry).ToList());
            var model = new WorkflowModel("port01", "포트 01");
            Add(model, "plc.write", ("tag", "PORT_REQ_01_BLOCK"), ("item", "REQ"), ("value", "1"));
            Assert.Equal(("01", "02"), Suggest(model));
            Assert.Equal(("01", "03"), Suggest(model, "port02"));
            Assert.Equal(("01", "02"), Suggest(model, "port02", "port03"));
            Assert.Equal((string.Empty, string.Empty), Suggest(new WorkflowModel("x", "x")));
        }
    }
}
