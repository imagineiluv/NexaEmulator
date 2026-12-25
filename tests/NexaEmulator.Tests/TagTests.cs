using System;
using System.Linq;
using NexaEmulator.Tags;
using NexaLogic.Plc.Simulator;
using Xunit;

namespace NexaEmulator.Tests
{
    public class TagTests
    {
        [Fact]
        public void Map_sample_reads_blocks_items_and_device_radix()
        {
            var map = PlcMapReader.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"));

            Assert.Empty(map.Warnings);
            Assert.Equal(new[] { "EQ_STATUS", "LOT_START_REQ", "LOT_START_REPLY", "EQ_SIGNAL", "PROCESS_DATA" }, map.Blocks.Select(b => b.Name));

            var status = map.Blocks[0];
            Assert.Equal(McDevice.W, status.Device);
            Assert.Equal(0x1000, status.HeadDevice); // W는 16진
            Assert.Equal("W1000", status.Address);
            Assert.Equal(new[] { "ALIVE", "RUN", "MODE", "ALARM_CODE" }, status.Items.Select(i => i.Name)); // ItemGroup 참조, 적힌 순서
            var run = status.FindItem("RUN")!;
            Assert.True(run.IsWordBit);
            Assert.Equal(1, run.BitOffset);
            Assert.Equal(1, run.Points);
            Assert.Equal("0:1", run.OffsetText);
            Assert.Equal(ItemRepresentation.BIT, status.FindItem("alive")!.Representation);

            var request = map.Blocks[1];
            Assert.Equal(McDevice.D, request.Device);
            Assert.Equal(2000, request.HeadDevice); // D는 10진
            Assert.Equal(10, request.FindItem("LOT_ID")!.Points);

            var signal = map.Blocks[3];
            Assert.Equal(McDevice.B, signal.Device);
            Assert.Equal(0x1A0, signal.HeadDevice);
            Assert.False(signal.FindItem("BUSY")!.IsWordBit);
            Assert.Equal(1, signal.FindItem("BUSY")!.Offset);

            var process = map.Blocks[4];
            Assert.Equal(McDevice.ZR, process.Device);
            Assert.Equal(100, process.HeadDevice); // ZR은 MAP에서 10진
            Assert.Equal(2, process.FindItem("TEMPERATURE")!.Points);
            Assert.Equal(0.1, process.FindItem("PRESSURE")!.Multiplier);
        }

        [Fact]
        public void Map_resolves_item_groups_and_direct_items_in_order()
        {
            var map = PlcMapReader.Parse(
                "<PLCDriver><ItemGroupCollection>" +
                "<ItemGroup Name='G1'><Item Name='A' Offset='0' Points='1' Representation='I' /></ItemGroup>" +
                "<ItemGroup Name='G2'><Item Name='B' Offset='1' Points='2' Representation='H' /></ItemGroup>" +
                "</ItemGroupCollection><BlockMap>" +
                "<Block Name='BLK' DeviceCode='D' HeadDevice='100' Points='8'>" +
                "<ItemGroup Name='G2' /><Item Name='C' Offset='3:16' Points='1:1' Representation='BIT' /><ItemGroup Name='g1' />" +
                "</Block>" +
                "<Block Name='LOST' DeviceCode='D' HeadDevice='200' Points='1'><ItemGroup Name='NOPE' /></Block>" +
                "</BlockMap></PLCDriver>");

            var block = map.Blocks[0];
            Assert.Equal(new[] { "B", "C", "A" }, block.Items.Select(i => i.Name));
            var c = block.FindItem("C")!;
            Assert.Equal(3 * 16 + 16, c.FirstBit); // "3:16"은 D104의 비트 0
            Assert.Equal(5, c.End);
            Assert.Contains(map.Warnings, w => w.Contains("NOPE"));
            Assert.Contains(map.Warnings, w => w.Contains("LOST") && w.Contains("항목이 없다"));
        }

