using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using Xunit;
using NexaOps.Common.Workflows;

namespace NexaEmulator.Tests
{
    /// <summary>축약형 워크플로우: 빠진 것을 채우고, 납작한 모양과 글로 적은 연결을 받고, 틀린 곳은 이유를 적어 거절한다.</summary>
    public class CompactWorkflowTests
    {
        /// <summary>samples\workflows\EQ01_PLC\lot-start-reply.workflow와 같은 워크플로우를 납작한 축약형으로 적은 것.</summary>
        private const string FlatLotStartReply = @"{
  ""id"": ""lot-start-reply"",
  ""name"": ""LOT 시작 요청 응답"",
  ""trigger"": { ""on"": ""write"", ""tag"": ""LOT_START_REQ"", ""item"": ""REQ"", ""value"": ""1"" },
  ""nodes"": [
    { ""id"": ""check1"", ""typeId"": ""plc.check"", ""label"": ""수량 확인"", ""properties"": { ""tag"": ""LOT_START_REQ"", ""item"": ""QTY"", ""op"": ""gt"", ""value"": ""0"" } },
    { ""id"": ""ok"", ""typeId"": ""plc.write"", ""properties"": { ""tag"": ""LOT_START_REPLY"", ""item"": ""RESULT"", ""value"": ""1"" } },
    { ""id"": ""ng"", ""type"": ""plc.write"", ""properties"": { ""tag"": ""LOT_START_REPLY"", ""item"": ""RESULT"", ""value"": ""2"" } },
    { ""id"": ""reply_on"", ""typeId"": ""plc.write"", ""joinPolicy"": ""any"", ""properties"": { ""tag"": ""LOT_START_REPLY"", ""item"": ""REPLY"", ""value"": ""1"" } },
    { ""id"": ""wait_req_off"", ""typeId"": ""plc.wait"", ""properties"": { ""tag"": ""LOT_START_REQ"", ""item"": ""REQ"", ""op"": ""eq"", ""value"": ""0"", ""timeoutMs"": 5000 } },
    { ""id"": ""log_timeout"", ""typeId"": ""log"", ""properties"": { ""message"": ""클라이언트가 5초 안에 REQ를 내리지 않았다. 응답을 내린다."" } },
    { ""id"": ""reply_off"", ""typeId"": ""plc.write"", ""joinPolicy"": ""any"", ""properties"": { ""tag"": ""LOT_START_REPLY"", ""value"": ""0,0"" } }
  ],
  ""edges"": [
    ""check1.true -> ok -> reply_on"",
    ""check1.false -> ng -> reply_on -> wait_req_off"",
    ""wait_req_off.matched -> reply_off"",
    { ""from"": ""wait_req_off.timeout"", ""to"": ""log_timeout"" },
    { ""from"": { ""nodeId"": ""log_timeout"" }, ""to"": { ""nodeId"": ""reply_off"" } }
  ]
}";

