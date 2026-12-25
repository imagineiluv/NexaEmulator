using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace NexaSimulator.Secs
{
    /// <summary>요청·응답 짝에서 그 메시지가 맡은 자리.</summary>
    public enum PairKind
    {
        /// <summary>짝이 없고, 짝이 있어야 하는 메시지도 아니다.</summary>
        None,

        /// <summary>응답을 받은 요청.</summary>
        Request,

        /// <summary>요청에 맞는 응답.</summary>
        Reply,

        /// <summary>응답을 바랐는데(W) 로그에 응답이 없는 요청.</summary>
        NoReply,

        /// <summary>로그에 요청이 없는 응답.</summary>
        NoRequest,
    }

    /// <summary>메시지 하나의 짝.</summary>
    public sealed class SecsPair
    {
        internal SecsPair(PairKind kind, int partner, TimeSpan? elapsed)
        {
            Kind = kind;
            Partner = partner;
            Elapsed = elapsed;
        }

        /// <summary>짝이 없는 메시지.</summary>
        public static SecsPair None { get; } = new SecsPair(PairKind.None, -1, null);

        /// <summary>답을 받지 못한 요청.</summary>
        public static SecsPair Unanswered { get; } = new SecsPair(PairKind.NoReply, -1, null);

        public PairKind Kind { get; }

        /// <summary>짝의 자리(목록에서 몇 번째인지). 없으면 -1.</summary>
        public int Partner { get; }

        /// <summary>요청에서 응답까지 걸린 시간. 시각을 읽지 못했으면 null.</summary>
        public TimeSpan? Elapsed { get; }

        /// <summary>화면에 보일 글. 예: 12 ms, 1.25 s, 답 없음.</summary>
        public string Text
        {
            get
            {
                switch (Kind)
                {
                    case PairKind.NoReply: return "답 없음";
                    case PairKind.NoRequest: return "요청 없음";
                    case PairKind.Request:
                    case PairKind.Reply: return Elapsed is null ? "짝 있음" : SecsPairs.Format(Elapsed.Value);
                    default: return string.Empty;
                }
            }
        }
    }

    /// <summary>
    /// 로그의 요청과 응답을 짝짓는다. SystemBytes가 있으면 그것으로, 없으면 차례로(같은 Stream의 Function+1) 맞춘다.
    /// </summary>
    public static class SecsPairs
    {
        /// <summary>응답을 기다리는 같은 SxFy 요청을 이만큼까지만 기억한다(W 없이 끝없이 오는 메시지 때문).</summary>
        private const int MaxOpen = 256;

        private static readonly Regex DateTimePattern = new Regex(
            @"(?<y>\d{4})[-/.](?<mo>\d{2})[-/.](?<d>\d{2})[ T](?<h>\d{2}):(?<mi>\d{2}):(?<s>\d{2})(?:[.,:](?<f>\d{1,7}))?",
            RegexOptions.CultureInvariant);

        private static readonly Regex ClockPattern = new Regex(
            @"(?<![\d:])(?<h>\d{2}):(?<mi>\d{2}):(?<s>\d{2})(?:[.,:](?<f>\d{1,7}))?", RegexOptions.CultureInvariant);

        /// <summary>구분 글자 없이 붙여 쓴 시각: HHmmss, HHmmssfff, yyyyMMddHHmmss, yyyyMMddHHmmssfff.</summary>
        private static readonly Regex DigitsPattern = new Regex(@"^\D*(?<n>\d{6}|\d{9}|\d{14}|\d{17})\D*$", RegexOptions.CultureInvariant);

        /// <summary>목록의 메시지마다 짝을 찾는다. 돌려주는 목록은 <paramref name="entries"/>와 길이가 같다.</summary>
        public static IReadOnlyList<SecsPair> Find(IReadOnlyList<LogEntry> entries)
        {
            if (entries is null) throw new ArgumentNullException(nameof(entries));
            var pairs = new SecsPair[entries.Count];
            var open = new Dictionary<int, List<int>>(); // Stream*256+Function → 응답을 기다리는 요청의 자리
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry.Function % 2 == 1)
                {
                    var key = entry.Stream * 256 + entry.Function;
                    if (!open.TryGetValue(key, out var list)) open[key] = list = new List<int>();
                    if (list.Count >= MaxOpen) list.RemoveAt(0);
                    list.Add(i);
                    continue;
                }

                var request = entry.Function == 0 ? TakeAborted(entries, open, entry) : Take(entries, open, entry.Stream * 256 + entry.Function - 1, entry);
                if (request < 0)
                {
                    pairs[i] = new SecsPair(PairKind.NoRequest, -1, null);
                    continue;
                }

                var elapsed = Elapsed(entries[request].Time, entry.Time);
                pairs[request] = new SecsPair(PairKind.Request, i, elapsed);
                pairs[i] = new SecsPair(PairKind.Reply, request, elapsed);
            }

            for (var i = 0; i < pairs.Length; i++)
                pairs[i] ??= entries[i].Wait ? new SecsPair(PairKind.NoReply, -1, null) : SecsPair.None;
            return pairs;
        }

        /// <summary>걸린 시간을 짧게 적는다.</summary>
        public static string Format(TimeSpan elapsed)
        {
            var ms = elapsed.TotalMilliseconds;
            if (ms < 1000) return Math.Round(ms).ToString(CultureInfo.InvariantCulture) + " ms";
            return (ms / 1000).ToString(ms < 10000 ? "0.00" : "0.0", CultureInfo.InvariantCulture) + " s";
        }

        /// <summary>로그의 시각 글을 읽는다. 날짜가 없으면 1년 1월 1일의 시각으로 돌려준다.</summary>
        public static bool TryTime(string? text, out DateTime time, out bool hasDate)
        {
            time = default;
            hasDate = false;
            if (string.IsNullOrWhiteSpace(text)) return false;
            try
            {
                var match = DateTimePattern.Match(text);
                if (match.Success)
                {
                    hasDate = true;
                    time = new DateTime(Number(match, "y"), Number(match, "mo"), Number(match, "d")) + Clock(match);
                    return true;
                }

                match = ClockPattern.Match(text);
                if (match.Success)
                {
                    time = DateTime.MinValue + Clock(match);
                    return true;
                }

                match = DigitsPattern.Match(text);
                if (!match.Success) return false;
                var digits = match.Groups["n"].Value;
                hasDate = digits.Length >= 14;
                var date = hasDate ? new DateTime(Part(digits, 0, 4), Part(digits, 4, 2), Part(digits, 6, 2)) : DateTime.MinValue;
                var clock = hasDate ? digits.Substring(8) : digits;
                var span = new TimeSpan(0, Part(clock, 0, 2), Part(clock, 2, 2), Part(clock, 4, 2), clock.Length > 6 ? Part(clock, 6, 3) : 0);
                if (span >= TimeSpan.FromDays(1) || Part(clock, 2, 2) > 59 || Part(clock, 4, 2) > 59) return false;
                time = date + span;
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
                return false; // 13월이나 25시처럼 시각이 아닌 숫자.
            }
        }

        /// <summary>두 시각 글 사이의 시간. 읽지 못하면 null.</summary>
        public static TimeSpan? Between(string? from, string? to) => Elapsed(from, to);

        private static TimeSpan? Elapsed(string? from, string? to)
        {
            if (!TryTime(from, out var start, out var startDate) || !TryTime(to, out var end, out var endDate) || startDate != endDate) return null;
            var elapsed = end - start;
            if (elapsed < TimeSpan.Zero && !startDate) elapsed += TimeSpan.FromDays(1); // 날짜 없는 로그가 자정을 넘겼다.
            return elapsed < TimeSpan.Zero ? (TimeSpan?)null : elapsed;
        }

        private static TimeSpan Clock(Match match)
        {
            var fraction = match.Groups["f"].Success ? match.Groups["f"].Value.PadRight(7, '0') : "0";
            var span = new TimeSpan(Number(match, "h"), Number(match, "mi"), Number(match, "s")) + TimeSpan.FromTicks(long.Parse(fraction, CultureInfo.InvariantCulture));
            if (Number(match, "h") > 23 || Number(match, "mi") > 59 || Number(match, "s") > 59) throw new ArgumentOutOfRangeException(nameof(match));
            return span;
        }

        private static int Number(Match match, string group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);

        private static int Part(string digits, int start, int length) => int.Parse(digits.Substring(start, length), CultureInfo.InvariantCulture);

        /// <summary>기다리는 요청 가운데 이 응답의 요청을 꺼낸다. 없으면 -1.</summary>
        private static int Take(IReadOnlyList<LogEntry> entries, Dictionary<int, List<int>> open, int key, LogEntry reply)
        {
            if (!open.TryGetValue(key, out var list)) return -1;
            var at = Match(entries, list, reply);
            if (at < 0) return -1;
            var request = list[at];
            list.RemoveAt(at);
            return request;
        }

        /// <summary>SxF0(중단)은 같은 Stream의 어느 요청에든 답이 된다.</summary>
        private static int TakeAborted(IReadOnlyList<LogEntry> entries, Dictionary<int, List<int>> open, LogEntry reply)
        {
            var best = -1;
            List<int>? bestList = null;
            var bestAt = -1;
            foreach (var pair in open)
            {
                if (pair.Key / 256 != reply.Stream) continue;
                var at = Match(entries, pair.Value, reply);
                if (at < 0) continue;
                // SystemBytes가 없으면 가장 오래 기다린 요청을 고른다.
                if (best >= 0 && pair.Value[at] > best) continue;
                best = pair.Value[at];
                bestList = pair.Value;
                bestAt = at;
            }

            bestList?.RemoveAt(bestAt);
            return best;
        }

        private static int Match(IReadOnlyList<LogEntry> entries, List<int> list, LogEntry reply)
        {
            // SystemBytes가 있으면 가장 가까운(늦은) 같은 번호, 없으면 가장 오래 기다린 요청.
            if (reply.SystemBytes is not null)
            {
                for (var i = list.Count - 1; i >= 0; i--)
                {
                    var request = entries[list[i]];
                    if (request.SystemBytes == reply.SystemBytes && Opposite(request, reply)) return i;
                }
            }

            for (var i = 0; i < list.Count; i++)
            {
                var request = entries[list[i]];
                if ((request.SystemBytes is null || reply.SystemBytes is null) && Opposite(request, reply)) return i;
            }

            return -1;
        }

        /// <summary>요청과 응답은 방향이 반대다. 한쪽이라도 방향을 모르면 따지지 않는다.</summary>
        private static bool Opposite(LogEntry request, LogEntry reply) =>
            request.Direction == LogDirection.Unknown || reply.Direction == LogDirection.Unknown || request.Direction != reply.Direction;
    }
}
