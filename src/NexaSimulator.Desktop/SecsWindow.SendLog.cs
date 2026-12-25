using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using NexaGEM.Abstractions;
using NexaGEM.Abstractions.Exceptions;
using NexaSimulator.Secs;

namespace NexaSimulator.Desktop
{
    /// <summary>SECS 창: 로그로 보내기 창을 띄우고, 그 창이 고른 메시지를 지금 연결로 보낸다.</summary>
    public partial class SecsWindow : ISendLogHost
    {
        private SendLogWindow? _sendLog;

        SmdFile ISendLogHost.Smd => _smd;

        EquipmentRole ISendLogHost.Role => _session?.Settings.Role ?? SelectedRole();

        private void OnSendLog(object sender, RoutedEventArgs e) => ShowSendLog(fromViewer: false);

        private void OnSendViewerLog(object sender, RoutedEventArgs e) => ShowSendLog(fromViewer: true);

        /// <summary>창을 띄운다. 이미 떠 있으면 앞으로 가져온다. 메인 창을 막지 않아서 보내면서 주고받은 메시지를 볼 수 있다.</summary>
        private void ShowSendLog(bool fromViewer)
        {
            CommitFocusedEdit();
            var window = CreateSendLog(fromViewer);
            window.Show();
            window.Activate();
        }

        /// <summary>로그로 보내기 창. 하나만 둔다. <paramref name="fromViewer"/>면 로그 뷰어가 읽은 메시지를 채운다. 띄우는 것은 부르는 쪽이 한다.</summary>
        public SendLogWindow CreateSendLog(bool fromViewer)
        {
            var window = _sendLog;
            if (window is null)
            {
                window = _sendLog = new SendLogWindow(this, _formats, ViewerWriter());
                if (IsVisible) window.Owner = this;
                window.Closed += (s, e) => _sendLog = null;
            }

            if (fromViewer && _viewerTitle is not null && !window.IsSending)
                window.Input.LoadEntries(_viewerEntries, _viewerTitle, _viewerText, FormatBox.SelectedItem as LogFormat, ViewerWriter());
            return window;
        }

        async Task<SendOutcome> ISendLogHost.SendAsync(LogEntry entry, string? name)
        {
            var session = _session;
            if (session is null || !_connected) return new SendOutcome("보내지 못함", "danger", "연결되어 있지 않음");
            var clock = Stopwatch.StartNew();
            try
            {
                var reply = await session.SendAsync(entry.Stream, entry.Function, entry.Wait, entry.Body?.Item, name);
                if (reply is null) return new SendOutcome("보냄", "success");
                var took = " · " + clock.ElapsedMilliseconds + "ms";
                return reply.Function == 0
                    ? new SendOutcome("S" + reply.Stream + "F0 받음" + took, "warning", "상대가 중단(F0)으로 답함")
                    : new SendOutcome("S" + reply.Stream + "F" + reply.Function + " 받음" + took, "success");
            }
            catch (InvalidOperationException ex)
            {
                return new SendOutcome("보내지 못함", "danger", ex.Message);
            }
            catch (OperationCanceledException)
            {
                return new SendOutcome("중지", "muted", "연결 중지. 요청은 이미 나갔을 수 있음");
            }
            catch (SecsTimeoutException ex) when (SecsSession.IsNoReply(ex))
            {
                // 요청은 이미 나갔다. 보내지 못했다고 하면 같은 것을 다시 보내게 된다.
                return new SendOutcome("답 없음", "warning", "요청은 보냄. T3 " + session.Settings.T3 + "초 안에 답 없음");
            }
            catch (Exception ex) when (ex is SecsException || ex is System.IO.IOException || ex is ObjectDisposedException)
            {
                return new SendOutcome("보내지 못함", "danger", SecsSession.Explain(ex));
            }
        }
    }
}
