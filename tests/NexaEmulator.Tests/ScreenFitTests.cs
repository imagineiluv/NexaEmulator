using System.Windows;
using NexaEmulator.Desktop;
using NexaOps.Common.Wpf;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>창이 모니터보다 클 때 작업 영역 안에 넣는 일.</summary>
    [Collection(WpfCollection.Name)]
    public class ScreenFitTests
    {
        private readonly WpfThread _wpf;

        public ScreenFitTests(WpfThread wpf) => _wpf = wpf;

        [Theory]
        // 1920x1080 모니터, 배율 150%: 설정 창 높이 740이 1110픽셀이 되어 아래 단추가 작업 표시줄 밑으로 내려갔다.
        [InlineData(165, 0, 1590, 1110, 165, 0, 1590, 1008)]
        [InlineData(400, 100, 1060, 740, 400, 100, 1060, 740)] // 들어와 있으면 그대로
        [InlineData(1000, 500, 1060, 740, 860, 268, 1060, 740)] // 크기는 맞고 자리만 나갔다
        [InlineData(-50, -30, 2400, 1300, 0, 0, 1920, 1008)]
        public void A_window_is_moved_and_shrunk_into_the_work_area(int x, int y, int width, int height, int toX, int toY, int toWidth, int toHeight) =>
            Assert.Equal(new Int32Rect(toX, toY, toWidth, toHeight), ScreenFit.Fit(new Int32Rect(x, y, width, height), new Int32Rect(0, 0, 1920, 1008)));

        [Fact]
        public void A_monitor_left_of_the_main_one_has_negative_positions() =>
            Assert.Equal(new Int32Rect(-2880, 0, 2880, 1728), ScreenFit.Fit(new Int32Rect(-3000, -10, 3000, 2000), new Int32Rect(-2880, 0, 2880, 1728)));

        [Fact]
        public void The_settings_window_opens_inside_the_work_area() => _wpf.Run(() =>
        {
            var area = SystemParameters.WorkArea;
            var window = new SettingsWindow(TestSupport.Sample("emulator.yaml"))
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 0,
                Top = 0,
                Height = 5000,
                ShowActivated = false,
            };
            window.Show();
            try
            {
                WpfThread.Settle();
                var bounds = new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight);
                Assert.True(area.Contains(bounds), "창 " + bounds + "이 작업 영역 " + area + " 밖에 있다.");
            }
            finally
            {
                window.Close();
            }
        });

        [Fact]
        public void The_help_window_opens_inside_the_work_area() => _wpf.Run(() =>
        {
            var area = SystemParameters.WorkArea;
            var window = Help(area.Left, area.Top);
            window.Height = 5000;
            window.Show();
            try
            {
                WpfThread.Settle();
                var bounds = new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight);
                Assert.True(area.Contains(bounds), "창 " + bounds + "이 작업 영역 " + area + " 밖에 있다.");
            }
            finally
            {
                window.Close();
            }
        });

        /// <summary>시험과 캡처는 창을 일부러 모든 모니터 밖에 띄운다. 그 창을 사람이 보는 화면으로 끌어오지 않는다.</summary>
        [Fact]
        public void A_window_placed_outside_every_monitor_stays_there() => _wpf.Run(() =>
        {
            var window = Help(-10000, -10000);
            window.Show();
            try
            {
                WpfThread.Settle();
                Assert.Equal(new Point(-10000, -10000), new Point(window.Left, window.Top));
            }
            finally
            {
                window.Close();
            }
        });

        private static HelpWindow Help(double left, double top) =>
            new HelpWindow("시험", HelpText.Load(typeof(SettingsWindow).Assembly))
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = left,
                Top = top,
                ShowActivated = false,
            };
    }
}
