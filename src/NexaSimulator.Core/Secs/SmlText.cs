using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using NexaGEM.Abstractions;

namespace NexaSimulator.Secs
{
    /// <summary>이름이 붙은 SECS 항목. SECS 메시지에는 이름이 없으므로 이름은 로그나 SMD에서 온다.</summary>
    public sealed class NamedItem
    {
        private static readonly IReadOnlyList<NamedItem> None = new NamedItem[0];

        public NamedItem(Item item, string name, IReadOnlyList<NamedItem>? children = null)
        {
            Item = item ?? throw new ArgumentNullException(nameof(item));
            Name = name ?? string.Empty;
            Children = children ?? None;
        }

        public Item Item { get; }

        public string Name { get; }

        public IReadOnlyList<NamedItem> Children { get; }

        /// <summary>글에 A·J 항목으로 담지 못하는 글자(한글 등)가 있어 <c>?</c>로 바뀌었는지. 그대로 보내면 로그와 다른 값이 나간다.</summary>
        public bool HasLostText { get; internal set; }

        /// <summary>이름 없는 항목으로 감싼다.</summary>
        public static NamedItem From(Item item) => new NamedItem(item, string.Empty, item.Items.Select(From).ToArray());
    }

    /// <summary>
    /// 본문을 SML 표기로 읽고 쓴다. 로그마다 표기가 조금씩 달라 <c>&lt;L[2]</c>, <c>&lt;L [2]</c>, <c>&lt;L,2</c>, <c>이름=&lt;U4 1&gt;</c>,
    /// 작은따옴표, <c>/* 주석 */</c>을 모두 받는다. 쓰는 표기(<c>&lt;L [2] &lt;A "x"&gt; &lt;U4 1&gt;&gt;</c>)는 NexaGEM의 글 표기와 같다.
    /// </summary>
    public static class SmlText
    {
        private const int MaxDepth = 64;

        private static readonly char[] Separators = { ' ', ',', '\t', '\r', '\n' };

        /// <summary>태그를 SECS 형식으로.</summary>
        public static SecsFormat FormatOf(string tag)
        {
            switch ((tag ?? string.Empty).ToUpperInvariant())
            {
                case "L": return SecsFormat.List;
                case "A": return SecsFormat.ASCII;
                case "J": return SecsFormat.JIS8;
                case "B": return SecsFormat.Binary;
                case "BOOLEAN":
                case "BOOL":
                case "TF": return SecsFormat.Boolean;
                case "U1": return SecsFormat.U1;
                case "U2": return SecsFormat.U2;
                case "U4": return SecsFormat.U4;
                case "U8": return SecsFormat.U8;
                case "I1": return SecsFormat.I1;
                case "I2": return SecsFormat.I2;
                case "I4": return SecsFormat.I4;
                case "I8": return SecsFormat.I8;
                case "F4": return SecsFormat.F4;
                case "F8": return SecsFormat.F8;
                default: throw new FormatException("모르는 형식 '" + tag + "'");
            }
        }

        /// <summary>SECS 형식을 SMD 태그로.</summary>
        public static string TagOf(SecsFormat format)
        {
            switch (format)
            {
                case SecsFormat.List: return "L";
                case SecsFormat.ASCII: return "A";
                case SecsFormat.JIS8: return "J";
                case SecsFormat.Binary: return "B";
                case SecsFormat.Boolean: return "BOOLEAN";
                default: return format.ToString().ToUpperInvariant();
            }
        }

