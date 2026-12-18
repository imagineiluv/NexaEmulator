using System.Windows;
using System.Windows.Threading;

namespace NexaLogic.Emulator.Desktop
{
    public partial class App : Application
    {
        /// <summary>화면 처리 중 예외로 프로그램이 꺼지지 않게 알리고 계속한다(장치는 계속 돈다).</summary>
        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show(MainWindow, e.Exception.ToString(), "처리하지 못한 오류", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }
    }
}
