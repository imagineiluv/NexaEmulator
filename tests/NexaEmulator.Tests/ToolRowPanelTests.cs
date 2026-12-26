using System.Windows;
using System.Windows.Controls;
using NexaEmulator.Desktop.Controls;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>탭 위의 도구 줄: 좁으면 단추를 다음 줄로 내리고 어느 것도 자르지 않는다.</summary>
    [Collection(WpfCollection.Name)]
    public class ToolRowPanelTests
    {
        private readonly WpfThread _wpf;

        public ToolRowPanelTests(WpfThread wpf) => _wpf = wpf;

        /// <summary>왼쪽에 너비 100짜리 셋(줄 바꿈), 오른쪽에 너비 200.</summary>
        private static (ToolRowPanel Row, FrameworkElement[] Items, FrameworkElement Tools) Build(double keep = double.NaN)
        {
            var items = new FrameworkElement[] { Box(100), Box(100), Box(100) };
            var main = new WrapPanel();
            foreach (var item in items) main.Children.Add(item);
            var tools = Box(200);
            tools.HorizontalAlignment = HorizontalAlignment.Right;
            var row = new ToolRowPanel { KeepWidth = keep };
            row.Children.Add(main);
            row.Children.Add(tools);
            return (row, items, tools);
        }

        private static Border Box(double width) => new Border { Width = width, Height = 30 };

        private static void Lay(ToolRowPanel row, double width)
        {
            row.Measure(new Size(width, double.PositiveInfinity));
            row.Arrange(new Rect(0, 0, width, row.DesiredSize.Height));
            row.UpdateLayout();
        }

        private static Rect Place(ToolRowPanel row, FrameworkElement part) => new Rect(part.TransformToAncestor(row).Transform(new Point()), part.RenderSize);

        [Fact]
        public void 넓으면_한_줄에_놓는다() => _wpf.Run(() =>
        {
            var (row, _, tools) = Build();
            Lay(row, 600);
            Assert.Equal(30, row.DesiredSize.Height);
            Assert.Equal(new Rect(400, 0, 200, 30), Place(row, tools));
        });

        [Theory]
        [InlineData(500)]
        [InlineData(320)]
        [InlineData(210)]
        public void 좁으면_단추가_다음_줄로_내려가고_모두_보인다(double width) => _wpf.Run(() =>
        {
            var (row, items, tools) = Build();
            Lay(row, width);
            var whole = new Rect(0, 0, width, row.DesiredSize.Height);
            foreach (var item in items) Assert.True(whole.Contains(Place(row, item)), Place(row, item).ToString());
            Assert.True(whole.Contains(Place(row, tools)), Place(row, tools).ToString());
            Assert.True(Place(row, tools).Top >= Place(row, items[2]).Bottom);
        });

        [Fact]
        public void 남길_너비를_정하면_그만큼만_남아도_한_줄이다() => _wpf.Run(() =>
        {
            var (row, _, _) = Build(100);
            Lay(row, 312);
            Assert.Equal(90, row.DesiredSize.Height);

            Lay(row, 311);
            Assert.Equal(30 + 8 + 30, row.DesiredSize.Height);
        });

        [Fact]
        public void 창_너비가_바뀌면_다시_고른다() => _wpf.Run(() =>
        {
            var (row, _, _) = Build();
            Lay(row, 400);
            Assert.True(row.DesiredSize.Height > 30);
            Lay(row, 600);
            Assert.Equal(30, row.DesiredSize.Height);
        });
    }
}
