using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NexaEmulator.Tags;

namespace NexaEmulator.Workflows
{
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
        public static (string Tag, string? Item) Expand(string tag, string? item, TagCatalog catalog, IReadOnlyDictionary<string, string>? variables)
        {
            if (catalog is null) throw new ArgumentNullException(nameof(catalog));
            if (!HasVariables(tag) && !HasVariables(item)) return (tag, item);
            var newTag = Expand(tag, variables);
            var newItem = item is null ? null : Expand(item, variables);
            var used = " (" + string.Join(", ", VariablesOf(tag).Concat(VariablesOf(item)).Distinct(StringComparer.OrdinalIgnoreCase).Select(v => "$" + v + " = " + ValueTemplate.Variable(variables, "$" + v))) + ")";
            var block = catalog.FindBlock(newTag) ?? throw new KeyNotFoundException("태그(블록) '" + newTag + "'가 없다" + used + "." + catalog.MissingBlock(newTag).Hint);
            if (newItem != null && newItem != ReadEntry.AllItems && block.FindItem(newItem) is null)
                throw new KeyNotFoundException("블록 " + block.Name + "에 항목 '" + newItem + "'가 없다" + used + "." + catalog.MissingItem(block, newTag, newItem).Hint);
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
