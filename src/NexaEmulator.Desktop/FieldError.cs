using System.Windows;
using System.Windows.Automation;

namespace NexaEmulator.Desktop
{
    /// <summary>
    /// 입력 칸의 형식 오류(메시지 상자 대신). <c>desktop:FieldError.Text="{Binding PortError}"</c>처럼 붙이면
    /// 글이 있는 동안 칸 테두리가 빨갛게 되고(Controls.xaml의 TextBox 틀), 화면 읽기 프로그램은 오류 글을 칸 상태로 읽는다.
    /// 칸 옆에 보일 글은 같은 값을 TextBlock에 묶어 보인다.
    /// </summary>
    public static class FieldError
    {
        public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
            "Text", typeof(string), typeof(FieldError), new PropertyMetadata(null, OnTextChanged));

        private static readonly DependencyPropertyKey HasErrorKey = DependencyProperty.RegisterAttachedReadOnly(
            "HasError", typeof(bool), typeof(FieldError), new PropertyMetadata(false));

        public static readonly DependencyProperty HasErrorProperty = HasErrorKey.DependencyProperty;

        public static string? GetText(DependencyObject element) => (string?)element.GetValue(TextProperty);

        public static void SetText(DependencyObject element, string? value) => element.SetValue(TextProperty, value);

        public static bool GetHasError(DependencyObject element) => (bool)element.GetValue(HasErrorProperty);

        private static void OnTextChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
        {
            var text = e.NewValue as string;
            var hasError = !string.IsNullOrWhiteSpace(text);
            element.SetValue(HasErrorKey, hasError);
            if (hasError) AutomationProperties.SetItemStatus(element, "오류: " + text);
            else element.ClearValue(AutomationProperties.ItemStatusProperty);
        }
    }
}
