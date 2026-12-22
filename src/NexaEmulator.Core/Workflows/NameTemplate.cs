using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NexaEmulator.Tags;

namespace NexaEmulator.Workflows
{
    /// <summary>실행 중에 푼 이름 하나: 적힌 글, 풀린 이름, 주소.</summary>
    public sealed class ResolvedName
    {
        internal ResolvedName(string template, string name, string address, bool inValue)
        {
            Template = template;
            Name = name;
            Address = address;
            InValue = inValue;
        }

        /// <summary>적힌 그대로(<c>PORT_STATE_{$port}_BLOCK.QTY</c>).</summary>
        public string Template { get; }

        /// <summary>풀린 이름(<c>PORT_STATE_02_BLOCK.QTY</c>).</summary>
        public string Name { get; }

        public string Address { get; }

        /// <summary>값의 자리표시에서 읽은 이름인지.</summary>
        internal bool InValue { get; }

        public override string ToString() => Name + "  " + Address + "  (" + Template + ")";
    }

    /// <summary>
    /// 블록·항목 이름 안의 변수. <c>PORT_STATE_{$port}_BLOCK</c>처럼 적고 실행할 때 푼다. <c>{$port:00}</c>은 1을 01로 맞춘다.
    /// 이름 안에는 변수만 쓴다. 다른 항목의 값으로 블록을 고르려면 plc.read로 변수에 먼저 넣는다.
    /// </summary>
    public static class NameTemplate
    {
        private static readonly Regex VariablePattern = new Regex(@"\{\$(?<name>[^{}:]+)(?::(?<format>0+))?\}", RegexOptions.CultureInvariant);

        /// <summary>이름에 변수가 들었는지(중괄호가 있으면 변수로 보고 읽는다).</summary>
        public static bool HasVariables(string? name) => ValueTemplate.HasBraces(name);

        /// <summary>변수를 값으로 푼 이름. 꼴이 틀렸거나 없는 변수면 <see cref="FormatException"/>.</summary>
        public static string Expand(string name, IReadOnlyDictionary<string, string>? variables)
        {
            if (name is null) throw new ArgumentNullException(nameof(name));
            if (!HasVariables(name)) return name;
            Validate(name);
            return VariablePattern.Replace(name, m => Pad(ValueTemplate.Variable(variables, "$" + m.Groups["name"].Value.Trim()), m.Groups["format"].Value, m.Value));
        }

        /// <summary>태그와 항목을 풀고, 풀린 이름이 장치에 있는지 본다. 없으면 변수 값까지 적은 예외를 낸다. 변수가 없는 이름은 그대로 돌려준다.</summary>
        /// <param name="resolved">푼 이름을 적어 둘 곳(진행 기록에 쓴다).</param>
        public static (string Tag, string? Item) Expand(string tag, string? item, TagCatalog catalog, IReadOnlyDictionary<string, string>? variables, ICollection<ResolvedName>? resolved = null, bool inValue = false)
        {
            if (catalog is null) throw new ArgumentNullException(nameof(catalog));
            if (!HasVariables(tag) && !HasVariables(item)) return (tag, item);
            var newTag = Expand(tag, variables);
            var newItem = item is null ? null : Expand(item, variables);
            var used = " (" + string.Join(", ", VariablesOf(tag).Concat(VariablesOf(item)).Distinct(StringComparer.OrdinalIgnoreCase).Select(v => "$" + v + " = " + ValueTemplate.Variable(variables, "$" + v))) + ")";
            var block = catalog.FindBlock(newTag) ?? throw new KeyNotFoundException("태그(블록) '" + newTag + "'가 없다" + used + "." + catalog.MissingBlock(newTag).Hint);
            var found = newItem is null ? null : block.FindItem(newItem);
            if (newItem != null && newItem != ReadEntry.AllItems && found is null)
                throw new KeyNotFoundException("블록 " + block.Name + "에 항목 '" + newItem + "'가 없다" + used + "." + catalog.MissingItem(block, newTag, newItem).Hint);
            resolved?.Add(new ResolvedName(item is null ? tag : tag + "." + item, newItem is null ? newTag : newTag + "." + newItem,
                found is null ? block.Address : block.ItemAddress(found), inValue));
            return (newTag, newItem);
        }

