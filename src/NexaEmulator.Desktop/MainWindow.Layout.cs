using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NexaEmulator.Runtime;

namespace NexaEmulator.Desktop
{
    /// <summary>메인 창: 칸 너비.</summary>
    public partial class MainWindow
    {
        // ───── 칸 너비(끌어서 바꾸고 %LOCALAPPDATA%\NexaEmulator\layout.txt에 기억한다) ─────

        private const double DefaultSideWidth = 264;
        private const double DefaultInspectorWidth = 320;

        private static string LayoutFile =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexaEmulator", "layout.txt");

        private void LoadLayout()
        {
            try
            {
                if (!File.Exists(LayoutFile)) return;
                foreach (var line in File.ReadAllLines(LayoutFile))
                {
                    var parts = line.Split('=');
                    if (parts.Length != 2 || !double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var width)) continue;
                    if (parts[0].Trim() == "side") SetColumnWidth(SideColumn, width);
                    else if (parts[0].Trim() == "inspector") SetColumnWidth(InspectorColumn, width);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // 기억한 너비를 못 읽으면 처음 너비로 둔다.
            }
        }

        private void SaveLayout()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LayoutFile)!);
                File.WriteAllText(LayoutFile, "side=" + ColumnWidth(SideColumn) + "\ninspector=" + ColumnWidth(InspectorColumn) + "\n");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                EmulatorLog.Warning("칸 너비 저장", ex.Message);
            }
        }

        private static void SetColumnWidth(ColumnDefinition column, double width)
        {
            if (double.IsNaN(width) || double.IsInfinity(width)) return;
            column.Width = new GridLength(Math.Max(column.MinWidth, Math.Min(column.MaxWidth, width)));
        }

        private static string ColumnWidth(ColumnDefinition column) =>
            Math.Round(column.Width.IsAbsolute ? column.Width.Value : column.ActualWidth).ToString(CultureInfo.InvariantCulture);

        private void OnSideSplitterReset(object sender, MouseButtonEventArgs e) => SideColumn.Width = new GridLength(DefaultSideWidth);

        private void OnInspectorSplitterReset(object sender, MouseButtonEventArgs e) => InspectorColumn.Width = new GridLength(DefaultInspectorWidth);
    }
}
