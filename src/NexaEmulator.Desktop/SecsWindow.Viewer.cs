using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Presentation;
using NexaEmulator.Secs;
using NexaGEM.Abstractions;

namespace NexaEmulator.Desktop
{
    /// <summary>SECS 창: 로그 뷰어와 로그로 SMD 만들기.</summary>
    public partial class SecsWindow
    {
        private readonly List<LogFormat> _formats = new List<LogFormat>();
        private IReadOnlyList<LogEntry> _viewerEntries = new LogEntry[0];
        private List<SecsLogRow> _viewerRows = new List<SecsLogRow>();

        /// <summary>연 파일의 글. 형식을 바꾸면 이 글을 다시 읽는다. 주고받은 메시지를 넘겨받았으면 null.</summary>
        private string? _viewerText;

        private string? _viewerTitle;

        /// <summary>SMD가 바뀌어 비교를 다시 해야 하는지. 로그 뷰어 탭을 볼 때 다시 한다.</summary>
        private bool _viewerStale;

        /// <summary>로그 뷰어에 읽어 둔 메시지 수.</summary>
        public int ViewerCount => _viewerEntries.Count;

        private void InitViewer(string[] folders)
        {
            var problems = new List<string>();
            _formats.Add(LogFormat.Auto);
            foreach (var folder in folders)
            {
                foreach (var format in LogFormat.LoadFolder(folder, problems))
                {
                    // 사용자 폴더가 먼저다. 이름이 같은 예제 형식은 건너뛴다.
                    if (!_formats.Any(f => string.Equals(f.Name, format.Name, StringComparison.OrdinalIgnoreCase))) _formats.Add(format);
                }
            }

            FormatBox.ItemsSource = _formats;
            FormatBox.SelectedIndex = 0;
            FormatBox.ToolTip = "파일을 열면 가장 잘 읽히는 형식을 고른다. 다른 형식으로 다시 읽으려면 여기서 바꾼다.\n형식 파일(*.json)을 두는 곳: " + folders.FirstOrDefault();
            WriterBox.SelectedIndex = _layout["secs.viewer.writer"] == "host" ? 1 : 0;
            ValuesBox.IsChecked = _layout["secs.viewer.values"] == "1";
            if (double.TryParse(_layout["secs.viewer.body"], NumberStyles.Float, CultureInfo.InvariantCulture, out var width) && width >= ViewerBodyColumn.MinWidth)
                ViewerBodyColumn.Width = new GridLength(Math.Min(width, 900));
            ShowViewerSummary();
            if (problems.Count > 0) Notify(NoticeLevel.Warning, "읽지 못한 로그 형식 파일이 " + problems.Count + "개 있다.", string.Join("\n", problems));
        }

        private void SaveViewerLayout()
        {
            _layout["secs.viewer.writer"] = WriterBox.SelectedIndex == 1 ? "host" : "equipment";
            _layout["secs.viewer.values"] = ValuesBox.IsChecked == true ? "1" : "0";
            _layout["secs.viewer.body"] = Math.Round(ViewerBodyColumn.ActualWidth).ToString(CultureInfo.InvariantCulture);
        }

        private EquipmentRole ViewerWriter() => WriterBox.SelectedIndex == 1 ? EquipmentRole.Host : EquipmentRole.Equipment;

        // ───── 열기 ─────

        /// <summary>로그 파일을 연다. 읽지 못하면 알리고 거짓을 돌려준다.</summary>
        public bool OpenLog(string path)
        {
            string text;
            try
            {
                text = SecsLog.ReadText(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Notify(NoticeLevel.Error, "로그를 열지 못했다: " + Path.GetFileName(path), ex.Message);
                return false;
            }

            var file = SecsLog.Detect(text, _formats);
            _viewerText = text;
            _viewerTitle = Path.GetFileName(path);
            _viewerEntries = file.Entries;
            var before = _loading;
            _loading = true;
            FormatBox.SelectedItem = file.Format;
            FormatBox.IsEnabled = true;
            _loading = before;
            RefreshViewer();
            if (file.Entries.Count == 0)
            {
                Notify(NoticeLevel.Warning, "메시지를 찾지 못했다: " + _viewerTitle,
                    "줄에 S6F11 같은 표기가 있어야 읽는다. 첫 줄이 다르게 생긴 로그는 형식 파일(JSON)을 형식 폴더에 더한다.");
            }
            else
            {
                Notify(NoticeLevel.Info, "로그를 열었다: " + _viewerTitle + " (형식 " + file.Format.Name + ", 메시지 " + file.Entries.Count + "개)");
            }

            return true;
        }

        /// <summary>주고받은 메시지처럼 이미 읽은 메시지를 보인다.</summary>
        private void ShowViewerEntries(IReadOnlyList<LogEntry> entries, string title, EquipmentRole writer)
        {
            _viewerText = null;
            _viewerTitle = title;
            _viewerEntries = entries;
            var before = _loading;
            _loading = true;
            FormatBox.SelectedIndex = 0;
            FormatBox.IsEnabled = false;
            WriterBox.SelectedIndex = writer == EquipmentRole.Host ? 1 : 0;
            _loading = before;
            RefreshViewer();
        }

        private void OnOpenLog(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = LogFilter, Title = "로그 열기" };
            if (Directory.Exists(_logWriter.Folder) && _viewerText is null) dialog.InitialDirectory = _logWriter.Folder;
            if (dialog.ShowDialog(this) == true) OpenLog(dialog.FileName);
        }