        private static TagCatalog SampleCatalog() => TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, "EQ01_PLC");

        private static WorkflowModel Parse(string json, string source = "compact.workflow") => WorkflowModel.Parse(Encoding.UTF8.GetBytes(json), source);

        private static string ErrorOf(string json) => Assert.Throws<InvalidDataException>(() => Parse(json)).Message;

        [Fact]
        public void Flat_compact_form_reads_as_the_same_workflow_as_the_full_sample()
        {
            var full = WorkflowModel.Load(TestSupport.Sample("workflows", "EQ01_PLC", "lot-start-reply.workflow"));
            var compact = Parse(FlatLotStartReply);

            Assert.Equal(full.Id, compact.Id);
            Assert.Equal(full.Name, compact.Name);
            Assert.Equal(full.Trigger.Describe(), compact.Trigger.Describe());
            Assert.False(compact.Trigger.AnySource);
            Assert.Equal(full.Nodes.Select(n => n.Id + ":" + n.TypeId + ":" + n.JoinPolicy + ":" + n.Summary()),
                compact.Nodes.Select(n => n.Id + ":" + n.TypeId + ":" + n.JoinPolicy + ":" + n.Summary()));
            Assert.Equal(full.Edges.Select(e => e.ToString()).OrderBy(e => e, StringComparer.Ordinal),
                compact.Edges.Select(e => e.ToString()).OrderBy(e => e, StringComparer.Ordinal));
            Assert.Equal(Enumerable.Range(1, 8).Select(i => "e" + i), compact.Edges.Select(e => e.Id).OrderBy(i => int.Parse(i.Substring(1))));
            Assert.Equal("수량 확인", compact.Nodes[0].Label);
            Assert.All(compact.Nodes, n => Assert.True(n.X > 0, n.Id + ": 위치가 없으면 자동 배치한다"));

            var (compiled, errors) = compact.Compile();
            Assert.True(compiled != null, string.Join(" / ", errors));
            Assert.Empty(compact.CheckTags(SampleCatalog()));
        }

        /// <summary>8B 모델은 노드 하나짜리에 "answer -> end"를 적고, 노드 'end'가 없다는 오류에 plc.end 노드를 넣었다 뺐다 하며 헤맸다.</summary>
        [Theory]
        [InlineData("\"answer -> end\"", "")]
        [InlineData("\"start -> answer -> 끝\"", "")]
        [InlineData("{ \"from\": \"answer\", \"to\": \"end\" }", "")]
        [InlineData("\"trigger -> answer\", \"answer -> check\", \"check.true -> clear -> end\", \"check.false -> end\"", "answer.out -> check, check.true -> clear")]
        public void Start_and_end_need_no_node(string edges, string expected)
        {
            var model = Parse(EndsWith(edges));
            Assert.Equal(expected, string.Join(", ", model.Edges.Select(e => e.FromNode + "." + e.FromPort + " -> " + e.ToNode)));
            var (compiled, errors) = Parse(EndsWith(edges, connected: expected.Length > 0)).Compile();
            Assert.True(compiled != null, string.Join(" / ", errors));
        }

        /// <summary>
        /// 8B 모델은 기다린 뒤 앞의 노드로 되돌아가게 잇고, "directed cycle"이라는 오류에 다른 연결을 지웠다 다시 넣기를 되풀이했다.
        /// "새 노드를 만들라"는 말에도 그랬으므로, 오류에 적힌 노드와 연결을 그대로 옮기면 돌아야 한다.
        /// </summary>
        [Theory]
        [InlineData("\"answer -> check\", \"check.true -> clear\", \"check.false -> answer\"", "\"check.false -> answer\"", "\"check.false -> reset\"")]
        [InlineData("\"answer -> check\", \"check.true -> answer\", \"check.false -> clear\", \"clear.out -> answer\"", "\"check.true -> answer\", \"clear.out -> answer\"", "\"check.true -> reset\", \"clear.out -> reset\"")]
        public void A_way_back_is_named_with_what_to_do_instead(string edges, string back, string forward)
        {
            var (compiled, errors) = Parse(EndsWith(edges)).Compile();
            Assert.Null(compiled);
            var error = Assert.Single(errors, e => e.Contains("GRAPH_CYCLE"));
            Assert.Contains("되돌아가는 연결: " + back + ". 워크플로우는 앞으로만 가므로 이 연결을 지운다.", error);
            const string Node = "{ \"id\": \"reset\", \"type\": \"plc.write\", \"properties\": { \"writes\": \"LOT_START_REQ.REQ = 0\" } }";
            Assert.Contains("예(요청을 0으로 되돌릴 때): nodes에 " + Node + "를 더하고 edges의 이 연결을 " + forward + "로 바꾼다. 여러 번 되풀이하려면 flow.repeat를 쓴다.", error);

            foreach (var (from, to) in back.Split(new[] { ", " }, StringSplitOptions.None).Zip(forward.Split(new[] { ", " }, StringSplitOptions.None), (from, to) => (from, to))) edges = edges.Replace(from, to);
            // 연결만 바꾸고 노드를 더하지 않으면 그 노드가 없다고 해야 한다.
            Assert.Contains("노드 'reset'가 없다.", ErrorOf(EndsWith(edges)));
            var (made, left) = Parse(EndsWith(edges).Replace(" ], \"edges\"", ", " + Node + " ], \"edges\"")).Compile();
            Assert.True(made != null, string.Join(" / ", left));
        }

        [Fact]
        public void The_new_node_of_the_example_gets_an_id_that_is_free()
        {
            var json = EndsWith("\"answer -> check\", \"check.true -> reset\", \"check.false -> answer\"").Replace("\"clear\"", "\"reset\"").Replace("\"on\": \"write\", \"tag\": \"LOT_START_REQ\", \"item\": \"REQ\", \"value\": \"1\"", "\"on\": \"manual\"");
            var (_, errors) = Parse(json).Compile();
            Assert.Contains("예: nodes에 { \"id\": \"reset2\", \"type\": \"plc.write\", \"properties\": { \"writes\": \"블록.항목 = 값\" } }를 더하고 edges의 이 연결을 \"check.false -> reset2\"로 바꾼다.", Assert.Single(errors, e => e.Contains("GRAPH_CYCLE")));
        }

        [Theory]
        [InlineData("\"answr -> end\"", "1번째 연결 'answr -> end': 노드 'answr'가 없다.")]
        [InlineData("\"check.no -> end\"", "노드 'check'에 나가는 포트 'no'가 없다(있는 포트: true, false).")]
        [InlineData("\"answer -> ending\"", "노드 'ending'가 없다.")]
        [InlineData("\"end -> answer\"", "노드 'end'가 없다.")]
        public void A_start_or_an_end_hides_no_mistake(string edges, string expected) => Assert.Contains(expected, ErrorOf(EndsWith(edges)));

        private static string EndsWith(string edges, bool connected = true) =>
            "{ \"id\": \"w\", \"trigger\": { \"on\": \"write\", \"tag\": \"LOT_START_REQ\", \"item\": \"REQ\", \"value\": \"1\" }, \"nodes\": [" +
            "{ \"id\": \"answer\", \"type\": \"plc.write\", \"properties\": { \"writes\": \"LOT_START_REPLY.REPLY = 1\" } }" +
            (connected
                ? ", { \"id\": \"check\", \"type\": \"plc.check\", \"properties\": { \"tag\": \"LOT_START_REQ\", \"item\": \"QTY\", \"op\": \"gt\", \"value\": \"0\" } }" +
                  ", { \"id\": \"clear\", \"type\": \"plc.write\", \"properties\": { \"writes\": \"LOT_START_REPLY.REPLY = 0\" } }"
                : string.Empty) +
            " ], \"edges\": [ " + edges + " ] }";

        [Fact]
        public void Usual_form_may_leave_out_ports_join_policy_properties_edge_ids_and_port_ids()
        {
            var model = Parse(@"{
  ""metadata"": { ""name"": ""빠진 것 채우기"" },
  ""graph"": {
    ""nodes"": [
      { ""id"": ""wait"", ""typeId"": ""plc.wait"", ""properties"": { ""tag"": ""LOT_START_REQ"", ""item"": ""REQ"", ""value"": ""1"" } },
      { ""id"": ""done"", ""typeId"": ""plc.check"", ""properties"": { ""tag"": ""LOT_START_REQ"", ""item"": ""QTY"", ""op"": "">="", ""value"": ""1"" } },
      { ""id"": ""late"", ""typeId"": ""delay"", ""properties"": { ""ms"": ""200"" } }
    ],
    ""edges"": [
      { ""id"": ""e1"", ""from"": { ""nodeId"": ""wait"", ""portId"": ""matched"" }, ""to"": { ""nodeId"": ""done"" } },
      { ""from"": ""wait.timeout"", ""to"": ""late"" }
    ]
  }
}", "waiting.workflow");

            Assert.Equal("waiting", model.Id);
            Assert.Equal("빠진 것 채우기", model.Name);
            Assert.Equal(new[] { "wait.matched → done", "wait.timeout → late" }, model.Edges.Select(e => e.ToString()));
            Assert.Equal(new[] { "e1", "e2" }, model.Edges.Select(e => e.Id));
            Assert.Equal(new[] { "matched", "timeout" }, model.Nodes[0].OutputPorts);
            Assert.Equal("eq", model.Nodes[0].GetText("op"));
            Assert.Equal("5000", model.Nodes[0].GetText("timeoutMs"));
            Assert.Equal("ge", model.Nodes[1].GetText("op"));
            Assert.Equal(JsonValueKind.Number, model.Nodes[2].Properties["ms"].ValueKind);
            var (compiled, errors) = model.Compile();
            Assert.True(compiled != null, string.Join(" / ", errors));

            var bare = Encoding.UTF8.GetString(CompactWorkflow.Expand(Encoding.UTF8.GetBytes(@"{ ""nodes"": [ { ""id"": ""a"", ""typeId"": ""plc.write"" } ] }"), "bare.workflow"));
            Assert.Contains("\"properties\":{}", bare);
            Assert.Contains("\"id\":\"bare\"", bare);
            Assert.Contains("\"edges\":[]", bare);
            Assert.Contains("compact.workflow을 읽지 못했다: 노드 'w'의 op: 비교 연산자 '~'를 모른다",
                ErrorOf(@"{ ""nodes"": [ { ""id"": ""w"", ""typeId"": ""plc.check"", ""properties"": { ""op"": ""~"" } } ] }"));
        }

        [Fact]
        public void Full_files_pass_through_unchanged_and_saving_a_compact_file_writes_the_full_form()
        {
            var path = TestSupport.Sample("workflows", "EQ01_PLC", "lot-start-reply.workflow");
            var bytes = File.ReadAllBytes(path);
            Assert.Same(bytes, CompactWorkflow.Expand(bytes, "lot-start-reply.workflow"));
            var withBom = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(bytes).ToArray();
            Assert.Same(withBom, CompactWorkflow.Expand(withBom, "x.workflow"));
            var notJson = Encoding.UTF8.GetBytes("{ not json");
            Assert.Same(notJson, CompactWorkflow.Expand(notJson, "x.workflow"));

            var bomCompact = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes(FlatLotStartReply)).ToArray();
            var model = WorkflowModel.Parse(bomCompact, "lot-start-reply.workflow");
            var saved = Encoding.UTF8.GetString(model.ToBytes());
            Assert.Contains("\"ports\"", saved);
            Assert.Contains("\"joinPolicy\"", saved);
            Assert.Contains("\"nexa.plcemu\"", saved);
            Assert.Contains("수량 확인", saved);
            Assert.Equal(model.Nodes.Select(n => n.Summary()), WorkflowModel.Parse(model.ToBytes(), "x.workflow").Nodes.Select(n => n.Summary()));
        }

        [Fact]
        public void Chains_take_the_port_of_the_middle_node_for_the_next_edge()
        {
            var model = Parse(@"{ ""nodes"": [
  { ""id"": ""start"", ""typeId"": ""log"", ""properties"": { ""message"": ""a"" } },
  { ""id"": ""chk"", ""typeId"": ""var.check"", ""properties"": { ""name"": ""n"", ""op"": ""eq"", ""value"": ""1"" } },
  { ""id"": ""yes.1"", ""typeId"": ""log"", ""properties"": { ""message"": ""b"" } }
], ""edges"": [ ""start -> chk.true -> yes.1"" ] }");
            Assert.Equal(new[] { "start.out → chk", "chk.true → yes.1" }, model.Edges.Select(e => e.ToString()));
        }

        [Fact]
        public void Compact_file_in_a_workflow_folder_compiles_and_names_are_checked()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-emu-compact-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                File.WriteAllText(Path.Combine(folder, "lot.workflow"), FlatLotStartReply.Replace("\"item\": \"REPLY\"", "\"item\": \"REPLAY\""), new UTF8Encoding(false));
                var entry = Assert.Single(WorkflowEngine.LoadFolder(folder, SampleCatalog()));
                Assert.NotNull(entry.Compiled);
                Assert.Empty(entry.Errors);
                Assert.Contains(entry.Warnings, w => w.Contains("REPLAY"));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Theory]
        [InlineData(@"{ ""nodes"": [ { ""id"": ""a"", ""typeId"": ""plc.wirte"" } ] }", "노드 'a'의 형식 'plc.wirte'를 몰라 포트를 채우지 못했다. 있는 형식: plc.write,")]
        [InlineData(@"{ ""nodes"": [ { ""id"": ""a"" } ] }", "노드 'a'의 형식 (typeId)이 없어")]
        [InlineData(@"{ ""nodes"": [ { ""typeId"": ""log"" } ] }", "1번째 노드에 id가 없다.")]
        [InlineData(@"{ ""nodes"": [ { ""id"": ""c"", ""typeId"": ""plc.check"" }, { ""id"": ""d"", ""typeId"": ""log"" } ], ""edges"": [ ""c -> d"" ] }",
            "1번째 연결 'c -> d': 노드 'c'는 나가는 포트가 true, false라 edges에 \"c.true -> d\"처럼 포트를 골라 적는다(노드에 적는 것이 아니다).")]
        [InlineData(@"{ ""nodes"": [ { ""id"": ""c"", ""typeId"": ""plc.check"" }, { ""id"": ""d"", ""typeId"": ""log"" } ], ""edges"": [ ""c.yes -> d"" ] }",
            "노드 'c'에 나가는 포트 'yes'가 없다(있는 포트: true, false).")]
        [InlineData(@"{ ""nodes"": [ { ""id"": ""a"", ""typeId"": ""log"" } ], ""edges"": [ ""a -> zz"" ] }", "1번째 연결 'a -> zz': 노드 'zz'가 없다.")]
        [InlineData(@"{ ""nodes"": [ { ""id"": ""a"", ""typeId"": ""log"" } ], ""edges"": [ ""a"" ] }", "\"보내는노드.포트 -> 받는노드\"처럼 적는다")]
        [InlineData(@"{ ""nodes"": [ { ""id"": ""a"", ""typeId"": ""log"" }, { ""id"": ""b"", ""typeId"": ""log"" } ], ""edges"": [ ""a -> b.out"" ] }", "받는 쪽 포트는 in 하나다('b.out')")]
        [InlineData(@"{ ""nodes"": [ { ""id"": ""a"", ""typeId"": ""log"" } ], ""edges"": [ 1 ] }", "1번째 연결은 \"a.out -> b\" 같은 글이나")]
        [InlineData(@"{ ""nodes"": [], ""graph"": {} }", "NFWF.SCHEMA")]
        [InlineData(@"{ ""nodes"": [], ""trigger"": ""write"" }", "trigger는 { \"on\": \"write\"")]
        [InlineData(@"{ ""nodes"": [], ""metadata"": {} }", "모르는 키: metadata")]
        public void Mistakes_are_reported_with_where_and_how_to_fix(string json, string expected)
        {
            var message = ErrorOf(json);
            Assert.StartsWith("compact.workflow을 읽지 못했다: ", message);
            Assert.Contains(expected, message);
        }

        [Fact]
        public void Properties_written_on_the_node_move_into_properties()
        {
            var model = Parse(@"{ ""trigger"": { ""on"": ""write"", ""tag"": ""LOT_START_REQ"", ""item"": ""REQ"", ""value"": ""1"" },
  ""nodes"": [ { ""id"": ""ok"", ""type"": ""plc.write"", ""tag"": ""LOT_START_REPLY"", ""item"": ""RESULT"", ""value"": ""1"" },
               { ""id"": ""hold"", ""type"": ""delay"", ""ms"": 500, ""properties"": { } } ],
  ""edges"": [ ""ok -> hold"" ] }");

            var ok = model.FindNode("ok")!;
            Assert.Equal("LOT_START_REPLY", ok.GetText("tag"));
            Assert.Equal("RESULT", ok.GetText("item"));
            Assert.Equal("1", ok.GetText("value"));
            Assert.Equal("500", model.FindNode("hold")!.GetText("ms"));
        }

        [Fact]
        public void Keys_that_are_not_properties_of_the_node_name_the_properties_it_has()
        {
            var message = ErrorOf(@"{ ""nodes"": [ { ""id"": ""wait1"", ""type"": ""plc.wait"", ""duration"": 1000, ""tag"": ""LOT_START_REQ"" } ] }");

            Assert.Contains("NFWF.SCHEMA", message);
            Assert.Contains("노드 'wait1'에 적은 duration: 노드의 키가 아니다(plc.wait의 속성: tag, item,", message);
            Assert.Contains("timeoutMs", message);
            Assert.Contains("\"properties\": { 속성 }", message);
            // tag는 plc.wait의 속성이라 옮겨졌다. 남은 모르는 키만 알린다.
            Assert.DoesNotContain("tag: 노드의 키가 아니다", message);
        }

        /// <summary>
        /// 8K 모델이 실제로 쓴 모양. 전에는 첫 연결의 포트만 알려("포트를 적는다") 모델이 노드에 matched, port를 여섯 번 적다가 끝났다.
        /// 고칠 곳(edges, trigger의 자리, 노드의 속성 이름)을 한 번에 알린다.
        /// </summary>
        [Fact]
        public void A_made_up_shape_is_reported_at_once_with_what_to_write_where()
        {
            var message = ErrorOf(@"{ ""id"": ""p"", ""nodes"": [
  { ""type"": ""plc.wait"", ""id"": ""wait_for_request"", ""trigger"": ""PORT_STATUS_REQUEST"", ""timeout"": 5, ""matched"": ""PORT_STATUS_REQUEST"" },
  { ""type"": ""plc.write"", ""id"": ""send"", ""trigger"": ""PORT_STATUS_REQUEST"", ""target"": ""A.B"", ""value"": 1 } ],
  ""edges"": [ { ""from"": ""wait_for_request"", ""to"": ""send"", ""condition"": ""PORT_STATUS_REQUEST == 3"" } ] }");

            Assert.Contains("1번째 연결: 노드 'wait_for_request'는 나가는 포트가 matched, timeout라 edges에 \"wait_for_request.matched -> send\"처럼", message);
            Assert.Contains("노드 'wait_for_request'에 적은 trigger, timeout, matched: 노드의 키가 아니다(plc.wait의 속성: tag, item,", message);
            Assert.Contains("노드 'send'에 적은 trigger, target: 노드의 키가 아니다(plc.write의 속성: tag, item, value, writes)", message);
            Assert.Contains("trigger는 노드가 아니라 맨 위(nodes 옆)에 하나 적는다: \"trigger\": { \"on\": \"write\"", message);
            Assert.Contains("연결에 적은 condition: 연결의 키가 아니다.", message);

            // 연결에 모르는 키만 있어도 적는 법을 알린다(그때는 코덱이 찾는다).
            var edge = ErrorOf(@"{ ""nodes"": [ { ""id"": ""a"", ""type"": ""log"", ""message"": ""1"" }, { ""id"": ""b"", ""type"": ""log"", ""message"": ""2"" } ],
  ""edges"": [ { ""from"": ""a"", ""to"": ""b"", ""condition"": ""x"" } ] }");
            Assert.Contains("NFWF.SCHEMA", edge);
            Assert.Contains("연결에 적은 condition: 연결의 키가 아니다.", edge);
        }

        /// <summary>
        /// 8K 모델이 쓴 모양: 두 갈래가 "clear"에서 다시 만나는데 joinPolicy를 적지 않았다. all로 채우면 clear는 영영 돌지 않고,
        /// 실행은 성공으로 끝나고, 검사는 "문제 없음"이었다.
        /// </summary>
        [Theory]
        [InlineData("[ \"check.true -> set -> clear\", \"check.false -> clear\" ]", "", "Any", null)]
        [InlineData("[ \"check.true -> set -> clear\", \"check.false -> clear\" ]", ", \"joinPolicy\": \"any\"", "Any", null)]
        // 적어 둔 all은 바꾸지 않고 검사가 알린다(보통 모양으로 저장한 파일도 이렇다).
        [InlineData("[ \"check.true -> set -> clear\", \"check.false -> clear\" ]", ", \"joinPolicy\": \"all\"", "All",
            "노드 'clear'는 돌지 않는다: 들어오는 연결을 모두 기다리는데(joinPolicy all), 'check'는 true와 false 가운데 하나로만 나간다. 그 노드에 \"joinPolicy\": \"any\"를 적는다.")]
        // 같은 포트에서 나뉜 길은 함께 온다: 둘 다 기다린다.
        [InlineData("[ \"check.true -> set -> clear\", \"check.true -> clear\" ]", "", "All", null)]
        // 갈라지지 않았다.
        [InlineData("[ \"check.true -> set -> clear\" ]", "", "All", null)]
        public void Branches_that_meet_again_do_not_wait_for_each_other(string edges, string policy, string expected, string? warning)
        {
            var model = Parse("{ \"trigger\": { \"on\": \"startup\" }, \"nodes\": [ { \"id\": \"check\", \"type\": \"plc.check\", \"properties\": { \"tag\": \"A\", \"value\": \"3\" } }, " +
                              "{ \"id\": \"set\", \"type\": \"plc.write\", \"properties\": { \"writes\": \"A.B = 1\" } }, " +
                              "{ \"id\": \"clear\", \"type\": \"plc.write\"" + policy + ", \"properties\": { \"writes\": \"A.C = 0\" } } ], \"edges\": " + edges + " }");

            Assert.Equal(expected, model.Nodes.Single(n => n.Id == "clear").JoinPolicy.ToString());
            Assert.Equal("All", model.Nodes.Single(n => n.Id == "set").JoinPolicy.ToString());
            Assert.Equal(warning is null ? new string[0] : new[] { warning }, WorkflowChecker.ShapeWarnings(model, new HashSet<string>()));
        }

        /// <summary>
        /// 8B 모델이 쓴 모양: 요청에 없는 기다리기를 넣고 timeout은 잇지 않았다. 시간이 지나면 요청이 켜진 채로 끝나고 실행은 성공이다.
        /// </summary>
        [Theory]
        [InlineData("REQ", "[ \"set -> wait\", \"wait.matched -> reset\" ]", true)]
        [InlineData("REQ", "[ \"set -> wait\", \"wait.matched -> reset\", \"wait.timeout -> reset\" ]", false)]
        [InlineData("REQ", "[ \"set -> reset -> wait\" ]", false)] // 기다리기 전에 내린다
        [InlineData("OTHER", "[ \"set -> wait\", \"wait.matched -> reset\" ]", false)] // 요청은 클라이언트가 내린다
        public void A_wait_that_can_leave_the_request_on_is_a_warning(string resets, string edges, bool warns)
        {
            var model = Parse("{ \"trigger\": { \"on\": \"write\", \"tag\": \"REQ\", \"item\": \"STATE\", \"value\": \"3\" }, \"nodes\": [ " +
                              "{ \"id\": \"set\", \"type\": \"plc.write\", \"properties\": { \"writes\": \"EVENT.ON = 1\" } }, " +
                              "{ \"id\": \"wait\", \"type\": \"plc.wait\", \"properties\": { \"tag\": \"EVENT\", \"item\": \"ON\", \"value\": \"0\" } }, " +
                              "{ \"id\": \"reset\", \"type\": \"plc.write\", \"properties\": { \"writes\": \"" + resets + ".STATE = 0\" } } ], \"edges\": " + edges + " }");
            var warnings = WorkflowChecker.ShapeWarnings(model, new HashSet<string>());

            if (!warns) Assert.Empty(warnings);
            else
                Assert.Equal("노드 'wait'에서 기다리다 시간이 지나면(timeout) 실행이 끝나 'reset'가 돌지 않는다: 요청 REQ이 그대로 남아 다음 요청에 트리거가 걸리지 않는다. " +
                             "기다리라는 요구가 없으면 'wait'를 빼고 앞뒤를 바로 잇고, 있으면 edges에 \"wait.timeout -> reset\"도 적는다.", Assert.Single(warnings));
        }

        /// <summary>갈래 안의 갈래, 셋이 만나는 곳, 갈래가 섞인 곳, 되돌아가는 연결.</summary>
        [Fact]
        public void Branch_joins_are_found_where_the_ways_part_and_reported_once()
        {
            static string Joins(string branches, string any, params string[] edges) => string.Join("; ", BranchJoins.Find(
                edges.SelectMany(e => new[] { e.Split('>')[0].Split('.')[0], e.Split('>')[1] }).Distinct()
                    .Select(n => new BranchJoins.Node(n, branches.Contains(n), any.Contains(n))).ToList(),
                edges.Select(e => (e.Split('>')[0].Split('.')[0], e.Split('>')[0].Split('.')[1], e.Split('>')[1])).ToList())
                .Select(j => j.Node + ":" + j.Branch + "." + j.Port + "/" + j.OtherPort + (j.OneAtATime ? "" : " mixed")));

            Assert.Equal("e:b.t/f", Joins("ab", "", "a.t>b", "b.t>e", "b.f>e", "a.f>e"));
            // e 뒤의 g까지 되풀이하지 않는다.
            Assert.Equal("e:a.t/f", Joins("a", "", "a.t>b", "a.f>c", "b.o>e", "c.o>e", "e.o>g"));
            // e는 어느 갈래로든 돌므로, 그 뒤에서 a의 한 갈래와 만나도 함께 올 수 있다.
            Assert.Equal("", Joins("a", "e", "a.t>e", "a.f>e", "e.o>g", "a.t>g"));
            Assert.Equal("g:a.t/f mixed", Joins("a", "", "s.o>a", "s.o>p", "a.t>g", "a.f>g", "p.o>g"));
            Assert.Equal("", Joins("a", "", "a.t>b", "b.o>a", "a.f>b"));
        }

        /// <summary>오류에 붙이는 예는 그대로 읽히고 검사에도 걸리지 않는 모양이어야 한다.</summary>
        [Fact]
        public void The_example_shown_with_errors_is_a_valid_workflow()
        {
            var model = Parse(CompactWorkflow.Example);
            Assert.Equal(new[] { "answer", "clear" }, model.Nodes.Select(n => n.Id));
            Assert.Equal(("answer", "clear"), (Assert.Single(model.Edges).FromNode, model.Edges[0].ToNode));
            Assert.Equal("write", model.Trigger.Kind.ToString(), ignoreCase: true);
            Assert.Empty(WorkflowChecker.ShapeWarnings(model, new HashSet<string>()));
        }

        [Theory]
        // 8K 모델이 실제로 쓴 트리거: 그냥 두면 소리 없이 수동 트리거가 된다.
        [InlineData(@"{ ""trigger"": { ""type"": ""signal"", ""signal"": ""port_status_req"", ""value"": 3 }, ""nodes"": [] }", "trigger의 모르는 키 type, signal: ")]
        [InlineData(@"{ ""trigger"": { ""on"": ""signal"", ""tag"": ""LOT_START_REQ"" }, ""nodes"": [] }", "trigger의 on 'signal': ")]
        public void Trigger_with_unknown_keys_or_kind_is_an_error_with_an_example(string json, string expected)
        {
            var message = ErrorOf(json);
            Assert.Contains(expected, message);
            Assert.Contains("{ \"on\": \"write\", \"tag\": \"블록\", \"item\": \"항목\", \"value\": \"1\" }처럼 적는다. on은 startup | write | interval | manual", message);
        }
    }
}
