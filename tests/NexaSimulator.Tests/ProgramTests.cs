using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NexaSimulator.Desktop;
using Xunit;

namespace NexaSimulator.Tests
{
    /// <summary>Windows가 프로그램을 보일 때 쓰는 것(파일 설명, 아이콘 크기, 버전 줄)과 화면 코드가 지키는 약속.</summary>
    public class ProgramTests
    {
        private static string Desktop() => Path.Combine(TestSupport.RepoRoot(), "src", "NexaSimulator.Desktop");

        private static string[] Files(string pattern) =>
            Directory.GetFiles(Desktop(), pattern, SearchOption.AllDirectories)
                .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p == "obj" || p == "bin"))
                .ToArray();

        /// <summary>비어 있으면 작업 관리자나 방화벽 물음에서 무슨 프로그램인지 알기 어렵다.</summary>
        [Fact]
        public void Program_file_has_a_description()
        {
            var info = FileVersionInfo.GetVersionInfo(typeof(App).Assembly.Location);
            Assert.Equal(("NexaSimulator", "NexaSimulator"), (info.FileDescription, info.ProductName));
        }

        [Fact]
        public void Version_line_names_this_product()
        {
            Assert.Matches("^NexaSimulator \\d+\\.\\d+\\.\\d+ \\(", SimulatorProduct.Line);
            Assert.EndsWith("NexaSimulator", SimulatorProduct.DataFolder);
        }

        /// <summary>없는 크기는 Windows가 다른 크기를 늘리거나 줄여 써서 흐려진다. 24px은 Windows 11 작업 표시줄이 쓴다.</summary>
        [Fact]
        public void Icon_has_every_size_windows_asks_for()
        {
            var bytes = File.ReadAllBytes(Path.Combine(Desktop(), "Assets", "NexaSimulator.ico"));
            var sizes = new List<int>();
            for (var i = 0; i < BitConverter.ToUInt16(bytes, 4); i++)
            {
                var entry = 6 + 16 * i;
                sizes.Add(bytes[entry] == 0 ? 256 : bytes[entry]);
                Assert.Equal(bytes[entry], bytes[entry + 1]);
                Assert.True(BitConverter.ToInt32(bytes, entry + 12) + BitConverter.ToInt32(bytes, entry + 8) <= bytes.Length, sizes[i] + "px 그림이 잘렸다");
            }

            Assert.Equal(new[] { 16, 20, 24, 32, 40, 48, 64, 256 }, sizes);
        }

        /// <summary>화면 글자 크기는 같이 쓰는 Controls.xaml의 글자 크기 자원(Nx.Font*)만 쓴다. 숫자를 직접 적은 곳이 생기면 실패한다.</summary>
        [Fact]
        public void Screens_take_font_sizes_from_the_scale()
        {
            var inXaml = new Regex("FontSize=\"[0-9]|Property=\"FontSize\" Value=\"[0-9]");
            var inCode = new Regex("FontSize\\s*=\\s*[0-9]");
            var found = Files("*.xaml").Select(f => (File: f, Rule: inXaml)).Concat(Files("*.cs").Select(f => (File: f, Rule: inCode)))
                .SelectMany(f => File.ReadAllLines(f.File).Select((line, i) => (File: Path.GetFileName(f.File), Line: i + 1, Text: line, f.Rule)))
                .Where(l => l.Rule.IsMatch(l.Text))
                .Select(l => l.File + ":" + l.Line + " " + l.Text.Trim())
                .ToList();
            Assert.Empty(found);

            var names = Files("*.xaml")
                .SelectMany(f => Regex.Matches(File.ReadAllText(f), "Resource Nx\\.Font(\\w+)\\}").Cast<Match>().Select(m => m.Groups[1].Value))
                .Distinct()
                .ToList();
            Assert.NotEmpty(names);
            Assert.Empty(names.Where(name => !new[] { "Caption", "Small", "Body", "Subtitle", "Title", "Display" }.Contains(name)));
        }

        /// <summary>메시지 상자는 되돌릴 수 없는 일의 확인(예/아니요)에만 쓴다. 나머지는 알림 막대와 상태 줄에 보인다.</summary>
        [Fact]
        public void Message_boxes_only_ask_yes_or_no()
        {
            var calls = Files("*.cs")
                // 명령줄이 틀렸을 때와 처리하지 못한 예외는 알릴 화면이 없어 메시지 상자로 보인다.
                .Where(f => Path.GetFileName(f) != "App.xaml.cs")
                .SelectMany(f =>
                {
                    var text = File.ReadAllText(f);
                    return Enumerable.Range(0, text.Length)
                        .Where(i => string.CompareOrdinal(text, i, "MessageBox.Show(", 0, 16) == 0)
                        .Select(i => text.Substring(i, text.IndexOf(';', i) - i))
                        .Select(call => (File: Path.GetFileName(f), Call: call));
                })
                .ToList();

            Assert.True(calls.Count >= 1, "확인 상자를 찾지 못했다(찾는 길이 틀렸다)");
            Assert.Empty(calls.Where(c => !c.Call.Contains("MessageBoxButton.YesNo")).Select(c => c.File + ": " + c.Call.Split('\n')[0].Trim()));
        }
    }
}
