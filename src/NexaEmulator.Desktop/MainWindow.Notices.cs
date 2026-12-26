using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Runtime;
using NexaOps.Common;
using NexaOps.Common.Wpf;

namespace NexaEmulator.Desktop
{
    /// <summary>메인 창: 알림·기록·화면 갱신.</summary>
    public partial class MainWindow
    {
        /// <summary>상태 줄에 보이고 알림 목록에 남긴다(정보).</summary>
        private void SetStatus(string text) => Notify(NoticeLevel.Info, text);

        /// <summary>
        /// 알린다(메시지 상자 대신). 상태 줄에 보이고 알림 목록에 남는다. 성공·경고·오류는 창 위 알림 막대에도 띄운다.
        /// 경고·오류는 알림 목록을 열어 볼 때까지 상태 줄의 알림 배지에 센다.
        /// </summary>
        private void Notify(NoticeLevel level, string title, string? detail = null)
        {
            var notice = _notices.Add(level, title, detail);
            StatusText.Text = notice.Time.ToString("HH:mm:ss ", CultureInfo.InvariantCulture) + title;
            StatusText.SetResourceReference(TextBlock.ForegroundProperty,
                level == NoticeLevel.Error ? "Nx.Danger" : level == NoticeLevel.Warning ? "Nx.Warning" : "Nx.TextMuted");
            if (notice.ShowsBar) NoticeBar.Show(DesignTheme.ToneOf(level), title, notice.Detail);
            if (NoticePopup.IsOpen) ShowNoticeList();
        }

        private void UpdateNoticeBadge()
        {
            var text = _notices.BadgeText();
            NoticeBadge.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            NoticeBadgeText.Text = text;
            NoticeBadge.SetResourceReference(Border.BackgroundProperty, _notices.UnreadErrors > 0 ? "Nx.Danger" : "Nx.Warning");
            AutomationProperties.SetName(NoticeButton, text.Length == 0 ? "알림 목록" : "알림 목록, 안 본 " + text);
        }

        private void OnNoticeButton(object sender, RoutedEventArgs e)
        {
            // 열린 목록 밖(이 단추)을 누르면 목록이 먼저 닫힌다. 그 누름으로 다시 열지 않는다.
            if ((DateTime.UtcNow - _noticeClosedAt).TotalMilliseconds < 300) return;
            OpenNotices();
        }

        private void OpenNotices()
        {
            ShowNoticeList();
            NoticePopup.IsOpen = true;
            _notices.MarkAllRead();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (NoticeList.Items.Count > 0 && NoticeList.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem first) first.Focus();
                else ClearNoticesButton.Focus();
            }), DispatcherPriority.Input);
        }

        private void ShowNoticeList()
        {
            var count = _notices.Items.Count;
            NoticeList.ItemsSource = _notices.Items.Select(n => new NoticeRow(n)).ToList();
            var problems = _notices.Problems;
            NoticeCountText.Text = count == 0 ? string.Empty : count + "개" + (problems > 0 ? " · 경고·오류 " + problems + "개" : string.Empty);
            NoNoticeText.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            NoticeList.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnClearNotices(object sender, RoutedEventArgs e)
        {
            _notices.Clear();
            ShowNoticeList();
            NoticeBar.Close();
            ClearNoticesButton.Focus();
        }

        private void OnNoticePopupKey(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            NoticePopup.IsOpen = false;
            NoticeButton.Focus();
            e.Handled = true;
        }

        private void OnNoticePopupClosed(object? sender, EventArgs e)
        {
            _noticeClosedAt = DateTime.UtcNow;
            // 목록을 연 동안 온 경고·오류도 본 것으로 한다.
            _notices.MarkAllRead();
        }

        /// <summary>에뮬레이터가 삼킨 예외(처리기 오류 등)를 통신 기록에 알림으로 남긴다.</summary>
        private void OnEmulatorLog(object? sender, AppLogEventArgs e)
        {
            Post(() =>
            {
                InsertComm(CommRow.ForNotice("에뮬레이터", "오류 — " + e.Source + ": " + e.Message));
                Notify(NoticeLevel.Error, "에뮬레이터 오류: " + e.Source, e.Message + Environment.NewLine + "통신 기록과 기록 파일에도 저장됨");
            });
        }

        /// <summary>
        /// 다른 스레드(통신·워크플로우)에서 온 화면 갱신을 모아 한 번의 디스패처 작업으로 처리한다.
        /// 이벤트마다 디스패처에 올리면 간격 트리거나 클라이언트 쓰기가 몰릴 때 대기열이 쌓여 화면이 멈춘다.
        /// 몰리는 동안에는 입력·그리기가 먼저 돌고(Background 우선순위) 그동안 온 것을 한 번에 처리한다. 창을 닫은 뒤 온 것은 버린다.
        /// </summary>
        private void Post(Action update)
        {
            _posted.Enqueue(update);
            ScheduleFlush();
        }

        private void ScheduleFlush()
        {
            if (Interlocked.Exchange(ref _flushScheduled, 1) == 0) Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(FlushPosted));
        }

        private void FlushPosted()
        {
            Interlocked.Exchange(ref _flushScheduled, 0);
            var budget = MaxPostedPerFlush;
            try
            {
                while (budget-- > 0 && _posted.TryDequeue(out var update))
                {
                    if (!_closed) update();
                }
            }
            finally
            {
                // 다 못 했거나(한 번에 너무 많다) 갱신 하나가 예외를 냈으면 남은 것은 다음 차례에 한다.
                if (!_posted.IsEmpty) ScheduleFlush();
            }
        }
    }
}
