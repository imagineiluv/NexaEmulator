using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Presentation;
using NexaEmulator.Runtime;
using NexaLogic.Plc.Simulator;

namespace NexaEmulator.Desktop
{
    /// <summary>메인 창: 태그.</summary>
    public partial class MainWindow
    {
        // ───────────────────────── 태그 ─────────────────────────

        private void ShowTags()
        {
            _tags.Clear();
            var device = _device?.Device;
            var watch = _device != null && _tagWatches.TryGetValue(_device, out var w) ? w : null;
            UpdateWatchSummary();
            if (device is null)
            {
                ShowTagWarnings(_device?.Error ?? string.Empty, _device?.Error != null);
                return;
            }

            foreach (var block in device.Catalog.Blocks)
            {
                var ioTags = device.Catalog.IoTagsOf(block).ToList();
                foreach (var item in block.Items) _tags.Add(new TagRow(block, item, ioTags) { Pinned = watch?.IsPinned(item) == true });
            }

            var summary = "MAP " + device.Catalog.Blocks.Count + "블록, IOConfig " + device.Catalog.IoTags.Count + "태그.";
            var initValues = _device!.InitValues;
            var snapshot = _device.Snapshot;
            if (initValues.Written.Count > 0) summary += " 띄울 때 IOConfig 초기값 " + initValues.Written.Count + "개를 썼다.";
            if (snapshot.Written.Count > 0) summary += " 띄울 때 메모리 상태 파일에서 블록 " + snapshot.Written.Count + "개를 썼다.";
            var warnings = device.Catalog.Warnings.Concat(initValues.Problems).Concat(snapshot.Problems).ToList();
            if (warnings.Count == 0)
                ShowTagWarnings(summary + " 경고 없음.", false);
            else
                ShowTagWarnings(summary + " 경고 " + warnings.Count + "개" + Environment.NewLine + string.Join(Environment.NewLine, warnings), true);
            RefreshTagValues();
        }

        private void ShowTagWarnings(string text, bool warning)
        {
            TagWarningsBox.Text = text;
            TagWarningsIcon.Text = warning ? "" : "";
            TagWarningsIcon.SetResourceReference(TextBlock.ForegroundProperty, warning ? "Nx.Warning" : "Nx.TextMuted");
            TagWarningsBox.SetResourceReference(ForegroundProperty, warning ? "Nx.Warning" : "Nx.TextMuted");
        }

        private void RefreshTagValues()
        {
            var device = _device?.Device;
            if (device is null) return;
            foreach (var row in _tags)
            {
                try
                {
                    row.Value = device.ReadItem(row.Block, row.Item);
                }
                catch (Exception ex)
                {
                    row.Value = "! " + ex.Message;
                }
            }
        }

        private void OnTagEdited(object sender, DataGridCellEditEndingEventArgs e)
        {
            _tagEditing = false;
            var device = _device?.Device;
            if (e.EditAction != DataGridEditAction.Commit || device is null || !(e.Row.Item is TagRow row) || !(e.EditingElement is TextBox box)) return;
            try
            {
                device.WriteItem(row.Block, row.Item, box.Text);
                SetStatus(row.BlockName + "." + row.ItemName + " = " + box.Text);
            }
            catch (Exception ex)
            {
                // 칸을 닫지 않고 빨갛게 둔다. Esc로 되돌린다.
                e.Cancel = true;
                _tagEditing = true;
                box.SetResourceReference(BackgroundProperty, "Nx.DangerSoft");
                box.ToolTip = ex.Message;
                AutomationProperties.SetItemStatus(box, "오류: " + ex.Message);
                Notify(NoticeLevel.Warning, row.BlockName + "." + row.ItemName + " 값을 쓰지 못했다: " + ex.Message, "칸을 고치거나 Esc로 되돌린다.");
                return;
            }

            Dispatcher.BeginInvoke(new Action(RefreshTagValues));
        }

        private void OnSaveMemory(object sender, RoutedEventArgs e)
        {
            var device = _device?.Device;
            if (device is null)
            {
                Notify(NoticeLevel.Warning, "떠 있는 장치가 없어 상태를 저장하지 못한다.");
                return;
            }

            var dialog = new SaveFileDialog
            {
                Filter = SettingsWindow.MemoryStateFilter,
                FileName = device.Name + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + MemorySnapshot.Extension,
                Title = device.Name + " 메모리 상태 저장",
            };
            if (_settingsPath != null) dialog.InitialDirectory = Path.GetDirectoryName(_settingsPath);
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                var snapshot = MemorySnapshot.Capture(device);
                snapshot.Save(dialog.FileName);
                SetStatus(device.Name + " 블록 " + snapshot.Blocks.Count + "개 저장: " + dialog.FileName);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Notify(NoticeLevel.Error, "메모리 상태를 저장하지 못했다", dialog.FileName + Environment.NewLine + ex.Message);
            }
        }

