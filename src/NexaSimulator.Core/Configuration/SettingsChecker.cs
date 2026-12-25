using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using NexaOps.Common;
using NexaSimulator.Scenarios;
using NexaSimulator.Secs;

namespace NexaSimulator.Configuration
{
    public enum CheckLevel
    {
        Info,
        Warning,
        Error,
    }

    /// <summary>설정 검사 결과 한 줄. <see cref="Link"/>가 null이면 설정 전체에 대한 것이다.</summary>
    public sealed class SettingsFinding
    {
        public SettingsFinding(SecsLinkSettings? link, CheckLevel level, string message)
        {
            Link = link;
            Level = level;
            Message = message;
        }

        public SecsLinkSettings? Link { get; }

        public CheckLevel Level { get; }

        public string Message { get; }

        public override string ToString() => Level + ": " + Message;
    }

    /// <summary>
    /// 띄우기 전에 하는 검사(<c>--check</c>). SMD 파일을 실제로 읽어 보고, 포트를 여는 연결끼리 포트가 겹치지 않는지 본다.
    /// 파일이 없거나 읽지 못하면 오류, 띄울 수는 있지만 이상하면 경고다.
    /// </summary>
    public static class SettingsChecker
    {
        public static IReadOnlyList<SettingsFinding> Check(SimulatorSettings settings)
        {
            if (settings is null) throw new ArgumentNullException(nameof(settings));
            var findings = new List<SettingsFinding>();
            if (settings.Secs.Count == 0) findings.Add(new SettingsFinding(null, CheckLevel.Error, "SECS 연결(secs:)이 하나도 없다."));
            foreach (var link in settings.Secs)
            {
                void Add(CheckLevel level, string message) => findings.Add(new SettingsFinding(link, level, message));
                if (!link.Enabled)
                {
                    Add(CheckLevel.Info, "꺼져 있다(enabled: false). 띄우지 않는다.");
                    continue;
                }

                var definitions = SmdFile.Create();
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
                        var smd = definitions = SmdFile.Load(smdPath);
                        if (smd.Messages.Count == 0) Add(CheckLevel.Warning, "SMD에 메시지가 없다: " + smdPath);
                        foreach (var problem in SmdLint.Check(smd).Where(p => !p.IsNote)) Add(CheckLevel.Warning, "SMD " + problem);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SmdException || ex is System.Xml.XmlException)
                    {
                        Add(CheckLevel.Error, "SMD를 읽지 못했다(" + smdPath + "): " + ex.Message);
                        continue; // 시나리오를 견줄 정의가 없다.
                    }
                }

                if (settings.Resolve(link.ScenarioFolder) is string folder)
                {
                    var scenarios = new List<Scenario>();
                    var problems = ScenarioSet.Load(folder, definitions, scenarios);
                    foreach (var problem in problems) Add(CheckLevel.Error, "시나리오 " + problem);
                    if (problems.Count == 0 && scenarios.Count == 0) Add(CheckLevel.Warning, "시나리오 폴더에 *" + Scenario.Extension + " 파일이 없다: " + folder);
                }
            }

            // 포트를 여는 연결끼리(passive) 같은 주소·포트를 쓰면 뒤의 것이 열지 못한다.
            var listening = settings.Secs.Where(s => s.Enabled && s.Listens).ToList();
            for (var i = 0; i < listening.Count; i++)
            {
                for (var j = i + 1; j < listening.Count; j++)
                {
                    if (!SharesEndpoint(listening[i].Address, listening[i].Port, listening[j].Address, listening[j].Port)) continue;
                    var text = "포트 " + KoreanText.Object(listening[i].Port) + " " + listening[i].Name.Trim() + "와 " + listening[j].Name.Trim() + "가 같이 쓴다. 두 번째 연결은 받지 못한다.";
                    findings.Add(new SettingsFinding(listening[i], CheckLevel.Error, text));
                    findings.Add(new SettingsFinding(listening[j], CheckLevel.Error, text));
                }
            }

            if (settings.Remote is RemoteSettings remote && remote.Enabled && remote.Port != 0)
            {
                // 연결을 먼저 띄우므로 원격 제어가 포트를 못 연다(127.0.0.1이나 0.0.0.0으로 받는 연결만 겹친다).
                foreach (var link in listening.Where(s => SharesEndpoint(s.Address, s.Port, "127.0.0.1", remote.Port)))
                    findings.Add(new SettingsFinding(link, CheckLevel.Warning, "원격 제어(remote.port " + remote.Port + ")와 포트가 같다. 원격 제어를 켜지 못한다."));
            }

            return findings;
        }

        /// <summary>두 곳이 같은 포트를 같이 여는지. 포트가 같고 주소가 같거나 한쪽이 모든 주소(0.0.0.0)면 겹친다.</summary>
        public static bool SharesEndpoint(string? addressA, int portA, string? addressB, int portB)
        {
            if (portA != portB) return false;
            if (!IPAddress.TryParse(addressA?.Trim(), out var x) || !IPAddress.TryParse(addressB?.Trim(), out var y)) return false;
            return x.Equals(y) || IPAddress.Any.Equals(x) || IPAddress.Any.Equals(y) || IPAddress.IPv6Any.Equals(x) || IPAddress.IPv6Any.Equals(y);
        }
    }
}
