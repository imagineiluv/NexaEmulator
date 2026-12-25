using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NexaGEM.Abstractions;
using NexaSimulator.Secs;

namespace NexaSimulator.Scenarios
{
    /// <summary>
    /// <c>set</c>의 값에 적는 <c>{received:메시지/항목}</c>: 같은 실행에서 앞서 받은 메시지의 값. 메시지는 앞 단계의 receive나 reply에 적은 SMD의 이름이다.
    /// 항목은 <c>set</c>과 같이 이름이나 자리로 적는다. S2F41의 CPNAME·CPVAL처럼 이름과 값이 짝인 것은 그 이름(예: LOTID)으로 적으면 차례가 달라도 찾는다.
    /// </summary>
    public static class ReceivedValues
    {
        private const string Start = "{received";

        private static readonly Regex Pattern = new Regex(@"\{received:(?<message>[^{}/]+)/(?<item>[^{}]+)\}", RegexOptions.CultureInvariant);

        /// <summary>받은 값을 가리키는 글.</summary>
        public static string Reference(string message, string item) => Start + ":" + message + "/" + item + "}";

        /// <summary>받은 값을 가리키는 것이 들어 있는지. 잘못 적은 것도 참이다.</summary>
        public static bool IsIn(string? text) => text != null && text.IndexOf(Start, StringComparison.Ordinal) >= 0;

        /// <summary>글 전체가 받은 값 하나인지.</summary>
        public static bool IsWhole(string? text) => text != null && Pattern.Match(text) is { Success: true } match && match.Length == text.Length;

        /// <summary>화면의 좁은 칸에 보일 글: <c>{received:A/B}</c>를 "받은 A/B"로.</summary>
        public static string Brief(string text) => Pattern.Replace(text, m => "받은 " + m.Groups["message"].Value + "/" + m.Groups["item"].Value);

        /// <summary>메시지에서 가리킬 수 있는 항목과 적을 이름. 이름과 값이 짝이면 짝의 값만 준다.</summary>
        public static IReadOnlyList<(string Key, SmdItem Item)> Choices(SmdMessage message)
        {
            var choices = new List<(string, SmdItem)>();
            var pairs = Pairs(message).ToList();
            var heads = new HashSet<SmdItem>();
            var keys = new Dictionary<SmdItem, string>();
            foreach (var (head, value) in pairs)
            {
                var own = StepValues.KeyOf(message, value);
                var key = head.Value.Trim();
                // 항목 이름만으로 가려지면 짝의 이름을 쓸 까닭이 없다.
                if (own == value.Name || key.Length == 0 || key.IndexOfAny(new[] { '{', '}' }) >= 0 || !ReferenceEquals(Find(message, key, out _), value)) continue;
                heads.Add(head);
                keys[value] = key;
            }

            foreach (var item in StepValues.Leaves(message))
                if (!heads.Contains(item)) choices.Add((keys.TryGetValue(item, out var key) ? key : StepValues.KeyOf(message, item), item));
            return choices;
        }

        /// <summary>
        /// 돌리기 전에 고칠 곳을 찾는다. 맞으면 null.
        /// </summary>
        /// <param name="text">set의 값.</param>
        /// <param name="known">앞 단계가 이름으로 받는 메시지.</param>
        internal static (string Text, string ShortText)? Check(string text, IReadOnlyDictionary<string, SmdMessage> known)
        {
            foreach (Match match in Pattern.Matches(text))
            {
                var name = match.Groups["message"].Value.Trim();
                if (!known.TryGetValue(name, out var message))
                    return (match.Value + ": 앞 단계에서 '" + name + "'을 이름으로 받지 않는다. 앞에 receive: " + name + "(또는 reply: " + name + ") 단계를 둔다.", "앞 단계에서 받지 않는 메시지: " + name);
                var key = match.Groups["item"].Value.Trim();
                if (Find(message, key, out var problem) is null && !TakesAnyPair(message)) return (match.Value + ": " + problem, "받은 메시지의 항목을 찾지 못함: " + key);
            }

            return IsIn(Pattern.Replace(text, string.Empty)) ? ("받은 값은 {received:메시지/항목}으로 적는다: " + text, "받은 값 표기가 다름: " + text) : ((string, string)?)null;
        }

        /// <summary>받은 값을 넣는다.</summary>
        internal static string Fill(string text, Func<string, string, string> value) =>
            Pattern.Replace(text, m => value(m.Groups["message"].Value.Trim(), m.Groups["item"].Value.Trim()));

