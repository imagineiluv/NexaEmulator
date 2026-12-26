using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NexaOps.Common.Wpf;

namespace NexaSimulator.Desktop
{
    // 단축키와 오른쪽 단추 메뉴. 단추·메뉴·단축키가 같은 일을 하도록 여기서 같은 처리기를 부른다.
    public partial class SecsWindow
    {
        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            // Alt와 함께 누른 키는 SystemKey로 온다.
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (HandleKey(key, Keyboard.Modifiers, Keyboard.FocusedElement as DependencyObject)) e.Handled = true;
        }

        /// <summary>단축키 하나를 처리한다. 처리했으면 참. focus는 키를 받은 칸이다(없으면 null).</summary>
        public bool HandleKey(Key key, ModifierKeys modifiers, DependencyObject? focus)
        {
            if (key == Key.F1 && modifiers == ModifierKeys.None)
            {
                ShowHelp();
                return true;
            }

            if (key == Key.M && modifiers == ModifierKeys.Control)
            {
                var viewer = ReferenceEquals(Tabs.SelectedItem, ViewerTab);
                if (viewer) OnMakeSmd(this, new RoutedEventArgs());
                else OnConvert(this, new RoutedEventArgs());
                return true;
            }

            if (key == Key.L && modifiers == ModifierKeys.Control)
            {
                ShowSendLog(ReferenceEquals(Tabs.SelectedItem, ViewerTab));
                return true;
            }

            if (ReferenceEquals(Tabs.SelectedItem, ViewerTab))
            {
                if (key != Key.F || modifiers != ModifierKeys.Control) return false;
                FocusAndSelect(ViewerSearchBox);
                return true;
            }

            if (ReferenceEquals(Tabs.SelectedItem, ScenarioTab)) return ScenarioPane.HandleKey(key, modifiers, focus);
            if (!ReferenceEquals(Tabs.SelectedItem, SimulatorTab)) return false;
            var inMessages = IsWithin(focus, MessageGrid);
            var inItems = IsWithin(focus, ItemGrid);
            var click = new RoutedEventArgs();

            if (modifiers == ModifierKeys.Control)
            {
                switch (key)
                {
                    case Key.S:
                        CommitFocusedEdit();
                        SaveSmd(_smdPath);
                        return true;
                    case Key.O:
                        OnOpenSmd(this, click);
                        return true;
                    case Key.N:
                        CommitFocusedEdit();
                        OnNewSmd(this, click);
                        return true;
                    // 글 보기 안에서는 Ctrl+Enter가 "글을 본문에 적용"이다.
                    case Key.Enter when !ReferenceEquals(focus, BodyTextBox):
                        SendByKey();
                        return true;
                    case Key.R:
                        if (ResendButton.IsEnabled) OnResend(this, click);
                        return true;
                    case Key.F:
                        FocusAndSelect(MessageSearchBox);
                        return true;
                    case Key.D when inMessages:
                        OnCopyMessage(this, click);
                        return true;
                    case Key.D when inItems:
                        if (DuplicateItemButton.IsEnabled) OnDuplicateItem(this, click);
                        return true;
                }

                return false;
            }

            if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                if (key != Key.S) return false;
                CommitFocusedEdit();
                SaveSmd(null);
                return true;
            }

            if (modifiers == ModifierKeys.Alt)
            {
                if (!inItems || (key != Key.Up && key != Key.Down)) return false;
                MoveItem(key == Key.Up ? -1 : 1);
                return true;
            }

            if (modifiers != ModifierKeys.None) return false;
            switch (key)
            {
                case Key.F5:
                case Key.Enter when inMessages:
                    SendByKey();
                    return true;
                case Key.Delete when inMessages:
                    OnDeleteMessage(this, click);
                    return true;
                case Key.F2 when inItems:
                case Key.Enter when inItems:
                    EditItemValue();
                    return true;
                case Key.Insert when inItems:
                    OnAddItem(this, click);
                    return true;
                case Key.Delete when inItems:
                    if (DeleteItemButton.IsEnabled) OnDeleteItem(this, click);
                    return true;
            }

