using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NexaEmulator.Workflows;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;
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
    /// client:                               # 클라이언트처럼 MC 프레임으로 쓰고 기다리는 단계(선택, 차례로)
    ///   - write: EQ01_LOT_START_REQ.QTY = 25; EQ01_LOT_START_REQ.REQ = 1
    ///     delay: 1s                         # 이만큼 기다렸다가 쓴다
    ///   - wait: EQ01_LOT_START_REPLY.REPLY = 1
    ///     within: 3s
    ///   - write: EQ01_LOT_START_REQ.REQ = 0
    /// </code>
    /// expectations와 client 중 하나는 있어야 한다.
    /// </summary>
    public sealed class ExpectationFile
    {
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

        public static readonly TimeSpan DefaultWithin = TimeSpan.FromSeconds(3);

        private const int MaxOtherKeys = 8;

        private static readonly IDeserializer Deserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .WithTypeConverter(new ConditionText())
            .WithTypeConverter(new WriteText())
            .Build();

        /// <summary>시험 묶음 이름(JUnit testsuite). 비우면 파일 이름.</summary>
        public string? Name { get; set; }

        /// <summary>device를 적지 않은 기대·단계·run의 장치. 장치가 하나면 생략한다.</summary>
        public string? Device { get; set; }

        /// <summary>전체 제한 시간(예: 60s, 2m). 이 안에 끝나지 않은 기대는 실패한다.</summary>
        public string? Timeout { get; set; }

        /// <summary>장치를 띄운 뒤 실행할 워크플로우.</summary>
        public List<ExpectationRun> Run { get; set; } = new List<ExpectationRun>();

        public List<Expectation> Expectations { get; set; } = new List<Expectation>();

        /// <summary>
        /// 클라이언트처럼 차례로 할 단계: MC 3E 프레임으로 쓰기(<c>source: client</c> 트리거가 걸린다), 조건 기다리기, 쉬기.
        /// 한 단계가 실패하면 남은 단계는 하지 않는다. 결과에는 "클라이언트 단계" 하나로 나온다.
        /// </summary>
        public List<ClientStep> Client { get; set; } = new List<ClientStep>();

        /// <summary>읽은 파일 경로(없으면 null).</summary>
        [YamlIgnore]
        public string? Path { get; set; }

        [YamlIgnore]
        public string DisplayName => string.IsNullOrWhiteSpace(Name)
            ? (Path is null ? "기대 조건" : System.IO.Path.GetFileName(Path))
            : Name!.Trim();

        [YamlIgnore]
        public TimeSpan TimeoutValue => DurationText.Parse(Timeout, DefaultTimeout, "timeout");

        /// <summary>폴더 자리에 적는 "하위 폴더까지"(예: <c>**/*.expect.yaml</c>). 맨 끝 폴더로만 쓴다.</summary>
        public const string AnyDepth = "**";

        /// <summary>파일 이름에 * ?가 있거나 맨 끝 폴더가 <see cref="AnyDepth"/>인지(여러 기대 파일을 고르는 꼴인지).</summary>
        public static bool IsPattern(string path) =>
            !string.IsNullOrEmpty(path) && (System.IO.Path.GetFileName(path).IndexOfAny(new[] { '*', '?' }) >= 0 || IsDeep(path, out _));

        /// <summary>맨 끝 폴더가 <see cref="AnyDepth"/>인지. 그러면 <paramref name="baseFolder"/>는 그 앞까지(끝의 나눔표 포함, 없으면 빈 글).</summary>
        private static bool IsDeep(string path, out string baseFolder)
        {
            var name = System.IO.Path.GetFileName(path);
            var folder = path.Substring(0, path.Length - name.Length).TrimEnd('\\', '/');
            baseFolder = folder;
            if (!(folder == AnyDepth || folder.EndsWith("\\" + AnyDepth, StringComparison.Ordinal) || folder.EndsWith("/" + AnyDepth, StringComparison.Ordinal))) return false;
            baseFolder = folder.Substring(0, folder.Length - AnyDepth.Length);
            return true;
        }

        /// <summary>
        /// <see cref="System.IO.Path.GetFullPath(string)"/>와 같되 파일 이름의 * ?와 맨 끝 폴더 <see cref="AnyDepth"/>는 그대로 둔다
        /// (.NET Framework의 GetFullPath는 * ?를 받지 않는다). 그 밖의 폴더 이름의 * ?는 <see cref="ArgumentException"/>.
        /// </summary>
        public static string FullPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("기대 파일 경로가 비었다.", nameof(path));
            if (!IsPattern(path)) return System.IO.Path.GetFullPath(path);
            var name = System.IO.Path.GetFileName(path);
            var deep = IsDeep(path, out var folderPart);
            if (!deep) folderPart = path.Substring(0, path.Length - name.Length);
            if (folderPart.IndexOfAny(new[] { '*', '?' }) >= 0)
                throw new ArgumentException("* ?는 파일 이름에만 쓴다(폴더는 하나로 적고, 하위 폴더까지 보려면 맨 끝 폴더를 " + AnyDepth + "로 적는다): " + path);
            var folder = System.IO.Path.GetFullPath(folderPart.Length == 0 ? "." : folderPart);
            return deep ? System.IO.Path.Combine(folder, AnyDepth, name) : System.IO.Path.Combine(folder, name);
        }

        /// <summary>
        /// 기대 파일 경로를 파일 목록으로 푼다. 파일 이름에 * ?가 있으면 그 폴더 바로 안에서 맞는 파일을 이름 순으로(하위 폴더는 보지 않는다),
        /// 맨 끝 폴더가 <see cref="AnyDepth"/>면(<c>**/*.expect.yaml</c>) 그 앞 폴더와 하위 폴더 모두에서(그 폴더 것 먼저, 하위 폴더는 이름 순으로;
        /// .으로 시작하는 숨은 폴더와 다른 설정 파일이 있는 폴더는 빼고: <see cref="OtherSetup"/>), 없으면 그 파일 하나(없는 파일도 그대로 돌려준다: 읽을 때 오류가 난다).
        /// 그 밖의 폴더 이름의 * ?는 <see cref="ArgumentException"/>, 폴더가 없으면 <see cref="DirectoryNotFoundException"/>.
        /// </summary>
        public static IReadOnlyList<string> Resolve(string path)
        {
            var full = FullPath(path);
            if (!IsPattern(full)) return new[] { full };
            var name = System.IO.Path.GetFileName(full);
            var deep = IsDeep(full, out var baseFolder);
            var folder = deep ? System.IO.Path.GetFullPath(baseFolder) : System.IO.Path.GetDirectoryName(full)!;
            if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("폴더가 없다: " + folder);

            // Directory.GetFiles의 패턴은 확장자 세 글자일 때 더 긴 확장자까지 맞추므로 이름은 직접 맞춘다.
            var match = new Regex("^" + Regex.Escape(name).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return FilesIn(folder, deep).Where(file => match.IsMatch(System.IO.Path.GetFileName(file))).ToList();
        }

        /// <summary>폴더 바로 안의 파일(이름 순), <paramref name="deep"/>이면 이어서 하위 폴더의 것(폴더 이름 순, <see cref="OtherSetup"/>인 폴더는 빼고).</summary>
        private static IEnumerable<string> FilesIn(string folder, bool deep)
        {
            foreach (var file in Directory.EnumerateFiles(folder).OrderBy(f => System.IO.Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
                yield return file;
            if (!deep) yield break;
            foreach (var sub in Directory.EnumerateDirectories(folder).OrderBy(d => System.IO.Path.GetFileName(d), StringComparer.OrdinalIgnoreCase))
            {
                if (OtherSetup(sub)) continue;
                foreach (var file in FilesIn(sub, true)) yield return file;
            }
        }

        /// <summary>
        /// 하위 폴더까지 찾을 때 들어가지 않는 폴더: .으로 시작하는 숨은 폴더(.git, .nexacoder), 그리고 기대 파일이 아닌 .yaml·.yml이 있는 폴더.
        /// 그런 폴더는 다른 설비의 설정 폴더로 본다(샘플의 scenario처럼): 그 기대 파일은 그 설정의 장치를 쓴다.
        /// </summary>
        private static bool OtherSetup(string folder)
        {
            if (System.IO.Path.GetFileName(folder).StartsWith(".", StringComparison.Ordinal)) return true;
            return Directory.EnumerateFiles(folder).Select(f => System.IO.Path.GetFileName(f)).Any(name =>
                (name.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)) &&
                !name.EndsWith(".expect.yaml", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".expect.yml", StringComparison.OrdinalIgnoreCase));
        }

        public static ExpectationFile Load(string path)
        {
            var full = System.IO.Path.GetFullPath(path);
            var file = Parse(File.ReadAllText(full), System.IO.Path.GetFileName(full));
            file.Path = full;
            return file;
        }

        /// <summary>모양이 틀린 파일을 알릴 때 붙이는 말: 기대 하나의 예와 쓸 수 있는 키. 오류 글만 보고도 다음에 맞게 고치게 한다.</summary>
        internal static readonly string Shape =
            "기대는 이렇게 적는다: expectations: [{ device: 장치, when: 블록.항목 = 1, then: 블록.항목 = 0, within: 3s }]. 쓸 수 있는 키: 맨 위 " + Keys(typeof(ExpectationFile)) +
            " / 기대 " + Keys(typeof(Expectation)) + " / client 단계 " + Keys(typeof(ClientStep)) + ".";

        private static string Keys(Type type) => string.Join(", ", KeyNames(type));

        private static IEnumerable<string> KeyNames(Type type) =>
            type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanWrite && p.GetSetMethod() != null && !p.IsDefined(typeof(YamlIgnoreAttribute), true))
                .Select(p => CamelCaseNamingConvention.Instance.Apply(p.Name));

        /// <summary>
        /// 오류가 난 키 말고도 모르는 키가 더 있으면 줄과 함께 모두 적는다. 읽기는 처음 하나에서 멈춰서, 형식을 지어낸 파일은 키 하나를 고칠 때마다
        /// 다음 키의 오류를 다시 받았다.
        /// </summary>
        private static string OtherUnknownKeys(string yaml, YamlException first)
        {
            if (!first.Message.Contains("not found on type")) return string.Empty;
            var unknown = new List<YamlScalarNode>();
            try
            {
                var stream = new YamlStream();
                stream.Load(new StringReader(yaml));
                if (stream.Documents.Count == 0 || !(stream.Documents[0].RootNode is YamlMappingNode root)) return string.Empty;
                Collect(root, typeof(ExpectationFile));
                foreach (var pair in root.Children)
                {
                    var item = (pair.Key as YamlScalarNode)?.Value switch
                    {
                        "expectations" => typeof(Expectation),
                        "client" => typeof(ClientStep),
                        "run" => typeof(ExpectationRun),
                        _ => null,
                    };
                    if (item != null && pair.Value is YamlSequenceNode items)
                        foreach (var entry in items.Children.OfType<YamlMappingNode>()) Collect(entry, item);
                }
            }
            catch (YamlException)
            {
                return string.Empty; // 뒤쪽에 문법 오류가 있다. 첫 오류만 알린다.
            }

            var others = unknown.Where(k => k.Start.Line != first.Start.Line || k.Start.Column != first.Start.Column)
                .OrderBy(k => k.Start.Line).Select(k => k.Start.Line + "행 " + k.Value).ToList();
            if (others.Count == 0) return string.Empty;
            return " 모르는 키가 더 있다: " + string.Join(", ", others.Take(MaxOtherKeys)) + (others.Count > MaxOtherKeys ? " 외 " + (others.Count - MaxOtherKeys) + "개" : string.Empty) + ".";

            void Collect(YamlMappingNode node, Type type)
            {
                var known = new HashSet<string>(KeyNames(type), StringComparer.Ordinal);
                unknown.AddRange(node.Children.Keys.OfType<YamlScalarNode>().Where(k => !known.Contains(k.Value ?? string.Empty)));
            }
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
                throw new InvalidDataException(source + " " + ex.Start.Line + "행 " + ex.Start.Column + "열: " + Configuration.EmulatorSettings.Describe(ex, yaml) + OtherUnknownKeys(yaml, ex) + " " + Shape, ex);
            }

            file ??= new ExpectationFile();
            file.Run ??= new List<ExpectationRun>();
            file.Expectations ??= new List<Expectation>();
            file.Client ??= new List<ClientStep>();
            try
            {
                file.Validate();
            }
            catch (FormatException ex)
            {
                throw new InvalidDataException(source + ": " + ex.Message, ex);
            }

            if (!string.IsNullOrWhiteSpace(file.Device))
            {
                foreach (var run in file.Run.Where(r => string.IsNullOrWhiteSpace(r.Device))) run.Device = file.Device;
                foreach (var spec in file.Expectations.Where(e => string.IsNullOrWhiteSpace(e.Device))) spec.Device = file.Device;
                foreach (var step in file.Client.Where(c => string.IsNullOrWhiteSpace(c.Device))) step.Device = file.Device;
            }

            return file;
        }

        /// <summary>장치·태그와 상관없는 것을 검사한다(글 모양, 시간, 이름). 장치에 맞는지는 <see cref="ExpectationRunner.Check"/>가 본다.</summary>
        public void Validate()
        {
            _ = TimeoutValue;
            if (Expectations.Count == 0 && Client.Count == 0) throw new FormatException("expectations에 기대가 하나도 없다(client 단계만 적어도 된다).");
            if (Expectations.Any(e => e is null)) throw new FormatException("expectations에 빈 항목(- 만 있는 줄)이 있다.");
            if (Run.Any(r => r is null)) throw new FormatException("run에 빈 항목(- 만 있는 줄)이 있다.");
            if (Client.Any(c => c is null)) throw new FormatException("client에 빈 항목(- 만 있는 줄)이 있다.");
            for (var i = 0; i < Expectations.Count; i++) Expectations[i].Validate(i + 1);
            for (var i = 0; i < Client.Count; i++) Client[i].Validate(i + 1);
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

    /// <summary>클라이언트 단계 하나: <see cref="Write"/>, <see cref="Wait"/>, 또는 <see cref="Delay"/>만(쉬기).</summary>
    public sealed class ClientStep
    {
        /// <summary>장치 이름. 장치가 하나면 생략한다.</summary>
        public string? Device { get; set; }

        /// <summary>
        /// 클라이언트로 쓸 값. "태그.항목 = 값"을 ;나 줄바꿈으로 나눠 여럿 적는다(워크플로우 쓰기 목록과 같다). 블록마다 일괄 쓰기 하나를 보낸다.
        /// 값의 자리표시 {태그.항목}은 쓸 때의 값으로 바꾼다.
        /// </summary>
        [YamlConverter(typeof(WriteText))]
        public string? Write { get; set; }

        /// <summary>참이 될 때까지 기다릴 조건(when·then과 같은 글). 값의 자리표시는 이 단계를 시작할 때의 값으로 바꾼다.</summary>
        [YamlConverter(typeof(ConditionText))]
        public string? Wait { get; set; }

        /// <summary>wait 조건이 여럿일 때 all(모두, 기본) 또는 any(하나라도).</summary>
        public string? Match { get; set; }

        /// <summary>wait를 기다리는 시간(예: 3s). 기본 3초. 지나면 실패하고 남은 단계는 하지 않는다.</summary>
        public string? Within { get; set; }

        /// <summary>이 단계를 하기 전에 기다리는 시간(예: 500ms, 1s). write·wait 없이 적으면 쉬기만 한다.</summary>
        public string? Delay { get; set; }

        [YamlIgnore]
        public TimeSpan WithinValue => DurationText.Parse(Within, ExpectationFile.DefaultWithin, "within");

        [YamlIgnore]
        public TimeSpan DelayValue => DurationText.Parse(Delay, TimeSpan.Zero, "delay");

        [YamlIgnore]
        public string DisplayName => !string.IsNullOrWhiteSpace(Write) ? "write " + OneLine(Write!)
            : !string.IsNullOrWhiteSpace(Wait) ? "wait " + OneLine(Wait!)
            : "delay " + DurationText.Format(DelayValue);

        internal void Validate(int number)
        {
            var where = number + "번째 client 단계";
            var hasWrite = !string.IsNullOrWhiteSpace(Write);
            var hasWait = !string.IsNullOrWhiteSpace(Wait);
            if (hasWrite && hasWait) throw new FormatException(where + ": write와 wait는 한 단계에 하나만 적는다(단계를 둘로 나눈다).");
            if (!hasWrite && !hasWait && string.IsNullOrWhiteSpace(Delay))
                throw new FormatException(where + ": write(쓸 값), wait(기다릴 조건), delay(쉬기) 중 하나를 적는다.");
            if (!hasWait && (!string.IsNullOrWhiteSpace(Within) || !string.IsNullOrWhiteSpace(Match)))
                throw new FormatException(where + ": within·match는 wait와 함께 쓴다.");
            try
            {
                _ = WithinValue;
                _ = DelayValue;
                ConditionList.NormalizeMatch(Match);
                ConditionList.Parse(Wait);
                WriteList.Parse(Write, null);
            }
            catch (FormatException ex)
            {
                throw new FormatException(where + ": " + ex.Message, ex);
            }
        }

        private static string OneLine(string text) =>
            string.Join("; ", text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).Where(l => l.Length > 0));
    }

    public enum ExpectationKind
    {
        /// <summary>when이 참이 될 때마다 within 안에 then이 참이 된다.</summary>
        Response,

        /// <summary>시작한 뒤 within 안에 then이 참이 된다(when 없음).</summary>
        Eventually,

        /// <summary>끝날 때까지 never가 한 번도 참이 되지 않는다.</summary>
        Never,

        /// <summary>client 단계를 모두 해냈다(쓰기가 받아지고 wait가 제때 참이 됐다).</summary>
        Client,
    }

    /// <summary>기대 하나.</summary>
    public sealed class Expectation
    {
        public string? Name { get; set; }

        /// <summary>장치 이름. 장치가 하나면 생략한다.</summary>
        public string? Device { get; set; }

        /// <summary>이 조건이 거짓에서 참이 될 때마다 <see cref="Then"/>을 기다린다. "태그.항목 = 값"을 ;로 나눠 여럿 적는다.</summary>
        [YamlConverter(typeof(ConditionText))]
        public string? When { get; set; }

        /// <summary>참이 돼야 할 조건. 값의 자리표시 {태그.항목}은 when이 참이 된 순간의 값으로 바꾼다.</summary>
        [YamlConverter(typeof(ConditionText))]
        public string? Then { get; set; }

        /// <summary>then을 기다리는 시간(예: 3s, 500ms). 기본 3초.</summary>
        public string? Within { get; set; }

        /// <summary>끝날 때까지 한 번도 참이 되면 안 되는 조건.</summary>
        [YamlConverter(typeof(ConditionText))]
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

    /// <summary>
    /// "태그.항목 = 값"을 ;로 나눠 적는 글을 나눠 적은 모양으로도 받는다: <c>when: { REQ: 1 }</c>, <c>블록: { 항목: 값 }</c>, <c>- 태그.항목 = 값</c> 목록.
    /// 모두 ;로 이은 글 하나로 바꾸므로 그 뒤(검사, 이름 풀기)는 같다. 작은 모델은 YAML답게 나눠 적는다(8K 모델이 실제로 그랬다).
    /// 글 하나로 적은 것은 건드리지 않는다.
    /// </summary>
    internal abstract class ListText : IYamlTypeConverter
    {
        /// <summary>값 앞의 비교(<c>COUNT: "&gt;= 5"</c>)를 조건으로 읽을지. 쓸 값에는 비교가 없다.</summary>
        protected abstract bool Compares { get; }

        /// <summary>형식으로는 고르지 않는다. <see cref="YamlConverterAttribute"/>를 붙인 속성에만 쓴다.</summary>
        public bool Accepts(Type type) => false;

        public object? ReadYaml(IParser parser, Type type, ObjectDeserializer rootDeserializer)
        {
            if (!parser.Accept<MappingStart>(out _) && !parser.Accept<SequenceStart>(out _)) return rootDeserializer(typeof(string));
            var parts = new List<string>();
            Read(parser, rootDeserializer, null, parts);
            return string.Join("; ", parts);
        }

        public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer serializer) => throw new NotSupportedException();

        private void Read(IParser parser, ObjectDeserializer read, string? block, List<string> parts)
        {
            if (parser.TryConsume<SequenceStart>(out _))
            {
                while (!parser.TryConsume<SequenceEnd>(out _))
                {
                    if (parser.Accept<MappingStart>(out _) || parser.Accept<SequenceStart>(out _)) Read(parser, read, block, parts);
                    else if (read(typeof(string)) is string text && text.Trim().Length > 0) parts.Add(text.Trim());
                }

                return;
            }

            parser.Consume<MappingStart>();
            while (!parser.TryConsume<MappingEnd>(out _))
            {
                var key = parser.Consume<Scalar>();
                var name = block is null ? key.Value.Trim() : block + "." + key.Value.Trim();
                if (parser.Accept<MappingStart>(out _))
                {
                    Read(parser, read, name, parts);
                    continue;
                }

                // 8K 모델은 then을 "그러면 할 일"로 읽고 action: plc.write, writes: ...를 적었다.
                if (Compares && block is null && (name == "action" || name == "writes"))
                    throw Wrong(key, "조건에 할 일(" + name + ")을 적었다. when·then은 시키는 말이 아니라 참이 되어야 할 값이다. 'writes: 블록.항목 = 1'이 아니라 'then: 블록.항목 = 1'로 적는다" +
                                     "(쓰는 일은 워크플로우가 하고, 기대 파일은 그 결과를 본다).");
                if (parser.Accept<SequenceStart>(out _)) throw Wrong(key, "'" + name + "'에 값이 목록으로 적혀 있다. '" + name + " = 값'처럼 값 하나를 적는다.");
                var value = read(typeof(string)) as string;
                if (value is null)
                {
                    // { REQ = 1 }처럼 글을 통째로 키 자리에 적었으면 그 글이다.
                    if (key.Value.IndexOfAny(new[] { '=', '<', '>' }) < 0) throw Wrong(key, "'" + name + "'에 값이 없다. '" + name + " = 값'처럼 적는다.");
                    parts.Add(name);
                    continue;
                }

                if (value.IndexOfAny(new[] { ';', '\r', '\n' }) >= 0) throw Wrong(key, "'" + name + "'의 값에 ;나 줄바꿈이 있다. 값 하나만 적는다.");
                parts.Add(Compares && Comparison.IsMatch(value) ? name + " " + value.Trim() : name + " = " + value);
            }
        }

        private static readonly Regex Comparison = new Regex(@"^\s*(?:==|!=|<>|>=|<=|=|>|<|≠|≥|≤)", RegexOptions.CultureInvariant);

        private static YamlException Wrong(ParsingEvent at, string message) => new YamlException(at.Start, at.End, message, new InvalidDataException(message));
    }

    /// <summary>조건(when, then, never, wait).</summary>
    internal sealed class ConditionText : ListText
    {
        protected override bool Compares => true;
    }

    /// <summary>쓸 값(write).</summary>
    internal sealed class WriteText : ListText
    {
        protected override bool Compares => false;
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
