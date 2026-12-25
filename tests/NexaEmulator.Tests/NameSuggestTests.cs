using System;
using System.IO;
using System.Linq;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>없는 이름의 제안, 편집용 태그 목록, 이름만 바꾸기, 칸 아래 경고.</summary>
    public class NameSuggestTests
    {
        private static readonly string[] Names =
        {
            "LOT_START_REQ", "LOT_START_REPLY", "LOT_END_REQ", "EQ_STATUS", "EQ_SIGNAL", "PORT_CARR_ID_01_BLOCK", "PORT_CARR_ID_02_BLOCK", "QTY",
        };

        [Theory]
        [InlineData("lot-start req", "LOT_START_REQ")]            // 구분 글자와 대소문자만 다름
        [InlineData("LOT_STRAT_REQ", "LOT_START_REQ")]            // 이웃 글자 자리바꿈
        [InlineData("EQ01_STATUS", "EQ_STATUS")]                  // 두 글자 더함
        [InlineData("PORT_CARR_ID_03_BLOCK", "PORT_CARR_ID_01_BLOCK,PORT_CARR_ID_02_BLOCK")]
        [InlineData("REQ_START_LOT", "LOT_START_REQ,LOT_START_REPLY,LOT_END_REQ")] // 단어 순서만 다름, 절반 넘게 겹침
        [InlineData("QTX", "QTY")]
        [InlineData("ABC", "")]                                   // 짧은 이름은 한 글자까지만
        [InlineData("TEMPERATURE", "")]
        [InlineData("", "")]
        public void Close_names_come_nearest_first(string name, string expected) =>
            Assert.Equal(expected, string.Join(",", NameSuggest.Find(name, Names)));

        [Theory]
        [InlineData("", "", 0)]
        [InlineData("ABC", "", 3)]
        [InlineData("ABC", "ACB", 1)]
        [InlineData("KITTEN", "SITTING", 3)]
        public void Distance_counts_swaps_as_one(string a, string b, int expected) => Assert.Equal(expected, NameSuggest.Distance(a, b));

        private static TagCatalog MapOnly() => TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, null);

        [Fact]
        public void Missing_names_are_reported_with_suggestions_and_where_the_item_is()
        {
            var model = new WorkflowModel("w", "w");
            model.Trigger = new TriggerSpec { Kind = TriggerKind.Write, Tag = "LOT_START_REQQ", Item = "REQ", Value = "1" };
            var check = model.AddNode(EmulatorNodeTypes.Find("plc.check")!, 0, 0);
            var info = check.Type!.Properties.ToDictionary(p => p.Name);
            check.SetText(info["tag"], "LOT_START_REPLY");
            check.SetText(info["item"], "QTY");
            check.SetText(info["value"], "{LOT_STRAT_REQ.QTY+1}");
            check.SetText(info["also"], "EQ_STATUS.MOED = 1; EQSTATUS.RUN = 0");

            var problems = model.FindTagProblems(MapOnly());
            Assert.Equal(new[]
            {
                "트리거: 태그(블록) 'LOT_START_REQQ'가 없다. 혹시 LOT_START_REQ?",
                "노드 check1: 블록 LOT_START_REPLY에 항목 'QTY'가 없다. 같은 이름의 항목이 LOT_START_REQ에 있다.",
                "노드 check1 값: {LOT_STRAT_REQ.QTY+1}의 태그(블록) 'LOT_STRAT_REQ'가 없다. 혹시 LOT_START_REQ?",
                "노드 check1 함께 볼 조건: EQ_STATUS.MOED = 1의 블록 EQ_STATUS에 항목 'MOED'가 없다. 혹시 MODE?",
                "노드 check1 함께 볼 조건: EQSTATUS.RUN = 0의 태그(블록) 'EQSTATUS'가 없다. 혹시 EQ_STATUS?",
            }, problems.Select(p => p.ToString()));
            Assert.Equal(problems.Select(p => p.ToString()), model.CheckTags(MapOnly()));
            Assert.Equal(new[] { (null, "tag"), ("check1", "item"), ("check1", "value"), ("check1", "also"), ("check1", "also") },
                problems.Select(p => (p.NodeId, p.Property!)));

            // 칸 아래 경고: 없는 이름만 바꾼 글을 넣는다.
            var value = Assert.Single(FieldWarning.For(problems, "value", check.GetText("value")));
            Assert.Equal("{LOT_START_REQ.QTY+1}", Assert.Single(value.Fixes).Value);
            var also = FieldWarning.For(problems, "also", check.GetText("also"));
            Assert.Equal(new[] { "EQ_STATUS.MODE = 1; EQSTATUS.RUN = 0", "EQ_STATUS.MOED = 1; EQ_STATUS.RUN = 0" }, also.Select(w => Assert.Single(w.Fixes).Value));
            Assert.Equal(new[] { "LOT_START_REQ" }, FieldWarning.For(problems.Where(p => p.NodeId is null), "tag", "LOT_START_REQQ").Single().Fixes.Select(f => f.Value));
        }

        /// <summary>
        /// 8B 모델은 블록이 REQUEST_PORT_STATE_BLOCK, 항목이 REQUEST_PORT_STATE인 신호의 tag에 항목 이름과 "블록.항목"을 번갈아 적으며 40단계를 다 썼다.
        /// 경고는 "혹시 REQUEST_PORT_STATE_BLOCK?"뿐이라 item도 고쳐야 한다는 것을 알 수 없었다.
        /// </summary>
        [Theory]
        [InlineData("REQUEST_PORT_STATE", "STATE", "태그(블록) 'REQUEST_PORT_STATE'가 없다. \"tag\": \"REQUEST_PORT_STATE_BLOCK\", \"item\": \"REQUEST_PORT_STATE\"로 적는다")]
        [InlineData("REQUEST_PORT_STATE_BLOCK.REQUEST_PORT_STATE", "", "태그(블록) 'REQUEST_PORT_STATE_BLOCK.REQUEST_PORT_STATE'가 없다. \"tag\": \"REQUEST_PORT_STATE_BLOCK\", \"item\": \"REQUEST_PORT_STATE\"로 적는다")]
        [InlineData("REQUEST_PORT_STATE_BLOCK", "STATE", "블록 REQUEST_PORT_STATE_BLOCK에 항목 'STATE'가 없다. 이 블록의 항목은 REQUEST_PORT_STATE 하나다. \"tag\": \"REQUEST_PORT_STATE_BLOCK\", \"item\": \"REQUEST_PORT_STATE\"로 적는다")]
        [InlineData("REQUEST_PORT_STAT_BLOCK", "", "태그(블록) 'REQUEST_PORT_STAT_BLOCK'가 없다. 혹시 REQUEST_PORT_STATE_BLOCK")]
        public void A_name_in_the_wrong_place_says_where_it_belongs(string tag, string item, string expected)
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("scenario", "UNLOADER_MAP.xml"), null, null);
            var model = new WorkflowModel("w", "w") { Trigger = new TriggerSpec { Kind = TriggerKind.Write, Tag = tag, Item = item, Value = "3" } };
            Assert.StartsWith("트리거: " + expected, Assert.Single(model.CheckTags(catalog)));
        }

        /// <summary>
        /// 8B 모델은 "포트 상태 요청"을 PORT_STATUS로 적었다. 경고는 없다고만 했고, 모델은 같은 이름을 여러 번 다시 찾기만 했다.
        /// 창의 "비슷한 이름으로 채우기"가 쓰는 목록에는 넣지 않는다.
        /// </summary>
        [Theory]
        [InlineData("PORT_STATUS", "REQUEST_PORT_STATE_BLOCK(")]
        [InlineData("port_status_request", " MAP에서 'port_status_request'로 찾은 블록: REQUEST_PORT_STATE_BLOCK(")]
        [InlineData("STATUS", null)] // 너무 많다
        [InlineData("NO_SUCH_THING", null)]
        public void A_name_that_is_not_alike_names_the_blocks_the_search_finds(string tag, string? expected)
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("scenario", "UNLOADER_MAP.xml"), null, null);
            var missing = catalog.MissingBlock(tag);
            Assert.Empty(missing.Suggestions);
            if (expected is null) Assert.Equal(string.Empty, missing.Hint);
            else Assert.Contains(expected, missing.Hint);

            var model = new WorkflowModel("w", "w") { Trigger = new TriggerSpec { Kind = TriggerKind.Write, Tag = tag, Item = "REQ", Value = "3" } };
            Assert.Equal("트리거: 태그(블록) '" + tag + "'가 없다." + missing.Hint, Assert.Single(model.CheckTags(catalog)));
        }

        /// <summary>
        /// 목록과 조건의 경고는 그대로 옮겨 적을 글을 보인다. 8B 모델은 "블록.항목"으로 적으라는 말에 REQUEST_PORT_STATE_BLOCK.REQUEST_PORT_STATE.STATE처럼 뒤에 더 붙였다.
        /// </summary>
        [Theory]
        [InlineData("plc.write", "writes", "PORT_MOVE_REQUEST_01.STATE = 1", "이렇게 적는다: PORT_MOVE_REQUEST_01_BLOCK.PORT_MOVE_REQUEST_01 = 1")]
        [InlineData("plc.write", "writes", "PORT_MOVE_REQUEST_01_BLOCK.PORT_MOVE_REQUEST_01.STATE = 1", "이 블록의 항목은 PORT_MOVE_REQUEST_01 하나다. 이렇게 적는다: PORT_MOVE_REQUEST_01_BLOCK.PORT_MOVE_REQUEST_01 = 1")]
        [InlineData("plc.check", "also", "PORT_MOVE_REQUEST_01.STATE != 0", "이렇게 적는다: PORT_MOVE_REQUEST_01_BLOCK.PORT_MOVE_REQUEST_01 ≠ 0")]
        [InlineData("plc.check", "value", "{PORT_MOVE_REQUEST_01.STATE}", "이렇게 적는다: {PORT_MOVE_REQUEST_01_BLOCK.PORT_MOVE_REQUEST_01}")]
        public void A_wrong_name_in_a_list_shows_the_text_to_write(string type, string property, string text, string expected)
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("scenario", "UNLOADER_MAP.xml"), null, null);
            var model = new WorkflowModel("w", "w");
            var node = model.AddNode(EmulatorNodeTypes.Find(type)!, 0, 0);
            node.SetText(node.Type!.Properties.Single(p => p.Name == property), text);
            if (type == "plc.check")
            {
                node.SetText(node.Type!.Properties.Single(p => p.Name == "tag"), "PORT_MOVE_REQUEST_01_BLOCK");
                node.SetText(node.Type!.Properties.Single(p => p.Name == "item"), "PORT_MOVE_REQUEST_01");
            }

            Assert.EndsWith(" " + expected, Assert.Single(model.CheckTags(catalog)));
        }

        /// <summary>항목이 여럿인 블록이라도 맞는 항목 뒤에 더 붙인 것은 알아본다.</summary>
        [Fact]
        public void Something_after_a_right_item_is_named()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, null);
            var missing = catalog.MissingItem(catalog.FindBlock("LOT_START_REQ")!, "LOT_START_REQ", "REQ.STATE");
            Assert.Equal(" 이렇게 적는다: LOT_START_REQ.REQ = 1", missing.HintInList(" = 1"));
            Assert.StartsWith(" \"fromTag\": \"LOT_START_REQ\", \"fromItem\": \"REQ\"로 적는다", missing.HintFor("fromTag", "fromItem"));
            Assert.Null(catalog.MissingItem(catalog.FindBlock("LOT_START_REQ")!, "LOT_START_REQ", "STATE.REQ").Meant);
        }

        [Theory]
        [InlineData("{A.X} {{A}} {A.X+1%} {B.X} { A.X - 2 }", "{NEW.X} {{A}} {NEW.X+1%} {B.X} {NEW.X - 2}")]
        [InlineData("{A.X-1}{$A}{A}", "{NEW.X-1}{$A}{NEW}")]
        [InlineData("A.X 그냥 글", "A.X 그냥 글")]
        [InlineData("{ B.X }", "{ B.X }")]                 // 바꿀 것이 없으면 글을 그대로
        [InlineData("{A.X", "{A.X")]                         // 읽지 못하는 글도 그대로
        public void Only_names_in_placeholders_are_renamed(string text, string expected) =>
            Assert.Equal(expected, ValueTemplate.Rewrite(text, (tag, item) => (tag == "A" ? "NEW" : tag, item)));

        [Fact]
        public void Only_names_in_conditions_are_renamed() =>
            Assert.Equal(" NEW.X  =  A ;\r\nNEW ge 3; $A = {NEW.X}; 이상한 글; B.X ≠ 1",
                ConditionList.Rewrite(" A.X  =  A ;\r\nA ge 3; $A = {A.X}; 이상한 글; B.X ≠ 1", (tag, item) => (tag == "A" ? "NEW" : tag, item)));

        [Fact]
        public void Editor_catalog_reads_the_files_again_only_when_they_change()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-catalog-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var map = Path.Combine(folder, "map.xml");
                var io = Path.Combine(folder, "io.json");
                var catalogs = new EditorCatalog();
                Assert.Null(catalogs.Get(map, null, null));
                Assert.NotNull(catalogs.Error);

                File.Copy(TestSupport.Sample("EQ01_PLC_MAP.xml"), map);
                var first = catalogs.Get(map, null, null);
                Assert.NotNull(first!.FindBlock("EQ_STATUS"));
                Assert.Null(catalogs.Error);
                Assert.Same(first, catalogs.Get(map, null, null));

                File.WriteAllText(map, File.ReadAllText(map).Replace("\"EQ_STATUS\"", "\"EQ_STATE_X\""));
                var second = catalogs.Get(map, null, null);
                Assert.NotNull(second!.FindBlock("EQ_STATE_X"));

                // IOConfig만 못 읽으면 MAP의 이름은 쓴다.
                File.WriteAllText(io, "{ 틀린 글");
                Assert.NotNull(catalogs.Get(map, io, null)!.FindBlock("EQ_STATE_X"));
                Assert.NotNull(catalogs.Error);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
