using System.Collections.Generic;
using System.IO;
using System.Linq;
using NexaEmulator.Configuration;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaOps.Common;
using Xunit;

namespace NexaEmulator.Tests
{
    public sealed class SettingsTests
    {
        [Fact]
        public void Sample_yaml_loads_with_paths_relative_to_the_file()
        {
            var path = TestSupport.Sample("emulator.yaml");
            var settings = EmulatorSettings.Load(path);

            var device = Assert.Single(settings.Devices);
            Assert.Equal("EQ01_PLC", device.Name);
            Assert.Equal("127.0.0.1", device.ListenAddress);
            Assert.Equal(5000, device.Port);
            Assert.True(device.Enabled);
            Assert.Equal(Path.GetDirectoryName(path), settings.BaseDirectory);
            Assert.True(File.Exists(settings.Resolve(device.MapFile)));
            Assert.Null(device.IoConfigFile); // 기본 예제는 MAP만 쓴다
            Assert.True(Directory.Exists(settings.Resolve(device.WorkflowFolder)));
        }

        [Fact]
        public void Saved_yaml_reads_back_the_same_values()
        {
            var settings = new EmulatorSettings
            {
                Devices = new List<DeviceSettings>
                {
                    new DeviceSettings
                    {
                        Name = "EQ01_PLC", ListenAddress = "0.0.0.0", Port = 5000, MapFile = @"C:\Client\PLC\EQ01 MAP.xml",
                        IoConfigFile = @"C:\Client\IOConfig.json", IoDriverName = "EQ01_PLC", WorkflowFolder = "workflows/EQ01_PLC",
                    },
                    new DeviceSettings { Name = "EQ02: 'B'", Port = 5001, MapFile = "#map.xml", WorkflowFolder = "wf", Enabled = false },
                },
            };

            var yaml = settings.ToYaml();
            Assert.StartsWith("# NexaEmulator 설정", yaml);
            Assert.DoesNotContain("baseDirectory", yaml);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(yaml, "ioConfigFile")); // 비어 있는 값은 적지 않는다

            var back = EmulatorSettings.Parse(yaml);
            Assert.Equal(2, back.Devices.Count);
            for (var i = 0; i < 2; i++)
            {
                var (a, b) = (settings.Devices[i], back.Devices[i]);
                Assert.Equal(a.Name, b.Name);
                Assert.Equal(a.ListenAddress, b.ListenAddress);
                Assert.Equal(a.Port, b.Port);
                Assert.Equal(a.MapFile, b.MapFile);
                Assert.Equal(a.IoConfigFile, b.IoConfigFile);
                Assert.Equal(a.IoDriverName, b.IoDriverName);
                Assert.Equal(a.WorkflowFolder, b.WorkflowFolder);
                Assert.Equal(a.Enabled, b.Enabled);
            }
        }

        /// <summary>포트 번호 뒤 조사는 읽는 소리의 받침에 맞춘다(오천일을, 오천이를, 오천을, 오천십을).</summary>
        [Theory]
        [InlineData(5001, "5001을", "5001은", "5001이")]
        [InlineData(5002, "5002를", "5002는", "5002가")]
        [InlineData(5003, "5003을", "5003은", "5003이")]
        [InlineData(5004, "5004를", "5004는", "5004가")]
        [InlineData(5005, "5005를", "5005는", "5005가")]
        [InlineData(5006, "5006을", "5006은", "5006이")]
        [InlineData(5007, "5007을", "5007은", "5007이")]
        [InlineData(5008, "5008을", "5008은", "5008이")]
        [InlineData(5009, "5009를", "5009는", "5009가")]
        [InlineData(5000, "5000을", "5000은", "5000이")]
        [InlineData(5010, "5010을", "5010은", "5010이")]
        [InlineData(-1, "-1을", "-1은", "-1이")]
        [InlineData(70000, "70000을", "70000은", "70000이")]
        public void Port_numbers_take_the_particle_that_fits_how_they_are_read(long port, string obj, string topic, string subject)
        {
            Assert.Equal(obj, KoreanText.Object(port));
            Assert.Equal(topic, KoreanText.Topic(port));
            Assert.Equal(subject, KoreanText.Subject(port));
        }