        /// <summary>값 글로 리스트가 아닌 항목을 만든다. 숫자는 빈칸이나 쉼표로 나눈다.</summary>
        public static Item Build(SecsFormat format, string text)
        {
            if (format == SecsFormat.ASCII) return Item.A(text);
            if (format == SecsFormat.JIS8) return Item.J(text);
            var words = (text ?? string.Empty).Split(Separators, StringSplitOptions.RemoveEmptyEntries);
            var c = CultureInfo.InvariantCulture;
            switch (format)
            {
                case SecsFormat.Binary: return Item.B(Array.ConvertAll(words, Byte));
                case SecsFormat.Boolean: return Item.Boolean(Array.ConvertAll(words, Bool));
                case SecsFormat.U1: return Item.U1(Array.ConvertAll(words, Byte));
                case SecsFormat.U2: return Item.U2(Array.ConvertAll(words, w => ushort.Parse(w, c)));
                case SecsFormat.U4: return Item.U4(Array.ConvertAll(words, w => uint.Parse(w, c)));
                case SecsFormat.U8: return Item.U8(Array.ConvertAll(words, w => ulong.Parse(w, c)));
                case SecsFormat.I1: return Item.I1(Array.ConvertAll(words, w => sbyte.Parse(w, c)));
                case SecsFormat.I2: return Item.I2(Array.ConvertAll(words, w => short.Parse(w, c)));
                case SecsFormat.I4: return Item.I4(Array.ConvertAll(words, w => int.Parse(w, c)));
                case SecsFormat.I8: return Item.I8(Array.ConvertAll(words, w => long.Parse(w, c)));
                case SecsFormat.F4: return Item.F4(Array.ConvertAll(words, w => float.Parse(w, c)));
                case SecsFormat.F8: return Item.F8(Array.ConvertAll(words, w => double.Parse(w, c)));
                default: throw new FormatException("값으로 만들 수 없는 형식 " + format);
            }
        }

