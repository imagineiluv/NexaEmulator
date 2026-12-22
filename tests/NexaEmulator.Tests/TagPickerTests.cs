using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NexaEmulator.Desktop.Controls;
using NexaEmulator.Tags;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>태그 찾기와 고르는 칸.</summary>
    [Collection(WpfCollection.Name)]
    public class TagPickerTests
    {
        private readonly WpfThread _wpf;

        public TagPickerTests(WpfThread wpf) => _wpf = wpf;

        private static TagCatalog Catalog(bool io = false) =>
            TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), io ? TestSupport.Sample("IOConfig.json") : null, io ? "EQ01_PLC" : null);

        [Theory]
        [InlineData("", "EQ_STATUS,LOT_START_REQ,LOT_START_REPLY,EQ_SIGNAL,PROCESS_DATA")]
        [InlineData("lotstartrep", "LOT_START_REPLY,LOT_START_REPLY.REPLY,LOT_START_REPLY.RESULT")] // 대소문자·_ 무시
        [InlineData("lot_id", "LOT_START_REQ.LOT_ID")]
        [InlineData("req.qty", "LOT_START_REQ.QTY")]                 // 점과 빈칸은 낱말을 나눈다
        [InlineData("qty start", "LOT_START_REQ.QTY")]
        [InlineData("d2001", "LOT_START_REQ.LOT_ID")]                // 주소
        [InlineData("w1000", "EQ_STATUS,EQ_STATUS.ALIVE,EQ_STATUS.RUN")]
        [InlineData("없는것", "")]
        public void Search_looks_at_names_addresses_and_words(string text, string expected) =>
            Assert.Equal(expected, string.Join(",", TagSearch.Find(Catalog(), text).Select(m => m.Name)));

        [Fact]
        public void Search_finds_word_initials_and_ionames()
        {
            Assert.Equal("LOT_START_REQ", TagSearch.Find(Catalog(), "lsr")[0].Name);
            Assert.Equal("EQ01_STATUS", TagSearch.Find(Catalog(true), "eq01_sta")[0].Tag);
            Assert.Equal("EQ_STATUS", TagSearch.Find(Catalog(true), "eq_sta")[0].Tag);
            var block = Catalog().FindBlock("LOT_START_REQ")!;
            Assert.Equal("REQ,LOT_ID,QTY", string.Join(",", TagSearch.FindItems(Catalog(), block, "").Select(m => m.Item!.Name)));
            Assert.Equal("LOT_ID", TagSearch.FindItems(Catalog(), block, "lot").Single().Item!.Name);
        }

        private static void Press(TagPicker picker, Key key)
        {
            var source = PresentationSource.FromVisual(picker)!;
            picker.Input.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        }

        [Fact]
        public void Arrow_and_enter_pick_a_row_and_escape_keeps_the_typed_text()
        {
            _wpf.Run(() =>
            {
                var catalog = Catalog();
                var picker = new TagPicker { CatalogSource = () => catalog };
                TagMatch? picked = null;
                var commits = 0;
                picker.Picked += (s, e) => picked = e.Match;
                picker.Committed += (s, e) => commits++;
                WpfThread.Show(new StackPanel { Children = { picker } }, window =>
                {
                    picker.Input.Text = "qty";
                    picker.Open(true);
                    WpfThread.Settle();
                    Assert.True(picker.IsOpen);
                    Assert.Equal("LOT_START_REQ.QTY", picker.Matches.Single().Name);
                    Press(picker, Key.Enter);
                    Assert.False(picker.IsOpen);
                    Assert.Equal("LOT_START_REQ", picker.Text);
                    Assert.Equal("QTY", picked!.Item!.Name);
                    Assert.Equal(1, commits);

                    // 모두 보기는 지금 값의 줄에서 시작한다.
                    picker.Open(false);
                    Assert.Equal(5, picker.Matches.Count);
                    Press(picker, Key.Down);
                    Press(picker, Key.Enter);
                    Assert.Equal("LOT_START_REPLY", picker.Text);

                    // 목록에 없는 글도 받는다.
                    picker.Input.Text = "PORT_{$port}_BLOCK";
                    picker.Open(true);
                    Assert.Empty(picker.Matches);
                    Press(picker, Key.Escape);
                    Assert.False(picker.IsOpen);
                    Assert.Equal("LOT_START_REPLY", picker.Text);
                    Assert.True(TagPicker.CommitFocused(picker.Input));
                    Assert.Equal("PORT_{$port}_BLOCK", picker.Text);
                });
            });
        }

        private static T Find<T>(DependencyObject root) where T : DependencyObject
        {
            for (DependencyObject at = root; ; at = VisualTreeHelper.GetChild(at, 0))
                if (at is T found) return found;
        }

        /// <summary>
        /// 목록의 줄을 왼쪽 단추로 누른다. 실제 마우스처럼 줄 안의 글에서 난 누르기를 넣고, 화면 일이 끝날 때까지 기다린다.
        /// 줄이 누르기를 처리했으면 true(그래야 포커스가 글 상자에 남는다).
        /// </summary>
        private static bool Click(TagPicker picker, string name)
        {
            WpfThread.Settle();
            var rows = (ListBox)picker.FindName("Rows");
            var row = (DependencyObject)rows.ItemContainerGenerator.ContainerFromItem(picker.Matches.Single(m => m.Name == name));
            var press = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent };
            Find<TextBlock>(row).RaiseEvent(press);
            WpfThread.Settle();
            return press.Handled;
        }

        [Fact]
        public void Clicking_a_row_picks_that_row_and_not_the_typed_text_or_the_selected_row()
        {
            _wpf.Run(() =>
            {
                var catalog = Catalog();
                var picker = new TagPicker { CatalogSource = () => catalog };
                TagMatch? picked = null;
                var commits = 0;
                picker.Picked += (s, e) => picked = e.Match;
                picker.Committed += (s, e) => commits++;
                WpfThread.Show(new StackPanel { Children = { picker } }, window =>
                {
                    // 첫 줄이 골라져 있어도 누른 줄을 넣는다.
                    picker.Input.Text = "lotstartrep";
                    picker.Open(true);
                    Assert.True(Click(picker, "LOT_START_REPLY.RESULT"));
                    Assert.False(picker.IsOpen);
                    Assert.Equal(("LOT_START_REPLY", "LOT_START_REPLY"), (picker.Text, picker.Input.Text));
                    Assert.Equal("RESULT", picked!.Item!.Name);
                    Assert.Equal(1, commits);

                    // 모두 보기에서 블록 줄을 누르면 항목 없이 블록만 고른다.
                    picker.Open(false);
                    Assert.True(Click(picker, "PROCESS_DATA"));
                    Assert.Equal("PROCESS_DATA", picker.Text);
                    Assert.Null(picked.Item);
                    Assert.Equal(2, commits);

                    // 항목 칸은 항목 이름만 넣는다.
                    picker.BlockSource = () => "EQ_STATUS";
                    picker.Open(false);
                    Assert.True(Click(picker, picker.Matches.Single(m => m.Item!.Name == "MODE").Name));
                    Assert.Equal("MODE", picker.Text);
                    Assert.Equal(3, commits);
                });
            });
        }

        [Fact]
        public void Empty_cell_says_what_can_be_searched_and_the_button_selects_the_old_text()
        {
            _wpf.Run(() =>
            {
                var catalog = Catalog();
                var picker = new TagPicker { CatalogSource = () => catalog };
                WpfThread.Show(new StackPanel { Children = { picker } }, window =>
                {
                    var hint = (TextBlock)picker.FindName("HintText");
                    Assert.Equal(("이름·항목·주소로 찾기", Visibility.Visible), (hint.Text, hint.Visibility));
                    picker.Text = "EQ_STATUS";
                    Assert.Equal(Visibility.Collapsed, hint.Visibility);

                    ((Button)picker.FindName("OpenButton")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    Assert.True(picker.IsOpen);
                    Assert.Equal(catalog.Blocks.Count, picker.Matches.Count);
                    Assert.Equal("EQ_STATUS", picker.Input.SelectedText);
                    picker.Commit();

                    picker.Text = string.Empty;
                    picker.BlockSource = () => "EQ_STATUS";
                    Assert.Equal(("항목·주소로 찾기", Visibility.Visible), (hint.Text, hint.Visibility));
                });
            });
        }

        [Fact]
        public void Item_picker_lists_only_the_items_of_the_block()
        {
            _wpf.Run(() =>
            {
                var catalog = Catalog();
                var block = "EQ_STATUS";
                var picker = new TagPicker { CatalogSource = () => catalog, BlockSource = () => block };
                WpfThread.Show(new StackPanel { Children = { picker } }, window =>
                {
                    picker.Open(false);
                    Assert.Equal("ALIVE,RUN,MODE,ALARM_CODE", string.Join(",", picker.Matches.Select(m => m.Item!.Name)));
                    Press(picker, Key.Down);
                    Press(picker, Key.Down);
                    Press(picker, Key.Enter);
                    Assert.Equal("RUN", picker.Text);
                    block = "NOPE";
                    picker.Open(false);
                    Assert.Empty(picker.Matches);
                    picker.Commit();
                });
            });
        }
    }
}