        [Fact]
        public void Map_warns_where_client_would_read_differently()
        {
            var map = PlcMapReader.Parse(
                "<PLCDriver><BlockMap><Block Name='W' DeviceCode='W' HeadDevice='10' Points='2'>" +
                "<Item Name='EMPTY_IN_CLIENT' Offset='0:3' Points='0:1' Representation='BIT' />" +
                "<Item Name='DOT' Offset='0.3' Points='1' Representation='BIT' />" +
                "<Item Name='WIDE' Offset='1' Points='3' Representation='I' />" +
                "</Block>" +
                "<Block Name='B' DeviceCode='B' HeadDevice='10' Points='16'><Item Name='NUM' Offset='0' Points='1' Representation='I' /></Block>" +
                "</BlockMap></PLCDriver>");

            var block = map.Blocks[0];
            Assert.Equal(new[] { "EMPTY_IN_CLIENT", "WIDE" }, block.Items.Select(i => i.Name));
            Assert.Equal(1, block.FindItem("EMPTY_IN_CLIENT")!.Points); // 에뮬레이터는 1비트로 다룬다
            Assert.Contains(map.Warnings, w => w.Contains("EMPTY_IN_CLIENT") && w.Contains("빈 값"));
            Assert.Contains(map.Warnings, w => w.Contains("DOT") && w.Contains("워드:비트"));
            Assert.Contains(map.Warnings, w => w.Contains("WIDE") && w.Contains("1~2워드"));
            Assert.Contains(map.Warnings, w => w.Contains("WIDE") && w.Contains("블록 크기"));
            Assert.Contains(map.Warnings, w => w.Contains("NUM") && w.Contains("BIT여야"));
        }

        [Theory]
        [InlineData(McDevice.B, "B00", 0xB00)] // B는 이름 글자가 16진 숫자라 떼지 않는다
        [InlineData(McDevice.B, "BA0", 0xBA0)]
        [InlineData(McDevice.B, "1A0", 0x1A0)]
        [InlineData(McDevice.W, "W1000", 0x1000)]
        [InlineData(McDevice.W, "1000", 0x1000)]
        [InlineData(McDevice.SB, "SB10", 0x10)]
        [InlineData(McDevice.D, "D500", 500)]
        [InlineData(McDevice.D, "*500", 500)]
        [InlineData(McDevice.ZR, "ZR100", 100)]
        public void Head_device_reads_whole_number_before_dropping_device_name(McDevice device, string text, int expected)
        {
            Assert.True(DeviceAddress.TryParseNumber(device, text, out var number));
            Assert.Equal(expected, number);
        }

        [Theory]
        [InlineData(McDevice.D, "1A0")]
        [InlineData(McDevice.D, "D")]
        [InlineData(McDevice.B, "BG")]
        [InlineData(McDevice.W, "-1")]
        public void Head_device_rejects_numbers_outside_the_radix(McDevice device, string text)
        {
            Assert.False(DeviceAddress.TryParseNumber(device, text, out _));
        }

        [Fact]
        public void Map_reads_b_blocks_whose_head_starts_with_b()
        {
            var map = PlcMapReader.Parse(
                "<PLCDriver><BlockMap>" +
                "<Block Name='B_LOW' DeviceCode='B' HeadDevice='B00' Points='16'><Item Name='X' Offset='0' Points='1' Representation='BIT' /></Block>" +
                "<Block Name='B_HIGH' DeviceCode='B' HeadDevice='BA0' Points='16'><Item Name='X' Offset='0' Points='1' Representation='BIT' /></Block>" +
                "</BlockMap></PLCDriver>");

            Assert.Empty(map.Warnings);
            Assert.Equal(new[] { 0xB00, 0xBA0 }, map.Blocks.Select(b => b.HeadDevice));
            Assert.Equal(new[] { "BB00", "BBA0" }, map.Blocks.Select(b => b.Address));
        }

        [Fact]
        public void Map_accepts_child_elements_and_derives_points()
        {
            var map = PlcMapReader.Parse(
                "<Root><Block><Name>B1</Name><DeviceCode>D*</DeviceCode><HeadDevice>D500</HeadDevice>" +
                "<Item><Name>A</Name><Offset>3</Offset><Representation>SI</Representation></Item>" +
                "<Item><Name>F</Name><Offset>4</Offset><Representation>EXP</Representation></Item></Block></Root>");

            Assert.Empty(map.Warnings);
            var block = Assert.Single(map.Blocks);
            Assert.Equal(500, block.HeadDevice);
            Assert.Equal(6, block.Points);
            Assert.Equal(2, block.FindItem("F")!.Points);
        }