        private static byte Byte(string word) =>
            word.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? byte.Parse(word.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                : byte.Parse(word, CultureInfo.InvariantCulture);

        private static bool Bool(string word)
        {
            switch (word.ToUpperInvariant())
            {
                case "TRUE":
                case "T":
                case "1":
                case "0X01":
                    return true;
                case "FALSE":
                case "F":
                case "0":
                case "0X00":
                    return false;
                default:
                    throw new FormatException("참/거짓이 아닌 값 '" + word + "'");
            }
        }

        /// <summary>리스트가 아닌 항목의 값 글. <see cref="Build"/>로 되돌릴 수 있다.</summary>
        public static string ValueOf(Item item)
        {
            var c = CultureInfo.InvariantCulture;
            switch (item.Format)
            {
                case SecsFormat.ASCII:
                case SecsFormat.JIS8:
                    return item.GetString();
                case SecsFormat.Binary: return string.Join(" ", item.RawData.ToArray().Select(b => "0x" + b.ToString("X2", c)));
                case SecsFormat.Boolean: return string.Join(" ", item.GetValues<bool>());
                case SecsFormat.U1: return string.Join(" ", item.GetValues<byte>());
                case SecsFormat.U2: return string.Join(" ", item.GetValues<ushort>());
                case SecsFormat.U4: return string.Join(" ", item.GetValues<uint>());
                case SecsFormat.U8: return string.Join(" ", item.GetValues<ulong>());
                case SecsFormat.I1: return string.Join(" ", item.GetValues<sbyte>());
                case SecsFormat.I2: return string.Join(" ", item.GetValues<short>());
                case SecsFormat.I4: return string.Join(" ", item.GetValues<int>());
                case SecsFormat.I8: return string.Join(" ", item.GetValues<long>());
                case SecsFormat.F4: return string.Join(" ", item.GetValues<float>().Select(v => v.ToString("R", c)));
                case SecsFormat.F8: return string.Join(" ", item.GetValues<double>().Select(v => v.ToString("R", c)));
                default: return string.Empty;
            }
        }

        /// <summary>리스트가 아닌 항목에 든 값의 수(글자는 글자 수).</summary>
        public static int CountOf(Item item) => item.Count;

        /// <summary>들여쓴 여러 줄 SML. 정의를 주면 항목 이름을 <c>이름=</c>으로 붙인다.</summary>
        public static string Write(Item item, SmdItem? names = null)
        {
            var text = new StringBuilder();
            Write(text, item, names, 0, true);
            return text.ToString();
        }

        /// <summary>한 줄 SML. 로그 한 줄이나 목록의 미리 보기에 쓴다.</summary>
        public static string WriteLine(Item item)
        {
            var text = new StringBuilder();
            Write(text, item, null, 0, false);
            return text.ToString();
        }

        private static void Write(StringBuilder text, Item item, SmdItem? names, int depth, bool lines)
        {
            if (lines) text.Append(' ', depth * 2);
            var name = names?.Name;
            if (!string.IsNullOrEmpty(name) && IsPlainName(name!)) text.Append(name).Append('=');
            text.Append('<').Append(TagOf(item.Format)).Append(" [").Append(item.Count).Append(']');
            if (item.Format == SecsFormat.List)
            {
                for (var i = 0; i < item.Count; i++)
                {
                    text.Append(lines ? '\n' : ' ');
                    Write(text, item.Items[i], ChildFor(names, i), depth + 1, lines);
                }

                if (item.Count > 0 && lines) text.Append('\n').Append(' ', depth * 2);
                text.Append('>');
                return;
            }

            var value = ValueOf(item);
            if (item.Format == SecsFormat.ASCII || item.Format == SecsFormat.JIS8) text.Append(" \"").Append(Escape(value)).Append('"');
            else if (value.Length > 0) text.Append(' ').Append(value);
            text.Append('>');
        }

        /// <summary>리스트의 i번째 항목에 맞는 정의. 되풀이되는 가변 리스트는 늘 첫 항목의 정의다.</summary>
        internal static SmdItem? ChildFor(SmdItem? list, int index)
        {
            if (list is null || list.Format != "L") return null;
            if (list.Repeats) return list.Children.FirstOrDefault();
            return index < list.Children.Count ? list.Children[index] : null;
        }

        private static bool IsPlainName(string name) =>
            name.All(ch => char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' || ch == '.' || ch == '#' || ch == '/');

        private static string Escape(string value)
        {
            var text = new StringBuilder();
            foreach (var ch in value)
            {
                if (ch == '\\' || ch == '"') text.Append('\\').Append(ch);
                else if (ch < ' ' || ch == 0x7F) text.Append("\\x").Append(((int)ch).ToString("X2", CultureInfo.InvariantCulture));
                else text.Append(ch);
            }

            return text.ToString();
        }

        /// <summary><paramref name="position"/>부터 항목 하나를 읽고, 그 뒤로 자리를 옮긴다.</summary>
        /// <param name="text">본문 글.</param>
        /// <param name="position">읽기 시작할 자리.</param>
        /// <param name="countNotes">
        /// 주면, 적힌 개수(<c>[3]</c>, <c>,3</c>, <c>[1..20]</c>)와 실제 내용이 다른 곳을 여기에 적는다. 내용은 적힌 대로 읽는다.
        /// </param>
        public static NamedItem Read(string text, ref int position, ICollection<string>? countNotes = null)
        {
            var reader = new Reader(text ?? string.Empty, position, countNotes);
            var item = reader.Item(0, null, 0);
            position = reader.Position;
            return item;
        }

        /// <summary>글 전체를 항목 하나로 읽는다. 항목 뒤에 다른 글이 남으면 틀린 것으로 본다.</summary>
        public static NamedItem Read(string text, ICollection<string>? countNotes = null)
        {
            var position = 0;
            var item = Read(text, ref position, countNotes);
            var rest = (text ?? string.Empty).Substring(position).Trim();
            if (rest.Length > 0) throw new FormatException("항목 뒤에 '" + (rest.Length > 20 ? rest.Substring(0, 20) + "…" : rest) + "'이 남았다.");
            return item;
        }

        private sealed class Reader
        {
            private readonly string _text;
            private readonly ICollection<string>? _countNotes;

            public Reader(string text, int position, ICollection<string>? countNotes)
            {
                _text = text;
                _countNotes = countNotes;
                Position = position;
            }

            public int Position { get; private set; }

            private bool AtEnd => Position >= _text.Length;

            private char Now => AtEnd ? throw new FormatException("본문이 중간에 끊겼다.") : _text[Position];

            /// <param name="depth">리스트 깊이.</param>
            /// <param name="parent">이 항목이 든 리스트의 자리. 맨 위면 null.</param>
            /// <param name="index">리스트 안에서 몇 번째인지(1부터).</param>
            public NamedItem Item(int depth, string? parent, int index)
            {
                if (depth > MaxDepth) throw new FormatException("리스트가 너무 깊다.");
                Skip();
                var name = Name();
                Expect('<');
                Skip();
                var start = Position;
                while (IsAsciiLetterOrDigit(Now)) Position++;
                var format = FormatOf(_text.Substring(start, Position - start));
                var declared = SkipCommaCount(format);
                Skip();
                if (Now == '[')
                {
                    var open = Position + 1;
                    while (Now != ']') Position++;
                    declared = DeclaredCount(_text.Substring(open, Position - open)) ?? declared;
                    Position++;
                }

                var own = name.Length > 0 ? name : parent is null ? TagOf(format) : TagOf(format) + "[" + index + "]";
                var path = parent is null ? own : parent + "/" + own;
                NamedItem result;
                if (format == SecsFormat.List)
                {
                    var children = new List<NamedItem>();
                    for (Skip(); Now != '>'; Skip()) children.Add(Item(depth + 1, path, children.Count + 1));
                    result = new NamedItem(NexaGEM.Abstractions.Item.L(children.Select(c => c.Item)), name, children);
                    if (declared is not null && (children.Count < declared.Value.Min || children.Count > declared.Value.Max))
                        _countNotes?.Add(path + ": 개수 표기는 " + CountText(declared.Value) + "인데 항목이 " + children.Count + "개다.");
                }
                else
                {
                    var from = Position;
                    var leaf = Leaf(format);
                    result = new NamedItem(leaf, name);
                    var text = format == SecsFormat.ASCII || format == SecsFormat.JIS8;

                    // 한글처럼 한 글자가 여러 바이트인 글은 로그마다 세는 법이 달라 보지 않는다.
                    var countable = !text || IsAscii(from, Position);
                    result.HasLostText = !countable && leaf.GetString().IndexOf('?') >= 0;

                    // 바이트 수로 적는 로그도 있다(<U4 [4] 1>). 값의 수와 바이트 수 가운데 하나만 맞으면 된다.
                    if (declared is not null && countable && (leaf.Count < declared.Value.Min || leaf.Count > declared.Value.Max) &&
                        !(declared.Value.Min == declared.Value.Max && declared.Value.Min == (long)leaf.Count * SizeOf(format)))
                    {
                        _countNotes?.Add(path + ": 개수 표기는 " + CountText(declared.Value) + "인데 " + (text ? "글자가 " : "값이 ") + leaf.Count + "개다.");
                    }
                }

                Skip();
                Expect('>');
                return result;
            }

            private bool IsAscii(int from, int to)
            {
                for (var i = from; i < to && i < _text.Length; i++)
                {
                    if (_text[i] > 127) return false;
                }

                return true;
            }

            private static string CountText((int Min, int Max) count) =>
                count.Min == count.Max ? count.Min.ToString(CultureInfo.InvariantCulture)
                : count.Min + ".." + (count.Max == int.MaxValue ? "n" : count.Max.ToString(CultureInfo.InvariantCulture));

            /// <summary>대괄호 안의 개수. <c>3</c>, <c>3/1</c>(개수/길이 바이트 수), <c>1..20</c>, <c>0..n</c>을 읽는다. 그 밖의 글이면 null.</summary>
            private static (int Min, int Max)? DeclaredCount(string inside)
            {
                var text = inside.Trim();
                var slash = text.IndexOf('/');
                if (slash >= 0) text = text.Substring(0, slash).Trim();
                var dots = text.IndexOf("..", StringComparison.Ordinal);
                var first = dots < 0 ? text : text.Substring(0, dots).Trim();
                var last = dots < 0 ? first : text.Substring(dots + 2).Trim();
                if (!Small(first, out var min)) return null;
                if (Small(last, out var max)) return max < min ? ((int, int)?)null : (min, max);
                return dots >= 0 && last.Length > 0 && last.All(char.IsLetter) ? (min, int.MaxValue) : ((int, int)?)null;
            }

            private static bool Small(string digits, out int number)
            {
                number = 0;
                return digits.Length > 0 && digits.Length <= 9 && digits.All(ch => ch >= '0' && ch <= '9') &&
                       int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out number);
            }

            private static int SizeOf(SecsFormat format)
            {
                switch (format)
                {
                    case SecsFormat.U2:
                    case SecsFormat.I2:
                        return 2;
                    case SecsFormat.U4:
                    case SecsFormat.I4:
                    case SecsFormat.F4:
                        return 4;
                    case SecsFormat.U8:
                    case SecsFormat.I8:
                    case SecsFormat.F8:
                        return 8;
                    default:
                        return 1;
                }
            }

            /// <summary>
            /// <c>&lt;L,2</c>, <c>&lt;A,5 "…"&gt;</c>처럼 쉼표로 적은 개수를 건너뛰고 그 수를 돌려준다. <c>&lt;U4,7&gt;</c>의 7은 값이라 건너뛰지 않는다.
            /// </summary>
            private (int Min, int Max)? SkipCommaCount(SecsFormat format)
            {
                if (Now != ',') return null;
                var end = Position + 1;
                while (end < _text.Length && _text[end] >= '0' && _text[end] <= '9') end++;
                if (end == Position + 1) return null;
                var after = end;
                while (after < _text.Length && char.IsWhiteSpace(_text[after])) after++;
                if (format != SecsFormat.List && (after >= _text.Length || _text[after] == '>' || _text[after] == ',')) return null;
                var counted = Small(_text.Substring(Position + 1, end - Position - 1), out var count);
                Position = end;
                return counted ? (count, count) : ((int, int)?)null;
            }

            private Item Leaf(SecsFormat format)
            {
                if (format == SecsFormat.ASCII || format == SecsFormat.JIS8)
                {
                    Skip();
                    return Build(format, Now == '"' || Now == '\'' ? Quoted() : UntilClose().Trim());
                }

                try
                {
                    return Build(format, UntilClose());
                }
                catch (OverflowException ex)
                {
                    throw new FormatException(format + " 범위를 벗어난 값", ex);
                }
            }

            private string UntilClose()
            {
                var start = Position;
                while (Now != '>') Position++;
                return StripComments(_text.Substring(start, Position - start));
            }

            /// <summary>따옴표를 이스케이프하지 않는 로그도 있어, 뒤에 &gt;가 오는 따옴표만 끝으로 본다.</summary>
            private string Quoted()
            {
                var quote = Now;
                var value = new StringBuilder();
                for (Position++; ; Position++)
                {
                    var ch = Now;
                    if (ch == '\\' && Position + 1 < _text.Length)
                    {
                        var next = _text[Position + 1];
                        if (next == '\\' || next == '"')
                        {
                            value.Append(next);
                            Position++;
                            continue;
                        }

                        if (next == 'x' && Position + 3 < _text.Length &&
                            byte.TryParse(_text.Substring(Position + 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
                        {
                            value.Append((char)code);
                            Position += 3;
                            continue;
                        }
                    }

                    if (ch == quote && ClosesAfter(Position + 1)) break;
                    value.Append(ch);
                }

                Position++;
                return value.ToString();
            }

            private bool ClosesAfter(int index)
            {
                while (index < _text.Length && char.IsWhiteSpace(_text[index])) index++;
                return index >= _text.Length || _text[index] == '>' ||
                       (_text[index] == '/' && index + 1 < _text.Length && _text[index + 1] == '*');
            }

            private string Name()
            {
                if (Now == '<') return string.Empty;
                var start = Position;
                while (Now != '=' && Now != '<' && Now != '>' && Now != '\n') Position++;
                if (Now != '=') throw new FormatException("'<'가 와야 할 곳에 '" + _text.Substring(start, Position - start).Trim() + "'이 있다.");
                var name = _text.Substring(start, Position - start).Trim();
                Position++;
                Skip();
                return name;
            }

            private void Expect(char ch)
            {
                if (Now != ch) throw new FormatException("'" + ch + "'가 와야 할 곳에 '" + Now + "'이 있다.");
                Position++;
            }

            private void Skip()
            {
                while (!AtEnd)
                {
                    if (char.IsWhiteSpace(_text[Position]) || _text[Position] == ',')
                    {
                        Position++;
                    }
                    else if (_text[Position] == '/' && Position + 1 < _text.Length && _text[Position + 1] == '*')
                    {
                        var end = _text.IndexOf("*/", Position + 2, StringComparison.Ordinal);
                        Position = end < 0 ? _text.Length : end + 2;
                    }
                    else
                    {
                        return;
                    }
                }
            }

            private static bool IsAsciiLetterOrDigit(char ch) =>
                (ch >= '0' && ch <= '9') || (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z');

            private static string StripComments(string value)
            {
                for (int open; (open = value.IndexOf("/*", StringComparison.Ordinal)) >= 0;)
                {
                    var close = value.IndexOf("*/", open + 2, StringComparison.Ordinal);
                    value = close < 0 ? value.Substring(0, open) : value.Remove(open, close + 2 - open);
                }

                return value;
            }
        }
    }
}
