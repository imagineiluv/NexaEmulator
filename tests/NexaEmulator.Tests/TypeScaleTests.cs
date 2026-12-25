using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>
    /// 화면 글자 크기는 Controls.xaml의 글자 크기 자원(Nx.Font*)만 쓴다. 숫자를 직접 적은 곳이 생기면 실패한다.
    /// 이 제품의 화면과, 두 제품이 같이 쓰는 화면 부품(NexaOps.Common.Wpf)을 본다. SECS 시뮬레이터의 화면은 그쪽 시험이 본다.
    /// </summary>
    public class TypeScaleTests
    {
        private static readonly string[] Projects = { "NexaEmulator.Desktop", "NexaOps.Common.Wpf" };

        private static string Source(string project) => Path.Combine(TestSupport.RepoRoot(), "src", project);

        private static string[] Files(string pattern) =>
            Projects.SelectMany(p => Directory.GetFiles(Source(p), pattern, SearchOption.AllDirectories))
                .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p == "obj" || p == "bin"))
                .ToArray();

        [Fact]
        public void Scale_has_six_steps_and_nothing_below_11()
        {
            var text = File.ReadAllText(Path.Combine(Source("NexaOps.Common.Wpf"), "Themes", "Controls.xaml"));
            var sizes = Regex.Matches(text, "<sys:Double x:Key=\"Nx\\.Font(\\w+)\">([0-9.]+)</sys:Double>")
                .Cast<Match>()
                .Select(m => m.Groups[1].Value + "=" + double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture))
                .ToList();

            Assert.Equal(new[] { "Caption=11", "Small=12", "Body=13", "Subtitle=14", "Title=16", "Display=22" }, sizes);
        }

        [Fact]
        public void Xaml_takes_font_sizes_from_the_scale()
        {
            var literal = new Regex("FontSize=\"[0-9]|Property=\"FontSize\" Value=\"[0-9]");
            var found = Files("*.xaml")
                .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (File: Path.GetFileName(f), Line: i + 1, Text: line)))
                .Where(l => literal.IsMatch(l.Text))
                .Select(l => l.File + ":" + l.Line + " " + l.Text.Trim())
                .ToList();
            Assert.Empty(found);

            var unknown = Files("*.xaml")
                .SelectMany(f => Regex.Matches(File.ReadAllText(f), "Resource Nx\\.Font(\\w+)\\}").Cast<Match>().Select(m => m.Groups[1].Value))
                .Where(name => !new[] { "Caption", "Small", "Body", "Subtitle", "Title", "Display" }.Contains(name))
                .Distinct()
                .ToList();
            Assert.Empty(unknown);
        }

        [Fact]
        public void Code_takes_font_sizes_from_the_scale()
        {
            var literal = new Regex("FontSize\\s*=\\s*[0-9]");
            var found = Files("*.cs")
                .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (File: Path.GetFileName(f), Line: i + 1, Text: line)))
                .Where(l => literal.IsMatch(l.Text))
                .Select(l => l.File + ":" + l.Line + " " + l.Text.Trim())
                .ToList();
            Assert.Empty(found);
        }
    }
}
