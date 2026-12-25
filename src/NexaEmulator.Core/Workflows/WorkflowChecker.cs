using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NexaEmulator.Configuration;
using NexaEmulator.Tags;
using NexaFramework.Workflow.Definitions;
using NexaOps.Common.Workflows;

namespace NexaEmulator.Workflows
{
    /// <summary>
    /// 띄우지 않고 장치의 워크플로우 파일을 모두 읽어 본다(<c>--check</c>). 읽거나 컴파일하지 못하면 오류,
    /// 장치에 없는 태그·항목처럼 실행은 되지만 이상한 것은 경고다. 트리거를 적지 않은 파일(손으로만 돈다), 다른 노드와 이어지지 않은 노드,
    /// 갈라진 길을 모두 기다려 돌지 않는 노드, 기다리다 시간이 지나면 요청이 켜진 채로 끝나는 것도 경고한다(<see cref="ShapeWarnings"/>). 이름이 .workflow로 끝나지 않아 읽지 않는 파일도 경고한다. 밖에서 고친 파일을 다른 PC에 올리기 전에 쓴다.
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

            findings.AddRange(NotLoaded(folder).Select(w => new SettingsFinding(device, CheckLevel.Warning, w)));
            return findings;
        }

        /// <summary>
        /// 워크플로우 폴더에 있는데 이름이 <c>.workflow</c>로 끝나지 않아 읽지 않는 워크플로우. 8K 모델이 <c>이름.yaml</c>로 저장했는데 검사는 "문제 없음"이었고,
        /// 기대 시험만 계속 실패했다. 같은 이름의 <c>.workflow</c>가 있으면 말하지 않는다(옮기고 남은 것이다).
        /// </summary>
        private static IEnumerable<string> NotLoaded(string folder)
        {
            foreach (var path in Directory.GetFiles(folder).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                var file = Path.GetFileName(path);
                if (!OtherExtensions.Contains(Path.GetExtension(file)) || file.EndsWith(".expect.yaml", StringComparison.OrdinalIgnoreCase)) continue;
                var name = Path.GetFileNameWithoutExtension(file) + ".workflow";
                if (File.Exists(Path.Combine(folder, name)) || !LooksLikeWorkflow(path)) continue;
                yield return file + ": 워크플로우 같은데 읽지 않는다. 이름이 .workflow로 끝나는 파일만 돈다. 같은 내용(JSON)을 " + name + "로 저장한다.";
            }
        }

        private static readonly HashSet<string> OtherExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".yaml", ".yml", ".json", ".txt" };

        private static readonly Regex NodesKey = new Regex(@"(?:^|[{,])\s*[""']?nodes[""']?\s*:", RegexOptions.CultureInvariant | RegexOptions.Multiline);

        private static readonly Regex TriggerOrEdgesKey = new Regex(@"(?:^|[{,])\s*[""']?(?:trigger|edges)[""']?\s*:", RegexOptions.CultureInvariant | RegexOptions.Multiline);

        private static bool LooksLikeWorkflow(string path)
        {
            const int maxBytes = 1024 * 1024;
            try
            {
                if (new FileInfo(path).Length > maxBytes) return false;
                var text = File.ReadAllText(path);
                return NodesKey.IsMatch(text) && TriggerOrEdgesKey.IsMatch(text);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>
        /// 읽고 컴파일은 되지만 뜻대로 돌지 않을 모양: 트리거를 적지 않았다(다른 워크플로우가 부르는 것은 빼고), 노드가 둘 이상인데 이어지지 않은 노드가 있다,
        /// 갈라진 길이 다시 만나는 노드가 둘 다 기다린다(<see cref="BranchJoins"/>), 기다리다 시간이 지나면 요청을 내리지 않고 끝난다.
        /// 8K 모델이 쓴 파일이 모두 그랬는데 검사는 "문제 없음"이었다.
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
            warnings.AddRange(RequestsLeftOn(model));

            return warnings;
        }

        /// <summary>
        /// 트리거가 보는 블록을 내리는 쓰기가 plc.wait의 matched 뒤에만 있고 timeout은 이어지지 않았다. 시간이 지나면 실행은 성공으로 끝나는데
        /// 요청은 켜진 채라, 조건이 거짓→참이 되지 않아 다음 요청에도 트리거가 걸리지 않는다.
        /// </summary>
        private static IEnumerable<string> RequestsLeftOn(WorkflowModel model)
        {
            var request = model.Trigger.Kind == TriggerKind.Write ? model.Trigger.Tag?.Trim() : null;
            if (string.IsNullOrEmpty(request)) yield break;
            var resets = model.Nodes.Where(n => n.TypeId == "plc.write" && WritesTo(n, request!, model.Trigger.Item?.Trim())).Select(n => n.Id).ToList();
            foreach (var wait in model.Nodes.Where(n => n.TypeId == "plc.wait" && !model.Edges.Any(e => e.FromNode == n.Id && e.FromPort == "timeout")))
            {
                var onTimeout = Reached(model, wait.Id);
                var skipped = resets.Where(id => !onTimeout.Contains(id)).ToList();
                if (skipped.Count == 0 || skipped.Count < resets.Count) continue;
                yield return "노드 '" + wait.Id + "'에서 기다리다 시간이 지나면(timeout) 실행이 끝나 '" + skipped[0] + "'가 돌지 않는다: 요청 " + request +
                             "이 그대로 남아 다음 요청에 트리거가 걸리지 않는다. 기다리라는 요구가 없으면 '" + wait.Id + "'를 빼고 앞뒤를 바로 잇고, 있으면 edges에 \"" +
                             wait.Id + ".timeout -> " + skipped[0] + "\"도 적는다.";
            }
        }

        /// <summary>그 노드의 나가는 연결을 지나지 않고 닿는 노드.</summary>
        private static HashSet<string> Reached(WorkflowModel model, string without)
        {
            var targets = new HashSet<string>(model.Edges.Select(e => e.ToNode), StringComparer.Ordinal);
            var reached = new HashSet<string>(model.Nodes.Select(n => n.Id).Where(id => !targets.Contains(id)), StringComparer.Ordinal);
            var open = new Queue<string>(reached);
            while (open.Count > 0)
            {
                var from = open.Dequeue();
                if (from == without) continue;
                foreach (var edge in model.Edges.Where(e => e.FromNode == from && reached.Add(e.ToNode))) open.Enqueue(edge.ToNode);
            }

            return reached;
        }

        private static bool WritesTo(NodeModel node, string tag, string? item)
        {
            try
            {
                return WriteList.Combine(node.GetText("tag"), node.GetText("item"), node.GetText("value"), node.GetText("writes"))
                    .Any(w => string.Equals(w.Tag ?? node.GetText("tag").Trim(), tag, StringComparison.OrdinalIgnoreCase) &&
                              (string.IsNullOrEmpty(item) || w.Item is null || string.Equals(w.Item, item, StringComparison.OrdinalIgnoreCase)));
            }
            catch (FormatException)
            {
                return false; // 쓸 값 목록이 틀렸다는 것은 컴파일 검사가 말한다.
            }
        }

        /// <summary>flow.call·flow.repeat 노드가 부르는 워크플로우(id나 이름, 대소문자 무시).</summary>
        public static HashSet<string> CalledWorkflows(IEnumerable<WorkflowModel?> models) =>
            new HashSet<string>(models.Where(m => m != null).SelectMany(m => m!.Nodes)
                .Where(n => n.TypeId == "flow.call" || n.TypeId == "flow.repeat")
                .Select(n => n.GetText("workflow").Trim()).Where(name => name.Length > 0), StringComparer.OrdinalIgnoreCase);
    }
}
