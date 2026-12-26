using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Media;
using System.Xml.Linq;
using NexaEmulator.Desktop.Controls;
using NexaEmulator.Desktop.ViewModels;
using NexaEmulator.Workflows;
using NexaFramework.Design;
using NexaOps.Common;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>메인 창이 라이브러리의 그림과 색으로 보이는지. 창은 사용자 설정을 읽고 쓰므로 띄우지 않고 부품과 XAML만 본다.</summary>
    public class MainWindowLookTests
    {
        [Fact]
        public void 글자_아이콘마다_선으로_그린_그림이_있다()
        {
            var plain = new[] { nameof(IconGlyphs.Node), nameof(IconGlyphs.Chip) };
            foreach (var field in typeof(IconGlyphs).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => !plain.Contains(f.Name)))
            {
                var shape = EmulatorIcons.Of((string)field.GetValue(null)!);
                Assert.True(shape != EmulatorIcons.Node, field.Name + "의 그림이 없다.");
                Assert.True(shape.IsFrozen, field.Name);
            }
        }

        [Fact]
        public void 그림은_모두_24칸_안에_있다()
        {
            foreach (var icon in typeof(EmulatorIcons).GetProperties(BindingFlags.Public | BindingFlags.Static).Where(p => typeof(Geometry).IsAssignableFrom(p.PropertyType)))
            {
                var bounds = ((Geometry)icon.GetValue(null)!).Bounds;
                Assert.True(bounds.Left >= 1 && bounds.Top >= 1 && bounds.Right <= 23 && bounds.Bottom <= 23, icon.Name + ": " + bounds);
            }
        }

        [Theory]
        [InlineData(NoticeLevel.Error, VisualTone.Danger)]
        [InlineData(NoticeLevel.Warning, VisualTone.Warning)]
        [InlineData(NoticeLevel.Success, VisualTone.Success)]
        [InlineData(NoticeLevel.Info, VisualTone.Info)]
        public void 알림의_무게마다_색이_정해져_있다(NoticeLevel level, VisualTone tone)
        {
            Assert.Equal(tone, new NoticeRow(new Notice(DateTimeOffset.Now, level, "제목", null)).Tone);
        }

        [Theory]
        [InlineData(RunEventKind.RunStarted, null, VisualTone.Info)]
        [InlineData(RunEventKind.NodeStarted, null, VisualTone.Neutral)]
        [InlineData(RunEventKind.NodeFinished, "out", VisualTone.Success)]
        [InlineData(RunEventKind.NodeFinished, "Faulted", VisualTone.Danger)]
        [InlineData(RunEventKind.RunFinished, "Succeeded", VisualTone.Success)]
        [InlineData(RunEventKind.RunFinished, "Canceled", VisualTone.Danger)]
        public void 진행_기록의_배지_색(RunEventKind kind, string? status, VisualTone tone)
        {
            Assert.Equal(tone, new RunRow(new RunEvent(1, "D1", "w", "w", kind, "n", status, "글", DateTimeOffset.Now)).BadgeTone);
        }

        /// <summary>그림만 있는 단추는 화면 읽기 프로그램이 읽을 이름과 마우스를 올렸을 때의 설명이 있어야 한다.</summary>
        [Fact]
        public void 그림만_있는_단추에는_이름이_있다()
        {
            var window = XDocument.Load(Path.Combine(TestSupport.RepoRoot(), "src", "NexaEmulator.Desktop", "MainWindow.xaml"));
            var bare = new List<string>();
            foreach (var button in window.Descendants().Where(e => e.Name.LocalName == "ButtonWidget"))
            {
                bool Has(string name) => button.Attributes().Any(a => a.Name.LocalName == name) || button.Elements().Any(e => e.Name.LocalName.EndsWith("." + name, StringComparison.Ordinal));
                var hasWords = Has("Content") || button.Elements().Any(e => !e.Name.LocalName.Contains("."));
                if (!hasWords && !(Has("AutomationProperties.Name") && Has("ToolTip"))) bare.Add(button.ToString().Split('\n')[0]);
            }
            Assert.True(bare.Count == 0, string.Join("\n", bare));
        }
    }
}
