using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace NexaEmulator.Tags
{
    /// <summary>
    /// 없는 이름과 비슷한 이름을 고른다. 순서: ① 대소문자·_·-·빈칸만 다른 것 ② 글자 몇 개만 다른 것(빠짐·더함·바뀜·이웃 두 글자 자리바꿈)
    /// ③ _로 나눈 단어가 절반 넘게 겹치는 것. 앞 순서에서 찾으면 뒤는 보지 않는다.
    /// </summary>
    public static class NameSuggest
    {
        public const int MaxCount = 3;

        private static readonly char[] Separators = { '_', '-', ' ', '.' };

        public static IReadOnlyList<string> Find(string? name, IEnumerable<string> candidates, int max = MaxCount)
        {
            if (candidates is null) throw new ArgumentNullException(nameof(candidates));
            var key = Normalize(name);
            if (key.Length == 0) return Array.Empty<string>();
            var words = Words(name!);
            var limit = key.Length <= 3 ? 1 : Math.Max(2, key.Length / 8);
            var hits = new List<(int Rank, double Score, string Name)>();
            foreach (var candidate in candidates.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var other = Normalize(candidate);
                if (other == key)
                {
                    hits.Add((0, 0, candidate));
                    continue;
                }

                var distance = Math.Abs(other.Length - key.Length) > limit ? int.MaxValue : Distance(key, other);
                if (distance <= limit)
                {
                    hits.Add((1, distance, candidate));
                    continue;
                }

                var otherWords = Words(candidate);
                var common = words.Intersect(otherWords).Count();
                var share = (double)common / Math.Max(words.Count, otherWords.Count);
                if (share > 0.5) hits.Add((2, -share, candidate));
            }

            // 정렬이 안정적이라 점수가 같으면 후보 순서(MAP 순서)를 지킨다.
            // 더 확실한 까닭으로 고른 이름이 있으면 그것만 보인다(멀리 비슷한 이름은 헷갈리게만 한다).
            var best = hits.Count == 0 ? 0 : hits.Min(h => h.Rank);
            return hits.Where(h => h.Rank == best).OrderBy(h => h.Score).Take(max).Select(h => h.Name).ToList();
        }

        /// <summary>견줄 때 쓰는 모양: 대문자, _·-·빈칸 없이.</summary>
        public static string Normalize(string? name)
        {
            var result = new StringBuilder();
            foreach (var c in name ?? string.Empty)
                if (c != '_' && c != '-' && !char.IsWhiteSpace(c)) result.Append(char.ToUpperInvariant(c));
            return result.ToString();
        }

        private static IReadOnlyList<string> Words(string name) =>
            name.ToUpperInvariant().Split(Separators, StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();

        /// <summary>Damerau-Levenshtein 거리(이웃 두 글자 자리바꿈을 하나로 센다).</summary>
        internal static int Distance(string a, string b)
        {
            var before = new int[b.Length + 1];
            var previous = new int[b.Length + 1];
            var current = new int[b.Length + 1];
            for (var j = 0; j <= b.Length; j++) previous[j] = j;
            for (var i = 1; i <= a.Length; i++)
            {
                current[0] = i;
                for (var j = 1; j <= b.Length; j++)
                {
                    var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    var best = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
                    if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) best = Math.Min(best, before[j - 2] + 1);
                    current[j] = best;
                }

                var spare = before;
                before = previous;
                previous = current;
                current = spare;
            }

            return previous[b.Length];
        }
    }

    /// <summary>MAP에 없는 이름 하나와, 대신 쓸 만한 이름.</summary>
    public sealed class MissingName
    {
        internal MissingName(string name, string? tag, IReadOnlyList<string> suggestions, IReadOnlyList<string> elsewhere, string? howTo = null)
        {
            HowTo = howTo;
            Name = name;
            Tag = tag;
            Suggestions = suggestions;
            Elsewhere = elsewhere;
        }

        /// <summary>없는 이름(블록 또는 항목).</summary>
        public string Name { get; }

        /// <summary>없는 것이 항목이면 그 앞에 적은 태그(블록) 이름. 블록이 없으면 null.</summary>
        public string? Tag { get; }

        public bool IsItem => Tag != null;

        /// <summary>비슷한 이름(가까운 것부터).</summary>
        public IReadOnlyList<string> Suggestions { get; }

        /// <summary>같은 이름의 항목이 있는 다른 블록.</summary>
        public IReadOnlyList<string> Elsewhere { get; }

        /// <summary>이름은 MAP에 있는데 적은 자리나 꼴이 틀렸으면 맞게 적는 법. 아니면 null.</summary>
        public string? HowTo { get; }

        /// <summary>경고 뒤에 붙이는 글(" 혹시 …?"). 알려 줄 것이 없으면 빈 글.</summary>
        public string Hint =>
            HowTo != null ? " " + HowTo :
            TagCatalog.HintOf(Suggestions) +
            (Elsewhere.Count == 0 ? string.Empty : " 같은 이름의 항목이 " + string.Join(", ", Elsewhere) + "에 있다.");
    }
}
