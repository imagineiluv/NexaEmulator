using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using NexaEmulator.Desktop.Controls;
using NexaEmulator.Workflows;

namespace NexaEmulator.Desktop
{
    /// <summary>
    /// 이름을 바꾸기 전에 칸마다 지금 글 → 바꾼 글을 보여 준다. 바꾸기를 누르면 <c>DialogResult</c>가 참이고,
    /// 파일을 쓰는 것은 부른 쪽(<see cref="RenamePlan.Apply"/>)이다.
    /// </summary>
    public partial class RenameWindow : Window
    {
        private readonly Func<string, string, RenamePlan>? _copy;

        /// <summary>있는 파일들의 이름 바꾸기.</summary>
        /// <param name="layout">표의 열 너비·순서를 되살리고, 닫을 때 바뀐 것을 넣는다.</param>
        public RenameWindow(string heading, string help, RenamePlan plan, string backupFolder, LayoutStore layout)
            : this(heading, help, "Rename", layout)
        {
            FooterText.Text = "바꾸기 전 파일은 " + backupFolder + "에 남긴다.";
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

        private RenameWindow(string heading, string help, string layoutName, LayoutStore layout)
        {
            InitializeComponent();
            var grid = new GridLayout(RowsGrid, layoutName, layout);
            Closed += (s, e) => grid.Save(layout);
            Title = heading;
            HeadingText.Text = heading;
            HelpText.Text = help;
            SourceInitialized += (s, e) => ThemeManager.ApplyTitleBar(this);
        }

        /// <summary>지금 보이는 계획.</summary>
        public RenamePlan Plan { get; private set; } = null!;

        private void Show(RenamePlan plan)
        {
            Plan = plan;
            RowsGrid.ItemsSource = plan.Rows;
            SummaryText.Text = plan.Summary;
            SummaryText.SetResourceReference(TextBlock.ForegroundProperty, plan.Problem is null ? "Nx.Text" : "Nx.Danger");
            ApplyText.Text = _copy != null ? "사본 만들기" : plan.CanApply ? "파일 " + plan.Files.Count + "개 바꾸기" : "바꾸기";
            AutomationProperties.SetName(ApplyButton, ApplyText.Text);
            ApplyButton.IsEnabled = plan.CanApply;
            ApplyButton.IsDefault = _copy != null;
            NotesPanel.Visibility = plan.Notes.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            NotesTitle.Text = "직접 볼 것 " + plan.Notes.Count + "개";
            NotesBox.Text = string.Join(Environment.NewLine, plan.Notes);
        }

        private void OnNumberChanged(object sender, TextChangedEventArgs e)
        {
            if (_copy != null) Show(_copy(FromBox.Text, ToBox.Text));
        }

        private void OnApply(object sender, RoutedEventArgs e) => DialogResult = true;
    }
}
