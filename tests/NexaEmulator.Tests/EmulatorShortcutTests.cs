using System;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using NexaEmulator.Desktop;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Workflows;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>메인 창의 단축키와, 기록 표에서 줄을 복사한 글.</summary>
    public class EmulatorShortcutTests
    {
        private const int Workflow = 0;
        private const int Runs = 1;
        private const int Tags = 2;
        private const int Comm = 3;

        private static EmulatorCommand Of(Key key, ModifierKeys modifiers = ModifierKeys.Control, int tab = Workflow, bool editing = true, KeyFocus focus = KeyFocus.Other) =>
            EmulatorShortcuts.Of(key, modifiers, tab, editing, focus);

        [Theory]
        [InlineData(Workflow)]
        [InlineData(Runs)]
        [InlineData(Tags)]
        [InlineData(Comm)]
        public void Files_search_and_tabs_work_in_every_tab_even_in_a_text_box(int tab)
        {
            foreach (var focus in new[] { KeyFocus.Other, KeyFocus.Text, KeyFocus.LogGrid })
            {
                Assert.Equal(EmulatorCommand.Help, Of(Key.F1, ModifierKeys.None, tab, editing: false, focus: focus));
                Assert.Equal(EmulatorCommand.OpenSettings, Of(Key.O, tab: tab, editing: false, focus: focus));
                Assert.Equal(EmulatorCommand.NewWorkflow, Of(Key.N, tab: tab, editing: false, focus: focus));
                Assert.Equal(EmulatorCommand.Find, Of(Key.F, tab: tab, editing: false, focus: focus));
                Assert.Equal(EmulatorCommand.Save, Of(Key.S, tab: tab, focus: focus));
                Assert.Equal(EmulatorCommand.None, Of(Key.S, tab: tab, editing: false, focus: focus));
                Assert.All(new[] { Key.D1, Key.D2, Key.D3, Key.D4 }, key => Assert.Equal(EmulatorCommand.ShowTab, Of(key, tab: tab, editing: false, focus: focus)));
            }

            Assert.Equal(new[] { 0, 1, 2, 3 }, new[] { Key.D1, Key.D2, Key.D3, Key.D4 }.Select(EmulatorShortcuts.TabOf));
            Assert.Equal(EmulatorCommand.None, Of(Key.D5, tab: tab));
        }

        [Fact]
        public void F5_runs_only_an_open_workflow_in_its_tab()
        {
            Assert.Equal(EmulatorCommand.Run, Of(Key.F5, ModifierKeys.None));
            Assert.Equal(EmulatorCommand.Run, Of(Key.F5, ModifierKeys.None, focus: KeyFocus.Text));
            Assert.Equal(EmulatorCommand.None, Of(Key.F5, ModifierKeys.None, editing: false));
            Assert.Equal(EmulatorCommand.None, Of(Key.F5, ModifierKeys.None, tab: Tags));
            Assert.Equal(EmulatorCommand.None, Of(Key.F5));
        }

        [Fact]
        public void Node_keys_stay_out_of_text_boxes_and_other_tabs()
        {
            Assert.Equal(EmulatorCommand.Undo, Of(Key.Z));
            Assert.Equal(EmulatorCommand.Redo, Of(Key.Y));
            Assert.Equal(EmulatorCommand.Redo, Of(Key.Z, ModifierKeys.Control | ModifierKeys.Shift));
            Assert.Equal(EmulatorCommand.CopyNode, Of(Key.C));
            Assert.Equal(EmulatorCommand.PasteNode, Of(Key.V));
            Assert.Equal(EmulatorCommand.DuplicateNode, Of(Key.D));
            foreach (var key in new[] { Key.Z, Key.Y, Key.C, Key.V, Key.D })
            {
                Assert.Equal(EmulatorCommand.None, Of(key, focus: KeyFocus.Text));
                Assert.Equal(EmulatorCommand.None, Of(key, tab: Comm));
                Assert.Equal(EmulatorCommand.None, Of(key, editing: false));
            }
        }

        [Fact]
        public void Ctrl_C_copies_a_row_only_in_a_log_grid()
        {
            Assert.Equal(EmulatorCommand.CopyRow, Of(Key.C, tab: Runs, editing: false, focus: KeyFocus.LogGrid));
            Assert.Equal(EmulatorCommand.CopyRow, Of(Key.C, tab: Comm, focus: KeyFocus.LogGrid));
            Assert.Equal(EmulatorCommand.None, Of(Key.C, tab: Comm));
            Assert.Equal(EmulatorCommand.None, Of(Key.C, tab: Comm, focus: KeyFocus.Text));
        }

        [Fact]
        public void A_copied_row_is_one_line_with_tabs_between_the_cells()
        {
            var row = CommRow.ForNotice("MAIN", "첫 줄\r\n둘째\t줄");
            var cells = row.ToText().Split('\t');
            Assert.Equal(7, cells.Length);
            Assert.Equal(row.Timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture), cells[0]);
            Assert.Equal("MAIN", cells[1]);
            Assert.Equal("알림", cells[2]);
            Assert.Equal("첫 줄 둘째 줄", cells[6]);
            Assert.DoesNotContain("\n", row.ToText());
            Assert.Equal(string.Empty, row.DataText());
        }
    }
}