        [Theory]
        [InlineData("devices:\n  - name: A\n    prot: 5000\n    mapFile: m.xml\n", "3행", "모르는 키 'prot'")]
        [InlineData("devices:\n  - name: A\n    port: abc\n    mapFile: m.xml\n", "3행", "abc")]
        [InlineData("devices:\n  - name: A\n    port: 70000\n    mapFile: m.xml\n", "", "0~65535")]
        [InlineData("devices:\n  - name: A\n    listenAddress: pc01\n    mapFile: m.xml\n", "", "IP 주소가 아니다")]
        [InlineData("devices:\n  - name: A\n    mapFile: m.xml\n  - name: a\n    mapFile: m.xml\n", "", "두 번")]
        [InlineData("devices:\n  - name: A\n", "", "mapFile")]
        [InlineData("devices:\n  -\n", "", "빈 항목")]
        [InlineData("devices:\n  - name: A\n    mapFile: \"C:\\Client\\map.xml\"\n", "3행", "작은따옴표")]
        [InlineData("devices:\n  - name: A\n    enabled: yes2\n    mapFile: m.xml\n", "3행", "yes2")]
        [InlineData("devices:\n  - name: A\n   port: 1\n", "3행", "YAML 문법 오류")]
        [InlineData("devices:\n  - name:\n      first: A\n    mapFile: m.xml\n", "3행", "값 한 줄을 적을 자리에 하위 항목(키: 값)이 있다.")]
        [InlineData("devices:\n  name: A\n", "2행", "자리에 하위 항목(키: 값)이 있다.")]
        public void Bad_settings_say_where_and_what(string yaml, string where, string what)
        {
            var ex = Assert.Throws<InvalidDataException>(() => EmulatorSettings.Parse(yaml, "emulator.yaml"));
            Assert.Contains(where, ex.Message);
            Assert.Contains(what, ex.Message);
        }

        [Fact]
        public void Empty_file_has_no_devices()
        {
            Assert.Empty(EmulatorSettings.Parse(string.Empty).Devices);
            Assert.Empty(EmulatorSettings.Parse("# 주석만\n").Devices);
        }

        [Fact]
        public void Checker_reads_the_sample_files_and_finds_no_errors()
        {
            var settings = EmulatorSettings.Load(TestSupport.Sample("emulator-ioconfig.yaml"));
            Assert.True(File.Exists(settings.Resolve(settings.Devices[0].IoConfigFile)));
            var findings = SettingsChecker.Check(settings);

            Assert.DoesNotContain(findings, f => f.Level == CheckLevel.Error);
            Assert.Contains(findings, f => f.Level == CheckLevel.Ok && f.Message.StartsWith("MAP 블록 ") && f.Message.Contains("IO 태그"));
            Assert.Contains(findings, f => f.Level == CheckLevel.Ok && f.Message.StartsWith("워크플로우 "));
            Assert.Equal(new[] { "EQ01_PLC", "EQ02_PLC" }, IoConfigReader.DriverNames(File.ReadAllText(TestSupport.Sample("IOConfig.json"))));
        }

