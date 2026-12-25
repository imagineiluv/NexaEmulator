using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using NexaOps.Common;
using YamlDotNet.Serialization;

namespace NexaSimulator.Scenarios
{
    /// <summary>
    /// SECS 단계 하나. 기대 파일의 <c>secs:</c>와 시나리오의 <c>steps:</c>가 같은 말을 쓴다.
    /// <see cref="Wait"/>(붙을 때까지), <see cref="Send"/>(보내고 답 보기), <see cref="Receive"/>(받을 때까지, 필요하면 답하기),
    /// <see cref="Repeat"/>(안의 단계 되풀이), 또는 <see cref="Delay"/>만(쉬기).
    /// </summary>
    public sealed class SecsStep
    {
        /// <summary>붙을 때까지 기다리는 시간의 기본값.</summary>
        public static readonly TimeSpan DefaultConnectWithin = TimeSpan.FromSeconds(30);

        /// <summary>메시지를 기다리는 시간의 기본값.</summary>
        public static readonly TimeSpan DefaultReceiveWithin = TimeSpan.FromSeconds(3);

        /// <summary>되풀이 횟수로 적을 수 있는 가장 큰 수.</summary>
        public const int MaxRepeat = 1000000;

        /// <summary>되풀이를 겹칠 수 있는 깊이.</summary>
        public const int MaxDepth = 5;

        private static readonly Regex SxFyPattern = new Regex(@"^S(\d{1,3})F(\d{1,3})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>연결 이름(설정의 secs: name). 띄운 연결이 하나면 생략한다. 시나리오에는 적지 않는다(연결마다 따로 돈다).</summary>
        public string? Link { get; set; }

        /// <summary>이 단계를 하기 전에 기다리는 시간(예: 500ms, 1s). 다른 것 없이 적으면 쉬기만 한다.</summary>
        public string? Delay { get; set; }

        /// <summary><c>connected</c>: 상대가 붙을 때까지(HSMS Selected) 기다린다.</summary>
        public string? Wait { get; set; }

        /// <summary>보낼 메시지: 그 연결의 SMD에 있는 이름. 요청(W)이면 답을 기다린다(연결의 T3).</summary>
        public string? Send { get; set; }

        /// <summary>send의 답이 이것이어야 한다: SxFy(예: S6F12) 또는 SMD의 이름(그 정의와 형식이 맞아야 한다). 생략하면 답이 오기만 하면 된다.</summary>
        public string? Reply { get; set; }

        /// <summary>
        /// 상대가 이 메시지를 보낼 때까지 기다린다: SxFy(예: S2F41) 또는 SMD의 이름(그 정의와 형식이 맞는 것만).
        /// 앞의 receive가 맞춘 메시지 뒤에 받은 것 가운데서 찾으므로, 이 단계가 시작하기 전에 이미 받은 것도 맞는다.
        /// </summary>
        public string? Receive { get; set; }

        /// <summary>receive로 받은 요청에 자동 응답 대신 보낼 답: SMD의 이름. 생략하면 평소처럼 자동 응답이 답한다.</summary>
        public string? Answer { get; set; }

        /// <summary>
        /// send나 answer로 보낼 메시지의 값 바꾸기: 항목 이름(또는 자리, 예: RPT/LOTID)과 값. SMD는 바뀌지 않는다.
        /// 값에는 <c>{now}</c>, <c>{seq}</c>와 되풀이 번호 <c>{n}</c>(<c>{n:000}</c>처럼 자릿수도), 앞 단계에서 받은 값
        /// <c>{received:메시지/항목}</c>(<see cref="ReceivedValues"/>)을 쓸 수 있다.
        /// </summary>
        public Dictionary<string, string>? Set { get; set; }

        /// <summary>true면 reply·receive를 SMD의 이름으로 견줄 때 정의에 적힌 값과도 맞아야 한다. 기본은 형식(형식, 길이, 리스트의 항목 수)만 본다.</summary>
        public bool Values { get; set; }

        /// <summary>wait·receive를 기다리는 시간(예: 10s). 기본은 wait 30초, receive 3초. 0이면 제한 없이 기다린다. 지나면 실패하고 남은 단계는 하지 않는다.</summary>
        public string? Within { get; set; }

        /// <summary><see cref="Steps"/>를 되풀이하는 횟수. 0이면 멈출 때까지.</summary>
        public int? Repeat { get; set; }

        /// <summary>되풀이할 단계.</summary>
        public List<SecsStep>? Steps { get; set; }

        [YamlIgnore]
        public bool IsWait => !string.IsNullOrWhiteSpace(Wait);

        [YamlIgnore]
        public bool IsSend => !string.IsNullOrWhiteSpace(Send);

        [YamlIgnore]
        public bool IsReceive => !string.IsNullOrWhiteSpace(Receive);

        [YamlIgnore]
        public bool IsRepeat => Repeat != null || Steps != null;

        /// <summary>쉬기만 하는 단계인지.</summary>
        [YamlIgnore]
        public bool IsDelay => !IsWait && !IsSend && !IsReceive && !IsRepeat;

        /// <summary>연결을 쓰는 단계인지.</summary>
        [YamlIgnore]
        public bool UsesLink => IsWait || IsSend || IsReceive;

        [YamlIgnore]
        public TimeSpan WithinValue => DurationText.Parse(Within, IsWait ? DefaultConnectWithin : DefaultReceiveWithin, "within");

        [YamlIgnore]
        public TimeSpan DelayValue => DurationText.Parse(Delay, TimeSpan.Zero, "delay");

        [YamlIgnore]
        public string DisplayName => IsWait ? "wait " + Wait!.Trim()
            : IsSend ? "send " + Send!.Trim()
            : IsReceive ? "receive " + Receive!.Trim()
            : IsRepeat ? "repeat " + (Repeat ?? 0).ToString(CultureInfo.InvariantCulture)
            : "delay " + DurationText.Format(DelayValue);

        /// <summary>글이 SxFy(S6F12) 꼴이면 Stream과 Function을 준다. 아니면(SMD의 이름) false.</summary>
        public static bool TrySxFy(string? text, out byte stream, out byte function)
        {
            stream = 0;
            function = 0;
            var match = SxFyPattern.Match((text ?? string.Empty).Trim());
            return match.Success
                   && byte.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out stream) && stream <= 127
                   && byte.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out function);
        }

