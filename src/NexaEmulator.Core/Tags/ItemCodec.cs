using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace NexaEmulator.Tags
{
    /// <summary>
    /// 항목 값(글자)과 PLC 워드 사이를 바꾼다. 값 모양은 클라이언트가 드라이버에서 받는 모양과 같게 한다.
    /// </summary>
    /// <remarks>
    /// 모양(README의 표):
    /// <list type="bullet">
    /// <item>I·SI: 정수(1~2워드, 아래 워드가 먼저). Multiplier가 있으면 곱한 값(예: 123, ×0.1 → "12.3").</item>
    /// <item>DBL: 2워드면 "워드0.워드1", 1워드면 "아래바이트.위바이트". SDBL은 정수 쪽만 부호 있음. 예: 1170 0001 → "4464.1".</item>
    /// <item>EXP: 워드0 가수, 워드1 지수(둘 다 부호 있음). 지수가 양수면 "E+". 예: 3039 FFFE → "12345E-2", 0000 41CC → "0E+16844".</item>
    /// <item>A: 아래 바이트가 앞 글자. 남는 자리는 NUL(0)로 채운다. 읽을 때 NUL은 공백으로 바꾸고 뒤 공백은 뗀다(클라이언트는 뒤 공백까지 받는다).</item>
    /// <item>H: 워드마다 16진 4글자. B: 워드마다 2진 16글자. 둘 다 뒤 워드부터.</item>
    /// <item>BIT: 점(비트)마다 한 글자, 앞 점이 앞 글자. 예: B2A1=0, B2A2=1, B2A3=1 → "011".</item>
    /// </list>
    /// </remarks>
    public static class ItemCodec
    {
        /// <summary>워드 여러 개를 표현 방식에 따라 글자로 바꾼다. 비트 단위 항목은 <see cref="DecodeBits"/>를 쓴다.</summary>
        public static string Decode(ItemRepresentation representation, IReadOnlyList<ushort> words, double multiplier = 1)
        {
            if (words is null) throw new ArgumentNullException(nameof(words));
            if (words.Count == 0) throw new ArgumentException("워드가 없다.", nameof(words));

            switch (representation)
            {
                case ItemRepresentation.I:
                    return Scale(ToUnsigned(words, Math.Min(words.Count, 4)), multiplier);
                case ItemRepresentation.SI:
                    return Scale(ToSigned(words, Math.Min(words.Count, 4)), multiplier);
                case ItemRepresentation.DBL:
                    if (words.Count == 1) return Dotted(words[0] & 0xFF, words[0] >> 8);
                    return Dotted(words[0], words[1]);
                case ItemRepresentation.SDBL:
                    if (words.Count == 1) return Dotted(unchecked((sbyte)(words[0] & 0xFF)), words[0] >> 8);
                    return Dotted(unchecked((short)words[0]), words[1]);
                case ItemRepresentation.EXP:
                    RequireWords(representation, words.Count, 2);
                    var exponent = unchecked((short)words[1]);
                    return unchecked((short)words[0]).ToString(CultureInfo.InvariantCulture) + (exponent > 0 ? "E+" : "E") +
                           exponent.ToString(CultureInfo.InvariantCulture);
                case ItemRepresentation.H:
                    return string.Concat(words.Reverse().Select(w => w.ToString("X4", CultureInfo.InvariantCulture)));
                case ItemRepresentation.A:
                    var text = new StringBuilder(words.Count * 2);
                    foreach (var w in words)
                    {
                        text.Append((char)(w & 0xFF));
                        text.Append((char)(w >> 8));
                    }

                    // 클라이언트 PLC 드라이버는 NUL을 공백으로 바꿔 준다(클라이언트는 "LOT-0001" 뒤에 공백이 붙은 값을 받는다). 여기서는 뒤 공백을 뗀다.
                    return text.Replace('\0', ' ').ToString().TrimEnd(' ');
                case ItemRepresentation.B:
                    return string.Concat(words.Reverse().Select(w => Convert.ToString(w, 2).PadLeft(16, '0')));
                case ItemRepresentation.BIT:
                    // 워드 장치에서 워드 단위 Offset으로 적은 BIT 항목. 클라이언트 PLC 드라이버는 0이 아닌 워드를 1로 읽는다.
                    return string.Concat(words.Select(w => w != 0 ? '1' : '0'));
                default:
                    throw new ArgumentOutOfRangeException(nameof(representation), representation, "알 수 없는 표현 방식이다.");
            }
        }

        /// <summary>글자를 표현 방식에 따라 워드 <paramref name="wordCount"/>개로 바꾼다. 남는 자리는 0으로 채운다.</summary>
        public static ushort[] Encode(ItemRepresentation representation, string text, int wordCount, double multiplier = 1)
        {
            if (text is null) throw new ArgumentNullException(nameof(text));
            if (wordCount < 1) throw new ArgumentOutOfRangeException(nameof(wordCount), wordCount, "워드 수는 1 이상이어야 한다.");
            var value = text.Trim();

            switch (representation)
            {
                case ItemRepresentation.I:
                    var unsignedWidth = Math.Min(wordCount, 4) * 16;
                    return FromUnsigned(IsScaled(multiplier) ? (ulong)Unscale(value, multiplier, 0, MaxOf(unsignedWidth), text) : ParseUnsigned(value, unsignedWidth, text), wordCount);
                case ItemRepresentation.SI:
                    var signedWidth = Math.Min(wordCount, 4) * 16;
                    return FromSigned(IsScaled(multiplier) ? Unscale(value, multiplier, -MaxOf(signedWidth - 1) - 1, MaxOf(signedWidth - 1), text) : ParseSigned(value, signedWidth, text), wordCount);
                case ItemRepresentation.DBL:
                case ItemRepresentation.SDBL:
                    return EncodeDotted(representation, value, wordCount, text);
                case ItemRepresentation.EXP:
                    RequireWords(representation, wordCount, 2);
                    return EncodeExponent(value, wordCount, text);
                case ItemRepresentation.H:
                    return EncodeHex(value, wordCount, text);
                case ItemRepresentation.A:
                    return EncodeAscii(text, wordCount);
                case ItemRepresentation.B:
                    return EncodeBinary(value, wordCount, text);
                case ItemRepresentation.BIT:
                    return ParseBits(value, wordCount).Select(b => (ushort)(b ? 1 : 0)).ToArray();
                default:
                    throw new ArgumentOutOfRangeException(nameof(representation), representation, "알 수 없는 표현 방식이다.");
            }
        }

        /// <summary>점(비트)마다 한 글자: 앞 점이 앞 글자.</summary>
        public static string DecodeBits(IEnumerable<bool> bits) => string.Concat((bits ?? throw new ArgumentNullException(nameof(bits))).Select(b => b ? '1' : '0'));

        /// <summary>
        /// 비트 <paramref name="count"/>개 값. 한 점이면 0/1, true/false, on/off를 받는다.
        /// 여러 점이면 0과 1로 된 <paramref name="count"/>글자(앞 글자가 앞 점)다.
        /// </summary>
        public static bool[] ParseBits(string text, int count)
        {
            if (count < 1) throw new ArgumentOutOfRangeException(nameof(count), count, "점 수는 1 이상이어야 한다.");
            var value = (text ?? string.Empty).Trim();
            if (count == 1) return new[] { ParseBit(value) };
            if (value.Length != count || value.Any(c => c != '0' && c != '1'))
                throw new FormatException(count + "점 비트 값은 0과 1로 된 " + count + "글자여야 한다(앞 글자가 앞 점): '" + text + "'");
            return value.Select(c => c == '1').ToArray();
        }

        /// <summary>0/1, true/false, on/off를 받는다.</summary>
        public static bool ParseBit(string text)
        {
            var value = (text ?? string.Empty).Trim();
            if (value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.Equals("on", StringComparison.OrdinalIgnoreCase))
                return true;
            if (value == "0" || value.Equals("false", StringComparison.OrdinalIgnoreCase) || value.Equals("off", StringComparison.OrdinalIgnoreCase))
                return false;
            throw new FormatException("비트 값은 0 또는 1이어야 한다: '" + text + "'");
        }

        private static bool IsScaled(double multiplier) => multiplier != 1 && multiplier != 0 && !double.IsNaN(multiplier) && !double.IsInfinity(multiplier);

        private static long MaxOf(int width) => width >= 63 ? long.MaxValue : (1L << width) - 1;

        /// <summary>클라이언트 PLC 드라이버처럼 원래 값에 Multiplier를 곱해 보인다. .NET Framework 기본 실수 글자(15자리)로 적는다.</summary>
        private static string Scale(ulong raw, double multiplier) =>
            IsScaled(multiplier) ? (raw * multiplier).ToString("G15", CultureInfo.InvariantCulture) : raw.ToString(CultureInfo.InvariantCulture);

        private static string Scale(long raw, double multiplier) =>
            IsScaled(multiplier) ? (raw * multiplier).ToString("G15", CultureInfo.InvariantCulture) : raw.ToString(CultureInfo.InvariantCulture);

        /// <summary>보이는 값을 Multiplier로 나눠 원래 정수로 되돌린다(가장 가까운 정수).</summary>
        private static long Unscale(string value, double multiplier, long min, long max, string original)
        {
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var shown))
                throw new FormatException("숫자가 아니다: '" + original + "'");
            var raw = Math.Round(shown / multiplier, MidpointRounding.AwayFromZero);
            if (raw < min || raw > max) throw new FormatException("'" + original + "'(원래 값 " + raw + ")이 범위 " + min + "~" + max + "를 넘는다.");
            return (long)raw;
        }

        private static void RequireWords(ItemRepresentation representation, int count, int required)
        {
            if (count < required)
                throw new FormatException(representation + " 항목은 워드가 " + required + "개 이상이어야 한다(지금 " + count + "개).");
        }

        private static ulong ToUnsigned(IReadOnlyList<ushort> words, int count)
        {
            ulong value = 0;
            for (var i = count - 1; i >= 0; i--) value = (value << 16) | words[i];
            return value;
        }

        private static long ToSigned(IReadOnlyList<ushort> words, int count)
        {
            var raw = ToUnsigned(words, count);
            var width = count * 16;
            if (width >= 64) return unchecked((long)raw);
            var sign = 1UL << (width - 1);
            return (raw & sign) != 0 ? unchecked((long)(raw | ~((1UL << width) - 1))) : (long)raw;
        }

        private static ulong ParseUnsigned(string value, int width, string original)
        {
            ulong parsed;
            var ok = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? ulong.TryParse(value.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out parsed)
                : ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out parsed);
            if (!ok) throw new FormatException("부호 없는 정수가 아니다: '" + original + "'");
            if (width < 64 && parsed >= 1UL << width)
                throw new FormatException("'" + original + "'은 " + width + "비트를 넘는다.");
            return parsed;
        }

        private static long ParseSigned(string value, int width, string original)
        {
            if (!long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed))
                throw new FormatException("정수가 아니다: '" + original + "'");
            if (width < 64)
            {
                var max = (1L << (width - 1)) - 1;
                var min = -(1L << (width - 1));
                if (parsed > max || parsed < min) throw new FormatException("'" + original + "'은 " + width + "비트 부호 있는 정수 범위를 넘는다.");
            }

            return parsed;
        }

        private static ushort[] FromUnsigned(ulong value, int wordCount)
        {
            var words = new ushort[wordCount];
            for (var i = 0; i < wordCount && i < 4; i++) words[i] = (ushort)(value >> (16 * i));
            return words;
        }

        private static ushort[] FromSigned(long value, int wordCount)
        {
            var words = new ushort[wordCount];
            var raw = unchecked((ulong)value);
            for (var i = 0; i < wordCount; i++)
                words[i] = i < 4 ? (ushort)(raw >> (16 * i)) : (ushort)(value < 0 ? 0xFFFF : 0);
            return words;
        }

        private static string Dotted(long head, long tail) =>
            head.ToString(CultureInfo.InvariantCulture) + "." + tail.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// DBL·SDBL: "정수.소수". 클라이언트 PLC 드라이버처럼 소수 쪽은 뒤의 0을 떼고 정수로 읽는다("4464.1"·"4464.10"·"4464.0001"은 모두 1).
        /// 2워드: 정수 0~65535(SDBL -32768~32767)는 워드0, 소수 0~9999는 워드1.
        /// 1워드: 정수 0~255(SDBL -128~127)는 아래 바이트, 소수 0~99는 위 바이트.
        /// </summary>
        private static ushort[] EncodeDotted(ItemRepresentation representation, string value, int wordCount, string original)
        {
            var signed = representation == ItemRepresentation.SDBL;
            var dot = value.IndexOf('.');
            var head = dot < 0 ? value : value.Substring(0, dot);
            var tail = dot < 0 ? string.Empty : value.Substring(dot + 1).TrimEnd('0');
            var wide = wordCount >= 2;
            int headMin = signed ? (wide ? short.MinValue : sbyte.MinValue) : 0;
            int headMax = signed ? (wide ? (int)short.MaxValue : sbyte.MaxValue) : (wide ? (int)ushort.MaxValue : byte.MaxValue);
            var tailMax = wide ? 9999 : 99;

            if (!long.TryParse(head, signed ? NumberStyles.AllowLeadingSign : NumberStyles.None, CultureInfo.InvariantCulture, out var integer) ||
                integer < headMin || integer > headMax)
            {
                throw new FormatException(representation + " 값의 정수 쪽은 " + headMin + "~" + headMax + "다: '" + original + "'");
            }

            var fraction = 0;
            if (tail.Length > 0 &&
                (!int.TryParse(tail, NumberStyles.None, CultureInfo.InvariantCulture, out fraction) || fraction > tailMax))
            {
                throw new FormatException(representation + " 값의 소수 쪽은 " + (wide ? "4" : "2") + "자리까지다: '" + original + "'");
            }

            // 부호는 정수 쪽에만 있어 -0.5는 0.5로 들어간다. 조용히 바꾸지 않고 막는다.
            if (integer == 0 && fraction != 0 && head.TrimStart().StartsWith("-", StringComparison.Ordinal))
                throw new FormatException(representation + "는 정수 쪽에만 부호가 있어 -0.x를 나타낼 수 없다(0.x가 된다): '" + original + "'");

            var words = new ushort[wordCount];
            if (wide)
            {
                words[0] = unchecked((ushort)integer);
                words[1] = (ushort)fraction;
            }
            else
            {
                words[0] = (ushort)((fraction << 8) | (int)(integer & 0xFF));
            }

            return words;
        }

        /// <summary>
        /// EXP: "가수E지수". 클라이언트 PLC 드라이버처럼 가수의 소수점은 지수로 옮긴다(1.25E3 → 125E1, 뒤의 0은 뗀다).
        /// E가 없는 보통 수(예: 25.5)도 받아 가수·지수로 바꾼다(255E-1).
        /// </summary>
        private static ushort[] EncodeExponent(string value, int wordCount, string original)
        {
            var e = value.IndexOfAny(new[] { 'E', 'e' });
            if (e > 0)
            {
                var mantissaText = value.Substring(0, e);
                var dot = mantissaText.IndexOf('.');
                var fraction = dot < 0 ? string.Empty : mantissaText.Substring(dot + 1).TrimEnd('0');
                if (dot >= 0) mantissaText = mantissaText.Substring(0, dot) + fraction;
                if (short.TryParse(mantissaText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var mantissa) &&
                    short.TryParse(value.Substring(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var power) &&
                    power - fraction.Length >= short.MinValue)
                {
                    return ExponentWords(mantissa, (short)(power - fraction.Length), wordCount);
                }

                throw new FormatException("EXP 값은 '가수E지수'(가수·지수 모두 -32768~32767, 예: 12345E-2)다: '" + original + "'");
            }

            if (!decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                throw new FormatException("EXP 값은 '가수E±지수'(예: 12345E-2) 또는 실수다: '" + original + "'");

            var scale = 0;
            while (number != decimal.Truncate(number) && Math.Abs(number * 10) <= short.MaxValue)
            {
                number *= 10;
                scale--;
            }

            while (Math.Abs(number) > short.MaxValue)
            {
                number /= 10;
                scale++;
            }

            if (scale < short.MinValue || scale > short.MaxValue) throw new FormatException("EXP 지수가 범위를 넘는다: '" + original + "'");
            return ExponentWords((short)Math.Round(number, MidpointRounding.AwayFromZero), (short)scale, wordCount);
        }

        private static ushort[] ExponentWords(short mantissa, short exponent, int wordCount)
        {
            var words = new ushort[wordCount];
            words[0] = unchecked((ushort)mantissa);
            words[1] = unchecked((ushort)exponent);
            return words;
        }

        private static ushort[] EncodeHex(string value, int wordCount, string original)
        {
            var hex = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? value.Substring(2) : value;
            hex = hex.Replace(" ", string.Empty);
            if (hex.Length == 0) hex = "0";
            if (hex.Any(c => !Uri.IsHexDigit(c))) throw new FormatException("16진 문자열이 아니다: '" + original + "'");
            if (hex.Length > wordCount * 4) throw new FormatException("'" + original + "'은 " + wordCount + "워드(16진 " + wordCount * 4 + "글자)를 넘는다.");
            hex = hex.PadLeft(wordCount * 4, '0');
            var words = new ushort[wordCount];
            for (var i = 0; i < wordCount; i++)
            {
                var chunk = hex.Substring((wordCount - 1 - i) * 4, 4);
                words[i] = ushort.Parse(chunk, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            }

            return words;
        }

        private static ushort[] EncodeAscii(string text, int wordCount)
        {
            if (text.Any(c => c > 0x7E)) throw new FormatException("ASCII 문자만 쓸 수 있다: '" + text + "'");
            if (text.Length > wordCount * 2) throw new FormatException("'" + text + "'은 " + wordCount + "워드(" + wordCount * 2 + "글자)를 넘는다.");
            var padded = text.PadRight(wordCount * 2, '\0');
            var words = new ushort[wordCount];
            for (var i = 0; i < wordCount; i++)
                words[i] = (ushort)(padded[i * 2] | (padded[i * 2 + 1] << 8));
            return words;
        }

        private static ushort[] EncodeBinary(string value, int wordCount, string original)
        {
            var binary = value.Replace(" ", string.Empty).Replace("_", string.Empty);
            if (binary.Length == 0) binary = "0";
            if (binary.Any(c => c != '0' && c != '1')) throw new FormatException("2진 문자열이 아니다: '" + original + "'");
            if (binary.Length > wordCount * 16) throw new FormatException("'" + original + "'은 " + wordCount * 16 + "비트를 넘는다.");
            binary = binary.PadLeft(wordCount * 16, '0');
            var words = new ushort[wordCount];
            for (var i = 0; i < wordCount; i++)
                words[i] = Convert.ToUInt16(binary.Substring((wordCount - 1 - i) * 16, 16), 2);
            return words;
        }
    }
}
