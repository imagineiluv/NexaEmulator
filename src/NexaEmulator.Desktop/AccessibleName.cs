using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace NexaEmulator.Desktop
{
    /// <summary>
    /// 아이콘+글 단추에 화면 읽기 프로그램이 읽을 이름을 단다. 기본 단추·칩 스타일이
    /// <c>FromContent=True</c>를 켜 두면, 화면에 올라올 때 내용 안의 글만 이어 이름으로 준다
    /// (Segoe MDL2 아이콘 글자는 뺀다). 이미 이름이 있으면(직접 적었거나 풍선 도움말에서 받았으면) 두고 간다.
    /// 스타일 바인딩으로 하면 Style을 직접 지정한 단추에서는 내용이 채워지기 전에 계산돼 빈 이름이 된다.
    /// </summary>
    public static class AccessibleName
    {
        public static readonly DependencyProperty FromContentProperty = DependencyProperty.RegisterAttached(
            "FromContent", typeof(bool), typeof(AccessibleName), new PropertyMetadata(false, OnFromContentChanged));

        public static bool GetFromContent(DependencyObject element) => (bool)element.GetValue(FromContentProperty);

        public static void SetFromContent(DependencyObject element, bool value) => element.SetValue(FromContentProperty, value);

        private static void OnFromContentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not FrameworkElement element) return;
            element.Loaded -= OnLoaded;
            if ((bool)e.NewValue) element.Loaded += OnLoaded;
        }

        private static void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is not ContentControl control) return;
            if (!string.IsNullOrWhiteSpace(AutomationProperties.GetName(control))) return;
            var name = NameOf(control.Content);
            if (name.Length > 0) AutomationProperties.SetName(control, name);
        }

        public static string NameOf(object? content)
        {
            var parts = new List<string>();
            Collect(content, parts);
            return string.Join(" ", parts);
        }

        private static void Collect(object? content, List<string> parts)
        {
            switch (content)
            {
                case null:
                    return;
                case string text:
                    Add(text, parts);
                    return;
                case TextBlock block:
                    Add(block.Text, parts);
                    return;
                case DependencyObject element:
                    foreach (var child in LogicalTreeHelper.GetChildren(element)) Collect(child, parts);
                    return;
            }
        }

        private static void Add(string? text, List<string> parts)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            // 아이콘 글꼴은 사용자 영역(U+E000–U+F8FF) 글자를 쓴다.
            var plain = new string(text!.Where(c => c < '' || c > '').ToArray()).Trim();
            if (plain.Length > 0) parts.Add(plain);
        }
    }
}
