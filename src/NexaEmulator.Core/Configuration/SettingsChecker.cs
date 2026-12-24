using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;

namespace NexaEmulator.Configuration
{
    public enum CheckLevel
    {
        Ok,
        Info,
        Warning,
        Error,
    }

    /// <summary>설정 검사 결과 한 줄. <see cref="Device"/>가 null이면 설정 전체에 대한 것이다.</summary>
    public sealed class SettingsFinding
    {
        public SettingsFinding(DeviceSettings? device, CheckLevel level, string message)
        {
            Device = device;
            Level = level;
            Message = message;
        }

        public DeviceSettings? Device { get; }

        public CheckLevel Level { get; }

        public string Message { get; }

        public override string ToString() => Level + ": " + Message;
    }

    /// <summary>
    /// 설정 화면이 쓰는 검사. 저장하기 전에 MAP·IOConfig·워크플로우 폴더를 실제로 읽어 보고,
    /// 켜진 장치끼리 포트가 겹치지 않는지 본다. 파일이 없거나 읽지 못하면 오류, 띄울 수는 있지만 이상하면 경고다.
    /// </summary>
    public static class SettingsChecker
    {
        public static IReadOnlyList<SettingsFinding> Check(EmulatorSettings settings)
        {
            var findings = new List<SettingsFinding>();
            var secs = settings.Secs ?? new List<SecsLinkSettings>();
            if (settings.Devices.Count == 0 && secs.Count == 0) findings.Add(new SettingsFinding(null, CheckLevel.Error, "장치가 하나도 없다."));
            findings.AddRange(CheckSecs(settings, secs));

            foreach (var group in settings.Devices.Where(d => !string.IsNullOrWhiteSpace(d.Name))
                         .GroupBy(d => d.Name.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            {
                foreach (var device in group) findings.Add(new SettingsFinding(device, CheckLevel.Error, "장치 이름 '" + group.Key + "'이 두 번 나온다."));
            }

            var enabled = settings.Devices.Where(d => d.Enabled).ToList();
            for (var i = 0; i < enabled.Count; i++)
            {
                for (var j = i + 1; j < enabled.Count; j++)
                {
                    if (!SharesEndpoint(enabled[i], enabled[j])) continue;
                    var text = "포트 " + KoreanText.Object(enabled[i].Port) + " " + enabled[i].Name + "와 " + enabled[j].Name + "가 같이 쓴다. 두 번째 장치는 받지 못한다.";
                    findings.Add(new SettingsFinding(enabled[i], CheckLevel.Error, text));
                    findings.Add(new SettingsFinding(enabled[j], CheckLevel.Error, text));
                }
            }

            if (settings.Remote is RemoteSettings remote && remote.Enabled && remote.Port != 0)
            {
                // 장치를 먼저 띄우므로 원격 제어가 포트를 못 연다(127.0.0.1이나 0.0.0.0으로 받는 장치만 겹친다).
                foreach (var device in enabled.Where(d => d.Port == remote.Port && ((d.ListenAddress ?? string.Empty).Trim() == "0.0.0.0" || (d.ListenAddress ?? string.Empty).Trim() == "127.0.0.1")))
                    findings.Add(new SettingsFinding(device, CheckLevel.Warning, "원격 제어(remote.port " + remote.Port + ")와 포트가 같다. 원격 제어를 켜지 못한다."));
            }

            foreach (var device in settings.Devices) findings.AddRange(CheckDevice(settings, device));
            return findings;
        }

        /// <summary>SECS 연결(secs:): SMD 파일을 읽어 보고, 포트를 여는 연결끼리·장치와 포트가 겹치지 않는지 본다.</summary>
        public static IReadOnlyList<SettingsFinding> CheckSecs(EmulatorSettings settings, IReadOnlyList<SecsLinkSettings> secs)
        {
            var findings = new List<SettingsFinding>();
            foreach (var link in secs)
            {
                var name = "SECS " + link.Name.Trim() + ": ";
                void Add(CheckLevel level, string message) => findings.Add(new SettingsFinding(null, level, name + message));
                if (!link.Enabled)
                {
                    Add(CheckLevel.Info, "꺼져 있다(enabled: false). 띄우지 않는다.");
                    continue;
                }

                var smdPath = settings.Resolve(link.SmdFile);
                if (smdPath is null)
                {
                    Add(CheckLevel.Warning, "smdFile이 없다. 정의 없이 띄우면 S1F1과 S1F13에만 답한다.");
                }
                else if (!File.Exists(smdPath))
                {
                    Add(CheckLevel.Error, "SMD 파일이 없다: " + smdPath);
                }
                else
                {
                    try
                    {
                        var smd = Secs.SmdFile.Load(smdPath);
                        if (smd.Messages.Count == 0) Add(CheckLevel.Warning, "SMD에 메시지가 없다: " + smdPath);
                        foreach (var problem in Secs.SmdLint.Check(smd).Where(p => !p.IsNote)) Add(CheckLevel.Warning, "SMD " + problem);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is Secs.SmdException || ex is System.Xml.XmlException)
                    {
                        Add(CheckLevel.Error, "SMD를 읽지 못했다(" + smdPath + "): " + ex.Message);
                    }
                }
            }

            // 포트를 여는 것끼리(passive SECS 연결, 켜진 장치) 같은 주소·포트를 쓰면 뒤의 것이 열지 못한다.
            var listening = secs.Where(s => s.Enabled && !string.Equals((s.Mode ?? string.Empty).Trim(), "active", StringComparison.OrdinalIgnoreCase)).ToList();
            for (var i = 0; i < listening.Count; i++)
            {
                for (var j = i + 1; j < listening.Count; j++)
                {
                    if (SharesEndpoint(listening[i].Address, listening[i].Port, listening[j].Address, listening[j].Port))
                        findings.Add(new SettingsFinding(null, CheckLevel.Error, "SECS " + listening[i].Name.Trim() + "와 " + listening[j].Name.Trim() + "가 포트 " + KoreanText.Object(listening[i].Port) + " 같이 쓴다. 두 번째 연결은 받지 못한다."));
                }

                foreach (var device in settings.Devices.Where(d => d.Enabled && SharesEndpoint(d.ListenAddress, d.Port, listening[i].Address, listening[i].Port)))
                    findings.Add(new SettingsFinding(device, CheckLevel.Error, "SECS " + listening[i].Name.Trim() + "와 포트 " + KoreanText.Object(device.Port) + " 같이 쓴다. 뒤에 띄우는 SECS 연결이 받지 못한다."));
            }

            return findings;
        }

        public static IReadOnlyList<SettingsFinding> CheckDevice(EmulatorSettings settings, DeviceSettings device)
        {
            var findings = new List<SettingsFinding>();
            void Add(CheckLevel level, string message) => findings.Add(new SettingsFinding(device, level, message));

            if (string.IsNullOrWhiteSpace(device.Name)) Add(CheckLevel.Error, "이름이 비어 있다.");
            if (device.Port < 0 || device.Port > 65535) Add(CheckLevel.Error, "포트 " + KoreanText.Topic(device.Port) + " 1~65535 밖이다.");
            else if (device.Port == 0) Add(CheckLevel.Warning, "포트 0이면 빈 포트를 아무거나 받는다. 클라이언트가 붙을 포트를 적는다.");
            if (string.IsNullOrWhiteSpace(device.ListenAddress) || !IPAddress.TryParse(device.ListenAddress.Trim(), out _))
                Add(CheckLevel.Error, "받을 주소 '" + device.ListenAddress + "'는 IP 주소가 아니다(예: 0.0.0.0, 127.0.0.1).");
            if (!device.Enabled) Add(CheckLevel.Info, "꺼져 있다(enabled: false). 띄우지 않는다.");

            IReadOnlyList<IoTag>? ioTags = null;
            var ioPath = settings.Resolve(device.IoConfigFile);
            if (ioPath != null)
            {
                if (!File.Exists(ioPath))
                {
                    Add(CheckLevel.Error, "IOConfig 파일이 없다: " + ioPath);
                }
                else
                {
                    try
                    {
                        var json = File.ReadAllText(ioPath);
                        ioTags = IoConfigReader.Parse(json, device.IoDriverName);
                        if (ioTags.Count == 0)
                        {
                            var names = IoConfigReader.DriverNames(json);
                            Add(CheckLevel.Warning, string.IsNullOrWhiteSpace(device.IoDriverName)
                                ? "IOConfig에 블록을 가리키는 태그가 없다."
                                : "IOConfig에 드라이버 이름 '" + device.IoDriverName + "'의 태그가 없다." +
                                  (names.Count > 0 ? " 있는 이름: " + string.Join(", ", names) : string.Empty));
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
                    {
                        Add(CheckLevel.Error, "IOConfig를 읽지 못했다: " + ex.Message);
                    }
                }
            }
            else if (!string.IsNullOrWhiteSpace(device.IoDriverName))
            {
                Add(CheckLevel.Warning, "IOConfig 파일 없이 드라이버 이름만 적었다. 드라이버 이름은 IOConfig에서 태그를 고를 때만 쓴다.");
            }

            var mapPath = settings.Resolve(device.MapFile);
            if (mapPath is null)
            {
                Add(CheckLevel.Error, "MAP 파일을 고르지 않았다.");
            }
            else if (!File.Exists(mapPath))
            {
                Add(CheckLevel.Error, "MAP 파일이 없다: " + mapPath);
            }
            else
            {
                try
                {
                    var catalog = TagCatalog.Load(mapPath, ioTags is null ? null : ioPath, device.IoDriverName);
                    var text = "MAP 블록 " + catalog.Blocks.Count + "개";
                    if (ioTags != null) text += ", IO 태그 " + catalog.IoTags.Count + "개";
                    Add(CheckLevel.Ok, text + ".");
                    if (catalog.Warnings.Count > 0)
                        Add(CheckLevel.Warning, (ioTags is null ? "MAP 경고 " : "MAP·IOConfig 경고 ") + catalog.Warnings.Count + "개: " + catalog.Warnings[0] +
                                                (catalog.Warnings.Count > 1 ? " 외" : string.Empty));
                    CheckInitValues(catalog, device, Add);
                    CheckSnapshot(settings, catalog, device, Add);
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
                                           ex is System.Xml.XmlException || ex is JsonException || ex is ArgumentException)
                {
                    Add(CheckLevel.Error, "MAP을 읽지 못했다: " + ex.Message);
                }
            }

            var folder = settings.Resolve(string.IsNullOrWhiteSpace(device.WorkflowFolder) ? "workflows" : device.WorkflowFolder);
            if (folder != null)
            {
                if (File.Exists(folder))
                {
                    Add(CheckLevel.Error, "워크플로우 폴더 자리에 파일이 있다: " + folder);
                }
                else if (!Directory.Exists(folder))
                {
                    Add(CheckLevel.Info, "워크플로우 폴더가 아직 없다. 저장할 때 만든다: " + folder);
                }
                else
                {
                    var count = Directory.EnumerateFiles(folder, "*.workflow").Count();
                    Add(CheckLevel.Ok, "워크플로우 " + count + "개.");
                }
            }

            return findings;
        }

        private static void CheckInitValues(TagCatalog catalog, DeviceSettings device, Action<CheckLevel, string> add)
        {
            var count = InitValues.Find(catalog).Count();
            if (count == 0)
            {
                if (device.WriteInitValues) add(CheckLevel.Info, "IOConfig에 초기값(initValue)이 있는 태그가 없다. 쓸 것이 없다.");
                return;
            }

            if (!device.WriteInitValues)
            {
                add(CheckLevel.Info, "IOConfig 초기값이 " + count + "개 있다. \"IOConfig 초기값 쓰기\"를 켜면 띄울 때 쓴다.");
                return;
            }

            var problems = InitValues.Check(catalog);
            if (problems.Count == 0) add(CheckLevel.Ok, "IOConfig 초기값 " + count + "개를 띄울 때 쓴다.");
            else add(CheckLevel.Warning, "IOConfig 초기값 " + problems.Count + "개는 쓰지 못한다: " + problems[0] + (problems.Count > 1 ? " 외" : string.Empty));
        }

        private static void CheckSnapshot(EmulatorSettings settings, TagCatalog catalog, DeviceSettings device, Action<CheckLevel, string> add)
        {
            var path = settings.Resolve(device.SnapshotFile);
            if (path is null) return;
            if (!File.Exists(path))
            {
                add(CheckLevel.Warning, "메모리 상태 파일이 없다: " + path + ". 불러오지 않고 띄운다.");
                return;
            }

            try
            {
                var snapshot = MemorySnapshot.Load(path);
                var problems = snapshot.Check(catalog);
                if (problems.Count == 0) add(CheckLevel.Ok, "메모리 상태 파일: 블록 " + snapshot.Blocks.Count + "개를 띄울 때 쓴다.");
                else add(CheckLevel.Warning, "메모리 상태 파일의 블록 " + problems.Count + "개는 쓰지 못한다: " + problems[0] + (problems.Count > 1 ? " 외" : string.Empty));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is JsonException)
            {
                add(CheckLevel.Warning, "메모리 상태 파일을 읽지 못했다: " + ex.Message);
            }
        }

        /// <summary>같은 포트를 받을 수 없는 두 장치인지. 0.0.0.0은 모든 주소와 겹친다.</summary>
        public static bool SharesEndpoint(DeviceSettings a, DeviceSettings b) => SharesEndpoint(a.ListenAddress, a.Port, b.ListenAddress, b.Port);

        private static bool SharesEndpoint(string? addressA, int portA, string? addressB, int portB)
        {
            if (portA != portB) return false;
            if (!IPAddress.TryParse(addressA?.Trim(), out var x) || !IPAddress.TryParse(addressB?.Trim(), out var y)) return false;
            return x.Equals(y) || IPAddress.Any.Equals(x) || IPAddress.Any.Equals(y) || IPAddress.IPv6Any.Equals(x) || IPAddress.IPv6Any.Equals(y);
        }

        /// <summary>
        /// 경로를 설정 파일 폴더 기준 상대 경로로 바꾼다. 그 폴더 아래가 아니면(다른 드라이브, 위 폴더) 그대로 둔다.
        /// </summary>
        public static string MakeRelative(string baseDirectory, string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)) return path;
            var root = Path.GetFullPath(baseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(path);
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return path;
            var relative = full.Substring(root.Length);
            return relative.Length == 0 ? "." : relative;
        }
    }
}
