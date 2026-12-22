using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NexaEmulator.Configuration;
using NexaEmulator.Tags;

namespace NexaEmulator.Workflows
{
    /// <summary>
    /// 띄우지 않고 장치의 워크플로우 파일을 모두 읽어 본다(<c>--check</c>). 읽거나 컴파일하지 못하면 오류,
    /// 장치에 없는 태그·항목처럼 실행은 되지만 이상한 것은 경고다. 밖에서 고친 파일을 다른 PC에 올리기 전에 쓴다.
    /// 설정 편집 화면의 검사(<see cref="SettingsChecker"/>)에는 넣지 않는다. 워크플로우가 틀려도 설정은 저장할 수 있어야 한다.
    /// </summary>
    public static class WorkflowChecker
    {
        public static IReadOnlyList<SettingsFinding> Check(EmulatorSettings settings)
        {
            if (settings is null) throw new ArgumentNullException(nameof(settings));
            return settings.Devices.SelectMany(d => CheckDevice(settings, d)).ToList();
        }

        public static IReadOnlyList<SettingsFinding> CheckDevice(EmulatorSettings settings, DeviceSettings device)
        {
            if (settings is null) throw new ArgumentNullException(nameof(settings));
            if (device is null) throw new ArgumentNullException(nameof(device));
            var findings = new List<SettingsFinding>();
            var folder = settings.Resolve(string.IsNullOrWhiteSpace(device.WorkflowFolder) ? "workflows" : device.WorkflowFolder);
            if (folder is null || !Directory.Exists(folder)) return findings;

            // MAP을 읽지 못하면 이름은 볼 수 없다. 그 까닭은 설정 검사가 말한다.
            var catalog = new EditorCatalog().Get(settings, device);
            foreach (var entry in WorkflowEngine.LoadFolder(folder, catalog))
            {
                var file = Path.GetFileName(entry.FilePath);
                findings.AddRange(entry.Errors.Select(e => new SettingsFinding(device, CheckLevel.Error, file + ": " + e)));
                findings.AddRange(entry.Warnings.Select(w => new SettingsFinding(device, CheckLevel.Warning, file + ": " + w)));
            }

            return findings;
        }
    }
}
