using System;
using System.Collections.Generic;
using System.Linq;

namespace NexaEmulator.Tags
{
    /// <summary>태그 고르기 목록의 한 줄: 블록 하나, 또는 블록의 항목 하나.</summary>
    public sealed class TagMatch
    {
        internal TagMatch(PlcBlock block, PlcItem? item, string tag, string ioNames, bool byNote = false)
        {
            Block = block;
            Item = item;
            Tag = tag;
            IoNames = ioNames;
            ByNote = byNote;
        }

        /// <summary>낱말 하나라도 이름이 아니라 블록 설명(<see cref="PlcBlock.Note"/>)에 맞았는가. 그러면 설명을 같이 보여야 왜 나왔는지 안다.</summary>
        public bool ByNote { get; }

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
    /// 대소문자·_·-를 가리지 않고, 단어 머리글자로도 찾는다(lsr → LOT_START_REQ). 그렇게 하나도 못 찾으면 흔한 줄임말
    /// (status → STATE, req → REQUEST)과 MAP의 블록 설명(주석의 한글 설명)으로 다시 찾고, 그래도 없으면 _나 -로 이은 글을 낱말로 나눠 찾는다
    /// (port_status_request → REQUEST_PORT_STATE_BLOCK).
    /// </summary>
    public static class TagSearch
    {
        public const int MaxCount = 300;

        private static readonly char[] TermSeparators = { ' ', '\t', '.' };

        private static readonly char[] WordSeparators = { ' ', '\t', '.', '_', '-' };

        /// <summary>같은 뜻으로 MAP 이름에 흔히 쓰는 낱말 묶음. 사양서·모델은 긴 말로, MAP은 줄임말로 적는 일이 많다.</summary>
        private static readonly string[][] AliasGroups =
        {
            new[] { "STATUS", "STATE", "STAT", "STS" },
            new[] { "REQUEST", "REQ", "RQ" },
            new[] { "RESPONSE", "REPLY", "RESP", "RES", "RPY", "ACK" },
            new[] { "ACKNOWLEDGE", "ACK" },
            new[] { "COMPLETE", "COMPLETION", "COMP", "CMPL", "CMP", "DONE", "END" },
            new[] { "COMMAND", "CMD" },
            new[] { "CARRIER", "CARR", "CST", "CASSETTE" },
            new[] { "EQUIPMENT", "EQP", "EQ" },
            new[] { "MESSAGE", "MSG" },
            new[] { "NUMBER", "NUM", "NO" },
            new[] { "COUNT", "CNT", "QTY", "QUANTITY" },
            new[] { "POSITION", "POS" },
            new[] { "ALARM", "ALM" },
            new[] { "ERROR", "ERR" },
            new[] { "EVENT", "EVT" },
            new[] { "READY", "RDY" },
            new[] { "RECIPE", "RCP" },
            new[] { "CHANGE", "CHG" },
            new[] { "CURRENT", "CUR", "CURR" },
            new[] { "RESERVE", "RESERVATION", "REV", "RSV" },
            new[] { "PRODUCT", "PROD" },
            new[] { "TEMPERATURE", "TEMP" },
            new[] { "PRESSURE", "PRESS" },
            new[] { "HEARTBEAT", "ALIVE", "HB" },
        };

        private static readonly Dictionary<string, string[]> Aliases = BuildAliases();

        /// <summary>줄임말로 맞으면 더하는 점수(이름에 그대로 맞은 줄이 먼저 나오게).</summary>
        private const int AliasPenalty = 2;

        /// <summary>블록 설명에만 맞은 낱말의 점수.</summary>
        private const int NoteScore = 6;

        /// <summary>블록과 항목을 찾는다. 글이 비었으면 모든 블록.</summary>
        public static IReadOnlyList<TagMatch> Find(TagCatalog catalog, string? text, int max = MaxCount)
        {
            if (catalog is null) throw new ArgumentNullException(nameof(catalog));
            var terms = Terms(text);
            var hits = Search(catalog, terms, false);
            // 이름으로 하나도 못 찾았을 때만 줄임말과 블록 설명으로 다시 찾는다. 찾던 것은 그대로 찾고, 못 찾던 것만 넓힌다.
            if (hits.Count == 0 && terms.Count > 0) hits = Search(catalog, terms, true);
            // 모델과 사양서는 MAP에 없는 이름을 MAP처럼 이어 적는다(port_status_request). 낱말 순서만 다른 블록이 있어도 하나도 못 찾았다.
            if (hits.Count == 0 && Terms(text, WordSeparators) is { } words && words.Count > terms.Count) hits = Search(catalog, words, true);
            return hits.OrderBy(h => h.Score).Take(max).Select(h => h.Match).ToList();
        }

