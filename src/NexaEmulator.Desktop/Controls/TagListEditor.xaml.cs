using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;

namespace NexaEmulator.Desktop.Controls
{
    /// <summary>
    /// 함께 볼 조건·쓸 값·읽을 값 목록을 줄마다 [태그][항목][비교][값] 칸으로 고치는 표. "글로 보기"로 원래 글을 바로 고칠 수도 있다.
    /// 값(<see cref="Text"/>)은 늘 파일에 적는 글이다. 고치지 않은 줄은 적혀 있던 글 그대로 둔다.
    /// </summary>
    public partial class TagListEditor : UserControl
    {
        public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
            nameof(Text), typeof(string), typeof(TagListEditor),
            new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((TagListEditor)d).OnTextSet()));

        public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
            nameof(Kind), typeof(ListKind), typeof(TagListEditor), new PropertyMetadata(ListKind.Conditions, (d, e) => ((TagListEditor)d).Load()));

        /// <summary>쓸 값에서 항목만 적은 줄이 쓰는 노드의 태그.</summary>
        public static readonly DependencyProperty NodeTagProperty = DependencyProperty.Register(
            nameof(NodeTag), typeof(string), typeof(TagListEditor), new PropertyMetadata(string.Empty, (d, e) => ((TagListEditor)d).OnNodeTagSet()));

        public static readonly DependencyProperty CatalogSourceProperty = DependencyProperty.Register(
            nameof(CatalogSource), typeof(Func<TagCatalog?>), typeof(TagListEditor), new PropertyMetadata(null));

        public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
            nameof(Label), typeof(string), typeof(TagListEditor), new PropertyMetadata(string.Empty));

        /// <summary>이름 위의 풍선 도움말(적는 법).</summary>
        public static readonly DependencyProperty HelpProperty = DependencyProperty.Register(
            nameof(Help), typeof(string), typeof(TagListEditor), new PropertyMetadata(null));

        /// <summary>화면에서 고쳐 <see cref="Text"/>가 바뀌었다.</summary>
        public static readonly RoutedEvent EditedEvent = EventManager.RegisterRoutedEvent(
            "Edited", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(TagListEditor));

        /// <summary>글로 보기를 고른 사람에게는 다른 노드에서도 글로 보인다(프로그램을 끌 때까지).</summary>
        private static bool s_preferText;

        /// <summary>줄이 이보다 많으면 글로 먼저 보인다. 표는 줄마다 칸이 여럿이라 노드를 고를 때마다 눈에 띄게 멈춘다.</summary>
        public const int MaxTableRows = 40;

        private bool _tableAnyway;
        private bool _writing;
        private bool _loading;
        private bool _asText;

        public TagListEditor()
        {
            InitializeComponent();
            Items.ItemsSource = Rows;
            Load();
            Loaded += (s, e) => AutomationProperties.SetName(RawBox, AutomationProperties.GetName(this));
        }

        public event RoutedEventHandler Edited
        {
            add => AddHandler(EditedEvent, value);
            remove => RemoveHandler(EditedEvent, value);
        }

        public string Text
        {
            get => (string)GetValue(TextProperty);
            set => SetValue(TextProperty, value ?? string.Empty);
        }

        public ListKind Kind
        {
            get => (ListKind)GetValue(KindProperty);
            set => SetValue(KindProperty, value);
        }

        public string NodeTag
        {
            get => (string)GetValue(NodeTagProperty);
            set => SetValue(NodeTagProperty, value ?? string.Empty);
        }

        public Func<TagCatalog?>? CatalogSource
        {
            get => (Func<TagCatalog?>?)GetValue(CatalogSourceProperty);
            set => SetValue(CatalogSourceProperty, value);
        }

        public string Label
        {
            get => (string)GetValue(LabelProperty);
            set => SetValue(LabelProperty, value);
        }

        public string? Help
        {
            get => (string?)GetValue(HelpProperty);
            set => SetValue(HelpProperty, value);
        }

        /// <summary>표의 줄. 아무것도 적지 않은 새 줄도 들어 있다.</summary>
        public ObservableCollection<TagListRow> Rows { get; } = new ObservableCollection<TagListRow>();

        /// <summary>표가 아니라 글로 보이는지.</summary>
        public bool ShowsText => _asText;

        // ── 글 → 표

        private void OnTextSet()
        {
            if (_writing) return;
            // 저장하는 쪽이 앞뒤 빈칸만 다듬어 돌려준 글이면 표를 그대로 둔다(고치던 칸을 지킨다).
            if (!_asText && Rows.Count > 0 && Rows.All(r => !r.HasError) && ListText.Same(Text, Write())) return;
            Load();
        }

        private void OnNodeTagSet()
        {
            if (Kind == ListKind.Writes) Load();
        }

        private void Load()
        {
            if (Items is null) return;
            _loading = true;
            try
            {
                foreach (var row in Rows) row.PropertyChanged -= OnRowChanged;
                Rows.Clear();
                string? note = null;
                try
                {
                    var lines = ListText.Parse(Kind, Text, NodeTag);
                    if (lines.Count > MaxTableRows && !_tableAnyway) note = "줄이 " + lines.Count + "개라 글로 보인다.";
                    else if (!s_preferText)
                        foreach (var line in lines) Rows.Add(NewRow(line));
                }
                catch (FormatException ex)
                {
                    note = "표로 보려면 먼저 글을 고친다: " + ex.Message;
                }

                ShowMode(s_preferText || note != null, note);
            }
            finally
            {
                _loading = false;
            }
        }

        private TagListRow NewRow(ListLine line)
        {
            var row = new TagListRow(Kind, line, () => CatalogSource?.Invoke(), () => (NodeTag ?? string.Empty).Trim());
            row.PropertyChanged += OnRowChanged;
            return row;
        }

        private void ShowMode(bool asText, string? note)
        {
            _asText = asText;
            TablePanel.Visibility = asText ? Visibility.Collapsed : Visibility.Visible;
            TextPanel.Visibility = asText ? Visibility.Visible : Visibility.Collapsed;
            NoteText.Text = note ?? string.Empty;
            NoteText.Visibility = note is null ? Visibility.Collapsed : Visibility.Visible;
            ModeButton.Content = asText ? "표로 보기" : "글로 보기";
            AddButton.Content = Kind == ListKind.Conditions ? "+ 조건" : Kind == ListKind.Writes ? "+ 쓸 값" : "+ 읽을 값";
        }

        private void OnToggleMode(object sender, RoutedEventArgs e)
        {
            RawBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            s_preferText = !_asText;
            _tableAnyway = _asText;
            Load();
        }

        // ── 표 → 글

        private string Write() => ListText.Format(Kind, Rows.Select(r => r.ToLine()), Text);

        /// <summary>표의 내용을 글로 적는다. 적을 수 없는 줄이 하나라도 있으면 그 줄에 이유를 보이고 글은 앞 내용 그대로 둔다.</summary>
        private void Save()
        {
            if (_loading) return;
            foreach (var row in Rows) row.Error = ListText.Problem(Kind, row.ToLine(), NodeTag);
            if (Rows.Any(r => r.HasError)) return;
            var text = Write();
            if (ListText.Same(text, Text)) return;
            _writing = true;
            try
            {
                SetCurrentValue(TextProperty, text);
            }
            finally
            {
                _writing = false;
            }

            RaiseEvent(new RoutedEventArgs(EditedEvent, this));
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
        {
            // 태그와 항목은 고르기가 끝난 뒤(Committed) 한 번에 적는다. 되돌리기도 한 번이 된다.
            if (e.PropertyName == nameof(TagListRow.Value) || e.PropertyName == nameof(TagListRow.Op) || e.PropertyName == nameof(TagListRow.Variable)) Save();
        }

        private void OnCellPicked(object sender, TagPickedEventArgs e)
        {
            e.Handled = true;
            if (!((e.OriginalSource as FrameworkElement)?.DataContext is TagListRow row)) return;
            _loading = true;
            try
            {
                row.Pick(e.Match, ofItem: (e.OriginalSource as TagPicker)?.BlockSource != null);
            }
            finally
            {
                _loading = false;
            }
        }

        private void OnCellCommitted(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            Save();
        }

        private static TagListRow? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as TagListRow;

        private void OnAdd(object sender, RoutedEventArgs e)
        {
            var row = NewRow(new ListLine());
            Rows.Add(row);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (Items.ItemContainerGenerator.ContainerFromItem(row) is ContentPresenter container && container.ContentTemplate?.FindName("TagBox", container) is TagPicker picker)
                {
                    picker.Input.Focus();
                    container.BringIntoView();
                }
            }));
        }

        private void OnRemove(object sender, RoutedEventArgs e)
        {
            if (!(RowOf(sender) is TagListRow row)) return;
            row.PropertyChanged -= OnRowChanged;
            Rows.Remove(row);
            Save();
        }

        private void OnMoveUp(object sender, RoutedEventArgs e) => Move(sender, -1);

        private void OnMoveDown(object sender, RoutedEventArgs e) => Move(sender, 1);

        private void Move(object sender, int by)
        {
            if (!(RowOf(sender) is TagListRow row)) return;
            var from = Rows.IndexOf(row);
            var to = from + by;
            if (from < 0 || to < 0 || to >= Rows.Count) return;
            Rows.Move(from, to);
            Save();
        }
    }
}
