using System;
using System.Collections.Generic;
using System.Linq;

namespace NexaEmulator.Tags
{
    /// <summary>태그 고르기 목록의 한 줄: 블록 하나, 또는 블록의 항목 하나.</summary>
    public sealed class TagMatch
    {
        internal TagMatch(PlcBlock block, PlcItem? item, string tag, string ioNames)
        {
            Block = block;
            Item = item;
            Tag = tag;
            IoNames = ioNames;
        }

        public PlcBlock Block { get; }

        /// <summary>항목 줄이면 그 항목, 블록 줄이면 null.</summary>
        public PlcItem? Item { get; }

        /// <summary>고르면 태그 칸에 넣을 이름(IOName으로 찾았으면 IOName, 아니면 블록 이름).</summary>
        public string Tag { get; }

        public string IoNames { get; }

        public string Name => Item is null ? Tag : Tag + "." + Item.Name;

        public string Address => Item is null ? Block.Address : Block.ItemAddress(Item);

        public string Detail => Item is null ? "항목 " + Block.Items.Count + "개" : Item.RepresentationText;

        public override string ToString() => Name + " " + Address + " " + Detail;
    }

    /// <summary>
    /// 태그 찾기. 빈칸이나 점으로 나눈 글이 모두 맞는 줄을 고른다. 블록 이름·IOName·항목 이름·주소·표현을 보며
    /// 대소문자·_·-를 가리지 않고, 단어 머리글자로도 찾는다(lsr → LOT_START_REQ).
    /// </summary>
    public static class TagSearch
    {
        public const int MaxCount = 300;

        private static readonly char[] TermSeparators = { ' ', '\t', '.' };

        /// <summary>블록과 항목을 찾는다. 글이 비었으면 모든 블록.</summary>
        public static IReadOnlyList<TagMatch> Find(TagCatalog catalog, string? text, int max = MaxCount)
        {
            if (catalog is null) throw new ArgumentNullException(nameof(catalog));
            var terms = Terms(text);
            var hits = new List<(int Score, TagMatch Match)>();
            foreach (var block in catalog.Blocks)
            {
                var ioNames = catalog.IoTagsOf(block).Select(t => t.IoName).ToList();
                var joined = string.Join(", ", ioNames);
                if (terms.Count == 0)
                {
                    hits.Add((0, new TagMatch(block, null, block.Name, joined)));
                    continue;
                }

                // 낱말마다 블록 쪽에 맞는 점수(작을수록 가깝다). 맞지 않으면 null.
                var tag = block.Name;
                var ofBlock = terms.Select(t => Score(block.Name, t)).ToArray();
                foreach (var ioName in ioNames)
                {
                    var ofIo = terms.Select(t => Score(ioName, t)).ToArray();
                    if (ofIo.Count(s => s != null) > ofBlock.Count(s => s != null)) (tag, ofBlock) = (ioName, ofIo);
                }

                var address = NameSuggest.Normalize(block.Address);
                var whole = ofBlock.Select((s, i) => s ?? (address.StartsWith(terms[i], StringComparison.Ordinal) ? 4 : (int?)null)).ToArray();
                if (whole.All(s => s != null)) hits.Add((whole.Sum(s => s!.Value) * 2, new TagMatch(block, null, tag, joined)));

                foreach (var item in block.Items)
                {
                    var itemAddress = NameSuggest.Normalize(block.ItemAddress(item));
                    var usesItem = false;
                    var total = 0;
                    var all = true;
                    for (var i = 0; i < terms.Count && all; i++)
                    {
                        var own = Score(item.Name, terms[i]) ??
                                  (itemAddress.StartsWith(terms[i], StringComparison.Ordinal) ? 4 :
                                   NameSuggest.Normalize(item.RepresentationText) == terms[i] ? 5 : (int?)null);
                        var best = own ?? ofBlock[i];
                        all = best != null;
                        usesItem |= own != null;
                        total += best ?? 0;
                    }

                    // 항목 줄은 블록 줄보다 뒤에. 낱말이 모두 블록 이름에만 맞으면 그 블록의 항목도 보여 한 번에 고를 수 있게 한다.
                    if (all) hits.Add((total * 2 + (usesItem ? 1 : 20), new TagMatch(block, item, tag, joined)));
                }
            }

            return hits.OrderBy(h => h.Score).Take(max).Select(h => h.Match).ToList();
        }

        /// <summary>블록 하나의 항목을 찾는다. 글이 비었으면 모두.</summary>
        public static IReadOnlyList<TagMatch> FindItems(TagCatalog catalog, PlcBlock block, string? text)
        {
            if (catalog is null) throw new ArgumentNullException(nameof(catalog));
            if (block is null) throw new ArgumentNullException(nameof(block));
            var terms = Terms(text);
            var ioNames = string.Join(", ", catalog.IoTagsOf(block).Select(t => t.IoName));
            var hits = new List<(int Score, TagMatch Match)>();
            foreach (var item in block.Items)
            {
                var address = NameSuggest.Normalize(block.ItemAddress(item));
                var scores = terms.Select(t => Score(item.Name, t) ?? (address.StartsWith(t, StringComparison.Ordinal) ? 4 : (int?)null)).ToList();
                if (scores.All(s => s != null)) hits.Add((scores.Sum(s => s!.Value), new TagMatch(block, item, block.Name, ioNames)));
            }

            return hits.OrderBy(h => h.Score).Select(h => h.Match).ToList();
        }

        private static IReadOnlyList<string> Terms(string? text) =>
            (text ?? string.Empty).Split(TermSeparators, StringSplitOptions.RemoveEmptyEntries).Select(NameSuggest.Normalize).Where(t => t.Length > 0).ToList();

        /// <summary>0 같음, 1 앞부분, 2 가운데, 3 단어 머리글자, 맞지 않으면 null.</summary>
        private static int? Score(string name, string term)
        {
            var key = NameSuggest.Normalize(name);
            if (key == term) return 0;
            if (key.StartsWith(term, StringComparison.Ordinal)) return 1;
            if (key.Contains(term)) return 2;
            if (term.Length < 2) return null;
            var initials = string.Concat(name.Split(new[] { '_', '-', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0])));
            return initials.StartsWith(term, StringComparison.Ordinal) ? 3 : (int?)null;
        }
    }
}
