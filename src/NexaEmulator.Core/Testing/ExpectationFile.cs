using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NexaEmulator.Workflows;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace NexaEmulator.Testing
{
    /// <summary>
    /// 기대 조건 파일(*.expect.yaml). 콘솔 모드 <c>--expect</c>가 읽고, 장치를 띄운 채 조건을 보다가 통과·실패를 종료 코드와 JUnit XML로 낸다.
    /// <code>
    /// name: LOT 시작 핸드셰이크
    /// timeout: 60s
    /// run:                                  # 띄운 뒤 실행할 워크플로우(선택)
    ///   - workflow: lot-start
    ///     delay: 1s
    /// expectations:
    ///   - name: REQ 뒤 3초 안에 REPLY 1
    ///     when: EQ01_LOT_START_REQ.REQ = 1  # 거짓에서 참이 될 때마다
    ///     then: EQ01_LOT_START_REPLY.REPLY = 1
    ///     within: 3s
    ///   - name: 거절하지 않는다
    ///     never: EQ01_LOT_START_REPLY.RESULT = 2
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

        /// <summary>전체 제한 시간(예: 60s, 2m). 이 안에 끝나지 않은 기대는 실패한다.</summary>
        public string? Timeout { get; set; }

        /// <summary>장치를 띄운 뒤 실행할 워크플로우.</summary>
        public List<ExpectationRun> Run { get; set; } = new List<ExpectationRun>();

        public List<Expectation> Expectations { get; set; } = new List<Expectation>();

        /// <summary>읽은 파일 경로(없으면 null).</summary>
        [YamlIgnore]
        public string? Path { get; set; }

        [YamlIgnore]
        public string DisplayName => string.IsNullOrWhiteSpace(Name)
            ? (Path is null ? "기대 조건" : System.IO.Path.GetFileName(Path))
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
        public static ExpectationFile Parse(string yaml, string source = "기대 조건")
        {
            ExpectationFile? file;
            try
            {
                file = Deserializer.Deserialize<ExpectationFile?>(yaml);
            }
            catch (YamlException ex)
            {
                throw new InvalidDataException(source + " " + ex.Start.Line + "행 " + ex.Start.Column + "열: " + Configuration.EmulatorSettings.Describe(ex, yaml), ex);
            }

            file ??= new ExpectationFile();
            file.Run ??= new List<ExpectationRun>();
            file.Expectations ??= new List<Expectation>();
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

        /// <summary>장치·태그와 상관없는 것을 검사한다(글 모양, 시간, 이름). 장치에 맞는지는 <see cref="ExpectationRunner.Check"/>가 본다.</summary>
        public void Validate()
        {
            _ = TimeoutValue;
            if (Expectations.Count == 0) throw new FormatException("expectations에 기대가 하나도 없다.");
            if (Expectations.Any(e => e is null)) throw new FormatException("expectations에 빈 항목(- 만 있는 줄)이 있다.");
            if (Run.Any(r => r is null)) throw new FormatException("run에 빈 항목(- 만 있는 줄)이 있다.");
            for (var i = 0; i < Expectations.Count; i++) Expectations[i].Validate(i + 1);
            foreach (var run in Run)
            {
                if (string.IsNullOrWhiteSpace(run.Workflow)) throw new FormatException("run의 workflow가 비어 있다.");
                _ = run.DelayValue;
            }

            var twice = Expectations.GroupBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (twice != null) throw new FormatException("기대 이름 '" + twice.Key + "'가 두 번 나온다.");
        }
    }

    /// <summary>장치를 띄운 뒤 실행할 워크플로우 하나.</summary>
    public sealed class ExpectationRun
    {
        /// <summary>장치 이름. 장치가 하나면 생략한다.</summary>
        public string? Device { get; set; }

        /// <summary>워크플로우 id 또는 이름.</summary>
        public string? Workflow { get; set; }

        /// <summary>띄운 뒤 이만큼 기다렸다가 실행한다(예: 500ms, 1s).</summary>
        public string? Delay { get; set; }

        [YamlIgnore]
        public TimeSpan DelayValue => DurationText.Parse(Delay, TimeSpan.Zero, "run.delay");
    }

    public enum ExpectationKind
    {
        /// <summary>when이 참이 될 때마다 within 안에 then이 참이 된다.</summary>
        Response,

        /// <summary>시작한 뒤 within 안에 then이 참이 된다(when 없음).</summary>
        Eventually,

        /// <summary>끝날 때까지 never가 한 번도 참이 되지 않는다.</summary>
        Never,
    }

    /// <summary>기대 하나.</summary>
    public sealed class Expectation
    {
        public string? Name { get; set; }

        /// <summary>장치 이름. 장치가 하나면 생략한다.</summary>
        public string? Device { get; set; }

        /// <summary>이 조건이 거짓에서 참이 될 때마다 <see cref="Then"/>을 기다린다. "태그.항목 = 값"을 ;로 나눠 여럿 적는다.</summary>
        public string? When { get; set; }

        /// <summary>참이 돼야 할 조건. 값의 자리표시 {태그.항목}은 when이 참이 된 순간의 값으로 바꾼다.</summary>
        public string? Then { get; set; }

        /// <summary>then을 기다리는 시간(예: 3s, 500ms). 기본 3초.</summary>
        public string? Within { get; set; }

        /// <summary>끝날 때까지 한 번도 참이 되면 안 되는 조건.</summary>
        public string? Never { get; set; }

        /// <summary>조건이 여럿일 때 all(모두, 기본) 또는 any(하나라도).</summary>
        public string? Match { get; set; }

        /// <summary>when이 적어도 이만큼 일어나야 통과한다(기본 1). 0이면 일어나지 않아도 된다.</summary>
        public int? Count { get; set; }

        [YamlIgnore]
        public ExpectationKind Kind => !string.IsNullOrWhiteSpace(Never) ? ExpectationKind.Never
            : string.IsNullOrWhiteSpace(When) ? ExpectationKind.Eventually : ExpectationKind.Response;

        [YamlIgnore]
        public TimeSpan WithinValue => DurationText.Parse(Within, ExpectationFile.DefaultWithin, "within");

        [YamlIgnore]
        public int CountValue => Count ?? 1;

        [YamlIgnore]
        public string DisplayName => string.IsNullOrWhiteSpace(Name)
            ? Kind switch
            {
                ExpectationKind.Never => "never " + Never!.Trim(),
                ExpectationKind.Eventually => Then!.Trim() + " (" + DurationText.Format(WithinValue) + " 안)",
                _ => When!.Trim() + " → " + Then!.Trim(),
            }
            : Name!.Trim();

        internal void Validate(int number)
        {
            var where = number + "번째 기대" + (string.IsNullOrWhiteSpace(Name) ? string.Empty : "(" + Name!.Trim() + ")");
            var hasNever = !string.IsNullOrWhiteSpace(Never);
            if (hasNever && (!string.IsNullOrWhiteSpace(When) || !string.IsNullOrWhiteSpace(Then)))
                throw new FormatException(where + ": never는 when·then과 함께 쓰지 않는다.");
            if (!hasNever && string.IsNullOrWhiteSpace(Then))
                throw new FormatException(where + ": then(참이 돼야 할 조건)이나 never(참이 되면 안 되는 조건)를 적는다.");
            if (Count < 0) throw new FormatException(where + ": count는 0 이상이다.");
            try
            {
                _ = WithinValue;
                ConditionList.NormalizeMatch(Match);
                ConditionList.Parse(When);
                ConditionList.Parse(Then);
                ConditionList.Parse(Never);
            }
            catch (FormatException ex)
            {
                throw new FormatException(where + ": " + ex.Message, ex);
            }
        }
    }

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
    }
}
