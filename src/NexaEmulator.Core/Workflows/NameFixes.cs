using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NexaEmulator.Tags;

namespace NexaEmulator.Workflows
{
    /// <summary>워크플로우들에 적혔지만 MAP에 없는 이름 하나.</summary>
    public sealed class MissingUse
    {
        internal MissingUse(string name, string? tag, string? block, MissingName missing)
        {
            Name = name;
            Tag = tag;
            Block = block;
            Suggestions = missing.Suggestions;
            Elsewhere = missing.Elsewhere;
        }

        /// <summary>없는 이름(블록 또는 항목).</summary>
        public string Name { get; }

        /// <summary>항목이면 그 앞에 적힌 태그. 블록이면 null.</summary>
        public string? Tag { get; }

        /// <summary>항목이면 그 항목을 찾을 블록(태그를 바꾸기로 했으면 바꾼 이름). 블록이면 null.</summary>
        public string? Block { get; }

        public bool IsItem => Tag != null;

        /// <summary>적힌 모양: 블록 또는 태그.항목.</summary>
        public string Text => Tag is null ? Name : Tag + "." + Name;

        public IReadOnlyList<string> Suggestions { get; }

        /// <summary>같은 이름의 항목이 있는 다른 블록.</summary>
        public IReadOnlyList<string> Elsewhere { get; }

        /// <summary>이 이름을 쓰는 파일 이름들.</summary>
        public IReadOnlyList<string> Files => _files;

        private readonly List<string> _files = new List<string>();

        internal void UsedIn(string file)
        {
            if (!_files.Contains(file)) _files.Add(file);
        }
    }

    /// <summary>
    /// MAP이 바뀌어 없어진 이름을 모든 워크플로우와 기대 파일에서 모으고, 고른 이름으로 바꾸는 계획을 만든다.
    /// </summary>
    public sealed class NameFixes
    {
        private readonly IReadOnlyList<string> _workflows;
        private readonly IReadOnlyList<string> _expectations;
        private readonly Func<string?, bool> _ofDevice;
        private readonly TagCatalog _catalog;
        private readonly List<(string File, string Tag, string? Item)> _uses = new List<(string, string, string?)>();
        private readonly Dictionary<string, string> _chosen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>파일을 읽어 적힌 이름을 모은다. 매개 변수는 <see cref="RenamePlan.Create"/>와 같다.</summary>
        public NameFixes(IEnumerable<string> workflows, IEnumerable<string> expectations, Func<string?, bool> ofDevice, TagCatalog catalog)
        {
            _workflows = (workflows ?? throw new ArgumentNullException(nameof(workflows))).ToList();
            _expectations = (expectations ?? throw new ArgumentNullException(nameof(expectations))).ToList();
            _ofDevice = ofDevice ?? throw new ArgumentNullException(nameof(ofDevice));
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            var notes = new List<string>();
            var seen = new HashSet<(string, string, string?)>();
            foreach (var path in _workflows.Concat(_expectations))
            {
                var file = Path.GetFileName(path);
                (string Tag, string? Item, bool Added) last = (string.Empty, null, false);
                (string, string?) Record(string tag, string? item)
                {
                    // {태그.항목+1}은 이름 전체("항목+1")를 먼저 묻고 앞부분("항목")을 이어서 묻는다. 전체가 MAP에 있는 이름일 때만 그것을 적은 것으로 본다.
                    if (ValueTemplate.IsSumOf(Text(last.Tag, last.Item), Text(tag, item)))
                    {
                        if (NameTemplate.Problem(last.Tag, last.Item, catalog, false) is null) return (tag, item);
                        if (last.Added)
                        {
                            seen.Remove((path, last.Tag, last.Item));
                            _uses.RemoveAt(_uses.Count - 1);
                        }
                    }

                    last = (tag, item, seen.Add((path, tag, item)));
                    if (last.Added) _uses.Add((file, tag, item));
                    return (tag, item);
                }

                var isWorkflow = _workflows.Contains(path);
                var none = Array.Empty<string>();
                notes.AddRange(RenamePlan.Create(isWorkflow ? new[] { path } : none, isWorkflow ? none : new[] { path }, ofDevice, _ => Record).Notes);
            }

            Notes = notes;
        }

