using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;

namespace NexaEmulator.Workflows
{
    /// <summary>쓸 값 한 줄: <c>태그.항목 = 값</c>.</summary>
    public sealed class WriteEntry
    {
        public WriteEntry(string? tag, string? item, string value)
        {
            Tag = string.IsNullOrWhiteSpace(tag) ? null : tag!.Trim();
            Item = string.IsNullOrWhiteSpace(item) ? null : item!.Trim();
            Value = value ?? string.Empty;
        }

        /// <summary>태그(블록). 노드의 태그를 쓰는 줄(항목만 적은 줄)이면 null.</summary>
        public string? Tag { get; }

        /// <summary>항목. 항목이 하나뿐인 블록이면 null이어도 된다.</summary>
        public string? Item { get; }

        /// <summary>쓸 값. {태그.항목}·{$변수} 자리표시를 쓸 수 있다.</summary>
        public string Value { get; }

        public string Target => Tag is null ? Item ?? string.Empty : Item is null ? Tag : Tag + "." + Item;

        public override string ToString() => Target + " ← " + (Value.Length == 0 ? "(빈 값)" : Value);
    }

    /// <summary>한 블록에 한 번에 쓸 항목 값들(<see cref="WriteList.Resolve"/>).</summary>
    internal sealed class BlockWrite
    {
        public BlockWrite(PlcBlock block, string tag)
        {
            Block = block;
            Tag = tag;
        }

        public PlcBlock Block { get; }

        /// <summary>적은 이름(IOName일 수도 있다).</summary>
        public string Tag { get; }

        public List<KeyValuePair<PlcItem, string>> Values { get; } = new List<KeyValuePair<PlcItem, string>>();

        public List<string> Texts { get; } = new List<string>();
    }

    /// <summary>
    /// 한 노드에서 쓸 값 여러 개. 줄바꿈이나 <c>;</c>로 나눈 <c>태그.항목 = 값</c>이다. 노드의 태그를 적었으면 점 없는 이름은 그 블록의 항목이고,
    /// 적지 않았으면 항목이 하나뿐인 블록이다. 값에 <c>;</c>나 앞뒤 빈칸이 있으면 <c>"…"</c>로 감싼다(안의 따옴표는 두 번).
    /// </summary>
    public static class WriteList
    {
        /// <summary>목록 글을 읽는다. 비었으면 빈 목록. 틀리면 몇 번째가 왜 틀렸는지 담은 <see cref="FormatException"/>.</summary>
        public static IReadOnlyList<WriteEntry> Parse(string? text, string? nodeTag) => AssignmentLine.Parse(text, "쓸 값", "태그.항목 = 값").Select(l => ToEntry(l, nodeTag)).ToList();

        /// <summary>줄마다 적혀 있던 글(<see cref="Parse"/>와 같은 차례).</summary>
        internal static IReadOnlyList<string> Sources(string? text) => AssignmentLine.Parse(text, "쓸 값", "태그.항목 = 값").Select(l => l.SourceIn(text!)).ToList();

        /// <summary>줄들을 글로 적는다(한 줄에 하나).</summary>
        public static string Format(IEnumerable<WriteEntry> entries) =>
            string.Join("\n", (entries ?? throw new ArgumentNullException(nameof(entries))).Select(e => e.Target + " = " + AssignmentLine.Quote(e.Value)));

        /// <summary>태그 이름만 바꾼다(값의 자리표시까지). 항목만 적은 줄은 <paramref name="nodeTag"/>의 항목으로 물어본다. 읽지 못하는 글은 그대로 둔다.</summary>
        public static string Rewrite(string text, string? nodeTag, TagRename rename)
        {
            if (text is null) throw new ArgumentNullException(nameof(text));
            if (rename is null) throw new ArgumentNullException(nameof(rename));
            IReadOnlyList<AssignmentLine> lines;
            try
            {
                lines = AssignmentLine.Parse(text, "쓸 값", "태그.항목 = 값");
            }
            catch (FormatException)
            {
                return text;
            }

            // 뒤에서부터 바꿔 앞의 자리가 밀리지 않게 한다.
            foreach (var line in lines.Reverse())
            {
                var value = ValueTemplate.Rewrite(line.Value, rename);
                if (value != line.Value) text = text.Remove(line.ValueStart, line.ValueLength).Insert(line.ValueStart, AssignmentLine.Quote(value));
                var entry = ToEntry(line, nodeTag);
                var (tag, item) = rename(entry.Tag ?? nodeTag!, entry.Item);
                var target = entry.Tag is null ? item ?? string.Empty : item is null ? tag : tag + "." + item;
                if (target != line.Target) text = text.Remove(line.TargetStart, line.Target.Length).Insert(line.TargetStart, target);
            }

            return text;
        }

