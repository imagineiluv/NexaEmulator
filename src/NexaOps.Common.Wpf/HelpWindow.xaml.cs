using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace NexaOps.Common.Wpf
{
    /// <summary>도움말 창. 두 제품의 메인 창이 오른쪽 위 물음표 단추와 F1로 연다.</summary>
    public partial class HelpWindow : Window
    {
        private readonly IReadOnlyList<HelpTopic> _topics;

        public HelpWindow(string product, IReadOnlyList<HelpTopic> topics)
        {
            _topics = topics ?? throw new ArgumentNullException(nameof(topics));
            InitializeComponent();
            Title = product + " 도움말";
            SourceInitialized += (s, e) =>
            {
                ThemeManager.ApplyTitleBar(this);
                ScreenFit.Apply(this);
            };
            PreviewKeyDown += OnKeyDown;
            TopicList.ItemsSource = _topics;
            TopicList.SelectedIndex = 0;
        }

        /// <summary>지금 보이는 주제의 제목. 찾는 글에 맞는 것이 없으면 null.</summary>
        public string? CurrentTopic => (TopicList.SelectedItem as HelpTopic)?.Title;

        /// <summary>주제를 연다. 찾기로 가려져 있으면 찾기를 비운다.</summary>
        public void ShowTopic(string title)
        {
            var topic = _topics.FirstOrDefault(t => t.Title == title);
            if (topic is null) return;
            if (!TopicList.Items.Contains(topic)) SearchBox.Text = string.Empty;
            TopicList.SelectedItem = topic;
            TopicList.ScrollIntoView(topic);
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (SearchBox.Text.Length > 0) SearchBox.Text = string.Empty;
                else Close();
            }
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
            }
            else return;
            e.Handled = true;
        }

        private void OnSearchChanged(object sender, TextChangedEventArgs e)
        {
            SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var current = TopicList.SelectedItem;
            var found = _topics.Where(t => t.Matches(SearchBox.Text)).ToList();
            TopicList.ItemsSource = found;
            NoTopicText.Visibility = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            TopicList.SelectedItem = found.Contains(current) ? current : found.FirstOrDefault();
        }

        private void OnTopicSelected(object sender, SelectionChangedEventArgs e)
        {
            Body.Children.Clear();
            if (!(TopicList.SelectedItem is HelpTopic topic)) return;
            Body.Children.Add(Line(topic.Title, "Nx.FontTitle", new Thickness(0, 0, 0, 12), bold: true));
            foreach (var line in topic.Lines) Body.Children.Add(Render(line));
            BodyScroll.ScrollToTop();
        }

        private FrameworkElement Render(HelpLine line)
        {
            switch (line.Kind)
            {
                case HelpLineKind.Heading:
                    return Line(line.Text, "Nx.FontSubtitle", new Thickness(0, 14, 0, 6), bold: true);
                case HelpLineKind.Step:
                    return Row(Line(line.Key + ".", "Nx.FontBody", new Thickness(0), bold: true), 24, line.Text);
                case HelpLineKind.Item:
                    return Row(Line("•", "Nx.FontBody", new Thickness(4, 0, 0, 0)), 18, line.Text);
                case HelpLineKind.Shortcut:
                    var key = Line(line.Key, "Nx.FontSmall", new Thickness(0));
                    key.SetResourceReference(TextBlock.FontFamilyProperty, "Nx.MonoFont");
                    key.LineHeight = double.NaN; // 칩 안에서 글자를 가운데에 둔다.
                    var chip = new Border { Child = key, Padding = new Thickness(8, 2, 8, 2), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left };
                    chip.SetResourceReference(Border.BackgroundProperty, "Nx.SurfaceAlt");
                    chip.SetResourceReference(Border.BorderBrushProperty, "Nx.Border");
                    return Row(chip, 170, line.Text);
                default:
                    return Line(line.Text, "Nx.FontBody", new Thickness(0, 0, 0, 8));
            }
        }

        private static DockPanel Row(FrameworkElement lead, double width, string text)
        {
            // 글이 두 줄이 되어도 번호와 점은 첫 줄에 맞춘다.
            if (lead is TextBlock) lead.VerticalAlignment = VerticalAlignment.Top;
            var side = new Border { Child = lead, Width = width };
            DockPanel.SetDock(side, Dock.Left);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            row.Children.Add(side);
            row.Children.Add(Line(text, "Nx.FontBody", new Thickness(0)));
            return row;
        }

        private static TextBlock Line(string text, string size, Thickness margin, bool bold = false)
        {
            var block = new TextBlock { Text = text, Margin = margin, TextWrapping = TextWrapping.Wrap, LineHeight = 21, VerticalAlignment = VerticalAlignment.Center };
            if (bold) block.FontWeight = FontWeights.SemiBold;
            block.SetResourceReference(TextBlock.FontSizeProperty, size);
            return block;
        }
    }
}
