using System;
using System.Linq;
using NexaEmulator.Workflows;
using Xunit;

namespace NexaEmulator.Tests
{
    public class WorkflowHistoryTests
    {
        private static WorkflowModel Sample() =>
            WorkflowModel.Load(TestSupport.Sample("workflows", "EQ01_PLC", "lot-start-reply.workflow"));

        private static string Text(WorkflowModel model) => System.Text.Encoding.UTF8.GetString(model.Snapshot());

        [Fact]
        public void Undo_and_redo_walk_back_and_forth_through_changes_in_the_same_object()
        {
            var model = Sample();
            var start = Text(model);
            var history = new WorkflowHistory(model);
            Assert.False(history.CanUndo);

            var nodes = model.Nodes.Count;
            var added = model.AddNode(EmulatorNodeTypes.Find("delay")!, 900, 40);
            Assert.True(history.Record(model));
            var afterAdd = Text(model);

            model.Edges.Add(new EdgeModel(model.NewEdgeId(), model.Nodes[0].Id, model.Nodes[0].OutputPorts[0], added.Id));
            Assert.True(history.Record(model));
            var afterEdge = Text(model);

            var nodesList = model.Nodes;
            Assert.True(history.Undo(model));
            Assert.Same(nodesList, model.Nodes);
            Assert.Equal(afterAdd, Text(model));
            Assert.True(history.Undo(model));
            Assert.Equal(start, Text(model));
            Assert.Equal(nodes, model.Nodes.Count);
            Assert.False(history.Undo(model));

            Assert.True(history.Redo(model));
            Assert.True(history.Redo(model));
            Assert.Equal(afterEdge, Text(model));
            Assert.False(history.Redo(model));
        }

        [Fact]
        public void Unchanged_records_are_ignored_and_a_new_change_drops_the_redo_steps()
        {
            var model = Sample();
            var history = new WorkflowHistory(model);
            Assert.False(history.Record(model));

            model.Name = "A";
            history.Record(model);
            model.Name = "B";
            history.Record(model);
            history.Undo(model);
            Assert.Equal("A", model.Name);
            Assert.True(history.CanRedo);

            model.Name = "C";
            history.Record(model);
            Assert.False(history.CanRedo);
            Assert.Equal(3, history.Count);
            history.Undo(model);
            Assert.Equal("A", model.Name);
        }

        [Fact]
        public void Typing_with_the_same_key_merges_into_one_step_until_undo_or_save()
        {
            var model = Sample();
            var original = model.Name;
            var history = new WorkflowHistory(model);
            foreach (var name in new[] { "L", "LO", "LOT" })
            {
                model.Name = name;
                history.Record(model, "name");
            }

            Assert.Equal(2, history.Count);
            Assert.False(history.IsAtSaved);

            // 지워서 처음과 같아지면 합친 단계가 없어지고 저장한 내용과 같다.
            model.Name = original;
            Assert.True(history.Record(model, "name"));
            Assert.Equal(1, history.Count);
            Assert.True(history.IsAtSaved);

            foreach (var name in new[] { "L", "LO", "LOT" })
            {
                model.Name = name;
                history.Record(model, "name");
            }

            history.Undo(model);
            Assert.Equal(original, model.Name);
            history.Redo(model);
            Assert.Equal("LOT", model.Name);

            // 되돌리기·다시 하기 뒤에는 합치지 않는다(앞 단계를 덮어쓰면 안 된다).
            model.Name = "LOT2";
            history.Record(model, "name");
            Assert.Equal(3, history.Count);

            history.MarkSaved();
            model.Name = "LOT23";
            history.Record(model, "name");
            Assert.Equal(4, history.Count);
            history.Undo(model);
            Assert.True(history.IsAtSaved);
            Assert.Equal("LOT2", model.Name);
        }

        [Fact]
        public void Saved_position_is_tracked_and_lost_when_its_redo_branch_is_dropped()
        {
            var model = Sample();
            var history = new WorkflowHistory(model);
            Assert.True(history.IsAtSaved);
            model.Name = "A";
            history.Record(model);
            Assert.False(history.IsAtSaved);
            history.Undo(model);
            Assert.True(history.IsAtSaved);

            history.Redo(model);
            history.MarkSaved();
            history.Undo(model);
            model.Name = "B";
            history.Record(model);
            Assert.False(history.IsAtSaved);
            history.Undo(model);
            Assert.False(history.IsAtSaved);
        }

        [Fact]
        public void Old_steps_beyond_the_limit_are_dropped()
        {
            var model = Sample();
            var history = new WorkflowHistory(model, limit: 3);
            for (var i = 0; i < 5; i++)
            {
                model.Name = "N" + i;
                history.Record(model);
            }

            Assert.Equal(3, history.Count);
            Assert.True(history.Undo(model));
            Assert.True(history.Undo(model));
            Assert.False(history.Undo(model));
            Assert.Equal("N2", model.Name);
            Assert.False(history.IsAtSaved);
        }

        [Fact]
        public void Pasted_node_copies_type_properties_and_label_without_edges()
        {
            var model = Sample();
            var source = model.Nodes.First(n => n.TypeId == "plc.write");
            source.Label = "응답 쓰기";
            var edges = model.Edges.Count;

            var copy = model.PasteNode(source, source.X, source.Y);
            Assert.NotEqual(source.Id, copy.Id);
            Assert.Equal(source.TypeId, copy.TypeId);
            Assert.Equal("응답 쓰기", copy.Label);
            Assert.Equal(source.Properties.Keys.OrderBy(k => k), copy.Properties.Keys.OrderBy(k => k));
            foreach (var key in source.Properties.Keys) Assert.Equal(source.GetText(key), copy.GetText(key));
            Assert.Equal(edges, model.Edges.Count);
            Assert.Equal(source.X + 30, copy.X);
            Assert.Equal(source.Y + 30, copy.Y);

            // 복사본을 고쳐도 원본은 그대로다.
            var property = copy.Type!.Properties.First(p => p.Name == "value");
            copy.SetText(property, "77");
            Assert.NotEqual("77", source.GetText("value"));

            // 다른 워크플로우에도 붙일 수 있고, 붙인 뒤 저장·읽기가 된다.
            var other = new WorkflowModel("other", "other");
            var pasted = other.PasteNode(source, 40, 40);
            Assert.Equal("write1", pasted.Id);
            var (_, errors) = other.Compile();
            Assert.Empty(errors);
            var restored = new WorkflowModel("x", "x");
            restored.Restore(other.Snapshot());
            Assert.Equal("응답 쓰기", restored.FindNode("write1")!.Label);
        }
    }
}
