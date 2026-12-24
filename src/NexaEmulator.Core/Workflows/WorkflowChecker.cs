using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NexaEmulator.Configuration;
using NexaEmulator.Tags;
using NexaFramework.Workflow.Definitions;

namespace NexaEmulator.Workflows
{
    /// <summary>
    /// 띄우지 않고 장치의 워크플로우 파일을 모두 읽어 본다(<c>--check</c>). 읽거나 컴파일하지 못하면 오류,
    /// 장치에 없는 태그·항목처럼 실행은 되지만 이상한 것은 경고다. 트리거를 적지 않은 파일(손으로만 돈다), 다른 노드와 이어지지 않은 노드,
    /// 갈라진 길을 모두 기다려 돌지 않는 노드도 경고한다(<see cref="ShapeWarnings"/>). 밖에서 고친 파일을 다른 PC에 올리기 전에 쓴다.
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
            var entries = WorkflowEngine.LoadFolder(folder, catalog);
            var called = CalledWorkflows(entries.Select(e => e.Model));
            var shown = false;
            foreach (var entry in entries)
            {
                var file = Path.GetFileName(entry.FilePath);
                var errors = entry.Errors.ToList();
                if (entry.Model is null && errors.Count > 0 && !shown)
                {
                    // 모양이 틀려 읽지 못했다. 맞는 모양을 한 번만 보인다(파일마다 되풀이하지 않는다).
                    errors[errors.Count - 1] += " 맞는 모양의 예: " + CompactWorkflow.Example;
                    shown = true;
                }

                findings.AddRange(errors.Select(e => new SettingsFinding(device, CheckLevel.Error, file + ": " + e)));
                findings.AddRange(entry.Warnings.Select(w => new SettingsFinding(device, CheckLevel.Warning, file + ": " + w)));
                if (entry.Model is { } model && entry.Errors.Count == 0)
                    findings.AddRange(ShapeWarnings(model, called).Select(w => new SettingsFinding(device, CheckLevel.Warning, file + ": " + w)));
            }

            return findings;
        }

        /// <summary>
        /// 읽고 컴파일은 되지만 뜻대로 돌지 않을 모양: 트리거를 적지 않았다(다른 워크플로우가 부르는 것은 빼고), 노드가 둘 이상인데 이어지지 않은 노드가 있다,
        /// 갈라진 길이 다시 만나는 노드가 둘 다 기다린다(<see cref="BranchJoins"/>). 8K 모델이 쓴 파일이 셋 다 그랬는데 검사는 "문제 없음"이었다.
        /// </summary>
        /// <param name="called">같은 폴더의 flow.call·flow.repeat이 부르는 워크플로우 id·이름.</param>
        public static IReadOnlyList<string> ShapeWarnings(WorkflowModel model, ICollection<string> called)
        {
            if (model is null) throw new ArgumentNullException(nameof(model));
            if (called is null) throw new ArgumentNullException(nameof(called));
            var warnings = new List<string>();
            if (!model.Trigger.Written && !called.Contains(model.Id) && !called.Contains(model.Name))
                warnings.Add("트리거가 없어 손으로 돌릴 때만 돈다. 클라이언트가 쓸 때 돌게 하려면 trigger를 " + CompactWorkflow.TriggerExample +
                             "처럼 적는다(손으로만 돌릴 것이면 { \"on\": \"manual\" }).");

            if (model.Nodes.Count > 1)
            {
                var linked = new HashSet<string>(model.Edges.SelectMany(e => new[] { e.FromNode, e.ToNode }), StringComparer.Ordinal);
                var alone = model.Nodes.Where(n => !linked.Contains(n.Id)).Select(n => "'" + n.Id + "'").ToList();
                if (alone.Count > 0)
                    warnings.Add("노드 " + string.Join(", ", alone) + (alone.Count == model.Nodes.Count ? "가 하나도 이어지지 않았다" : "가 다른 노드와 이어지지 않았다") +
                                 "(차례 없이 따로 돈다). 차례는 edges에 [\"a -> b -> c\"]처럼 적는다(포트를 고르면 \"wait.timeout -> alarm\").");
            }

            var joins = BranchJoins.Find(model.Nodes.Select(n => new BranchJoins.Node(n.Id, n.OutputPorts.Count > 1, n.JoinPolicy == WorkflowJoinPolicy.Any)).ToList(),
                model.Edges.Select(e => (e.FromNode, e.FromPort, e.ToNode)).ToList());
            warnings.AddRange(joins.Select(j => "노드 '" + j.Node + "'는 돌지 않는다: 들어오는 연결을 모두 기다리는데(joinPolicy all), '" + j.Branch + "'는 " + j.Port + "와 " + j.OtherPort +
                                                " 가운데 하나로만 나간다. 그 노드에 \"joinPolicy\": \"any\"를 적는다."));

            return warnings;
        }

        /// <summary>flow.call·flow.repeat 노드가 부르는 워크플로우(id나 이름, 대소문자 무시).</summary>
        public static HashSet<string> CalledWorkflows(IEnumerable<WorkflowModel?> models) =>
            new HashSet<string>(models.Where(m => m != null).SelectMany(m => m!.Nodes)
                .Where(n => n.TypeId == "flow.call" || n.TypeId == "flow.repeat")
                .Select(n => n.GetText("workflow").Trim()).Where(name => name.Length > 0), StringComparer.OrdinalIgnoreCase);
    }
}
