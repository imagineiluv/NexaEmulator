using System;
using System.Linq;
using System.Windows;
using NexaFramework.Design;
using NexaFramework.Design.Wpf;
using NexaOps.Common;
using NexaOps.Common.Wpf;

namespace NexaEmulator.Desktop
{
    /// <summary>
    /// NexaFramework.Design.Wpf를 쓰는 창과 NexaOps.Common.Wpf를 쓰는 창이 함께 있는 동안, 앞의 것을 제품의 밝게/어둡게에 맞춘다.
    /// 고대비는 테마가 스스로 따라간다. nexa-default가 이 제품의 파란색과 가장 가깝다.
    /// </summary>
    internal static class DesignTheme
    {
        /// <summary>알림의 무게마다 라이브러리의 색과 그림.</summary>
        public static VisualTone ToneOf(NoticeLevel level) => level switch
        {
            NoticeLevel.Error => VisualTone.Danger,
            NoticeLevel.Warning => VisualTone.Warning,
            NoticeLevel.Success => VisualTone.Success,
            _ => VisualTone.Info,
        };

        /// <summary>창이 닫힐 때까지 <see cref="ThemeManager"/>를 따른다. 창의 리소스에 <see cref="NexaTheme"/>이 하나 있어야 한다.</summary>
        public static void Follow(Window window)
        {
            var theme = window.Resources.MergedDictionaries.OfType<NexaTheme>().Single();
            void Update(object? sender, EventArgs e) => theme.Mode = ThemeManager.IsDark ? NexaThemeMode.Dark : NexaThemeMode.Light;
            Update(null, EventArgs.Empty);
            ThemeManager.Changed += Update;
            window.Closed += (s, e) => ThemeManager.Changed -= Update;
        }
    }
}