        /// <summary>이 단계와 안의 단계를 모두 복사한다.</summary>
        public SecsStep Clone()
        {
            var copy = (SecsStep)MemberwiseClone();
            copy.Set = Set is null ? null : new Dictionary<string, string>(Set);
            copy.Steps = Steps?.Select(s => s.Clone()).ToList();
            return copy;
        }

        /// <summary>단계 목록을 검사한다(글 모양, 시간). 연결과 SMD에 맞는지는 <see cref="StepChecker"/>가 본다.</summary>
        /// <param name="what">글에 쓸 말(예: "secs 단계").</param>
        internal static void ValidateAll(IReadOnlyList<SecsStep> steps, string what, string prefix = "", int depth = 0)
        {
            for (var i = 0; i < steps.Count; i++)
            {
                var number = prefix + (i + 1).ToString(CultureInfo.InvariantCulture);
                var where = number + "번째 " + what;
                if (steps[i] is null) throw new FormatException(where + "가 비어 있다(- 만 있는 줄).");
                steps[i].Validate(where);
                if (!steps[i].IsRepeat) continue;
                if (depth >= MaxDepth) throw new FormatException(where + ": 되풀이는 " + MaxDepth + "겹까지 넣는다.");
                ValidateAll(steps[i].Steps!, what, number + "-", depth + 1);
            }
        }

        /// <summary>이 단계를 하는 데 시간이 드는지. 멈출 때까지 되풀이하는 묶음에는 이런 단계가 있어야 한다.</summary>
        private bool TakesTime() => IsReceive || IsSend || DelayValue > TimeSpan.Zero || Steps?.Any(s => s.TakesTime()) == true;

        private void Validate(string where)
        {
            var kinds = (IsWait ? 1 : 0) + (IsSend ? 1 : 0) + (IsReceive ? 1 : 0) + (IsRepeat ? 1 : 0);
            if (kinds > 1) throw new FormatException(where + ": wait, send, receive는 한 단계에 하나만 적는다(repeat도 마찬가지다. 단계를 나눈다).");
            if (kinds == 0 && string.IsNullOrWhiteSpace(Delay))
                throw new FormatException(where + ": wait(붙을 때까지), send(보낼 메시지), receive(받을 메시지), delay(쉬기) 중 하나를 적는다. 되풀이는 repeat와 steps로 적는다.");
            if (IsWait && !string.Equals(Wait!.Trim(), "connected", StringComparison.OrdinalIgnoreCase))
                throw new FormatException(where + ": wait에는 connected만 적는다(메시지를 기다리려면 receive).");
            if (!IsSend && !string.IsNullOrWhiteSpace(Reply)) throw new FormatException(where + ": reply는 send와 함께 쓴다.");
            if (!IsReceive && !string.IsNullOrWhiteSpace(Answer)) throw new FormatException(where + ": answer는 receive와 함께 쓴다(send의 답을 보려면 reply).");
            if (Set is { Count: > 0 } && !IsSend && string.IsNullOrWhiteSpace(Answer)) throw new FormatException(where + ": set은 send나 answer와 함께 쓴다.");
            if (!IsWait && !IsReceive && !string.IsNullOrWhiteSpace(Within))
                throw new FormatException(where + ": within은 wait·receive와 함께 쓴다(send의 답은 연결의 T3까지 기다린다).");
            if (Values && !IsReceive && string.IsNullOrWhiteSpace(Reply)) throw new FormatException(where + ": values는 reply·receive와 함께 쓴다.");
            if (Values && TrySxFy(IsReceive ? Receive : Reply, out _, out _))
                throw new FormatException(where + ": values는 SMD의 이름으로 견줄 때만 쓴다(SxFy에는 견줄 정의가 없다).");
            try
            {
                _ = WithinValue;
                _ = DelayValue;
            }
            catch (FormatException ex)
            {
                throw new FormatException(where + ": " + ex.Message, ex);
            }

            if (!IsRepeat) return;
            if (Repeat is null) throw new FormatException(where + ": steps는 repeat(횟수)와 함께 쓴다.");
            if (Repeat < 0 || Repeat > MaxRepeat) throw new FormatException(where + ": repeat는 0~" + MaxRepeat + " 사이다(0이면 멈출 때까지).");
            if (Steps is null || Steps.Count == 0) throw new FormatException(where + ": repeat에는 되풀이할 steps를 적는다.");
            if (Repeat == 0 && !Steps.Any(s => s?.TakesTime() == true))
                throw new FormatException(where + ": 멈출 때까지 되풀이하는 묶음(repeat: 0)에는 send, receive, delay 중 하나가 있어야 한다.");
        }
    }
}
