using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaLogic.Plc.Simulator;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>클라이언트처럼 MC 프레임으로 쓰기: 클라이언트 쓰기로 받아지고, 적은 항목 사이의 값은 그대로 두며, 통신 이상도 받는다.</summary>
    public class ClientWriterTests
    {
        private static async Task<PlcDevice> StartAsync()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
            var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, catalog);
            await device.StartAsync();
            return device;
        }

        private static List<BlockWrittenEventArgs> Record(PlcDevice device)
        {
            var written = new List<BlockWrittenEventArgs>();
            device.BlockWritten += (s, e) => { lock (written) written.Add(e); };
            return written;
        }

        [Fact]
        public async Task Word_items_go_as_one_client_write_that_keeps_the_items_in_between()
        {
            await using var device = await StartAsync();
            device.WriteItem("EQ01_LOT_START_REQ", "LOT_ID", "LOT-7");
            var written = Record(device);
            using var writer = new ClientWriter(device);

            var text = await writer.WriteAsync("EQ01_LOT_START_REQ.QTY = 25; EQ01_LOT_START_REQ.REQ = 1");
            Assert.Equal("EQ01_LOT_START_REQ.QTY ← 25, .REQ ← 1", text);
            Assert.Equal("1", device.ReadItem("EQ01_LOT_START_REQ", "REQ"));
            Assert.Equal("25", device.ReadItem("EQ01_LOT_START_REQ", "QTY"));
            Assert.Equal("LOT-7", device.ReadItem("EQ01_LOT_START_REQ", "LOT_ID"));

            lock (written)
            {
                // 메모리 쓰기 하나가 블록 하나에 닿았다: D2000부터 12워드, 클라이언트 쓰기.
                var write = Assert.Single(written);
                Assert.Equal("LOT_START_REQ", write.Block.Name);
                Assert.Equal(McWriteSource.Client, write.Source);
                Assert.Equal(2000, write.Write.StartNumber);
                Assert.Equal(12, write.Write.Count);
            }

            Assert.Equal(1, device.ConnectedClientCount);
        }

        [Fact]
        public async Task Word_bit_and_bit_device_items_keep_the_other_bits()
        {
            await using var device = await StartAsync();
            device.WriteItem("EQ01_STATUS", "ALIVE", "1");
            device.WriteItem("EQ01_STATUS", "MODE", "3");
            device.WriteItem("EQ01_SIGNAL", "READY", "1");
            var written = Record(device);
            using var writer = new ClientWriter(device);

            await writer.WriteAsync("EQ01_STATUS.RUN = 1\nEQ01_SIGNAL.COMPLETE = 1");
            Assert.Equal("1", device.ReadItem("EQ01_STATUS", "ALIVE"));
            Assert.Equal("1", device.ReadItem("EQ01_STATUS", "RUN"));
            Assert.Equal("3", device.ReadItem("EQ01_STATUS", "MODE"));
            Assert.Equal("1", device.ReadItem("EQ01_SIGNAL", "READY"));
            Assert.Equal("0", device.ReadItem("EQ01_SIGNAL", "BUSY"));
            Assert.Equal("1", device.ReadItem("EQ01_SIGNAL", "COMPLETE"));

            lock (written)
            {
                // 워드 비트 항목은 그 워드 하나(W1000), 비트 장치는 적은 점(B1A2)만 보낸다. 적은 순서대로.
                Assert.Equal(new[] { "EQ_STATUS", "EQ_SIGNAL" }, written.Select(w => w.Block.Name));
                Assert.All(written, w => Assert.Equal(McWriteSource.Client, w.Source));
                Assert.Equal((0x1000, 1), (written[0].Write.StartNumber, written[0].Write.Count));
                Assert.Equal((0x1A2, 1), (written[1].Write.StartNumber, written[1].Write.Count));
            }

            // 0을 쓰면 그 비트만 내린다.
            await writer.WriteAsync("EQ01_STATUS.ALIVE = 0; EQ01_SIGNAL.READY = 0");
            Assert.Equal("0", device.ReadItem("EQ01_STATUS", "ALIVE"));
            Assert.Equal("1", device.ReadItem("EQ01_STATUS", "RUN"));
            Assert.Equal("0", device.ReadItem("EQ01_SIGNAL", "READY"));
            Assert.Equal("1", device.ReadItem("EQ01_SIGNAL", "COMPLETE"));

            // 떨어진 두 점(B1A0, B1A2)을 쓰면 사이의 BUSY(B1A1)는 지금 값을 담아 보낸다.
            device.WriteItem("EQ01_SIGNAL", "BUSY", "1");
            lock (written) written.Clear();
            await writer.WriteAsync("EQ01_SIGNAL.READY = 1; EQ01_SIGNAL.COMPLETE = 0");
            Assert.Equal("1,1,0", device.ReadBlock(device.RequireBlock("EQ_SIGNAL")));
            lock (written) Assert.Equal((0x1A0, 3), (Assert.Single(written).Write.StartNumber, written[0].Write.Count));
        }

        [Fact]
        public async Task Placeholders_use_the_values_now_and_bad_lines_send_nothing()
        {
            await using var device = await StartAsync();
            device.WriteItem("EQ01_LOT_START_REQ", "QTY", "7");
            var written = Record(device);
            using var writer = new ClientWriter(device);

            await writer.WriteAsync("EQ01_LOT_START_REPLY.RESULT = {EQ01_LOT_START_REQ.QTY}");
            Assert.Equal("7", device.ReadItem("EQ01_LOT_START_REPLY", "RESULT"));

            lock (written) written.Clear();
            Assert.ThrowsAny<Exception>(() => writer.WriteAsync("EQ01_LOT_START_REPLY.REPLY = 1; NO_SUCH.TAG = 1").GetAwaiter().GetResult());
            Assert.ThrowsAny<FormatException>(() => writer.WriteAsync("EQ01_LOT_START_REPLY.REPLY = 1; EQ01_LOT_START_REQ.QTY = abc").GetAwaiter().GetResult());
            Assert.Contains("쓸 값이 없다", Assert.Throws<FormatException>(() => writer.WriteAsync(" ").GetAwaiter().GetResult()).Message);
            Assert.Equal("0", device.ReadItem("EQ01_LOT_START_REPLY", "REPLY"));
            lock (written) Assert.Empty(written);
        }

        [Fact]
        public async Task Faults_reject_the_write_and_a_dropped_connection_is_opened_again()
        {
            await using var device = await StartAsync();
            using var writer = new ClientWriter(device, TimeSpan.FromSeconds(2));
            device.SetFaults(new CommFaults { Scope = FaultScope.Writes, Response = FaultResponse.ErrorEndCode, EndCode = 0xC05B, Count = 1 });

            var rejected = await Assert.ThrowsAsync<ClientWriteException>(() => writer.WriteAsync("EQ01_LOT_START_REQ.REQ = 1"));
            Assert.Contains("C05B", rejected.Message);
            Assert.Equal("0", device.ReadItem("EQ01_LOT_START_REQ", "REQ"));

            // 횟수 1을 다 썼다. 같은 연결로 다시 된다.
            await writer.WriteAsync("EQ01_LOT_START_REQ.REQ = 1");
            Assert.Equal("1", device.ReadItem("EQ01_LOT_START_REQ", "REQ"));

            // 장치가 연결을 끊으면 다음 쓰기 때 다시 붙는다.
            device.DisconnectClients();
            await TestSupport.EventuallyAsync(() => device.ConnectedClientCount == 0, "연결이 끊긴다");
            await writer.WriteAsync("EQ01_LOT_START_REQ.REQ = 0");
            Assert.Equal("0", device.ReadItem("EQ01_LOT_START_REQ", "REQ"));

            // 받지 않기 중이면 붙지 않는다.
            device.Suspend();
            var suspended = await Assert.ThrowsAsync<ClientWriteException>(() => writer.WriteAsync("EQ01_LOT_START_REQ.REQ = 1"));
            Assert.Contains("접속을 받지 않는다", suspended.Message);
            device.Resume();
            await writer.WriteAsync("EQ01_LOT_START_REQ.REQ = 1");
            Assert.Equal("1", device.ReadItem("EQ01_LOT_START_REQ", "REQ"));
        }

        [Fact]
        public async Task No_response_times_out_and_the_next_write_connects_again()
        {
            await using var device = await StartAsync();
            using var writer = new ClientWriter(device, TimeSpan.FromMilliseconds(500));
            device.SetFaults(new CommFaults { Scope = FaultScope.Writes, Response = FaultResponse.NoResponse, Count = 1 });

            var lost = await Assert.ThrowsAsync<ClientWriteException>(() => writer.WriteAsync("EQ01_LOT_START_REPLY.REPLY = 1"));
            Assert.Contains("응답이", lost.Message);

            await writer.WriteAsync("EQ01_LOT_START_REPLY.REPLY = 2");
            Assert.Equal("2", device.ReadItem("EQ01_LOT_START_REPLY", "REPLY"));
        }
    }
}
