using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using NexaSimulator.Secs;

namespace NexaSimulator.Scenarios
{
    /// <summary>단계의 <c>set</c>: 보낼 메시지의 값을 SMD는 그대로 둔 채 바꾼다.</summary>
    public static class StepValues
    {
        private static readonly Regex Round = new Regex(@"\{n(?::(?<format>0+))?\}", RegexOptions.CultureInvariant);

        /// <summary>값을 바꾼 사본. 바꿀 것이 없으면 정의를 그대로 준다. 항목을 찾지 못하면 <see cref="SmdException"/>.</summary>
        /// <param name="round">되풀이 번호(<c>{n}</c>).</param>
        public static SmdMessage Apply(SmdMessage definition, IReadOnlyDictionary<string, string>? values, long round) => Apply(definition, values, round, ReceivedBodies.None, false);

        /// <param name="received">이 실행에서 받은 것(<c>{received:메시지/항목}</c>).</param>
        /// <param name="sending">참이면 <c>{seq}</c>의 번호를 쓰고 넘긴다.</param>
        internal static SmdMessage Apply(SmdMessage definition, IReadOnlyDictionary<string, string>? values, long round, ReceivedBodies received, bool sending)
        {
            if (values is null || values.Count == 0) return definition;
            var copy = SmdFile.Create().AddCopy(definition, definition.Name);
            foreach (var pair in values)
            {
                var item = Find(copy, pair.Key, out var problem) ?? throw new SmdException(problem);
                var text = Fill(pair.Value ?? string.Empty, round);
                // 받은 값에 자리표시처럼 생긴 글자가 있어도 그대로 보내도록, 자리표시를 먼저 바꾼다.
                if (ReceivedValues.IsIn(text)) item.SetLiteral(ReceivedValues.Fill(SmdValues.Resolve(text, sending), (message, key) => received.Read(message, key, item.Format)));
                else item.Value = text;
            }

            return copy;
        }

        /// <summary>
        /// 이름이나 자리로 값이 있는 항목을 찾는다(대소문자 구분 없이). 자리는 뒤쪽만 적어도 된다(예: RPT/LOTID).
        /// 없거나 여럿이면 null이고 <paramref name="problem"/>에 까닭을 적는다.
        /// </summary>
        public static SmdItem? Find(SmdMessage message, string key, out string problem)
        {
            problem = string.Empty;
            var wanted = (key ?? string.Empty).Trim();
            var items = Leaves(message).ToList();
            var exact = items.Where(i => Same(i.Path, wanted)).ToList();
            var found = exact.Count == 1 ? exact : items.Where(i => Same(i.Name, wanted) || i.Path.EndsWith("/" + wanted, StringComparison.OrdinalIgnoreCase)).ToList();
            if (wanted.Length > 0 && found.Count == 1) return found[0];
            problem = message.Name + (wanted.Length == 0 || found.Count == 0
                ? "에 값이 있는 항목 '" + wanted + "'가 없다." + (items.Count == 0 ? string.Empty : " 있는 항목: " + Some(items.Select(i => i.Name.Length > 0 ? i.Name : i.Path)))
                : "에 항목 '" + wanted + "'가 " + found.Count + "개 있다. 자리까지 적는다: " + Some(found.Select(i => i.Path)));
            return null;
        }

        /// <summary><c>set</c>에 이 항목을 가리켜 적을 이름: 메시지에서 하나뿐이면 이름, 아니면 자리.</summary>
        public static string KeyOf(SmdMessage message, SmdItem item) =>
            item.Name.Length > 0 && ReferenceEquals(Find(message, item.Name, out _), item) ? item.Name : item.Path;

        /// <summary>값이 있는(리스트가 아닌) 항목을 앞에서부터.</summary>
        public static IEnumerable<SmdItem> Leaves(SmdMessage message) => message.Body is null ? Enumerable.Empty<SmdItem>() : Leaves(message.Body);

        /// <summary><c>{n}</c>을 되풀이 번호로 바꾼다. <c>{now}</c>와 <c>{seq}</c>는 보낼 때 바뀐다.</summary>
        public static string Fill(string text, long round) =>
            Round.Replace(text, match => round.ToString(match.Groups["format"].Success ? match.Groups["format"].Value : "0", CultureInfo.InvariantCulture));

        private static IEnumerable<SmdItem> Leaves(SmdItem item) => item.IsList ? item.Children.SelectMany(Leaves) : new[] { item };

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static string Some(IEnumerable<string> names)
        {
            var all = names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return string.Join(", ", all.Take(12)) + (all.Count > 12 ? " …" : string.Empty);
        }
    }
}
