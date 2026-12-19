using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;

namespace NexaEmulator.Workflows
{
    /// <summary>
    /// 값 글 안의 자리표시. 실행할 때 다른 항목의 지금 값으로 바꾼다.
    /// <list type="bullet">
    /// <item><c>{태그.항목}</c>: 그 항목의 지금 값. <c>{태그}</c>는 항목이 하나뿐인 블록.</item>
    /// <item><c>{태그.항목+1}</c>, <c>{태그.항목-2}</c>: 값에 수를 더하거나 뺀다(값이 수여야 한다).</item>
    /// <item><c>{{</c>, <c>}}</c>: 중괄호 글자 자체.</item>
    /// </list>
    /// 예: 응답 LOT_ID에 <c>{EQ01_LOT_START_REQ.LOT_ID}</c>, 순번에 <c>{EQ01_LOT_START_REQ.SEQ+1}</c>.
    /// </summary>
    public static class ValueTemplate
    {
        // 끝의 +수·-수만 더하기로 읽는다. "EQ-01.QTY+1"은 EQ-01.QTY와 +1이다(가운데 "-01."은 끝이 아니라 이름이다).
        private static readonly Regex OffsetPattern = new Regex(@"^(?<ref>.+?)\s*(?<sign>[+-])\s*(?<num>\d+(?:\.\d+)?)$", RegexOptions.CultureInvariant);

        /// <summary>자리표시나 중괄호 이스케이프가 있는지(없으면 글을 그대로 쓴다).</summary>
        public static bool HasBraces(string? text) => text != null && text.IndexOfAny(new[] { '{', '}' }) >= 0;

        /// <summary>글을 글자 조각과 자리표시로 나눈다. 중괄호 짝이 맞지 않으면 <see cref="FormatException"/>.</summary>
        public static IReadOnlyList<Segment> Parse(string text)
        {
            if (text is null) throw new ArgumentNullException(nameof(text));
            var segments = new List<Segment>();
            var literal = new StringBuilder();
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c == '{')
                {
                    if (i + 1 < text.Length && text[i + 1] == '{')
                    {
                        literal.Append('{');
                        i++;
                        continue;
                    }

                    var end = text.IndexOf('}', i + 1);
                    var inner = end < 0 ? null : text.Substring(i + 1, end - i - 1);
                    if (inner is null || inner.IndexOf('{') >= 0)
                        throw new FormatException("'{' 뒤에 닫는 '}'가 없다: '" + text + "'. 중괄호 글자는 {{로 쓴다.");
                    if (literal.Length > 0) segments.Add(Segment.Text(literal.ToString()));
                    literal.Clear();
                    segments.Add(Segment.Of(Placeholder.Parse(inner)));
                    i = end;
                    continue;
                }

                if (c == '}')
                {
                    if (i + 1 < text.Length && text[i + 1] == '}')
                    {
                        literal.Append('}');
                        i++;
                        continue;
                    }

                    throw new FormatException("짝이 없는 '}'가 있다: '" + text + "'. 중괄호 글자는 }}로 쓴다.");
                }

                literal.Append(c);
            }

