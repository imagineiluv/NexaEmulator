using System;
using System.Collections.Generic;
using System.Globalization;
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

        /// <summary>표는 칸이 모자라면 너비를 정한 열부터 줄인다. 가장 좁은 너비가 없으면 시각이 "11…"만 남는다.</summary>
        [Fact]
        public void 너비를_정한_열에는_가장_좁은_너비가_있다()
        {
            var window = XDocument.Load(Path.Combine(TestSupport.RepoRoot(), "src", "NexaEmulator.Desktop", "MainWindow.xaml"));
            var grids = window.Descendants().Where(e => e.Name.LocalName == "DataGrid").ToList();
            Assert.NotEmpty(grids);
            foreach (var grid in grids)
            {
                var least = 0d;
                foreach (var column in grid.Descendants().Where(e => e.Name.LocalName.EndsWith("Column", StringComparison.Ordinal) && e.Attribute("Header") != null))
                {
                    var width = (string?)column.Attribute("Width") ?? string.Empty;
                    var min = (double?)column.Attribute("MinWidth") ?? 0;
                    if (double.TryParse(width, NumberStyles.Float, CultureInfo.InvariantCulture, out var fixedWidth) && fixedWidth > 60) Assert.True(min >= 56, column.ToString());
                    least += min;
                }

                // 창이 가장 좁고(1100) 옆 칸이 처음 너비(264)면 표에는 796이 남는다. 그 안에서는 가로 스크롤 없이 다 보인다.
                Assert.True(least <= 780, (string?)grid.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) + ": " + least);
            }
        }
    }
}
