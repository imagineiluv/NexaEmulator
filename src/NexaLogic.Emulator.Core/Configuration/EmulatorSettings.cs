using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NexaLogic.Emulator.Configuration
{
    /// <summary>
    /// 에뮬레이터 설정(emulator.json). EqInfo.txt를 읽지 않고, 사람이 장치 목록을 적는다.
    /// 상대 경로는 이 파일이 있는 폴더 기준이다.
    /// </summary>
    public sealed class EmulatorSettings
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        public List<DeviceSettings> Devices { get; set; } = new List<DeviceSettings>();

        /// <summary>이 설정을 읽은 파일의 폴더. 상대 경로를 풀 때 쓴다.</summary>
        [JsonIgnore]
        public string BaseDirectory { get; set; } = Environment.CurrentDirectory;

        public static EmulatorSettings Load(string path)
        {
            var full = Path.GetFullPath(path);
            var settings = JsonSerializer.Deserialize<EmulatorSettings>(File.ReadAllText(full), JsonOptions) ?? new EmulatorSettings();
            settings.BaseDirectory = Path.GetDirectoryName(full) ?? Environment.CurrentDirectory;
            settings.Devices ??= new List<DeviceSettings>();
            foreach (var device in settings.Devices) device.Validate();
            return settings;
        }

        public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));

        /// <summary>설정 파일 폴더 기준으로 경로를 푼다. 비어 있으면 null.</summary>
        public string? Resolve(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var expanded = Environment.ExpandEnvironmentVariables(path!.Trim());
            return Path.GetFullPath(Path.IsPathRooted(expanded) ? expanded : Path.Combine(BaseDirectory, expanded));
        }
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

        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(Name)) throw new InvalidDataException("장치 이름(name)이 비어 있다.");
            if (Port < 0 || Port > 65535) throw new InvalidDataException("장치 " + Name + "의 포트 " + Port + "가 0~65535 밖이다.");
            if (string.IsNullOrWhiteSpace(MapFile)) throw new InvalidDataException("장치 " + Name + "의 mapFile이 비어 있다.");
            if (string.IsNullOrWhiteSpace(WorkflowFolder)) WorkflowFolder = "workflows";
        }
    }
}
