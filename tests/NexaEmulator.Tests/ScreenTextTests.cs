using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using NexaEmulator.Desktop;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaOps.Common;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>화면에 보이는 글: 진행 표의 결과, 빈 통신 표, 설정 이름.</summary>
    public class ScreenTextTests
    {
        private static RunRow Row(RunEventKind kind, string? status, string message = "") =>
            new RunRow(new RunEvent(1, "EQ01_PLC", "wf", "LOT 시작", kind, "write1", status, message, DateTimeOffset.Now));

        [Theory]
        [InlineData(RunEventKind.RunFinished, "Succeeded", "성공", "success")]
        [InlineData(RunEventKind.RunFinished, "Faulted", "실패", "danger")]
        [InlineData(RunEventKind.RunFinished, "Canceled", "취소", "danger")]
        [InlineData(RunEventKind.NodeFinished, "out", "완료", "success")]
        [InlineData(RunEventKind.NodeFinished, "false", "거짓", "success")]
        [InlineData(RunEventKind.NodeFinished, "matched", "조건 맞음", "success")]
        [InlineData(RunEventKind.NodeFinished, "timeout", "시간 초과", "success")]
        [InlineData(RunEventKind.NodeFinished, "실패", "실패", "danger")]
        [InlineData(RunEventKind.Notice, "예약", "예약", "accent")]
        [InlineData(RunEventKind.RunStarted, null, "", "accent")]
        public void Results_are_shown_in_korean(RunEventKind kind, string? status, string expected, string tone)
        {
            var row = Row(kind, status);
            Assert.Equal((expected, tone), (row.StatusText, row.Tone));
        }

        /// <summary>노드마다 나가는 포트가 표에 영어로 남지 않는다. 새 노드를 더할 때 빠뜨리지 않게 모두 본다.</summary>
        [Fact]
        public void Every_node_port_has_a_name()
        {
            foreach (var type in EmulatorNodeTypes.All)
            {
                Assert.Equal(type.DisplayName, Row(RunEventKind.NodeStarted, null, type.TypeId).Message);
                foreach (var port in type.OutputPorts)
                {
                    Assert.NotEqual(port, Row(RunEventKind.NodeFinished, port).StatusText);
                    Assert.NotEqual(port, PortRow.Describe(port));
                }
            }
        }

        [Fact]
        public void Only_a_node_start_turns_a_type_into_a_name()
        {
            Assert.Equal("my.node", Row(RunEventKind.NodeStarted, null, "my.node").Message);
            Assert.Equal("plc.write", Row(RunEventKind.NodeFinished, "out", "plc.write").Message);
        }

        [Fact]
        public async Task Empty_comm_table_tells_where_to_connect()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, null);
            await using var local = new PlcDevice("LOADER", IPAddress.Loopback, 0, catalog);
            await using var any = new PlcDevice("MAIN", IPAddress.Any, 0, catalog);
            var devices = new[] { local, any };
            Assert.StartsWith("접속을 받는 장치가 없다.", CommRow.DescribeEmpty(devices));

            await any.StartAsync();
            var text = CommRow.DescribeEmpty(devices);
            Assert.EndsWith("\nMAIN  이 PC의 IP:" + any.LocalEndPoint!.Port, text);
            Assert.DoesNotContain("LOADER", text);

            await local.StartAsync();
            text = CommRow.DescribeEmpty(devices);
            Assert.Contains("\nLOADER  127.0.0.1:" + local.LocalEndPoint!.Port + "\n", text);
            Assert.Contains("0.0.0.0", text);

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, local.LocalEndPoint.Port);
            await TestSupport.EventuallyAsync(() => local.ConnectedClientCount == 1, "클라이언트가 붙지 않았다");
            Assert.StartsWith("아직 보일 기록이 없다. 클라이언트가 값을 쓰면", CommRow.DescribeEmpty(devices));
        }

        [Theory]
        [InlineData(@"C:\work\samples\scenario\emulator.yaml", @"scenario\emulator.yaml")]
        [InlineData(@"C:\emulator.yaml", "emulator.yaml")]
        [InlineData("emulator.yaml", "emulator.yaml")]
        public void Settings_name_keeps_the_folder(string path, string expected) => Assert.Equal(expected, SettingsWindow.ShortName(path));
    }
}
