using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using NexaGEM.Abstractions;
using NexaOps.Common.Wpf;
using NexaSimulator.Secs;

namespace NexaSimulator.Desktop
{
    /// <summary>만들 메시지 한 줄.</summary>
    public sealed class ConvertRow : INotifyPropertyChanged
    {
        private bool _isPicked;

        internal ConvertRow(SmdMessage message, int count, SmdFile current)
        {
            Message = message;
            Count = count;
            var body = message.Body?.ToItem();
            var sender = message.Direction == "H->E" ? EquipmentRole.Host : message.Direction == "H<-E" ? EquipmentRole.Equipment : (EquipmentRole?)null;
            var (definition, differences) = SmdCheck.Find(current, message.Stream, message.Function, body, sender);
            if (definition is null)
            {
                State = "없음";
                Tone = "accent";
                Tip = "지금 SMD에 없는 메시지";
            }
            else if (differences.Count > 0)
            {
                State = "구조 다름";
                Tone = "warning";
                Tip = definition.Name + "\n" + string.Join("\n", differences.Take(8));
            }
            else
            {
                State = "있음";
                Tone = "none";
                Tip = "구조가 같은 정의: " + definition.Name;
            }

            // 이미 있는 것을 또 넣을 일은 드물다.
            _isPicked = definition is null || differences.Count > 0;
        }

        /// <inheritdoc />
        public event PropertyChangedEventHandler? PropertyChanged;

        public SmdMessage Message { get; }

        public string SxFy => Message.SxFyW;

        /// <summary>이름과 설명.</summary>
        public string Title => Message.Description.Length == 0 ? Message.Name : Message.Name + "  " + Message.Description;

        public string Direction => Message.Direction;

        /// <summary>이 정의로 합친 로그 건수.</summary>
        public int Count { get; }

        /// <summary>지금 SMD에 같은 것이 있는지.</summary>
        public string State { get; }

        public string Tone { get; }

        public string Tip { get; }

