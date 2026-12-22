using System;
using System.Windows;
using System.Windows.Automation;
using NexaEmulator.Desktop.Controls;
using NexaEmulator.Workflows;

namespace NexaEmulator.Desktop
{
    /// <summary>
    /// 여러 파일의 이름을 바꾸기 전에 칸마다 지금 글 → 바꾼 글을 보여 준다. 바꾸기를 누르면 <c>DialogResult</c>가 참이고,
    /// 파일을 쓰는 것은 부른 쪽(<see cref="RenamePlan.Apply"/>)이다.
    /// </summary>
    public partial class RenameWindow : Window
    {
        /// <param name="layout">표의 열 너비·순서를 되살리고, 닫을 때 바뀐 것을 넣는다.</param>
        public RenameWindow(string heading, string help, RenamePlan plan, string backupFolder, LayoutStore layout)
        {
            InitializeComponent();
            var grid = new GridLayout(RowsGrid, "Rename", layout);
            Closed += (s, e) => grid.Save(layout);
            Title = heading;
            HeadingText.Text = heading;
            HelpText.Text = help;
            FooterText.Text = "바꾸기 전 파일은 " + backupFolder + "에 남긴다.";
            Show(plan);
            SourceInitialized += (s, e) => ThemeManager.ApplyTitleBar(this);
            Loaded += (s, e) => (ApplyButton.IsEnabled ? ApplyButton : CancelButton).Focus();
        }

        /// <summary>지금 보이는 계획.</summary>
        public RenamePlan Plan { get; private set; } = null!;

        private void Show(RenamePlan plan)
        {
            Plan = plan;
            RowsGrid.ItemsSource = plan.Rows;
            var files = plan.Files.Count;
            SummaryText.Text = files == 0 ? "바꿀 곳이 없다." : "파일 " + files + "개의 " + plan.Rows.Count + "곳을 바꾼다.";
            ApplyText.Text = files == 0 ? "바꾸기" : "파일 " + files + "개 바꾸기";
            AutomationProperties.SetName(ApplyButton, ApplyText.Text);
            ApplyButton.IsEnabled = files > 0;
            NotesPanel.Visibility = plan.Notes.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            NotesTitle.Text = "직접 볼 것 " + plan.Notes.Count + "개";
            NotesBox.Text = string.Join(Environment.NewLine, plan.Notes);
        }

        private void OnApply(object sender, RoutedEventArgs e) => DialogResult = true;
    }
}
