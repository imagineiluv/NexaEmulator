using System;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace NexaEmulator.Workflows
{
    /// <summary>
    /// 워크플로우 실행 변수. 실행 하나마다 새로 생기고, 그 실행이 부른 워크플로우(flow.call·flow.repeat)와 같이 쓴다.
    /// 값은 글자다(수로 쓸 때는 비교·더하기가 수로 읽는다). 이름은 대소문자를 가리지 않는다.
    /// </summary>
    public static class RunVariables
    {
        private static readonly Regex NamePattern = new Regex(@"^[\p{L}_][\p{L}\p{N}_]{0,63}$", RegexOptions.CultureInvariant);

        /// <summary>글자·숫자·_로 된 64자 이하, 숫자로 시작하지 않는다. 앞의 $는 빼고 본다.</summary>
        public static bool IsValidName(string? name) => name != null && NamePattern.IsMatch(name);

        /// <summary>"$이름"이나 "이름"을 이름으로. 틀리면 <see cref="InvalidOperationException"/>.</summary>
        public static string RequireName(string? text, string where)
        {
            var name = (text ?? string.Empty).Trim();
            if (name.StartsWith("$", StringComparison.Ordinal)) name = name.Substring(1);
            if (!IsValidName(name)) throw new InvalidOperationException(where + "의 변수 이름 '" + text + "'이 틀렸다. 글자·숫자·_로 쓰고 숫자로 시작하지 않는다.");
            return name;
        }

        public static ConcurrentDictionary<string, string> Create() => new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }
}
