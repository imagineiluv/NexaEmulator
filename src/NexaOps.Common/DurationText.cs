using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace NexaOps.Common
{
    /// <summary>"3s", "500ms", "1.5s", "2m", 또는 초 수.</summary>
    public static class DurationText
    {
        private static readonly Regex Pattern = new Regex(@"^\s*(?<n>\d+(?:\.\d+)?)\s*(?<unit>ms|s|m|h)?\s*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        public static TimeSpan Parse(string? text, TimeSpan fallback, string what)
        {
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            var match = Pattern.Match(text);
            if (!match.Success) throw new FormatException(what + " '" + text + "'를 읽지 못했다. 3s, 500ms, 2m처럼 쓴다.");
            var number = double.Parse(match.Groups["n"].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            var milliseconds = match.Groups["unit"].Value.ToLowerInvariant() switch
            {
                "ms" => number,
                "m" => number * 60_000,
                "h" => number * 3_600_000,
                _ => number * 1000,
            };
            if (milliseconds > TimeSpan.FromDays(1).TotalMilliseconds) throw new FormatException(what + " '" + text + "'가 너무 길다(하루까지).");
            return TimeSpan.FromMilliseconds(milliseconds);
        }

        public static string Format(TimeSpan value) =>
            value.TotalMilliseconds < 1000 || value.TotalMilliseconds % 1000 != 0
                ? value.TotalMilliseconds < 1000
                    ? ((int)value.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + "ms"
                    : value.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + "s"
                : value.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + "s";

        /// <summary>화면에 보일 글: "500ms", "1.5초", "3초", "2분", "1시간".</summary>
        public static string Words(TimeSpan value)
        {
            if (value.TotalMilliseconds < 1000) return ((int)value.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + "ms";
            if (value.TotalMinutes < 1 || value.TotalSeconds % 60 != 0) return value.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + "초";
            return value.TotalMinutes % 60 != 0
                ? value.TotalMinutes.ToString("0", CultureInfo.InvariantCulture) + "분"
                : value.TotalHours.ToString("0", CultureInfo.InvariantCulture) + "시간";
        }
    }
}
