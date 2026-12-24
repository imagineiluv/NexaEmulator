using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NexaOps.Common;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace NexaSimulator.Testing
{
    /// <summary>
    /// 기대 파일(*.expect.yaml). 콘솔 모드 <c>--expect</c>가 읽고, 연결을 띄운 채 단계를 차례로 한 뒤 통과·실패를 종료 코드와 결과 파일(JUnit XML·TRX)로 낸다.
    /// <code>
    /// name: LOT 시작
    /// timeout: 60s
    /// secs:                                 # 띄운 SECS 연결(설정의 secs:)로 차례로 할 단계
    ///   - wait: connected                   # 상대가 붙을 때까지
    ///     within: 30s
    ///   - send: S6F11_LotStarted            # SMD의 이름으로 보낸다
    ///     reply: S6F12                      # 답이 이것이어야 한다(SxFy 또는 SMD의 이름)
    ///   - receive: S2F41_Start              # 상대가 이 메시지를 보낼 때까지(SxFy 또는 SMD의 이름)
    ///     within: 10s
    /// </code>
    /// </summary>
    public sealed class ExpectationFile
    {
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

        public static readonly TimeSpan DefaultWithin = TimeSpan.FromSeconds(3);

        private static readonly IDeserializer Deserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();

        /// <summary>시험 묶음 이름(JUnit testsuite). 비우면 파일 이름.</summary>
        public string? Name { get; set; }

        /// <summary>전체 제한 시간(예: 60s, 2m). 이 안에 끝나지 않으면 실패한다.</summary>
        public string? Timeout { get; set; }

        /// <summary>
        /// 띄운 SECS 연결로 차례로 할 단계: 붙을 때까지 기다리기, 보내고 답 보기, 받을 때까지 기다리기, 쉬기.
        /// 한 단계가 실패하면 남은 단계는 하지 않는다. 결과에는 "SECS 단계" 하나로 나온다.
        /// </summary>
        public List<SecsStep> Secs { get; set; } = new List<SecsStep>();

        /// <summary>읽은 파일 경로(없으면 null).</summary>
        [YamlIgnore]
        public string? Path { get; set; }

        [YamlIgnore]
        public string DisplayName => string.IsNullOrWhiteSpace(Name)
            ? (Path is null ? "기대 파일" : System.IO.Path.GetFileName(Path))
            : Name!.Trim();

        [YamlIgnore]
        public TimeSpan TimeoutValue => DurationText.Parse(Timeout, DefaultTimeout, "timeout");

        public static ExpectationFile Load(string path)
        {
            var full = System.IO.Path.GetFullPath(path);
            var file = Parse(File.ReadAllText(full), System.IO.Path.GetFileName(full));
            file.Path = full;
            return file;
        }

        /// <summary>YAML 글을 읽고 검사한다. 틀리면 이유를 적은 <see cref="InvalidDataException"/>.</summary>
        public static ExpectationFile Parse(string yaml, string source = "기대 파일")
        {
            ExpectationFile? file;
            try
            {
                file = Deserializer.Deserialize<ExpectationFile?>(yaml);
            }
            catch (YamlException ex)
            {
                throw new InvalidDataException(source + " " + ex.Start.Line + "행 " + ex.Start.Column + "열: " + YamlProblem.Describe(ex, yaml), ex);
            }

            file ??= new ExpectationFile();
            file.Secs ??= new List<SecsStep>();
            try
            {
                file.Validate();
            }
            catch (FormatException ex)
            {
                throw new InvalidDataException(source + ": " + ex.Message, ex);
            }

            return file;
        }

        /// <summary>연결·SMD와 상관없는 것을 검사한다(글 모양, 시간). 연결에 맞는지는 <see cref="ExpectationRunner.Check"/>가 본다.</summary>
        public void Validate()
        {
            _ = TimeoutValue;
            if (Secs.Count == 0) throw new FormatException("secs에 단계가 하나도 없다.");
            if (Secs.Any(s => s is null)) throw new FormatException("secs에 빈 항목(- 만 있는 줄)이 있다.");
            for (var i = 0; i < Secs.Count; i++) Secs[i].Validate(i + 1);
        }
    }

    /// <summary>
    /// SECS 단계 하나: <see cref="Wait"/>(붙을 때까지), <see cref="Send"/>(보내고 답 보기), <see cref="Receive"/>(받을 때까지), 또는 <see cref="Delay"/>만(쉬기).
    /// </summary>
    public sealed class SecsStep
    {
        /// <summary>붙을 때까지 기다리는 시간의 기본값.</summary>
        public static readonly TimeSpan DefaultConnectWithin = TimeSpan.FromSeconds(30);

        private static readonly Regex SxFyPattern = new Regex(@"^S(\d{1,3})F(\d{1,3})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>연결 이름(설정의 secs: name). 띄운 연결이 하나면 생략한다.</summary>
        public string? Link { get; set; }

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

        /// <summary>true면 reply·receive를 SMD의 이름으로 견줄 때 정의에 적힌 값과도 맞아야 한다. 기본은 형식(형식, 길이, 리스트의 항목 수)만 본다.</summary>
        public bool Values { get; set; }

        /// <summary>wait·receive를 기다리는 시간(예: 10s). 기본은 wait 30초, receive 3초. 지나면 실패하고 남은 단계는 하지 않는다.</summary>
        public string? Within { get; set; }

        /// <summary>이 단계를 하기 전에 기다리는 시간(예: 500ms, 1s). 다른 것 없이 적으면 쉬기만 한다.</summary>
        public string? Delay { get; set; }

        [YamlIgnore]
        public bool IsWait => !string.IsNullOrWhiteSpace(Wait);

        [YamlIgnore]
        public bool IsSend => !string.IsNullOrWhiteSpace(Send);

        [YamlIgnore]
        public bool IsReceive => !string.IsNullOrWhiteSpace(Receive);

        [YamlIgnore]
        public TimeSpan WithinValue => DurationText.Parse(Within, IsWait ? DefaultConnectWithin : ExpectationFile.DefaultWithin, "within");

        [YamlIgnore]
        public TimeSpan DelayValue => DurationText.Parse(Delay, TimeSpan.Zero, "delay");

        [YamlIgnore]
        public string DisplayName => IsWait ? "wait " + Wait!.Trim()
            : IsSend ? "send " + Send!.Trim()
            : IsReceive ? "receive " + Receive!.Trim()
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

        internal void Validate(int number)
        {
            var where = number + "번째 secs 단계";
            var kinds = (IsWait ? 1 : 0) + (IsSend ? 1 : 0) + (IsReceive ? 1 : 0);
            if (kinds > 1) throw new FormatException(where + ": wait, send, receive는 한 단계에 하나만 적는다(단계를 나눈다).");
            if (kinds == 0 && string.IsNullOrWhiteSpace(Delay))
                throw new FormatException(where + ": wait(붙을 때까지), send(보낼 메시지), receive(받을 메시지), delay(쉬기) 중 하나를 적는다.");
            if (IsWait && !string.Equals(Wait!.Trim(), "connected", StringComparison.OrdinalIgnoreCase))
                throw new FormatException(where + ": wait에는 connected만 적는다(메시지를 기다리려면 receive).");
            if (!IsSend && !string.IsNullOrWhiteSpace(Reply)) throw new FormatException(where + ": reply는 send와 함께 쓴다.");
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
        }
    }
}
