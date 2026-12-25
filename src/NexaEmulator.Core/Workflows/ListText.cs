using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NexaOps.Common.Workflows;

namespace NexaEmulator.Workflows
{
    /// <summary>한 줄에 하나씩 적는 목록 칸의 종류.</summary>
    public enum ListKind
    {
        /// <summary>함께 볼 조건(also·while): <c>태그.항목 비교 값</c>.</summary>
        Conditions,
        /// <summary>쓸 값(writes): <c>태그.항목 = 값</c>.</summary>
        Writes,
        /// <summary>읽을 값(reads): <c>변수 = 태그.항목</c>.</summary>
        Reads,
    }

    /// <summary>목록 칸의 한 줄을 표의 칸으로 나눈 것. 쓰지 않는 칸은 빈 글이다.</summary>
    public sealed class ListLine
    {
        public ListLine(string? tag = null, string? item = null, string? value = null, string? op = null, string? variable = null, string? source = null)
        {
            Tag = (tag ?? string.Empty).Trim();
            Item = (item ?? string.Empty).Trim();
            Value = value ?? string.Empty;
            Op = string.IsNullOrWhiteSpace(op) ? "eq" : op!;
            Variable = (variable ?? string.Empty).Trim().TrimStart('$');
            Source = source;
        }

        /// <summary>태그(블록). 쓸 값에서 비어 있으면 노드의 태그다. 조건에서는 <c>$변수</c>일 수 있다.</summary>
        public string Tag { get; }

        public string Item { get; }

        public string Value { get; }

        /// <summary>비교(eq, ne, gt, ge, lt, le). 조건에만 쓴다.</summary>
        public string Op { get; }

        /// <summary>읽어 넣을 변수($ 없이). 읽을 값에만 쓴다.</summary>
        public string Variable { get; }

        /// <summary>파일에 적혀 있던 글. 고치지 않은 줄은 이대로 다시 적는다. 새로 만들거나 고친 줄이면 null.</summary>
        public string? Source { get; }

        /// <summary>아무것도 적지 않은 줄.</summary>
        public bool IsBlank => Tag.Length == 0 && Item.Length == 0 && Value.Length == 0 && Variable.Length == 0;

        internal bool SameAs(ListLine other) =>
            Tag == other.Tag && Item == other.Item && Value == other.Value && Variable == other.Variable && Condition.Normalize(Op) == Condition.Normalize(other.Op);
    }

    /// <summary>목록 칸의 글과 표의 줄을 서로 바꾼다. 파일에는 늘 글로 남는다.</summary>
    public static class ListText
    {
        private static readonly Regex NotInName = new Regex(@"[\s=!<>≠≥≤;]", RegexOptions.CultureInvariant);

        /// <summary>글을 줄로 나눈다. 읽지 못하면 몇 번째가 왜 틀렸는지 담은 <see cref="FormatException"/>.</summary>
        /// <param name="nodeTag">쓸 값에서 항목만 적은 줄이 쓰는 노드의 태그.</param>
        public static IReadOnlyList<ListLine> Parse(ListKind kind, string? text, string? nodeTag = null)
        {
            switch (kind)
            {
                case ListKind.Conditions:
                    return ConditionList.Parse(text).Zip(Parts(text), (c, source) => new ListLine(c.Tag, c.Item, c.Value, c.Op, null, source)).ToList();
                case ListKind.Writes:
                    return WriteList.Parse(text, nodeTag).Zip(WriteList.Sources(text), (e, source) => new ListLine(e.Tag, e.Item, e.Value, source: source)).ToList();
                default:
                    return ReadList.Parse(text).Zip(ReadList.Sources(text), (e, source) => new ListLine(e.Tag, e.Item, variable: e.Variable, source: source)).ToList();
            }
        }

        /// <summary>줄들을 글로 적는다. 아무것도 적지 않은 줄은 뺀다. 줄마다 <see cref="Problem"/>이 없어야 한다.</summary>
        /// <param name="original">바꾸기 전의 글. 조건을 줄바꿈으로 나눠 적었으면 그대로 줄바꿈으로 나눈다.</param>
        public static string Format(ListKind kind, IEnumerable<ListLine> lines, string? original = null)
        {
            var separator = kind != ListKind.Conditions || original?.IndexOf('\n') >= 0 ? "\n" : "; ";
            return string.Join(separator, (lines ?? throw new ArgumentNullException(nameof(lines))).Where(l => !l.IsBlank).Select(l => l.Source ?? Write(kind, l)));
        }

        /// <summary>줄을 글로 적을 수 없는 이유. 적을 수 있거나 아무것도 적지 않은 줄이면 null. 이름이 MAP에 있는지는 보지 않는다.</summary>
        public static string? Problem(ListKind kind, ListLine line, string? nodeTag = null)
        {
            if (line is null) throw new ArgumentNullException(nameof(line));
            if (line.IsBlank || line.Source != null) return null;
            var usesNodeTag = kind == ListKind.Writes && !string.IsNullOrWhiteSpace(nodeTag);
            if (kind == ListKind.Reads && line.Variable.Length == 0) return "값을 넣을 변수 이름을 적는다.";
            if (line.Tag.Length == 0 && !usesNodeTag) return "태그를 고른다.";
            if (line.Item.Length == 0 && usesNodeTag) return "항목을 고른다.";
            if (new[] { line.Tag, line.Item, line.Variable }.Any(n => NotInName.IsMatch(n))) return "이름에는 빈칸과 =, <, >, ! 같은 기호를 쓸 수 없다.";
            if (kind == ListKind.Conditions && line.Value.IndexOfAny(new[] { ';', '\r', '\n' }) >= 0) return "조건의 값에는 ;를 쓸 수 없다. ;는 조건을 나누는 글자다.";
            try
            {
                var read = Parse(kind, Write(kind, line), nodeTag);
                var expected = kind == ListKind.Conditions ? new ListLine(line.Tag, line.Item, line.Value.Trim(), line.Op) : line;
                if (read.Count == 1 && read[0].SameAs(expected)) return null;
            }
            catch (FormatException ex)
            {
                return ex.Message;
            }

            return "이 줄은 글로 적으면 다르게 읽힌다. 이름을 확인한다.";
        }

        /// <summary>두 글이 줄마다 같은지(줄 앞뒤 빈칸과 줄바꿈 모양은 보지 않는다).</summary>
        public static bool Same(string? a, string? b) => string.Join("\n", Trimmed(a)) == string.Join("\n", Trimmed(b));

        private static IEnumerable<string> Trimmed(string? text) => (text ?? string.Empty).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);

        private static string Write(ListKind kind, ListLine line)
        {
            switch (kind)
            {
                case ListKind.Conditions:
                    return new TagCondition(line.Tag, line.Item, line.Op, line.Value.Trim()).ToString().TrimEnd();
                case ListKind.Writes:
                    return WriteList.Format(new[] { new WriteEntry(line.Tag, line.Item, line.Value) }).TrimEnd();
                default:
                    return ReadList.Format(new[] { new ReadEntry(line.Variable, line.Tag, line.Item.Length == 0 ? null : line.Item) });
            }
        }

        /// <summary>조건 글을 나눈 조각들(<see cref="ConditionList.Parse"/>와 같은 차례).</summary>
        private static IEnumerable<string> Parts(string? text) =>
            (text ?? string.Empty).Split(';', '\n', '\r').Select(p => p.Trim()).Where(p => p.Length > 0);
    }
}
