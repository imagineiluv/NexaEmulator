using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaOps.Common;
using NexaOps.Common.Wpf;

namespace NexaEmulator.Desktop
{
    /// <summary>메인 창: 단축키, 장치 카드와 기록 표의 오른쪽 단추 메뉴.</summary>
    public partial class MainWindow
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
            var click = new RoutedEventArgs();
            switch (EmulatorShortcuts.Of(key, modifiers, Tabs.SelectedIndex, _editing != null, FocusOf(focus)))
            {
                case EmulatorCommand.Help:
                    ShowHelp();
                    return true;
                case EmulatorCommand.OpenSettings:
                    OnOpenSettings(this, click);
                    return true;
                case EmulatorCommand.NewWorkflow:
                    OnNewWorkflow(this, click);
                    return true;
                case EmulatorCommand.Save:
                    SaveEditing();
                    return true;
                case EmulatorCommand.Find:
                    var box = Tabs.SelectedIndex == TagTab ? TagSearchBox : Tabs.SelectedIndex == CommTab ? CommSearchBox : WorkflowSearchBox;
                    box.Focus();
                    box.SelectAll();
                    return true;
                case EmulatorCommand.Run:
                    if (RunButton.IsEnabled) OnRunWorkflow(this, click);
                    return true;
                case EmulatorCommand.ShowTab:
                    Tabs.SelectedIndex = EmulatorShortcuts.TabOf(key);
                    return true;
                case EmulatorCommand.CopyRow:
                    CopyRow(Tabs.SelectedIndex == TagTab ? WatchGrid : Tabs.SelectedIndex == CommTab ? CommGrid : RunGrid);
                    return true;
                case EmulatorCommand.Undo:
                    UndoRedo(redo: false);
                    return true;
                case EmulatorCommand.Redo:
                    UndoRedo(redo: true);
                    return true;
                case EmulatorCommand.CopyNode when _shownNode != null:
                    CopyNode();
                    return true;
                case EmulatorCommand.PasteNode when s_copiedNode != null:
                    PasteNode();
                    return true;
                case EmulatorCommand.DuplicateNode when _shownNode != null:
                    DuplicateNode();
                    return true;
                default:
                    return false;
            }
        }

        private HelpWindow? _help;

        private void OnHelp(object sender, RoutedEventArgs e) => ShowHelp();

        /// <summary>도움말을 연다. 이미 떠 있으면 앞으로 가져온다. 지금 탭에 맞는 주제를 보인다.</summary>
        public HelpWindow ShowHelp()
        {
            if (_help is null)
            {
                _help = new HelpWindow(EmulatorProduct.Name, HelpText.Load(typeof(MainWindow).Assembly)) { Owner = this };
                _help.Closed += (s, e) => _help = null;
                _help.Show();
            }

            _help.ShowTopic(HelpTopicOfTab());
            _help.Activate();
            return _help;
        }

        private string HelpTopicOfTab() => Tabs.SelectedIndex switch
        {
            TagTab => "값 보고 바꾸기",
            CommTab => "통신 살펴보기",
            _ => _host is null || _editing is null ? "처음 쓰기" : "워크플로우 만들기",
        };

        private KeyFocus FocusOf(DependencyObject? focus)
        {
            if (focus is TextBoxBase || (focus is ComboBox combo && combo.IsEditable)) return KeyFocus.Text;
            for (var at = focus; at != null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
                if (ReferenceEquals(at, RunGrid) || ReferenceEquals(at, CommGrid) || ReferenceEquals(at, WatchGrid)) return KeyFocus.LogGrid;
            return KeyFocus.Other;
        }

        // ── 기록 표(진행, 통신, 값 기록)의 메뉴

        /// <summary>누른 줄을 고르고 메뉴를 연다. 줄이 아닌 곳에서는 열지 않는다. 키보드로 열면 고른 줄에 연다.</summary>
        private void OnLogMenuOpening(object sender, ContextMenuEventArgs e)
        {
            var grid = (DataGrid)sender;
            if (e.CursorLeft >= 0 || e.CursorTop >= 0)
            {
                var at = e.OriginalSource as DependencyObject;
                while (at != null && !(at is DataGridRow)) at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
                if (at is DataGridRow row) grid.SelectedItem = row.Item;
                else e.Handled = true;
            }

            if (grid.SelectedItem is null) e.Handled = true;
            if (e.Handled || !ReferenceEquals(grid, CommGrid)) return;
            var comm = CommGrid.SelectedItem as CommRow;
            FindCommAddressItem.IsEnabled = comm?.HasData == true;
            CopyCommDataItem.IsEnabled = comm?.HasData == true;
            ShowCommTagItem.IsEnabled = comm != null && BlockOf(comm) != null;
        }

        private void OnCopyRunRow(object sender, RoutedEventArgs e) => CopyRow(RunGrid);

        private void OnCopyCommRow(object sender, RoutedEventArgs e) => CopyRow(CommGrid);

        private void OnCopyWatchRow(object sender, RoutedEventArgs e) => CopyRow(WatchGrid);

        private void CopyRow(DataGrid grid)
        {
            var text = grid.SelectedItem switch
            {
                RunRow run => run.ToText(),
                CommRow comm => comm.ToText(),
                WatchRow watch => watch.ToText(),
                _ => null,
            };
            if (text != null) CopyText(text, "줄 복사됨.");
        }

        private void CopyText(string text, string done)
        {
            try
            {
                Clipboard.SetText(text);
                SetStatus(done);
            }
            catch (ExternalException ex)
            {
                Notify(NoticeLevel.Error, "복사 실패", ex.Message);
            }
        }

        /// <summary>진행 줄의 워크플로우를 연다. 다른 장치의 것이면 그 장치를 먼저 고른다.</summary>
        private void OnOpenRunWorkflow(object sender, RoutedEventArgs e)
        {
            if (!(RunGrid.SelectedItem is RunRow run) || !SelectDevice(run.Device)) return;
            var row = _workflowRows.FirstOrDefault(r => r.Name == run.Workflow);
            if (row is null)
            {
                Notify(NoticeLevel.Warning, "워크플로우 없음: " + run.Workflow, "지웠거나 이름을 바꾼 워크플로우");
                return;
            }

            if (!WorkflowList.Items.Contains(row)) WorkflowSearchBox.Text = string.Empty; // 찾기에 가려져 있었다.
            WorkflowList.SelectedItem = row;
            if (ReferenceEquals(WorkflowList.SelectedItem, row)) Tabs.SelectedIndex = WorkflowTab;
        }

        private void OnFindCommAddress(object sender, RoutedEventArgs e)
        {
            if (CommGrid.SelectedItem is CommRow row && row.HasData) CommSearchBox.Text = row.Address;
        }

        private void OnCopyCommData(object sender, RoutedEventArgs e)
        {
            if (CommGrid.SelectedItem is CommRow row && row.HasData) CopyText(row.DataText(), "데이터 복사됨.");
        }

        private void OnShowCommTag(object sender, RoutedEventArgs e)
        {
            if (!(CommGrid.SelectedItem is CommRow row) || !(BlockOf(row) is string block) || !SelectDevice(row.DeviceName)) return;
            Tabs.SelectedIndex = TagTab;
            TagSearchBox.Text = block;
        }

        /// <summary>이 줄의 값이 든 첫 블록 이름. MAP에 없는 주소면 null.</summary>
        private string? BlockOf(CommRow row)
        {
            var catalog = _host?.Devices.FirstOrDefault(d => d.Name == row.DeviceName)?.Device?.Catalog;
            if (catalog is null || !row.HasData) return null;
            return WriteDecoder.Decode(catalog, row.DataDevice, row.DataStart, row.Words, row.Bits).FirstOrDefault()?.Block.Name;
        }

        /// <summary>장치를 고른다. 저장 안 한 변경 때문에 그만두면 거짓.</summary>
        private bool SelectDevice(string name)
        {
            if (_device?.Name == name) return true;
            var row = _devices.FirstOrDefault(d => d.Name == name);
            if (row is null) return false;
            DeviceList.SelectedItem = row;
            return _device?.Name == name;
        }

        // ── 장치 카드의 메뉴

        // 오른쪽 단추는 카드를 고르지 않고 메뉴만 연다. 장치를 바꾸면 열어 둔 편집이 닫히기 때문이다.
        private void OnDeviceListRightButtonDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

        private void OnCopyDeviceAddress(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is DeviceRow row && !row.HasError) CopyText(row.Endpoint, row.Name + " 주소 복사됨: " + row.Endpoint);
        }

        private void OnDropDeviceClients(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is DeviceRow row && row.Runtime.Device is PlcDevice device) DropClients(device);
        }

        private void DropClients(PlcDevice device)
        {
            var count = device.ConnectedClientCount;
            device.DisconnectClients();
            SetStatus(device.Name + " 클라이언트 연결 " + count.ToString(CultureInfo.InvariantCulture) + "개 끊음. 새 접속은 허용.");
        }
    }
}
