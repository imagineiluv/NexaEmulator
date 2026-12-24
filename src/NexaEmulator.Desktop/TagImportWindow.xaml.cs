using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Data;
using NexaEmulator.Desktop.Controls;
using NexaEmulator.Runtime;
using NexaOps.Common.Wpf;

namespace NexaEmulator.Desktop
{
    /// <summary>
    /// 태그 값 목록을 장치에 쓰기 전에 줄마다 지금 값 → 새 값과 건너뛸 줄을 보여 준다. 쓰기를 누르면 <c>DialogResult</c>가 참이고,
    /// 쓰는 것은 부른 쪽(<see cref="TagImportPlan.Apply"/>)이다.
    /// </summary>
    public partial class TagImportWindow : Window
    {
        private readonly TagImportPlan _plan;
        private readonly ICollectionView _view;

        /// <param name="layout">표의 열 너비·순서를 되살리고, 닫을 때 바뀐 것을 넣는다. 파일에는 부른 쪽이 적는다.</param>
        public TagImportWindow(TagImportPlan plan, string source, LayoutStore layout)
        {
            InitializeComponent();
            var grid = new GridLayout(RowsGrid, "TagImport", layout);
            Closed += (s, e) => grid.Save(layout);
            _plan = plan;
            Title = plan.Device + " 태그 값 넣기";
            HeadingText.Text = plan.Device + "에 넣을 값 미리보기";
            SummaryText.Text = source + " · " + plan.Rows.Count + "줄: 바꿀 값 " + plan.Changes + "개 · 같은 값 " + plan.Same + "개 · 건너뛸 줄 " + plan.Skipped + "개";
            ApplyText.Text = plan.Changes + "개 쓰기";
            AutomationProperties.SetName(ApplyButton, plan.Changes + "개 쓰기");
            ApplyButton.IsEnabled = plan.Changes > 0;
            FooterText.Text = plan.Changes > 0
                ? "바뀌는 블록마다 한 번씩 쓴다. 미리 본 뒤 클라이언트가 바꾼 값도 새 값으로 덮는다."
                : "바꿀 값이 없다. 같은 값만 있거나 모든 줄을 건너뛴다.";

            _view = CollectionViewSource.GetDefaultView(plan.Rows);
            _view.Filter = item => ShowSameBox.IsChecked == true || !(item is TagImportRow row) || row.State != TagImportState.Same;
            RowsGrid.ItemsSource = _view;
            UpdateHidden();

            SourceInitialized += (s, e) => ThemeManager.ApplyTitleBar(this);
            Loaded += (s, e) => (ApplyButton.IsEnabled ? ApplyButton : CancelButton).Focus();
        }

        private void OnShowSameChanged(object sender, RoutedEventArgs e)
        {
            _view.Refresh();
            UpdateHidden();
        }

        private void UpdateHidden()
        {
            ShowSameBox.Content = ShowSameBox.IsChecked == true || _plan.Same == 0 ? "같은 값 줄도 보기" : "같은 값 줄도 보기(" + _plan.Same + "줄 숨김)";
            ShowSameBox.IsEnabled = _plan.Same > 0;
        }

        private void OnApply(object sender, RoutedEventArgs e) => DialogResult = true;
    }
}