        [Fact]
        public void Map_only_sample_has_no_findings_about_ioconfig_and_its_workflows_use_block_names()
        {
            var settings = EmulatorSettings.Load(TestSupport.Sample("emulator.yaml"));
            var findings = SettingsChecker.Check(settings);
            Assert.DoesNotContain(findings, f => f.Level > CheckLevel.Info || f.Message.Contains("IOConfig") || f.Message.Contains("IO 태그"));

            // 같은 워크플로우가 두 예제에서 모두 경고 없이 읽힌다.
            foreach (var catalog in new[]
            {
                TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, null),
                TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC"),
            })
            {
                foreach (var file in Directory.GetFiles(TestSupport.Sample("workflows", "EQ01_PLC"), "*.workflow"))
                    Assert.Empty(WorkflowModel.Load(file).CheckTags(catalog));
            }
        }

        [Fact]
        public void Checker_reports_missing_files_wrong_driver_and_shared_ports()
        {
            var settings = EmulatorSettings.Load(TestSupport.Sample("emulator-ioconfig.yaml"));
            var first = settings.Devices[0];
            first.IoDriverName = "EQ99_PLC";
            var second = new DeviceSettings { Name = "EQ02_PLC", ListenAddress = "0.0.0.0", Port = first.Port, MapFile = "nope.xml", WorkflowFolder = "nope-folder" };
            var third = new DeviceSettings { Name = "EQ03_PLC", ListenAddress = "127.0.0.1", Port = first.Port, MapFile = "nope.xml", Enabled = false };
            settings.Devices.Add(second);
            settings.Devices.Add(third);

            var findings = SettingsChecker.Check(settings);
            string[] Of(DeviceSettings d, CheckLevel level) => findings.Where(f => f.Device == d && f.Level == level).Select(f => f.Message).ToArray();

            Assert.Contains(Of(first, CheckLevel.Warning), m => m.Contains("'EQ99_PLC'의 태그가 없다") && m.Contains("있는 이름: EQ01_PLC, EQ02_PLC"));
            Assert.Contains(Of(first, CheckLevel.Error), m => m.Contains("EQ01_PLC와 EQ02_PLC가 같이 쓴다"));
            Assert.Contains(Of(second, CheckLevel.Error), m => m.StartsWith("MAP 파일이 없다"));
            Assert.Contains(Of(second, CheckLevel.Info), m => m.StartsWith("워크플로우 폴더가 아직 없다"));
            // 꺼진 장치는 포트가 겹쳐도 괜찮다.
            Assert.DoesNotContain(Of(third, CheckLevel.Error), m => m.Contains("같이 쓴다"));
            Assert.Contains(Of(third, CheckLevel.Info), m => m.StartsWith("꺼져 있다"));
        }

        [Theory]
        [InlineData("0.0.0.0", "127.0.0.1", true)]
        [InlineData("127.0.0.1", "127.0.0.1", true)]
        [InlineData("127.0.0.1", "192.168.0.10", false)]
        public void Ports_clash_when_addresses_overlap(string a, string b, bool clash)
        {
            var x = new DeviceSettings { ListenAddress = a, Port = 5000 };
            var y = new DeviceSettings { ListenAddress = b, Port = 5000 };
            Assert.Equal(clash, SettingsChecker.SharesEndpoint(x, y));
            y.Port = 5001;
            Assert.False(SettingsChecker.SharesEndpoint(x, y));
        }

        [Theory]
        [InlineData(@"C:\Client\emu", @"C:\Client\emu\maps\EQ01.xml", @"maps\EQ01.xml")]
        [InlineData(@"C:\Client\emu\", @"c:\client\EMU\IOConfig.json", "IOConfig.json")]
        [InlineData(@"C:\Client\emu", @"C:\Client\emulator\x.xml", @"C:\Client\emulator\x.xml")]
        [InlineData(@"C:\Client\emu", @"D:\x.xml", @"D:\x.xml")]
        [InlineData(@"C:\Client\emu", "workflows/EQ01", "workflows/EQ01")]
        public void Paths_under_the_settings_folder_become_relative(string folder, string path, string expected) =>
            Assert.Equal(expected, SettingsChecker.MakeRelative(folder, path));

        [Theory]
        [InlineData("emulator.yaml", true)]
        [InlineData(@"C:\x\EMULATOR.YML", true)]
        [InlineData("emulator.json", false)]
        [InlineData("IOConfig.json", false)]
        [InlineData(null, false)]
        public void Only_yaml_files_are_settings(string? path, bool expected) => Assert.Equal(expected, EmulatorSettings.IsSettingsFile(path));
    }
}
