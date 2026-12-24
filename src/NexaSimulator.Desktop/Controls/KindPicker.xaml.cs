using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using NexaSimulator.Secs;

namespace NexaSimulator.Desktop.Controls
{
    /// <summary>
    /// 메시지 종류(Stream·Function)를 이름이나 번호로 고르는 칸. 치면 바로 거르고, 목록에 없는 종류도 S99F1처럼 적으면 받는다.
    /// 키: 치면 열림, ↑↓, Enter 고르기, Esc 닫고 되돌리기, Ctrl+Space 모두 보기.
    /// </summary>
    public partial class KindPicker : UserControl
    {
        private bool _showing;
        private byte _stream;
        private byte _function;
        private Window? _watched;

        public KindPicker()
        {
            InitializeComponent();
            Unloaded += (s, e) => List.IsOpen = false;
            IsVisibleChanged += (s, e) => List.IsOpen = false;
            List.Opened += (s, e) => WatchWindow(true);
            List.Closed += (s, e) => WatchWindow(false);
            Loaded += (s, e) => AutomationProperties.SetName(Box, AutomationProperties.GetName(this));
        }

        /// <summary>종류가 바뀌었거나, 목록에서 줄을 골랐다(지금과 같은 종류여도).</summary>
        public event EventHandler? KindChanged;

        /// <summary>적은 글을 종류로 읽지 못했다.</summary>
        public event EventHandler? KindRejected;

        public byte Stream => _stream;

        public byte Function => _function;

        public bool IsOpen => List.IsOpen;

        /// <summary>글 상자.</summary>
        public TextBox Input => Box;

        /// <summary>지금 목록의 줄.</summary>
        public IReadOnlyList<SecsKind> Matches => (Rows.ItemsSource as IReadOnlyList<SecsKind>) ?? Array.Empty<SecsKind>();

        /// <summary>종류를 보인다. 알리지는 않는다.</summary>
        public void Show(byte stream, byte function)
        {
            _stream = stream;
            _function = function;
            ShowText();
        }

        /// <summary>적은 글을 읽어 정하고 목록을 닫는다. 읽지 못하면 글을 남기고 거짓을 돌려준다.</summary>
        public bool Commit()
        {
            List.IsOpen = false;
            if (!SecsKinds.TryParse(Box.Text, out var stream, out var function))
            {
                KindRejected?.Invoke(this, EventArgs.Empty);
                return false;
            }

            Set(stream, function, picked: false);
            return true;
        }

        /// <summary>목록을 연다. <paramref name="filter"/>가 false면 적은 글과 관계없이 모두 보인다.</summary>
        public void Open(bool filter)
        {
            var rows = SecsKinds.Search(filter ? Box.Text : string.Empty);
            Rows.ItemsSource = rows;
            var typed = SecsKinds.TryParse(Box.Text, out var stream, out var function);
            EmptyText.Text = typed ? "목록에 없는 종류. Enter로 그대로 사용." : "맞는 종류 없음. 번호로 적으려면 S99F1처럼 입력.";
            EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Rows.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            // 번호를 다 적었으면 똑같은 줄만 고른다. S16F1을 적었는데 Enter가 S16F11을 고르면 안 된다.
            Rows.SelectedItem = typed ? SecsKinds.Find(stream, function) : null;
            if (Rows.SelectedItem is null && !typed && rows.Count > 0) Rows.SelectedIndex = 0;
            List.IsOpen = true;
            if (Rows.SelectedItem != null) Rows.ScrollIntoView(Rows.SelectedItem);
        }

        private void Set(byte stream, byte function, bool picked)
        {
            var changed = picked || stream != _stream || function != _function;
            Show(stream, function);
            if (changed) KindChanged?.Invoke(this, EventArgs.Empty);
        }

        private void Pick(SecsKind kind)
        {
            List.IsOpen = false;
            Set(kind.Stream, kind.Function, picked: true);
            Box.SelectAll();
        }

        private void ShowText()
        {
            _showing = true;
            Box.Text = SecsKinds.Describe(_stream, _function);
            _showing = false;
        }

        private void OnBoxTextChanged(object sender, TextChangedEventArgs e)
        {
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
                case Key.Enter when Keyboard.Modifiers == ModifierKeys.None:
                    if (List.IsOpen && Rows.SelectedItem is SecsKind kind) Pick(kind);
                    else Commit();
                    break;
                case Key.Escape:
                    List.IsOpen = false;
                    ShowText();
                    Box.SelectAll();
                    break;
                default:
                    return;
            }

            e.Handled = true;
        }

        // 바로 치면 지금 글에 덧붙지 않고 새로 찾는다.
        private void OnBoxGotFocus(object sender, KeyboardFocusChangedEventArgs e) => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(Box.SelectAll));

        private void OnBoxLostFocus(object sender, KeyboardFocusChangedEventArgs e) => Commit();

        private void OnOpenClick(object sender, RoutedEventArgs e)
        {
            Box.Focus();
            if (List.IsOpen) List.IsOpen = false;
            else Open(false);
        }

        private void OnRowPressed(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.DataContext is SecsKind kind)
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => Pick(kind)));
        }

        /// <summary>포커스를 받지 않는 빈 곳을 누르거나 창을 옮겨도 목록이 떠 있지 않게 한다.</summary>
        private void WatchWindow(bool open)
        {
            if (_watched != null)
            {
                _watched.PreviewMouseDown -= OnWindowMouse;
                _watched.PreviewMouseWheel -= OnWindowMouse;
                _watched.LocationChanged -= OnWindowMoved;
                _watched.SizeChanged -= OnWindowMoved;
            }

            _watched = open ? Window.GetWindow(this) : null;
            if (_watched is null) return;
            _watched.PreviewMouseDown += OnWindowMouse;
            _watched.PreviewMouseWheel += OnWindowMouse;
            _watched.LocationChanged += OnWindowMoved;
            _watched.SizeChanged += OnWindowMoved;
        }

        private void OnWindowMouse(object sender, MouseEventArgs e)
        {
            if (!IsMouseOver && !List.Child.IsMouseOver) List.IsOpen = false;
        }

        private void OnWindowMoved(object? sender, EventArgs e) => List.IsOpen = false;
    }
}
