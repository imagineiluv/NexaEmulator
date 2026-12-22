using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Presentation;
using NexaEmulator.Runtime;
using NexaEmulator.Workflows;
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
            UpdateIoNameColumns();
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

            var summary = "MAP " + device.Catalog.Blocks.Count + "블록" + (device.Catalog.IoTags.Count > 0 ? ", IOConfig " + device.Catalog.IoTags.Count + "태그." : ".");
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

        /// <summary>IOConfig 없이 MAP만 쓰면 IOName 열은 늘 비므로 숨긴다. 값 기록은 모든 장치의 값이라 한 장치라도 있으면 보인다.</summary>
        private void UpdateIoNameColumns()
        {
            var hasIoNames = _device?.Device?.Catalog.IoTags.Count > 0;
            _gridLayouts[TagGrid].SetAvailable(TagIoNameColumn, hasIoNames);
            TagSearchHint.Text = hasIoNames ? "블록, IOName, 항목, 주소 검색…" : "블록, 항목, 주소 검색…";
            _gridLayouts[WatchGrid].SetAvailable(WatchIoNameColumn, _host?.Devices.Any(d => d.Device?.Catalog.IoTags.Count > 0) == true);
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

        /// <summary>IOConfig의 초기값을 메모리 상태 파일로 저장한다. 그 파일을 시작 값으로 쓰면 IOConfig가 없어도 된다.</summary>
        private void OnExportInitValues(object sender, RoutedEventArgs e)
        {
            var device = TagListDevice("내보내지");
            if (device is null) return;
            var problems = new List<string>();
            var snapshot = InitValues.ToSnapshot(device.Name, device.Catalog, problems);
            if (snapshot.Blocks.Count == 0)
            {
                Notify(NoticeLevel.Warning, "내보낼 IOConfig 초기값이 없다", string.Join(Environment.NewLine, problems));
                return;
            }

            var dialog = new SaveFileDialog
            {
                Filter = SettingsWindow.MemoryStateFilter,
                FileName = device.Name + "-init" + MemorySnapshot.Extension,
                Title = device.Name + " IOConfig 초기값 내보내기",
            };
            if (_settingsPath != null) dialog.InitialDirectory = Path.GetDirectoryName(_settingsPath);
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                snapshot.Save(dialog.FileName);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Notify(NoticeLevel.Error, "IOConfig 초기값을 내보내지 못했다", dialog.FileName + Environment.NewLine + ex.Message);
                return;
            }

            var text = "블록 " + snapshot.Blocks.Count + "개의 초기값을 저장했다: " + Path.GetFileName(dialog.FileName);
            const string next = "설정 편집에서 이 장치의 \"메모리 상태\"로 고르면 띄울 때 쓴다.";
            if (problems.Count == 0) Notify(NoticeLevel.Success, text, next);
            else Notify(NoticeLevel.Warning, text + ", " + problems.Count + "개는 건너뜀", string.Join(Environment.NewLine, problems.Concat(new[] { next })));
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

        // ───────────────────────── 태그 값 목록 ─────────────────────────

        private void OnTagListMenu(object sender, RoutedEventArgs e)
        {
            var hasInitValues = _device?.Device is PlcDevice device && InitValues.Find(device.Catalog).Any();
            ExportInitValuesItem.Visibility = InitValuesSeparator.Visibility = hasInitValues ? Visibility.Visible : Visibility.Collapsed;
            var menu = TagListButton.ContextMenu;
            menu.PlacementTarget = TagListButton;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        /// <summary>목록을 꺼내거나 넣을 장치. 없으면 알리고 null.</summary>
        private PlcDevice? TagListDevice(string action)
        {
            var device = _device?.Device;
            if (device is null) Notify(NoticeLevel.Warning, "떠 있는 장치가 없어 목록을 " + action + " 못한다.");
            return device;
        }

        /// <summary>태그 표에 지금 보이는(검색으로 거르고 정렬한) 행과 새로 읽은 값.</summary>
        private List<TagListEntry> VisibleTagEntries(PlcDevice device)
        {
            RefreshTagValues();
            return _tagView.Cast<TagRow>().Select(r => new TagListEntry(device.Name, r.IoNames, r.BlockName, r.ItemName, r.Address, r.Representation, r.Value)).ToList();
        }

        private string FilteredNote() => TagSearchBox.Text.Trim().Length > 0 ? " 검색으로 거른 행만 꺼냈다." : string.Empty;

        private void OnCopyTagList(object sender, RoutedEventArgs e)
        {
            var device = TagListDevice("꺼내지");
            if (device is null) return;
            var entries = VisibleTagEntries(device);
            if (entries.Count == 0)
            {
                Notify(NoticeLevel.Warning, "꺼낼 행이 없다.", "검색 칸을 비우면 모든 행이 보인다.");
                return;
            }

            try
            {
                Clipboard.SetText(TagValueList.Format(entries, '\t'));
            }
            catch (ExternalException ex)
            {
                Notify(NoticeLevel.Error, "클립보드에 넣지 못했다", ex.Message);
                return;
            }

            SetStatus(device.Name + " 태그 " + entries.Count + "행을 복사했다(탭 구분, 엑셀에 바로 붙는다)." + FilteredNote());
        }

        private void OnExportTagList(object sender, RoutedEventArgs e)
        {
            var device = TagListDevice("꺼내지");
            if (device is null) return;
            var entries = VisibleTagEntries(device);
            var dialog = new SaveFileDialog
            {
                Filter = "CSV (*.csv)|*.csv",
                FileName = device.Name + "-tags-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".csv",
                Title = device.Name + " 태그 값 목록 내보내기",
            };
            if (_settingsPath != null) dialog.InitialDirectory = Path.GetDirectoryName(_settingsPath);
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                // 엑셀이 한글을 바로 읽도록 BOM을 붙인다.
                File.WriteAllText(dialog.FileName, TagValueList.Format(entries, ','), new UTF8Encoding(true));
                SetStatus(device.Name + " 태그 " + entries.Count + "행 저장: " + dialog.FileName + "." + FilteredNote());
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Notify(NoticeLevel.Error, "목록을 내보내지 못했다", dialog.FileName + Environment.NewLine + ex.Message);
            }
        }

        private void OnPasteTagList(object sender, RoutedEventArgs e)
        {
            var device = TagListDevice("넣지");
            if (device is null) return;
            string text;
            try
            {
                text = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
            }
            catch (ExternalException ex)
            {
                Notify(NoticeLevel.Error, "클립보드를 읽지 못했다", ex.Message);
                return;
            }

            if (text.Trim().Length == 0)
            {
                Notify(NoticeLevel.Warning, "클립보드에 글이 없다.", "엑셀에서 블록·항목·값 열을 머리줄과 함께 복사한 뒤 다시 누른다.");
                return;
            }

            ShowTagImport(device, text, "클립보드");
        }

        private void OnImportTagList(object sender, RoutedEventArgs e)
        {
            var device = TagListDevice("넣지");
            if (device is null) return;
            var dialog = new OpenFileDialog
            {
                Filter = "표 (*.csv;*.tsv;*.txt)|*.csv;*.tsv;*.txt|모든 파일 (*.*)|*.*",
                Title = device.Name + "에 태그 값 목록 불러오기",
            };
            if (_settingsPath != null) dialog.InitialDirectory = Path.GetDirectoryName(_settingsPath);
            if (dialog.ShowDialog(this) != true) return;
            string text;
            try
            {
                // 엑셀에서 열어 둔 파일도 읽는다(엑셀이 쓰기를 잡고 있다).
                using var stream = new FileStream(dialog.FileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                text = TagValueList.Decode(buffer.ToArray());
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Notify(NoticeLevel.Error, "목록 파일을 읽지 못했다", dialog.FileName + Environment.NewLine + ex.Message);
                return;
            }

            ShowTagImport(device, text, Path.GetFileName(dialog.FileName));
        }

        /// <summary>목록을 지금 값과 맞춰 미리 보여 주고, 쓰기를 누르면 바꿈 줄을 쓴다.</summary>
        private void ShowTagImport(PlcDevice device, string text, string source)
        {
            var plan = TagValueList.Plan(device, text);
            if (plan.Problem != null)
            {
                Notify(NoticeLevel.Warning, "목록을 읽지 못했다: " + source, plan.Problem);
                return;
            }

            var preview = new TagImportWindow(plan, source, _layout) { Owner = this };
            if (preview.ShowDialog() != true)
            {
                SetStatus("목록 넣기를 취소했다. 아무것도 쓰지 않았다.");
                return;
            }

            if (!ReferenceEquals(_device?.Device, device))
            {
                Notify(NoticeLevel.Warning, "미리 보는 동안 장치가 바뀌어 쓰지 않았다.", "목록을 다시 넣는다.");
                return;
            }

            var report = plan.Apply(device);
            RefreshTagValues();
            var summary = device.Name + "에 값 " + report.Written.Count + "개를 썼다(" + source + ")" + (plan.Skipped > 0 ? ", 건너뛴 줄 " + plan.Skipped + "개" : string.Empty);
            if (report.Problems.Count == 0)
            {
                SetStatus(summary + ".");
                return;
            }

            Notify(NoticeLevel.Warning, summary + ", " + report.Problems.Count + "개는 쓰지 못했다", string.Join(Environment.NewLine, report.Problems));
        }

        // ───────────────────────── 태그를 노드로 ─────────────────────────

        /// <summary>태그 줄의 오른쪽 단추 메뉴: 그 항목을 고른 노드나 트리거에 넣는다. 줄이 아닌 곳에서는 열지 않는다.</summary>
        private void OnTagMenuOpening(object sender, ContextMenuEventArgs e)
        {
            // 키보드(메뉴 키)로 열면 자리가 -1이고, 고른 줄에 연다.
            var row = e.CursorLeft < 0 && e.CursorTop < 0 ? TagGrid.SelectedItem as TagRow : RowAt(e.OriginalSource as DependencyObject);
            if (row is null)
            {
                e.Handled = true;
                return;
            }

            TagGrid.SelectedItem = row;
            CommitPendingEdits();
            var menu = TagGrid.ContextMenu;
            menu.Items.Clear();
            foreach (var target in TagTarget.Of(_editing, _shownNode))
            {
                var item = new MenuItem { Header = target.Text, InputGestureText = target.Where, IsEnabled = target.CanApply };
                item.Click += (s, args) => PutTag(target, row);
                menu.Items.Add(item);
            }
        }

        private static TagRow? RowAt(DependencyObject? at)
        {
            while (at != null && !(at is DataGridRow)) at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
            return (at as DataGridRow)?.Item as TagRow;
        }

        /// <summary>항목을 고른 곳에 넣는다. 조건에는 항목의 지금 값을 적는다. 탭은 그대로 두어 이어서 넣을 수 있다.</summary>
        private void PutTag(TagTarget target, TagRow row)
        {
            string? done;
            try
            {
                done = target.Apply(row.Block, row.Item, CurrentValue(row));
            }
            catch (FormatException ex)
            {
                Notify(NoticeLevel.Warning, row.BlockName + "." + row.ItemName + "을 넣지 못했다", ex.Message);
                return;
            }

            if (done is null)
            {
                SetStatus("이미 그렇게 적혀 있다: " + row.BlockName + "." + row.ItemName);
                return;
            }

            MarkDirty();
            var wasLoading = _loading;
            _loading = true;
            try
            {
                ShowTrigger();
            }
            finally
            {
                _loading = wasLoading;
            }

            ShowSelectedNode();
            FlowCanvas.Redraw();
            SetStatus(done + " (저장 안 함)");
        }

        private string CurrentValue(TagRow row)
        {
            try
            {
                return _device?.Device?.ReadItem(row.Block, row.Item) ?? string.Empty;
            }
            catch (Exception)
            {
                // 읽지 못한 값은 비워 두고 사람이 적는다.
                return string.Empty;
            }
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
