using System;
using System.Windows;
using System.Windows.Controls;

namespace NexaEmulator.Desktop.Controls
{
    /// <summary>
    /// 탭 위의 도구 줄. 첫째 자식은 왼쪽(찾기, 거르기), 둘째 자식은 오른쪽(단추)에 놓는다.
    /// 한 줄에 다 들어가지 않으면 단추를 다음 줄로 내려 어느 쪽도 잘리지 않게 한다.
    /// </summary>
    public class ToolRowPanel : Panel
    {
        private const double Gap = 12;
        private const double RowGap = 8;

        /// <summary>한 줄로 두려면 왼쪽에 남아야 하는 너비. 정하지 않으면 왼쪽 것을 한 줄로 다 펼친 너비.</summary>
        public static readonly DependencyProperty KeepWidthProperty = DependencyProperty.Register(
            nameof(KeepWidth), typeof(double), typeof(ToolRowPanel), new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsMeasure));

        private bool _oneRow = true;

        public double KeepWidth
        {
            get => (double)GetValue(KeepWidthProperty);
            set => SetValue(KeepWidthProperty, value);
        }

        private UIElement Main => InternalChildren[0];

        private UIElement Tools => InternalChildren[1];

        protected override Size MeasureOverride(Size availableSize)
        {
            if (InternalChildren.Count != 2) throw new InvalidOperationException("ToolRowPanel에는 자식 둘을 넣는다.");

            var open = new Size(double.PositiveInfinity, double.PositiveInfinity);
            Tools.Measure(open);
            var tools = Tools.DesiredSize;
            Main.Measure(open);
            var keep = double.IsNaN(KeepWidth) ? Main.DesiredSize.Width : KeepWidth;

            _oneRow = keep + Gap + tools.Width <= availableSize.Width;
            if (_oneRow)
            {
                Main.Measure(new Size(availableSize.Width - Gap - tools.Width, availableSize.Height));
                var main = Main.DesiredSize;
                return new Size(main.Width + Gap + tools.Width, Math.Max(main.Height, tools.Height));
            }

            Main.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            Tools.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            return new Size(Math.Max(Main.DesiredSize.Width, Tools.DesiredSize.Width), Main.DesiredSize.Height + RowGap + Tools.DesiredSize.Height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var tools = Tools.DesiredSize;
            var toolsWidth = Math.Min(tools.Width, finalSize.Width);
            if (_oneRow)
            {
                Main.Arrange(new Rect(0, 0, Math.Max(0, finalSize.Width - Gap - toolsWidth), finalSize.Height));
                Tools.Arrange(new Rect(finalSize.Width - toolsWidth, 0, toolsWidth, finalSize.Height));
            }
            else
            {
                Main.Arrange(new Rect(0, 0, finalSize.Width, Main.DesiredSize.Height));
                Tools.Arrange(new Rect(0, Main.DesiredSize.Height + RowGap, finalSize.Width, tools.Height));
            }

            return finalSize;
        }
    }
}
