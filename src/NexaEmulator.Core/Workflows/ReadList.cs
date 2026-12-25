using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;

namespace NexaEmulator.Workflows
{
    /// <summary>읽을 값 한 줄: <c>변수 = 태그.항목</c>, 또는 <c>앞글_ = 태그.*</c>(블록의 모든 항목).</summary>
    public sealed class ReadEntry
    {
        public const string AllItems = "*";

        public ReadEntry(string variable, string tag, string? item)
        {
            Variable = variable;
            Tag = tag;
            Item = item;
        }

        /// <summary>변수 이름($ 없이). 블록 전체면 항목 이름 앞에 붙일 글.</summary>
        public string Variable { get; }

        public string Tag { get; }

        /// <summary>항목. 항목이 하나뿐인 블록이면 null, 블록 전체면 <see cref="AllItems"/>.</summary>
        public string? Item { get; }

        public bool IsAll => Item == AllItems;

        public string Source => Item is null ? Tag : Tag + "." + Item;

        public override string ToString() => "$" + Variable + (IsAll ? "*" : string.Empty) + " = " + Source;
    }

    /// <summary>한 노드에서 변수로 읽을 값 여러 개. 줄바꿈이나 <c>;</c>로 나눈 <c>변수 = 태그.항목</c>.</summary>
    public static class ReadList
    {
        public static IReadOnlyList<ReadEntry> Parse(string? text) => Lines(text).Select(ToEntry).ToList();

        /// <summary>줄마다 적혀 있던 글(<see cref="Parse"/>와 같은 차례).</summary>
        internal static IReadOnlyList<string> Sources(string? text) => Lines(text).Select(l => l.SourceIn(text!)).ToList();

        public static string Format(IEnumerable<ReadEntry> entries) =>
            string.Join("\n", (entries ?? throw new ArgumentNullException(nameof(entries))).Select(e => e.Variable + " = " + e.Source));

        /// <summary>태그 이름만 바꾼다. 읽지 못하는 글은 그대로 둔다.</summary>
        public static string Rewrite(string text, TagRename rename)
        {
            if (text is null) throw new ArgumentNullException(nameof(text));
            if (rename is null) throw new ArgumentNullException(nameof(rename));
            IReadOnlyList<(AssignmentLine Line, ReadEntry Entry)> lines;
            try
            {
                lines = Lines(text).Select(l => (l, ToEntry(l))).ToList();
            }
            catch (FormatException)
            {
                return text;
            }

            foreach (var (line, entry) in lines.Reverse())
            {
                var (tag, item) = rename(entry.Tag, entry.IsAll ? null : entry.Item);
                if (entry.IsAll) item = ReadEntry.AllItems;
                var source = item is null ? tag : tag + "." + item;
                if (source != entry.Source) text = text.Remove(line.ValueStart, line.ValueLength).Insert(line.ValueStart, source);
            }

            return text;
        }

        /// <summary>블록 전체를 읽을 때의 변수 이름: 앞글 + 항목 이름(변수에 쓸 수 없는 글자는 _).</summary>
        public static string VariableOf(string prefix, PlcItem item)
        {
            var name = new StringBuilder(prefix);
            foreach (var c in (item ?? throw new ArgumentNullException(nameof(item))).Name) name.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
            return name.ToString();
        }

        /// <summary>
        /// 블록마다 메모리를 한 번만 읽어 변수에 넣는다. 같은 블록의 값은 한 순간의 값이라 클라이언트가 쓰는 중간에 섞이지 않는다.
        /// 이름은 모두 먼저 찾고, 하나라도 없으면 아무 변수도 바꾸지 않는다. 읽은 것을 적은 글을 돌려준다.
        /// </summary>
        internal static string Read(PlcDevice device, IReadOnlyList<ReadEntry> entries, ConcurrentDictionary<string, string> variables, ICollection<ResolvedName>? resolved = null)
        {
            var wanted = new List<(string Variable, PlcBlock Block, PlcItem Item)>();
            foreach (var entry in entries)
            {
                var (tag, item) = NameTemplate.Expand(entry.Tag, entry.Item, device.Catalog, variables, resolved);
                var block = device.RequireBlock(tag);
                if (entry.IsAll) wanted.AddRange(block.Items.Select(i => (VariableOf(entry.Variable, i), block, i)));
                else wanted.Add((entry.Variable, block, PlcDevice.RequireItem(block, item)));
            }

            foreach (var (variable, _, item) in wanted)
                if (!RunVariables.IsValidName(variable)) throw new FormatException("변수 이름 '" + variable + "'이 틀렸다(항목 " + item.Name + "). 글자·숫자·_로 쓰고 숫자로 시작하지 않는다.");

            var values = new Dictionary<PlcItem, string>();
            foreach (var group in wanted.GroupBy(w => w.Block))
            {
                var items = group.Select(w => w.Item).Distinct().ToList();
                var read = device.ReadItems(group.Key, items);
                for (var i = 0; i < items.Count; i++) values[items[i]] = read[i];
            }

            foreach (var (variable, _, item) in wanted) variables[variable] = values[item];
            return string.Join(", ", wanted.Select(w => "$" + w.Variable + " = " + (values[w.Item].Length == 0 ? "(빈 값)" : values[w.Item])));
        }