        /// <summary>이름에 든 변수 이름($ 없이, 나온 순서).</summary>
        public static IReadOnlyList<string> VariablesOf(string? name) =>
            name is null ? Array.Empty<string>() : VariablePattern.Matches(name).Cast<Match>().Select(m => m.Groups["name"].Value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>
        /// 변수 자리에 아무 글이나 넣었을 때 맞는 이름을 찾는 식. 변수 자리는 그룹으로 잡힌다(그룹 이름은 v0, v1 … 로, <see cref="VariablesOf"/>의 순서).
        /// 같은 변수가 두 번 나오면 같은 글이어야 한다. <c>:00</c>이 붙은 자리는 그 자릿수 이상의 숫자다.
        /// </summary>
        public static Regex ToRegex(string name)
        {
            if (name is null) throw new ArgumentNullException(nameof(name));
            if (HasVariables(name)) Validate(name);
            var names = VariablesOf(name).ToList();
            var seen = new HashSet<int>();
            var pattern = new StringBuilder("^");
            var at = 0;
            foreach (Match match in VariablePattern.Matches(name))
            {
                pattern.Append(Regex.Escape(name.Substring(at, match.Index - at)));
                at = match.Index + match.Length;
                var index = names.FindIndex(n => string.Equals(n, match.Groups["name"].Value.Trim(), StringComparison.OrdinalIgnoreCase));
                var digits = match.Groups["format"].Length;
                if (seen.Add(index)) pattern.Append("(?<v").Append(index).Append('>').Append(digits > 0 ? "[0-9]{" + digits + ",}" : ".+?").Append(')');
                else pattern.Append("\\k<v").Append(index).Append('>');
            }

            pattern.Append(Regex.Escape(name.Substring(at))).Append('$');
            return new Regex(pattern.ToString(), RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        }

        /// <summary>이름에 맞는 블록들(MAP 순서). 변수가 없으면 그 이름의 블록 하나, 없거나 꼴이 틀리면 빈 목록.</summary>
        public static IReadOnlyList<PlcBlock> FindBlocks(string? name, TagCatalog catalog)
        {
            if (catalog is null) throw new ArgumentNullException(nameof(catalog));
            if (string.IsNullOrWhiteSpace(name)) return Array.Empty<PlcBlock>();
            if (!HasVariables(name))
            {
                var block = catalog.FindBlock(name);
                return block is null ? Array.Empty<PlcBlock>() : new[] { block };
            }

            try
            {
                var regex = ToRegex(name!.Trim());
                return catalog.Blocks.Where(b => regex.IsMatch(b.Name) || catalog.IoTagsOf(b).Any(t => regex.IsMatch(t.IoName))).ToList();
            }
            catch (FormatException)
            {
                return Array.Empty<PlcBlock>();
            }
        }

        /// <summary>
        /// 변수가 든 이름에 맞는 블록과, 그때 변수에 들어간 글(MAP 순서). 블록 이름으로 먼저 맞추고, 맞지 않으면 IOName으로 맞춘다.
        /// 같은 값이 두 블록에서 나오면 블록 이름으로 맞은 것만 남긴다(그 이름을 풀면 그 블록이 나온다). 꼴이 틀리면 빈 목록.
        /// </summary>
        internal static IReadOnlyList<(PlcBlock Block, string Name, IReadOnlyDictionary<string, string> Values)> FindMatches(string name, TagCatalog catalog)
        {
            Regex regex;
            try
            {
                regex = ToRegex(name.Trim());
            }
            catch (FormatException)
            {
                return Array.Empty<(PlcBlock, string, IReadOnlyDictionary<string, string>)>();
            }

            var variables = VariablesOf(name);
            var found = new List<(PlcBlock Block, string Name, IReadOnlyDictionary<string, string> Values, bool ByBlock)>();
            foreach (var block in catalog.Blocks)
            {
                var byBlock = regex.IsMatch(block.Name);
                var matched = byBlock ? block.Name : catalog.IoTagsOf(block).Select(t => t.IoName).FirstOrDefault(n => regex.IsMatch(n));
                if (matched is null) continue;
                var match = regex.Match(matched);
                var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < variables.Count; i++) values[variables[i]] = match.Groups["v" + i].Value;
                found.Add((block, matched, values, byBlock));
            }

            string Key(IReadOnlyDictionary<string, string> values) => string.Join("\n", variables.Select(v => values[v])).ToUpperInvariant();
            var kept = new HashSet<PlcBlock>(found.GroupBy(f => Key(f.Values)).Select(g => g.OrderBy(f => f.ByBlock ? 0 : 1).First().Block));
            return found.Where(f => kept.Contains(f.Block)).Select(f => (f.Block, f.Name, f.Values)).ToList();
        }

        /// <summary>변수가 든 이름이 블록 이름에 맞는지(IOName은 보지 않는다).</summary>
        internal static bool MatchesBlockName(string name, TagCatalog catalog)
        {
            try
            {
                var regex = ToRegex(name.Trim());
                return catalog.Blocks.Any(b => regex.IsMatch(b.Name));
            }
            catch (FormatException)
            {
                return false;
            }
        }

        /// <summary>변수가 든 태그에 맞는 블록을 적은 글("맞는 블록 2개: …"). 변수가 없거나 맞는 것이 없으면 빈 글.</summary>
        public static string DescribeMatches(string? tag, TagCatalog catalog)
        {
            if (!HasVariables(tag)) return string.Empty;
            var blocks = FindBlocks(tag, catalog);
            const int shown = 3;
            return blocks.Count == 0 ? string.Empty
                : "맞는 블록 " + blocks.Count + "개: " + string.Join(", ", blocks.Take(shown).Select(b => b.Name)) + (blocks.Count > shown ? " 외 " + (blocks.Count - shown) + "개" : string.Empty);
        }

        /// <summary>
        /// 항목을 비웠을 때 무엇을 보는지 적은 글("비워 두면 하나뿐인 항목을 본다: …"). 항목을 적었거나 태그가 비었으면 빈 글.
        /// 없는 블록이거나 맞는 블록의 항목이 모두 여럿이라 비울 수 없을 때도 빈 글이다(그때는 <see cref="WorkflowModel.FindTagProblems"/>의 경고가 말한다).
        /// </summary>
        public static string DescribeEmptyItem(string? tag, string? item, TagCatalog catalog)
        {
            if (!string.IsNullOrWhiteSpace(item)) return string.Empty;
            var blocks = FindBlocks(tag, catalog);
            var single = blocks.Where(b => b.Items.Count == 1).Select(b => b.Items[0].Name).ToList();
            if (single.Count == 0) return string.Empty;
            var names = single.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var text = names.Count == 1 ? "비워 두면 하나뿐인 항목을 본다: " + names[0] : "비워 두면 블록마다 하나뿐인 항목을 본다.";
            var many = blocks.Count - single.Count;
            return many == 0 ? text : text.TrimEnd('.') + ". 항목이 여럿인 블록 " + many + "개는 항목을 적어야 볼 수 있다.";
        }

        /// <summary>변수가 든 태그·항목의 문제. 맞는 블록이나 항목이 하나도 없을 때만 말한다. 문제가 없으면 null.</summary>
        /// <param name="needsOneItem">항목을 비웠으면 항목이 하나뿐인 블록이어야 하는지.</param>
        internal static (string Message, bool OfItem)? Problem(string tag, string? item, TagCatalog catalog, bool needsOneItem)
        {
            var name = tag;
            try
            {
                Validate(tag);
                name = item;
                Validate(item);
            }
            catch (FormatException ex)
            {
                return (ex.Message, ReferenceEquals(name, item) && name != null);
            }

            var blocks = FindBlocks(tag, catalog);
            if (blocks.Count == 0) return (HasVariables(tag) ? "'" + tag + "'에 맞는 태그(블록)가 없다." : "태그(블록) '" + tag + "'가 없다." + catalog.MissingBlock(tag).Hint, false);
            var shown = blocks.Count == 1 ? "블록 " + blocks[0].Name : "'" + tag + "'에 맞는 블록 " + blocks.Count + "개";
            if (item is null)
                return needsOneItem && blocks.All(b => b.Items.Count != 1) ? (shown + "에는 항목이 여럿이라 항목을 적어야 한다.", true) : ((string, bool)?)null;
            if (item == ReadEntry.AllItems) return null;
            var regex = ToRegex(item);
            return blocks.Any(b => b.Items.Any(i => regex.IsMatch(i.Name))) ? ((string, bool)?)null : (shown + "에 " + (HasVariables(item) ? "맞는 항목이 없다: '" + item + "'." : "항목 '" + item + "'가 없다."), true);
        }

        /// <summary>수 글의 앞을 0으로 채운다(<c>00</c>이면 두 자리). 맞출 것이 없으면 그대로.</summary>
        internal static string Pad(string value, string format, string where)
        {
            if (format.Length == 0) return value;
            if (!long.TryParse(value.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
                throw new FormatException(where + ": 값 '" + value + "'이 정수가 아니라 자리를 맞출 수 없다.");
            return number.ToString(format, CultureInfo.InvariantCulture);
        }

        private static void Validate(string? name)
        {
            if (!HasVariables(name)) return;
            if (ValueTemplate.HasBraces(VariablePattern.Replace(name!, string.Empty)))
                throw new FormatException("이름 '" + name + "'을 읽지 못했다. 이름 안에는 {$변수}나 {$변수:00}만 쓴다. 다른 항목의 값은 plc.read로 변수에 먼저 넣는다.");
            foreach (var variable in VariablesOf(name))
                if (!RunVariables.IsValidName(variable)) throw new FormatException("이름 '" + name + "'의 변수 이름 '" + variable + "'이 틀렸다(글자·숫자·_, 숫자로 시작하지 않음).");
        }
    }
}
