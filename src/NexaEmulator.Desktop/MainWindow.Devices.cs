using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shapes;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Runtime;

namespace NexaEmulator.Desktop
{
    /// <summary>메인 창: 장치·통신 이상.</summary>
    public partial class MainWindow
    {
        // ───────────────────────── 장치 ─────────────────────────

        private void OnDeviceSelected(object sender, SelectionChangedEventArgs e)
        {
            var row = DeviceList.SelectedItem as DeviceRow;
            if (row?.Runtime == _device) return;
            CommitPendingEdits();
            if (!ConfirmDiscard())
            {
                _loading = true;
                DeviceList.SelectedItem = _devices.FirstOrDefault(d => d.Runtime == _device);
                _loading = false;
                return;
            }

            _dirty = false;
            _device = row?.Runtime;
            ShowEditor(null, null);
            ShowWorkflows();
            ShowTags();
            ShowFaults();
            UpdateCommSummary();
            UpdateStatusBar();
        }

        // ───────────────────────── 통신 이상 ─────────────────────────

        /// <summary>고른 장치에 지금 넣고 있는 통신 이상을 입력 칸에 보인다.</summary>
        private void ShowFaults()
        {
            var device = _device?.Device;
            FaultCard.IsEnabled = device != null;
            FaultToggleButton.IsEnabled = device != null;
            var faults = device?.Faults ?? new CommFaults();
            FaultScopeBox.SelectedIndex = (int)faults.Scope;
            FaultTagBox.Text = faults.Tag ?? string.Empty;
            FaultDelayBox.Text = faults.DelayMs.ToString(CultureInfo.InvariantCulture);
            FaultResponseBox.SelectedIndex = (int)faults.Response;
            FaultEndCodeBox.Text = faults.EndCode.ToString("X4", CultureInfo.InvariantCulture);
            FaultCountBox.Text = faults.Count.ToString(CultureInfo.InvariantCulture);
            FaultDisconnectBox.Text = faults.DisconnectEverySeconds.ToString(CultureInfo.InvariantCulture);
            FaultCommandsBox.Text = faults.Commands ?? string.Empty;
            FaultProbabilityBox.Text = faults.Probability.ToString(CultureInfo.InvariantCulture);
            FaultStartBox.Text = faults.StartAfterSeconds.ToString(CultureInfo.InvariantCulture);
            FaultDurationBox.Text = faults.DurationSeconds.ToString(CultureInfo.InvariantCulture);
            ShowFaultState(faults, null);
        }

        private void ShowFaultState(CommFaults faults, string? error)
        {
            // 접어 둬도 켜져 있는 것이 보이게 도구 줄 단추에 적는다.
            FaultToggleText.Text = faults.IsActive ? "통신 이상 켜짐" : "통신 이상";
            AutomationProperties.SetName(FaultToggleButton, FaultToggleText.Text);
            if (faults.IsActive) FaultToggleIcon.SetResourceReference(TextBlock.ForegroundProperty, "Nx.Warning");
            else FaultToggleIcon.ClearValue(TextBlock.ForegroundProperty);
            if (faults.IsActive) FaultCard.Visibility = Visibility.Visible;
            FaultStateText.SetResourceReference(TextBlock.ForegroundProperty, error is null ? "Nx.TextMuted" : "Nx.Danger");
            FaultStateText.Text = error != null ? "! " + error : faults.IsActive ? "지금: " + faults.Describe() : "지금 넣는 이상이 없다.";
        }

        private void OnApplyFaults(object sender, RoutedEventArgs e)
        {
            var runtime = _device;
            var device = runtime?.Device;
            if (runtime is null || device is null) return;
            try
            {
                var faults = new CommFaults
                {
                    Scope = (FaultScope)Math.Max(0, FaultScopeBox.SelectedIndex),
                    Tag = FaultTagBox.Text,
                    DelayMs = ParseFaultNumber(FaultDelayBox.Text, "지연"),
                    Response = (FaultResponse)Math.Max(0, FaultResponseBox.SelectedIndex),
                    Count = ParseFaultNumber(FaultCountBox.Text, "횟수"),
                    DisconnectEverySeconds = ParseFaultNumber(FaultDisconnectBox.Text, "끊기"),
                    Commands = string.IsNullOrWhiteSpace(FaultCommandsBox.Text) ? null : FaultCommandsBox.Text.Trim(),
                    Probability = FaultProbabilityBox.Text.Trim().Length == 0 ? 100 : ParseFaultNumber(FaultProbabilityBox.Text, "확률"),
                    StartAfterSeconds = ParseFaultNumber(FaultStartBox.Text, "시작"),
                    DurationSeconds = ParseFaultNumber(FaultDurationBox.Text, "동안"),
                };
                if (faults.Response == FaultResponse.ErrorEndCode)
                {
                    if (!CommFaults.TryParseEndCode(FaultEndCodeBox.Text, out var code)) throw new FormatException("오류 코드는 C059 같은 16진수다.");
                    faults.EndCode = code;
                }

                device.SetFaults(faults);
                var applied = device.Faults;
                ShowFaultState(applied, null);
                AddNotice(runtime, applied.IsActive ? "통신 이상을 켰다: " + applied.Describe() : "통신 이상을 모두 껐다.");
                SetStatus(runtime.Name + " 통신 이상: " + applied.Describe());
            }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is KeyNotFoundException)
            {
                // 메시지 상자 대신 카드에 바로 보인다(입력을 고치면서 볼 수 있게).
                ShowFaultState(device.Faults, ex.Message);
            }
        }

