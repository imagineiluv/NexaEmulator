using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using NexaSimulator.Desktop;
using NexaOps.Common.Wpf;
using Xunit;

namespace NexaSimulator.Tests
{
    /// <summary>도움말: 글의 꼴, 안내에 적은 단추 이름이 화면에 있는지, 주제 찾기.</summary>
    [Collection(WpfCollection.Name)]
    public class HelpTests
    {
        private readonly WpfThread _wpf;

        public HelpTests(WpfThread wpf) => _wpf = wpf;

        private static System.Collections.Generic.IReadOnlyList<HelpTopic> Topics() => HelpText.Load(typeof(SecsWindow).Assembly);

        [Fact]
        public void Every_topic_has_a_body_and_a_title_of_its_own()
        {
            var topics = Topics();
            Assert.Equal("처음 쓰기", topics[0].Title);
            Assert.Equal("단축키", topics[topics.Count - 1].Title);
            Assert.All(topics, t => Assert.NotEmpty(t.Lines));
            Assert.Equal(topics.Count, topics.Select(t => t.Title).Distinct().Count());
            Assert.Contains(topics[topics.Count - 1].Lines, l => l.Kind == HelpLineKind.Shortcut && l.Key == "F1");
            foreach (var topic in topics)
            {
                // 차례는 1부터 빠짐없이 센다.
                var steps = topic.Lines.Where(l => l.Kind == HelpLineKind.Step).Select(l => l.Key).ToList();
                Assert.Equal(Enumerable.Range(1, steps.Count).Select(n => n.ToString()), steps);
            }
        }

        /// <summary>따옴표로 적은 이름은 화면에 있는 글이다. 단추 이름을 바꾸고 도움말을 잊으면 여기서 걸린다.</summary>
        [Fact]
        public void Names_in_quotes_are_on_the_screen()
        {
            var folder = Path.Combine(TestSupport.RepoRoot(), "src", "NexaSimulator.Desktop");
            var screen = string.Join("\n", new[] { folder, Path.Combine(folder, "Controls") }.SelectMany(f => Directory.GetFiles(f))
                .Where(f => f.EndsWith(".xaml", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
                .Select(File.ReadAllText)).Replace("&quot;", "\"");
            var names = Topics().SelectMany(t => t.Lines).SelectMany(l => Regex.Matches(l.Text, "\"([^\"]+)\"").Cast<Match>()).Select(m => m.Groups[1].Value).Distinct().ToList();
            Assert.True(names.Count > 10);
            Assert.Empty(names.Where(name => !Regex.IsMatch(screen, "[\"'>]" + Regex.Escape(name) + "( ▾)?[\"'<]")));
        }

        [Fact]
        public void Search_leaves_only_topics_with_every_word() => _wpf.Run(() =>
        {
            var topics = Topics();
            var window = new HelpWindow("시험", topics) { Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
            window.Show();
            try
            {
                var list = (ListBox)window.FindName("TopicList");
                var search = (TextBox)window.FindName("SearchBox");
                Assert.Equal(topics.Count, list.Items.Count);
                Assert.Equal("처음 쓰기", window.CurrentTopic);
                Assert.NotEmpty(((StackPanel)window.FindName("Body")).Children);

                search.Text = "포트 방화벽";
                Assert.InRange(list.Items.Count, 1, topics.Count - 1);
                Assert.All(list.Items.Cast<HelpTopic>(), t => Assert.True(t.Matches("방화벽") && t.Matches("포트")));

                search.Text = "없는낱말";
                Assert.Empty(list.Items);
                Assert.Null(window.CurrentTopic);
                Assert.Equal(Visibility.Visible, ((TextBlock)window.FindName("NoTopicText")).Visibility);

                // 가려진 주제를 열면 찾기를 비운다.
                window.ShowTopic("단축키");
                Assert.Equal(string.Empty, search.Text);
                Assert.Equal("단축키", window.CurrentTopic);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
