using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaLogic.Plc.Simulator;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>장치가 MAP 항목 단위 읽기·쓰기를 MC 회선 값과 맞게 하는지, 클라이언트 쓰기를 블록 알림으로 주는지.</summary>
    public class DeviceTests
    {
        private static TagCatalog SampleCatalog() =>
            TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");

        private static async Task<PlcDevice> StartAsync()
        {
            var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, SampleCatalog());
            await device.StartAsync();
            return device;
        }

        [Fact]
        public async Task Host_writes_reach_the_wire_in_plc_layout()
        {
            await using var device = await StartAsync();
            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);

            device.WriteItem("EQ01_PROCESS_DATA", "TEMPERATURE", "255E-1");
            device.WriteItem("EQ01_PROCESS_DATA", "COUNT", "70000");
            device.WriteItem("EQ01_PROCESS_DATA", "PRESSURE", "12.3"); // Multiplier 0.1: PLC에는 123
            Assert.Equal(new ushort[] { 0x00FF, 0xFFFF, 0x1170, 0x0001, 123 }, await client.ReadWordsAsync(McTestClient.ZR, 100, 5));
            Assert.Equal("255E-1,70000,12.3", device.ReadBlock(device.RequireBlock("PROCESS_DATA")));

            device.WriteItem("EQ01_STATUS", "RUN", "1");
            device.WriteItem("EQ01_STATUS", "MODE", "3");
            Assert.Equal(new ushort[] { 0x0002, 3 }, await client.ReadWordsAsync(McTestClient.W, 0x1000, 2));

            // B(비트 장치)를 워드 단위로 읽으면 16점이 한 워드, 앞 번호가 아래 비트.
            device.WriteItem("EQ01_SIGNAL", "BUSY", "1");
            device.WriteItem("EQ01_SIGNAL", "COMPLETE", "1");
            Assert.Equal(new ushort[] { 0x0006 }, await client.ReadWordsAsync(McTestClient.B, 0x1A0, 1));
        }

        [Fact]
        public async Task Bit_item_write_keeps_the_other_bits_of_the_word()
        {
            await using var device = await StartAsync();
            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
            await client.WriteWordsAsync(McTestClient.W, 0x1000, 0xFF00);

            device.WriteItem("EQ01_STATUS", "ALIVE", "1");
            Assert.Equal(new ushort[] { 0xFF01 }, await client.ReadWordsAsync(McTestClient.W, 0x1000, 1));
            device.WriteItem("EQ01_STATUS", "ALIVE", "0");
            Assert.Equal(new ushort[] { 0xFF00 }, await client.ReadWordsAsync(McTestClient.W, 0x1000, 1));
        }

        [Fact]
        public async Task Word_bit_items_span_words_and_bit_device_items_span_points()
        {
            var map = PlcMapReader.Parse(
                "<PLCDriver><BlockMap>" +
                "<Block Name='WB' DeviceCode='W' HeadDevice='100' Points='2'>" +
                "<Item Name='HI' Offset='0:16' Points='1:1' Representation='BIT' />" +
                "<Item Name='NIB' Offset='0:14' Points='4:4' Representation='BIT' /></Block>" +
                "<Block Name='BB' DeviceCode='B' HeadDevice='200' Points='16'>" +
                "<Item Name='P0' Offset='0' Points='1' Representation='BIT' />" +
                "<Item Name='P1_3' Offset='1' Points='3' Representation='BIT' /></Block>" +
                "</BlockMap></PLCDriver>");
            await using var device = new PlcDevice("T", IPAddress.Loopback, 0, new TagCatalog(map.Blocks, new IoTag[0]));
            await device.StartAsync();
            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);

            // NIB는 W100의 비트 14·15와 W101의 비트 0·1(앞 비트가 앞 글자).
            device.WriteItem("WB", "NIB", "1011");
            Assert.Equal(new ushort[] { 0x4000, 0x0003 }, await client.ReadWordsAsync(McTestClient.W, 0x100, 2));
            Assert.Equal("1", device.ReadItem("WB", "HI")); // "0:16" = W101의 비트 0
            await client.WriteWordsAsync(McTestClient.W, 0x100, 0x8000, 0x0002);
            Assert.Equal("0101", device.ReadItem("WB", "NIB"));
            Assert.Equal("0,0101", device.ReadBlock(device.RequireBlock("WB")));

            // 비트 장치: B200..B203 = 1,0,1,1이면 클라이언트는 P0=1, P1_3=011로 받는다.
            device.WriteBlock(device.RequireBlock("BB"), "1,011");
            Assert.Equal(new ushort[] { 0x000D }, await client.ReadWordsAsync(McTestClient.B, 0x200, 1));
            Assert.Equal("1,011", device.ReadBlock(device.RequireBlock("BB")));
            Assert.Throws<System.FormatException>(() => device.WriteItem("BB", "P1_3", "1"));
        }

        [Fact]
        public async Task Client_writes_are_read_back_per_item_and_notified_per_block()
        {
            await using var device = await StartAsync();
            var written = new List<BlockWrittenEventArgs>();
            device.BlockWritten += (s, e) => { lock (written) written.Add(e); };
            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);

            // 클라이언트가 LOT_START_REQ 블록 전체를 한 번에 쓴다: REQ=1, LOT_ID="LOT-0001", QTY=25.
            var block = new List<ushort> { 1 };
            block.AddRange(ItemCodec.Encode(ItemRepresentation.A, "LOT-0001", 10));
            block.Add(25);
            await client.WriteWordsAsync(McTestClient.D, 2000, block.ToArray());

            Assert.Equal("1", device.ReadItem("EQ01_LOT_START_REQ", "REQ"));
            Assert.Equal("LOT-0001", device.ReadItem("EQ01_LOT_START_REQ", "LOT_ID"));
            Assert.Equal("25", device.ReadItem("EQ01_LOT_START_REQ", "QTY"));
            Assert.Equal("1,LOT-0001,25", device.ReadBlock(device.RequireBlock("LOT_START_REQ")));

            var single = Assert.Single(written);
            Assert.Equal("LOT_START_REQ", single.Block.Name);
            Assert.Equal(McWriteSource.Client, single.Source);

            // 옆 블록(D2100)에 쓰면 LOT_START_REQ는 알리지 않는다.
            written.Clear();
            device.WriteItem("EQ01_LOT_START_REPLY", "REPLY", "1");
            Assert.Equal(new[] { "LOT_START_REPLY" }, written.Select(w => w.Block.Name));
            Assert.Equal(McWriteSource.Host, written[0].Source);
        }

        [Fact]
        public async Task Block_write_uses_comma_separated_values_like_client()
        {
            await using var device = await StartAsync();
            var reply = device.RequireBlock("EQ01_LOT_START_REPLY");

            device.WriteBlock(reply, "1,2");
            Assert.Equal("1,2", device.ReadBlock(reply));
            Assert.Throws<System.FormatException>(() => device.WriteBlock(reply, "1,2,3"));
        }

        [Fact]
        public async Task Block_write_is_one_memory_write_and_writes_nothing_when_a_value_is_wrong()
        {
            await using var device = await StartAsync();
            var request = device.RequireBlock("LOT_START_REQ");
            var writes = new List<McDeviceWrittenEventArgs>();
            var blocks = new List<string>();
            device.Written += (s, e) => { lock (writes) writes.Add(e); };
            device.BlockWritten += (s, e) => { lock (blocks) blocks.Add(e.Block.Name); };

            // 항목 셋을 한 번에 쓴다: 클라이언트는 반쯤 바뀐 블록을 읽지 않고, 알림·통신 기록도 하나다.
            device.WriteBlock(request, "1,LOT-0001,25");
            var write = Assert.Single(writes);
            Assert.Equal(2000, write.StartNumber);
            Assert.Equal(12, write.Count);
            Assert.Equal(new[] { "LOT_START_REQ" }, blocks);
            Assert.Equal("1,LOT-0001,25", device.ReadBlock(request));

            // 값 하나가 틀리면 앞 항목도 쓰지 않는다.
            writes.Clear();
            Assert.Throws<System.FormatException>(() => device.WriteBlock(request, "0,LOT-0002,-1"));
            Assert.Empty(writes);
            Assert.Equal("1,LOT-0001,25", device.ReadBlock(request));

            // 값이 항목보다 적으면 남은 항목은 그대로 두고, 쓰는 항목 자리만 쓴다.
            device.WriteBlock(request, "0");
            Assert.Equal("0,LOT-0001,25", device.ReadBlock(request));
            Assert.Equal(1, Assert.Single(writes).Count);
        }

        [Fact]
        public async Task Word_bit_items_written_together_keep_the_other_bits()
        {
            var map = PlcMapReader.Parse(
                "<PLCDriver><BlockMap><Block Name='WB' DeviceCode='W' HeadDevice='100' Points='2'>" +
                "<Item Name='A' Offset='0:0' Points='1:1' Representation='BIT' />" +
                "<Item Name='NUM' Offset='1' Points='1' Representation='I' />" +
                "<Item Name='C' Offset='0:2' Points='1:1' Representation='BIT' />" +
                "</Block></BlockMap></PLCDriver>");
            await using var device = new PlcDevice("T", IPAddress.Loopback, 0, new TagCatalog(map.Blocks, new IoTag[0]));
            await device.StartAsync();
            device.Memory.WriteWords(McDevice.W, 0x100, new ushort[] { 0x8002, 7 });

            device.WriteBlock(device.RequireBlock("WB"), "1,9,1");
            Assert.Equal(new ushort[] { 0x8007, 9 }, device.Memory.ReadWords(McDevice.W, 0x100, 2)); // 비트 1과 15는 그대로
        }

        [Fact]
        public async Task Bit_item_toggling_does_not_overwrite_client_writes_to_the_same_word()
        {
            await using var device = await StartAsync();
            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);

            // 에뮬레이터는 W1000의 비트 0(ALIVE)만 계속 뒤집고, 클라이언트는 위쪽 바이트에 번호를 쓰고 곧바로 읽는다.
            // 워드를 읽어 고친 뒤 통째로 다시 쓰면, 그 사이에 클라이언트가 쓴 번호가 이전 번호로 돌아간다.
            using var stop = new CancellationTokenSource();
            var host = Task.Run(() =>
            {
                var on = false;
                while (!stop.IsCancellationRequested)
                {
                    on = !on;
                    device.WriteItem("EQ01_STATUS", "ALIVE", on ? "1" : "0");
                }
            });

            try
            {
                for (var k = 1; k <= 300; k++)
                {
                    await client.WriteWordsAsync(McTestClient.W, 0x1000, (ushort)((k & 0xFF) << 8));
                    var word = (await client.ReadWordsAsync(McTestClient.W, 0x1000, 1))[0];
                    Assert.Equal(k & 0xFF, word >> 8);
                }
            }
            finally
            {
                stop.Cancel();
                await host;
            }
        }

        [Fact]
        public async Task Client_reads_are_reported_per_request_only_while_someone_listens()
        {
            await using var device = await StartAsync();
            device.Memory.WriteWords(McDevice.W, 0x1000, new ushort[] { 0x0003, 0x0005 });
            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
            var reads = new List<McDeviceReadEventArgs>();
            EventHandler<McDeviceReadEventArgs> handler = (s, e) => { lock (reads) reads.Add(e); };

            device.Read += handler;
            await client.ReadWordsAsync(McTestClient.W, 0x1000, 2);
            device.Read -= handler;
            await client.ReadWordsAsync(McTestClient.W, 0x1000, 2);

            var read = Assert.Single(reads);
            var block = Assert.Single(read.Blocks);
            Assert.Equal((McDevice.W, 0x1000), (block.Device, block.StartNumber));
            Assert.Equal(new ushort[] { 0x0003, 0x0005 }, block.Words);
            Assert.Equal(new[] { "EQ_STATUS" }, device.Catalog.Blocks.Where(b => b.Overlaps(block)).Select(b => b.Name));
        }

        [Fact]
        public async Task Bit_device_items_with_a_gap_leave_the_gap_point_alone()
        {
            var map = PlcMapReader.Parse(
                "<PLCDriver><BlockMap><Block Name='BB' DeviceCode='B' HeadDevice='0' Points='20'>" +
                "<Item Name='A' Offset='0' Points='1' Representation='BIT' />" +
                "<Item Name='C' Offset='18' Points='1' Representation='BIT' />" +
                "</Block></BlockMap></PLCDriver>");
            await using var device = new PlcDevice("T", IPAddress.Loopback, 0, new TagCatalog(map.Blocks, new IoTag[0]));
            await device.StartAsync();
            device.Memory.WriteBits(McDevice.B, 1, new[] { true });
            device.Memory.WriteBits(McDevice.B, 17, new[] { true });
            var writes = new List<McDeviceWrittenEventArgs>();
            device.Written += (s, e) => writes.Add(e);

            device.WriteBlock(device.RequireBlock("BB"), "1,1");

            Assert.Equal(new[] { true, true }, device.Memory.ReadBits(McDevice.B, 0, 2));
            Assert.Equal(new[] { true, true, false }, device.Memory.ReadBits(McDevice.B, 17, 3));
            Assert.Single(writes);
        }

        [Fact]
        public async Task Copy_moves_raw_words_when_both_items_have_the_same_shape()
        {
            var map = PlcMapReader.Parse(
                "<PLCDriver><BlockMap><Block Name='SRC' DeviceCode='D' HeadDevice='100' Points='4'>" +
                "<Item Name='V' Offset='0' Points='2' Representation='DBL' />" +
                "<Item Name='T' Offset='2' Points='2' Representation='A' /></Block>" +
                "<Block Name='DST' DeviceCode='D' HeadDevice='200' Points='4'>" +
                "<Item Name='V' Offset='0' Points='2' Representation='DBL' />" +
                "<Item Name='N' Offset='2' Points='1' Representation='I' /></Block>" +
                "</BlockMap></PLCDriver>");
            await using var device = new PlcDevice("T", IPAddress.Loopback, 0, new TagCatalog(map.Blocks, new IoTag[0]));
            await device.StartAsync();
            var source = device.RequireBlock("SRC");
            var target = device.RequireBlock("DST");

            // 소수 워드 10은 "4464.10"으로 읽힌다. 글자로 다시 쓰면 1이 되지만, 같은 모양끼리는 워드를 그대로 옮긴다.
            device.Memory.WriteWords(McDevice.D, 100, new ushort[] { 4464, 10 });
            Assert.Equal("4464.10", device.CopyItem(source, source.FindItem("V")!, target, target.FindItem("V")!));
            Assert.Equal(new ushort[] { 4464, 10 }, device.Memory.ReadWords(McDevice.D, 200, 2));

            // 모양이 다르면 글자로 옮긴다.
            device.WriteItem(source, source.FindItem("T")!, "42");
            Assert.Equal("42", device.CopyItem(source, source.FindItem("T")!, target, target.FindItem("N")!));
            Assert.Equal("42", device.ReadItem(target, target.FindItem("N")!));
        }

        [Fact]
        public async Task Unknown_tag_or_item_is_reported_by_name()
        {
            await using var device = await StartAsync();
            var tag = Assert.Throws<KeyNotFoundException>(() => device.ReadItem("NOPE", "X"));
            Assert.Contains("NOPE", tag.Message);
            var item = Assert.Throws<KeyNotFoundException>(() => device.ReadItem("EQ01_STATUS", "NOPE"));
            Assert.Contains("EQ_STATUS", item.Message);
        }
    }
}
