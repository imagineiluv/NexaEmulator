using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using NexaEmulator.Presentation;
using NexaEmulator.Runtime;
using NexaEmulator.Testing;

namespace NexaEmulator.Desktop
{
    /// <summary>
    /// 기대 시험을 화면에서 돌린다(콘솔 <c>--expect F --free-ports</c>와 같다). 빈 포트에 장치를 따로 띄우므로
    /// 화면의 장치, 붙은 클라이언트, 값은 그대로다. 결과는 알림(막대와 알림 목록)에 남긴다.
    /// </summary>
    public partial class MainWindow
    {
        private CancellationTokenSource? _expectCancel;
        private Task? _expectRun;

        private void OnExpectMenu(object sender, RoutedEventArgs e)
        {
            if (_expectRun != null) return;
            if (_settingsPath is null)
            {
                Notify(NoticeLevel.Warning, "기대 시험: 설정을 먼저 연다(기대 파일은 설정 파일과 같은 폴더의 이름.expect.yaml).");
                return;
            }

            var settings = _settingsPath;
            var menu = ExpectButton.ContextMenu;
            menu.Items.Clear();
            var files = WindowExpectations.FilesNear(settings);
            if (files.Count > 1)
                menu.Items.Add(ExpectItem("모두 돌리기(" + files.Count + "개, 이름 순)", WindowExpectations.AllNear(settings), "파일마다 장치를 새로 띄워 하나씩 돌린다"));
            foreach (var file in files) menu.Items.Add(ExpectItem(Path.GetFileName(file), file, file));
            if (files.Count == 0)
                menu.Items.Add(new MenuItem { Header = "설정 폴더에 기대 파일(*.expect.yaml)이 없다", IsEnabled = false });
            menu.Items.Add(new Separator());
            var pick = new MenuItem { Header = "다른 기대 파일 고르기…" };
            pick.Click += (s, a) => PickExpectFile(settings);
            menu.Items.Add(pick);
            menu.PlacementTarget = ExpectButton;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private MenuItem ExpectItem(string header, string path, string tip)
        {
            var item = new MenuItem { Header = header, ToolTip = tip };
            item.Click += (s, a) => StartExpectations(path);
            return item;
        }

        private void PickExpectFile(string settings)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "기대 파일 (*.expect.yaml;*.yaml)|*.expect.yaml;*.yaml|모든 파일 (*.*)|*.*",
                Title = "기대 파일 고르기",
                InitialDirectory = Path.GetDirectoryName(settings),
            };
            if (dialog.ShowDialog(this) == true) StartExpectations(dialog.FileName);
        }

        private void StartExpectations(string path)
        {
            var settings = _settingsPath;
            if (settings is null || _expectRun != null) return;
            _expectRun = RunExpectationsAsync(settings, path);
        }

        private async Task RunExpectationsAsync(string settings, string path)
        {
            var name = Path.GetFileName(path);
            using var cancel = new CancellationTokenSource();
            _expectCancel = cancel;
            ExpectButton.IsEnabled = false;
            ExpectButtonText.Text = "기대 시험 중…";
            Notify(NoticeLevel.Info, "기대 시험을 돌리는 중: " + name + " (빈 포트에 따로 띄운다. 화면의 장치는 그대로)");
            try
            {
                var result = await Task.Run(() => WindowExpectations.RunAsync(settings, path, cancel.Token));
                if (cancel.IsCancellationRequested) return;
                Notify(result.Passed ? NoticeLevel.Success : result.Code == HeadlessExitCode.ExpectationFailed ? NoticeLevel.Error : NoticeLevel.Warning,
                    "기대 시험(" + name + "): " + result.Summary, result.Detail);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                Notify(NoticeLevel.Error, "기대 시험(" + name + ")을 돌리지 못했다: " + ex.Message);
            }
            catch (OperationCanceledException)
            {
                // 창을 닫는 중이다.
            }
            finally
            {
                _expectCancel = null;
                _expectRun = null;
                ExpectButton.IsEnabled = true;
                ExpectButtonText.Text = "기대 시험";
            }
        }

        /// <summary>창을 닫을 때: 돌고 있는 기대 시험을 멈추고 따로 띄운 장치가 닫힐 때까지 기다린다.</summary>
        private async Task StopExpectationsAsync()
        {
            var run = _expectRun;
            if (run is null) return;
            _expectCancel?.Cancel();
            try
            {
                await run;
            }
            catch (Exception ex)
            {
                EmulatorLog.HandlerFailed("끝낼 때 기대 시험 멈추기", ex);
            }
        }
    }
}
