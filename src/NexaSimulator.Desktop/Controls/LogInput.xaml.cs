using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using NexaGEM.Abstractions;
using NexaSimulator.Secs;

namespace NexaSimulator.Desktop.Controls
{
    /// <summary>로그 글이나 파일을 받아 메시지로 읽는 칸. 읽은 것이 바뀌면 <see cref="Changed"/>로 알린다.</summary>
    public partial class LogInput : UserControl
    {
        /// <summary>파일이 이보다 길면 글 상자에는 앞부분만 보인다(읽는 것은 전체다).</summary>
        public const int ShownTextLimit = 200000;

        private const string LogFilter = "로그 파일 (*.log;*.txt)|*.log;*.txt|모든 파일 (*.*)|*.*";

        private readonly DispatcherTimer _typing;
        private IReadOnlyList<LogFormat> _formats = new LogFormat[0];

        /// <summary>형식을 바꾸면 다시 읽을 글. 이미 읽은 메시지를 넘겨받았으면 null.</summary>
        private string? _text;

        private bool _cut;
        private bool _locked;
        private bool _loading;

        public LogInput()
        {
            _typing = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _typing.Tick += (s, e) => ReadTyped();
            InitializeComponent();
        }

        /// <summary>읽은 메시지나 로그를 남긴 쪽이 바뀌었다.</summary>
        public event Action? Changed;

        /// <summary>파일을 열지 못했다. 값은 화면에 보일 까닭이다.</summary>
        public event Action<string>? Failed;

        public IReadOnlyList<LogEntry> Entries { get; private set; } = new LogEntry[0];

        /// <summary>로그를 남긴 쪽.</summary>
        public EquipmentRole Writer => WriterBox.SelectedIndex == 1 ? EquipmentRole.Host : EquipmentRole.Equipment;

        /// <summary>넣은 로그가 없는지.</summary>
        public bool IsEmpty => _text is null ? Entries.Count == 0 : _text.Trim().Length == 0;

        /// <summary>참이면 로그를 바꿀 수 없다(보내는 동안).</summary>
        public bool IsLocked
        {
            get => _locked;
            set
            {
                _locked = value;
                OpenFileButton.IsEnabled = WriterBox.IsEnabled = !value;
                ShowEditable();
            }
        }

        /// <param name="formats">로그 형식(자동 포함).</param>
        /// <param name="writer">로그를 남긴 쪽의 처음 값.</param>
        public void Setup(IReadOnlyList<LogFormat> formats, EquipmentRole writer)
        {
            _loading = true;
            _formats = formats;
            FormatBox.ItemsSource = formats;
            FormatBox.SelectedIndex = 0;
            WriterBox.SelectedIndex = writer == EquipmentRole.Host ? 1 : 0;
            _loading = false;
        }

        public void FocusText() => LogBox.Focus();

        /// <summary>글을 읽는다. 형식은 가장 잘 읽히는 것을 고른다.</summary>
        public void LoadText(string text, string? title = null)
        {
            _typing.Stop();
            _text = text;
            var file = SecsLog.Detect(text, _formats);
            Entries = file.Entries;
            _loading = true;
            FormatBox.SelectedItem = _formats.Contains(file.Format) ? file.Format : _formats[0];
            _loading = false;
            ShowSource(text, title);
            Changed?.Invoke();
        }

        /// <summary>로그 뷰어처럼 이미 읽은 메시지를 넘겨받는다. 글이 있으면 같이 보인다.</summary>
        public void LoadEntries(IReadOnlyList<LogEntry> entries, string title, string? text, LogFormat? format, EquipmentRole? writer = null)
        {
            _typing.Stop();
            _text = text;
            Entries = entries;
            _loading = true;
            if (format is not null && _formats.Contains(format)) FormatBox.SelectedItem = format;
            if (writer is not null) WriterBox.SelectedIndex = writer == EquipmentRole.Host ? 1 : 0;
            _loading = false;
            ShowSource(text ?? string.Empty, title);
            Changed?.Invoke();
        }

        /// <summary>파일을 읽는다. 읽지 못하면 까닭을 알리고 거짓을 돌려준다.</summary>
        public bool LoadFile(string path)
        {
            try
            {
                LoadText(SecsLog.ReadText(path), Path.GetFileName(path));
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Failed?.Invoke("로그 파일 열기 실패: " + Path.GetFileName(path) + ". " + ex.Message);
                return false;
            }
        }

        /// <summary>방금 적어서 아직 읽지 않은 글이 있으면 지금 읽는다.</summary>
        public void Flush()
        {
            if (_typing.IsEnabled) ReadTyped();
        }

        /// <summary>창을 닫을 때 부른다.</summary>
        public void Stop() => _typing.Stop();

        /// <summary>창 어디에 놓아도 받도록 창의 끌기 사건을 넘겨받는다.</summary>
        public void TakeDragOver(DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            e.Effects = _locked ? DragDropEffects.None : DragDropEffects.Copy;
            e.Handled = true;
        }

        public void TakeDrop(DragEventArgs e)
        {
            if (!(e.Data.GetData(DataFormats.FileDrop) is string[] files) || files.Length == 0) return;
            e.Handled = true;
            if (!_locked) LoadFile(files[0]);
        }

        private void ReadTyped()
        {
            _typing.Stop();
            LoadText(LogBox.Text);
        }

        private void ShowSource(string text, string? title)
        {
            _cut = text.Length > ShownTextLimit;
            _loading = true;
            var shown = _cut ? text.Substring(0, ShownTextLimit) : text;
            if (LogBox.Text != shown) LogBox.Text = shown;
            _loading = false;
            SourceText.Text = title is null ? string.Empty : _cut ? title + " (앞부분만 표시, 읽기는 전체)" : title;
            LogHint.Visibility = text.Length == 0 && title is null ? Visibility.Visible : Visibility.Collapsed;
            ShowEditable();
        }

        private void ShowEditable()
        {
            LogBox.IsReadOnly = _locked || _cut; // 앞부분만 고치면 나머지가 사라진다.
            FormatBox.IsEnabled = !_locked && (_text is not null || Entries.Count == 0);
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
            Entries = SecsLog.Read(_text, format);
            Changed?.Invoke();
        }

        private void OnWriterChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_loading) Changed?.Invoke();
        }

        private void OnOpenFile(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = LogFilter, Title = "로그 열기" };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true) LoadFile(dialog.FileName);
        }
    }
}
