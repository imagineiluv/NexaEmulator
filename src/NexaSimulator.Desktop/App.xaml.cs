using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using NexaOps.Common.Wpf;

// 파일 속성의 "파일 설명". 작업 관리자, 작업 표시줄 메뉴, 방화벽 물음이 이 이름을 보인다.
[assembly: AssemblyTitle("NexaSimulator")]
[assembly: AssemblyDescription("SECS 시뮬레이터: SMD 편집, HSMS 송수신, 로그 뷰어")]
[assembly: AssemblyProduct("NexaSimulator")]

namespace NexaSimulator.Desktop
{
    public partial class App : Application
    {
        private void OnStartup(object sender, StartupEventArgs e)
        {
            StartupOptions options;
            try
            {
                options = StartupOptions.Parse(e.Args);
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(ex.Message + "\n\n" + StartupOptions.Usage, SimulatorProduct.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown(1);
                return;
            }

            ThemeManager.Product = SimulatorProduct.Name;
            KeepLegacyTheme();
            ThemeManager.LoadSaved();
            SimulatorStartup.Open(options, options.LayoutFile, LayoutStore.FileFor(LegacyProduct)).Show();
        }

        /// <summary>SECS 창이 PLC 에뮬레이터 안에 있던 때(0.4.x)의 제품 이름. 그때의 테마와 창 배치를 한 번 가져온다.</summary>
        private const string LegacyProduct = "NexaEmulator";

        /// <summary>이 제품의 테마 파일이 아직 없으면 0.4.x에서 고른 테마(밝게·어둡게)를 그대로 쓴다.</summary>
        private static void KeepLegacyTheme()
        {
            try
            {
                var own = ThemeManager.FileFor(SimulatorProduct.Name);
                var legacy = ThemeManager.FileFor(LegacyProduct);
                if (File.Exists(own) || !File.Exists(legacy)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(own)!);
                File.Copy(legacy, own);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // 가져오지 못하면 밝은 화면으로 연다.
            }
        }

        /// <summary>화면 처리 중 예외로 프로그램이 꺼지지 않게 알리고 계속한다(연결은 계속 돈다).</summary>
        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show(MainWindow, e.Exception.ToString(), "처리하지 못한 오류", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }
    }
}