        /// <summary>편집기 경고: 읽을 수 없는 글, 틀리거나 겹친 변수 이름, 없는 태그·항목.</summary>
        internal static IReadOnlyList<TagProblem> Find(string where, string? text, TagCatalog catalog)
        {
            var problems = new List<TagProblem>();
            void Add(string message, MissingName? missing = null) => problems.Add(new TagProblem(where, message, missing));
            IReadOnlyList<ReadEntry> entries;
            try
            {
                entries = Parse(text);
            }
            catch (FormatException ex)
            {
                Add(ex.Message);
                return problems;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void AddVariable(string name)
            {
                if (!RunVariables.IsValidName(name)) Add("변수 이름 '" + name + "'이 틀렸다(글자·숫자·_, 숫자로 시작하지 않음).");
                else if (!seen.Add(name)) Add("변수 $" + name + "에 두 번 읽는다. 뒤의 값만 남는다.");
            }

            foreach (var entry in entries)
            {
                if (NameTemplate.HasVariables(entry.Source))
                {
                    var problem = NameTemplate.Problem(entry.Tag, entry.Item, catalog, needsOneItem: true);
                    if (problem != null) Add(entry.Source + ": " + problem.Value.Message);
                    if (!entry.IsAll) AddVariable(entry.Variable);
                    continue;
                }

                var block = catalog.FindBlock(entry.Tag);
                if (block is null)
                {
                    var missing = catalog.MissingBlock(entry.Tag);
                    Add(entry.Source + "의 태그(블록) '" + entry.Tag + "'가 없다." + missing.HintInList(), missing);
                }
                else if (entry.Item != null && !entry.IsAll && block.FindItem(entry.Item) is null)
                {
                    var missing = catalog.MissingItem(block, entry.Tag, entry.Item);
                    Add(entry.Source + ": 블록 " + block.Name + "에 항목 '" + entry.Item + "'가 없다." + missing.HintInList(), missing);
                }
                else if (entry.Item is null && block.Items.Count != 1)
                {
                    Add(entry.Source + ": 블록 " + block.Name + "에는 항목이 " + block.Items.Count + "개라 '" + entry.Tag + ".항목'이나 '" + entry.Tag + ".*'처럼 적어야 한다.");
                }

                if (!entry.IsAll) AddVariable(entry.Variable);
                else if (block != null)
                    foreach (var item in block.Items) AddVariable(VariableOf(entry.Variable, item));
            }

            return problems;
        }

        private static IReadOnlyList<AssignmentLine> Lines(string? text) => AssignmentLine.Parse(text, "읽을 값", "변수 = 태그.항목");

        private static ReadEntry ToEntry(AssignmentLine line)
        {
            var variable = line.Target.StartsWith("$", StringComparison.Ordinal) ? line.Target.Substring(1) : line.Target;
            var dot = line.Value.IndexOf('.');
            var tag = (dot < 0 ? line.Value : line.Value.Substring(0, dot)).Trim();
            var item = dot < 0 ? null : line.Value.Substring(dot + 1).Trim();
            if (tag.Length == 0 || item?.Length == 0) throw new FormatException("읽을 값 '" + line.Target + "'에 '태그.항목'을 적어야 한다: '" + line.Value + "'");
            return new ReadEntry(variable, tag, item);
        }
    }
}