        [Fact]
        public void Map_reports_problems_and_skips_references()
        {
            var map = PlcMapReader.Parse(
                "<Root>" +
                "<Block Name='GOOD' DeviceCode='D' HeadDevice='10'><Item Name='X' Offset='0' Points='1' Representation='I' /></Block>" +
                "<Block Name='BAD_DEVICE' DeviceCode='QQ' HeadDevice='10' />" +
                "<Block Name='BAD_HEAD' DeviceCode='D' HeadDevice='1A0' />" +
                "<Block Name='GOOD' DeviceCode='D' HeadDevice='20'><Item Name='X' Offset='0' Points='1' Representation='I' /></Block>" +
                "<Transaction><Block ref='GOOD' /></Transaction>" +
                "</Root>");

            Assert.Equal(new[] { "GOOD" }, map.Blocks.Select(b => b.Name));
            Assert.Equal(10, map.Blocks[0].HeadDevice);
            Assert.Equal(3, map.Warnings.Count);
            Assert.Contains(map.Warnings, w => w.Contains("QQ"));
            Assert.Contains(map.Warnings, w => w.Contains("1A0") && w.Contains("10진")); // D는 10진(MAP 검사와 같다)
            Assert.Contains(map.Warnings, w => w.Contains("두 번"));
        }

        [Fact]
        public void Map_keeps_heading_trailing_and_attribute_comments_as_block_notes()
        {
            var map = PlcMapReader.Parse(
                "<PLCDriver>\n" +
                "  <BlockMap>\n" +
                "    <!-- 포트 상태 요청 -->\n" +
                "    <Block Name='REQ_A' DeviceCode='D' HeadDevice='10'><Item Name='A' /></Block> <!-- 클라이언트 3(요청) -->\n" +
                "    <Block Name='REQ_B' DeviceCode='D' HeadDevice='11'><Item Name='B' /></Block>\n" +
                "    <!-- 터미널 -->\n" +
                "    <Block Name='MULTI' DeviceCode='D' HeadDevice='12' Description='여러 줄 블록'>\n" +
                "      <Item Name='C' />\n" +
                "    </Block> <!-- 끝에 붙인 설명 -->\n" +
                "    <Block Name='INSIDE' DeviceCode='D' HeadDevice='13'><!-- 안의 설명 --><Item Name='D' /></Block>\n" +
                "  </BlockMap>\n" +
                "</PLCDriver>");

            Assert.Empty(map.Warnings);
            string Note(string name) => map.Blocks.Single(b => b.Name == name).Note;
            Assert.Equal("포트 상태 요청 / 클라이언트 3(요청)", Note("REQ_A"));
            // 앞 블록 끝에 붙은 주석은 건너뛰고 묶음 제목을 받는다.
            Assert.Equal("포트 상태 요청", Note("REQ_B"));
            // 닫는 태그 줄에 붙은 주석은 그 블록 것이다. 다음 블록의 제목으로 읽지 않는다.
            Assert.Equal("터미널 / 여러 줄 블록 / 끝에 붙인 설명", Note("MULTI"));
            Assert.Equal("터미널 / 안의 설명", Note("INSIDE"));

            Assert.Equal(string.Empty, PlcMapReader.Parse("<Root><Block Name='X' DeviceCode='D' HeadDevice='1'><Item Name='A' /></Block></Root>").Blocks[0].Note);
        }

        [Fact]
        public void Search_finds_long_words_by_short_map_names_and_meanings_in_notes()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("scenario", "UNLOADER_MAP.xml"), null, "UNLOADER");

            // 실제 모델이 친 말: MAP은 STATE·REQUEST로 적었다.
            var english = TagSearch.Find(catalog, "port status req");
            Assert.Equal("REQUEST_PORT_STATE_BLOCK", english[0].Name);
            Assert.False(english[0].ByNote);

            // MAP에 없는 이름을 MAP처럼 이어 적었다: 낱말로 나눠 찾는다. 그대로 맞는 이름이 있으면 나누지 않는다.
            foreach (var joined in new[] { "port_status_request", "PORT-STATUS-REQ", "port_state_request_block" })
                Assert.Equal("REQUEST_PORT_STATE_BLOCK", TagSearch.Find(catalog, joined)[0].Name);
            Assert.All(TagSearch.Find(catalog, "PORT_MOVE_REQUEST"), m => Assert.Equal("PORT_MOVE_REQUEST_01_BLOCK", m.Block.Name));
            Assert.Empty(TagSearch.Find(catalog, "port_zzzz"));

            // 사양서의 한글 이름은 MAP 주석(묶음 제목)에 있다.
            var korean = TagSearch.Find(catalog, "포트 상태 요청");
            Assert.Equal("REQUEST_PORT_STATE_BLOCK", korean[0].Name);
            Assert.True(korean[0].ByNote);
            Assert.Contains("포트 상태 요청", korean[0].Block.Note);

