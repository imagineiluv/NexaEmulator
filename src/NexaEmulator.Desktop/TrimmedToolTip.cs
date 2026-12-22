using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NexaEmulator.Desktop
{
    /// <summary>
    /// 표 칸처럼 글이 길면 …로 자르는 TextBlock에, 잘렸을 때만 전체 글을 풍선 도움말로 보인다.
    /// 따로 적은 풍선 도움말이 있으면 두고 간다.
    /// </summary>
    public static class TrimmedToolTip
    {
        public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
            "IsEnabled", typeof(bool), typeof(TrimmedToolTip), new PropertyMetadata(false, OnIsEnabledChanged));

        /// <summary>지금 풍선 도움말은 여기서 단 것이다.</summary>
        private static readonly DependencyProperty IsOursProperty = DependencyProperty.RegisterAttached(
            "IsOurs", typeof(bool), typeof(TrimmedToolTip), new PropertyMetadata(false));

        public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

        public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

        private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not TextBlock text) return;
            text.MouseEnter -= OnMouseEnter;
            if ((bool)e.NewValue) text.MouseEnter += OnMouseEnter;
        }

        private static void OnMouseEnter(object sender, MouseEventArgs e) => Update((TextBlock)sender);

        /// <summary>마우스가 올라올 때마다 다시 잰다(열 너비와 값이 바뀐다).</summary>
        public static void Update(TextBlock text)
        {
            var ours = (bool)text.GetValue(IsOursProperty);
            if (!ours && text.ToolTip != null) return;
            if (IsTrimmed(text))
            {
                text.ToolTip = text.Text;
                text.SetValue(IsOursProperty, true);
            }
            else if (ours)
            {
                text.ClearValue(FrameworkElement.ToolTipProperty);
                text.ClearValue(IsOursProperty);
            }
        }

        public static bool IsTrimmed(TextBlock text)
        {
            if (string.IsNullOrEmpty(text.Text) || text.ActualWidth <= 0) return false;
            var full = new FormattedText(text.Text, CultureInfo.CurrentUICulture, text.FlowDirection,
                new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch), text.FontSize, Brushes.Black,
                VisualTreeHelper.GetDpi(text).PixelsPerDip);
            return full.WidthIncludingTrailingWhitespace > text.ActualWidth - text.Padding.Left - text.Padding.Right + 0.5;
        }
    }
}
