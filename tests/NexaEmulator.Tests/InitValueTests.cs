using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using NexaEmulator.Configuration;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>IOConfig 초기값(initValue): 형식 검사, 장치 메모리에 쓰기, 설정 스위치와 설정 검사.</summary>
    public class InitValueTests
    {
        private static string Tag(string name, string initValue, string block) =>
            "{ \"IOName\": \"" + name + "\", \"IOProperty\": { \"initValue\": \"" + initValue + "\", " +
            "\"indriver\": { \"name\": \"EQ01_PLC\", \"args\": [ \"" + block + "\" ] } } }";

        private static TagCatalog Catalog(params string[] tags)
        {
            var json = "{ \"IOS\": [ { \"iodata\": [ " + string.Join(", ", tags) + " ] } ] }";
            var map = PlcMapReader.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"));
            return new TagCatalog(map.Blocks, IoConfigReader.Parse(json, "EQ01_PLC"));
        }

        [Fact]
        public async Task Exported_init_values_write_the_same_memory()
        {
            var catalog = Catalog(
                Tag("STATUS", "1,0,3,7", "EQ_STATUS"),
                Tag("STATUS_AGAIN", "0,1", "EQ_STATUS"),
                Tag("REQ", "1,LOT-7", "LOT_START_REQ"),
                Tag("REPLY", "x", "LOT_START_REPLY"),
                Tag("EMPTY", "", "PROCESS_DATA"),
                Tag("NOWHERE", "1", "NO_SUCH_BLOCK"));

            var problems = new List<string>();
            var snapshot = InitValues.ToSnapshot("EQ01_PLC", catalog, problems);
            Assert.Equal(InitValues.Check(catalog), problems);
            // 같은 블록을 쓰는 태그가 여럿이면 뒤의 값이 남고, 값이 없는 항목은 담지 않는다.
            Assert.Equal(new[] { "EQ_STATUS: ALIVE=0 RUN=1 MODE=3 ALARM_CODE=7", "LOT_START_REQ: REQ=1 LOT_ID=LOT-7" },
                snapshot.Blocks.Select(b => b.Name + ": " + string.Join(" ", b.Items.Select(i => i.Key + "=" + i.Value))));

            await using var written = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, catalog);
            await using var loaded = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, null));
            foreach (var device in new[] { written, loaded }) device.WriteItem("LOT_START_REQ", "QTY", "42");
            InitValues.Write(written);
            var report = MemorySnapshot.Parse(snapshot.ToJson()).Apply(loaded);
            Assert.Empty(report.Problems);
            Assert.Equal(written.Catalog.Blocks.Select(written.ReadBlock), loaded.Catalog.Blocks.Select(loaded.ReadBlock));
        }

        [Fact]
        public async Task Init_values_are_written_and_bad_ones_are_reported_and_skipped()
        {
            var catalog = Catalog(
                Tag("STATUS", "1,0,3,7", "EQ_STATUS"),
                Tag("REQ", "1,LOT-7", "LOT_START_REQ"),
                Tag("REPLY", "x", "LOT_START_REPLY"),
                Tag("TOO_MANY", "1,2,3", "LOT_START_REPLY"),
                Tag("EMPTY", "", "PROCESS_DATA"),
                Tag("NOWHERE", "1", "NO_SUCH_BLOCK"));

            Assert.Equal(new[] { "STATUS", "REQ", "REPLY", "TOO_MANY", "NOWHERE" }, InitValues.Find(catalog).Select(t => t.IoName));
            var checkedProblems = InitValues.Check(catalog);
            Assert.Equal(3, checkedProblems.Count);
            Assert.Contains(checkedProblems, p => p.StartsWith("IOConfig 초기값 REPLY 'x': ", StringComparison.Ordinal));
            Assert.Contains(checkedProblems, p => p.Contains("TOO_MANY") && p.Contains("항목은 2개인데 값이 3개다"));
            Assert.Contains(checkedProblems, p => p.Contains("NOWHERE") && p.Contains("MAP에 블록 NO_SUCH_BLOCK이 없다"));

            await using var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, catalog);
            device.WriteItem("EQ_STATUS", "MODE", "9");
            device.WriteItem("LOT_START_REQ", "QTY", "42");

            var report = InitValues.Write(device);

            Assert.Equal(new[] { "STATUS", "REQ" }, report.Written);
            Assert.Equal(checkedProblems, report.Problems);
            Assert.Equal(new[] { "1", "0", "3", "7" }, new[] { "ALIVE", "RUN", "MODE", "ALARM_CODE" }.Select(i => device.ReadItem("EQ_STATUS", i)));
            Assert.Equal("1", device.ReadItem("LOT_START_REQ", "REQ"));
            Assert.Equal("LOT-7", device.ReadItem("LOT_START_REQ", "LOT_ID"));
            // 값이 항목보다 적으면 남은 항목은 그대로 둔다.
            Assert.Equal("42", device.ReadItem("LOT_START_REQ", "QTY"));
            Assert.Equal("0", device.ReadItem("LOT_START_REPLY", "REPLY"));
        }

        [Fact]
        public async Task Host_writes_init_values_only_when_the_device_asks_for_it()
        {
            var settings = EmulatorSettings.Load(TestSupport.Sample("emulator-ioconfig.yaml"));
            foreach (var device in settings.Devices) device.Port = 0;
            settings.Devices[0].WriteInitValues = true;

            await using var host = await EmulatorHost.StartAsync(settings);

            var first = host.Devices[0];
            Assert.Null(first.Error);
            Assert.Equal(new[] { "EQ01_LOT_START_REQ" }, first.InitValues.Written);
            Assert.Empty(first.InitValues.Problems);
            Assert.All(host.Devices.Skip(1), d => Assert.Empty(d.InitValues.Written));
        }

        [Fact]
        public void Switch_round_trips_and_the_checker_explains_it()
        {
            var settings = EmulatorSettings.Load(TestSupport.Sample("emulator-ioconfig.yaml"));
            var device = settings.Devices[0];
            Assert.False(device.WriteInitValues);
            Assert.Contains(SettingsChecker.CheckDevice(settings, device),
                f => f.Level == CheckLevel.Info && f.Message == "IOConfig 초기값이 1개 있다. \"IOConfig 초기값 쓰기\"를 켜면 띄울 때 쓴다.");

            device.WriteInitValues = true;
            Assert.Contains(SettingsChecker.CheckDevice(settings, device),
                f => f.Level == CheckLevel.Ok && f.Message == "IOConfig 초기값 1개를 띄울 때 쓴다.");

            var yaml = settings.ToYaml();
            Assert.Contains("writeInitValues: true", yaml);
            var back = EmulatorSettings.Parse(yaml);
            Assert.True(back.Devices[0].WriteInitValues);
            Assert.False(EmulatorSettings.Parse("devices:\n  - name: A\n    mapFile: a.xml\n").Devices[0].WriteInitValues);
        }
    }
}
