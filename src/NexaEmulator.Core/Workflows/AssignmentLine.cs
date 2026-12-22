using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace NexaEmulator.Workflows
{
    /// <summary>
    /// <c>이름 = 값</c> 한 줄과 글 안의 자리(이름만 바꿔 넣을 때 쓴다). 줄은 줄바꿈이나 <c>;</c>로 나눈다.
    /// 값에 <c>;</c>나 앞뒤 빈칸이 있으면 <c>"…"</c>로 감싼다.
    /// </summary>
    internal sealed class AssignmentLine
    {
        private AssignmentLine(string target, int targetStart, string value, int valueStart, int valueLength)
        {
            Target = target;
            TargetStart = targetStart;
            Value = value;
            ValueStart = valueStart;
            ValueLength = valueLength;
        }

        public string Target { get; }

        public int TargetStart { get; }

        public string Value { get; }

        public int ValueStart { get; }

        public int ValueLength { get; }

        /// <summary>글에서 이 줄이 적힌 부분.</summary>
        public string SourceIn(string text) => text.Substring(TargetStart, ValueStart + ValueLength - TargetStart).TrimEnd();

        /// <summary>글을 줄들로 읽는다. 틀리면 몇 번째가 왜 틀렸는지 담은 <see cref="FormatException"/>.</summary>
        public static IReadOnlyList<AssignmentLine> Parse(string? source, string what, string example)
        {
            var text = source ?? string.Empty;
            var lines = new List<AssignmentLine>();
            var at = 0;
            while (at < text.Length)
            {
                if (IsSeparator(text[at]) || char.IsWhiteSpace(text[at]))
                {
                    at++;
                    continue;
                }

                var start = at;
                while (at < text.Length && text[at] != '=' && !IsSeparator(text[at])) at++;
                var target = text.Substring(start, at - start).TrimEnd();
                var number = lines.Count + 1;
                if (at >= text.Length || text[at] != '=')
                    throw new FormatException(what + " " + number + "번째 '" + target + "'를 읽지 못했다. '" + example + "'처럼 쓴다(줄바꿈이나 ;로 나눈다).");
                if (target.Length == 0) throw new FormatException(what + " " + number + "번째에 = 앞의 이름이 없다.");
                if (target.Any(char.IsWhiteSpace)) throw new FormatException(what + " " + number + "번째 '" + target + "'의 이름에 빈칸이 있다.");
                at++;
                while (at < text.Length && !IsSeparator(text[at]) && char.IsWhiteSpace(text[at])) at++;

                var valueStart = at;
                string value;
                if (at < text.Length && text[at] == '"')
                {
                    var unquoted = new StringBuilder();
                    at++;
                    while (true)
                    {
                        if (at >= text.Length) throw new FormatException(what + " " + number + "번째 '" + target + "'의 닫는 따옴표가 없다.");
                        if (text[at] != '"')
                        {
                            unquoted.Append(text[at++]);
                            continue;
                        }

                        if (at + 1 < text.Length && text[at + 1] == '"')
                        {
                            unquoted.Append('"');
                            at += 2;
                            continue;
                        }

                        at++;
                        break;
                    }

                    var end = at;
                    while (at < text.Length && !IsSeparator(text[at]))
                        if (!char.IsWhiteSpace(text[at++])) throw new FormatException(what + " " + number + "번째 '" + target + "'의 닫는 따옴표 뒤에 글이 있다.");
                    value = unquoted.ToString();
                    lines.Add(new AssignmentLine(target, start, value, valueStart, end - valueStart));
                    continue;
                }

                while (at < text.Length && !IsSeparator(text[at])) at++;
                value = text.Substring(valueStart, at - valueStart).TrimEnd();
                lines.Add(new AssignmentLine(target, start, value, valueStart, value.Length));
            }

            return lines;
        }

        /// <summary>값을 줄에 적을 모양으로(필요할 때만 감싼다).</summary>
        public static string Quote(string value)
        {
            var plain = value.Length > 0 && value.Trim() == value && value[0] != '"' && value.IndexOfAny(new[] { ';', '\r', '\n' }) < 0;
            return plain || value.Length == 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        private static bool IsSeparator(char c) => c == ';' || c == '\n' || c == '\r';
    }
}
