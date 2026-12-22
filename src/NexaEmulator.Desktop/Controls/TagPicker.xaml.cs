using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;

namespace NexaEmulator.Desktop.Controls
{
    /// <summary>
    /// 태그(블록)나 항목 이름을 치거나 목록에서 고르는 칸. 치면 바로 거르고, 목록에 없는 글도 그대로 받는다({$변수}처럼).
    /// 키: 치면 열림, ↑↓, Enter 고르기, Esc 닫기, Ctrl+Space 모두 보기.
    /// 값(<see cref="Text"/>)은 고르거나 칸을 떠나거나 Enter를 누를 때 바뀐다.
    /// </summary>
    public partial class TagPicker : UserControl
    {
        public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
            nameof(Text), typeof(string), typeof(TagPicker),
            new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((TagPicker)d).ShowText()));

        /// <summary>이름을 고를 태그 목록을 주는 함수. 목록을 열 때마다 부른다.</summary>
        public static readonly DependencyProperty CatalogSourceProperty = DependencyProperty.Register(
            nameof(CatalogSource), typeof(Func<TagCatalog?>), typeof(TagPicker), new PropertyMetadata(null));

        /// <summary>항목 칸이면 항목을 고를 블록 이름을 주는 함수. 태그 칸이면 null.</summary>
        public static readonly DependencyProperty BlockSourceProperty = DependencyProperty.Register(
            nameof(BlockSource), typeof(Func<string>), typeof(TagPicker), new PropertyMetadata(null, (d, e) => ((TagPicker)d).ShowHint()));

        /// <summary>빈 칸에 보일 글. 없으면 무엇으로 찾을 수 있는지 보인다.</summary>
        public static readonly DependencyProperty HintProperty = DependencyProperty.Register(
            nameof(Hint), typeof(string), typeof(TagPicker), new PropertyMetadata(null, (d, e) => ((TagPicker)d).ShowHint()));

        public static readonly DependencyProperty ErrorTextProperty = DependencyProperty.Register(
            nameof(ErrorText), typeof(string), typeof(TagPicker), new PropertyMetadata(null));

        /// <summary>목록에서 한 줄을 골랐다(<see cref="Text"/>를 바꾼 뒤). 항목 줄이면 항목 칸도 채울 수 있다.</summary>
        public static readonly RoutedEvent PickedEvent = EventManager.RegisterRoutedEvent(
            "Picked", RoutingStrategy.Bubble, typeof(EventHandler<TagPickedEventArgs>), typeof(TagPicker));

        /// <summary>고르거나 칸을 떠나 값이 정해졌다(바뀌지 않았어도).</summary>
        public static readonly RoutedEvent CommittedEvent = EventManager.RegisterRoutedEvent(
            "Committed", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(TagPicker));

        private bool _showing;

        public TagPicker()
        {
            InitializeComponent();
            ShowHint();
            Unloaded += (s, e) => List.IsOpen = false;
            IsVisibleChanged += (s, e) => List.IsOpen = false;
            // 포커스를 받지 않는 빈 곳을 누르거나 창을 옮겨도 목록이 떠 있지 않게 한다.
            List.Opened += (s, e) => WatchWindow(true);
            List.Closed += (s, e) => WatchWindow(false);
            Loaded += (s, e) => AutomationProperties.SetName(Box, AutomationProperties.GetName(this));
        }

        private Window? _watched;

        private void WatchWindow(bool open)
        {
            if (_watched != null)
            {
                _watched.PreviewMouseDown -= OnWindowMouseDown;
                _watched.PreviewMouseWheel -= OnWindowMouseWheel;
                _watched.LocationChanged -= OnWindowMoved;
                _watched.SizeChanged -= OnWindowMoved;
            }

            _watched = open ? Window.GetWindow(this) : null;
            if (_watched is null) return;
            _watched.PreviewMouseDown += OnWindowMouseDown;
            _watched.PreviewMouseWheel += OnWindowMouseWheel;
            _watched.LocationChanged += OnWindowMoved;
            _watched.SizeChanged += OnWindowMoved;
        }

        private void OnWindowMouseDown(object sender, MouseButtonEventArgs e) => CloseUnlessInside();

        private void OnWindowMouseWheel(object sender, MouseWheelEventArgs e) => CloseUnlessInside();

        private void OnWindowMoved(object? sender, EventArgs e) => List.IsOpen = false;

        private void CloseUnlessInside()
        {
            if (!IsMouseOver && !List.Child.IsMouseOver) List.IsOpen = false;
        }

        public event EventHandler<TagPickedEventArgs> Picked
        {
            add => AddHandler(PickedEvent, value);
            remove => RemoveHandler(PickedEvent, value);
        }

        public event RoutedEventHandler Committed
        {
            add => AddHandler(CommittedEvent, value);
            remove => RemoveHandler(CommittedEvent, value);
        }

        public string Text
        {
            get => (string)GetValue(TextProperty);
            set => SetValue(TextProperty, value ?? string.Empty);
        }

        public Func<TagCatalog?>? CatalogSource
        {
            get => (Func<TagCatalog?>?)GetValue(CatalogSourceProperty);
            set => SetValue(CatalogSourceProperty, value);
        }

        public Func<string>? BlockSource
        {
            get => (Func<string>?)GetValue(BlockSourceProperty);
            set => SetValue(BlockSourceProperty, value);
        }

        public string? Hint
        {
            get => (string?)GetValue(HintProperty);
            set => SetValue(HintProperty, value);
        }

        public string? ErrorText
        {
            get => (string?)GetValue(ErrorTextProperty);
            set => SetValue(ErrorTextProperty, value);
        }

        public bool IsOpen => List.IsOpen;

        /// <summary>지금 목록의 줄(시험용).</summary>
        public IReadOnlyList<TagMatch> Matches => (Rows.ItemsSource as IReadOnlyList<TagMatch>) ?? Array.Empty<TagMatch>();

        /// <summary>글 상자.</summary>
        public TextBox Input => Box;

        /// <summary>포커스가 있는 글 상자가 태그 칸 안의 것이면 친 글을 값에 넣는다(저장 단추를 바로 누른 경우).</summary>
        public static bool CommitFocused(DependencyObject? focused)
        {
            for (var at = focused; at != null; at = VisualTreeHelper.GetParent(at))
            {
                if (!(at is TagPicker picker)) continue;
                picker.Commit();
                return true;
            }

            return false;
        }

        /// <summary>친 글을 값에 넣고 목록을 닫는다.</summary>
        public void Commit()
        {
            List.IsOpen = false;
            SetText(Box.Text.Trim());
            RaiseEvent(new RoutedEventArgs(CommittedEvent, this));
        }

        /// <summary>목록을 연다. <paramref name="filter"/>가 false면 친 글과 관계없이 모두 보인다.</summary>
        public void Open(bool filter)
        {
            var catalog = CatalogSource?.Invoke();
            var text = filter ? Box.Text : string.Empty;
            IReadOnlyList<TagMatch> rows = Array.Empty<TagMatch>();
            string empty;
            if (catalog is null)
            {
                empty = "MAP을 읽지 못해 고를 이름이 없다. 직접 칠 수는 있다.";
            }
            else if (BlockSource is null)
            {
                rows = TagSearch.Find(catalog, text);
                empty = "맞는 태그가 없다.";
            }
            else
            {
                var tag = BlockSource();
                var block = NameTemplate.FindBlocks(tag, catalog).FirstOrDefault(); // 이름에 변수가 있으면 맞는 첫 블록의 항목을 보인다
                if (block != null) rows = TagSearch.FindItems(catalog, block, text);
                empty = block is null ? (tag.Length == 0 ? "태그를 먼저 고른다." : (NameTemplate.HasVariables(tag) ? "'" + tag + "'에 맞는 블록이 MAP에 없어 고를 항목이 없다." : "블록 " + tag + "이 MAP에 없어 고를 항목이 없다.")) : "블록 " + block.Name + "에 맞는 항목이 없다.";
            }

            Rows.ItemsSource = rows;
            EmptyText.Text = empty;
            EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Rows.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            // 친 글이 있으면 첫 줄을, 모두 볼 때는 지금 값의 줄을 고른다.
            Rows.SelectedIndex = rows.Count == 0 ? -1 : filter ? 0 : Math.Max(-1, IndexOfText(rows));
            List.IsOpen = true;
            if (Rows.SelectedItem != null) Rows.ScrollIntoView(Rows.SelectedItem);
        }

        private int IndexOfText(IReadOnlyList<TagMatch> rows)
        {
            for (var i = 0; i < rows.Count; i++)
                if (string.Equals(BlockSource is null ? rows[i].Name : rows[i].Item?.Name, Box.Text.Trim(), StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>빈 칸에 무엇으로 찾을 수 있는지 보인다.</summary>
        private void ShowHint()
        {
            HintText.Text = !string.IsNullOrEmpty(Hint) ? Hint : BlockSource is null ? "이름·항목·주소로 찾기" : "항목·주소로 찾기";
            HintText.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowText()
        {
            if (Box is null || Box.Text == Text) return;
            _showing = true;
            Box.Text = Text;
            _showing = false;
        }

        private void SetText(string text)
        {
            if (Text != text) SetCurrentValue(TextProperty, text);
            ShowText();
        }

        private void Pick(TagMatch match)
        {
            List.IsOpen = false;
            SetText(BlockSource is null ? match.Tag : match.Item!.Name);
            Box.CaretIndex = Box.Text.Length;
            RaiseEvent(new TagPickedEventArgs(PickedEvent, this, match));
            RaiseEvent(new RoutedEventArgs(CommittedEvent, this));
        }

        private void OnBoxTextChanged(object sender, TextChangedEventArgs e)
        {
            ShowHint();
            if (_showing || !Box.IsKeyboardFocusWithin) return;
            if (Box.Text.Trim().Length == 0) List.IsOpen = false;
            else Open(true);
        }

        private void OnBoxKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Space when Keyboard.Modifiers == ModifierKeys.Control:
                    Open(false);
                    break;
                case Key.Down:
                case Key.Up:
                    if (!List.IsOpen) Open(false);
                    else if (Rows.Items.Count > 0)
                    {
                        Rows.SelectedIndex = Math.Max(0, Math.Min(Rows.Items.Count - 1, Rows.SelectedIndex + (e.Key == Key.Down ? 1 : -1)));
                        Rows.ScrollIntoView(Rows.SelectedItem);
                    }

                    break;
                case Key.Enter:
                    if (List.IsOpen && Rows.SelectedItem is TagMatch match) Pick(match);
                    else Commit();
                    break;
                case Key.Escape when List.IsOpen:
                    List.IsOpen = false;
                    break;
                default:
                    return;
            }

            e.Handled = true;
        }

        private void OnBoxLostFocus(object sender, KeyboardFocusChangedEventArgs e) => Commit();

        private void OnOpenClick(object sender, RoutedEventArgs e)
        {
            Box.Focus();
            Box.SelectAll(); // 바로 치면 지금 이름에 덧붙지 않고 새로 찾는다
            if (List.IsOpen) List.IsOpen = false;
            else Open(false);
        }

        private void OnRowPressed(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.DataContext is TagMatch match)
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => Pick(match)));
        }
    }

    public sealed class TagPickedEventArgs : RoutedEventArgs
    {
        public TagPickedEventArgs(RoutedEvent routedEvent, object source, TagMatch match) : base(routedEvent, source)
        {
            Match = match;
        }

        public TagMatch Match { get; }

        protected override void InvokeEventHandler(Delegate genericHandler, object genericTarget) =>
            ((EventHandler<TagPickedEventArgs>)genericHandler)(genericTarget, this);
    }
}
