using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Presentation;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaLogic.Plc.Simulator;

namespace NexaEmulator.Desktop
{
    /// <summary>메인 창: 통신.</summary>
    public partial class MainWindow
    {
        // ───────────────────────── 통신 ─────────────────────────

        private void OnWritten(DeviceRuntime runtime, McDeviceWrittenEventArgs e)
        {
            var device = runtime.Device!;
            var blocks = device.Catalog.Blocks.Where(b => b.Overlaps(e)).Select(b => b.Name).ToList();
            AddComm(runtime, CommRow.ForWrite(runtime.Name, e, blocks));
        }

        /// <summary>"읽기" 스위치가 켜져 있으면 띄운 장치마다 읽기 알림을 받는다. 꺼져 있으면 받지 않아 시뮬레이터도 알림을 만들지 않는다.</summary>
        private void WatchReads()
        {
            if (ShowReadsBox.IsChecked != true || _host is null) return;
            foreach (var runtime in _host.Devices)
            {
                if (!(runtime.Device is PlcDevice device) || _readWatches.ContainsKey(device)) continue;
                EventHandler<McDeviceReadEventArgs> handler = (s, e) => OnRead(runtime, device, e);
                _readWatches[device] = handler;
                device.Read += handler;
            }
        }

        private void UnwatchReads()
        {
            foreach (var watch in _readWatches) watch.Key.Read -= watch.Value;
            _readWatches.Clear();
        }

        private void OnShowReadsChanged(object sender, RoutedEventArgs e)
        {
            if (ShowReadsBox.IsChecked == true) WatchReads();
            else UnwatchReads();
            OnCommFilterChanged(sender, e);
        }

        private void OnRead(DeviceRuntime runtime, PlcDevice device, McDeviceReadEventArgs e)
        {
            foreach (var block in e.Blocks)
            {
                var names = device.Catalog.Blocks.Where(b => b.Overlaps(block)).Select(b => b.Name).ToList();
                AddComm(runtime, CommRow.ForRead(runtime.Name, e, block, names));
            }
        }

        /// <summary>화면에서 한 일(통신 이상 켜기, 받기 멈춤 등)을 통신 기록과 기록 파일에 남긴다.</summary>
        private void AddNotice(DeviceRuntime runtime, string message)
        {
            _logFiles?.Note(runtime.Name, message);
            AddComm(runtime, CommRow.ForNotice(runtime.Name, message));
        }

        private void UpdateLogFolderButton()
        {
            var text = _logFiles is null ? "기록 파일 꺼짐(설정의 logs)" : "기록 파일 폴더 열기 — " + _logFiles.Folder;
            LogFolderButton.ToolTip = text;
            AutomationProperties.SetName(LogFolderButton, text);
        }