        private void OnLoadMemory(object sender, RoutedEventArgs e)
        {
            var device = _device?.Device;
            if (device is null)
            {
                Notify(NoticeLevel.Warning, "떠 있는 장치가 없어 상태를 불러오지 못한다.");
                return;
            }

            var dialog = new OpenFileDialog { Filter = SettingsWindow.MemoryStateFilter, Title = device.Name + "에 메모리 상태 불러오기" };
            if (_settingsPath != null) dialog.InitialDirectory = Path.GetDirectoryName(_settingsPath);
            if (dialog.ShowDialog(this) != true) return;
            WriteReport report;
            try
            {
                report = MemorySnapshot.Load(dialog.FileName).Apply(device);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is System.Text.Json.JsonException)
            {
                Notify(NoticeLevel.Error, "메모리 상태를 불러오지 못했다", dialog.FileName + Environment.NewLine + ex.Message);
                return;
            }

            RefreshTagValues();
            var text = device.Name + "에 블록 " + report.Written.Count + "개를 썼다: " + Path.GetFileName(dialog.FileName);
            if (report.Problems.Count == 0)
            {
                SetStatus(text);
                return;
            }

            Notify(NoticeLevel.Warning, text + ", " + report.Problems.Count + "개는 건너뜀", "쓰지 못한 블록" + Environment.NewLine + string.Join(Environment.NewLine, report.Problems));
        }

        /// <summary>핀을 누르거나 화면 읽기 프로그램이 바꿀 때. 줄을 다시 쓸 때 바인딩이 바꾼 것은 값이 같아 그냥 지나간다.</summary>
        private void OnTagPinChanged(object sender, RoutedEventArgs e)
        {
            if (!(sender is CheckBox box) || !(box.DataContext is TagRow row)) return;
            var pin = box.IsChecked == true;
            if (row.Pinned == pin) return;
            if (_device is null || !_tagWatches.TryGetValue(_device, out var watch))
            {
                box.SetCurrentValue(CheckBox.IsCheckedProperty, row.Pinned);
                return;
            }

            var key = TagWatch.Key(row.Block, row.Item);
            if (!_pins.TryGetValue(_device.Name, out var pins)) _pins[_device.Name] = pins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (pin)
            {
                watch.Pin(row.Block, row.Item);
                pins.Add(key);
            }
            else
            {
                watch.Unpin(row.Item);
                pins.Remove(key);
            }

            row.Pinned = pin;
            UpdateWatchSummary();
        }

        /// <summary>통신 스레드에서도 불린다. 바뀐 값만 화면 스레드로 넘긴다.</summary>
        private void OnWatchedWrite(DeviceRuntime runtime, TagWatch watch, McDeviceWrittenEventArgs e)
        {
            var changes = watch.OnWritten(e);
            if (changes.Count == 0) return;
            var rows = changes.Select(c => new WatchRow(c, string.Join(", ", watch.Device.Catalog.IoTagsOf(c.Block).Select(t => t.IoName)))).ToList();
            Post(() =>
            {
                foreach (var row in rows)
                {
                    _watch.Insert(0, row);
                    if (_watch.Count > MaxWatchRows) _watch.RemoveAt(_watch.Count - 1);
                }

                UpdateWatchSummary();
            });
        }

        private const int MaxWatchRows = 2000;

        private void UpdateWatchSummary()
        {
            var pinned = _device != null && _tagWatches.TryGetValue(_device, out var watch) ? watch.Count : 0;
            WatchSummary.Text = pinned == 0
                ? "위 표의 핀(고정)을 누른 항목의 값이 바뀔 때마다 한 줄씩 남는다(최근 " + MaxWatchRows.ToString("N0", CultureInfo.InvariantCulture) + "줄)."
                : "이 장치에서 " + pinned + "개 고정 · " + _watch.Count.ToString("N0", CultureInfo.InvariantCulture) + "줄 · 같은 값을 다시 쓴 것은 남기지 않는다.";
        }

        private void OnClearWatch(object sender, RoutedEventArgs e)
        {
            _watch.Clear();
            UpdateWatchSummary();
        }

        private void OnExportWatch(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Filter = "CSV (*.csv)|*.csv",
                FileName = "values-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".csv",
                Title = "값 기록 내보내기",
            };
            if (dialog.ShowDialog(this) != true) return;
            var rows = _watch.Reverse().ToList();
            try
            {
                var text = new StringBuilder();
                text.AppendLine("\"시각\",\"장치\",\"항목\",\"IOName\",\"이전 값\",\"새 값\",\"쓴 쪽\"");
                foreach (var row in rows) text.AppendLine(row.ToCsv());
                File.WriteAllText(dialog.FileName, text.ToString(), new UTF8Encoding(true));
                SetStatus("값 기록 " + rows.Count + "줄 저장: " + dialog.FileName);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Notify(NoticeLevel.Error, "내보내지 못했다", dialog.FileName + Environment.NewLine + ex.Message);
            }
        }

        private bool TagFilter(object item)
        {
            var text = TagSearchBox?.Text.Trim();
            if (string.IsNullOrEmpty(text) || !(item is TagRow row)) return true;
            return Contains(row.IoNames, text!) || Contains(row.BlockName, text!) || Contains(row.ItemName, text!) || Contains(row.Address, text!);
        }

        private static bool Contains(string value, string text) => value.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;

        private void OnTagSearchChanged(object sender, TextChangedEventArgs e)
        {
            TagSearchHint.Visibility = TagSearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _tagView?.Refresh();
        }
    }
}