            if (literal.Length > 0) segments.Add(Segment.Text(literal.ToString()));
            return segments;
        }

        /// <summary>자리표시를 장치의 지금 값으로 바꾼다. 중괄호가 없으면 글을 그대로 돌려준다.</summary>
        public static string Expand(string text, PlcDevice device)
        {
            if (device is null) throw new ArgumentNullException(nameof(device));
            return Expand(text, tag => device.Catalog.FindBlock(tag) != null, (tag, item) => device.ReadItem(tag, item));
        }

        /// <param name="hasTag">그 이름의 태그(블록)가 있는지. 이름이 "-숫자"로 끝나 더하기와 헷갈릴 때 고른다.</param>
        /// <param name="read">태그·항목(비우면 null)의 지금 값.</param>
        public static string Expand(string text, Func<string, bool> hasTag, Func<string, string?, string> read)
        {
            if (text is null) throw new ArgumentNullException(nameof(text));
            if (!HasBraces(text)) return text;
            var result = new StringBuilder();
            foreach (var segment in Parse(text))
            {
                if (segment.Placeholder is null)
                {
                    result.Append(segment.Literal);
                    continue;
                }

                var placeholder = segment.Placeholder.Resolve(hasTag);
                result.Append(placeholder.Apply(read(placeholder.Tag, placeholder.Item)));
            }

            return result.ToString();
        }

        /// <summary>글 조각 또는 자리표시 하나.</summary>
        public sealed class Segment
        {
            private Segment(string? literal, Placeholder? placeholder)
            {
                Literal = literal;
                Placeholder = placeholder;
            }

            public string? Literal { get; }

            public Placeholder? Placeholder { get; }

            internal static Segment Text(string literal) => new Segment(literal, null);

            internal static Segment Of(Placeholder placeholder) => new Segment(null, placeholder);
        }

        /// <summary><c>{태그.항목+수}</c> 하나.</summary>
        public sealed class Placeholder
        {
            private Placeholder(string source, string tag, string? item, decimal? offset, Placeholder? whole)
            {
                Source = source;
                Tag = tag;
                Item = item;
                Offset = offset;
                Whole = whole;
            }

            /// <summary>중괄호 안의 글 그대로.</summary>
            public string Source { get; }

            public string Tag { get; }

            /// <summary>항목 이름. 비웠으면 null(항목이 하나뿐인 블록).</summary>
            public string? Item { get; }

            /// <summary>더할 수(빼기는 음수). 없으면 null.</summary>
            public decimal? Offset { get; }

            /// <summary>끝의 "-숫자"를 더하기로 읽지 않았을 때의 해석(이름이 "EQ-01"처럼 끝나는 태그).</summary>
            private Placeholder? Whole { get; }

            public override string ToString() => "{" + Source + "}";

            internal static Placeholder Parse(string inner)
            {
                var source = inner.Trim();
                if (source.Length == 0) throw new FormatException("{} 안이 비어 있다. {태그.항목}처럼 쓴다.");
                var whole = Reference(source, source, null, null);
                var match = OffsetPattern.Match(source);
                if (!match.Success) return whole;
                var number = decimal.Parse(match.Groups["num"].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
                var offset = match.Groups["sign"].Value == "-" ? -number : number;
                return Reference(source, match.Groups["ref"].Value.Trim(), offset, whole);
            }

            private static Placeholder Reference(string source, string reference, decimal? offset, Placeholder? whole)
            {
                var dot = reference.IndexOf('.');
                var tag = (dot < 0 ? reference : reference.Substring(0, dot)).Trim();
                var item = dot < 0 ? null : reference.Substring(dot + 1).Trim();
                if (tag.Length == 0) throw new FormatException("{" + source + "}에 태그 이름이 없다.");
                return new Placeholder(source, tag, string.IsNullOrEmpty(item) ? null : item, offset, whole);
            }

            /// <summary>더하기로 읽은 태그가 없고 끝까지 이름으로 읽은 태그가 있으면 그쪽을 쓴다.</summary>
            public Placeholder Resolve(Func<string, bool> hasTag)
            {
                if (Whole != null && !hasTag(Tag) && hasTag(Whole.Tag)) return Whole;
                return this;
            }

            /// <summary>읽은 값에 더하기를 한다. 더하기가 없으면 값 그대로.</summary>
            public string Apply(string value)
            {
                if (Offset is null) return value;
                var offset = Offset.Value;
                var text = value.Trim();
                if (offset == decimal.Truncate(offset) &&
                    long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer))
                {
                    try
                    {
                        return checked(integer + (long)offset).ToString(CultureInfo.InvariantCulture);
                    }
                    catch (OverflowException)
                    {
                        throw new FormatException(ToString() + ": " + value + Sign(offset) + "가 너무 크다.");
                    }
                }

                if (decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                    return (number + offset).ToString(CultureInfo.InvariantCulture);
                throw new FormatException(ToString() + ": 값 '" + value + "'이 수가 아니라 " + Sign(offset) + "를 할 수 없다.");
            }

            private static string Sign(decimal offset) =>
                (offset < 0 ? "-" : "+") + Math.Abs(offset).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 글의 자리표시가 장치에 있는 태그·항목을 가리키는지. 문제를 글로 돌려준다(편집기 경고용).
        /// </summary>
        public static IEnumerable<string> Check(string where, string text, TagCatalog catalog)
        {
            if (!HasBraces(text)) yield break;
            IReadOnlyList<Segment> segments;
            string? error = null;
            try
            {
                segments = Parse(text);
            }
            catch (FormatException ex)
            {
                segments = Array.Empty<Segment>();
                error = ex.Message;
            }

            if (error != null)
            {
                yield return where + ": " + error;
                yield break;
            }

            foreach (var placeholder in segments.Where(s => s.Placeholder != null).Select(s => s.Placeholder!.Resolve(t => catalog.FindBlock(t) != null)))
            {
                var block = catalog.FindBlock(placeholder.Tag);
                if (block is null)
                    yield return where + ": " + placeholder + "의 태그(블록) '" + placeholder.Tag + "'가 없다.";
                else if (placeholder.Item != null && block.FindItem(placeholder.Item) is null)
                    yield return where + ": " + placeholder + "의 블록 " + block.Name + "에 항목 '" + placeholder.Item + "'가 없다.";
                else if (placeholder.Item is null && block.Items.Count != 1)
                    yield return where + ": " + placeholder + "의 블록 " + block.Name + "에는 항목이 " + block.Items.Count + "개라 {" + placeholder.Tag + ".항목}처럼 적어야 한다.";
            }
        }
    }
}
