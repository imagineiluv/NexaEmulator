using System.IO;
using System.Linq;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>메시지 상자는 되돌릴 수 없는 일의 확인(예/아니요)에만 쓴다. 나머지는 알림 막대·알림 목록·입력 칸 옆에 보인다.</summary>
    public class MessageBoxTests
    {
        [Fact]
        public void Message_boxes_only_ask_yes_or_no()
        {
            var desktop = Path.Combine(TestSupport.RepoRoot(), "src", "NexaEmulator.Desktop");
            var calls = Directory.GetFiles(desktop, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p == "obj" || p == "bin"))
                // 처리하지 못한 예외는 알릴 화면이 없을 수 있어 메시지 상자로 보인다.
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

            Assert.True(calls.Count >= 3, "확인 상자를 찾지 못했다(찾는 길이 틀렸다)");
            Assert.Empty(calls.Where(c => !c.Call.Contains("MessageBoxButton.YesNo")).Select(c => c.File + ": " + c.Call.Split('\n')[0].Trim()));
        }
    }
}
