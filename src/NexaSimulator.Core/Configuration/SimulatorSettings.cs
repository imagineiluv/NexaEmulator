using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NexaGEM.Abstractions;
using NexaOps.Common;
using NexaSimulator.Secs;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace NexaSimulator.Configuration
{
    /// <summary>
    /// SECS 시뮬레이터 설정(simulator.yaml). 창 없이(NexaSimulator.Console.exe) 띄울 SECS 연결을 적는다.
    /// 상대 경로는 이 파일이 있는 폴더 기준이다. 키는 camelCase이고, 모르는 키는 오류로 낸다(오타를 잡는다).
    /// </summary>
    /// <remarks>
    /// <code>
    /// secs:
    ///   - name: EQ01              # 콘솔 줄과 기록 파일 이름에 쓴다
    ///     role: equipment         # equipment(장비) 또는 host(호스트)
    ///     mode: passive           # passive(포트를 열고 기다린다) 또는 active(접속한다)
    ///     address: 127.0.0.1
    ///     port: 5000
    ///     deviceId: 0
    ///     smdFile: equipment.smd  # 메시지 정의(받은 요청에 이 정의로 답한다)
    ///     autoReply: all          # all, marked, off
    ///     scenarioFolder: scenarios   # 이 연결에서 돌릴 시나리오(*.scenario.yaml)가 있는 폴더
    /// logs:                       # 생략하면 %LOCALAPPDATA%\NexaSimulator\logs에 14일치
    ///   folder: logs
    ///   keepDays: 14
    /// remote:                     # 이 PC(127.0.0.1)에서만 받는 원격 제어. 생략하면 켜지 않는다
    ///   port: 8791
    /// </code>
    /// 경로는 따옴표 없이 적거나 작은따옴표로 감싼다. 큰따옴표 안에서는 \가 이스케이프 문자다.
    /// </remarks>
    public sealed class SimulatorSettings
    {
        /// <summary>새로 만들 때 쓰는 파일 이름.</summary>
        public const string DefaultFileName = "simulator.yaml";

        private static readonly IDeserializer Deserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();

        /// <summary>띄울 SECS 연결(HSMS).</summary>
        public List<SecsLinkSettings> Secs { get; set; } = new List<SecsLinkSettings>();

        /// <summary>주고받은 메시지의 기록 파일. 생략하면 기본값(<see cref="LogSettings"/>).</summary>
        public LogSettings? Logs { get; set; }

        /// <summary>127.0.0.1 원격 제어(HTTP, JSON). 생략하면 켜지 않는다.</summary>
        public RemoteSettings? Remote { get; set; }

        /// <summary>이 설정을 읽은 파일의 폴더. 상대 경로를 풀 때 쓴다.</summary>
        [YamlIgnore]
        public string BaseDirectory { get; set; } = Environment.CurrentDirectory;

        public static SimulatorSettings Load(string path)
        {
            var full = Path.GetFullPath(path);
            var settings = Parse(File.ReadAllText(full), Path.GetFileName(full));
            settings.BaseDirectory = Path.GetDirectoryName(full) ?? Environment.CurrentDirectory;
            return settings;
        }

        /// <summary>YAML 글을 읽고 검사한다. 틀리면 몇 행 몇 열인지 적은 <see cref="InvalidDataException"/>을 낸다.</summary>
        public static SimulatorSettings Parse(string yaml, string source = "설정")
        {
            SimulatorSettings? settings;
            try
            {
                settings = Deserializer.Deserialize<SimulatorSettings?>(yaml);
            }
            catch (YamlException ex)
            {
                throw new InvalidDataException(source + " " + ex.Start.Line + "행 " + ex.Start.Column + "열: " + YamlProblem.Describe(ex, yaml), ex);
            }

            settings ??= new SimulatorSettings();
            settings.Secs ??= new List<SecsLinkSettings>();
            settings.Validate();
            return settings;
        }

        /// <summary>연결마다 검사하고, 이름이 겹치지 않는지 본다.</summary>
        public void Validate()
        {
            if (Secs.Any(s => s is null)) throw new InvalidDataException("secs에 빈 항목(- 만 있는 줄)이 있다.");
            foreach (var link in Secs) link.Validate();
            Logs?.Validate();
            Remote?.Validate();
            var twice = Secs.GroupBy(s => s.Name.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (twice != null) throw new InvalidDataException("SECS 연결 이름 '" + twice.Key + "'이 두 번 나온다.");
        }

        /// <summary>기록 파일을 쓸 폴더. logs.folder가 없으면 %LOCALAPPDATA%\NexaSimulator\logs.</summary>
        public string LogFolder() => Resolve(Logs?.Folder) ?? LogSettings.DefaultFolder;

        /// <summary>설정 파일 폴더 기준으로 경로를 푼다. 비어 있으면 null.</summary>
        public string? Resolve(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var expanded = Environment.ExpandEnvironmentVariables(path!.Trim());
            return Path.GetFullPath(Path.IsPathRooted(expanded) ? expanded : Path.Combine(BaseDirectory, expanded));
        }
    }

    /// <summary>주고받은 메시지의 기록 파일(연결마다 secs-이름-yyyyMMdd.log).</summary>
    public sealed class LogSettings
    {
        public const int DefaultKeepDays = 14;

        public const int MaxKeepDays = 3650;

        public static string DefaultFolder => Path.Combine(SimulatorProduct.DataFolder, "logs");

        /// <summary>false면 기록 파일을 쓰지 않는다.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>기록 파일 폴더(설정 파일 폴더 기준). 비우면 <see cref="DefaultFolder"/>.</summary>
        public string? Folder { get; set; }

        /// <summary>이보다 오래된 날짜의 기록 파일은 시작할 때와 날짜가 바뀔 때 지운다. 0이면 지우지 않는다.</summary>
        public int KeepDays { get; set; } = DefaultKeepDays;

        public void Validate()
        {
            if (KeepDays < 0 || KeepDays > MaxKeepDays)
                throw new InvalidDataException("logs.keepDays " + KeepDays + "는 0~" + MaxKeepDays + " 안이어야 한다(0이면 지우지 않는다).");
        }
    }

    /// <summary>
    /// 원격 제어: 이 PC(127.0.0.1)에서만 받는 HTTP 서버. 스크립트·시험 도구가 연결 상태와 오간 메시지를 보고, SMD의 메시지를 보낸다.
    /// </summary>
    public sealed class RemoteSettings
    {
        /// <summary>PLC 에뮬레이터의 원격 제어(8790)와 같이 띄워도 겹치지 않게 다음 번호를 쓴다.</summary>
        public const int DefaultPort = 8791;

        public const int MinTokenLength = 16;

        /// <summary>false면 켜지 않는다(remote 칸을 지우지 않고 끌 때).</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>받을 포트(127.0.0.1). 0이면 빈 포트를 고른다.</summary>
        public int Port { get; set; } = DefaultPort;

        /// <summary>
        /// 정하면 모든 요청에 이 토큰이 있어야 한다. 없으면 인증 없이 이 PC의 모든 프로그램을 받는다.
        /// 여러 사람이 쓰는 PC에서 정한다. 예외·기록에 값을 넣지 않는다.
        /// </summary>
        public string? Token { get; set; }

        public void Validate()
        {
            if (Token != null && (Token.Length < MinTokenLength || Token.Any(c => c <= ' ' || c > '~')))
                throw new InvalidDataException("remote.token은 빈칸 없는 영문·숫자·기호 " + MinTokenLength + "자 이상이어야 한다. 쓰지 않으려면 줄을 지운다.");
            if (Port < 0 || Port > 65535) throw new InvalidDataException("remote.port " + KoreanText.Topic(Port) + " 0~65535 안이어야 한다(0이면 빈 포트).");
        }
    }

    /// <summary>
    /// 창 없이 띄우는 SECS 연결 하나(HSMS). 화면의 연결 설정과 같은 값을 설정 파일에 적는다.
    /// 받은 요청에는 <see cref="SmdFile"/>의 응답 정의로 답하고, 오간 메시지는 기록 폴더의 secs-이름-날짜.log에 남긴다.
    /// </summary>
    public sealed class SecsLinkSettings
    {
        /// <summary>이름. 콘솔 줄과 기록 파일 이름에 쓴다.</summary>
        public string Name { get; set; } = "SECS";

        /// <summary>맡을 쪽: equipment(장비) 또는 host(호스트).</summary>
        public string Role { get; set; } = "equipment";

        /// <summary>passive(포트를 열고 기다린다) 또는 active(접속한다).</summary>
        public string Mode { get; set; } = "passive";

        /// <summary>passive면 받을 주소(모든 주소는 0.0.0.0), active면 상대 주소.</summary>
        public string Address { get; set; } = "127.0.0.1";

        public int Port { get; set; } = 5000;

        public int DeviceId { get; set; }

        /// <summary>메시지 정의 파일. 생략하면 정의 없이 띄운다(S1F1과 S1F13에만 기본 답을 보낸다).</summary>
        public string? SmdFile { get; set; }

        /// <summary>받은 요청에 자동 응답: all(정의가 있으면 모두), marked(자동 응답을 켠 메시지만), off(하지 않음).</summary>
        public string AutoReply { get; set; } = "all";

        /// <summary>시나리오 파일(*.scenario.yaml)이 있는 폴더(설정 파일 폴더 기준). 생략하면 시나리오 없이 띄운다.</summary>
        public string? ScenarioFolder { get; set; }

        public int T3 { get; set; } = 45;

        public int T5 { get; set; } = 10;

        public int T6 { get; set; } = 5;

        public int T7 { get; set; } = 10;

        public int T8 { get; set; } = 5;

        /// <summary>링크 테스트 간격(초). 0이면 보내지 않는다.</summary>
        public int LinkTest { get; set; } = 30;

        /// <summary>연결되자마자 S1F13을 먼저 보낸다.</summary>
        public bool SendS1F13 { get; set; }

        /// <summary>false면 띄우지 않는다.</summary>
        public bool Enabled { get; set; } = true;

        public SecsLinkSettings Clone() => (SecsLinkSettings)MemberwiseClone();

        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(Name)) throw new InvalidDataException("SECS 연결 이름(name)이 비어 있다.");
            if (Name.Trim().IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidDataException("SECS 연결 이름 '" + Name.Trim() + "'에 파일 이름에 못 쓰는 글자가 있다(기록 파일 이름에 쓴다).");
            if (!IsOneOf(Role, "equipment", "host")) throw new InvalidDataException("SECS 연결 " + Name + "의 role '" + Role + "'은 equipment 또는 host여야 한다.");
            if (!IsOneOf(Mode, "passive", "active")) throw new InvalidDataException("SECS 연결 " + Name + "의 mode '" + Mode + "'는 passive 또는 active여야 한다.");
            if (!IsOneOf(AutoReply, "all", "marked", "off")) throw new InvalidDataException("SECS 연결 " + Name + "의 autoReply '" + AutoReply + "'는 all, marked, off 가운데 하나여야 한다.");
            if (DeviceId < 0 || DeviceId > 0x7FFF) throw new InvalidDataException("SECS 연결 " + Name + "의 deviceId " + DeviceId + "는 0~32767 안이어야 한다.");
            var problem = ToSession().Problem();
            if (problem != null) throw new InvalidDataException("SECS 연결 " + Name + ": " + problem);
        }

        /// <summary>세션 설정으로 바꾼다.</summary>
        public SecsSessionSettings ToSession() => new SecsSessionSettings
        {
            Role = IsHost ? EquipmentRole.Host : EquipmentRole.Equipment,
            Mode = Same(Mode, "active") ? ConnectionMode.Active : ConnectionMode.Passive,
            Address = (Address ?? string.Empty).Trim(),
            Port = Port,
            DeviceId = (ushort)Math.Max(0, Math.Min(DeviceId, ushort.MaxValue)),
            T3 = T3,
            T5 = T5,
            T6 = T6,
            T7 = T7,
            T8 = T8,
            LinkTest = LinkTest,
            SendS1F13 = SendS1F13,
        };

        /// <summary>호스트 노릇인지.</summary>
        [YamlIgnore]
        public bool IsHost => Same(Role, "host");

        /// <summary>포트를 열고 기다리는지(passive).</summary>
        [YamlIgnore]
        public bool Listens => !Same(Mode, "active");

        /// <summary>자동 응답 방식.</summary>
        public AutoReplyMode ReplyMode() =>
            Same(AutoReply, "off") ? AutoReplyMode.Off : Same(AutoReply, "marked") ? AutoReplyMode.Marked : AutoReplyMode.All;

        private static bool Same(string? text, string value) => string.Equals((text ?? string.Empty).Trim(), value, StringComparison.OrdinalIgnoreCase);

        private static bool IsOneOf(string? text, params string[] values) => values.Any(v => Same(text, v));
    }
}
