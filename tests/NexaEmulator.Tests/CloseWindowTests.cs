using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using NexaEmulator.Desktop;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>장치가 도는데 창을 닫을 때 묻는 창.</summary>
    [Collection(WpfCollection.Name)]
    public class CloseWindowTests
    {
        private readonly WpfThread _wpf;

        public CloseWindowTests(WpfThread wpf) => _wpf = wpf;

        private static PlcDevice Device(string name) =>
            new PlcDevice(name, IPAddress.Loopback, 0, TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, null));

        [Fact]
        public async Task Only_listening_devices_are_worth_asking_about()
        {
            await using var first = Device("A");
            await using var second = Device("B");
            var devices = new[] { first, second };
            Assert.Null(CloseWindow.Describe(Array.Empty<PlcDevice>()));
            Assert.Null(CloseWindow.Describe(devices)); // 아직 띄우지 않았다.

            await first.StartAsync();
            Assert.Equal("장치 1대가 접속을 받는 중이다. 끄면 클라이언트가 붙지 못한다.", CloseWindow.Describe(devices));

            await second.StartAsync();
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, second.LocalEndPoint!.Port);
            await TestSupport.EventuallyAsync(() => second.ConnectedClientCount == 1, "클라이언트가 붙지 않았다");
            Assert.Equal("장치 2대가 접속을 받는 중이다. 지금 붙어 있는 클라이언트 연결 1개가 끊긴다.", CloseWindow.Describe(devices));
        }

        [Theory]
        [InlineData("CloseButton", false, true, false)]
        [InlineData("CloseButton", true, true, true)]
        [InlineData("CancelButton", false, false, false)]
        [InlineData("CancelButton", true, false, false)] // 취소했으면 묻지 않기로 한 것도 버린다.
        public void Buttons_answer_and_not_asking_again_needs_a_close(string button, bool dontAsk, bool closes, bool remembered) => _wpf.Run(() =>
        {
            var window = new CloseWindow("장치 1대") { WindowStartupLocation = WindowStartupLocation.Manual, Left = -5000, Top = -5000, ShowActivated = false };
            window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                Assert.Equal("장치 1대", ((TextBlock)window.FindName("MessageText")).Text);
                ((CheckBox)window.FindName("DontAskBox")).IsChecked = dontAsk;
                // 누르기: Click 사건만 일으키면 IsCancel이 창을 닫는 것까지 가지 않는다.
                typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window.FindName(button), null);
            }));
            Assert.Equal(closes, window.ShowDialog());
            Assert.Equal(remembered, window.DontAskAgain);
        });

        [Fact]
        public void Enter_and_escape_both_keep_the_program_open() => _wpf.Run(() =>
        {
            var window = new CloseWindow("장치 1대");
            var buttons = new[] { "CancelButton", "CloseButton" }.Select(n => (Button)window.FindName(n)).ToList();
            Assert.Equal(new[] { (true, true), (false, false) }, buttons.Select(b => (b.IsDefault, b.IsCancel)));
            window.Close();
        });
    }
}
