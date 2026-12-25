using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaOps.Common.Workflows;

namespace NexaEmulator.Workflows
{
    /// <summary>태그 하나에 대한 조건: <c>태그.항목 비교 값</c>.</summary>
    public sealed class TagCondition
    {
        public TagCondition(string tag, string? item, string op, string value)
        {
            if (string.IsNullOrWhiteSpace(tag)) throw new ArgumentException("태그가 비어 있다.", nameof(tag));
            Tag = tag.Trim();
            Item = string.IsNullOrWhiteSpace(item) ? null : item!.Trim();
            Op = Condition.Normalize(op);
            Value = value ?? string.Empty;
        }

        /// <summary>IOName 또는 블록 이름.</summary>
        public string Tag { get; }

        /// <summary>항목. 블록에 항목이 하나뿐이면 null이어도 된다.</summary>
        public string? Item { get; }

        public string Op { get; }

        /// <summary>비교할 값. {태그.항목} 자리표시를 쓸 수 있다.</summary>
        public string Value { get; }

        public string Target => Item is null ? Tag : Tag + "." + Item;

        /// <summary>태그·항목 이름의 변수를 푼 조건.</summary>
        internal TagCondition WithNames(TagCatalog catalog, IReadOnlyDictionary<string, string>? variables, ICollection<ResolvedName>? resolved = null)
        {
            if (ValueTemplate.IsVariable(Tag) || !NameTemplate.HasVariables(Target)) return this;
            var (tag, item) = NameTemplate.Expand(Tag, Item, catalog, variables, resolved);
            return new TagCondition(tag, item, Op, Value);
        }

        /// <summary>값의 자리표시를 바꾼 조건.</summary>
        public TagCondition WithValue(string value) => new TagCondition(Tag, Item, Op, value);

        public override string ToString() => Target + " " + Condition.Describe(Op) + " " + Value;
    }

    /// <summary>
    /// 여러 태그를 묶은 조건. 노드·트리거의 첫 조건(태그·항목·비교·값)에 "함께 볼 조건"을 더하고,
    /// 모두 참이어야 하는지(all, 기본) 하나라도 참이면 되는지(any)를 고른다.
    /// <para>
    /// 함께 볼 조건은 한 줄 또는 <c>;</c>로 나눈 <c>태그.항목 비교 값</c>이다. 비교는 =, ==, !=, &lt;&gt;, ≠, &gt;, &gt;=, ≥, &lt;, &lt;=, ≤
    /// 또는 앞뒤를 띄운 eq, ne, gt, ge, lt, le. 값에는 {태그.항목}을 쓸 수 있다.
    /// 예: <c>EQ_STATUS.MODE = 1; EQ_SIGNAL.READY ≠ 0</c>.
    /// </para>
    /// </summary>
    public static class ConditionList
    {
        public const string All = "all";

        public const string Any = "any";

        public static readonly string[] Matches = { All, Any };

        private static readonly Regex SymbolPattern = new Regex(@"^(?<ref>[^\s=!<>≠≥≤]+)\s*(?<op>==|!=|<>|>=|<=|=|>|<|≠|≥|≤)\s*(?<value>.*)$",
            RegexOptions.CultureInvariant);

