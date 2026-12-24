using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace NexaOps.Common.Wpf
{
    public enum HelpLineKind
    {
        /// <summary>보통 글.</summary>
        Text,

        /// <summary>작은 제목("## ").</summary>
        Heading,

        /// <summary>차례가 있는 일("1. "). Key에 번호가 든다.</summary>
        Step,

        /// <summary>목록의 한 줄("- ").</summary>
        Item,

        /// <summary>단축키("| 키 | 하는 일").</summary>
        Shortcut,
    }

    /// <summary>도움말 한 줄.</summary>
    public sealed class HelpLine
    {
        public HelpLine(HelpLineKind kind, string text, string key = "")
        {
            Kind = kind;
            Text = text;
            Key = key;
        }

        public HelpLineKind Kind { get; }

        public string Text { get; }

        /// <summary>차례의 번호나 단축키. 다른 줄에서는 비어 있다.</summary>
        public string Key { get; }
    }

    /// <summary>도움말의 한 주제.</summary>
    public sealed class HelpTopic
    {
        public HelpTopic(string title, IReadOnlyList<HelpLine> lines)
        {
            Title = title;
            Lines = lines;
        }

        public string Title { get; }

        public IReadOnlyList<HelpLine> Lines { get; }

        /// <summary>찾는 글의 낱말이 제목이나 본문에 모두 있는지. 찾는 글이 비어 있으면 참.</summary>
        public bool Matches(string search)
        {
            var all = Title + "\n" + string.Join("\n", Lines.Select(l => l.Key + " " + l.Text));
            return search.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).All(word => all.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0);
        }

        public override string ToString() => Title;
    }

    /// <summary>
    /// 도움말 글을 읽는다. 제품마다 Help.txt 하나를 프로그램 안에 넣어 둔다.
    /// "# "은 주제, "## "은 작은 제목, "1. "은 차례, "- "는 목록, "| 키 | 하는 일"은 단축키, 나머지는 보통 글이다.
    /// </summary>
    public static class HelpText
    {
        /// <summary>프로그램 안에 넣은 Help.txt를 읽는다.</summary>
        public static IReadOnlyList<HelpTopic> Load(Assembly assembly)
        {
            if (assembly is null) throw new ArgumentNullException(nameof(assembly));
            var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith(".Help.txt", StringComparison.Ordinal));
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return Parse(reader.ReadToEnd());
        }

        public static IReadOnlyList<HelpTopic> Parse(string text)
        {
            if (text is null) throw new ArgumentNullException(nameof(text));
            var topics = new List<HelpTopic>();
            List<HelpLine>? lines = null;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("# ", StringComparison.Ordinal))
                {
                    lines = new List<HelpLine>();
                    topics.Add(new HelpTopic(line.Substring(2).Trim(), lines));
                    continue;
                }

                if (lines is null) throw new FormatException("도움말의 첫 줄은 \"# 주제\"여야 한다: " + line);
                lines.Add(ParseLine(line));
            }

            return topics;
        }

        private static HelpLine ParseLine(string line)
        {
            if (line.StartsWith("## ", StringComparison.Ordinal)) return new HelpLine(HelpLineKind.Heading, line.Substring(3).Trim());
            if (line.StartsWith("- ", StringComparison.Ordinal)) return new HelpLine(HelpLineKind.Item, line.Substring(2).Trim());
            if (line.StartsWith("| ", StringComparison.Ordinal))
            {
                var bar = line.IndexOf(" | ", 2, StringComparison.Ordinal);
                if (bar < 0) throw new FormatException("단축키 줄은 \"| 키 | 하는 일\"이어야 한다: " + line);
                return new HelpLine(HelpLineKind.Shortcut, line.Substring(bar + 3).Trim(), line.Substring(2, bar - 2).Trim());
            }

            var dot = line.IndexOf(". ", StringComparison.Ordinal);
            if (dot > 0 && line.Take(dot).All(char.IsDigit)) return new HelpLine(HelpLineKind.Step, line.Substring(dot + 2).Trim(), line.Substring(0, dot));
            return new HelpLine(HelpLineKind.Text, line);
        }
    }
}