        /// <summary>읽지 못한 파일. "파일: 이유".</summary>
        public IReadOnlyList<string> Notes { get; }

        /// <summary>MAP에 없는 이름들. 블록에 새 이름을 고르면, 그 블록에 없는 항목이 바로 뒤에 나온다.</summary>
        public IReadOnlyList<MissingUse> Find()
        {
            var found = new List<MissingUse>();
            void Add(string name, string? tag, string? block, string file, Func<MissingName> missing)
            {
                var use = found.FirstOrDefault(u => Same(u.Name, name) && Same(u.Tag, tag));
                if (use is null) found.Add(use = new MissingUse(name, tag, block, missing()));
                use.UsedIn(file);
            }

            foreach (var (file, tag, item) in _uses)
            {
                var name = tag;
                var problem = NameTemplate.Problem(tag, item, _catalog, false);
                if (problem != null && !problem.Value.OfItem)
                {
                    Add(tag, null, null, file, () => NameTemplate.HasVariables(tag) ? new MissingName(tag, null, Array.Empty<string>(), Array.Empty<string>()) : _catalog.MissingBlock(tag));
                    if (!(Chosen(tag, null) is string chosen)) continue;
                    name = chosen;
                    problem = NameTemplate.Problem(name, item, _catalog, false);
                }

                if (problem is null || item is null) continue;
                Add(item, tag, name, file, () => NameTemplate.FindBlocks(name, _catalog).FirstOrDefault() is PlcBlock block
                    ? _catalog.MissingItem(block, name, item) : new MissingName(item, name, Array.Empty<string>(), Array.Empty<string>()));
            }

            // 블록 바로 뒤에 그 블록의 항목을 둔다.
            var blocks = found.Where(u => !u.IsItem).ToList();
            return found.Where(u => !u.IsItem || !blocks.Any(b => Same(b.Name, u.Tag)))
                .SelectMany(u => u.IsItem ? new[] { u } : new[] { u }.Concat(found.Where(i => Same(i.Tag, u.Name)))).ToList();
        }

        /// <summary>없는 이름 대신 쓸 이름을 고른다. 비우면 그대로 둔다. MAP에 없는 이름이면 고르지 않은 것으로 두고 이유를 돌려준다.</summary>
        public string? Choose(MissingUse use, string? name)
        {
            if (use is null) throw new ArgumentNullException(nameof(use));
            _chosen.Remove(Key(use.Name, use.Tag));
            if (string.IsNullOrWhiteSpace(name)) return null;
            var problem = use.IsItem ? NameTemplate.Problem(use.Block!, name!.Trim(), _catalog, false) : NameTemplate.Problem(name!.Trim(), null, _catalog, false);
            if (problem != null) return problem.Value.Message;
            _chosen[Key(use.Name, use.Tag)] = name!.Trim();
            return null;
        }

        /// <summary>그 이름 대신 쓰기로 고른 이름. 고르지 않았으면 null.</summary>
        public string? Choice(MissingUse use) =>
            use is null ? throw new ArgumentNullException(nameof(use)) : use.IsItem ? ChosenItem(use.Tag!, use.Name, use.Block!) : Chosen(use.Name, null);

        /// <summary>고른 이름으로 파일들을 바꾸는 계획.</summary>
        public RenamePlan Plan() => RenamePlan.Create(_workflows, _expectations, _ofDevice, _ => (tag, item) =>
        {
            var name = NameTemplate.Problem(tag, null, _catalog, false) is null ? tag : Chosen(tag, null) ?? tag;
            if (item is null || NameTemplate.Problem(name, item, _catalog, false) is null) return (name, item);
            return (name, ChosenItem(tag, item, name) ?? item);
        });

        /// <summary>항목 대신 고른 이름. 블록을 다시 골라 그 블록에 없는 이름이 되었으면 null.</summary>
        private string? ChosenItem(string tag, string item, string block) =>
            Chosen(item, tag) is string chosen && NameTemplate.Problem(block, chosen, _catalog, false) is null ? chosen : null;

        private string? Chosen(string name, string? tag) => _chosen.TryGetValue(Key(name, tag), out var chosen) ? chosen : null;

        private static string Text(string tag, string? item) => item is null ? tag : tag + "." + item;

        private static string Key(string name, string? tag) => tag is null ? name : tag + "\n" + name;

        private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