        private static readonly Regex WordPattern = new Regex(@"^(?<ref>\S+)\s+(?<op>eq|ne|gt|ge|lt|le)(?:\s+(?<value>.*))?$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        /// <summary>all(모두, and)·any(하나라도, or). 비우면 all. 모르는 글이면 <see cref="FormatException"/>.</summary>
        public static string NormalizeMatch(string? match)
        {
            switch ((match ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "":
                case "all":
                case "and":
                case "모두":
                    return All;
                case "any":
                case "or":
                case "하나라도":
                    return Any;
                default:
                    throw new FormatException("조건 묶기 '" + match + "'를 모른다(all 모두, any 하나라도).");
            }
        }

        public static string DescribeMatch(string? match) => NormalizeMatch(match) == Any ? "하나라도" : "모두";

        /// <summary>조건 사이에 넣는 말.</summary>
        public static string Joiner(string? match) => NormalizeMatch(match) == Any ? " 또는 " : " 그리고 ";

        /// <summary>함께 볼 조건 글을 읽는다. 비었으면 빈 목록. 틀리면 몇 번째가 왜 틀렸는지 담은 <see cref="FormatException"/>.</summary>
        public static IReadOnlyList<TagCondition> Parse(string? text)
        {
            var result = new List<TagCondition>();
            if (string.IsNullOrWhiteSpace(text)) return result;
            var parts = text!.Split(new[] { ';', '\n', '\r' }, StringSplitOptions.None).Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            for (var i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                var match = WordPattern.Match(part);
                if (!match.Success) match = SymbolPattern.Match(part);
                if (!match.Success)
                    throw new FormatException("함께 볼 조건 " + (i + 1) + "번째 '" + part + "'를 읽지 못했다. '태그.항목 = 값'처럼 쓴다(조건은 ;로 나눈다).");
                var reference = match.Groups["ref"].Value;
                var dot = reference.IndexOf('.');
                var tag = dot < 0 ? reference : reference.Substring(0, dot);
                var item = dot < 0 ? null : reference.Substring(dot + 1);
                if (tag.Length == 0) throw new FormatException("함께 볼 조건 " + (i + 1) + "번째 '" + part + "'에 태그 이름이 없다.");
                result.Add(new TagCondition(tag, item, match.Groups["op"].Value, match.Groups["value"].Value.Trim()));
            }

            return result;
        }

        private static readonly Regex Separators = new Regex(@"([;\r\n])", RegexOptions.CultureInvariant);

        /// <summary>함께 볼 조건 글에서 태그 이름만 바꾼다(값의 자리표시까지). 읽지 못하는 조건은 그대로 둔다.</summary>
        public static string Rewrite(string text, TagRename rename)
        {
            if (text is null) throw new ArgumentNullException(nameof(text));
            if (rename is null) throw new ArgumentNullException(nameof(rename));
            return string.Concat(Separators.Split(text).Select(part =>
            {
                var trimmed = part.Trim();
                var match = WordPattern.Match(trimmed);
                if (!match.Success) match = SymbolPattern.Match(trimmed);
                if (!match.Success) return part;
                var value = match.Groups["value"];
                var changed = trimmed;
                if (value.Success && value.Length > 0) changed = changed.Remove(value.Index, value.Length).Insert(value.Index, ValueTemplate.Rewrite(value.Value, rename));
                var reference = match.Groups["ref"];
                var dot = reference.Value.IndexOf('.');
                var tag = dot < 0 ? reference.Value : reference.Value.Substring(0, dot);
                if (tag.Length > 0 && !ValueTemplate.IsVariable(tag))
                {
                    var (newTag, newItem) = rename(tag, dot < 0 ? null : reference.Value.Substring(dot + 1));
                    changed = changed.Remove(reference.Index, reference.Length).Insert(reference.Index, newItem is null ? newTag : newTag + "." + newItem);
                }

                return changed == trimmed ? part : part.Replace(trimmed, changed);
            }));
        }

        /// <summary>
        /// 조건들을 지금 값으로 본다. 결과와, 조건마다 "태그.항목 = 지금 값 (비교 값 → 참/거짓)"을 이은 글.
        /// 값의 자리표시는 미리 바꿔 둔다(<see cref="TagCondition.WithValue"/>).
        /// </summary>
        public static (bool Result, string Text) Evaluate(IReadOnlyList<TagCondition> conditions, string? match, PlcDevice device) =>
            Evaluate(conditions, match, device, null);

        /// <summary>조건들을 지금 값으로 본다. 태그가 <c>$이름</c>이면 실행 변수를 본다.</summary>
        public static (bool Result, string Text) Evaluate(IReadOnlyList<TagCondition> conditions, string? match, PlcDevice device, IReadOnlyDictionary<string, string>? variables)
        {
            if (conditions is null) throw new ArgumentNullException(nameof(conditions));
            if (device is null) throw new ArgumentNullException(nameof(device));
            var any = NormalizeMatch(match) == Any;
            var results = conditions.Select(c =>
            {
                var actual = ValueTemplate.IsVariable(c.Tag) ? ValueTemplate.Variable(variables, c.Tag, c.Item) : device.ReadItem(c.Tag, c.Item);
                var ok = Condition.Evaluate(actual, c.Op, c.Value);
                return (Ok: ok, Text: c.Target + " = " + actual + " (" + Condition.Describe(c.Op) + " " + c.Value + " → " + (ok ? "참" : "거짓") + ")");
            }).ToList();
            var result = any ? results.Any(r => r.Ok) : results.All(r => r.Ok);
            return (result, string.Join(Joiner(match), results.Select(r => r.Text)));
        }

        /// <summary>값의 자리표시를 장치의 지금 값으로 바꾼 조건들.</summary>
        public static IReadOnlyList<TagCondition> Expand(IEnumerable<TagCondition> conditions, PlcDevice device) => Expand(conditions, device, null);

        /// <summary>이름의 변수를 풀고, 값의 자리표시를 장치의 지금 값과 실행 변수로 바꾼 조건들.</summary>
        public static IReadOnlyList<TagCondition> Expand(IEnumerable<TagCondition> conditions, PlcDevice device, IReadOnlyDictionary<string, string>? variables) =>
            Expand(conditions, device, variables, null);

        internal static IReadOnlyList<TagCondition> Expand(IEnumerable<TagCondition> conditions, PlcDevice device, IReadOnlyDictionary<string, string>? variables,
            ICollection<ResolvedName>? resolved) =>
            conditions.Select(c => c.WithNames(device.Catalog, variables, resolved))
                .Select(c => ValueTemplate.HasBraces(c.Value) ? c.WithValue(ValueTemplate.Expand(c.Value, device, variables, resolved)) : c).ToList();

        /// <summary>조건이 보는 블록(값이 바뀌면 다시 볼 곳). 없는 태그는 뺀다.</summary>
        public static IReadOnlyList<PlcBlock> Blocks(IEnumerable<TagCondition> conditions, TagCatalog catalog) =>
            conditions.Select(c => catalog.FindBlock(c.Tag)).Where(b => b != null).Select(b => b!).Distinct().ToList();

        /// <summary>
        /// 편집기 경고: 글을 읽을 수 없거나, 없는 태그·항목을 가리키거나, 값의 자리표시가 틀린 것.
        /// </summary>
        public static IEnumerable<string> Check(string where, string? text, string? match, TagCatalog catalog) =>
            Find(where, text, match, catalog).Select(p => p.ToString());

        internal static IReadOnlyList<TagProblem> Find(string where, string? text, string? match, TagCatalog catalog)
        {
            var problems = new List<TagProblem>();
            void Add(string message, MissingName? missing = null) => problems.Add(new TagProblem(where, message, missing));
            try
            {
                NormalizeMatch(match);
            }
            catch (FormatException ex)
            {
                Add(ex.Message);
            }

            IReadOnlyList<TagCondition> conditions;
            try
            {
                conditions = Parse(text);
            }
            catch (FormatException ex)
            {
                Add(ex.Message);
                return problems;
            }

            foreach (var condition in conditions)
            {
                if (ValueTemplate.IsVariable(condition.Tag))
                {
                    var name = condition.Tag.Substring(1);
                    if (!RunVariables.IsValidName(name)) Add(condition + "의 변수 이름 '" + name + "'이 틀렸다(글자·숫자·_, 숫자로 시작하지 않음).");
                    else if (condition.Item != null) Add(condition + ": 변수에는 항목이 없다.");
                    problems.AddRange(ValueTemplate.Find(where + " " + condition.Target + " 값", condition.Value, catalog));
                    continue;
                }

                if (NameTemplate.HasVariables(condition.Target))
                {
                    var problem = NameTemplate.Problem(condition.Tag, condition.Item, catalog, needsOneItem: true);
                    if (problem != null) Add(condition + ": " + problem.Value.Message);
                    problems.AddRange(ValueTemplate.Find(where + " " + condition.Target + " 값", condition.Value, catalog));
                    continue;
                }

                var block = catalog.FindBlock(condition.Tag);
                if (block is null)
                {
                    var missing = catalog.MissingBlock(condition.Tag);
                    Add(condition + "의 태그(블록) '" + condition.Tag + "'가 없다." + missing.HintInList(" " + Condition.Describe(condition.Op) + " " + condition.Value), missing);
                }
                else if (condition.Item != null && block.FindItem(condition.Item) is null)
                {
                    var missing = catalog.MissingItem(block, condition.Tag, condition.Item);
                    Add(condition + "의 블록 " + block.Name + "에 항목 '" + condition.Item + "'가 없다." + missing.HintInList(" " + Condition.Describe(condition.Op) + " " + condition.Value), missing);
                }
                else if (condition.Item is null && block.Items.Count != 1)
                    Add(condition + "의 블록 " + block.Name + "에는 항목이 " + block.Items.Count + "개라 '" + condition.Tag + ".항목'처럼 적어야 한다.");
                problems.AddRange(ValueTemplate.Find(where + " " + condition.Target + " 값", condition.Value, catalog));
            }

            return problems;
        }
    }
}