        private void OnViewerDragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void OnViewerDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) OpenLog(files[0]);
            e.Handled = true;
        }

        private void OnFormatChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || _viewerText is null || !(FormatBox.SelectedItem is LogFormat format)) return;
            _viewerEntries = SecsLog.Read(_viewerText, format);
            RefreshViewer();
            Notify(NoticeLevel.Info, "형식 '" + format.Name + "'으로 다시 읽었다(메시지 " + _viewerEntries.Count + "개).");
        }

        private void OnViewerValuesChanged(object sender, RoutedEventArgs e)
        {
            if (!_loading) RefreshViewer();
        }

        private void OnWriterChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_loading) RefreshViewer();
        }

        // ───── 목록 ─────

        private void RefreshViewerIfStale()
        {
            if (_viewerStale) RefreshViewer();
        }

        /// <summary>SMD와 다시 비교하고 목록을 다시 채운다.</summary>
        private void RefreshViewer()
        {
            _viewerStale = false;
            var writer = ViewerWriter();
            var values = ValuesBox.IsChecked == true;
            _viewerRows = _viewerEntries.Select(entry => new SecsLogRow(entry, _smd, writer, values)).ToList();
            var pairs = SecsPairs.Find(_viewerEntries);
            for (var i = 0; i < _viewerRows.Count; i++) _viewerRows[i].Pair = pairs[i];
            ShowViewerRows();
        }

        private void ShowViewerRows()
        {
            var search = ViewerSearchBox.Text.Trim();
            var problemsOnly = ProblemsOnlyBox.IsChecked == true;
            var unpairedOnly = UnpairedOnlyBox.IsChecked == true;
            var shown = _viewerRows.Where(r => (!problemsOnly || r.IsProblem) && (!unpairedOnly || r.IsUnpaired) && r.Matches(search)).ToList();
            var selected = (ViewerGrid.SelectedItem as SecsLogRow)?.Entry;
            ViewerGrid.ItemsSource = shown;
            ViewerGrid.SelectedItem = shown.FirstOrDefault(r => ReferenceEquals(r.Entry, selected)) ?? shown.FirstOrDefault();
            if (ViewerGrid.SelectedItem is not null) ViewerGrid.ScrollIntoView(ViewerGrid.SelectedItem);
            ViewerBodyBox.Text = ViewerBody(ViewerGrid.SelectedItem as SecsLogRow);
            ViewerEmptyText.Visibility = _viewerTitle is null ? Visibility.Visible : Visibility.Collapsed;
            MakeSmdButton.IsEnabled = _viewerEntries.Count > 0;
            ShowViewerSummary(shown.Count);
        }

        private void ShowViewerSummary(int shown = 0)
        {
            if (_viewerTitle is null)
            {
                ViewerSummaryText.Text = "형식 " + _formats.Count + "개를 쓸 수 있다: " + string.Join(", ", _formats.Select(f => f.Name));
                MakeSmdButton.IsEnabled = false;
                return;
            }

            var text = _viewerTitle + " — 메시지 " + _viewerRows.Count + "개(보냄 " + _viewerRows.Count(r => r.Entry.Direction == LogDirection.Sent) +
                       ", 받음 " + _viewerRows.Count(r => r.Entry.Direction == LogDirection.Received) + ")";
            var unknownDirection = _viewerRows.Count(r => r.Entry.Direction == LogDirection.Unknown);
            if (unknownDirection > 0) text += ", 방향 모름 " + unknownDirection;
            if (_smd.Messages.Count == 0)
            {
                text += " · 비교할 SMD가 없다";
            }
            else
            {
                text += " · SMD와 다름 " + _viewerRows.Count(r => r.Check == SecsCheck.Different) +
                        ", 정의 없음 " + _viewerRows.Count(r => r.Check == SecsCheck.Unknown);
            }

            var unreadable = _viewerRows.Count(r => r.Check == SecsCheck.Unreadable);
            if (unreadable > 0) text += ", 읽지 못함 " + unreadable;
            var miscounted = _viewerRows.Count(r => r.Entry.Problem is null && r.Entry.Notes.Count > 0);
            if (miscounted > 0) text += " · 적힌 개수와 내용이 다름 " + miscounted;
            var requests = _viewerRows.Where(r => r.Pair.Kind == PairKind.Request).ToList();
            if (requests.Count > 0 || _viewerRows.Any(r => r.IsUnpaired))
            {
                text += " · 요청·응답 " + requests.Count + "쌍, 답 없는 요청 " + _viewerRows.Count(r => r.Pair.Kind == PairKind.NoReply);
                var noRequest = _viewerRows.Count(r => r.Pair.Kind == PairKind.NoRequest);
                if (noRequest > 0) text += ", 요청 없는 응답 " + noRequest;
                var slowest = requests.Where(r => r.Pair.Elapsed is not null).OrderByDescending(r => r.Pair.Elapsed).FirstOrDefault();
                if (slowest is not null) text += ", 가장 느린 응답 " + slowest.PairText + "(" + slowest.Entry.SxFy + ")";
            }

            if (shown != _viewerRows.Count) text += " · 보이는 줄 " + shown;
            ViewerSummaryText.Text = text;
        }

        private void OnViewerFilterChanged(object sender, RoutedEventArgs e)
        {
            if (!_loading) ShowViewerRows();
        }

        private void OnViewerSelected(object sender, SelectionChangedEventArgs e) =>
            ViewerBodyBox.Text = ViewerBody(ViewerGrid.SelectedItem as SecsLogRow);

        /// <summary>고른 줄의 본문. 짝이 있으면 그 메시지도 아래에 보인다.</summary>
        private string ViewerBody(SecsLogRow? row)
        {
            if (row is null) return string.Empty;
            var partner = row.Pair.Partner >= 0 && row.Pair.Partner < _viewerRows.Count ? _viewerRows[row.Pair.Partner] : null;
            if (partner is null) return row.Pair.Kind == PairKind.None ? row.BodyText : "! " + row.PairTip + "\n\n" + row.BodyText;
            var title = (row.Pair.Kind == PairKind.Request ? "응답 " : "요청 ") + partner.SxFy +
                        (partner.Time.Length > 0 ? " · " + partner.ShortTime : string.Empty) +
                        (row.Pair.Elapsed is null ? string.Empty : " · " + SecsPairs.Format(row.Pair.Elapsed.Value) + (row.Pair.Kind == PairKind.Request ? " 뒤" : " 앞"));
            return row.BodyText + "\n\n── " + title + " ──\n" + partner.BodyText;
        }

        // ───── 로그로 SMD 만들기 ─────

        private void OnMakeSmd(object sender, RoutedEventArgs e) => MakeSmdFromLog();

        /// <summary>읽어 둔 로그에서 SMD를 만들어 시뮬레이터 탭에 연다. 만들었으면 참.</summary>
        public bool MakeSmdFromLog()
        {
            if (_viewerEntries.Count == 0) return false;
            var result = SmdFromLog.Build(_viewerEntries, ViewerWriter(), _smd.Messages.Count > 0 ? _smd : null);
            if (result.File.Messages.Count == 0)
            {
                Notify(NoticeLevel.Warning, "SMD로 만들 메시지가 없다.", string.Join("\n", result.Notes.Take(8)));
                return false;
            }

            if (!ConfirmDiscardSmd()) return false;
            ShowSmd(result.File, null, dirty: true);
            Tabs.SelectedItem = SimulatorTab;
            var notes = result.Notes.Count <= 8 ? result.Notes : result.Notes.Take(8).Concat(new[] { "… 외 " + (result.Notes.Count - 8) + "건" });
            Notify(NoticeLevel.Success,
                "로그의 메시지 " + result.Used + "개에서 정의 " + result.File.Messages.Count + "개를 만들었다. 이름과 값을 확인하고 저장한다.",
                string.Join("\n", notes));
            return true;
        }
    }
}
