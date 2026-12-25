using System;
using System.Globalization;
using System.Text.Json;

namespace NexaOps.Common.Workflows
{
    /// <summary>값 비교. 양쪽이 숫자면 숫자로, 아니면 글자로(eq, ne만) 비교한다.</summary>
    public static class Condition
    {
        public static readonly string[] Operators = { "eq", "ne", "gt", "ge", "lt", "le" };

        public static string Describe(string op)
        {
            switch (Normalize(op))
            {
                case "eq": return "=";
                case "ne": return "≠";
                case "gt": return ">";
                case "ge": return "≥";
                case "lt": return "<";
                case "le": return "≤";
                default: return op;
            }
        }

        /// <summary>eq, ne, gt, ge, lt, le 또는 ==, !=, &gt;, &gt;=, &lt;, &lt;=, 화면에 보이는 ≠, ≥, ≤를 받는다.</summary>
        public static string Normalize(string? op)
        {
            switch ((op ?? "eq").Trim().ToLowerInvariant())
            {
                case "":
                case "eq":
                case "=":
                case "==": return "eq";
                case "ne":
                case "!=":
                case "<>":
                case "≠": return "ne";
                case "gt":
                case ">": return "gt";
                case "ge":
                case ">=":
                case "≥": return "ge";
                case "lt":
                case "<": return "lt";
                case "le":
                case "<=":
                case "≤": return "le";
                default: throw new FormatException("비교 연산자 '" + op + "'를 모른다(eq, ne, gt, ge, lt, le).");
            }
        }

        public static bool Evaluate(string actual, string? op, string expected)
        {
            var normalized = Normalize(op);
            var left = (actual ?? string.Empty).Trim();
            var right = (expected ?? string.Empty).Trim();

            if (TryNumber(left, out var a) && TryNumber(right, out var b))
            {
                switch (normalized)
                {
                    case "eq": return a == b;
                    case "ne": return a != b;
                    case "gt": return a > b;
                    case "ge": return a >= b;
                    case "lt": return a < b;
                    default: return a <= b;
                }
            }

            switch (normalized)
            {
                case "eq": return string.Equals(left, right, StringComparison.Ordinal);
                case "ne": return !string.Equals(left, right, StringComparison.Ordinal);
                default: throw new FormatException("'" + left + "'와 '" + right + "'는 숫자가 아니라 크기를 비교할 수 없다.");
            }
        }

        /// <summary>속성 값(JSON)을 비교·쓰기에 쓸 글자로. true/false는 1/0이다.</summary>
        public static string ToText(JsonElement value)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.String: return value.GetString() ?? string.Empty;
                case JsonValueKind.True: return "1";
                case JsonValueKind.False: return "0";
                case JsonValueKind.Null:
                case JsonValueKind.Undefined: return string.Empty;
                default: return value.GetRawText();
            }
        }

        private static bool TryNumber(string text, out double value)
        {
            if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                long.TryParse(text.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hex))
            {
                value = hex;
                return true;
            }

            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
    }
}
