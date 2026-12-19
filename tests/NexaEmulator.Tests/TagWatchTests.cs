using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>값 기록: 고정한 항목의 값이 바뀔 때만, 쓴 쪽과 함께 남는지.</summary>
    public class TagWatchTests
    {
        private static TagCatalog SampleCatalog() =>
            TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");

        private static (PlcBlock Block, PlcItem Item) Find(PlcDevice device, string block, string item)
        {
            var b = device.Catalog.FindBlock(block)!;
            return (b, b.Items.Single(i => i.Name == item));
        }

        [Fact]
        public async Task Only_pinned_items_that_change_are_recorded_with_who_wrote_them()
        {
            await using var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, SampleCatalog());
            await device.StartAsync();
            var watch = new TagWatch(device);
            var changes = new List<TagChange>();
            device.Written += (s, e) =>
            {
                lock (changes) changes.AddRange(watch.OnWritten(e));
            };

            var run = Find(device, "EQ_STATUS", "RUN");
            var alarm = Find(device, "EQ_STATUS", "ALARM_CODE");
            watch.Pin(run.Block, run.Item);
            watch.Pin(alarm.Block, alarm.Item);
            watch.Pin(alarm.Block, alarm.Item);
            Assert.Equal(2, watch.Count);
            Assert.True(watch.IsPinned(run.Item));

            device.WriteItem("EQ_STATUS", "MODE", "5");          // 고정하지 않은 항목
            device.WriteItem("EQ_STATUS", "RUN", "1");
            device.WriteItem("EQ_STATUS", "RUN", "1");           // 같은 값
            device.WriteBlock(device.Catalog.FindBlock("EQ_STATUS")!, "1,0,5,12");  // RUN 1→0, ALARM 0→12
            device.WriteItem("LOT_START_REQ", "REQ", "1");       // 다른 블록

            lock (changes)
            {
                Assert.Equal(new[] { "EQ_STATUS.RUN 0→1", "EQ_STATUS.RUN 1→0", "EQ_STATUS.ALARM_CODE 0→12" },
                    changes.Select(c => TagWatch.Key(c.Block, c.Item) + " " + c.OldValue + "→" + c.NewValue));
                Assert.All(changes, c => Assert.False(c.ByClient));
                Assert.All(changes, c => Assert.Equal("EQ01_PLC", c.Device));
                changes.Clear();
            }

            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
            await client.WriteWordsAsync(McTestClient.W, 0x1002, 99);
            await TestSupport.EventuallyAsync(() =>
            {
                lock (changes) return changes.Count == 1;
            }, "클라이언트가 쓴 ALARM_CODE가 기록된다");
            lock (changes)
            {
                Assert.True(changes[0].ByClient);
                Assert.Equal("12", changes[0].OldValue);
                Assert.Equal("99", changes[0].NewValue);
            }

            watch.Unpin(alarm.Item);
            Assert.Equal(new[] { "EQ_STATUS.RUN" }, watch.Keys);
            device.WriteItem("EQ_STATUS", "ALARM_CODE", "7");
            lock (changes) Assert.Single(changes);
        }

        [Fact]
        public async Task Pins_move_to_a_new_device_by_name()
        {
            await using var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, SampleCatalog());
            var watch = new TagWatch(device);

            Assert.True(watch.Pin("eq_signal.busy"));
            Assert.True(watch.Pin("EQ_STATUS.ALIVE"));
            Assert.False(watch.Pin("EQ_STATUS.NOPE"));
            Assert.False(watch.Pin("NOPE"));

            // MAP 순서대로.
            Assert.Equal(new[] { "EQ_STATUS.ALIVE", "EQ_SIGNAL.BUSY" }, watch.Keys);

            var changes = new List<TagChange>();
            device.Written += (s, e) => changes.AddRange(watch.OnWritten(e));
            device.WriteItem("EQ_SIGNAL", "BUSY", "1");
            Assert.Equal("EQ_SIGNAL.BUSY", TagWatch.Key(changes.Single().Block, changes.Single().Item));
            Assert.Equal("1", changes.Single().NewValue);
        }
    }
}
