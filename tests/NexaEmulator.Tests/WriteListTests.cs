using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using NexaFramework.Workflow.Runtime;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>plc.write의 쓸 값 목록(writes).</summary>
    public class WriteListTests
    {
        private static TagCatalog Catalog() => TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, null);

        private static NodeModel Write(WorkflowModel model, params (string Name, string Text)[] values)
        {
            var node = model.AddNode(EmulatorNodeTypes.Find("plc.write")!, 0, 0);
            foreach (var (name, text) in values) node.SetText(node.Type!.Properties.Single(p => p.Name == name), text);
            return node;
        }

        [Fact]
        public void Lines_split_on_newlines_and_semicolons_and_quotes_keep_the_value()
        {
            var entries = WriteList.Parse("RESULT = 1; REPLY=1\r\n\r\n EQ_SIGNAL.BUSY = 0 ;.X = \"a;b \"\"c\"\" \" ; Y =", "LOT_START_REPLY");
            Assert.Equal(new[] { "|RESULT|1", "|REPLY|1", "EQ_SIGNAL|BUSY|0", "|X|a;b \"c\" ", "|Y|" }, entries.Select(e => e.Tag + "|" + e.Item + "|" + e.Value));
            Assert.Equal("RESULT = 1\nREPLY = 1\nEQ_SIGNAL.BUSY = 0\nX = \"a;b \"\"c\"\" \"\nY = ", WriteList.Format(entries));
            Assert.Equal(entries.Select(e => e.ToString()), WriteList.Parse(WriteList.Format(entries), "LOT_START_REPLY").Select(e => e.ToString()));

            // 노드의 태그가 없으면 점 없는 이름은 블록이다.
            Assert.Equal("ONLY|", string.Join("|", WriteList.Parse("ONLY = 3", null).Select(e => e.Tag + "|" + e.Item)));
        }

        [Theory]
        [InlineData("A.B = 1; C", "2번째 'C'를 읽지 못했다")]
        [InlineData("= 1", "1번째에 = 앞의 이름이 없다")]
        [InlineData("A B = 1", "이름에 빈칸이 있다")]
        [InlineData("A.B = \"1", "닫는 따옴표가 없다")]
        [InlineData("A.B = \"1\" 2", "닫는 따옴표 뒤에 글이 있다")]
        public void Wrong_lines_say_which_and_why(string text, string expected) =>
            Assert.Contains(expected, Assert.Throws<FormatException>(() => WriteList.Parse(text, null)).Message);

        [Fact]
        public void Only_names_are_renamed()
        {
            (string, string?) Rename(string tag, string? item) => tag == "A" ? ("NEW", item == "X" ? "X2" : item) : (tag, item);
            Assert.Equal("X2 = {NEW.Y} ;\r\nB.X = 1; NEW.X2 = \"{NEW.X2}; \"", WriteList.Rewrite("X = {A.Y} ;\r\nB.X = 1; A.X = \"{A.X}; \"", "A", Rename));
            Assert.Equal("X = 1; 이상한 글", WriteList.Rewrite("X = 1; 이상한 글", "A", Rename));
        }

        [Fact]
        public void Problems_name_the_line()
        {
            var model = new WorkflowModel("w", "w");
            Write(model, ("tag", "LOT_START_REPLY"), ("item", "RESULT"), ("value", "1"),
                ("writes", "REPLYY = 1; EQ_SIGNL.BUSY = 1; RESULT = 2; EQ_SIGNAL = 1; EQ_STATUS.MODE = {EQ_STATUS.MOED}; EQ_STATUS.RUN ="));
            Assert.Equal(new[]
            {
                "노드 write1 쓸 값 목록: REPLYY: 블록 LOT_START_REPLY에 항목 'REPLYY'가 없다. 혹시 REPLY?",
                "노드 write1 쓸 값 목록: EQ_SIGNL.BUSY의 태그(블록) 'EQ_SIGNL'가 없다. 혹시 EQ_SIGNAL?",
                "노드 write1 쓸 값 목록: LOT_START_REPLY.RESULT을 두 번 쓴다.",
                "노드 write1 쓸 값 목록: EQ_SIGNAL: 블록 LOT_START_REPLY에 항목 'EQ_SIGNAL'가 없다.",
                "노드 write1 쓸 값 목록 EQ_STATUS.MODE: {EQ_STATUS.MOED}의 블록 EQ_STATUS에 항목 'MOED'가 없다. 혹시 MODE?",
                "노드 write1 쓸 값 목록: EQ_STATUS.RUN의 값이 비어 있다. 빈 값은 글자(A) 항목에만 쓸 수 있다.",
            }, model.CheckTags(Catalog()));
        }

        [Theory]
        [InlineData("EQ_STATUS", "MODE", "65535", null)]
        [InlineData("EQ_STATUS", "MODE", "65536", "EQ_STATUS.MODE: '65536'은 16비트를 넘는다.")]
        [InlineData("LOT_START_REQ", "LOT_ID", "12345678901234567890", null)]
        [InlineData("LOT_START_REQ", "LOT_ID", "123456789012345678901", "LOT_START_REQ.LOT_ID: '123456789012345678901'은 10워드(20글자)를 넘는다.")]
        [InlineData("LOT_START_REQ", "LOT_ID", "{{12345678901234567}}", null)] // 중괄호 두 개는 한 글자다(19글자)
        [InlineData("EQ_SIGNAL", "BUSY", "2", "EQ_SIGNAL.BUSY: 비트 값은 0 또는 1이어야 한다: '2'")]
        [InlineData("EQ_STATUS", "MODE", "{$mode}", null)]
        [InlineData("EQ_STATUS", "MODE", "7{EQ_STATUS.MODE}", null)]
        public void Fixed_values_that_do_not_fit_are_told_while_editing(string tag, string item, string value, string? expected)
        {
            var model = new WorkflowModel("w", "w");
            Write(model, ("tag", tag), ("item", item), ("value", value));
            Write(model, ("writes", tag + "." + item + " = " + value));
            var problems = model.FindTagProblems(Catalog());
            Assert.Equal(expected is null ? new string[0] : new[] { "노드 write1 값: " + expected, "노드 write2 쓸 값 목록: " + expected }, problems.Select(p => p.ToString()));
            Assert.Equal(expected is null ? new string[0] : new[] { "value", "writes" }, problems.Select(p => p.Property));
        }

        [Fact]
        public void Fixed_values_are_checked_in_every_block_a_name_with_variables_can_mean()
        {
            var model = new WorkflowModel("w", "w");
            Write(model, ("tag", "PORT_STATE_{$port}_BLOCK"), ("item", "QTY"), ("value", "70000"));
            Write(model, ("tag", "PORT_STATE_{$port}_BLOCK"), ("writes", "QTY = 70000; STATE = 1"));
            Assert.Equal(new[]
            {
                "노드 write1 값: PORT_STATE_01_BLOCK.QTY: '70000'은 16비트를 넘는다.",
                "노드 write2 쓸 값 목록: PORT_STATE_01_BLOCK.QTY: '70000'은 16비트를 넘는다.",
            }, model.CheckTags(TagCatalog.Load(TestSupport.Sample("ports", "PORT_PLC_MAP.xml"), null, null)));
        }

        [Theory]
        [InlineData("1,LOT-1,5", null, null)]
        [InlineData("1,LOT-1", "블록 LOT_START_REQ의 항목은 3개인데 값이 2개다. LOT_ID까지만 쓰고 나머지는 그대로 둔다.", "REQ = 1\nLOT_ID = LOT-1")]
        [InlineData("1,LOT-1,OK,5", "블록 LOT_START_REQ의 항목은 3개인데 값이 4개라 실행하면 실패한다. 글자 값 안의 쉼표에서도 나뉜다.", "REQ = 1\nLOT_ID = LOT-1,OK\nQTY = 5")]
        [InlineData("1, A;B ,X", "LOT_START_REQ.QTY: 부호 없는 정수가 아니다: 'X'", "REQ = 1\nLOT_ID = \" A;B \"\nQTY = X")]
        [InlineData("1,{LOT_START_REQ.LOT_ID}", "블록 LOT_START_REQ의 항목은 3개인데 값이 2개다. LOT_ID까지만 쓰고 나머지는 그대로 둔다.", "REQ = 1\nLOT_ID = {LOT_START_REQ.LOT_ID}")]
        [InlineData("{$all}", null, null)] // 변수에 쉼표로 이은 값이 들 수 있다
        public void Comma_values_that_do_not_match_the_items_can_become_lines(string value, string? expected, string? lines)
        {
            var model = new WorkflowModel("w", "w");
            var node = Write(model, ("tag", "LOT_START_REQ"), ("value", value), ("writes", "EQ_SIGNAL.BUSY = 1"));
            var problems = model.FindTagProblems(Catalog()).Where(p => p.Property == "value").ToList();
            Assert.Equal(expected is null ? new string[0] : new[] { expected }, problems.Select(p => p.Message));
            if (expected is null) return;

            var fix = Assert.Single(Assert.Single(FieldWarning.For(problems, "value", value)).Fixes);
            Assert.Equal("항목별 줄로 바꾸기", fix.Name);
            foreach (var change in fix.Changes) node.SetText(node.Type!.Properties.Single(p => p.Name == change.Key), change.Value);
            Assert.Equal("", node.GetText("value"));
            Assert.Equal(lines + "\nEQ_SIGNAL.BUSY = 1", node.GetText("writes"));
            Assert.DoesNotContain(model.FindTagProblems(Catalog()), p => p.Fix != null);
        }

        [Fact]
        public async Task Lines_made_from_a_comma_value_write_the_same()
        {
            await using var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, Catalog());
            foreach (var value in new[] { "1,LOT-1,5", "0, {{x}} ", "3" })
            {
                var model = new WorkflowModel("w", "w");
                Write(model, ("tag", "LOT_START_REQ"), ("value", value));
                foreach (var item in new[] { "REQ", "QTY" }) device.WriteItem("LOT_START_REQ", item, "9");
                Assert.Equal(WorkflowRunStatus.Succeeded, (await RunAsync(device, model)).Summary.Status);
                var expected = device.ReadBlock(device.RequireBlock("LOT_START_REQ"));

                var node = model.Nodes.Single();
                var fix = model.FindTagProblems(Catalog()).Select(p => p.Fix).FirstOrDefault(f => f != null);
                Assert.Equal(value.Split(',').Length < 3, fix != null);
                if (fix is null) continue;
                foreach (var change in fix.Values) node.SetText(node.Type!.Properties.Single(p => p.Name == change.Key), change.Value);
                foreach (var item in new[] { "REQ", "QTY" }) device.WriteItem("LOT_START_REQ", item, "9");
                Assert.Equal(WorkflowRunStatus.Succeeded, (await RunAsync(device, model)).Summary.Status);
                Assert.Equal(expected, device.ReadBlock(device.RequireBlock("LOT_START_REQ")));
            }
        }

        [Fact]
        public void Node_needs_a_tag_or_a_list_and_the_card_shows_the_first_lines()
        {
            var model = new WorkflowModel("w", "w");
            var node = Write(model);
            Assert.Contains(model.Compile().Errors, e => e.Contains("쓸 태그나 쓸 값 목록") && e.Contains("write1"));
            node.SetText(node.Type!.Properties.Single(p => p.Name == "writes"), "EQ_SIGNAL.BUSY = 1\r\nEQ_SIGNAL.COMPLETE = 0\r\nEQ_STATUS.MODE = 1");
            Assert.Empty(model.Compile().Errors);
            Assert.Equal("EQ_SIGNAL.BUSY = 1\nEQ_SIGNAL.COMPLETE = 0\nEQ_STATUS.MODE = 1", node.GetText("writes"));
            Assert.Equal("EQ_SIGNAL.BUSY ← 1, EQ_SIGNAL.COMPLETE ← 0 외 1개", node.Summary());
        }

        private static async Task<(RunSummary Summary, List<RunEvent> Events)> RunAsync(PlcDevice device, WorkflowModel model)
        {
            var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nexa-writes-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(folder);
            try
            {
                model.Trigger = new TriggerSpec { Kind = TriggerKind.Manual };
                model.Save(System.IO.Path.Combine(folder, model.Id + ".workflow"));
                using var engine = new WorkflowEngine(device, folder);
                var events = new List<RunEvent>();
                engine.Progress += (s, e) => { lock (events) events.Add(e); };
                engine.Reload();
                var summary = await engine.RunAsync(engine.Workflows.Single(), "시험");
                lock (events) return (summary!, events.ToList());
            }
            finally
            {
                System.IO.Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Each_block_is_written_once_in_order_after_all_values_are_read()
        {
            await using var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, Catalog());
            device.WriteItem("LOT_START_REPLY", "RESULT", "7");
            var written = new List<string>();
            device.BlockWritten += (s, e) => { lock (written) written.Add(e.Block.Name); };

            var model = new WorkflowModel("w", "w");
            // 뒤 줄은 앞 줄이 쓰기 전의 값(7)을 읽는다.
            Write(model, ("tag", "LOT_START_REPLY"), ("writes", "RESULT = 1; PROCESS_DATA.COUNT = {LOT_START_REPLY.RESULT}\nREPLY = 1; EQ_SIGNAL.COMPLETE = 1"));
            var (summary, events) = await RunAsync(device, model);

            Assert.True(summary.Status == WorkflowRunStatus.Succeeded, summary.Fault);
            Assert.Equal(new[] { "LOT_START_REPLY", "PROCESS_DATA", "EQ_SIGNAL" }, written);
            Assert.Equal("1,1", device.ReadBlock(device.RequireBlock("LOT_START_REPLY")));
            Assert.Equal("7", device.ReadItem("PROCESS_DATA", "COUNT"));
            Assert.Equal("LOT_START_REPLY.RESULT ← 1, .REPLY ← 1; PROCESS_DATA.COUNT ← 7 ({LOT_START_REPLY.RESULT}); EQ_SIGNAL.COMPLETE ← 1",
                events.Single(e => e.Kind == RunEventKind.NodeFinished).Message);
        }

        [Fact]
        public async Task One_wrong_value_writes_nothing()
        {
            await using var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, Catalog());
            var model = new WorkflowModel("w", "w");
            Write(model, ("tag", "LOT_START_REPLY"), ("item", "RESULT"), ("value", "1"), ("writes", "EQ_STATUS.MODE = 65536"));
            var (summary, events) = await RunAsync(device, model);

            Assert.NotEqual(WorkflowRunStatus.Succeeded, summary.Status);
            Assert.Contains("EQ_STATUS.MODE: '65536'은 16비트를 넘는다.", events.Single(e => e.Kind == RunEventKind.NodeFinished).Message);
            Assert.Equal("0", device.ReadItem("LOT_START_REPLY", "RESULT"));
        }
    }
}
