using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using NexaOps.Common.Workflows;

namespace NexaEmulator.Workflows
{
    /// <summary>
    /// 손으로(또는 에이전트가) 적은 축약형 워크플로우를 NexaFramework.Workflow가 읽는 모양으로 채운다.
    /// <list type="bullet">
    /// <item>보통 모양에서 빼도 되는 것: <c>version</c>(2.0), <c>metadata</c>·<c>metadata.id</c>(파일 이름), <c>graph.edges</c>(없음),
    /// 노드의 <c>joinPolicy</c>(all, 갈라진 길이 다시 만나는 노드는 any: <see cref="BranchJoins"/>)·<c>properties</c>(빈 것)·<c>ports</c>(노드 형식의 포트), 연결의 <c>id</c>(e1, e2, …),
    /// <c>from.portId</c>(나가는 포트가 하나뿐인 노드면 그것), <c>to.portId</c>(in), 기본값이 있는 속성(비교 eq, 제한 시간 5000).</item>
    /// <item>정수 속성은 "3000"처럼 글로, 비교는 "&gt;="처럼 적어도 된다.</item>
    /// <item>노드에 <c>label</c>을 적으면 화면에 보일 이름(editor)으로 옮긴다. <c>typeId</c> 대신 <c>type</c>도 받는다.
    /// 노드에 바로 적은 그 형식의 속성(<c>{ "type": "plc.write", "tag": …, "value": … }</c>)은 <c>properties</c>로 옮긴다.</item>
    /// <item>납작한 모양의 <c>trigger</c>는 아는 키와 <c>on</c> 값만 받는다(모르는 것을 수동 트리거로 흘려보내지 않게).</item>
    /// <item>연결은 글로도 적는다: <c>"check.true -> ok"</c>, <c>"a -> b -> c"</c>. <c>from</c>·<c>to</c>도 <c>"check.true"</c>처럼 글로 적는다.</item>
    /// <item>맨 위에 <c>id</c>, <c>name</c>, <c>description</c>, <c>trigger</c>, <c>nodes</c>, <c>edges</c>를 바로 적는 납작한 모양도 받는다.</item>
    /// </list>
    /// 채울 것이 없으면 받은 바이트를 그대로 돌려준다. 위치가 없으면 읽은 뒤 자동 배치한다(<see cref="WorkflowModel.FromDefinition"/>).
    /// 화면에서 저장하면 보통 모양으로 다시 적힌다.
    /// </summary>
    internal static class CompactWorkflow
    {
        internal const string Arrow = "->";

        private static readonly string[] FlatKeys = { "version", "id", "name", "description", "trigger", "nodes", "edges" };

        /// <summary>트리거에 적는 키(<see cref="TriggerSpec.FromExtensions"/>가 읽는 것).</summary>
        private static readonly string[] TriggerKeys = { "on", "tag", "item", "op", "value", "equals", "source", "also", "match", "intervalMs", "whileRunning" };

        private static readonly string[] TriggerKinds = { "startup", "write", "interval", "manual" };

        /// <summary>노드 자체의 키. 나머지는 속성이라 properties 안에 적는다.</summary>
        private static readonly string[] NodeKeys = { "id", "type", "typeId", "joinPolicy", "properties", "ports", "label" };

        /// <summary>연결 객체의 키.</summary>
        private static readonly string[] EdgeKeys = { "id", "from", "to" };

        /// <summary>틀린 모양의 트리거를 알릴 때 붙이는 예.</summary>
        internal const string TriggerExample = "{ \"on\": \"write\", \"tag\": \"블록\", \"item\": \"항목\", \"value\": \"1\" }";

        /// <summary>
        /// 읽히는 가장 짧은 모양 하나(요청에 답하고 요청을 내린다). 모양이 틀린 파일을 알릴 때 붙인다:
        /// 작은 모델은 쓰는 법을 따로 부르지 않고 형식을 지어내므로, 오류 글만 보고 고칠 수 있어야 한다.
        /// </summary>
        internal const string Example =
            "{ \"id\": \"reply\", \"trigger\": " + TriggerExample + ", \"nodes\": [ " +
            "{ \"id\": \"answer\", \"type\": \"plc.write\", \"properties\": { \"writes\": \"블록.항목 = 1\" } }, " +
            "{ \"id\": \"clear\", \"type\": \"plc.write\", \"properties\": { \"writes\": \"블록.항목 = 0\" } } ], " +
            "\"edges\": [ \"answer -> clear\" ] }";

