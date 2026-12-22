using System;
using System.IO;
using System.Linq;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>MAP에 없는 이름을 여러 파일에서 모아 한꺼번에 고치기.</summary>
    public sealed class NameFixesTests : IDisposable
    {
        private readonly TagCatalog _catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, null);
        private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "nexaemu-fixes-" + Guid.NewGuid().ToString("N"))).FullName;

        public void Dispose() => Directory.Delete(_folder, true);

        private string InFolder(string name) => Path.Combine(_folder, name);

        private void Save(string name, params (string Type, string Property, string Text)[] nodes)
        {
            var model = new WorkflowModel(name, name);
            foreach (var group in nodes.GroupBy(n => n.Type))
            {
                var node = model.AddNode(EmulatorNodeTypes.Find(group.Key)!, 0, 0);
                foreach (var (_, property, text) in group) node.SetText(node.Type!.Properties.Single(p => p.Name == property), text);
            }

            model.Save(InFolder(name + ".workflow"));
        }

        private NameFixes Read() => new NameFixes(Directory.GetFiles(_folder, "*.workflow").OrderBy(f => f), Directory.GetFiles(_folder, "*.expect.yaml"), d => true, _catalog);

        private static string Describe(NameFixes fixes) => string.Join(" | ", fixes.Find().Select(u => u.Text + " (" + string.Join(",", u.Files) + ")"));

        [Fact]
        public void Missing_names_are_collected_over_all_files_and_the_chosen_ones_are_changed()
        {
            Save("a", ("plc.write", "tag", "LOT_START_RPLY"), ("plc.write", "writes", "RESULT = {EQ_STATUS.MOD}\nREPLAY = 1"), ("log", "message", "{EQ_STATUS.MODE}"));
            Save("b", ("plc.wait", "tag", "LOT_START_RPLY"), ("plc.wait", "item", "REPLAY"), ("plc.wait", "value", "1"), ("log", "message", "{NOWHERE_{$p}.X}"));
            Save("c", ("log", "message", "{EQ_STATUS.MODE}"));
            File.WriteAllText(InFolder("t.expect.yaml"), "expectations:\n  - then: EQ_STATUS.MOD = 1 # 원격\n");
            File.WriteAllText(InFolder("x.workflow"), "{");

            var fixes = Read();
            Assert.StartsWith("x.workflow: ", Assert.Single(fixes.Notes));
            Assert.Equal("LOT_START_RPLY (a.workflow,b.workflow) | EQ_STATUS.MOD (a.workflow,t.expect.yaml) | NOWHERE_{$p} (b.workflow)", Describe(fixes));
            Assert.False(fixes.Plan().CanApply);

            var found = fixes.Find();
            Assert.Equal("LOT_START_REPLY", found[0].Suggestions[0]);
            Assert.Equal("MODE", found[1].Suggestions[0]);
            Assert.Empty(found[2].Suggestions);

            // 없는 이름은 고른 것으로 치지 않는다.
            Assert.Contains("없다", fixes.Choose(found[0], "LOT_START_REPLI"));
            Assert.False(fixes.Plan().CanApply);

            // 블록을 고르면 그 블록에 없는 항목이 이어서 나온다.
            Assert.Null(fixes.Choose(found[0], "LOT_START_REPLY"));
            Assert.Null(fixes.Choose(found[1], "MODE"));
            Assert.Equal("LOT_START_RPLY (a.workflow,b.workflow) | LOT_START_RPLY.REPLAY (a.workflow,b.workflow) | EQ_STATUS.MOD (a.workflow,t.expect.yaml) | NOWHERE_{$p} (b.workflow)", Describe(fixes));
            var item = fixes.Find()[1];
            Assert.Equal(("LOT_START_REPLY", "REPLY"), (item.Block, item.Suggestions[0]));
            Assert.Null(fixes.Choose(item, "REPLY"));

            var plan = fixes.Plan();
            Assert.Equal(new[] { "a.workflow", "b.workflow", "t.expect.yaml" }, plan.Files.Select(Path.GetFileName));
            Assert.Equal(3, plan.Apply(InFolder("backup")).Written.Count);
            var a = WorkflowModel.Load(InFolder("a.workflow"));
            Assert.Equal(("LOT_START_REPLY", "RESULT = {EQ_STATUS.MODE}\nREPLY = 1"), (a.Nodes[0].GetText("tag"), a.Nodes[0].GetText("writes")));
            var b = WorkflowModel.Load(InFolder("b.workflow"));
            Assert.Equal(("LOT_START_REPLY", "REPLY"), (b.Nodes[0].GetText("tag"), b.Nodes[0].GetText("item")));
            Assert.Equal("expectations:\n  - then: EQ_STATUS.MODE = 1 # 원격\n", File.ReadAllText(InFolder("t.expect.yaml")));
            Assert.Equal("NOWHERE_{$p} (b.workflow)", Describe(Read()));
        }

        [Fact]
        public void Sums_in_values_are_not_part_of_the_name()
        {
            Save("a", ("log", "message", "{EQ_STATUS.MOD+1%} {EQ_STATUS.MODE-1} {EQ_STATE.MOD+1}"));
            var fixes = Read();
            Assert.Equal("EQ_STATUS.MOD (a.workflow) | EQ_STATE (a.workflow)", Describe(fixes));
            foreach (var name in new[] { "MODE", "EQ_STATUS", "MODE" })
            {
                var use = fixes.Find().First(u => fixes.Choice(u) is null);
                Assert.Null(fixes.Choose(use, name));
            }

            fixes.Plan().Apply(InFolder("backup"));
            Assert.Equal("{EQ_STATUS.MODE+1%} {EQ_STATUS.MODE-1} {EQ_STATUS.MODE+1}", WorkflowModel.Load(InFolder("a.workflow")).Nodes[0].GetText("message"));
        }

        [Fact]
        public void A_choice_can_be_taken_back()
        {
            Save("a", ("plc.write", "tag", "EQ_STATE"), ("plc.write", "item", "MODE"), ("plc.write", "value", "1"));
            var fixes = Read();
            var use = Assert.Single(fixes.Find());
            fixes.Choose(use, "EQ_STATUS");
            Assert.True(fixes.Plan().CanApply);
            fixes.Choose(use, " ");
            Assert.False(fixes.Plan().CanApply);
            Assert.Single(fixes.Find());
        }

        [Fact]
        public void The_list_follows_the_chosen_block()
        {
            Save("a", ("plc.write", "tag", "LOT_START_RPLY"), ("plc.write", "writes", "REPLAY = 1\nRESULT = {EQ_STATUS.MOD}"));
            var list = new MissingNameList(Read(), _catalog);
            string Rows() => string.Join(" | ", list.Rows.Select(r => r.Text + "=" + r.Chosen + (r.Error is null ? string.Empty : "!")));
            Assert.Equal("LOT_START_RPLY= | EQ_STATUS.MOD=", Rows());

            var kept = list.Rows[1];
            kept.Chosen = "MODE";
            list.Rows[0].Chosen = "LOT_START_REPLY";
            Assert.Equal("LOT_START_RPLY=LOT_START_REPLY | LOT_START_RPLY.REPLAY= | EQ_STATUS.MOD=MODE", Rows());
            Assert.Same(kept, list.Rows[2]);
            Assert.Equal("LOT_START_REPLY", list.Rows[1].BlockSource!());

            // 블록을 다르게 고르면 적어 둔 항목을 새 블록에서 다시 보고, 없으면 쓰지 않는다.
            list.Rows[1].Chosen = "REPLY";
            Assert.Equal(3, list.ChosenCount);
            list.Rows[0].Chosen = "LOT_START_REQ";
            Assert.Equal("LOT_START_RPLY=LOT_START_REQ | LOT_START_RPLY.RESULT= | LOT_START_RPLY.REPLAY=REPLY! | EQ_STATUS.MOD=MODE", Rows());
            Assert.Equal(2, list.ChosenCount);
            Assert.Contains(list.Plan().Rows, r => r.Change.After == "REPLAY = 1\nRESULT = {EQ_STATUS.MODE}");

            // 비우면 처음으로 돌아가고, 제안으로 채우면 이어서 나온 항목까지 채운다.
            list.Rows[0].Chosen = "";
            Assert.Equal("LOT_START_RPLY= | EQ_STATUS.MOD=MODE", Rows());
            list.FillSuggestions();
            Assert.Equal("LOT_START_RPLY=LOT_START_REPLY | LOT_START_RPLY.REPLAY=REPLY | EQ_STATUS.MOD=MODE", Rows());
        }

        [Fact]
        public void The_samples_have_no_missing_names()
        {
            var fixes = new NameFixes(Directory.GetFiles(TestSupport.Sample("workflows", "EQ01_PLC"), "*.workflow"), new[] { TestSupport.Sample("emulator.expect.yaml") }, d => true, _catalog);
            Assert.Empty(fixes.Notes);
            Assert.Empty(fixes.Find());
        }
    }
}
