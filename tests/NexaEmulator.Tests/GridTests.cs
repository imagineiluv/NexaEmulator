using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using NexaEmulator.Desktop;
using NexaOps.Common.Wpf;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>표 공통 스타일: 열 너비 손잡이, 정렬 화살표, 잘린 글 풍선 도움말.</summary>
    [Collection(WpfCollection.Name)]
    public class GridTests
    {
        private readonly WpfThread _wpf;

        public GridTests(WpfThread wpf) => _wpf = wpf;

        private static DataGrid NewGrid()
        {
            var grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = new[] { new KeyValuePair<string, string>("A", "1"), new KeyValuePair<string, string>("B", "2") } };
            grid.Columns.Add(new DataGridTextColumn { Header = "블록", Binding = new Binding("Key"), Width = 120 });
            grid.Columns.Add(new DataGridTextColumn { Header = "값", Binding = new Binding("Value"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            return grid;
        }

        private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T hit) yield return hit;
                foreach (var inner in Find<T>(child)) yield return inner;
            }
        }

        private static DataGridColumnHeader Header(DataGrid grid, int column) =>
            Find<DataGridColumnHeader>(grid).Single(h => h.Column == grid.Columns[column]);

        private static Thumb RightGripper(DataGridColumnHeader header) => (Thumb)header.Template.FindName("PART_RightHeaderGripper", header);

        [Fact]
        public void Columns_are_resized_by_dragging_the_header_edge_and_keep_a_minimum()
        {
            _wpf.Run(() =>
            {
                var grid = NewGrid();
                WpfThread.Show(grid, window =>
                {
                    var gripper = RightGripper(Header(grid, 0));
                    Assert.True(gripper.IsVisible && gripper.ActualWidth >= 6 && gripper.ActualHeight > 10, "손잡이를 잡을 수 없다");
                    void Drag(double by)
                    {
                        gripper.RaiseEvent(new DragStartedEventArgs(0, 0));
                        gripper.RaiseEvent(new DragDeltaEventArgs(by, 0));
                        gripper.RaiseEvent(new DragCompletedEventArgs(by, 0, false));
                        WpfThread.Settle();
                    }

                    Drag(60);
                    Assert.Equal(180, grid.Columns[0].ActualWidth, 0);
                    Drag(-500);
                    Assert.Equal(52, grid.Columns[0].ActualWidth, 0);
                });
            });
        }

        [Fact]
        public void Sorted_header_shows_an_arrow()
        {
            _wpf.Run(() =>
            {
                var grid = NewGrid();
                WpfThread.Show(grid, window =>
                {
                    var header = Header(grid, 0);
                    var arrow = (Path)header.Template.FindName("SortArrow", header);
                    Assert.Equal(Visibility.Collapsed, arrow.Visibility);
                    grid.Columns[0].SortDirection = ListSortDirection.Ascending;
                    WpfThread.Settle();
                    Assert.Equal(Visibility.Visible, arrow.Visibility);
                });
            });
        }

        [Fact]
        public void Tooltip_shows_the_whole_text_only_while_it_is_cut()
        {
            _wpf.Run(() =>
            {
                const string text = "ZONE_START_PANEL_ID01_BLOCK.PANEL_ID";
                var block = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, Width = 60 };
                var own = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, Width = 60, ToolTip = "따로 적음" };
                WpfThread.Show(new StackPanel { Children = { block, own } }, window =>
                {
                    TrimmedToolTip.Update(block);
                    Assert.Equal(text, block.ToolTip);
                    TrimmedToolTip.Update(own);
                    Assert.Equal("따로 적음", own.ToolTip);

                    block.Width = 600;
                    WpfThread.Settle();
                    TrimmedToolTip.Update(block);
                    Assert.Null(block.ToolTip);
                });
            });
        }
    }
}
