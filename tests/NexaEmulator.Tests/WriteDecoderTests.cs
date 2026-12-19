using System.Linq;
using NexaEmulator.Tags;
using NexaLogic.Plc.Simulator;
using Xunit;

namespace NexaEmulator.Tests
{
    public class WriteDecoderTests
    {
        private static TagCatalog Catalog() =>
            TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");

        [Fact]
        public void Word_write_over_a_whole_block_decodes_every_item()
        {
            var words = new ushort[12];
            words[0] = 1;
            ItemCodec.Encode(ItemRepresentation.A, "LOT1", 10).CopyTo(words, 1);
            words[11] = 25;

            var items = WriteDecoder.Decode(Catalog(), McDevice.D, 2000, words, null);

            Assert.Equal(new[] { "REQ", "LOT_ID", "QTY" }, items.Select(i => i.Item.Name));
            Assert.Equal(new[] { "1", "LOT1", "25" }, items.Select(i => i.Value));
            Assert.Equal(new[] { "D2000", "D2001", "D2011" }, items.Select(i => i.Address));
            Assert.Equal(new[] { 0, 1, 11 }, items.Select(i => i.DataStart));
            Assert.Equal(new[] { 1, 10, 1 }, items.Select(i => i.DataLength));
            Assert.Equal("A×10", items[1].Type);
        }

        [Fact]
        public void Partly_written_item_has_no_value()
        {
            var items = WriteDecoder.Decode(Catalog(), McDevice.D, 2005, new ushort[] { 0x4141, 0x4141 }, null);

            var lotId = Assert.Single(items);
            Assert.Equal("LOT_ID", lotId.Item.Name);
            Assert.False(lotId.IsComplete);
            Assert.Equal(0, lotId.DataStart);
            Assert.Equal(2, lotId.DataLength);
        }

        [Fact]
        public void Word_bits_and_bit_device_writes_decode_per_point()
        {
            var catalog = Catalog();

            var status = WriteDecoder.Decode(catalog, McDevice.W, 0x1000, new ushort[] { 0b10 }, null);
            Assert.Equal(new[] { "ALIVE", "RUN" }, status.Select(i => i.Item.Name));
            Assert.Equal(new[] { "0", "1" }, status.Select(i => i.Value));
            Assert.Equal(new[] { "W1000.0", "W1000.1" }, status.Select(i => i.Address));

            var bits = WriteDecoder.Decode(catalog, McDevice.B, 0x1A1, null, new[] { true, false });
            Assert.Equal(new[] { "BUSY", "COMPLETE" }, bits.Select(i => i.Item.Name));
            Assert.Equal(new[] { "1", "0" }, bits.Select(i => i.Value));
            Assert.Equal(new[] { 0, 1 }, bits.Select(i => i.DataStart));

            // 비트 장치에 워드 단위로 쓰면 앞 점이 아래 비트이고, 데이터 위치는 워드로 센다.
            var packed = WriteDecoder.Decode(catalog, McDevice.B, 0x1A0, new ushort[] { 0b101 }, null);
            Assert.Equal(new[] { "1", "0", "1" }, packed.Select(i => i.Value));
            Assert.All(packed, i => Assert.Equal(0, i.DataStart));
        }

        [Fact]
        public void Display_text_adds_hex_only_to_plain_integers()
        {
            var words = new ushort[12];
            words[0] = 1;
            ItemCodec.Encode(ItemRepresentation.A, "LOT1", 10).CopyTo(words, 1);
            words[11] = 25;
            var items = WriteDecoder.Decode(Catalog(), McDevice.D, 2000, words, null);
            Assert.Equal(new[] { "1 (0x0001)", "LOT1", "25 (0x0019)" }, items.Select(i => i.DisplayText));

            // 2워드 I는 8자리. 배율이 있는 항목(PRESSURE ×0.1)과 EXP는 그대로.
            var process = WriteDecoder.Decode(Catalog(), McDevice.ZR, 100, new ushort[] { 255, 0xFFFF, 0x0001, 0x0001, 25 }, null);
            Assert.Equal(new[] { "TEMPERATURE", "COUNT", "PRESSURE" }, process.Select(i => i.Item.Name));
            Assert.Equal("255E-1", process[0].DisplayText);
            Assert.Equal("65537 (0x00010001)", process[1].DisplayText);
            Assert.Equal(process[2].ValueText, process[2].DisplayText);
            Assert.DoesNotContain("0x", process[2].DisplayText);

            // SI는 워드 비트 그대로 보인다: -1 → 0xFFFF(1워드), 0xFFFFFFFF(2워드).
            var block = new PlcBlock("SIGNED", McDevice.D, 3000, 3, new[]
            {
                new PlcItem("ONE", 0, -1, 1, ItemRepresentation.SI),
                new PlcItem("TWO", 1, -1, 2, ItemRepresentation.SI),
            });
            Assert.Equal("-1 (0xFFFF)", new DecodedItem(block, block.FindItem("ONE")!, "-1", 0, 1).DisplayText);
            Assert.Equal("-1 (0xFFFFFFFF)", new DecodedItem(block, block.FindItem("TWO")!, "-1", 1, 2).DisplayText);

            // 일부만 쓴 항목은 값이 없다는 글 그대로.
            Assert.Equal("(일부만 썼다)", new DecodedItem(block, block.FindItem("ONE")!, null, 0, 1).DisplayText);
        }

        [Fact]
        public void Write_outside_the_map_decodes_nothing()
        {
            Assert.Empty(WriteDecoder.Decode(Catalog(), McDevice.D, 5000, new ushort[] { 1, 2 }, null));
            Assert.Equal("I (×0.1)", Catalog().FindBlock("PROCESS_DATA")!.FindItem("PRESSURE")!.RepresentationText);
        }
    }
}
