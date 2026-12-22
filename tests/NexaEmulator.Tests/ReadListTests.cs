using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>plc.read의 읽을 값 목록(reads)과 블록을 한 번에 읽기.</summary>
    public class ReadListTests
    {
        private static TagCatalog Catalog() => TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, null);

        [Fact]
        public void Lines_are_read_and_only_tag_names_are_renamed()
        {
            var entries = ReadList.Parse("$lot = LOT_START_REQ.LOT_ID; req_=LOT_START_REQ.*\r\none = ONLY");
            Assert.Equal(new[] { "$lot = LOT_START_REQ.LOT_ID", "$req_* = LOT_START_REQ.*", "$one = ONLY" }, entries.Select(e => e.ToString()));
            Assert.Equal("lot = LOT_START_REQ.LOT_ID\nreq_ = LOT_START_REQ.*\none = ONLY", ReadList.Format(entries));

            (string, string?) Rename(string tag, string? item) => (tag == "A" ? "NEW" : tag, item == "X" ? "X2" : item);
            Assert.Equal("a = NEW.X2;b = NEW.* ; c = B.Y", ReadList.Rewrite("a = A.X;b = A.* ; c = B.Y", Rename));
            Assert.Equal("a = A.X; 이상한 글", ReadList.Rewrite("a = A.X; 이상한 글", Rename));
            Assert.Contains("'태그.항목'을 적어야 한다", Assert.Throws<FormatException>(() => ReadList.Parse("a =")).Message);
        }

        [Fact]
        public void Problems_name_the_line()
        {
            var model = new WorkflowModel("w", "w");
            var node = model.AddNode(EmulatorNodeTypes.Find("plc.read")!, 0, 0);
            node.SetText(node.Type!.Properties.Single(), "a = EQ_SIGNL.BUSY\na = EQ_STATUS.MOED\n1x = EQ_STATUS.MODE\nb = EQ_STATUS\nreq_ = LOT_START_REQ.*\nreq_QTY = LOT_START_REQ.QTY");
            Assert.Equal(new[]
            {
                "노드 read1 읽을 값 목록: EQ_SIGNL.BUSY의 태그(블록) 'EQ_SIGNL'가 없다. 혹시 EQ_SIGNAL?",
                "노드 read1 읽을 값 목록: EQ_STATUS.MOED: 블록 EQ_STATUS에 항목 'MOED'가 없다. 혹시 MODE?",
                "노드 read1 읽을 값 목록: 변수 $a에 두 번 읽는다. 뒤의 값만 남는다.",
                "노드 read1 읽을 값 목록: 변수 이름 '1x'이 틀렸다(글자·숫자·_, 숫자로 시작하지 않음).",
                "노드 read1 읽을 값 목록: EQ_STATUS: 블록 EQ_STATUS에는 항목이 " + Catalog().FindBlock("EQ_STATUS")!.Items.Count + "개라 'EQ_STATUS.항목'이나 'EQ_STATUS.*'처럼 적어야 한다.",
                "노드 read1 읽을 값 목록: 변수 $req_QTY에 두 번 읽는다. 뒤의 값만 남는다.",
            }, model.CheckTags(Catalog()));
            Assert.Equal("a = EQ_SIGNL.BUSY, a = EQ_STATUS.MOED 외 4개", node.Summary());
        }

        [Fact]
        public async Task Items_read_together_equal_items_read_one_by_one()
        {
            await using var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, Catalog());
            device.WriteItem("LOT_START_REQ", "LOT_ID", "LOT-0007");
            device.WriteItem("LOT_START_REQ", "QTY", "25");
            device.WriteItem("PROCESS_DATA", "TEMPERATURE", "255E-1");
            device.WriteItem("PROCESS_DATA", "COUNT", "70000");
            device.WriteItem("EQ_SIGNAL", "COMPLETE", "1");
            foreach (var block in device.Catalog.Blocks)
            {
                Assert.Equal(block.Items.Select(i => device.ReadItem(block, i)), device.ReadItems(block, block.Items));
                var last = block.Items.Reverse().Take(1).ToList();
                Assert.Equal(last.Select(i => device.ReadItem(block, i)), device.ReadItems(block, last));
            }
        }

        [Fact]
        public async Task A_block_is_read_at_one_moment()
        {
            await using var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, Catalog());
            var block = device.RequireBlock("LOT_START_REPLY");
            var stop = false;
            var writer = Task.Run(() =>
            {
                for (var i = 1; !System.Threading.Volatile.Read(ref stop); i = i % 9 + 1)
                    device.WriteItems(block, block.Items.Select(item => new KeyValuePair<PlcItem, string>(item, i.ToString())).ToList());
            });
            try
            {
                for (var i = 0; i < 3000; i++) Assert.Single(device.ReadItems(block, block.Items).Distinct());
            }
            finally
            {
                System.Threading.Volatile.Write(ref stop, true);
                await writer;
            }
        }

        [Fact]
        public async Task Wrong_name_changes_no_variable()
        {
            await using var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, Catalog());
            var variables = RunVariables.Create();
            Assert.ThrowsAny<Exception>(() => ReadList.Read(device, ReadList.Parse("a = EQ_STATUS.MODE; b = EQ_STATUS.NONE"), variables));
            Assert.Throws<FormatException>(() => ReadList.Read(device, ReadList.Parse("a = EQ_STATUS.MODE; 1 = EQ_STATUS.RUN"), variables));
            Assert.Empty(variables);
            Assert.Equal("$a = 0, $r_REQ = 0, $r_LOT_ID = (빈 값), $r_QTY = 0", ReadList.Read(device, ReadList.Parse("a = EQ_STATUS.MODE; r_ = LOT_START_REQ.*"), variables));
            Assert.Equal("0", variables["R_qty"]);
        }
    }
}