        /// <summary>노드의 태그·항목·값과 목록을 한 줄씩으로. 태그·항목·값은 적혀 있으면 첫 줄이다(목록이 있고 항목과 값을 비우면 태그는 목록이 쓸 블록일 뿐이다).</summary>
        public static IReadOnlyList<WriteEntry> Combine(string? tag, string? item, string? value, string? writes)
        {
            var list = Parse(writes, tag);
            if (list.Count > 0 && string.IsNullOrWhiteSpace(item) && string.IsNullOrWhiteSpace(value)) return list;
            return new[] { new WriteEntry(tag, item, value ?? string.Empty) }.Concat(list).ToList();
        }

        /// <summary>
        /// 줄들을 쓴다. 자리표시는 모두 먼저 바꾸고(쓰기 전에 읽기를 끝낸다), 이름과 값도 모두 먼저 본다. 하나라도 틀리면 아무것도 쓰지 않는다.
        /// 블록마다 메모리 쓰기 한 번이고, 블록은 처음 나온 순서대로 쓴다. 쓴 것을 적은 글을 돌려준다.
        /// </summary>
        internal static string Write(PlcDevice device, string? nodeTag, IReadOnlyList<WriteEntry> entries, IReadOnlyDictionary<string, string> variables, ICollection<ResolvedName>? resolved = null)
        {
            var groups = Resolve(device, nodeTag, entries, variables, resolved);
            foreach (var group in groups) device.WriteItems(group.Block, group.Values);
            return Describe(groups);
        }

        /// <summary>
        /// 쓰기 전 단계: 이름과 자리표시를 풀고 값을 모두 보고 블록마다 묶는다(블록은 처음 나온 순서). 하나라도 틀리면 <see cref="FormatException"/> 등.
        /// 에뮬레이터 쓰기(<see cref="Write"/>)와 클라이언트 쓰기(<see cref="Runtime.ClientWriter"/>)가 같이 쓴다.
        /// </summary>
        internal static IReadOnlyList<BlockWrite> Resolve(PlcDevice device, string? nodeTag, IReadOnlyList<WriteEntry> entries, IReadOnlyDictionary<string, string> variables, ICollection<ResolvedName>? resolved = null)
        {
            var groups = new List<BlockWrite>();
            foreach (var entry in entries)
            {
                var (tag, item) = NameTemplate.Expand(entry.Tag ?? nodeTag ?? throw new FormatException("쓸 태그가 없다: " + entry), entry.Item, device.Catalog, variables, resolved);
                var block = device.RequireBlock(tag);
                var value = ValueTemplate.Expand(entry.Value, device, variables, resolved);
                var pairs = item is null && block.Items.Count > 1 ? SplitBlock(block, value) : new[] { new KeyValuePair<PlcItem, string>(PlcDevice.RequireItem(block, item), value) };
                var group = groups.FirstOrDefault(g => ReferenceEquals(g.Block, block));
                if (group is null)
                {
                    group = new BlockWrite(block, tag);
                    groups.Add(group);
                }

                foreach (var pair in pairs)
                {
                    if (group.Values.Any(v => ReferenceEquals(v.Key, pair.Key))) throw new FormatException(tag + "." + pair.Key.Name + "을 두 번 쓴다.");
                    try
                    {
                        PlcDevice.NormalizeValue(block, pair.Key, pair.Value);
                    }
                    catch (FormatException ex)
                    {
                        throw new FormatException(tag + "." + pair.Key.Name + ": " + ex.Message, ex);
                    }

                    group.Values.Add(pair);
                }

                var shown = (value.Length == 0 ? "(빈 값)" : value) + (value == entry.Value ? string.Empty : " (" + entry.Value + ")");
                group.Texts.Add((group.Texts.Count == 0 ? tag : string.Empty) + (item is null ? string.Empty : "." + item) + " ← " + shown);
            }

            return groups;
        }

        /// <summary>쓴 것을 적은 글. 예: "REPLY_BLOCK.RESULT ← 1, .REPLY ← 1; STATUS.MODE ← 2".</summary>
        internal static string Describe(IEnumerable<BlockWrite> groups) => string.Join("; ", groups.Select(g => string.Join(", ", g.Texts)));

