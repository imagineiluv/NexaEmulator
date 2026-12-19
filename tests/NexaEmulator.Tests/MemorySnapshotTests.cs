using System;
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
    /// <summary>메모리 상태 파일: 저장한 값이 그대로 돌아오는지, 손으로 적은 파일, 맞지 않는 블록, 띄울 때 불러오기.</summary>
    public class MemorySnapshotTests
    {
        private static TagCatalog SampleCatalog() =>
            TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");

        private static string NewFolder()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-emu-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }

        [Fact]
        public async Task Saved_state_comes_back_exactly_on_a_fresh_device()
        {
            var folder = NewFolder();
            try
            {
                var path = Path.Combine(folder, "alarm" + MemorySnapshot.Extension);
                string[] before;
                await using (var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, SampleCatalog()))
                {
                    device.WriteBlock(device.Catalog.FindBlock("EQ_STATUS")!, "1,1,2,1234");
                    device.WriteBlock(device.Catalog.FindBlock("LOT_START_REQ")!, "1,LOT-0042,25");
                    before = device.Catalog.Blocks.Select(device.ReadBlock).ToArray();
                    MemorySnapshot.Capture(device).Save(path);
                }

                var json = File.ReadAllText(path);
                Assert.Contains("\"format\": \"nexa-emulator-memory/1\"", json);
                Assert.Contains("\"device\": \"EQ01_PLC\"", json);
                Assert.Contains("\"ALARM_CODE\": \"1234\"", json);
                Assert.Contains("\"LOT_ID\": \"LOT-0042\"", json);

                await using var fresh = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, SampleCatalog());
                var snapshot = MemorySnapshot.Load(path);
                Assert.Empty(snapshot.Check(fresh.Catalog));
                var report = snapshot.Apply(fresh);

                Assert.Empty(report.Problems);
                Assert.Equal(fresh.Catalog.Blocks.Select(b => b.Name), report.Written);
                Assert.Equal(before, fresh.Catalog.Blocks.Select(fresh.ReadBlock).ToArray());
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Hand_written_items_are_written_and_mismatched_blocks_are_skipped()
        {
            const string json = @"{
  // 손으로 적은 상태: items만 적어도 된다.
  ""blocks"": [
    { ""name"": ""eq_status"", ""items"": { ""RUN"": ""1"", ""ALARM_CODE"": ""77"" } },
    { ""name"": ""LOT_START_REQ"", ""words"": ""0001 0002"" },
    { ""name"": ""NO_SUCH"", ""items"": { ""A"": ""1"" } },
    { ""name"": ""LOT_START_REPLY"", ""items"": { ""NOPE"": ""1"" } },
    { ""name"": ""PROCESS_DATA"", ""items"": { ""TEMPERATURE"": ""x"" } },
  ]
}";
            var snapshot = MemorySnapshot.Parse(json);
            await using var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, SampleCatalog());
            device.WriteItem("EQ_STATUS", "MODE", "3");

            var problems = snapshot.Check(device.Catalog);
            var report = snapshot.Apply(device);

            Assert.Equal(new[] { "EQ_STATUS" }, report.Written);
            Assert.Equal(problems, report.Problems);
            Assert.Equal(4, report.Problems.Count);
            Assert.Contains(report.Problems, p => p.StartsWith("LOT_START_REQ: 워드가 2개인데 블록은 ", StringComparison.Ordinal));
            Assert.Contains("NO_SUCH: MAP에 이 블록이 없다.", report.Problems);
            Assert.Contains("LOT_START_REPLY: 항목 NOPE이 블록에 없다.", report.Problems);
            Assert.Contains(report.Problems, p => p.StartsWith("PROCESS_DATA: ", StringComparison.Ordinal));
            Assert.Equal("1", device.ReadItem("EQ_STATUS", "RUN"));
            Assert.Equal("77", device.ReadItem("EQ_STATUS", "ALARM_CODE"));
            // 적지 않은 항목은 그대로 둔다.
            Assert.Equal("3", device.ReadItem("EQ_STATUS", "MODE"));
        }

        [Theory]
        [InlineData("[]", "{ }로 감싼 JSON")]
        [InlineData("{ }", "blocks 목록이 없다")]
        [InlineData("{ \"blocks\": [ { \"items\": { } } ] }", "1번째에 name이 없다")]
        [InlineData("{ \"blocks\": [ { \"name\": \"A\", \"words\": \"12G4\" } ] }", "16진 워드가 아닌 것")]
        [InlineData("{ \"blocks\": [ { \"name\": \"A\", \"bits\": \"0102\" } ] }", "0과 1로만")]
        public void Bad_files_say_what_is_wrong(string json, string message)
        {
            var ex = Assert.Throws<InvalidDataException>(() => MemorySnapshot.Parse(json));
            Assert.Contains(message, ex.Message);
        }

        [Fact]
        public async Task Host_loads_the_state_file_after_init_values_and_the_checker_sees_it()
        {
            var folder = NewFolder();
            try
            {
                foreach (var file in new[] { "EQ01_PLC_MAP.xml", "IOConfig.json" }) File.Copy(TestSupport.Sample(file), Path.Combine(folder, file));
                File.WriteAllText(Path.Combine(folder, "run" + MemorySnapshot.Extension),
                    "{ \"blocks\": [ { \"name\": \"LOT_START_REQ\", \"items\": { \"QTY\": \"9\" } }, { \"name\": \"NO_SUCH\", \"items\": { \"A\": \"1\" } } ] }");
                var yaml = Path.Combine(folder, EmulatorSettings.DefaultFileName);
                File.WriteAllText(yaml,
                    "devices:\n  - name: EQ01_PLC\n    listenAddress: 127.0.0.1\n    port: 0\n    mapFile: EQ01_PLC_MAP.xml\n    ioConfigFile: IOConfig.json\n" +
                    "    ioDriverName: EQ01_PLC\n    workflowFolder: workflows\n    writeInitValues: true\n    snapshotFile: run.memory.json\n");
                var settings = EmulatorSettings.Load(yaml);

                Assert.Contains(SettingsChecker.CheckDevice(settings, settings.Devices[0]),
                    f => f.Level == CheckLevel.Warning && f.Message.StartsWith("메모리 상태 파일의 블록 1개는 쓰지 못한다: NO_SUCH", StringComparison.Ordinal));
                Assert.Contains("snapshotFile: run.memory.json", settings.ToYaml());

                await using (var host = await EmulatorHost.StartAsync(settings))
                {
                    var device = host.Devices[0];
                    Assert.Equal(new[] { "LOT_START_REQ" }, device.Snapshot.Written);
                    Assert.Equal(new[] { "NO_SUCH: MAP에 이 블록이 없다." }, device.Snapshot.Problems);
                    // 초기값(0,,0)을 쓴 뒤 상태 파일이 QTY만 덮는다.
                    Assert.Equal("0", device.Device!.ReadItem("LOT_START_REQ", "REQ"));
                    Assert.Equal("9", device.Device.ReadItem("LOT_START_REQ", "QTY"));
                }

                settings.Devices[0].SnapshotFile = "missing.memory.json";
                Assert.Contains(SettingsChecker.CheckDevice(settings, settings.Devices[0]),
                    f => f.Level == CheckLevel.Warning && f.Message.StartsWith("메모리 상태 파일이 없다", StringComparison.Ordinal));
                await using (var host = await EmulatorHost.StartAsync(settings))
                {
                    Assert.Null(host.Devices[0].Error);
                    Assert.Contains(host.Devices[0].Snapshot.Problems, p => p.StartsWith("메모리 상태 파일을 읽지 못했다", StringComparison.Ordinal));
                }
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