        private void OnOpenLogFolder(object sender, RoutedEventArgs e)
        {
            var folder = _logFiles?.Folder;
            if (folder is null)
            {
                SetStatus("기록 파일을 쓰지 않는다. 장치를 띄우지 않았거나 설정에서 logs.enabled가 false다.");
                return;
            }

            try
            {
                Process.Start("explorer.exe", "\"" + folder + "\"");
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
            {
                Notify(NoticeLevel.Error, "기록 폴더를 열지 못했다", folder + Environment.NewLine + ex.Message);
            }
        }

        private void AddComm(DeviceRuntime runtime, CommRow row)
        {
            Post(() =>
            {
                if (_commStats.TryGetValue(runtime, out var stats))
                {
                    if (row.Kind == CommKind.Write) stats.ClientWrites++;
                    if (row.Kind == CommKind.Connect) stats.Connects++;
                }

                _lastEvent = row.Timestamp;
                if (_commPaused)
                {
                    _commPending.Add(row);
                    if (_commPending.Count > MaxCommRows) _commPending.RemoveAt(0);
                    UpdatePauseButton();
                    return;
                }

                InsertComm(row);
            });
        }

        private void InsertComm(CommRow row)
        {
            _comm.Insert(0, row);
            while (_comm.Count > MaxCommRows) _comm.RemoveAt(_comm.Count - 1);
        }

        private bool CommFilter(object item)
        {
            if (!(item is CommRow row)) return false;
            if (row.Kind == CommKind.HostWrite && ShowHostWritesBox.IsChecked != true) return false;
            if (row.Kind == CommKind.Read && ShowReadsBox.IsChecked != true) return false;
            if (CommWriteChip.IsChecked == true && row.Kind != CommKind.Write && row.Kind != CommKind.HostWrite) return false;
            if (CommConnectChip.IsChecked == true && row.Kind != CommKind.Connect) return false;
            if (CommDisconnectChip.IsChecked == true && row.Kind != CommKind.Disconnect) return false;
            var text = CommSearchBox.Text.Trim().ToUpperInvariant();
            if (text.Length == 0) return true;
            return row.SearchText.Contains(text) || row.SearchText.Replace(" ", string.Empty).Contains(text.Replace(" ", string.Empty));
        }

        private void OnCommFilterChanged(object sender, RoutedEventArgs e)
        {
            if (_commView is null) return;
            CommSearchHint.Visibility = CommSearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _commView.Refresh();
        }

        /// <summary>표에 보이는 줄이 없으면 까닭을 적는다. 거르기로 숨은 것, 일시정지로 모으는 것, 아직 없는 것을 나눈다.</summary>
        private void ShowCommEmpty()
        {
            var empty = _commView.IsEmpty;
            CommEmptyText.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            if (!empty) return;
            var filtered = CommAllChip.IsChecked != true || CommSearchBox.Text.Trim().Length > 0;
            if (filtered && _comm.Count > 0) CommEmptyText.Text = "거르기에 맞는 기록이 없다. \"전체\"를 누르거나 찾는 글을 지우면 모두 보인다.";
            else if (_commPaused) CommEmptyText.Text = "일시정지했다. \"다시 보기\"를 누르면 그동안 모은 기록이 보인다.";
            else CommEmptyText.Text = CommRow.DescribeEmpty(_devices.Select(d => d.Runtime.Device).OfType<PlcDevice>());
        }

        private void OnPauseComm(object sender, RoutedEventArgs e)
        {
            _commPaused = !_commPaused;
            if (!_commPaused)
            {
                foreach (var row in _commPending) InsertComm(row);
                _commPending.Clear();
            }

            UpdatePauseButton();
            ShowCommEmpty();
        }

        private void UpdatePauseButton()
        {
            PauseCommIcon.Text = _commPaused ? IconGlyphs.Play : IconGlyphs.Pause;
            PauseCommText.Text = _commPaused ? "다시 보기" + (_commPending.Count > 0 ? " (" + _commPending.Count + "줄 대기)" : string.Empty) : "일시정지";
            AutomationProperties.SetName(PauseCommButton, PauseCommText.Text);
        }

        private void OnExportComm(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Filter = "CSV (*.csv)|*.csv",
                FileName = "comm-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".csv",
                Title = "통신 기록 내보내기",
            };
            if (dialog.ShowDialog(this) != true) return;
            var rows = _commView.Cast<CommRow>().Reverse().ToList();
            try
            {
                var text = new StringBuilder();
                text.AppendLine("\"시각\",\"장치\",\"구분\",\"주소\",\"태그\",\"크기\",\"데이터\"");
                foreach (var row in rows) text.AppendLine(row.ToCsv());
                File.WriteAllText(dialog.FileName, text.ToString(), new UTF8Encoding(true));
                SetStatus("통신 기록 " + rows.Count + "줄 저장: " + dialog.FileName);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Notify(NoticeLevel.Error, "내보내지 못했다", dialog.FileName + Environment.NewLine + ex.Message);
            }
        }

        private void OnClearComm(object sender, RoutedEventArgs e)
        {
            _comm.Clear();
            _commPending.Clear();
            UpdatePauseButton();
            ShowPacket(null);
        }

        private void UpdateCommSummary()
        {
            var runtime = _device;
            var device = runtime?.Device;
            var stats = runtime != null && _commStats.TryGetValue(runtime, out var s) ? s : null;
            ReadRequestsText.Text = device is null ? "-" : ((long)device.Memory.ReadWordRequests + device.Memory.ReadBitRequests).ToString("N0", CultureInfo.InvariantCulture);
            ClientWritesText.Text = stats is null ? "-" : stats.ClientWrites.ToString("N0", CultureInfo.InvariantCulture);
            ConnectionsText.Text = device is null ? "-" : device.ConnectedClientCount.ToString(CultureInfo.InvariantCulture);
            ReconnectsText.Text = stats is null ? "-" : Math.Max(0, stats.Connects - 1).ToString(CultureInfo.InvariantCulture);
            ShowCommEmpty();
        }

        private void OnCommSelected(object sender, SelectionChangedEventArgs e) => ShowPacket(CommGrid.SelectedItem as CommRow);

