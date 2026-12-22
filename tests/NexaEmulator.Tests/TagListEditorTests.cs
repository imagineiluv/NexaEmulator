using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NexaEmulator.Desktop.Controls;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>목록 칸(also·while·writes·reads)의 글과 표.</summary>
    [Collection(WpfCollection.Name)]
    public class TagListEditorTests
    {
        private readonly WpfThread _wpf;

        public TagListEditorTests(WpfThread wpf) => _wpf = wpf;

        private static TagCatalog Catalog() => TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), null, null);

        private static string Cells(ListLine l) => string.Join("|", l.Variable, l.Tag, l.Item, l.Op, l.Value);

        [Fact]
        public void Text_becomes_cells_and_goes_back_unchanged()
        {
            void Check(ListKind kind, string text, string? nodeTag, string joined, params string[] cells)
            {
                var lines = ListText.Parse(kind, text, nodeTag);
                Assert.Equal(cells, lines.Select(Cells));
                Assert.All(lines, l => Assert.Null(ListText.Problem(kind, l, nodeTag)));
                Assert.Equal(joined, ListText.Format(kind, lines, text));
            }

            Check(ListKind.Conditions, "EQ_STATUS.MODE==1;$count lt 3 ; ONLY != {A.B}", null, "EQ_STATUS.MODE==1; $count lt 3; ONLY != {A.B}",
                "|EQ_STATUS|MODE|eq|1", "|$count||lt|3", "|ONLY||ne|{A.B}");
            Check(ListKind.Conditions, "A.B = 1\nA.C = 2", null, "A.B = 1\nA.C = 2", "|A|B|eq|1", "|A|C|eq|2");
            Check(ListKind.Writes, "RESULT=1; EQ.X = \"a;b\"\r\nY =", "NODE", "RESULT=1\nEQ.X = \"a;b\"\nY =", "||RESULT|eq|1", "|EQ|X|eq|a;b", "||Y|eq|");
            Check(ListKind.Reads, "$lot = REQ.LOT_ID; all_ = REQ.*", null, "$lot = REQ.LOT_ID\nall_ = REQ.*", "lot|REQ|LOT_ID|eq|", "all_|REQ|*|eq|");
        }

        [Fact]
        public void Changed_lines_are_written_so_that_they_read_back_the_same()
        {
            string? Written(ListKind kind, ListLine line, string? nodeTag = null)
            {
                Assert.Null(ListText.Problem(kind, line, nodeTag));
                var text = ListText.Format(kind, new[] { line, new ListLine() });
                Assert.Equal(Cells(line), Cells(ListText.Parse(kind, text, nodeTag).Single()));
                return text;
            }

            Assert.Equal("EQ_STATUS.MODE ≥ 1", Written(ListKind.Conditions, new ListLine("EQ_STATUS", "MODE", "1", "ge")));
            Assert.Equal("$count = 3", Written(ListKind.Conditions, new ListLine("$count", null, "3")));
            Assert.Equal("RESULT = \" a;b \"", Written(ListKind.Writes, new ListLine(null, "RESULT", " a;b "), "NODE"));
            Assert.Equal("PORT_{$port}.QTY = {$qty+1}", Written(ListKind.Writes, new ListLine("PORT_{$port}", "QTY", "{$qty+1}")));
            Assert.Equal("lot = REQ.LOT_ID", Written(ListKind.Reads, new ListLine("REQ", "LOT_ID", variable: "$lot")));
        }

        [Theory]
        [InlineData(ListKind.Conditions, "", "MODE", "1", "", null, "태그를 고른다")]
        [InlineData(ListKind.Conditions, "A", "B", "1;2", "", null, "조건의 값에는 ;를 쓸 수 없다")]
        [InlineData(ListKind.Conditions, "A B", "C", "1", "", null, "이름에는 빈칸")]
        [InlineData(ListKind.Writes, "", "RESULT", "1", "", null, "태그를 고른다")]
        [InlineData(ListKind.Writes, "ONLY", "", "1", "", "NODE", "항목을 고른다")]
        [InlineData(ListKind.Reads, "REQ", "QTY", "", "", null, "변수 이름을 적는다")]
        [InlineData(ListKind.Reads, "", "", "", "lot", null, "태그를 고른다")]
        public void Lines_that_cannot_be_written_say_why(ListKind kind, string tag, string item, string value, string variable, string? nodeTag, string expected) =>
            Assert.Contains(expected, ListText.Problem(kind, new ListLine(tag, item, value, null, variable), nodeTag));

        private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T found) yield return found;
                foreach (var inner in Find<T>(child)) yield return inner;
            }
        }

        private static void Click(DependencyObject root, string nameOrToolTip, int index = 0)
        {
            WpfThread.Settle(); // 줄을 옮기거나 빼면 화면의 줄을 새로 만든다
            Find<Button>(root).Where(b => (b.ToolTip as string ?? b.Content as string) == nameOrToolTip).ElementAt(index).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        private void Show(ListKind kind, string text, string nodeTag, Action<TagListEditor, List<string>> test) => _wpf.Run(() =>
        {
            var catalog = Catalog();
            var editor = new TagListEditor { Kind = kind, NodeTag = nodeTag, Text = text, CatalogSource = () => catalog, Width = 260 };
            var edits = new List<string>();
            editor.Edited += (s, e) => edits.Add(editor.Text);
            WpfThread.Show(new StackPanel { Children = { editor } }, window =>
            {
                test(editor, edits);
                WpfThread.Settle();
            });
        });

        private static void Pick(TagPicker picker, string search)
        {
            picker.Input.Text = search;
            picker.Open(true);
            Assert.True(picker.Matches.Count > 0, search);
            var enter = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(picker)!, 0, System.Windows.Input.Key.Enter)
            {
                RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent,
            };
            picker.Input.RaiseEvent(enter);
        }

        [Fact]
        public void Picking_a_tag_fills_the_item_and_changes_the_text_once()
        {
            Show(ListKind.Conditions, "EQ_STATUS.MODE==1", "", (editor, edits) =>
            {
                Click(editor, "+ 조건");
                WpfThread.Settle();
                Assert.Equal(2, editor.Rows.Count);
                Assert.Empty(edits); // 빈 줄은 글에 적지 않는다
                Pick(Find<TagPicker>(editor).ElementAt(2), "ready");
                Assert.Equal(new[] { "EQ_STATUS.MODE==1; EQ_SIGNAL.READY =" }, edits);
                editor.Rows[1].Op = "ne";
                editor.Rows[1].Value = "0";
                Assert.Equal("EQ_STATUS.MODE==1; EQ_SIGNAL.READY ≠ 0", editor.Text);
                Assert.Equal(3, edits.Count);
            });
        }

        [Fact]
        public void Order_and_removal_change_the_text_and_the_node_tag_is_used_for_items()
        {
            Show(ListKind.Writes, "RESULT = 1\nREPLY = 1", "LOT_START_REPLY", (editor, edits) =>
            {
                Click(editor, "아래로");
                Assert.Equal("REPLY = 1\nRESULT = 1", editor.Text);
                Click(editor, "아래로", 1); // 맨 끝에서는 그대로다
                Click(editor, "이 줄 빼기");
                Assert.Equal("RESULT = 1", editor.Text);
                WpfThread.Settle();

                var pickers = Find<TagPicker>(editor).ToList();
                Assert.Equal("노드의 태그: LOT_START_REPLY", pickers[0].Hint);
                Pick(pickers[1], "repl");
                Assert.Equal("REPLY = 1", editor.Text);

                // 노드의 태그가 비면 항목만 적은 줄은 블록 이름이 된다.
                editor.NodeTag = "";
                Assert.Equal("REPLY", editor.Rows.Single().Tag);
                Click(editor, "이 줄 빼기");
                Assert.Equal("", editor.Text);
            });
        }

        [Fact]
        public void A_line_with_an_error_keeps_the_text_until_it_is_fixed()
        {
            Show(ListKind.Reads, "lot = LOT_START_REQ.LOT_ID", "", (editor, edits) =>
            {
                editor.Rows[0].Variable = "";
                Assert.Contains("변수 이름", editor.Rows[0].Error);
                Assert.Empty(edits);
                editor.Rows[0].Variable = "$id";
                Assert.Null(editor.Rows[0].Error);
                Assert.Equal("id = LOT_START_REQ.LOT_ID", editor.Text);

                // 변수를 비워 두고 고르면 항목 이름이 변수 이름이 된다.
                Click(editor, "+ 읽을 값");
                WpfThread.Settle();
                Pick(Find<TagPicker>(editor).ElementAt(2), "qty");
                Assert.Equal("id = LOT_START_REQ.LOT_ID\nQTY = LOT_START_REQ.QTY", editor.Text);
            });
        }

        [Fact]
        public void Text_that_cannot_be_read_is_shown_as_text_and_the_user_can_choose_text()
        {
            Show(ListKind.Conditions, "이상한 글", "", (editor, edits) =>
            {
                Assert.True(editor.ShowsText);
                editor.Text = "EQ_STATUS.MODE = 1";
                Assert.False(editor.ShowsText);
                try
                {
                    Click(editor, "글로 보기");
                    Assert.True(editor.ShowsText);
                    var box = Find<TextBox>(editor).Single(b => b.AcceptsReturn);
                    box.Text = "EQ_STATUS.MODE = 2; EQ_STATUS.RUN = 1";
                }
                finally
                {
                    Click(editor, "표로 보기");
                }

                Assert.False(editor.ShowsText);
                Assert.Equal(new[] { "2", "1" }, editor.Rows.Select(r => r.Value));
            });
        }

        [Fact]
        public void Long_lists_are_shown_as_text_until_the_table_is_asked_for()
        {
            var text = string.Join("\n", Enumerable.Range(0, TagListEditor.MaxTableRows + 1).Select(i => "EQ_STATUS.I" + i + " = 1"));
            Show(ListKind.Writes, text, "", (editor, edits) =>
            {
                Assert.True(editor.ShowsText);
                Click(editor, "표로 보기");
                Assert.False(editor.ShowsText);
                Assert.Equal(TagListEditor.MaxTableRows + 1, editor.Rows.Count);
                Assert.Empty(edits);
                Assert.Equal(text, editor.Text);
            });
        }

        [Fact]
        public void A_trimmed_text_from_the_model_keeps_the_rows()
        {
            Show(ListKind.Conditions, "EQ_STATUS.MODE = 1", "", (editor, edits) =>
            {
                Click(editor, "+ 조건");
                var rows = editor.Rows.ToList();
                editor.Text = "EQ_STATUS.MODE = 1 ";
                Assert.Equal(rows, editor.Rows);
                editor.Text = "EQ_STATUS.MODE = 3";
                Assert.Equal("3", editor.Rows.Single().Value);
            });
        }
    }
}
