using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using NexaOps.Common;
using NexaSimulator.Secs;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace NexaSimulator.Scenarios
{
    /// <summary>시나리오가 시작하는 때.</summary>
    public enum ScenarioStart
    {
        /// <summary>사람이 시작한다.</summary>
        Manual,

        /// <summary>연결될 때마다.</summary>
        Connected,

        /// <summary>첫 단계(receive)의 메시지를 받을 때마다.</summary>
        Received,

        /// <summary>연결되어 있는 동안 일정한 간격으로.</summary>
        Every,
    }

    /// <summary>
    /// 시나리오 파일(*.scenario.yaml): 이름, 시작하는 때, 차례로 할 단계. 창과 콘솔이 같은 파일을 쓴다.
    /// <code>
    /// name: 원격 시작 명령
    /// start: received                 # manual(기본), connected, received(첫 단계의 메시지를 받으면), every 10s
    /// steps:
    ///   - receive: S2F41_Start
    ///     answer: S2F42_HostCommandAck
    ///   - repeat: 25
    ///     steps:
    ///       - send: S6F11_LotStarted
    ///         set: { LOTID: "LOT{n:000}" }
    ///       - delay: 1s
    /// </code>
    /// </summary>
    public sealed class Scenario
    {
        public const string Extension = ".scenario.yaml";

        /// <summary>가장 짧은 시작 간격.</summary>
        public static readonly TimeSpan MinEvery = TimeSpan.FromMilliseconds(100);

        private const string What = "단계";

        private static readonly IDeserializer Deserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();

        private static readonly ISerializer Serializer = new SerializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .WithQuotingNecessaryStrings()
            .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitDefaults | DefaultValuesHandling.OmitEmptyCollections)
            .WithIndentedSequences()
            .DisableAliases()
            .Build();

        /// <summary>이름. 비우면 파일 이름.</summary>
        public string? Name { get; set; }

        /// <summary>시작하는 때: <c>manual</c>, <c>connected</c>, <c>received</c>, <c>every 10s</c>. 비우면 manual.</summary>
        public string? Start { get; set; }

        /// <summary>false면 저절로 시작하지 않는다. 직접 시작할 수는 있다.</summary>
        [DefaultValue(true)]
        public bool Enabled { get; set; } = true;

        public List<SecsStep> Steps { get; set; } = new List<SecsStep>();

        /// <summary>읽거나 쓴 파일의 경로. 아직 저장하지 않았으면 null.</summary>
        [YamlIgnore]
        public string? Path { get; set; }

        [YamlIgnore]
        public string DisplayName => !string.IsNullOrWhiteSpace(Name) ? Name!.Trim() : Path is null ? "이름 없는 시나리오" : NameOf(Path);

        [YamlIgnore]
        public ScenarioStart StartKind => ParseStart(Start).Kind;

        /// <summary>시작 간격(<see cref="ScenarioStart.Every"/>일 때).</summary>
        [YamlIgnore]
        public TimeSpan EveryValue => ParseStart(Start).Every;

        /// <summary>저절로 시작하는지.</summary>
        [YamlIgnore]
        public bool IsAutomatic => Enabled && StartKind != ScenarioStart.Manual;

        /// <summary>파일 이름에서 확장자를 뺀 것.</summary>
        public static string NameOf(string path)
        {
            var name = System.IO.Path.GetFileName(path);
            return name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - Extension.Length) : name;
        }

        public static Scenario Load(string path)
        {
            var full = System.IO.Path.GetFullPath(path);
            var scenario = Parse(File.ReadAllText(full), System.IO.Path.GetFileName(full));
            scenario.Path = full;
            return scenario;
        }

        /// <summary>YAML 글을 읽고 검사한다. 틀리면 까닭을 적은 <see cref="InvalidDataException"/>.</summary>
        public static Scenario Parse(string yaml, string source = "시나리오")
        {
            Scenario? scenario;
            try
            {
                scenario = Deserializer.Deserialize<Scenario?>(yaml);
            }
            catch (YamlException ex)
            {
                throw new InvalidDataException(source + " " + ex.Start.Line + "행 " + ex.Start.Column + "열: " + YamlProblem.Describe(ex, yaml), ex);
            }

            scenario ??= new Scenario();
            scenario.Steps ??= new List<SecsStep>();
            try
            {
                scenario.Validate();
            }
            catch (FormatException ex)
            {
                throw new InvalidDataException(source + ": " + ex.Message, ex);
            }

            return scenario;
        }

        /// <summary>글 모양을 검사한다. 틀리면 <see cref="FormatException"/>. SMD에 맞는지는 <see cref="Problems"/>가 본다.</summary>
        public void Validate()
        {
            var kind = StartKind;
            if (Steps.Count == 0) throw new FormatException("steps에 단계가 하나도 없다.");
            SecsStep.ValidateAll(Steps, What);
            if (Flat(Steps).Any(s => !string.IsNullOrWhiteSpace(s.Link))) throw new FormatException("시나리오의 단계에는 link를 적지 않는다. 시나리오는 그것을 켠 연결에서 돈다.");
            if (kind == ScenarioStart.Received && (!Steps[0].IsReceive || Steps[0].DelayValue > TimeSpan.Zero))
                throw new FormatException("start: received는 첫 단계의 메시지를 받으면 시작한다. 첫 단계를 delay 없는 receive로 적는다.");
        }

        /// <summary>SMD에 맞지 않는 곳. 없으면 빈 목록.</summary>
        public IReadOnlyList<string> Problems(SmdFile smd, string owner = "SMD")
        {
            var problems = new List<string>();
            StepChecker.Check(Steps, What, (step, where) => (smd, owner), (number, step, text) => problems.Add(text));
            return problems;
        }

        public string ToYaml() => Serializer.Serialize(this);

        /// <summary>파일에 쓴다. 사람이 적어 둔 주석은 남지 않는다.</summary>
        public void Save(string path)
        {
            var full = System.IO.Path.GetFullPath(path);
            AtomicFile.WriteAllText(full, ToYaml(), new UTF8Encoding(false));
            Path = full;
        }

        public Scenario Clone()
        {
            var copy = (Scenario)MemberwiseClone();
            copy.Steps = Steps.Select(s => s.Clone()).ToList();
            return copy;
        }

        /// <summary>시작하는 때를 읽는다. 틀리면 <see cref="FormatException"/>.</summary>
        internal static (ScenarioStart Kind, TimeSpan Every) ParseStart(string? text)
        {
            var words = (text ?? string.Empty).Trim().Split(new[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries);
            var word = words.Length == 0 ? "manual" : words[0].ToLowerInvariant();
            if (word == "every" && words.Length == 2)
            {
                var every = DurationText.Parse(words[1], TimeSpan.Zero, "start: every");
                if (every < MinEvery) throw new FormatException("start: every의 간격은 " + DurationText.Format(MinEvery) + "보다 짧을 수 없다.");
                return (ScenarioStart.Every, every);
            }

            if (words.Length <= 1)
            {
                switch (word)
                {
                    case "manual": return (ScenarioStart.Manual, TimeSpan.Zero);
                    case "connected": return (ScenarioStart.Connected, TimeSpan.Zero);
                    case "received": return (ScenarioStart.Received, TimeSpan.Zero);
                }
            }

            throw new FormatException("start '" + text + "'는 manual, connected, received, every 10s 가운데 하나여야 한다.");
        }

        private static IEnumerable<SecsStep> Flat(IEnumerable<SecsStep> steps) => steps.SelectMany(s => s.Steps is null ? new[] { s } : new[] { s }.Concat(Flat(s.Steps)));
    }

    /// <summary>폴더에서 찾은 시나리오 파일 하나. 읽지 못했으면 <see cref="Error"/>에 까닭이 있다.</summary>
    public sealed class ScenarioFile
    {
        private ScenarioFile(string path, Scenario? scenario, string? error)
        {
            Path = path;
            Scenario = scenario;
            Error = error;
        }

        public string Path { get; }

        public Scenario? Scenario { get; }

        public string? Error { get; }

        /// <summary>폴더의 *.scenario.yaml을 이름 순으로 읽는다(아래 폴더는 보지 않는다). 폴더가 없으면 빈 목록.</summary>
        public static IReadOnlyList<ScenarioFile> LoadFolder(string folder)
        {
            if (!Directory.Exists(folder)) return new ScenarioFile[0];
            return Directory.GetFiles(folder, "*" + Scenario.Extension)
                .OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase)
                .Select(Read)
                .ToList();
        }

        private static ScenarioFile Read(string path)
        {
            try
            {
                return new ScenarioFile(path, Scenario.Load(path), null);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                return new ScenarioFile(path, null, ex.Message);
            }
        }
    }

    /// <summary>폴더의 시나리오를 읽고 SMD와 견준다. 콘솔이 띄우기 전에, 그리고 <c>--check</c>가 쓴다.</summary>
    public static class ScenarioSet
    {
        /// <summary>읽은 것을 <paramref name="scenarios"/>에 넣고 문제를 돌려준다(없으면 빈 목록).</summary>
        public static IReadOnlyList<string> Load(string folder, SmdFile smd, ICollection<Scenario> scenarios)
        {
            if (!Directory.Exists(folder)) return new[] { "폴더가 없다: " + folder };
            var problems = new List<string>();
            foreach (var file in ScenarioFile.LoadFolder(folder))
            {
                if (file.Scenario is null)
                {
                    problems.Add(file.Error!);
                    continue;
                }

                problems.AddRange(file.Scenario.Problems(smd).Select(p => Path.GetFileName(file.Path) + ": " + p));
                scenarios.Add(file.Scenario);
            }

            var twice = scenarios.GroupBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (twice != null) problems.Add("이름 '" + twice.Key + "'이 두 번 나온다(" + string.Join(", ", twice.Select(s => Path.GetFileName(s.Path))) + ").");
            return problems;
        }
    }
}