            // 줄임말은 낱말 단위로만 맞춘다: EQUIPMENT의 EQ가 REQUEST 가운데에 맞지 않는다.
            Assert.DoesNotContain(TagSearch.Find(catalog, "equipment"), m => m.Block.Name == "REQUEST_PORT_STATE_BLOCK");
            Assert.Contains(TagSearch.Find(catalog, "equipment status"), m => m.Name == "EQUIPMENT_STATE_BLOCK");
            Assert.Equal("EQUIPMENT_STATE_BLOCK", TagSearch.Find(catalog, "equipment state")[0].Name);

            // 이름으로 찾은 것이 있으면 줄임말로 넓히지 않는다(QTY를 치면 COUNT까지 나오지 않게). 없을 때만 넓힌다.
            var eq01 = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, null);
            Assert.Equal(new[] { "LOT_START_REQ.QTY" }, TagSearch.Find(eq01, "qty").Select(m => m.Name));
            Assert.Contains(TagSearch.Find(eq01, "quantity"), m => m.Name == "LOT_START_REQ.QTY");
            var block = eq01.FindBlock("LOT_START_REQ")!;
            Assert.Equal("QTY", TagSearch.FindItems(eq01, block, "quantity").Single().Item!.Name);
        }

        [Fact]
        public void IoConfig_picks_tags_of_the_driver_and_block_from_args()
        {
            var tags = IoConfigReader.Load(TestSupport.Sample("IOConfig.json"), "EQ01_PLC");

            Assert.Equal(5, tags.Count);
            Assert.DoesNotContain(tags, t => t.IoName == "EQ02_STATUS");
            var request = tags.Single(t => t.IoName == "EQ01_LOT_START_REQ");
            Assert.Equal("LOT_START_REQ", request.BlockName); // outdriver
            Assert.Equal("0,,0", request.InitValue);
        }

        [Fact]
        public void IoConfig_reads_args_written_as_text_like_client()
        {
            // args[0]이 JSON 배열을 글자로 담은 경우: "[\"BLK\", 3]"
            var json = @"{ ""IOS"": [ { ""groupkey"": ""G"", ""iodata"": [ { ""IOName"": ""T1"", ""IOProperty"": { ""indriver"": { ""name"": ""P"", ""args"": [ ""[\""BLK\"", 3]"" ] } } } ] } ] }";
            var tag = Assert.Single(IoConfigReader.Parse(json, "p"));
            Assert.Equal("BLK", tag.BlockName);
        }

        [Fact]
        public void Catalog_finds_block_by_ioname_or_block_name_and_warns_on_missing_blocks()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");

            Assert.Equal("LOT_START_REQ", catalog.FindBlock("EQ01_LOT_START_REQ")!.Name);
            Assert.Equal("LOT_START_REQ", catalog.FindBlock("lot_start_req")!.Name);
            Assert.Null(catalog.FindBlock("NOPE"));
            Assert.Empty(catalog.Warnings);

            var broken = new TagCatalog(catalog.Blocks, new[] { new IoTag("X", "P", "MISSING", null, null, null, false) });
            Assert.Contains(broken.Warnings, w => w.Contains("MISSING"));
        }

        /// <summary>값 글자는 클라이언트가 같은 워드에서 받는 글자와 같다(README의 표).</summary>
        [Theory]
        [InlineData(ItemRepresentation.I, "65535", 1, new ushort[] { 0xFFFF })]
        [InlineData(ItemRepresentation.I, "70000", 2, new ushort[] { 0x1170, 0x0001 })]
        [InlineData(ItemRepresentation.SI, "-1", 1, new ushort[] { 0xFFFF })]
        [InlineData(ItemRepresentation.DBL, "4464.1", 2, new ushort[] { 0x1170, 0x0001 })]
        [InlineData(ItemRepresentation.DBL, "12.34", 1, new ushort[] { 0x220C })]
        [InlineData(ItemRepresentation.SDBL, "-2.65535", 2, new ushort[] { 0xFFFE, 0xFFFF })]
        [InlineData(ItemRepresentation.SDBL, "-2.5", 1, new ushort[] { 0x05FE })]
        [InlineData(ItemRepresentation.EXP, "12345E-2", 2, new ushort[] { 0x3039, 0xFFFE })]
        [InlineData(ItemRepresentation.EXP, "7E0", 2, new ushort[] { 0x0007, 0x0000 })]
        [InlineData(ItemRepresentation.EXP, "0E+16844", 2, new ushort[] { 0x0000, 0x41CC })]
        [InlineData(ItemRepresentation.H, "1234ABCD", 2, new ushort[] { 0xABCD, 0x1234 })]
        [InlineData(ItemRepresentation.A, "LOT1", 2, new ushort[] { 0x4F4C, 0x3154 })]
        [InlineData(ItemRepresentation.B, "0000000000000101", 1, new ushort[] { 0x0005 })]
        [InlineData(ItemRepresentation.BIT, "1", 1, new ushort[] { 0x0001 })]
        public void Codec_round_trips(ItemRepresentation representation, string text, int words, ushort[] expected)
        {
            if (text == "-2.65535")
            {
                // 클라이언트 PLC 드라이버는 소수 쪽 4자리까지만 받으므로 이 값은 읽기에서만 나온다.
                Assert.Equal(text, ItemCodec.Decode(representation, expected));
                return;
            }

            var encoded = ItemCodec.Encode(representation, text, words);
            Assert.Equal(expected, encoded);
            Assert.Equal(text, ItemCodec.Decode(representation, encoded));
        }

        [Theory]
        [InlineData(ItemRepresentation.DBL, "4464.10", 2, new ushort[] { 0x1170, 0x0001 })] // 소수 쪽 뒤의 0은 뗀다
        [InlineData(ItemRepresentation.DBL, "4464.0001", 2, new ushort[] { 0x1170, 0x0001 })]
        [InlineData(ItemRepresentation.DBL, "7", 2, new ushort[] { 0x0007, 0x0000 })]
        [InlineData(ItemRepresentation.SDBL, "-2.0001", 2, new ushort[] { 0xFFFE, 0x0001 })]
        [InlineData(ItemRepresentation.SDBL, "-0", 2, new ushort[] { 0x0000, 0x0000 })] // 소수가 없으면 -0은 0이다
        [InlineData(ItemRepresentation.EXP, "1.25E3", 2, new ushort[] { 125, 1 })]
        [InlineData(ItemRepresentation.EXP, "25.5", 2, new ushort[] { 255, 0xFFFF })]
        [InlineData(ItemRepresentation.A, "AB", 2, new ushort[] { 0x4241, 0x0000 })] // 남는 자리는 NUL
        [InlineData(ItemRepresentation.BIT, "011", 3, new ushort[] { 0, 1, 1 })]
        public void Codec_encodes_like_client(ItemRepresentation representation, string text, int words, ushort[] expected)
        {
            Assert.Equal(expected, ItemCodec.Encode(representation, text, words));
        }

        [Fact]
        public void Codec_applies_multiplier_like_client()
        {
            Assert.Equal("12.3", ItemCodec.Decode(ItemRepresentation.I, new ushort[] { 123 }, 0.1));
            Assert.Equal(new ushort[] { 123 }, ItemCodec.Encode(ItemRepresentation.I, "12.3", 1, 0.1));
            Assert.Equal("-0.5", ItemCodec.Decode(ItemRepresentation.SI, new ushort[] { 0xFFFB }, 0.1));
            Assert.Equal(new ushort[] { 0xFFFB }, ItemCodec.Encode(ItemRepresentation.SI, "-0.5", 1, 0.1));
            Assert.Equal("ABC", ItemCodec.Decode(ItemRepresentation.A, new ushort[] { 0x4241, 0x0043, 0x0000 }));
        }

        [Theory]
        [InlineData(ItemRepresentation.I, "65536", 1)]
        [InlineData(ItemRepresentation.SI, "40000", 1)]
        [InlineData(ItemRepresentation.A, "TOO LONG", 2)]
        [InlineData(ItemRepresentation.H, "12345", 1)]
        [InlineData(ItemRepresentation.EXP, "1E0", 1)]
        [InlineData(ItemRepresentation.EXP, "40000E1", 2)]
        [InlineData(ItemRepresentation.DBL, "4464.12345", 2)]
        [InlineData(ItemRepresentation.DBL, "256.1", 1)]
        [InlineData(ItemRepresentation.DBL, "-1.5", 2)]
        [InlineData(ItemRepresentation.SDBL, "-129", 1)]
        [InlineData(ItemRepresentation.SDBL, "-0.5", 2)] // 부호가 정수 쪽에만 있어 0.5가 된다
        [InlineData(ItemRepresentation.SDBL, "-0.05", 1)]
        [InlineData(ItemRepresentation.BIT, "2", 1)]
        [InlineData(ItemRepresentation.BIT, "10", 3)]
        public void Codec_rejects_values_that_do_not_fit(ItemRepresentation representation, string text, int words)
        {
            Assert.Throws<FormatException>(() => ItemCodec.Encode(representation, text, words));
        }
    }
}
