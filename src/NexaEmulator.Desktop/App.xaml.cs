using System.Reflection;
using System.Windows;
using System.Windows.Threading;

// 파일 속성의 "파일 설명". 작업 관리자, 작업 표시줄 메뉴, 방화벽 물음이 이 이름을 보인다.
[assembly: AssemblyTitle("NexaEmulator")]

namespace NexaEmulator.Desktop
{
    public partial class App : Application
    {
        /// <summary><c>--secs</c>를 주면 SECS 시뮬레이터 창만, 아니면 메인 창을 띄운다.</summary>
        private void OnStartup(object sender, StartupEventArgs e)
        {
            if (SecsStandalone.IsRequested(e.Args))
            {
                ThemeManager.LoadSaved();
                SecsStandalone.Open(e.Args, LayoutStore.DefaultFile).Show();
                return;
            }

            new MainWindow().Show();
        }

        /// <summary>화면 처리 중 예외로 프로그램이 꺼지지 않게 알리고 계속한다(장치는 계속 돈다).</summary>
        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show(MainWindow, e.Exception.ToString(), "처리하지 못한 오류", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }
    }
}
