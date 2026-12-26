using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
        private readonly SmdFile _current;
        private List<ConvertRow> _rows = new List<ConvertRow>();

        /// <param name="formats">로그 형식(자동 포함).</param>
        /// <param name="current">지금 SMD. 이미 있는 메시지를 가려내고 이름을 가져온다.</param>
        /// <param name="writer">로그를 남긴 쪽의 처음 값.</param>
        public ConvertWindow(IReadOnlyList<LogFormat> formats, SmdFile current, EquipmentRole writer)
        {
            _current = current;
            InitializeComponent();
            Input.Setup(formats, writer);
            Input.Changed += Build;
            Input.Failed += text => SummaryText.ToolTip = SummaryText.Text = text;
            SourceInitialized += (s, e) =>
            {
                ThemeManager.ApplyTitleBar(this);
                ScreenFit.Apply(this);
            };
            Loaded += (s, e) => Input.FocusText();
            Closed += (s, e) => Input.Stop();
            Build();
        }

        /// <summary>고른 메시지를 넣는 일. 둘째 값이 참이면 새 SMD로 연다. 거짓을 돌려주면 창을 닫지 않는다.</summary>
        public Func<IReadOnlyList<SmdMessage>, bool, bool>? Accept { get; set; }

        public IReadOnlyList<ConvertRow> Rows => _rows;

        /// <summary>글을 읽는다. 형식은 가장 잘 읽히는 것을 고른다.</summary>
        public void LoadText(string text, string? title = null) => Input.LoadText(text, title);

        /// <summary>파일을 읽는다. 읽지 못하면 까닭을 보이고 거짓을 돌려준다.</summary>
        public bool LoadFile(string path) => Input.LoadFile(path);

        /// <summary>고른 메시지를 넣고 창을 닫는다. 넣지 않았으면 거짓.</summary>
        public bool Submit(bool asNewFile)
        {
            Input.Flush();
            var picked = _rows.Where(r => r.IsPicked).Select(r => r.Message).ToList();
            if (picked.Count == 0 || Accept?.Invoke(picked, asNewFile) != true) return false;
            Close();
            return true;
        }

        private void Build()
        {
            var result = SmdFromLog.Build(Input.Entries, Input.Writer, _current.Messages.Count > 0 ? _current : null);
            foreach (var row in _rows) row.PropertyChanged -= OnRowChanged;
            _rows = result.File.Messages.Select(m => new ConvertRow(m, result.CountOf(m), _current)).ToList();
            foreach (var row in _rows) row.PropertyChanged += OnRowChanged;
            RowGrid.ItemsSource = _rows;
            RowGrid.SelectedIndex = _rows.Count > 0 ? 0 : -1;
            BodyBox.Text = BodyOf(RowGrid.SelectedItem as ConvertRow);

            EmptyText.Text = Input.IsEmpty ? "로그를 넣으면 여기에 표시." : "변환할 메시지 없음. S6F11 같은 표기가 있는 줄 필요.\n표기가 다른 로그는 로그 형식 변경.";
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
            SummaryText.Text = _rows.Count == 0 ? string.Empty : "로그 " + Input.Entries.Count + "건에서 메시지 " + _rows.Count + "개, " + picked + "개 선택";
            SummaryText.ToolTip = null;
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

        private void OnDragOver(object sender, DragEventArgs e) => Input.TakeDragOver(e);

        private void OnDrop(object sender, DragEventArgs e) => Input.TakeDrop(e);

        private void OnAdd(object sender, RoutedEventArgs e) => Submit(asNewFile: false);

        private void OnNewFile(object sender, RoutedEventArgs e) => Submit(asNewFile: true);

        private void OnClose(object sender, RoutedEventArgs e) => Close();
    }
}
