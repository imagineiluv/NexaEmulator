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
    /// client:                               # 클라이언트처럼 MC 프레임으로 쓰고 기다리는 단계(선택, 차례로)
    ///   - write: EQ01_LOT_START_REQ.QTY = 25; EQ01_LOT_START_REQ.REQ = 1
    ///     delay: 1s                         # 이만큼 기다렸다가 쓴다
    ///   - wait: EQ01_LOT_START_REPLY.REPLY = 1
    ///     within: 3s
    ///   - write: EQ01_LOT_START_REQ.REQ = 0
    /// secs:                                 # 창 없이 띄운 SECS 연결(설정의 secs:)로 차례로 할 단계(선택)
    ///   - wait: connected                   # 상대가 붙을 때까지
    ///     within: 30s
    ///   - send: S6F11_LotStarted            # SMD의 이름으로 보낸다
    ///     reply: S6F12                      # 답이 이것이어야 한다(SxFy 또는 SMD의 이름)
    ///   - receive: S2F41_Start              # 상대가 이 메시지를 보낼 때까지(SxFy 또는 SMD의 이름)
    ///     within: 10s
    /// </code>
    /// expectations, client, secs 중 하나는 있어야 한다.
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

        /// <summary>
        /// 클라이언트처럼 차례로 할 단계: MC 3E 프레임으로 쓰기(<c>source: client</c> 트리거가 걸린다), 조건 기다리기, 쉬기.
        /// 한 단계가 실패하면 남은 단계는 하지 않는다. 결과에는 "클라이언트 단계" 하나로 나온다.
        /// </summary>
        public List<ClientStep> Client { get; set; } = new List<ClientStep>();

        /// <summary>
        /// 창 없이 띄운 SECS 연결(설정의 <c>secs:</c>)로 차례로 할 단계: 붙을 때까지 기다리기, 보내고 답 보기, 받을 때까지 기다리기, 쉬기.
        /// 한 단계가 실패하면 남은 단계는 하지 않는다. 결과에는 "SECS 단계" 하나로 나온다.
        /// </summary>
        public List<SecsStep> Secs { get; set; } = new List<SecsStep>();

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
            file.Client ??= new List<ClientStep>();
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

        /// <summary>장치·태그와 상관없는 것을 검사한다(글 모양, 시간, 이름). 장치에 맞는지는 <see cref="ExpectationRunner.Check"/>가 본다.</summary>
        public void Validate()
        {
            _ = TimeoutValue;
            if (Expectations.Count == 0 && Client.Count == 0 && Secs.Count == 0) throw new FormatException("expectations에 기대가 하나도 없다(client나 secs 단계만 적어도 된다).");
            if (Expectations.Any(e => e is null)) throw new FormatException("expectations에 빈 항목(- 만 있는 줄)이 있다.");
            if (Run.Any(r => r is null)) throw new FormatException("run에 빈 항목(- 만 있는 줄)이 있다.");
            if (Client.Any(c => c is null)) throw new FormatException("client에 빈 항목(- 만 있는 줄)이 있다.");
            if (Secs.Any(s => s is null)) throw new FormatException("secs에 빈 항목(- 만 있는 줄)이 있다.");
            for (var i = 0; i < Secs.Count; i++) Secs[i].Validate(i + 1);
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
        public string? Write { get; set; }

        /// <summary>참이 될 때까지 기다릴 조건(when·then과 같은 글). 값의 자리표시는 이 단계를 시작할 때의 값으로 바꾼다.</summary>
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

        /// <summary>secs 단계를 모두 해냈다(붙었고, 보낸 요청에 맞는 답이 왔고, 기다린 메시지를 받았다).</summary>
        Secs,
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