        /// <param name="wide">줄임말(<see cref="Match"/>)과 블록 설명으로도 맞춘다.</param>
        private static List<(int Score, TagMatch Match)> Search(TagCatalog catalog, IReadOnlyList<string> terms, bool wide)
        {
            int? NameScore(string name, string term) => wide ? Match(name, term) : Score(name, term);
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
                var ofBlock = terms.Select(t => NameScore(block.Name, t)).ToArray();
                foreach (var ioName in ioNames)
                {
                    var ofIo = terms.Select(t => NameScore(ioName, t)).ToArray();
                    if (ofIo.Count(s => s != null) > ofBlock.Count(s => s != null)) (tag, ofBlock) = (ioName, ofIo);
                }

                var address = NameSuggest.Normalize(block.Address);
                var note = NameSuggest.Normalize(block.Note);
                var ofNote = terms.Select(t => wide && note.Length > 0 && note.Contains(t) ? NoteScore : (int?)null).ToArray();
                var whole = ofBlock.Select((s, i) => s ?? (address.StartsWith(terms[i], StringComparison.Ordinal) ? 4 : (int?)null)).ToArray();
                var blockByNote = whole.Any(s => s is null) && whole.Select((s, i) => s ?? ofNote[i]).All(s => s != null);
                if (blockByNote) whole = whole.Select((s, i) => s ?? ofNote[i]).ToArray();
                if (whole.All(s => s != null)) hits.Add((whole.Sum(s => s!.Value) * 2, new TagMatch(block, null, tag, joined, blockByNote)));

                foreach (var item in block.Items)
                {
                    var itemAddress = NameSuggest.Normalize(block.ItemAddress(item));
                    var usesItem = false;
                    var usesNote = false;
                    var total = 0;
                    var all = true;
                    for (var i = 0; i < terms.Count && all; i++)
                    {
                        var own = NameScore(item.Name, terms[i]) ??
                                  (itemAddress.StartsWith(terms[i], StringComparison.Ordinal) ? 4 :
                                   NameSuggest.Normalize(item.RepresentationText) == terms[i] ? 5 : (int?)null);
                        var best = own ?? ofBlock[i];
                        if (best is null && ofNote[i] != null)
                        {
                            best = ofNote[i];
                            usesNote = true;
                        }

                        all = best != null;
                        usesItem |= own != null;
                        total += best ?? 0;
                    }

                    // 항목 줄은 블록 줄보다 뒤에. 낱말이 모두 블록 이름에만 맞으면 그 블록의 항목도 보여 한 번에 고를 수 있게 한다.
                    if (all) hits.Add((total * 2 + (usesItem ? 1 : 20), new TagMatch(block, item, tag, joined, usesNote)));
                }
            }

            return hits;
        }

        /// <summary>블록 하나의 항목을 찾는다. 글이 비었으면 모두.</summary>
        public static IReadOnlyList<TagMatch> FindItems(TagCatalog catalog, PlcBlock block, string? text)
        {
            if (catalog is null) throw new ArgumentNullException(nameof(catalog));
            if (block is null) throw new ArgumentNullException(nameof(block));
            var terms = Terms(text);
            var ioNames = string.Join(", ", catalog.IoTagsOf(block).Select(t => t.IoName));
            List<(int Score, TagMatch Match)> ItemHits(bool wide)
            {
                var hits = new List<(int Score, TagMatch Match)>();
                foreach (var item in block.Items)
                {
                    var address = NameSuggest.Normalize(block.ItemAddress(item));
                    var scores = terms.Select(t => (wide ? Match(item.Name, t) : Score(item.Name, t)) ?? (address.StartsWith(t, StringComparison.Ordinal) ? 4 : (int?)null)).ToList();
                    if (scores.All(s => s != null)) hits.Add((scores.Sum(s => s!.Value), new TagMatch(block, item, block.Name, ioNames)));
                }

                return hits;
            }

            // Find와 같이, 이름으로 못 찾았을 때만 줄임말로 다시 찾는다.
            var found = ItemHits(false);
            if (found.Count == 0 && terms.Count > 0) found = ItemHits(true);
            return found.OrderBy(h => h.Score).Select(h => h.Match).ToList();
        }

        private static IReadOnlyList<string> Terms(string? text, char[]? separators = null) =>
            (text ?? string.Empty).Split(separators ?? TermSeparators, StringSplitOptions.RemoveEmptyEntries).Select(NameSuggest.Normalize).Where(t => t.Length > 0).ToList();

        /// <summary>
        /// 이름에 그대로 맞으면 <see cref="Score"/>. 아니면 같은 뜻의 줄임말(끝의 복수 S를 뗀 말도)이 이름의 낱말과 같거나(네 글자 이상이면) 낱말의 앞부분이면
        /// <see cref="AliasPenalty"/>를 더한 점수. 줄임말은 짧아 가운데 맞기로는 찾지 않는다(EQ가 REQUEST에 맞지 않게).
        /// </summary>
        private static int? Match(string name, string term)
        {
            var direct = Score(name, term);
            if (direct != null) return direct;
            var candidates = new List<string>();
            if (Aliases.TryGetValue(term, out var same)) candidates.AddRange(same);
            if (term.Length > 3 && term.EndsWith("S", StringComparison.Ordinal))
            {
                var single = term.Substring(0, term.Length - 1);
                candidates.Add(single);
                if (Aliases.TryGetValue(single, out var more)) candidates.AddRange(more);
            }

            if (candidates.Count == 0) return null;
            var words = name.Split(new[] { '_', '-', ' ', '.' }, StringSplitOptions.RemoveEmptyEntries).Select(w => w.ToUpperInvariant()).ToList();
            int? best = null;
            foreach (var alias in candidates)
            foreach (var word in words)
            {
                var score = word == alias ? 0 : alias.Length >= 4 && word.StartsWith(alias, StringComparison.Ordinal) ? 1 : (int?)null;
                if (score != null && (best is null || score < best)) best = score;
            }

            return best is null ? null : best + AliasPenalty;
        }

        private static Dictionary<string, string[]> BuildAliases()
        {
            var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach (var group in AliasGroups)
            foreach (var word in group)
            {
                var others = group.Where(w => w != word);
                result[word] = result.TryGetValue(word, out var known) ? known.Concat(others).Distinct().ToArray() : others.ToArray();
            }

            return result;
        }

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