        /// <summary>편집기 경고: 읽을 수 없는 글, 없는 태그·항목, 같은 항목 두 번, 틀린 자리표시.</summary>
        internal static IReadOnlyList<TagProblem> Find(string where, string? tag, string? item, string? value, string? writes, TagCatalog catalog)
        {
            var problems = new List<TagProblem>();
            void Add(string message, MissingName? missing = null) => problems.Add(new TagProblem(where, message, missing));
            IReadOnlyList<WriteEntry> entries;
            int first;
            try
            {
                entries = Combine(tag, item, value, writes);
                first = entries.Count - Parse(writes, tag).Count;
            }
            catch (FormatException ex)
            {
                Add(ex.Message);
                return problems;
            }

            var seen = new HashSet<PlcItem>();
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                // 노드의 태그·항목·값에서 온 첫 줄은 그 칸에서 따로 검사한다. 여기서는 목록과 겹치는지만 본다.
                var fromList = i >= first;
                var name = entry.Tag ?? tag!;
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (NameTemplate.HasVariables(name) || NameTemplate.HasVariables(entry.Item))
                {
                    if (!fromList) continue;
                    var problem = NameTemplate.Problem(name, entry.Item, catalog, needsOneItem: true);

                    // 태그 칸의 이름에 맞는 블록이 없는 것은 그 칸에서 알린다.
                    if (problem != null && (entry.Tag != null || problem.Value.OfItem)) Add(entry.Target + ": " + problem.Value.Message);
                    problems.AddRange(ValueTemplate.Find(where + " " + entry.Target, entry.Value, catalog));
                    if (problem is null && !NameTemplate.HasVariables(entry.Item) && WriteValueCheck.OfItem(name, entry.Item, entry.Value, catalog) is string misfit) Add(misfit);
                    continue;
                }

                var block = catalog.FindBlock(name);
                var found = block is null ? null : entry.Item is null ? (block.Items.Count == 1 ? block.Items[0] : null) : block.FindItem(entry.Item);
                if (fromList)
                {
                    if (block is null)
                    {
                        // 태그 칸의 이름이 없으면 그 칸에서 이미 알린다.
                        if (entry.Tag != null)
                        {
                            var missing = catalog.MissingBlock(name);
                            Add(entry.Target + "의 태그(블록) '" + name + "'가 없다." + missing.HintInList(ValueOf(entry)), missing);
                        }
                    }
                    else if (found is null && entry.Item != null)
                    {
                        var missing = catalog.MissingItem(block, name, entry.Item);
                        Add(entry.Target + ": 블록 " + block.Name + "에 항목 '" + entry.Item + "'가 없다." + missing.HintInList(ValueOf(entry)), missing);
                    }
                    else if (found is null)
                    {
                        Add(entry.Target + ": 블록 " + block.Name + "에는 항목이 " + block.Items.Count + "개라 '" + name + ".항목'처럼 적어야 한다.");
                    }

                    problems.AddRange(ValueTemplate.Find(where + " " + entry.Target, entry.Value, catalog));
                    if (entry.Value.Length == 0 && found != null && found.Representation != ItemRepresentation.A)
                        Add(entry.Target + "의 값이 비어 있다. 빈 값은 글자(A) 항목에만 쓸 수 있다.");
                    if (found != null && WriteValueCheck.OfItem(name, entry.Item, entry.Value, catalog) is string error) Add(error);
                }

                IEnumerable<PlcItem> items = found != null ? new[] { found }
                    : block != null && entry.Item is null ? block.Items.Take(entry.Value.Split(',').Length)
                    : Enumerable.Empty<PlcItem>();
                foreach (var target in items)
                    if (!seen.Add(target)) Add(block!.Name + "." + target.Name + "을 두 번 쓴다.");
            }

            return problems;
        }

        /// <summary>경고가 보이는 "태그.항목" 뒤에 붙일 " = 값". 길거나 여러 줄이면 뺀다.</summary>
        private static string ValueOf(WriteEntry entry) =>
            entry.Value.Length > 40 || entry.Value.IndexOf('\n') >= 0 ? string.Empty : " = " + AssignmentLine.Quote(entry.Value);

        private static IReadOnlyList<KeyValuePair<PlcItem, string>> SplitBlock(PlcBlock block, string value)
        {
            var values = value.Split(',');
            if (values.Length > block.Items.Count)
                throw new FormatException("블록 " + block.Name + "의 항목은 " + block.Items.Count + "개인데 값이 " + values.Length + "개다.");
            return values.Select((v, i) => new KeyValuePair<PlcItem, string>(block.Items[i], v)).ToList();
        }

        private static WriteEntry ToEntry(AssignmentLine line, string? nodeTag)
        {
            var dot = line.Target.IndexOf('.');
            if (dot == 0 && !string.IsNullOrWhiteSpace(nodeTag)) return new WriteEntry(null, line.Target.Substring(1), line.Value);
            if (dot >= 0) return new WriteEntry(line.Target.Substring(0, dot), line.Target.Substring(dot + 1), line.Value);
            return string.IsNullOrWhiteSpace(nodeTag) ? new WriteEntry(line.Target, null, line.Value) : new WriteEntry(null, line.Target, line.Value);
        }
    }
}
