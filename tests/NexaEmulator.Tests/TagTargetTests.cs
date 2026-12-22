using System;
using System.Linq;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>태그 표의 항목을 노드·트리거에 넣기.</summary>
    public class TagTargetTests
    {
        private readonly TagCatalog _catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, null);
        private readonly WorkflowModel _model = new WorkflowModel("w", "w");

        private NodeModel Add(string type, params (string Name, string Text)[] values)
        {
            var node = _model.AddNode(EmulatorNodeTypes.Find(type)!, 0, 0);
            foreach (var (name, text) in values) node.SetText(node.Type!.Properties.Single(p => p.Name == name), text);
            return node;
        }

        private string? Put(NodeModel? node, string text, string tag, string value = "")
        {
            var names = tag.Split('.');
            var block = _catalog.Blocks.Single(b => b.Name == names[0]);
            return TagTarget.Of(_model, node).Single(t => t.Text == text).Apply(block, block.FindItem(names[1])!, value);
        }

        [Fact]
        public void The_tag_and_the_item_of_the_selected_node_are_set()
        {
            var wait = Add("plc.wait", ("tag", "EQ_SIGNAL"), ("item", "BUSY"), ("value", "1"));
            wait.Label = "모드 기다리기";
            Assert.Equal("모드 기다리기의 태그를 바꿨다: EQ_STATUS.MODE", Put(wait, "고른 노드의 태그로", "EQ_STATUS.MODE"));
            Assert.Equal(("EQ_STATUS", "MODE", "1"), (wait.GetText("tag"), wait.GetText("item"), wait.GetText("value")));
            Assert.Null(Put(wait, "고른 노드의 태그로", "EQ_STATUS.MODE"));

            // 태그가 둘인 노드는 어느 태그인지 고른다.
            var copy = Add("plc.copy", ("fromTag", "EQ_SIGNAL"), ("tag", "EQ_SIGNAL"));
            Put(copy, "고른 노드의 읽을 태그로", "EQ_STATUS.MODE");
            Assert.Equal(("EQ_STATUS", "MODE", "EQ_SIGNAL", ""), (copy.GetText("fromTag"), copy.GetText("fromItem"), copy.GetText("tag"), copy.GetText("item")));
            Put(copy, "고른 노드의 쓸 태그로", "EQ_STATUS.ALARM_CODE");
            Assert.Equal(("EQ_STATUS", "MODE", "EQ_STATUS", "ALARM_CODE"), (copy.GetText("fromTag"), copy.GetText("fromItem"), copy.GetText("tag"), copy.GetText("item")));
        }

        [Fact]
        public void A_node_that_writes_a_list_gets_only_the_block()
        {
            var write = Add("plc.write", ("tag", "EQ_STATUS"), ("writes", "RESULT = 1\nREPLY = 1"));
            Assert.Contains("항목은 목록에 적은 그대로", Put(write, "고른 노드의 태그로", "LOT_START_REPLY.RESULT"));
            Assert.Equal(("LOT_START_REPLY", ""), (write.GetText("tag"), write.GetText("item")));
        }

        [Fact]
        public void Conditions_are_added_after_the_ones_that_are_there()
        {
            var check = Add("plc.check", ("tag", "EQ_SIGNAL"), ("item", "BUSY"), ("value", "0"), ("also", "EQ_STATUS.ALARM_CODE != 3"));
            Assert.EndsWith("의 함께 볼 조건에 더했다: EQ_STATUS.MODE = 1", Put(check, "고른 노드의 함께 볼 조건에 더하기", "EQ_STATUS.MODE", "1"));
            Assert.Equal("EQ_STATUS.ALARM_CODE != 3; EQ_STATUS.MODE = 1", check.GetText("also"));
            Assert.Null(Put(check, "고른 노드의 함께 볼 조건에 더하기", "EQ_STATUS.MODE", "1"));

            _model.Trigger = new TriggerSpec { Kind = TriggerKind.Write, Tag = "LOT_START_REQ", Item = "REQ", Value = "1" };
            var before = _model.Trigger;
            Put(null, "트리거의 함께 볼 조건에 더하기", "EQ_STATUS.MODE", "2");
            Assert.Equal("EQ_STATUS.MODE = 2", _model.Trigger.Also);
            Assert.NotSame(before, _model.Trigger);
            Assert.Null(before.Also);

            // 조건을 나누는 글자가 든 값은 넣지 않고 까닭을 말한다.
            Assert.Contains(";", Assert.Throws<FormatException>(() => Put(check, "고른 노드의 함께 볼 조건에 더하기", "EQ_STATUS.MODE", "a;b")).Message);
            Assert.Equal("EQ_STATUS.ALARM_CODE != 3; EQ_STATUS.MODE = 1", check.GetText("also"));
        }

        [Fact]
        public void What_cannot_be_done_says_why()
        {
            string[] Lines(WorkflowModel? model, NodeModel? node) =>
                TagTarget.Of(model, node).Select(t => (t.CanApply ? "" : "x ") + t.Text + " | " + t.Where).ToArray();

            Assert.All(Lines(null, null), l => Assert.EndsWith("연 워크플로우 없음", l));
            Assert.Equal(new[]
            {
                "x 고른 노드의 태그로 | 고른 노드 없음",
                "x 고른 노드의 함께 볼 조건에 더하기 | 고른 노드 없음",
                "x 트리거의 함께 볼 조건에 더하기 | 쓰기 트리거가 아님",
            }, Lines(_model, null));

            var log = Add("log");
            Assert.Equal("x 고른 노드의 태그로 | " + log.Id + "에는 태그 칸이 없음", Lines(_model, log)[0]);
            var repeat = Add("flow.repeat");
            Assert.Equal("고른 노드의 돌 때마다 먼저 볼 조건에 더하기 | " + repeat.Id, Lines(_model, repeat)[1]);
            Assert.Throws<InvalidOperationException>(() => TagTarget.Of(_model, log)[0].Apply(_catalog.Blocks[0], _catalog.Blocks[0].Items[0], ""));
        }
    }
}
