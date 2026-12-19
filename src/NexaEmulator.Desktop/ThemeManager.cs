using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace NexaEmulator.Desktop
{
    /// <summary>밝은 화면과 어두운 화면을 바꾸고, 고른 것을 기억한다(%LOCALAPPDATA%\NexaEmulator\theme.txt).</summary>
    public static class ThemeManager
    {
        private static readonly Uri LightUri = new Uri("Themes/Light.xaml", UriKind.Relative);
        private static readonly Uri DarkUri = new Uri("Themes/Dark.xaml", UriKind.Relative);

        public static bool IsDark { get; private set; }

        public static event EventHandler? Changed;

        private static string ThemeFile =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexaEmulator", "theme.txt");

        /// <summary>기억한 테마를 적용한다. 없으면 밝은 화면.</summary>
        public static void LoadSaved()
        {
            var dark = false;
            try
            {
                dark = File.Exists(ThemeFile) && string.Equals(File.ReadAllText(ThemeFile).Trim(), "dark", StringComparison.OrdinalIgnoreCase);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            Apply(dark, false);
        }

        public static void Apply(bool dark, bool remember = true)
        {
            var dictionaries = Application.Current.Resources.MergedDictionaries;
            var current = dictionaries.FirstOrDefault(d => d.Source != null &&
                (d.Source.OriginalString.EndsWith("Light.xaml", StringComparison.OrdinalIgnoreCase) ||
                 d.Source.OriginalString.EndsWith("Dark.xaml", StringComparison.OrdinalIgnoreCase)));
            var next = new ResourceDictionary { Source = dark ? DarkUri : LightUri };
            if (current is null) dictionaries.Insert(0, next);
            else dictionaries[dictionaries.IndexOf(current)] = next;
            IsDark = dark;

            if (remember)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(ThemeFile)!);
                    File.WriteAllText(ThemeFile, dark ? "dark" : "light");
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            foreach (Window window in Application.Current.Windows) ApplyTitleBar(window);
            Changed?.Invoke(null, EventArgs.Empty);
        }

        /// <summary>창 제목 줄도 테마에 맞춘다(Windows 10 20H1 이상, 11). 안 되는 Windows에서는 그냥 둔다.</summary>
        public static void ApplyTitleBar(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;
            var value = IsDark ? 1 : 0;
            try
            {
                if (DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref value, sizeof(int)) != 0)
                    DwmSetWindowAttribute(handle, DwmUseImmersiveDarkModeBefore20H1, ref value, sizeof(int));
            }
            catch (DllNotFoundException)
            {
            }
            catch (EntryPointNotFoundException)
            {
            }
        }

        private const int DwmUseImmersiveDarkMode = 20;
        private const int DwmUseImmersiveDarkModeBefore20H1 = 19;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
