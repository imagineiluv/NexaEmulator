using System.Collections.Generic;
using System.IO;
using NexaEmulator.Configuration;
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
            Assert.True(File.Exists(settings.Resolve(device.IoConfigFile)));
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

        [Theory]
        [InlineData("emulator.yaml", true)]
        [InlineData(@"C:\x\EMULATOR.YML", true)]
        [InlineData("emulator.json", false)]
        [InlineData("IOConfig.json", false)]
        [InlineData(null, false)]
        public void Only_yaml_files_are_settings(string? path, bool expected) => Assert.Equal(expected, EmulatorSettings.IsSettingsFile(path));
    }
}
