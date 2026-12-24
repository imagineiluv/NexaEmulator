using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace NexaEmulator.Configuration
{
    /// <summary>
    /// 에뮬레이터 설정(emulator.yaml). 클라이언트의 장비 정보 파일을 읽지 않고, 사람이 장치 목록을 적는다.
    /// 상대 경로는 이 파일이 있는 폴더 기준이다. 키는 camelCase이고, 모르는 키는 오류로 낸다(오타를 잡는다).
    /// </summary>
    /// <remarks>
    /// <code>
    /// devices:
    ///   - name: EQ01_PLC
    ///     listenAddress: 0.0.0.0
    ///     port: 5000
    ///     mapFile: EQ01_PLC_MAP.xml
    ///     ioConfigFile: C:\Client\IOConfig.json
    ///     ioDriverName: EQ01_PLC
    ///     workflowFolder: workflows/EQ01_PLC
    ///     writeInitValues: true   # 띄울 때 IOConfig의 initValue를 쓴다
    ///     snapshotFile: states/alarm.memory.json   # 띄울 때 불러올 메모리 상태(선택)
    /// logs:                 # 생략하면 %LOCALAPPDATA%\NexaEmulator\logs에 14일치
    ///   folder: logs
    ///   keepDays: 14
    ///   intervalRuns: false   # 간격 트리거 워크플로우는 실패만
    ///   reads: false          # 클라이언트 읽기는 남기지 않는다
    /// </code>
    /// 경로는 따옴표 없이 적거나 작은따옴표로 감싼다. 큰따옴표 안에서는 \가 이스케이프 문자다.
    /// </remarks>
    public sealed class EmulatorSettings
    {
        /// <summary>새로 만들 때 쓰는 파일 이름.</summary>
        public const string DefaultFileName = "emulator.yaml";

        /// <summary>설정 파일 확장자. 열기 창은 이것만 보인다(IOConfig.json·워크플로우 파일과 섞이지 않게).</summary>
        public static IReadOnlyList<string> Extensions { get; } = new[] { ".yaml", ".yml" };

        /// <summary>열기·저장 창의 거르개.</summary>
        public const string DialogFilter = "에뮬레이터 설정 (*.yaml;*.yml)|*.yaml;*.yml";

        private static readonly IDeserializer Deserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();

        private static readonly ISerializer Serializer = new SerializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
            .WithIndentedSequences()
            .Build();

        public List<DeviceSettings> Devices { get; set; } = new List<DeviceSettings>();

        /// <summary>진행·통신 기록 파일. 생략하면 기본값(<see cref="LogSettings"/>).</summary>
        public LogSettings? Logs { get; set; }

        /// <summary>127.0.0.1 원격 제어(HTTP, JSON). 생략하면 켜지 않는다.</summary>
        public RemoteSettings? Remote { get; set; }

        /// <summary>이 설정을 읽은 파일의 폴더. 상대 경로를 풀 때 쓴다.</summary>
        [YamlIgnore]
        public string BaseDirectory { get; set; } = Environment.CurrentDirectory;

        /// <summary>확장자가 설정 파일(.yaml, .yml)인지.</summary>
        public static bool IsSettingsFile(string? path) =>
            path != null && Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

        public static EmulatorSettings Load(string path)
        {
            var full = Path.GetFullPath(path);
            var settings = Parse(File.ReadAllText(full), Path.GetFileName(full));
            settings.BaseDirectory = Path.GetDirectoryName(full) ?? Environment.CurrentDirectory;
            return settings;
        }

        /// <summary>YAML 글을 읽고 검사한다. 틀리면 몇 행 몇 열인지 적은 <see cref="InvalidDataException"/>을 낸다.</summary>
        public static EmulatorSettings Parse(string yaml, string source = "설정")
        {
            EmulatorSettings? settings;
            try
            {
                settings = Deserializer.Deserialize<EmulatorSettings?>(yaml);
            }
            catch (YamlException ex)
            {
                throw new InvalidDataException(source + " " + ex.Start.Line + "행 " + ex.Start.Column + "열: " + Describe(ex, yaml), ex);
            }

            settings ??= new EmulatorSettings();
            settings.Devices ??= new List<DeviceSettings>();
            settings.Validate();
            return settings;
        }

        /// <summary>장치마다 검사하고, 이름이 겹치지 않는지 본다.</summary>
        public void Validate()
        {
            if (Devices.Any(d => d is null)) throw new InvalidDataException("devices에 빈 항목(- 만 있는 줄)이 있다.");
            foreach (var device in Devices) device.Validate();
            Logs?.Validate();
            Remote?.Validate();
            var twice = Devices.GroupBy(d => d.Name.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (twice != null) throw new InvalidDataException("장치 이름 '" + twice.Key + "'이 두 번 나온다.");
        }

        /// <summary>YAML 글. 맨 위에 짧은 안내 주석을 붙인다.</summary>
        public string ToYaml()
        {
            var text = new StringBuilder();
            text.Append("# NexaEmulator 설정. 상대 경로는 이 파일이 있는 폴더 기준이다.\n");
            text.Append("# listenAddress가 0.0.0.0이면 다른 PC(클라이언트)에서도 붙는다. 이 PC 안에서만 쓰면 127.0.0.1.\n");
            text.Append(Serializer.Serialize(this));
            return text.ToString();
        }

        /// <summary>검사한 뒤 UTF-8(BOM 없음)로 쓴다. 임시 파일에 다 쓴 뒤 바꿔치기한다.</summary>
        public void Save(string path)
        {
            Validate();
            AtomicFile.WriteAllText(path, ToYaml(), new UTF8Encoding(false));
        }

        /// <summary>기록 파일을 쓸 폴더. logs.folder가 없으면 %LOCALAPPDATA%\NexaEmulator\logs.</summary>
        public string LogFolder() => Resolve(Logs?.Folder) ?? LogSettings.DefaultFolder;

        /// <summary>설정 파일 폴더 기준으로 경로를 푼다. 비어 있으면 null.</summary>
        public string? Resolve(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var expanded = Environment.ExpandEnvironmentVariables(path!.Trim());
            return Path.GetFullPath(Path.IsPathRooted(expanded) ? expanded : Path.Combine(BaseDirectory, expanded));
        }

        /// <summary>YAML 읽기 오류를 한국어로(모르는 키, 값 모양, 이스케이프). 기대 파일도 쓴다.</summary>
        internal static string Describe(YamlException ex, string yaml)
        {
            var unknown = Regex.Match(ex.Message, "Property '([^']+)' not found on type");
            if (unknown.Success) return "모르는 키 '" + unknown.Groups[1].Value + "'다(키는 대소문자까지 맞아야 한다).";
            Exception inner = ex;
            while (inner.InnerException != null) inner = inner.InnerException;
            if (inner is InvalidDataException) return inner.Message;
            if (inner is MissingMethodException) return "값 한 줄을 적을 자리에 하위 항목(키: 값)이 있다.";
            var expected = Regex.Match(inner.Message, "Expected '(\\w+)', got '(\\w+)'");
            if (expected.Success && ShapeName(expected.Groups[1].Value) is { } wanted && ShapeName(expected.Groups[2].Value) is { } given)
                return wanted + "을 적을 자리에 " + given + "이 있다.";
            if (inner is FormatException || inner is OverflowException)
                return "값 '" + TextAt(yaml, ex.Start, ex.End) + "'를 읽지 못했다(port는 숫자, enabled는 true/false).";
            if (inner.Message.Contains("unknown escape character"))
                return "큰따옴표 안의 \\를 이스케이프 문자로 읽었다. 경로는 따옴표 없이 적거나 작은따옴표로 감싼다.";
            return "YAML 문법 오류 — " + inner.Message;
        }

        private static string? ShapeName(string parsingEvent) => parsingEvent switch
        {
            "Scalar" => "값",
            "MappingStart" => "하위 항목(키: 값)",
            "SequenceStart" => "목록(- 로 시작하는 줄들)",
            _ => null,
        };

        private static string TextAt(string yaml, Mark start, Mark end)
        {
            var lines = yaml.Replace("\r\n", "\n").Split('\n');
            if (start.Line < 1 || start.Line > lines.Length) return string.Empty;
            var line = lines[(int)start.Line - 1];
            var from = (int)Math.Min(Math.Max(start.Column - 1, 0), line.Length);
            var to = end.Line == start.Line ? (int)Math.Min(Math.Max(end.Column - 1, from), line.Length) : line.Length;
            return line.Substring(from, to - from).Trim();
        }
    }

    /// <summary>
    /// 진행·통신 기록 파일(날짜마다 comm-yyyyMMdd.log, run-yyyyMMdd.log). 화면의 일시정지·거르기와 관계없이 모두 남는다.
    /// </summary>
    public sealed class LogSettings
    {
        public const int DefaultKeepDays = 14;

        public const int MaxKeepDays = 3650;

        public static string DefaultFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexaEmulator", "logs");

        /// <summary>false면 기록 파일을 쓰지 않는다.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>기록 파일 폴더(설정 파일 폴더 기준). 비우면 <see cref="DefaultFolder"/>.</summary>
        public string? Folder { get; set; }

        /// <summary>이보다 오래된 날짜의 기록 파일은 시작할 때와 날짜가 바뀔 때 지운다. 0이면 지우지 않는다.</summary>
        public int KeepDays { get; set; } = DefaultKeepDays;

        /// <summary>간격 트리거 워크플로우의 진행도 모두 남긴다. 기본은 실패·취소와 알림만(1초에 몇 줄씩 쌓이지 않게).</summary>
        public bool IntervalRuns { get; set; }

        /// <summary>
        /// 클라이언트 읽기 요청도 통신 기록 파일에 남긴다(요청 블록마다 한 줄, 돌려준 값 포함).
        /// 클라이언트는 주기적으로 읽어서 1초에 여러 줄씩 쌓이므로 기본은 남기지 않는다.
        /// </summary>
        public bool Reads { get; set; }

        public void Validate()
        {
            if (KeepDays < 0 || KeepDays > MaxKeepDays)
                throw new InvalidDataException("logs.keepDays " + KeepDays + "는 0~" + MaxKeepDays + " 안이어야 한다(0이면 지우지 않는다).");
        }

        public LogSettings Clone() => (LogSettings)MemberwiseClone();
    }

    /// <summary>
    /// 원격 제어: 이 PC(127.0.0.1)에서만 받는 HTTP 서버. 스크립트·시험 도구가 태그를 읽고 쓰고, 워크플로우·통신 이상·스냅숏을 다룬다.
    /// </summary>
    public sealed class RemoteSettings
    {
        public const int DefaultPort = 8790;

        public const int MinTokenLength = 16;

        /// <summary>false면 켜지 않는다(remote 칸을 지우지 않고 끌 때).</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>받을 포트(127.0.0.1). 0이면 빈 포트를 고른다.</summary>
        public int Port { get; set; } = DefaultPort;

        /// <summary>
        /// 정하면 모든 요청에 이 토큰이 있어야 한다. 없으면 인증 없이 이 PC의 모든 프로그램을 받는다.
        /// 여러 사람이 쓰는 PC나 서비스로 띄울 때 정한다. 예외·기록에 값을 넣지 않는다.
        /// </summary>
        public string? Token { get; set; }

        public void Validate()
        {
            if (Token != null && (Token.Length < MinTokenLength || Token.Any(c => c <= ' ' || c > '~')))
                throw new InvalidDataException("remote.token은 빈칸 없는 영문·숫자·기호 " + MinTokenLength + "자 이상이어야 한다. 쓰지 않으려면 줄을 지운다.");
            if (Port < 0 || Port > 65535) throw new InvalidDataException("remote.port " + KoreanText.Topic(Port) + " 0~65535 안이어야 한다(0이면 빈 포트).");
        }

        public RemoteSettings Clone() => (RemoteSettings)MemberwiseClone();
    }

    /// <summary>에뮬레이터가 흉내 내는 설비 PLC 하나. 클라이언트 PLC 드라이버 설정의 IP·포트로 이 장치가 받는다.</summary>
    public sealed class DeviceSettings
    {
        /// <summary>화면과 로그에 쓰는 이름.</summary>
        public string Name { get; set; } = "PLC";

        /// <summary>받을 주소. 0.0.0.0이면 모든 네트워크 카드, 127.0.0.1이면 이 PC 안에서만.</summary>
        public string ListenAddress { get; set; } = "0.0.0.0";

        /// <summary>받을 포트(클라이언트 PLC 드라이버 설정의 포트와 같게).</summary>
        public int Port { get; set; } = 5000;

        /// <summary>PLC 드라이버 설정(MAP) XML. 블록과 항목 정의.</summary>
        public string MapFile { get; set; } = string.Empty;

        /// <summary>클라이언트 IOConfig.json(선택). 있으면 워크플로우에서 IOName으로 블록을 가리킬 수 있다.</summary>
        public string? IoConfigFile { get; set; }

        /// <summary>IOConfig.json에서 이 장치의 태그를 고를 드라이버 이름(indriver/outdriver의 name). 비우면 모두.</summary>
        public string? IoDriverName { get; set; }

        /// <summary>이 장치의 워크플로우(*.workflow) 폴더.</summary>
        public string WorkflowFolder { get; set; } = "workflows";

        /// <summary>false면 시작하지 않는다.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// 장치를 띄울 때 IOConfig의 initValue를 장치 메모리에 쓴다(클라이언트가 붙기 전, startup 워크플로우보다 먼저).
        /// 틀린 값은 건너뛰고 태그 탭에 알린다.
        /// </summary>
        public bool WriteInitValues { get; set; }

        /// <summary>
        /// 띄울 때 불러올 메모리 상태 파일(*.memory.json, 선택). IOConfig 초기값 다음에, 클라이언트를 받기 전에 쓴다.
        /// 파일이 없거나 맞지 않는 블록은 건너뛰고 태그 탭에 알린다.
        /// </summary>
        public string? SnapshotFile { get; set; }

        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(Name)) throw new InvalidDataException("장치 이름(name)이 비어 있다.");
            if (Port < 0 || Port > 65535) throw new InvalidDataException("장치 " + Name + "의 포트 " + KoreanText.Subject(Port) + " 0~65535 밖이다.");
            if (string.IsNullOrWhiteSpace(ListenAddress) || !System.Net.IPAddress.TryParse(ListenAddress.Trim(), out _))
                throw new InvalidDataException("장치 " + Name + "의 listenAddress '" + ListenAddress + "'는 IP 주소가 아니다(예: 0.0.0.0, 127.0.0.1).");
            if (string.IsNullOrWhiteSpace(MapFile)) throw new InvalidDataException("장치 " + Name + "의 mapFile이 비어 있다.");
            if (string.IsNullOrWhiteSpace(WorkflowFolder)) WorkflowFolder = "workflows";
        }

        /// <summary>값을 그대로 옮긴 새 객체(설정 화면에서 고치다가 취소할 수 있게).</summary>
        public DeviceSettings Clone() => (DeviceSettings)MemberwiseClone();
    }
}