        /// <summary>
        /// 축약형이면 채운 JSON을, 아니면 <paramref name="content"/>를 그대로 돌려준다. JSON이 아니면 그대로 돌려준다(코덱이 이유를 알린다).
        /// 채우다가 틀린 곳을 찾으면 <paramref name="source"/>와 이유를 적은 <see cref="InvalidDataException"/>.
        /// </summary>
        public static byte[] Expand(byte[] content, string source)
        {
            if (content is null) throw new ArgumentNullException(nameof(content));
            JsonNode? parsed;
            try
            {
                parsed = JsonNode.Parse(WithoutBom(content));
            }
            catch (JsonException)
            {
                return content;
            }

            if (!(parsed is JsonObject root)) return content;

            var errors = new List<string>();
            var changed = false;
            if (!root.ContainsKey("graph") && root.ContainsKey("nodes"))
            {
                root = FromFlat(root, source, errors);
                changed = true;
            }

            if (!root.ContainsKey("version"))
            {
                root["version"] = "2.0";
                changed = true;
            }

            var id = Path.GetFileNameWithoutExtension(source);
            if (!root.ContainsKey("metadata"))
            {
                root["metadata"] = new JsonObject { ["id"] = id };
                changed = true;
            }
            else if (root["metadata"] is JsonObject metadata && !metadata.ContainsKey("id"))
            {
                metadata["id"] = id;
                changed = true;
            }

            if (root["graph"] is JsonObject graph)
                changed |= FillGraph(root, graph, errors);

            if (errors.Count > 0)
            {
                // 노드·연결에 잘못 적은 키도 함께 알린다. 하나씩 알리면 고칠 때마다 다음 것이 나온다.
                if (KeyHint(root, null) is { } hint) errors.Add(hint);
                throw new InvalidDataException(source + "을 읽지 못했다: " + string.Join(" / ", errors));
            }

            if (!changed) return content;

            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream)) root.WriteTo(writer);
            return stream.ToArray();
        }

        /// <summary>맨 위에 id·name·trigger·nodes·edges를 적은 모양을 version·metadata·graph 모양으로 옮긴다.</summary>
        private static JsonObject FromFlat(JsonObject flat, string source, List<string> errors)
        {
            var unknown = flat.Select(p => p.Key).Where(k => !FlatKeys.Contains(k, StringComparer.Ordinal)).ToList();
            if (unknown.Count > 0)
                errors.Add("맨 위에 nodes를 적는 축약형에는 " + string.Join(", ", FlatKeys) + "만 적는다(모르는 키: " + string.Join(", ", unknown) + ").");

            var metadata = new JsonObject { ["id"] = Clone(flat["id"]) ?? Path.GetFileNameWithoutExtension(source) };
            if (flat.ContainsKey("name")) metadata["name"] = Clone(flat["name"]);
            if (flat.ContainsKey("description")) metadata["description"] = Clone(flat["description"]);
            if (flat.ContainsKey("trigger"))
            {
                if (flat["trigger"] is JsonObject trigger)
                {
                    CheckTrigger(trigger, errors);
                    metadata["extensions"] = new JsonObject { [TriggerSpec.ExtensionKey] = new JsonObject { ["trigger"] = trigger.DeepClone() } };
                }
                else
                {
                    errors.Add("trigger는 " + TriggerExample + " 같은 객체로 적는다.");
                }
            }

            var graph = new JsonObject { ["nodes"] = Clone(flat["nodes"]), ["edges"] = Clone(flat["edges"]) ?? new JsonArray() };
            return new JsonObject { ["version"] = Clone(flat["version"]) ?? "2.0", ["metadata"] = metadata, ["graph"] = graph };
        }

        /// <summary>
        /// 코덱이 모른다고 한 키(<paramref name="unknown"/>)가 노드나 연결에 바로 적혀 있으면, 노드마다 그 형식의 속성 이름과 노드·연결을 적는 법을 알려 주는 말.
        /// 그런 것이 없으면 null. 오류 글만 보고도 다음에 맞게 고치게 한다.
        /// </summary>
        internal static string? KeyHint(byte[] content, ICollection<string> unknown)
        {
            if (content is null || unknown is null || unknown.Count == 0) return null;
            try
            {
                return JsonNode.Parse(WithoutBom(content)) is JsonObject root ? KeyHint(root, unknown) : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary><paramref name="unknown"/>이 null이면 노드·연결의 키가 아닌 것을 모두 본다.</summary>
        private static string? KeyHint(JsonObject root, ICollection<string>? unknown)
        {
            bool Wrong(string key, string[] known) => !known.Contains(key, StringComparer.Ordinal) && (unknown is null || unknown.Contains(key));

            var graph = root["graph"] as JsonObject ?? root;
            var lines = new List<string>();
            var trigger = false;
            foreach (var node in (graph["nodes"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            {
                var keys = node.Select(p => p.Key).Where(k => Wrong(k, NodeKeys)).ToList();
                if (keys.Count == 0) continue;
                trigger |= keys.Contains("trigger", StringComparer.Ordinal);
                var type = EmulatorNodeTypes.Find(Text(node["typeId"]) ?? Text(node["type"]));
                lines.Add("노드 '" + (Text(node["id"]) ?? "?") + "'에 적은 " + string.Join(", ", keys) + ": 노드의 키가 아니다" +
                          (type is null ? "." : "(" + type.TypeId + "의 속성: " + string.Join(", ", type.Properties.Select(p => p.Name)) + ")."));
            }

            if (lines.Count > 0)
                lines.Add("노드는 { \"id\": …, \"type\": …, \"properties\": { 속성 } }으로 적고(joinPolicy, label은 골라서), 속성의 뜻은 emu_nodes type으로 본다.");
            if (trigger) lines.Add("trigger는 노드가 아니라 맨 위(nodes 옆)에 하나 적는다: \"trigger\": " + TriggerExample + ".");

            var extra = (graph["edges"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
                .SelectMany(e => e.Select(p => p.Key)).Where(k => Wrong(k, EdgeKeys)).Distinct(StringComparer.Ordinal).ToList();
            if (extra.Count > 0)
                lines.Add("연결에 적은 " + string.Join(", ", extra) + ": 연결의 키가 아니다. 연결은 \"보내는노드.포트 -> 받는노드\"로만 적고, 조건은 trigger의 value나 plc.check·plc.wait 노드로 건다.");
            return lines.Count == 0 ? null : string.Join(" ", lines);
        }

        /// <summary>모르는 키나 on 값을 알린다. 그냥 두면 트리거가 소리 없이 수동(manual)이 된다.</summary>
        private static void CheckTrigger(JsonObject trigger, List<string> errors)
        {
            var unknown = trigger.Select(p => p.Key).Where(k => !TriggerKeys.Contains(k, StringComparer.Ordinal)).ToList();
            var on = Text(trigger["on"]);
            var badKind = on != null && !TriggerKinds.Contains(on.Trim().ToLowerInvariant(), StringComparer.Ordinal);
            if (unknown.Count == 0 && !badKind) return;
            var what = new List<string>();
            if (unknown.Count > 0) what.Add("모르는 키 " + string.Join(", ", unknown));
            if (badKind) what.Add("on '" + on + "'");
            errors.Add("trigger의 " + string.Join(", ", what) + ": " + TriggerExample + "처럼 적는다. on은 " + string.Join(" | ", TriggerKinds) +
                       ", write의 키는 tag, item, op, value, source, also, match, interval은 intervalMs.");
        }

        private static bool FillGraph(JsonObject root, JsonObject graph, List<string> errors)
        {
            var changed = false;
            if (!graph.ContainsKey("edges"))
            {
                graph["edges"] = new JsonArray();
                changed = true;
            }

            // 노드 id → 나가는 포트(형식을 모르고 포트도 안 적었으면 null).
            var outputs = new Dictionary<string, IReadOnlyList<string>?>(StringComparer.Ordinal);
            var labels = new List<KeyValuePair<string, JsonNode?>>();
            var policies = new List<JsonObject>();
            if (graph["nodes"] is JsonArray nodes)
            {
                var number = 0;
                foreach (var node in nodes.OfType<JsonObject>())
                {
                    number++;
                    if (!node.ContainsKey("joinPolicy")) policies.Add(node);
                    changed |= FillNode(node, number, outputs, labels, errors);
                }
            }

            if (graph["edges"] is JsonArray edges) changed |= FillEdges(graph, edges, outputs, errors);
            if (policies.Count > 0 && errors.Count == 0) JoinBranches(graph, policies, outputs);

            if (labels.Count > 0)
            {
                if (!(root["editor"] is JsonObject editor))
                {
                    editor = new JsonObject { ["version"] = "1.0", ["nodes"] = new JsonObject(), ["edges"] = new JsonObject() };
                    root["editor"] = editor;
                }

                if (!(editor["nodes"] is JsonObject editorNodes))
                {
                    editorNodes = new JsonObject();
                    editor["nodes"] = editorNodes;
                }

                foreach (var label in labels)
                {
                    if (!(editorNodes[label.Key] is JsonObject entry))
                    {
                        entry = new JsonObject();
                        editorNodes[label.Key] = entry;
                    }

                    entry["label"] = label.Value;
                }

                changed = true;
            }

            return changed;
        }

        /// <summary>
        /// joinPolicy를 적지 않은 노드에서 갈라진 길이 다시 만나면 any로 채운다. all이면 그 노드는 영영 돌지 않는데 실행은 성공으로 끝난다.
        /// 적어 둔 all은 그대로 두고 검사(<see cref="WorkflowChecker"/>)가 알린다.
        /// </summary>
        private static void JoinBranches(JsonObject graph, List<JsonObject> policies, Dictionary<string, IReadOnlyList<string>?> outputs)
        {
            var nodes = ((JsonArray)graph["nodes"]!).OfType<JsonObject>().Select(n => (Id: Text(n["id"]) ?? string.Empty, Any: Text(n["joinPolicy"]) == "any"))
                .Select(n => new BranchJoins.Node(n.Id, outputs.TryGetValue(n.Id, out var ports) && ports?.Count > 1, n.Any)).ToList();
            var edges = (graph["edges"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
                .Select(e => (Text((e["from"] as JsonObject)?["nodeId"]) ?? string.Empty, Text((e["from"] as JsonObject)?["portId"]) ?? string.Empty,
                    Text((e["to"] as JsonObject)?["nodeId"]) ?? string.Empty)).ToList();
            foreach (var join in BranchJoins.Find(nodes, edges).Where(j => j.OneAtATime))
            {
                if (policies.FirstOrDefault(n => Text(n["id"]) == join.Node) is { } node) node["joinPolicy"] = "any";
            }
        }

        private static bool FillNode(JsonObject node, int number, Dictionary<string, IReadOnlyList<string>?> outputs, List<KeyValuePair<string, JsonNode?>> labels, List<string> errors)
        {
            var changed = false;
            var id = Text(node["id"]);
            if (string.IsNullOrWhiteSpace(id))
            {
                errors.Add(number + "번째 노드에 id가 없다.");
                id = "#" + number;
            }

            if (!node.ContainsKey("typeId") && node.ContainsKey("type"))
            {
                node["typeId"] = Clone(node["type"]);
                node.Remove("type");
                changed = true;
            }

            var typeId = Text(node["typeId"]);
            var type = EmulatorNodeTypes.Find(typeId);
            if (!node.ContainsKey("joinPolicy"))
            {
                node["joinPolicy"] = "all";
                changed = true;
            }

            if (!node.ContainsKey("properties"))
            {
                node["properties"] = new JsonObject();
                changed = true;
            }

            if (type != null && node["properties"] is JsonObject properties)
            {
                // 노드에 바로 적은 그 형식의 속성은 properties로 옮긴다(작은 모델이 흔히 이렇게 적는다). 모르는 키는 코덱이 알리고 NodeKeyHint가 거든다.
                foreach (var key in node.Select(p => p.Key).Where(k => !NodeKeys.Contains(k, StringComparer.Ordinal)).ToList())
                {
                    if (properties.ContainsKey(key) || !type.Properties.Any(p => string.Equals(p.Name, key, StringComparison.Ordinal))) continue;
                    properties[key] = Clone(node[key]);
                    node.Remove(key);
                    changed = true;
                }

                changed |= FillProperties(type, properties, id!, errors);
            }

            if (!node.ContainsKey("ports"))
            {
                if (type is null)
                {
                    errors.Add("노드 '" + id + "'의 형식 " + (typeId is null ? "(typeId)이 없어" : "'" + typeId + "'를 몰라") + " 포트를 채우지 못했다. " +
                               "있는 형식: " + string.Join(", ", EmulatorNodeTypes.All.Select(t => t.TypeId)) + ".");
                }
                else
                {
                    var ports = new JsonArray { new JsonObject { ["id"] = EmulatorNodeTypes.InputPort, ["direction"] = "input" } };
                    foreach (var port in type.OutputPorts) ports.Add(new JsonObject { ["id"] = port, ["direction"] = "output" });
                    node["ports"] = ports;
                }

                changed = true;
            }

            if (node.ContainsKey("label"))
            {
                labels.Add(new KeyValuePair<string, JsonNode?>(id!, Clone(node["label"])));
                node.Remove("label");
                changed = true;
            }

            outputs[id!] = type?.OutputPorts ?? DeclaredOutputs(node);
            return changed;
        }

        /// <summary>
        /// 화면에서 노드를 더할 때처럼 기본값이 있는 속성(비교 eq, 제한 시간 5000)을 채운다. 정수 속성을 "3000"처럼 글로 적었으면 수로,
        /// 비교를 "&gt;="처럼 적었으면 ge로 바꾼다. 이미 맞게 적힌 값은 건드리지 않는다.
        /// </summary>
        private static bool FillProperties(NodeTypeInfo type, JsonObject properties, string id, List<string> errors)
        {
            var changed = false;
            foreach (var property in type.Properties)
            {
                if (!properties.ContainsKey(property.Name))
                {
                    if (property.DefaultValue is null) continue;
                    properties[property.Name] = property.Kind == NodePropertyKind.Integer && TryCount(property.DefaultValue, out var count)
                        ? (JsonNode)count
                        : property.DefaultValue;
                    changed = true;
                    continue;
                }

                var text = Text(properties[property.Name]);
                if (text is null) continue;
                if (property.Kind == NodePropertyKind.Integer && TryCount(text, out var number))
                {
                    properties[property.Name] = number;
                    changed = true;
                }
                else if (property.Kind == NodePropertyKind.Operator && !Condition.Operators.Contains(text, StringComparer.Ordinal))
                {
                    try
                    {
                        properties[property.Name] = Condition.Normalize(text);
                        changed = true;
                    }
                    catch (FormatException ex)
                    {
                        errors.Add("노드 '" + id + "'의 " + property.Name + ": " + ex.Message);
                    }
                }
            }

            return changed;
        }

        private static bool TryCount(string text, out long value) =>
            long.TryParse(text.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out value) && value >= 0;

        /// <summary>파일에 적힌 포트 중 나가는 것. 포트를 적지 않았으면 null.</summary>
        private static IReadOnlyList<string>? DeclaredOutputs(JsonObject node) =>
            node["ports"] is JsonArray ports
                ? ports.OfType<JsonObject>().Where(p => Text(p["direction"]) == "output").Select(p => Text(p["id"])).Where(p => p != null).Select(p => p!).ToList()
                : null;

        private static bool FillEdges(JsonObject graph, JsonArray edges, Dictionary<string, IReadOnlyList<string>?> outputs, List<string> errors)
        {
            var changed = false;
            var result = new List<JsonObject>();
            var number = 0;
            foreach (var edge in edges.ToList())
            {
                number++;
                var where = number + "번째 연결";
                if (edge is JsonValue value && value.TryGetValue<string>(out var text))
                {
                    result.AddRange(FromText(text, where, outputs, errors));
                    changed = true;
                    continue;
                }

                if (!(edge is JsonObject item))
                {
                    errors.Add(where + "은 \"a.out -> b\" 같은 글이나 { \"from\": …, \"to\": … } 객체로 적는다.");
                    changed = true;
                    continue;
                }

                if (IsOutside(Loose(item["to"]), Ends, outputs) || IsOutside(Loose(item["from"]), Starts, outputs))
                {
                    changed = true;
                    continue;
                }

                changed |= FillEnd(item, "from", where, outputs, errors);
                changed |= FillEnd(item, "to", where, outputs, errors);
                result.Add(item);
            }

            var used = new HashSet<string>(result.Select(e => Text(e["id"])).Where(i => i != null).Select(i => i!), StringComparer.Ordinal);
            var next = 1;
            foreach (var edge in result.Where(e => !e.ContainsKey("id")))
            {
                while (used.Contains("e" + next)) next++;
                edge["id"] = "e" + next;
                used.Add("e" + next);
                changed = true;
            }

            if (!changed) return false;
            var array = new JsonArray();
            foreach (var edge in result)
            {
                edges.Remove(edge);
                array.Add(edge);
            }

            graph["edges"] = array;
            return true;
        }

        // 끝과 시작을 노드처럼 적는 형식이 많아 작은 모델은 노드가 하나뿐이어도 "answer -> end"를 적는다. 그 한 줄로 파일 전체를 읽지 못하면,
        // 이름이 틀렸다는 것 같은 다른 잘못은 나오지도 않는다. 그런 id의 노드가 없으면 적은 뜻 그대로 거기서 시작하고 끝난다.
        private static readonly HashSet<string> Ends = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "end", "finish", "stop", "끝", "종료" };
        private static readonly HashSet<string> Starts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "start", "begin", "trigger", "시작", "트리거" };

        private static bool IsOutside(string? node, HashSet<string> words, Dictionary<string, IReadOnlyList<string>?> outputs) =>
            node != null && words.Contains(node.Trim()) && !outputs.ContainsKey(node.Trim());

        /// <summary>글로 적었거나 포트 없이 적은 한쪽의 노드. 포트까지 다 적은 연결은 고치지 않는다.</summary>
        private static string? Loose(JsonNode? end) =>
            end is JsonObject item ? (item.ContainsKey("portId") ? null : Text(item["nodeId"])) : Text(end);

        /// <summary>연결 객체의 from·to 한쪽: 글이면 {nodeId, portId}로, portId가 없으면 채운다.</summary>
        private static bool FillEnd(JsonObject edge, string side, string where, Dictionary<string, IReadOnlyList<string>?> outputs, List<string> errors)
        {
            var from = side == "from";
            switch (edge[side])
            {
                case JsonValue value when value.TryGetValue<string>(out var text):
                {
                    var (node, port) = SplitEnd(text, outputs);
                    edge[side] = End(node, from ? FromPort(node, port, Target(edge, outputs), where, outputs, errors) : ToPort(node, port, where, outputs, errors));
                    return true;
                }
                case JsonObject end when !end.ContainsKey("portId"):
                {
                    var node = Text(end["nodeId"]) ?? string.Empty;
                    end["portId"] = from ? FromPort(node, null, Target(edge, outputs), where, outputs, errors) : ToPort(node, null, where, outputs, errors);
                    return true;
                }
                default:
                    return false;
            }
        }

        /// <summary>연결 객체가 가리키는 받는 노드(오류 글에 쓸 이름). 적지 않았으면 "받는노드".</summary>
        private static string Target(JsonObject edge, Dictionary<string, IReadOnlyList<string>?> outputs) =>
            (Text(edge["to"]) is { } text ? SplitEnd(text, outputs).Node : Text((edge["to"] as JsonObject)?["nodeId"])) ?? "받는노드";

        /// <summary>"a -> b.in", "a.true -> b -> c": 이어진 두 노드마다 연결 하나. 가운데 노드의 ".포트"는 거기서 나가는 포트다.</summary>
        private static IEnumerable<JsonObject> FromText(string text, string where, Dictionary<string, IReadOnlyList<string>?> outputs, List<string> errors)
        {
            var parts = text.Split(new[] { Arrow }, StringSplitOptions.None).Select(p => p.Trim()).ToList();
            where += " '" + text + "'";
            if (parts.Count < 2 || parts.Any(p => p.Length == 0))
            {
                errors.Add(where + ": \"보내는노드.포트 -> 받는노드\"처럼 적는다(예: check.true -> ok).");
                yield break;
            }

            var hasEnd = IsOutside(parts[parts.Count - 1], Ends, outputs);
            if (hasEnd) parts.RemoveAt(parts.Count - 1);
            if (parts.Count > 0 && IsOutside(parts[0], Starts, outputs)) parts.RemoveAt(0);
            var ends = parts.Select(p => SplitEnd(p, outputs)).ToList();
            // 이어지는 곳이 없어도 적은 노드와 포트는 있어야 한다("check.no -> end"의 no).
            if (hasEnd && ends.Count > 0 && ends[ends.Count - 1] is { Port: { } } final) FromPort(final.Node, final.Port, "end", where, outputs, errors);
            else if (ends.Count == 1) ToPort(ends[0].Node, null, where, outputs, errors);
            for (var i = 0; i + 1 < ends.Count; i++)
            {
                var (fromNode, fromPort) = ends[i];
                var (toNode, toPort) = ends[i + 1];
                // 가운데 노드의 포트는 다음 연결의 보내는 포트이므로 받는 쪽에서는 보지 않는다.
                var last = i + 1 == ends.Count - 1 && !hasEnd;
                yield return new JsonObject
                {
                    ["from"] = End(fromNode, FromPort(fromNode, fromPort, toNode, where, outputs, errors)),
                    ["to"] = End(toNode, ToPort(toNode, last ? toPort : null, where, outputs, errors)),
                };
            }
        }

        /// <summary>"노드" 또는 "노드.포트". 글 전체가 노드 id면 점이 있어도 노드다.</summary>
        private static (string Node, string? Port) SplitEnd(string text, Dictionary<string, IReadOnlyList<string>?> outputs)
        {
            text = text.Trim();
            if (outputs.ContainsKey(text)) return (text, null);
            var dot = text.LastIndexOf('.');
            if (dot > 0 && dot < text.Length - 1 && outputs.ContainsKey(text.Substring(0, dot)))
                return (text.Substring(0, dot), text.Substring(dot + 1).Trim());
            return (text, null);
        }

        private static string FromPort(string node, string? port, string to, string where, Dictionary<string, IReadOnlyList<string>?> outputs, List<string> errors)
        {
            if (!outputs.TryGetValue(node, out var ports))
            {
                errors.Add(where + ": 노드 '" + node + "'가 없다.");
                return port ?? "out";
            }

            if (port != null)
            {
                if (ports != null && !ports.Contains(port, StringComparer.Ordinal))
                    errors.Add(where + ": 노드 '" + node + "'에 나가는 포트 '" + port + "'가 없다(있는 포트: " + string.Join(", ", ports) + ").");
                return port;
            }

            if (ports != null && ports.Count == 1) return ports[0];
            // 어디에 적는지까지 말한다. "포트를 적는다"만 보고 8K 모델은 노드에 matched, port를 여섯 번 적었다.
            errors.Add(where + ": 노드 '" + node + "'는 나가는 포트가 " + (ports is null ? "무엇인지 몰라" : string.Join(", ", ports) + "라") +
                       " edges에 \"" + node + "." + (ports?.FirstOrDefault() ?? "포트") + " " + Arrow + " " + to + "\"처럼 포트를 골라 적는다(노드에 적는 것이 아니다).");
            return "out";
        }

        private static string ToPort(string node, string? port, string where, Dictionary<string, IReadOnlyList<string>?> outputs, List<string> errors)
        {
            if (!outputs.ContainsKey(node)) errors.Add(where + ": 노드 '" + node + "'가 없다.");
            if (port != null && port != EmulatorNodeTypes.InputPort)
                errors.Add(where + ": 받는 쪽 포트는 " + EmulatorNodeTypes.InputPort + " 하나다('" + node + "." + port + "').");
            return EmulatorNodeTypes.InputPort;
        }

        private static JsonObject End(string node, string port) => new JsonObject { ["nodeId"] = node, ["portId"] = port };

        private static JsonNode? Clone(JsonNode? node) => node?.DeepClone();

        private static string? Text(JsonNode? node) =>
            node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

        private static ReadOnlySpan<byte> WithoutBom(byte[] content) =>
            content.Length >= 3 && content[0] == 0xEF && content[1] == 0xBB && content[2] == 0xBF
                ? new ReadOnlySpan<byte>(content, 3, content.Length - 3)
                : content;
    }
}