            return false;
        }

        private HelpWindow? _help;

        private void OnHelp(object sender, RoutedEventArgs e) => ShowHelp();

        /// <summary>도움말을 연다. 이미 떠 있으면 앞으로 가져온다. 지금 탭에 맞는 주제를 보인다.</summary>
        public HelpWindow ShowHelp()
        {
            if (_help is null)
            {
                _help = new HelpWindow(SimulatorProduct.Name, HelpText.Load(typeof(SecsWindow).Assembly)) { Owner = this };
                _help.Closed += (s, e) => _help = null;
                _help.Show();
            }

            _help.ShowTopic(HelpTopicOfTab());
            _help.Activate();
            return _help;
        }

        private string HelpTopicOfTab() =>
            ReferenceEquals(Tabs.SelectedItem, ViewerTab) ? "로그로 SMD 만들기" : ReferenceEquals(Tabs.SelectedItem, ScenarioTab) ? "시나리오 만들기" : "처음 쓰기";

        /// <summary>단축키로 보낸다. 보낼 수 없으면 까닭을 상태 줄에 보인다(단추 옆 글과 같은 말).</summary>
        private void SendByKey()
        {
            if (_message is null) return;
            if (!SendButton.IsEnabled)
            {
                StatusText.Text = SendHintText.Text;
                return;
            }

            CommitFocusedEdit();
            OnSend(this, new RoutedEventArgs());
        }

        private static void FocusAndSelect(TextBox box)
        {
            box.Focus();
            box.SelectAll();
        }

        internal static bool IsWithin(DependencyObject? element, DependencyObject parent)
        {
            for (var at = element; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
                if (ReferenceEquals(at, parent)) return true;
            return false;
        }

        // ───── 오른쪽 단추 메뉴 ─────

        private void OnGridRightButtonDown(object sender, MouseButtonEventArgs e) => SelectRowUnderMouse(sender, e);

        /// <summary>고르지 않은 줄에서 메뉴를 열면 그 줄을 고른다. 고른 줄들 안에서 열면 그대로 둔다(여러 줄에 쓰려고).</summary>
        internal static void SelectRowUnderMouse(object sender, MouseButtonEventArgs e)
        {
            if (sender is DataGrid grid && e.OriginalSource is DependencyObject source
                && ItemsControl.ContainerFromElement(grid, source) is DataGridRow row && !row.IsSelected)
                grid.SelectedItem = row.Item;
        }

        private void OnMessageMenuOpened(object sender, RoutedEventArgs e)
        {
            var count = SelectedMessages().Count;
            SendMessageMenuItem.IsEnabled = _message is not null && SendButton.IsEnabled;
            CopyMessageMenuItem.IsEnabled = count > 0;
            CopyMessageMenuItem.Header = count > 1 ? "복사(" + Text(count) + "개)" : "복사";
            DeleteMessageMenuItem.IsEnabled = count > 0;
            DeleteMessageMenuItem.Header = count > 1 ? "삭제(" + Text(count) + "개)" : "삭제";
        }

        private void OnItemMenuOpened(object sender, RoutedEventArgs e)
        {
            EditItemValueMenuItem.IsEnabled = _item is not null && !_item.IsList;
            EditItemNameMenuItem.IsEnabled = _item is not null;
            EditItemFormatMenuItem.IsEnabled = _item is not null;
            AddItemMenuItem.IsEnabled = _message is not null;
            DuplicateItemMenuItem.IsEnabled = DuplicateItemButton.IsEnabled;
            MoveItemUpMenuItem.IsEnabled = MoveItemUpButton.IsEnabled;
            MoveItemDownMenuItem.IsEnabled = MoveItemDownButton.IsEnabled;
            DeleteItemMenuItem.IsEnabled = DeleteItemButton.IsEnabled;
        }

        private void OnItemDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(ItemGrid, source) is DataGridRow) EditItemValue();
        }

        private void OnEditItemValue(object sender, RoutedEventArgs e) => EditItemValue();

        private void OnEditItemName(object sender, RoutedEventArgs e)
        {
            if (_item is not null) FocusAndSelect(ItemNameBox);
        }

        private void OnEditItemFormat(object sender, RoutedEventArgs e)
        {
            if (_item is null) return;
            ItemFormatBox.Focus();
            ItemFormatBox.IsDropDownOpen = true;
        }

        /// <summary>고른 항목의 값 칸으로 간다. 리스트는 값이 없어 이름 칸으로 간다.</summary>
        private void EditItemValue()
        {
            if (_item is null) return;
            FocusAndSelect(_item.IsList ? ItemNameBox : ItemValueBox);
        }
    }
}
