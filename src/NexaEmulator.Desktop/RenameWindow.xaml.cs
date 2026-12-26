using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NexaEmulator.Desktop.Controls;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Workflows;
using NexaFramework.Design.Wpf;
using NexaOps.Common.Wpf;

namespace NexaEmulator.Desktop
{
    /// <summary>
    /// 이름을 바꾸기 전에 칸마다 지금 글 → 바꾼 글을 보여 준다. 바꾸기를 누르면 <c>DialogResult</c>가 참이고,
    /// 파일을 쓰는 것은 부른 쪽(<see cref="RenamePlan.Apply"/>)이다.
    /// </summary>
    public partial class RenameWindow : Window
    {
        private readonly Func<string, string, RenamePlan>? _copy;
        private readonly MissingNameList? _missing;

        /// <summary>있는 파일들의 이름 바꾸기.</summary>
        /// <param name="layout">표의 열 너비·순서를 되살리고, 닫을 때 바뀐 것을 넣는다.</param>
        public RenameWindow(string heading, string help, RenamePlan plan, string backupFolder, LayoutStore layout)
            : this(heading, help, "Rename", layout)
        {
            Frame.Note = "바꾸기 전 파일은 " + backupFolder + "에 보관.";
            Show(plan);
            Loaded += (s, e) => (ApplyButton.IsEnabled ? ApplyButton : CancelButton).Focus();
        }

        /// <summary>번호 바꿔 복제. 두 글을 고칠 때마다 <paramref name="copy"/>로 계획을 다시 만든다.</summary>
        public RenameWindow(string heading, string help, string from, string to, Func<string, string, RenamePlan> copy, LayoutStore layout)
            : this(heading, help, "WorkflowCopy", layout)
        {
            FileColumn.Visibility = Visibility.Collapsed;
            NumberPanel.Visibility = Visibility.Visible;
            FromBox.Text = from;
            ToBox.Text = to;
            _copy = copy ?? throw new ArgumentNullException(nameof(copy));
            Show(copy(from, to));
            Loaded += (s, e) =>
            {
                var box = from.Length == 0 ? FromBox : ToBox;
                box.Focus();
                box.SelectAll();
            };
        }

        /// <summary>없는 이름 고치기. 이름을 고를 때마다 바뀔 칸을 다시 보인다.</summary>
        public RenameWindow(string heading, string help, MissingNameList missing, string backupFolder, LayoutStore layout)
            : this(heading, help, "NameFixes", layout)
        {
            _missing = missing ?? throw new ArgumentNullException(nameof(missing));
            Height = 780;
            Frame.Note = "바꾸기 전 파일은 " + backupFolder + "에 보관.";
            MissingPanel.Visibility = Visibility.Visible;
            MissingRows.ItemsSource = missing.Rows;
            missing.Changed += (s, e) => ShowMissing();
            ShowMissing();

            void ShowMissing()
            {
                MissingTitle.Text = "MAP에 없는 이름 " + missing.Rows.Count + "개, 고른 것 " + missing.ChosenCount + "개";
                FillButton.IsEnabled = missing.Rows.Any(r => r.Chosen.Length == 0 && r.Suggestions.Count > 0);
                Show(missing.Plan());
                if (missing.ChosenCount == 0) SummaryText.Text = "대신 쓸 이름을 고르면 바뀔 곳이 아래에 표시됨. 고르지 않은 이름은 그대로 유지.";
            }
        }

        private RenameWindow(string heading, string help, string layoutName, LayoutStore layout)
        {
            InitializeComponent();
            var grid = new GridLayout(RowsGrid, layoutName, layout);
            Closed += (s, e) => grid.Save(layout);
            Title = heading;
            Frame.Header = heading;
            Frame.Description = help;
            DesignTheme.Follow(this);
        }

        /// <summary>배율이 크거나 모니터가 작아도 아래쪽 바꾸기 단추가 화면 안에 있게 한다.</summary>
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            ScreenFit.Apply(this);
        }

        /// <summary>지금 보이는 계획.</summary>
        public RenamePlan Plan { get; private set; } = null!;

        private void Show(RenamePlan plan)
        {
            Plan = plan;
            RowsGrid.ItemsSource = plan.Rows;
            SummaryText.Text = plan.Problem ?? (plan.CanApply ? "바뀔 파일 " + plan.Files.Count + "개, 바뀔 곳 " + plan.Rows.Count + "곳" : "바꿀 곳 없음");
            SummaryText.SetResourceReference(TextBlock.ForegroundProperty, plan.Problem is null ? ThemeKeys.Text : ThemeKeys.DangerText);
            ApplyButton.Content = _copy != null ? "사본 만들기" : plan.CanApply ? "파일 " + plan.Files.Count + "개 바꾸기" : "바꾸기";
            ApplyButton.IsEnabled = plan.CanApply;
            ApplyButton.IsDefault = _copy != null;
            NotesPanel.Visibility = plan.Notes.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            NotesTitle.Text = "직접 확인할 것 " + plan.Notes.Count + "개";
            NotesBox.Text = string.Join(Environment.NewLine, plan.Notes);
        }

        private void OnNumberChanged(object sender, TextChangedEventArgs e)
        {
            if (_copy != null) Show(_copy(FromBox.Text, ToBox.Text));
        }

        private void OnPickSuggestion(object sender, RoutedEventArgs e)
        {
            var button = (FrameworkElement)sender;
            var row = button.DataContext is string && ItemsControl.ItemsControlFromItemContainer(VisualTreeHelper.GetParent(button)) is ItemsControl list ? list.DataContext as MissingNameRow : null;
            if (row != null) row.Chosen = (string)button.DataContext;
        }

        private void OnFillSuggestions(object sender, RoutedEventArgs e) => _missing?.FillSuggestions();

        private void OnApply(object sender, RoutedEventArgs e)
        {
            // 이름을 치던 칸에서 바로 눌러도 그 이름까지 넣는다.
            TagPicker.CommitFocused(Keyboard.FocusedElement as DependencyObject);
            if (Plan.CanApply) DialogResult = true;
        }
    }
}
