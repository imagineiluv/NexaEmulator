using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NexaOps.Common;
using NexaSimulator.Scenarios;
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

        private static readonly IDeserializer Deserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();

        /// <summary>시험 묶음 이름(JUnit testsuite). 비우면 파일 이름.</summary>
        public string? Name { get; set; }

        /// <summary>전체 제한 시간(예: 60s, 2m). 이 안에 끝나지 않으면 실패한다.</summary>
        public string? Timeout { get; set; }

        /// <summary>
        /// 띄운 SECS 연결로 차례로 할 단계(<see cref="SecsStep"/>). 시나리오의 단계와 같은 말을 쓴다.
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
            SecsStep.ValidateAll(Secs, "secs 단계");
        }
    }
}
