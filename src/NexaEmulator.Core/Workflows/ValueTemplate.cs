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
    /// <item><c>{태그.항목+1%}</c>: 더한 값이 읽은 항목의 폭(I·SI, 워드·비트 수)을 넘으면 돌아간다. 1워드 I는 65535+1이 0, SI는 32767+1이 -32768.</item>
    /// <item><c>{$이름}</c>, <c>{$이름+1}</c>: 실행 변수(var.set·var.random·반복의 차례)의 값. 없는 변수면 실패한다.</item>
    /// <item><c>{$이름:00}</c>, <c>{$이름+1:00}</c>: 수의 앞을 0으로 채워 자리를 맞춘다(1 → 01).</item>
    /// <item><c>{PORT_{$port:00}.ID}</c>: 태그·항목 이름 안에 변수를 넣는다(<see cref="NameTemplate"/>). 이름이 변수로 시작하면 <c>{ {$port}.ID}</c>처럼 띄운다.</item>
    /// <item><c>{{</c>, <c>}}</c>: 중괄호 글자 자체.</item>
    /// </list>
    /// 끝의 "-숫자"는 이름일 수도 있다. 그 이름 전체로 된 항목·태그가 있으면 그것을 읽고(<c>{BLK.STEP-1}</c>은 항목 STEP-1),
    /// 없으면 더하기로 읽는다. 늘 빼기로 읽게 하려면 <c>{BLK.STEP - 1}</c>처럼 띄운다.
    /// 예: 응답 LOT_ID에 <c>{EQ01_LOT_START_REQ.LOT_ID}</c>, 순번에 <c>{EQ01_LOT_START_REQ.SEQ+1}</c>.
    /// </summary>
    public static class ValueTemplate
    {
        // 끝의 +수·-수(와 돌아가기 %)만 더하기로 읽는다. "EQ-01.QTY+1"은 EQ-01.QTY와 +1이다(가운데 "-01."은 끝이 아니라 이름이다).
        private static readonly Regex OffsetPattern = new Regex(@"^(?<ref>.+?)\s*(?<sign>[+-])\s*(?<num>\d+(?:\.\d+)?)\s*(?<wrap>%)?$", RegexOptions.CultureInvariant);

        private static readonly Regex FormatPattern = new Regex(@"^(?<body>[^:]+?)\s*:\s*(?<format>0+)$", RegexOptions.CultureInvariant);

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

                    var end = CloseOf(text, i);
                    var inner = end < 0 ? null : text.Substring(i + 1, end - i - 1);
                    if (inner is null)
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

        /// <summary>{를 닫는 }의 자리. 안에는 이름에 넣는 {$변수}만 올 수 있다. 없으면 -1.</summary>
        private static int CloseOf(string text, int open)
        {
            for (var i = open + 1; i < text.Length; i++)
            {
                if (text[i] == '}') return i;
                if (text[i] != '{') continue;
                if (i + 1 >= text.Length || text[i + 1] != '$') return -1;
                i = text.IndexOfAny(new[] { '{', '}' }, i + 1);
                if (i < 0 || text[i] == '{') return -1;
            }

            return -1;
        }

        /// <summary>자리표시를 장치의 지금 값으로 바꾼다. 중괄호가 없으면 글을 그대로 돌려준다.</summary>
        public static string Expand(string text, PlcDevice device) => Expand(text, device, null);

        /// <summary>자리표시를 장치의 지금 값과 실행 변수(<c>{$이름}</c>)로 바꾼다.</summary>
        public static string Expand(string text, PlcDevice device, IReadOnlyDictionary<string, string>? variables) => Expand(text, device, variables, null);

        /// <param name="resolved">이름 안의 변수를 푼 것을 적어 둘 곳.</param>
        internal static string Expand(string text, PlcDevice device, IReadOnlyDictionary<string, string>? variables, ICollection<ResolvedName>? resolved)
        {
            if (device is null) throw new ArgumentNullException(nameof(device));
            var catalog = device.Catalog;
            return Expand(text, (tag, item) => !IsVariable(tag) && Has(catalog, tag, item),
                (tag, item) => IsVariable(tag) ? Variable(variables, tag, item) : device.ReadItem(tag, item),
                (tag, item) => IsVariable(tag) ? null : RangeOf(catalog, tag, item),
                placeholder => placeholder.ExpandNames(catalog, variables, resolved));
        }

        /// <summary>자리표시·조건의 이름이 실행 변수(<c>$이름</c>)인지.</summary>
        public static bool IsVariable(string? reference) => reference != null && reference.StartsWith("$", StringComparison.Ordinal);

        /// <summary>실행 변수 <c>$이름</c>의 값. 없으면 <see cref="FormatException"/>.</summary>
        public static string Variable(IReadOnlyDictionary<string, string>? variables, string reference, string? item = null)
        {
            var name = reference.Substring(1);
            if (item != null) throw new FormatException("$" + name + "." + item + ": 변수에는 항목이 없다($이름만 쓴다).");
            if (!RunVariables.IsValidName(name)) throw new FormatException("변수 이름 '" + name + "'이 틀렸다. 글자·숫자·_로 쓰고 숫자로 시작하지 않는다.");
            if (variables != null && variables.TryGetValue(name, out var value)) return value;
            throw new FormatException("변수 $" + name + "가 없다. var.set·var.random으로 먼저 정한다.");
        }

        /// <param name="hasTag">그 이름의 태그(블록)가 있는지. 이름이 "-숫자"로 끝나 더하기와 헷갈릴 때 고른다.</param>
        /// <param name="read">태그·항목(비우면 null)의 지금 값.</param>
        public static string Expand(string text, Func<string, bool> hasTag, Func<string, string?, string> read)
        {
            if (hasTag is null) throw new ArgumentNullException(nameof(hasTag));
            return Expand(text, (tag, item) => item is null && hasTag(tag), read, null);
        }

        /// <param name="has">태그(항목이 null)나 태그의 그 항목이 있는지. 이름이 "-숫자"로 끝나 더하기와 헷갈릴 때 고른다.</param>
        /// <param name="read">태그·항목(비우면 null)의 지금 값.</param>
        /// <param name="range">돌아가기(<c>%</c>)에 쓸 그 항목의 값 범위. 정수 항목이 아니면 null.</param>
        public static string Expand(string text, Func<string, string?, bool> has, Func<string, string?, string> read, Func<string, string?, WrapRange?>? range) =>
            Expand(text, has, read, range, null);

        private static string Expand(string text, Func<string, string?, bool> has, Func<string, string?, string> read, Func<string, string?, WrapRange?>? range,
            Func<Placeholder, Placeholder>? names)
        {
            if (text is null) throw new ArgumentNullException(nameof(text));
            if (has is null) throw new ArgumentNullException(nameof(has));
            if (read is null) throw new ArgumentNullException(nameof(read));
            if (!HasBraces(text)) return text;
            var result = new StringBuilder();
            foreach (var segment in Parse(text))
            {
                if (segment.Placeholder is null)
                {
                    result.Append(segment.Literal);
                    continue;
                }

                var placeholder = (names is null ? segment.Placeholder : names(segment.Placeholder)).Resolve(has);
                var value = read(placeholder.Tag, placeholder.Item);
                result.Append(placeholder.Apply(value, placeholder.Wrap ? range?.Invoke(placeholder.Tag, placeholder.Item) : null));
            }

            return result.ToString();
        }

        /// <summary>글 안의 자리표시에서 태그 이름만 바꾼다(더하기·돌리기와 나머지 글은 그대로). 읽지 못하는 글은 그대로 돌려준다.</summary>
        public static string Rewrite(string text, TagRename rename)
        {
            if (text is null) throw new ArgumentNullException(nameof(text));
            if (rename is null) throw new ArgumentNullException(nameof(rename));
            if (!HasBraces(text)) return text;
            IReadOnlyList<Segment> segments;
            try
            {
                segments = Parse(text);
            }
            catch (FormatException)
            {
                return text;
            }

            var changed = false;
            var result = new StringBuilder();
            foreach (var segment in segments)
            {
                if (segment.Placeholder is null)
                {
                    result.Append(segment.Literal!.Replace("{", "{{").Replace("}", "}}"));
                    continue;
                }

                var renamed = segment.Placeholder.Rewrite(rename);
                changed |= renamed != segment.Placeholder.Source;
                result.Append('{').Append(renamed).Append('}');
            }

            return changed ? result.ToString() : text;
        }

        /// <summary><paramref name="whole"/>이 <paramref name="name"/>에 더하기·돌리기를 붙인 글인지(<c>A.COUNT+1%</c>와 <c>A.COUNT</c>).</summary>
        internal static bool IsSumOf(string whole, string name)
        {
            var match = OffsetPattern.Match(whole);
            return match.Success && match.Groups["ref"].Value.Trim() == name;
        }

        private static bool Has(TagCatalog catalog, string tag, string? item)
        {
            var block = catalog.FindBlock(tag);
            return block != null && (item is null || block.FindItem(item) != null);
        }

        private static WrapRange? RangeOf(TagCatalog catalog, string tag, string? item)
        {
            var block = catalog.FindBlock(tag);
            if (block is null) return null;
            var found = item is null ? (block.Items.Count == 1 ? block.Items[0] : null) : block.FindItem(item);
            return found is null ? null : RangeOf(block, found);
        }

        /// <summary>
        /// 항목 값이 도는 범위. 정수(I·SI)만: 워드 항목은 워드 수×16비트(최대 64), 비트 장치·워드 비트 항목은 점(비트) 수다.
        /// 16의 배수가 아닌 비트 수는 부호 없이 본다. Multiplier를 곱한 값으로 돌려준다. 정수 항목이 아니면 null.
        /// </summary>
        public static WrapRange? RangeOf(PlcBlock block, PlcItem item)
        {
            if (block is null) throw new ArgumentNullException(nameof(block));
            if (item is null) throw new ArgumentNullException(nameof(item));
            if (item.Representation != ItemRepresentation.I && item.Representation != ItemRepresentation.SI) return null;
            if (!(item.Multiplier > 0) || double.IsInfinity(item.Multiplier)) return null;
            var signed = item.Representation == ItemRepresentation.SI;
            int bits;
            if (block.IsBitDevice || item.IsWordBit)
            {
                bits = item.Points;
                if (bits % 16 != 0) signed = false;
            }
            else
            {
                bits = item.Points * 16;
            }

            var size = 1m;
            for (var i = 0; i < Math.Min(bits, 64); i++) size *= 2;
            decimal multiplier;
            try
            {
                multiplier = (decimal)item.Multiplier;
            }
            catch (OverflowException)
            {
                return null;
            }

            return new WrapRange((signed ? -size / 2 : 0) * multiplier, size * multiplier);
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

        /// <summary>돌아가기(<c>%</c>)의 값 범위: <see cref="Min"/>부터 <see cref="Size"/>개(Multiplier를 곱한 단위).</summary>
        public sealed class WrapRange
        {
            public WrapRange(decimal min, decimal size)
            {
                if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));
                Min = min;
                Size = size;
            }

            public decimal Min { get; }

            public decimal Size { get; }

            /// <summary>범위 안으로 돌린 값.</summary>
            public decimal Wrap(decimal value)
            {
                var shifted = (value - Min) % Size;
                if (shifted < 0) shifted += Size;
                return Min + shifted;
            }
        }

        /// <summary><c>{태그.항목+수}</c> 하나.</summary>
        public sealed class Placeholder
        {
            private Placeholder(string source, int length, string tag, string? item, decimal? offset, bool wrap, string format, Placeholder? whole)
            {
                Format = format;
                Length = length;
                Source = source;
                Tag = tag;
                Item = item;
                Offset = offset;
                Wrap = wrap;
                Whole = whole;
            }

            /// <summary>중괄호 안의 글 그대로.</summary>
            public string Source { get; }

            public string Tag { get; }

            /// <summary>항목 이름. 비웠으면 null(항목이 하나뿐인 블록).</summary>
            public string? Item { get; }

            /// <summary><see cref="Source"/>에서 이름이 차지하는 앞부분의 길이(뒤는 더하기·돌리기).</summary>
            private int Length { get; }

            /// <summary>더할 수(빼기는 음수). 없으면 null.</summary>
            public decimal? Offset { get; }

            /// <summary>더한 값을 항목 폭에 맞춰 돌린다(끝의 <c>%</c>).</summary>
            public bool Wrap { get; }

            /// <summary>변수 값의 자리 맞추기(<c>:00</c>의 00). 없으면 빈 글.</summary>
            public string Format { get; }

            /// <summary>태그나 항목 이름에 변수가 들었는지.</summary>
            public bool HasVariableNames => !IsVariable(Tag) && (NameTemplate.HasVariables(Tag) || NameTemplate.HasVariables(Item));

            /// <summary>끝의 "-숫자"를 더하기로 읽지 않았을 때의 해석(이름이 "EQ-01"이나 항목 "STEP-1"처럼 끝날 때).</summary>
            private Placeholder? Whole { get; }

            public override string ToString() => "{" + Source + "}";

            internal static Placeholder Parse(string inner)
            {
                var source = inner.Trim();
                if (source.Length == 0) throw new FormatException("{} 안이 비어 있다. {태그.항목}처럼 쓴다.");
                var format = string.Empty;
                var body = source;
                if (IsVariable(source))
                {
                    var pad = FormatPattern.Match(source);
                    if (pad.Success)
                    {
                        format = pad.Groups["format"].Value;
                        body = pad.Groups["body"].Value;
                    }
                }

                var whole = Reference(source, body, null, false, format, null);
                var match = OffsetPattern.Match(body);
                if (!match.Success) return whole;
                var number = decimal.Parse(match.Groups["num"].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
                var offset = match.Groups["sign"].Value == "-" ? -number : number;
                return Reference(source, match.Groups["ref"].Value.Trim(), offset, match.Groups["wrap"].Success, format, whole);
            }

            private static Placeholder Reference(string source, string reference, decimal? offset, bool wrap, string format, Placeholder? whole)
            {
                var dot = reference.IndexOf('.');
                var tag = (dot < 0 ? reference : reference.Substring(0, dot)).Trim();
                var item = dot < 0 ? null : reference.Substring(dot + 1).Trim();
                if (tag.Length == 0) throw new FormatException("{" + source + "}에 태그 이름이 없다.");
                return new Placeholder(source, reference.Length, tag, string.IsNullOrEmpty(item) ? null : item, offset, wrap, format, whole);
            }

            /// <summary>이름 안의 변수를 푼 자리표시. 풀린 이름이 장치에 없으면 변수 값까지 적은 예외를 낸다.</summary>
            internal Placeholder ExpandNames(TagCatalog catalog, IReadOnlyDictionary<string, string>? variables, ICollection<ResolvedName>? resolved)
            {
                if (!HasVariableNames) return this;

                // 끝의 "-숫자"가 이름인지는 푼 이름으로 본다.
                if (Whole != null)
                {
                    var tagOfWhole = NameTemplate.Expand(Whole.Tag, variables);
                    var itemOfWhole = Whole.Item is null ? null : NameTemplate.Expand(Whole.Item, variables);
                    if (Has(catalog, tagOfWhole, itemOfWhole))
                    {
                        NameTemplate.Expand(Whole.Tag, Whole.Item, catalog, variables, resolved, inValue: true);
                        return new Placeholder(Source, Length, tagOfWhole, itemOfWhole, null, false, Format, null);
                    }
                }

                var (tag, item) = NameTemplate.Expand(Tag, Item, catalog, variables, resolved, inValue: true);
                return new Placeholder(Source, Length, tag, item, Offset, Wrap, Format, null);
            }

            /// <summary>
            /// 이름을 바꾼 중괄호 안의 글. "STEP-1"처럼 이름인지 빼기인지 모를 때는 이름 전체를 먼저 물어보고, 그대로면 앞부분을 묻는다.
            /// </summary>
            internal string Rewrite(TagRename rename)
            {
                if (IsVariable(Tag)) return Source;
                if (Whole != null)
                {
                    // 태그만 바뀌었으면 앞부분도 물어야 한다({A.STEP+1}에서 A와 STEP이 함께 바뀌는 경우).
                    var (wholeTag, wholeItem) = rename(Whole.Tag, Whole.Item);
                    if (Whole.Item is null ? wholeTag != Whole.Tag : wholeItem != Whole.Item) return wholeItem is null ? wholeTag : wholeTag + "." + wholeItem;
                }

                var (tag, item) = rename(Tag, Item);
                if (tag == Tag && item == Item) return Source;
                return (item is null ? tag : tag + "." + item) + Source.Substring(Length);
            }

            /// <summary>
            /// 끝까지 이름으로 읽은 태그·항목(<c>{BLK.STEP-1}</c>의 항목 STEP-1, <c>{EQ-01}</c>의 태그 EQ-01)이 있으면 먼저 그것을 쓰고,
            /// 없으면 끝의 +수·-수를 더하기로 읽는다.
            /// </summary>
            /// <param name="has">태그(항목이 null)나 태그의 그 항목이 있는지.</param>
            public Placeholder Resolve(Func<string, string?, bool> has)
            {
                if (has is null) throw new ArgumentNullException(nameof(has));
                if (Whole != null && has(Whole.Tag, Whole.Item)) return Whole;
                return this;
            }

            /// <summary>읽은 값에 더하기를 한다. 더하기가 없으면 값 그대로.</summary>
            /// <param name="range">돌아가기(<c>%</c>)를 적었으면 그 항목의 값 범위. 없으면(정수 항목이 아니면) 실패한다.</param>
            public string Apply(string value, WrapRange? range = null) => NameTemplate.Pad(Add(value, range), Format, ToString());

            private string Add(string value, WrapRange? range)
            {
                if (Offset is null) return value;
                var offset = Offset.Value;
                var text = value.Trim();
                if (Wrap)
                {
                    if (range is null) throw new FormatException(ToString() + ": 정수(I·SI) 항목이 아니라 폭에 맞춰 돌릴(%) 수 없다.");
                    if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var current))
                        throw new FormatException(ToString() + ": 값 '" + value + "'이 수가 아니라 " + Sign(offset) + "를 할 수 없다.");
                    return range.Wrap(current + offset).ToString(CultureInfo.InvariantCulture);
                }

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
        public static IEnumerable<string> Check(string where, string text, TagCatalog catalog) => Find(where, text, catalog).Select(p => p.ToString());

        internal static IEnumerable<TagProblem> Find(string where, string text, TagCatalog catalog)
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
                yield return new TagProblem(where, error);
                yield break;
            }

            foreach (var placeholder in segments.Where(s => s.Placeholder != null).Select(s => s.Placeholder!.Resolve((t, i) => !IsVariable(t) && Has(catalog, t, i))))
            {
                if (IsVariable(placeholder.Tag))
                {
                    // 변수는 실행할 때 생긴다. 이름 꼴과 항목·돌리기만 본다.
                    var name = placeholder.Tag.Substring(1);
                    if (!RunVariables.IsValidName(name)) yield return new TagProblem(where, placeholder + "의 변수 이름 '" + name + "'이 틀렸다(글자·숫자·_, 숫자로 시작하지 않음).");
                    else if (placeholder.Item != null) yield return new TagProblem(where, placeholder + ": 변수에는 항목이 없다.");
                    else if (placeholder.Wrap) yield return new TagProblem(where, placeholder + ": 변수에는 폭에 맞춰 돌리기(%)를 쓰지 않는다.");
                    continue;
                }

                if (placeholder.HasVariableNames)
                {
                    var problem = NameTemplate.Problem(placeholder.Tag, placeholder.Item, catalog, needsOneItem: true);
                    if (problem != null) yield return new TagProblem(where, placeholder + ": " + problem.Value.Message);
                    continue;
                }

                var block = catalog.FindBlock(placeholder.Tag);
                if (block is null)
                {
                    var missing = catalog.MissingBlock(placeholder.Tag);
                    yield return new TagProblem(where, placeholder + "의 태그(블록) '" + placeholder.Tag + "'가 없다." + missing.HintInList("}", "{"), missing);
                }
                else if (placeholder.Item != null && block.FindItem(placeholder.Item) is null)
                {
                    var missing = catalog.MissingItem(block, placeholder.Tag, placeholder.Item);
                    yield return new TagProblem(where, placeholder + "의 블록 " + block.Name + "에 항목 '" + placeholder.Item + "'가 없다." + missing.HintInList("}", "{"), missing);
                }
                else if (placeholder.Item is null && block.Items.Count != 1)
                    yield return new TagProblem(where, placeholder + "의 블록 " + block.Name + "에는 항목이 " + block.Items.Count + "개라 {" + placeholder.Tag + ".항목}처럼 적어야 한다.");
                else if (placeholder.Wrap && RangeOf(catalog, placeholder.Tag, placeholder.Item) is null)
                    yield return new TagProblem(where, placeholder + "의 항목은 정수(I·SI)가 아니라 폭에 맞춰 돌릴(%) 수 없다.");
            }
        }
    }
}
