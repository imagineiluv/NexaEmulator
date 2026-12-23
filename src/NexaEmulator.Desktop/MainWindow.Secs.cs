using System.Windows;

namespace NexaEmulator.Desktop
{
    /// <summary>메인 창: SECS 시뮬레이터 창 열기.</summary>
    public partial class MainWindow
    {
        private SecsWindow? _secsWindow;

        /// <summary>
        /// SECS 시뮬레이터 창을 연다. 이미 열려 있으면 앞으로 가져온다. 소유자를 두지 않아서 메인 창 위에 늘 떠 있지 않고,
        /// 두 창을 나란히 놓고 쓸 수 있다. 메인 창을 닫으면 같이 닫는다.
        /// </summary>
        private void OnOpenSecs(object sender, RoutedEventArgs e)
        {
            if (_secsWindow is not null)
            {
                if (_secsWindow.WindowState == WindowState.Minimized) _secsWindow.WindowState = WindowState.Normal;
                _secsWindow.Activate();
                return;
            }

            // 기록은 지금 띄운 설정의 기록 폴더와 보관 날수를 따른다. 띄운 설정이 없으면 기본 폴더다.
            var window = new SecsWindow(_layout, _logFiles?.Folder, null, _logFiles?.KeepDays);
            window.Closed += (s, a) => _secsWindow = null;
            _secsWindow = window;
            window.Show();
        }

        /// <summary>메인 창을 닫기 전에 SECS 창을 닫는다. 저장 안 한 SMD를 두고 그만두면 거짓.</summary>
        private bool CloseSecsWindow()
        {
            var window = _secsWindow;
            if (window is null) return true;
            if (!window.ConfirmClose()) return false;
            window.Close();
            return true;
        }
    }
}
