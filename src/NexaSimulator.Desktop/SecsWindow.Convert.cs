using System.Collections.Generic;
using System.Linq;
using System.Windows;
using NexaOps.Common;
using NexaSimulator.Secs;

namespace NexaSimulator.Desktop
{
    /// <summary>SECS 창: 메시지 변환 창을 띄우고, 고른 메시지를 SMD에 넣는다.</summary>
    public partial class SecsWindow
    {
        private ConvertWindow? _convert;

        /// <summary>물음 상자를 띄울 창. 변환 창이 떠 있으면 그 위에 띄운다.</summary>
        private Window DialogOwner => _convert is not null && _convert.IsVisible ? (Window)_convert : this;

        private void OnConvert(object sender, RoutedEventArgs e)
        {
            CommitFocusedEdit();
            CreateConvert(fromViewer: false).ShowDialog();
        }

        private void OnMakeSmd(object sender, RoutedEventArgs e) => CreateConvert(fromViewer: true).ShowDialog();

        /// <summary>변환 창을 만든다. <paramref name="fromViewer"/>면 로그 뷰어가 읽은 메시지를 채운다. 띄우는 것은 부르는 쪽이 한다.</summary>
        public ConvertWindow CreateConvert(bool fromViewer)
        {
            var window = new ConvertWindow(_formats, _smd, ViewerWriter()) { Accept = TakeConverted };
            if (IsVisible) window.Owner = this;
            if (fromViewer && _viewerTitle is not null) window.Input.LoadEntries(_viewerEntries, _viewerTitle, _viewerText, FormatBox.SelectedItem as LogFormat);
            window.Closed += (s, e) => _convert = null;
            return _convert = window;
        }

        private bool TakeConverted(IReadOnlyList<SmdMessage> messages, bool asNewFile)
        {
            if (asNewFile)
            {
                if (!ConfirmDiscardSmd()) return false;
                var file = SmdFile.Create();
                foreach (var message in messages) file.AddCopy(message, file.UniqueName(message.Name));
                ShowSmd(file, null, dirty: true);
                Notify(NoticeLevel.Success, "메시지 " + messages.Count + "개로 새 SMD 생성됨. 이름과 값 확인 후 저장 필요.");
            }
            else
            {
                var added = messages.Select(m => _smd.AddCopy(m, _smd.UniqueName(m.Name))).ToList();
                AfterMessageAdded(added[0], "메시지 " + added.Count + "개 추가됨. 이름과 값 확인 후 저장 필요.");
                // 무엇이 들어갔는지 보이게 모두 고른다. 편집 칸은 첫 메시지를 보인다.
                foreach (var message in added.Skip(1).Where(m => MessageGrid.Items.Contains(m))) MessageGrid.SelectedItems.Add(message);
            }

            Tabs.SelectedItem = SimulatorTab;
            return true;
        }
    }
}
