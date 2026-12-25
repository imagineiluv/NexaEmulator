using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace NexaOps.Common.Wpf
{
    /// <summary>
    /// 밝은 화면과 어두운 화면을 바꾸고, 고른 것을 기억한다(%LOCALAPPDATA%\<제품 이름>\theme.txt).
    /// Windows 고대비가 켜져 있으면 그 위에 시스템 색을 덮는다(켜고 끄는 것도 따라간다).
    /// </summary>
    public static class ThemeManager
    {
        private static readonly Uri LightUri = new Uri("/NexaOps.Common.Wpf;component/Themes/Light.xaml", UriKind.Relative);
        private static readonly Uri DarkUri = new Uri("/NexaOps.Common.Wpf;component/Themes/Dark.xaml", UriKind.Relative);

        public static bool IsDark { get; private set; }

        public static event EventHandler? Changed;

        /// <summary>기억하는 파일을 둘 폴더 이름(제품 이름). <see cref="LoadSaved"/>보다 먼저 정한다.</summary>
        public static string Product { get; set; } = "NexaEmulator";

        private static string ThemeFile => FileFor(Product);

        /// <summary>제품마다 테마를 기억하는 파일(%LOCALAPPDATA%\<제품 이름>\theme.txt).</summary>
        public static string FileFor(string product) =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), product, "theme.txt");

        /// <summary>기억한 테마를 적용한다. 없으면 밝은 화면.</summary>
        public static void LoadSaved()
        {
            SystemParameters.StaticPropertyChanged -= OnSystemParameterChanged;
            SystemParameters.StaticPropertyChanged += OnSystemParameterChanged;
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
            ApplyHighContrast();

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

        /// <summary>고대비를 켜고 끄는지 본다.</summary>
        private static void OnSystemParameterChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(SystemParameters.HighContrast) || Application.Current is null) return;
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                ApplyHighContrast();
                Changed?.Invoke(null, EventArgs.Empty);
            }));
        }

        private const string HighContrastMarker = "Nx.HighContrast";

        /// <summary>고대비면 Nx.* 색을 시스템 색으로 덮는 사전을 맨 뒤에 둔다(뒤의 사전이 이긴다). 아니면 뺀다.</summary>
        private static void ApplyHighContrast()
        {
            var dictionaries = Application.Current.Resources.MergedDictionaries;
            var existing = dictionaries.FirstOrDefault(d => d.Contains(HighContrastMarker));
            if (existing != null) dictionaries.Remove(existing);
            if (SystemParameters.HighContrast) dictionaries.Add(BuildHighContrast());
        }

        /// <summary>
        /// 고대비 색. 바탕은 Window, 글자·테두리는 WindowText, 강조는 Highlight로 모은다.
        /// 성공·경고·오류도 글자 색 하나로 둔다(상태는 ✓ ⏸ ✕ ! 모양과 글로 구분한다).
        /// </summary>
        private static ResourceDictionary BuildHighContrast()
        {
            var window = SystemColors.WindowBrush;
            var text = SystemColors.WindowTextBrush;
            var highlight = SystemColors.HighlightBrush;
            var d = new ResourceDictionary { [HighContrastMarker] = true };
            foreach (var key in new[] { "Nx.Window", "Nx.Surface", "Nx.SurfaceAlt", "Nx.Hover", "Nx.Canvas", "Nx.AccentSoft", "Nx.AccentFaint",
                                         "Nx.SuccessSoft", "Nx.DangerSoft", "Nx.WarningSoft", "Nx.PurpleSoft" })
                d[key] = window;
            foreach (var key in new[] { "Nx.Border", "Nx.BorderStrong", "Nx.Text", "Nx.TextMuted", "Nx.TextSubtle", "Nx.Edge",
                                         "Nx.Success", "Nx.Danger", "Nx.Warning", "Nx.Purple" })
                d[key] = text;
            d["Nx.Accent"] = highlight;
            d["Nx.AccentHover"] = highlight;
            d["Nx.AccentText"] = SystemColors.HighlightTextBrush;
            d["Nx.CanvasDot"] = SystemColors.GrayTextBrush;
            d["Nx.ShadowColor"] = Colors.Transparent;

            // Light.xaml·Dark.xaml이 덮은 시스템 색을 되돌린다.
            d[SystemColors.ControlBrushKey] = SystemColors.ControlBrush;
            d[SystemColors.WindowBrushKey] = window;
            d[SystemColors.ControlTextBrushKey] = SystemColors.ControlTextBrush;
            d[SystemColors.WindowTextBrushKey] = text;
            d[SystemColors.GrayTextBrushKey] = SystemColors.GrayTextBrush;
            return d;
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
