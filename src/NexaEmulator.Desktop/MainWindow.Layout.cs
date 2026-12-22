using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NexaEmulator.Desktop.Controls;
using NexaEmulator.Runtime;

namespace NexaEmulator.Desktop
{
    /// <summary>메인 창: 칸 너비와 표의 열.</summary>
    public partial class MainWindow
    {
        // ───── 칸 너비(끌어서 바꾸고 %LOCALAPPDATA%\NexaEmulator\layout.txt에 기억한다) ─────

        private const double DefaultSideWidth = 264;
        private const double DefaultInspectorWidth = 320;

        private static string LayoutFile =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexaEmulator", "layout.txt");

        private LayoutStore _layout = new LayoutStore();
        private readonly Dictionary<DataGrid, GridLayout> _gridLayouts = new Dictionary<DataGrid, GridLayout>();

        private void LoadLayout()
        {
            try
            {
                if (File.Exists(LayoutFile)) _layout = LayoutStore.Parse(File.ReadAllText(LayoutFile));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // 기억한 너비를 못 읽으면 처음 너비로 둔다.
            }

            RestoreColumnWidth(SideColumn, "side");
            RestoreColumnWidth(InspectorColumn, "inspector");
            foreach (var grid in new[] { RunGrid, TagGrid, WatchGrid, CommGrid, ParseGrid }) _gridLayouts[grid] = new GridLayout(grid, grid.Name, _layout);
        }

        private void SaveLayout()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LayoutFile)!);
                _layout["side"] = ColumnWidth(SideColumn);
                _layout["inspector"] = ColumnWidth(InspectorColumn);
                foreach (var grid in _gridLayouts.Values) grid.Save(_layout);
                File.WriteAllText(LayoutFile, _layout.ToString());
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                EmulatorLog.Warning("칸 너비 저장", ex.Message);
            }
        }

        private void RestoreColumnWidth(ColumnDefinition column, string name)
        {
            if (!double.TryParse(_layout[name], NumberStyles.Float, CultureInfo.InvariantCulture, out var width) || double.IsNaN(width) || double.IsInfinity(width)) return;
            column.Width = new GridLength(Math.Max(column.MinWidth, Math.Min(column.MaxWidth, width)));
        }

        private static string ColumnWidth(ColumnDefinition column) =>
            Math.Round(column.Width.IsAbsolute ? column.Width.Value : column.ActualWidth).ToString(CultureInfo.InvariantCulture);

        private void OnSideSplitterReset(object sender, MouseButtonEventArgs e) => SideColumn.Width = new GridLength(DefaultSideWidth);

        private void OnInspectorSplitterReset(object sender, MouseButtonEventArgs e) => InspectorColumn.Width = new GridLength(DefaultInspectorWidth);
    }
}