        private static int ParseFaultNumber(string text, string what)
        {
            var trimmed = text.Trim();
            if (trimmed.Length == 0) return 0;
            if (!int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                throw new FormatException(what + "는 정수로 적는다: '" + text + "'");
            return value;
        }

        private void OnToggleFaultPanel(object sender, RoutedEventArgs e) =>
            FaultCard.Visibility = FaultCard.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

        private void OnClearFaults(object sender, RoutedEventArgs e)
        {
            var runtime = _device;
            var device = runtime?.Device;
            if (runtime is null || device is null) return;
            var wasActive = device.Faults.IsActive;
            device.SetFaults(new CommFaults());
            ShowFaults();
            if (wasActive) AddNotice(runtime, "통신 이상을 모두 껐다.");
            SetStatus(runtime.Name + " 통신 이상을 모두 껐다.");
        }

        private void OnDisconnectClients(object sender, RoutedEventArgs e)
        {
            var device = _device?.Device;
            if (device is null) return;
            var count = device.ConnectedClientCount;
            device.DisconnectClients();
            SetStatus(device.Name + " 클라이언트 연결 " + count + "개를 끊었다(새 접속은 받는다).");
        }

        private void OnSuspendResume(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is DeviceRow row) || !(row.Runtime.Device is PlcDevice device)) return;
            if (device.IsListening) device.Suspend();
            else device.Resume();
            row.Refresh();
            UpdateStatusBar();
            AddNotice(row.Runtime, device.IsListening ? "다시 받기 시작" : "연결을 끊고 새 접속을 막음");
        }

        private void RefreshLive()
        {
            foreach (var row in _devices) row.Refresh();
            if (!_tagEditing && Tabs.SelectedIndex == TagTab) RefreshTagValues();
            if (Tabs.SelectedIndex == CommTab) UpdateCommSummary();
            UpdateStatusBar();
        }

        private void UpdateStatusBar()
        {
            var runtime = _device;
            var device = runtime?.Device;
            string dotKey;
            if (runtime is null)
            {
                dotKey = "Nx.TextSubtle";
                DeviceSummaryText.Text = _host is null ? "장치 없음" : "장치를 고른다";
            }
            else if (device is null)
            {
                dotKey = "Nx.Danger";
                DeviceSummaryText.Text = runtime.Name + " 시작하지 못했다";
            }
            else
            {
                dotKey = device.IsListening ? "Nx.Success" : "Nx.Warning";
                var endpoint = device.LocalEndPoint;
                var running = runtime.Engine?.Workflows.Count(w => w.IsRunning) ?? 0;
                UpdateWorkflowPauseButton();
                DeviceSummaryText.Text = runtime.Name + (device.IsListening ? " 받는 중" : " 끊음") +
                                         (endpoint is null ? string.Empty : " (" + endpoint.Address + ":" + endpoint.Port + ")") +
                                         " · 클라이언트 연결 " + device.ConnectedClientCount + " · 실행 중 워크플로우 " + running;
            }

            StatusDot.SetResourceReference(Shape.FillProperty, dotKey);
            LastEventText.Text = _lastEvent is DateTimeOffset at ? "마지막 이벤트 " + at.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) : string.Empty;
        }

        private void OnTabChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.OriginalSource != Tabs || WorkflowSidePanel is null) return;
            var comm = Tabs.SelectedIndex == CommTab;
            WorkflowSidePanel.Visibility = comm ? Visibility.Collapsed : Visibility.Visible;
            CommSidePanel.Visibility = comm ? Visibility.Visible : Visibility.Collapsed;
            if (Tabs.SelectedIndex == TagTab) RefreshTagValues();
            if (comm) UpdateCommSummary();
        }
    }
}
