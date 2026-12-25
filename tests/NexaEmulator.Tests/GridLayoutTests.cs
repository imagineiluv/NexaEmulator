using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using NexaEmulator.Desktop;
using NexaEmulator.Desktop.Controls;
using NexaOps.Common.Wpf;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>표의 열 너비·순서·숨김 기억하기와 머리글 메뉴.</summary>
    [Collection(WpfCollection.Name)]
    public class GridLayoutTests
    {
        private readonly WpfThread _wpf;

        public GridLayoutTests(WpfThread wpf) => _wpf = wpf;

        private static DataGrid NewGrid()
        {
            var grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = new[] { "A", "B" } };
            grid.Columns.Add(new DataGridTextColumn { Header = "블록", Binding = new Binding("Length"), Width = new DataGridLength(1.3, DataGridLengthUnitType.Star) });
            grid.Columns.Add(new DataGridTextColumn { Header = "주소", Binding = new Binding("Length"), Width = DataGridLength.SizeToCells });
            grid.Columns.Add(new DataGridTextColumn { Header = "값 (눌러서 고친다)", Binding = new Binding("Length"), Width = 120 });
            return grid;
        }

        private void WithGrid(string layout, Action<DataGrid, GridLayout> test) => _wpf.Run(() =>
        {
            var grid = NewGrid();
            var state = new GridLayout(grid, "T", LayoutStore.Parse(layout));
            WpfThread.Show(grid, _ => test(grid, state));
        });

        private static string Saved(GridLayout layout, string before = "")
        {
            var store = LayoutStore.Parse(before);
            layout.Save(store);
            return store.ToString();
        }

        private static string Order(DataGrid grid) => string.Join(",", grid.Columns.OrderBy(c => c.DisplayIndex).Select(c => ((string)c.Header).Split(' ')[0]));

        [Fact]
        public void Only_what_differs_from_the_start_is_written_and_comes_back()
        {
            var text = string.Empty;
            WithGrid("", (grid, layout) =>
            {
                Assert.Equal("side=264\n", Saved(layout, "side=264\n"));
                grid.Columns[0].Width = new DataGridLength(2.25, DataGridLengthUnitType.Star);
                grid.Columns[1].Width = 180.4;
                grid.Columns[2].DisplayIndex = 0;
                layout.SetHidden(grid.Columns[1], true);
                text = Saved(layout, "side=264\n");
                Assert.Equal("side=264\ngrid.T.@hidden=주소\ngrid.T.@order=값,블록,주소\ngrid.T.블록=2.25*\ngrid.T.주소=180\n", text);
            });
            WithGrid(text, (grid, layout) =>
            {
                Assert.Equal("값,블록,주소", Order(grid));
                Assert.Equal(new DataGridLength(2.25, DataGridLengthUnitType.Star).ToString(), grid.Columns[0].Width.ToString());
                Assert.Equal(180, grid.Columns[1].Width.Value);
                Assert.Equal(new[] { Visibility.Visible, Visibility.Collapsed, Visibility.Visible }, grid.Columns.Select(c => c.Visibility));
                Assert.Equal(text, Saved(layout, "side=264\n"));

                layout.Reset();
                layout.SetHidden(grid.Columns[1], false);
                Assert.Equal("블록,주소,값", Order(grid));
                Assert.Equal("side=264\n", Saved(layout, text));
            });
        }

        [Fact]
        public void Wrong_and_unknown_lines_are_ignored()
        {
            WithGrid("grid.T.블록=넓게\ngrid.T.값=-5\ngrid.T.주소=NaN\ngrid.T.@order=없는 열,주소,주소\ngrid.T.@hidden=블록,주소,값\ngrid.Other.블록=99", (grid, layout) =>
            {
                Assert.Equal("주소,블록,값", Order(grid));
                Assert.Equal(new[] { "1.3*", "SizeToCells", "120" }, grid.Columns.Select(c => new DataGridLengthConverter().ConvertToInvariantString(c.Width)));
                Assert.All(grid.Columns, c => Assert.Equal(Visibility.Visible, c.Visibility));
                Assert.Contains("grid.Other.블록=99", Saved(layout, "grid.Other.블록=99"));
            });
        }

        [Fact]
        public void The_header_menu_hides_columns_but_never_all_of_them()
        {
            WithGrid("", (grid, layout) =>
            {
                // IOConfig가 없을 때의 IOName처럼 프로그램이 숨긴 열은 메뉴에 없다.
                layout.SetAvailable(grid.Columns[1], false);
                var items = layout.CreateMenu().Items.OfType<MenuItem>().ToList();
                Assert.Equal(new[] { "블록", "값", "열 너비·순서 처음대로" }, items.Select(i => i.Header));
                Assert.All(items.Take(2), i => Assert.True(i.IsChecked && i.IsEnabled && i.StaysOpenOnClick));

                items[0].IsChecked = false;
                Assert.Equal(Visibility.Collapsed, grid.Columns[0].Visibility);
                Assert.False(items[1].IsEnabled);
                items[0].IsChecked = true;
                Assert.Equal(Visibility.Visible, grid.Columns[0].Visibility);
                Assert.True(items[1].IsEnabled);

                // 사람이 숨긴 열은 프로그램이 다시 보여도 되는 때가 와도 숨은 채다.
                layout.SetHidden(grid.Columns[1], true);
                layout.SetAvailable(grid.Columns[1], true);
                Assert.Equal(Visibility.Collapsed, grid.Columns[1].Visibility);

                grid.Columns[2].Width = 300;
                items[2].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal(120, grid.Columns[2].Width.Value);
            });
        }
    }
}
