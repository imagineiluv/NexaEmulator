using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NexaEmulator.Desktop.Controls;
using NexaEmulator.Runtime;
using NexaOps.Common;
using NexaOps.Common.Wpf;

namespace NexaEmulator.Desktop
{
    /// <summary>메인 창: 칸 너비와 표의 열.</summary>
    public partial class MainWindow
    {
        // ───── 칸 너비(끌어서 바꾸고 %LOCALAPPDATA%\NexaEmulator\layout.txt에 기억한다) ─────

        private const double DefaultSideWidth = 264;
        private const double DefaultInspectorWidth = 320;
        private const double MaxSideWidth = 440;
        private const double MaxInspectorWidth = 560;

        private static string LayoutFile => LayoutStore.FileFor(EmulatorProduct.Name);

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
                AppLog.Warning("칸 너비 저장", ex.Message);
            }
        }

        private void RestoreColumnWidth(ColumnDefinition column, string name)
        {
            if (!double.TryParse(_layout[name], NumberStyles.Float, CultureInfo.InvariantCulture, out var width) || double.IsNaN(width) || double.IsInfinity(width)) return;
            column.Width = new GridLength(Math.Max(column.MinWidth, Math.Min(column.MaxWidth, width)));
        }

        private static string ColumnWidth(ColumnDefinition column) =>
            Math.Round(column.Width.IsAbsolute ? column.Width.Value : column.ActualWidth).ToString(CultureInfo.InvariantCulture);

        // 창이 좁으면 옆 칸과 속성 칸을 줄여 오른쪽이 잘리지 않게 한다.
        // 한도(MaxWidth)만 바꾸므로 기억한 너비는 그대로고, 창을 키우면 돌아온다.
        // 칸을 나눈 Grid는 넘치면 ActualWidth도 넘친 너비가 되므로 그 바깥 것의 너비로 셈한다.
        private void OnRootSizeChanged(object sender, SizeChangedEventArgs e) => LimitColumn(SideColumn, MaxSideWidth, e.NewSize.Width);

        private void OnTabsSizeChanged(object sender, SizeChangedEventArgs e) => LimitColumn(InspectorColumn, MaxInspectorWidth, e.NewSize.Width);

        private static void LimitColumn(ColumnDefinition column, double limit, double width)
        {
            var rest = ((Grid)column.Parent).ColumnDefinitions.First(c => c.Width.IsStar).MinWidth;
            column.MaxWidth = Math.Max(column.MinWidth, Math.Min(limit, width - rest));
        }

        /// <summary>떠 있는 도구 막대에 글까지 다 보이는 너비.</summary>
        private const double WideCanvas = 530;

        // 캔버스가 좁으면 도구 막대의 단추를 그림만 남겨 "노드 추가"까지 다 보이게 한다.
        private void OnCanvasAreaSizeChanged(object sender, SizeChangedEventArgs e)
        {
            var wide = e.NewSize.Width >= WideCanvas;
            FitButton.Content = wide ? "화면 맞춤" : null;
            LayoutButton.Content = wide ? "자동 배치" : null;
        }

        private void OnSideSplitterReset(object sender, MouseButtonEventArgs e) => SideColumn.Width = new GridLength(DefaultSideWidth);

        private void OnInspectorSplitterReset(object sender, MouseButtonEventArgs e) => InspectorColumn.Width = new GridLength(DefaultInspectorWidth);
    }
}