        /// <summary>받은 본문에서 값을 찾아 글로 준다. 없으면 <see cref="SmdException"/>.</summary>
        /// <param name="target">넣을 항목의 형식.</param>
        internal static string Read(SmdMessage definition, Item? body, string key, string target)
        {
            var item = Find(definition, key, out var problem);
            var paired = item is null ? TakesAnyPair(definition) : Pairs(definition).Any(p => ReferenceEquals(p.Value, item) && Same(p.Head.Value.Trim(), key));
            if (item is null && !paired) throw new SmdException(problem);
            var found = paired ? PairIn(body, key) : At(body, item!);
            if (found is null || found.Format == SecsFormat.List) throw new SmdException("받은 " + definition.Name + "에 '" + key + "'의 값이 없다.");
            // 바이너리와 참/거짓은 0x04, True로 적힌다. 숫자 항목에 넣을 때는 숫자로 적는다.
            var number = target[0] == 'U' || target[0] == 'I' || target[0] == 'F';
            if (number && found.Format == SecsFormat.Binary) return string.Join(" ", found.RawData.ToArray());
            if (number && found.Format == SecsFormat.Boolean) return string.Join(" ", found.GetValues<bool>().Select(b => b ? "1" : "0"));
            return SmlText.ValueOf(found);
        }

        /// <summary>항목 이름이나 자리로 찾고, 없으면 짝의 이름으로 찾는다.</summary>
        private static SmdItem? Find(SmdMessage message, string key, out string problem)
        {
            var item = StepValues.Find(message, key, out problem);
            if (item != null) return item;
            var pairs = Pairs(message).Where(p => Same(p.Head.Value.Trim(), key)).ToList();
            return pairs.Count == 1 ? pairs[0].Value : null;
        }

        /// <summary>이름과 값이 짝인 것: 글 항목 하나와 값 항목 하나로 된 리스트.</summary>
        private static IEnumerable<(SmdItem Head, SmdItem Value)> Pairs(SmdMessage message) =>
            StepValues.Leaves(message).Where(i => i.Parent is { } list && list.Children.Count == 2 && ReferenceEquals(list.Children[0], i) && i.Format == "A" && !list.Children[1].IsList)
                .Select(i => (i, i.Parent!.Children[1]));

        /// <summary>짝이 되풀이되는 리스트라 어떤 이름이 올지 정의로는 알 수 없는지.</summary>
        private static bool TakesAnyPair(SmdMessage message) => Pairs(message).Any(p => p.Head.Parent!.Parent is { } list && !list.Fixed && list.Children.Count == 1);

        private static Item? PairIn(Item? body, string key)
        {
            if (body is null || body.Format != SecsFormat.List) return null;
            if (body.Count == 2 && body.Items[0].Format == SecsFormat.ASCII && body.Items[1].Format != SecsFormat.List && Same(body.Items[0].GetString().Trim(), key)) return body.Items[1];
            return body.Items.Select(i => PairIn(i, key)).FirstOrDefault(i => i != null);
        }

        private static Item? At(Item? body, SmdItem item)
        {
            if (item.Parent is null) return body;
            var list = At(body, item.Parent);
            var index = item.Parent.Children.IndexOf(item);
            return list != null && list.Format == SecsFormat.List && index < list.Count ? list.Items[index] : null;
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>한 실행에서 이름으로 받은 메시지의 마지막 본문. 바뀌지 않고, 받을 때마다 새것을 만든다.</summary>
    internal sealed class ReceivedBodies
    {
        public static readonly ReceivedBodies None = new ReceivedBodies(new Dictionary<string, (SmdMessage, Item?)>(StringComparer.OrdinalIgnoreCase));

        private readonly Dictionary<string, (SmdMessage Definition, Item? Body)> _bodies;

        private ReceivedBodies(Dictionary<string, (SmdMessage, Item?)> bodies) => _bodies = bodies;

        /// <summary>받은 것을 더한 것. <paramref name="expected"/>가 번호(SxFy)면 항목을 알 수 없으므로 그대로다.</summary>
        public ReceivedBodies With(SmdFile smd, string expected, Item? body)
        {
            if (SecsStep.TrySxFy(expected, out _, out _) || !(StepChecker.Find(smd, expected) is { } definition)) return this;
            return new ReceivedBodies(new Dictionary<string, (SmdMessage, Item?)>(_bodies, StringComparer.OrdinalIgnoreCase) { [definition.Name] = (definition, body) });
        }

        public string Read(string message, string key, string target) =>
            _bodies.TryGetValue(message, out var found) ? ReceivedValues.Read(found.Definition, found.Body, key, target) : throw new SmdException("앞에서 받은 '" + message + "'이 없다.");
    }
}