        /// <summary>패킷 상세: 쓰거나 읽은 값의 원본 HEX/ASCII와 MAP 항목별 값을 보인다. 항목마다 같은 색을 칠한다.</summary>
        private void ShowPacket(CommRow? row)
        {
            HexText.Inlines.Clear();
            ParseGrid.ItemsSource = null;
            PacketChip.Visibility = Visibility.Collapsed;
            var muted = Res("Nx.TextMuted");
            if (row is null)
            {
                HexText.Inlines.Add(new Run("위 표에서 줄을 고르면 쓰거나 읽은 값을 보인다.") { Foreground = muted, FontFamily = FontFamily });
                return;
            }

            if (!row.HasData)
            {
                HexText.Inlines.Add(new Run(row.Time + "  " + row.DeviceName + "  " + row.KindText) { Foreground = Res("Nx.Text") });
                HexText.Inlines.Add(new LineBreak());
                HexText.Inlines.Add(new Run(row.Kind == CommKind.Notice ? row.Preview : "클라이언트 " + row.Tags + "  " + row.Address) { Foreground = muted });
                return;
            }

            var catalog = _host?.Devices.FirstOrDefault(d => d.Name == row.DeviceName)?.Device?.Catalog;
            var words = row.Words;
            var bits = row.Bits;
            var decoded = catalog is null ? new List<DecodedItem>() : WriteDecoder.Decode(catalog, row.DataDevice, row.DataStart, words, bits).ToList();
            ParseGrid.ItemsSource = decoded.Select((d, i) => new ParseRow(d, i % ToneKeys.Length)).ToList();

            var count = words?.Count ?? bits?.Count ?? 0;
            var tones = Enumerable.Repeat(-1, count).ToArray();
            for (var i = 0; i < decoded.Count; i++)
            {
                for (var k = decoded[i].DataStart; k < decoded[i].DataStart + decoded[i].DataLength && k < count; k++)
                    if (tones[k] < 0) tones[k] = i % ToneKeys.Length;
            }

            var blockNames = decoded.Select(d => d.Block.Name).Distinct().ToList();
            PacketChipText.Text = DeviceAddress.Format(row.DataDevice, row.DataStart) + " | " +
                                  (blockNames.Count == 0 ? "MAP에 없는 주소" : string.Join(", ", blockNames)) +
                                  " (" + count + (words != null ? " 워드" : " 점") + ")";
            PacketChip.Visibility = Visibility.Visible;

            if (words != null) RenderWords(row.DataDevice, row.DataStart, words, tones);
            else if (bits != null) RenderBits(row.DataDevice, row.DataStart, bits, tones);
        }

        private void RenderWords(McDevice device, int start, IReadOnlyList<ushort> words, int[] tones)
        {
            const int perLine = 8;
            var muted = Res("Nx.TextSubtle");
            var text = Res("Nx.Text");
            for (var line = 0; line * perLine < words.Count; line++)
            {
                if (line > 0) HexText.Inlines.Add(new LineBreak());
                var first = line * perLine;
                HexText.Inlines.Add(new Run(DeviceAddress.Format(device, start + first).PadRight(9)) { Foreground = muted });
                for (var j = 0; j < perLine; j++)
                {
                    var index = first + j;
                    if (index >= words.Count)
                    {
                        HexText.Inlines.Add(new Run("     "));
                        continue;
                    }

                    HexText.Inlines.Add(new Run(" "));
                    HexText.Inlines.Add(Chip(words[index].ToString("X4", CultureInfo.InvariantCulture), tones[index], text));
                }

                HexText.Inlines.Add(new Run("   "));
                for (var j = 0; j < perLine && first + j < words.Count; j++)
                {
                    var word = words[first + j];
                    HexText.Inlines.Add(Colored(Printable((byte)(word & 0xFF)) + Printable((byte)(word >> 8)), tones[first + j], text));
                }
            }
        }

        private void RenderBits(McDevice device, int start, IReadOnlyList<bool> bits, int[] tones)
        {
            const int perLine = 16;
            var muted = Res("Nx.TextSubtle");
            var text = Res("Nx.Text");
            for (var line = 0; line * perLine < bits.Count; line++)
            {
                if (line > 0) HexText.Inlines.Add(new LineBreak());
                var first = line * perLine;
                HexText.Inlines.Add(new Run(DeviceAddress.Format(device, start + first).PadRight(9)) { Foreground = muted });
                for (var j = 0; j < perLine && first + j < bits.Count; j++)
                {
                    HexText.Inlines.Add(new Run(j % 4 == 0 ? "  " : " "));
                    HexText.Inlines.Add(Colored(bits[first + j] ? "1" : "0", tones[first + j], text));
                }
            }
        }

        private Run Colored(string value, int tone, Brush plain)
        {
            var run = new Run(value) { Foreground = plain };
            if (tone < 0) return run;
            run.Foreground = Res(ToneKeys[tone]);
            run.Background = Res(ToneSoftKeys[tone]);
            run.FontWeight = FontWeights.SemiBold;
            return run;
        }

        /// <summary>HEX 워드 하나를 항목 색의 둥근 칸으로 보인다(항목에 속하지 않으면 그냥 글자).</summary>
        private Inline Chip(string value, int tone, Brush plain)
        {
            if (tone < 0) return new Run(value) { Foreground = plain };
            var chip = new Border
            {
                Background = Res(ToneSoftKeys[tone]),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(2, 0, 2, 0),
                Margin = new Thickness(-2, 0, -2, 0),
                Child = new TextBlock
                {
                    Text = value,
                    Foreground = Res(ToneKeys[tone]),
                    FontWeight = FontWeights.SemiBold,
                    FontFamily = HexText.FontFamily,
                    FontSize = HexText.FontSize,
                },
            };
            return new InlineUIContainer(chip) { BaselineAlignment = BaselineAlignment.Center };
        }

        private static string Printable(byte value) => value >= 0x20 && value < 0x7F ? ((char)value).ToString() : ".";

        private Brush Res(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;

        private sealed class CommStats
        {
            public int ClientWrites { get; set; }

            public int Connects { get; set; }
        }
    }
}
