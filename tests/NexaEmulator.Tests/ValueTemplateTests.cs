using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaFramework.Workflow.Runtime;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>값 글의 자리표시: {태그.항목}, {태그.항목+1}, {{ }}.</summary>
    public class ValueTemplateTests
    {
        private static readonly Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["REQ.LOT_ID"] = "LOT-0001",
            ["REQ.SEQ"] = "41",
            ["REQ.TEMP"] = "25.5",
            ["REQ.EXP"] = "255E-1",
            ["ONE"] = "7",
            ["EQ-01.QTY"] = "3",
            ["EQ-01"] = "9",
        };

        private static string Expand(string text) => ValueTemplate.Expand(
            text,
            tag => Values.Keys.Any(k => k.Split('.')[0].Equals(tag, StringComparison.OrdinalIgnoreCase)),
            (tag, item) => Values[item is null ? tag : tag + "." + item]);

        [Theory]
        [InlineData("LOT-0009", "LOT-0009")]
        [InlineData("{REQ.LOT_ID}", "LOT-0001")]
        [InlineData("ID={REQ.LOT_ID}, 다음={REQ.SEQ+1}", "ID=LOT-0001, 다음=42")]
        [InlineData("{ REQ.SEQ - 2 }", "39")]
        [InlineData("{REQ.TEMP+1}", "26.5")]
        [InlineData("{REQ.SEQ+0.5}", "41.5")]
        [InlineData("{REQ.EXP+1}", "26.5")]
        [InlineData("{ONE}", "7")]
        [InlineData("{{REQ.SEQ}} = {REQ.SEQ}", "{REQ.SEQ} = 41")]
        [InlineData("}}{{", "}{")]
        [InlineData("{EQ-01.QTY+1}", "4")]   // 가운데 "-01."은 이름이다
        [InlineData("{EQ-01}", "9")]         // "EQ" 태그가 없으니 끝의 -01도 이름이다
        public void Placeholders_are_replaced_with_current_values(string template, string expected)
        {
            Assert.Equal(expected, Expand(template));
        }

        [Theory]
        [InlineData("{REQ.SEQ")]
        [InlineData("REQ.SEQ}")]
        [InlineData("{}")]
        [InlineData("{.SEQ}")]
        [InlineData("{REQ.LOT_ID+1}")] // 글자에 더하기
        public void Bad_templates_fail_with_a_message(string template)
        {
            var error = Assert.Throws<FormatException>(() => Expand(template));
            Assert.False(string.IsNullOrWhiteSpace(error.Message));
        }

        [Fact]
        public void Check_reports_missing_tags_items_and_syntax()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
            Assert.Empty(ValueTemplate.Check("노드 a 값", "{EQ01_LOT_START_REQ.LOT_ID}-{EQ01_LOT_START_REQ.QTY+1}", catalog));
            Assert.Empty(ValueTemplate.Check("노드 a 값", "그냥 글", catalog));

            var problems = ValueTemplate.Check("노드 a 값", "{NO_TAG.X} {EQ01_LOT_START_REQ.NOPE} {EQ01_LOT_START_REQ}", catalog).ToList();
            Assert.Equal(3, problems.Count);
            Assert.Contains("'NO_TAG'가 없다", problems[0]);
            Assert.Contains("항목 'NOPE'가 없다", problems[1]);
            Assert.Contains("항목이 3개라", problems[2]);
            Assert.Contains("닫는 '}'가 없다", Assert.Single(ValueTemplate.Check("노드 a 값", "{EQ01_STATUS.MODE", catalog)));
        }

        /// <summary>요청 블록의 값을 응답에 돌려준다(쓰기 트리거 + 자리표시).</summary>
        [Fact]
        public async Task Reply_echoes_request_values_through_placeholders()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
            await using var device = new PlcDevice("EQ01_PLC", System.Net.IPAddress.Loopback, 0, catalog);
            await device.StartAsync();
            var folder = Path.Combine(Path.GetTempPath(), "nexa-emu-" + Guid.NewGuid().ToString("N"));
            try
            {
                var model = new WorkflowModel("echo", "되돌려 주기") { Trigger = new TriggerSpec { Kind = TriggerKind.Manual } };
                var write = model.AddNode(EmulatorNodeTypes.Find("plc.write")!, 0, 0);
                write.SetText(write.Type!.Properties[0], "EQ01_LOT_START_REPLY");
                write.SetText(write.Type.Properties[2], "1,{EQ01_LOT_START_REQ.QTY+1}");
                var check = model.AddNode(EmulatorNodeTypes.Find("plc.check")!, 0, 0);
                check.SetText(check.Type!.Properties.Single(p => p.Name == "tag"), "EQ01_LOT_START_REPLY");
                check.SetText(check.Type.Properties.Single(p => p.Name == "item"), "RESULT");
                check.SetText(check.Type.Properties.Single(p => p.Name == "value"), "{EQ01_LOT_START_REQ.QTY+1}");
                model.Edges.Add(new EdgeModel(model.NewEdgeId(), write.Id, "out", check.Id));
                var bad = model.AddNode(EmulatorNodeTypes.Find("plc.write")!, 0, 0);
                bad.SetText(bad.Type!.Properties[0], "EQ01_LOT_START_REPLY");
                bad.SetText(bad.Type.Properties[1], "RESULT");
                bad.SetText(bad.Type.Properties[2], "{EQ01_LOT_START_REQ.LOT_ID+1}");
                model.Edges.Add(new EdgeModel(model.NewEdgeId(), check.Id, "true", bad.Id));
                Assert.Empty(model.CheckTags(catalog)); // 태그는 있다. 글자에 더하기는 실행할 때 안다.
                model.Save(Path.Combine(folder, "echo.workflow"));

                using var engine = new WorkflowEngine(device, folder);
                var events = new List<RunEvent>();
                engine.Progress += (s, e) => { lock (events) events.Add(e); };
                engine.Reload();
                device.WriteBlock(device.RequireBlock("EQ01_LOT_START_REQ"), "1,LOT-0001,24");

                var summary = await engine.RunAsync(engine.Workflows.Single(), "시험");

                Assert.Equal("1,25", device.ReadBlock(device.RequireBlock("EQ01_LOT_START_REPLY")));
                Assert.Equal(WorkflowRunStatus.Faulted, summary!.Status); // 마지막 노드: 글자에 +1
                lock (events)
                {
                    var finished = events.Where(e => e.Kind == RunEventKind.NodeFinished).ToDictionary(e => e.NodeId!);
                    Assert.Equal("LOT_START_REPLY ← 1,25 (1,{EQ01_LOT_START_REQ.QTY+1})", finished[write.Id].Message);
                    Assert.Equal("true", finished[check.Id].Status);
                    Assert.Equal("실패", finished[bad.Id].Status);
                    Assert.Contains("LOT-0001", finished[bad.Id].Message);
                }
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }
    }
}
