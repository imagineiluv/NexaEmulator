using System.Windows.Input;

namespace NexaEmulator.Desktop
{
    /// <summary>메인 창의 단축키가 하는 일.</summary>
    public enum EmulatorCommand
    {
        None,
        Help,
        OpenSettings,
        NewWorkflow,
        Save,
        Find,
        Run,
        Undo,
        Redo,
        CopyNode,
        PasteNode,
        DuplicateNode,
        CopyRow,
        ShowTab,
    }

    /// <summary>키를 받은 칸의 갈래.</summary>
    public enum KeyFocus
    {
        Other,

        /// <summary>글 칸. 되돌리기·복사·붙여넣기는 글 칸의 키로 남긴다.</summary>
        Text,

        /// <summary>진행, 통신 기록, 값 기록 표.</summary>
        LogGrid,
    }

    /// <summary>어떤 키가 무슨 일을 하는지 정한다. 창 없이 시험할 수 있게 창에서 떼어 놓았다.</summary>
    public static class EmulatorShortcuts
    {
        private const int WorkflowTab = 0;

        /// <param name="tab">지금 탭 번호(워크플로우 0, 진행 1, 태그 2, 통신 3).</param>
        /// <param name="editing">워크플로우를 열어 두었는지.</param>
        public static EmulatorCommand Of(Key key, ModifierKeys modifiers, int tab, bool editing, KeyFocus focus)
        {
            if (modifiers == ModifierKeys.None && key == Key.F1) return EmulatorCommand.Help;
            if (modifiers == ModifierKeys.Control)
            {
                switch (key)
                {
                    case Key.O: return EmulatorCommand.OpenSettings;
                    case Key.N: return EmulatorCommand.NewWorkflow;
                    case Key.F: return EmulatorCommand.Find;
                    case Key.S: return editing ? EmulatorCommand.Save : EmulatorCommand.None;
                    case Key.C when focus == KeyFocus.LogGrid: return EmulatorCommand.CopyRow;
                }

                if (TabOf(key) >= 0) return EmulatorCommand.ShowTab;
            }

            if (!editing || tab != WorkflowTab) return EmulatorCommand.None;
            if (modifiers == ModifierKeys.None && key == Key.F5) return EmulatorCommand.Run;
            if (focus == KeyFocus.Text) return EmulatorCommand.None;
            if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.Z) return EmulatorCommand.Redo;
            if (modifiers != ModifierKeys.Control) return EmulatorCommand.None;
            return key switch
            {
                Key.Z => EmulatorCommand.Undo,
                Key.Y => EmulatorCommand.Redo,
                Key.C => EmulatorCommand.CopyNode,
                Key.V => EmulatorCommand.PasteNode,
                Key.D => EmulatorCommand.DuplicateNode,
                _ => EmulatorCommand.None,
            };
        }

        /// <summary>Ctrl+1~4가 여는 탭 번호. 다른 키면 -1.</summary>
        public static int TabOf(Key key) => key >= Key.D1 && key <= Key.D4 ? key - Key.D1 : -1;
    }
}
