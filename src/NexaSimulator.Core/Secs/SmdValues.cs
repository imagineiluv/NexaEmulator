using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using NexaGEM.Abstractions;

namespace NexaSimulator.Secs
{
    /// <summary>
    /// SMD 값의 자리표시. 보낼 때 값으로 바뀐다.
    /// <c>{now}</c>는 지금 시각(yyyyMMddHHmmss), <c>{now:형식}</c>은 그 형식의 시각, <c>{seq}</c>는 보낼 때마다 1씩 늘어나는 번호다.
    /// </summary>
    public static class SmdValues
    {
        private const string DefaultTime = "yyyyMMddHHmmss";

        private static readonly Regex Pattern = new Regex(@"\{(?:seq|now(?::(?<format>[^{}]+))?)\}", RegexOptions.CultureInvariant);

        private static long _sequence;

        /// <summary>글에 자리표시가 있는지.</summary>
        public static bool HasPlaceholder(string? text) => !string.IsNullOrEmpty(text) && text!.IndexOf('{') >= 0 && Pattern.IsMatch(text);

        /// <summary>자리표시를 값으로 바꾼다. <paramref name="sending"/>이 참이면 번호를 쓰고 넘긴다. 번호는 글 하나에서 한 번만 넘긴다.</summary>
        public static string Resolve(string text, bool sending)
        {
            if (!HasPlaceholder(text)) return text;
            long? number = null;
            return Pattern.Replace(text, match =>
            {
                if (match.Value == "{seq}")
                {
                    number ??= sending ? Interlocked.Increment(ref _sequence) : Interlocked.Read(ref _sequence) + 1;
                    return number.Value.ToString(CultureInfo.InvariantCulture);
                }

                var format = match.Groups["format"].Success ? match.Groups["format"].Value : DefaultTime;
                try
                {
                    return DateTime.Now.ToString(format, CultureInfo.InvariantCulture);
                }
                catch (FormatException)
                {
                    return match.Value; // 시각 형식이 아니다. 그대로 두면 값 확인에서 드러난다.
                }
            });
        }

        /// <summary>번호를 처음(다음에 1)으로 되돌린다.</summary>
        public static void ResetSequence() => Interlocked.Exchange(ref _sequence, 0);

        /// <summary>
        /// 글 보기에서 본문을 다시 읽어 들인 뒤, 사람이 고치지 않은 자리의 자리표시를 되살린다.
        /// 글에는 자리표시가 값으로 바뀌어 보이므로, 보였던 값과 같은 자리는 고치지 않은 것으로 본다.
        /// </summary>
        /// <param name="before">글로 보이기 전의 본문.</param>
        /// <param name="shown">글로 보였던 값.</param>
        /// <param name="after">글에서 다시 읽은 본문.</param>
        public static void KeepPlaceholders(SmdItem? before, Item? shown, SmdItem? after)
        {
            if (before is null || shown is null || after is null || before.Format != after.Format) return;
            if (before.IsList)
            {
                for (var i = 0; i < before.Children.Count && i < after.Children.Count && i < shown.Items.Count; i++)
                    KeepPlaceholders(before.Children[i], shown.Items[i], after.Children[i]);
                return;
            }

            if (!before.HasPlaceholder) return;
            try
            {
                // 번호는 그사이 넘어갔을 수 있어서 보였던 값과 견준다.
                if (SmlText.Build(shown.Format, after.Value).Equals(shown)) after.Value = before.Value;
            }
            catch (Exception ex) when (ex is FormatException || ex is OverflowException)
            {
                // 고쳐 적은 값이 형식에 맞지 않는다. 그대로 둔다.
            }
        }
    }
}