        public bool IsPicked
        {
            get => _isPicked;
            set
            {
                if (_isPicked == value) return;
                _isPicked = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsPicked)));
            }
        }
    }

    /// <summary>메시지 변환 창: 로그 글이나 파일을 읽어 만들 메시지를 보이고, 고른 것을 SMD에 넣는다.</summary>
    public partial class ConvertWindow : Window
    {
        /// <summary>파일이 이보다 길면 글 상자에는 앞부분만 보인다(변환은 전체를 한다).</summary>
        public const int ShownTextLimit = 200000;

        private const string LogFilter = "로그 파일 (*.log;*.txt)|*.log;*.txt|모든 파일 (*.*)|*.*";

        private readonly IReadOnlyList<LogFormat> _formats;
        private readonly SmdFile _current;
        private readonly DispatcherTimer _typing;

        /// <summary>형식을 바꾸면 다시 읽을 글. 이미 읽은 메시지를 넘겨받았으면 null.</summary>
        private string? _text;

        private IReadOnlyList<LogEntry> _entries = new LogEntry[0];
        private List<ConvertRow> _rows = new List<ConvertRow>();
        private bool _loading;

        /// <param name="formats">로그 형식(자동 포함).</param>
        /// <param name="current">지금 SMD. 이미 있는 메시지를 가려내고 이름을 가져온다.</param>
        /// <param name="writer">로그를 남긴 쪽의 처음 값.</param>
        public ConvertWindow(IReadOnlyList<LogFormat> formats, SmdFile current, EquipmentRole writer)
        {
            _formats = formats;
            _current = current;
            _typing = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _typing.Tick += (s, e) => ReadTyped();
            _loading = true;
            InitializeComponent();
            FormatBox.ItemsSource = formats;
            FormatBox.SelectedIndex = 0;
            WriterBox.SelectedIndex = writer == EquipmentRole.Host ? 1 : 0;
            _loading = false;
            SourceInitialized += (s, e) =>
            {
                ThemeManager.ApplyTitleBar(this);
                ScreenFit.Apply(this);
            };
            Loaded += (s, e) => LogBox.Focus();
            Closed += (s, e) => _typing.Stop();
            Build();
        }

        /// <summary>고른 메시지를 넣는 일. 둘째 값이 참이면 새 SMD로 연다. 거짓을 돌려주면 창을 닫지 않는다.</summary>
        public Func<IReadOnlyList<SmdMessage>, bool, bool>? Accept { get; set; }

        public IReadOnlyList<ConvertRow> Rows => _rows;

        /// <summary>글을 읽는다. 형식은 가장 잘 읽히는 것을 고른다.</summary>
        public void LoadText(string text, string? title = null)
        {
            _typing.Stop();
            _text = text;
            var file = SecsLog.Detect(text, _formats);
            _entries = file.Entries;
            _loading = true;
            FormatBox.SelectedItem = _formats.Contains(file.Format) ? file.Format : _formats[0];
            FormatBox.IsEnabled = true;
            _loading = false;
            ShowSource(text, title);
            Build();
        }

        /// <summary>로그 뷰어처럼 이미 읽은 메시지를 넘겨받는다. 글이 있으면 같이 보인다.</summary>
        public void LoadEntries(IReadOnlyList<LogEntry> entries, string title, string? text, LogFormat? format)
        {
            _typing.Stop();
            _text = text;
            _entries = entries;
            _loading = true;
            if (format is not null && _formats.Contains(format)) FormatBox.SelectedItem = format;
            FormatBox.IsEnabled = text is not null;
            _loading = false;
            ShowSource(text ?? string.Empty, title);
            Build();
        }

        /// <summary>파일을 읽는다. 읽지 못하면 까닭을 보이고 거짓을 돌려준다.</summary>
        public bool LoadFile(string path)
        {
            try
            {
                LoadText(SecsLog.ReadText(path), Path.GetFileName(path));
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                SummaryText.Text = "로그 파일 열기 실패: " + Path.GetFileName(path) + ". " + ex.Message;
                SummaryText.ToolTip = SummaryText.Text;
                return false;
            }
        }

        /// <summary>고른 메시지를 넣고 창을 닫는다. 넣지 않았으면 거짓.</summary>
        public bool Submit(bool asNewFile)
        {
            if (_typing.IsEnabled) ReadTyped();
            var picked = _rows.Where(r => r.IsPicked).Select(r => r.Message).ToList();
            if (picked.Count == 0 || Accept?.Invoke(picked, asNewFile) != true) return false;
            Close();
            return true;
        }

        private void ReadTyped()
        {
            _typing.Stop();
            LoadText(LogBox.Text);
        }

        private void ShowSource(string text, string? title)
        {
            var cut = text.Length > ShownTextLimit;
            var before = _loading;
            _loading = true;
            var shown = cut ? text.Substring(0, ShownTextLimit) : text;
            if (LogBox.Text != shown) LogBox.Text = shown;
            _loading = before;
            LogBox.IsReadOnly = cut; // 앞부분만 고치면 나머지가 사라진다.
            SourceText.Text = title is null ? string.Empty : cut ? title + " (앞부분만 표시, 변환은 전체)" : title;
            LogHint.Visibility = text.Length == 0 && title is null ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Build()
        {
            var writer = WriterBox.SelectedIndex == 1 ? EquipmentRole.Host : EquipmentRole.Equipment;
            var result = SmdFromLog.Build(_entries, writer, _current.Messages.Count > 0 ? _current : null);
            foreach (var row in _rows) row.PropertyChanged -= OnRowChanged;
            _rows = result.File.Messages.Select(m => new ConvertRow(m, result.CountOf(m), _current)).ToList();
            foreach (var row in _rows) row.PropertyChanged += OnRowChanged;
            RowGrid.ItemsSource = _rows;
            RowGrid.SelectedIndex = _rows.Count > 0 ? 0 : -1;
            BodyBox.Text = BodyOf(RowGrid.SelectedItem as ConvertRow);

            var nothing = _text is null ? _entries.Count == 0 : _text.Trim().Length == 0;
            EmptyText.Text = nothing ? "로그를 넣으면 여기에 표시." : "변환할 메시지 없음. S6F11 같은 표기가 있는 줄 필요.\n표기가 다른 로그는 로그 형식 변경.";
            EmptyText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            NotesText.Visibility = result.Notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            NotesText.Text = result.Notes.Count == 0 ? string.Empty : result.Notes[0] + (result.Notes.Count > 1 ? " 외 " + (result.Notes.Count - 1) + "건" : string.Empty);
            NotesText.ToolTip = result.Notes.Count > 1 ? string.Join("\n", result.Notes.Take(20)) : null;
            ShowPicked();
        }

        private static string BodyOf(ConvertRow? row)
        {
            var body = row?.Message.Body;
            if (row is null) return string.Empty;
            return body is null ? "본문 없음" : SmlText.Write(body.ToItem(), body);
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs e) => ShowPicked();

        private void ShowPicked()
        {
            var picked = _rows.Count(r => r.IsPicked);
            AddButton.IsEnabled = NewFileButton.IsEnabled = picked > 0;
            AddButtonText.Text = picked == 0 ? "지금 SMD에 추가" : "지금 SMD에 추가 (" + picked + "개)";
            AllBox.Visibility = _rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            AllBox.IsChecked = _rows.Count > 0 && picked == _rows.Count;
            SummaryText.Text = _rows.Count == 0 ? string.Empty : "로그 " + _entries.Count + "건에서 메시지 " + _rows.Count + "개, " + picked + "개 선택";
            SummaryText.ToolTip = null;
        }

        private void OnLogChanged(object sender, TextChangedEventArgs e)
        {
            if (_loading) return;
            LogHint.Visibility = LogBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _typing.Stop();
            _typing.Start();
        }

        private void OnFormatChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || _text is null || !(FormatBox.SelectedItem is LogFormat format)) return;
            _entries = SecsLog.Read(_text, format);
            Build();
        }

        private void OnWriterChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_loading) Build();
        }

        private void OnRowSelected(object sender, SelectionChangedEventArgs e) => BodyBox.Text = BodyOf(RowGrid.SelectedItem as ConvertRow);

        private void OnAllClicked(object sender, RoutedEventArgs e)
        {
            var pick = AllBox.IsChecked == true;
            foreach (var row in _rows) row.IsPicked = pick;
        }

        /// <summary>빈칸 키는 고른 줄을 한꺼번에 켜고 끈다.</summary>
        private void OnGridKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Space || RowGrid.SelectedItems.Count == 0) return;
            var selected = RowGrid.SelectedItems.Cast<ConvertRow>().ToList();
            var pick = !selected.All(r => r.IsPicked);
            foreach (var row in selected) row.IsPicked = pick;
            e.Handled = true;
        }

        private void OnOpenFile(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = LogFilter, Title = "로그 열기" };
            if (dialog.ShowDialog(this) == true) LoadFile(dialog.FileName);
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            if (!(e.Data.GetData(DataFormats.FileDrop) is string[] files) || files.Length == 0) return;
            LoadFile(files[0]);
            e.Handled = true;
        }

        private void OnAdd(object sender, RoutedEventArgs e) => Submit(asNewFile: false);

        private void OnNewFile(object sender, RoutedEventArgs e) => Submit(asNewFile: true);

        private void OnClose(object sender, RoutedEventArgs e) => Close();
    }
}
