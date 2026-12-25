using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using NexaEmulator.Configuration;
using NexaEmulator.Tags;
using NexaFramework.Workflow.Compilation;
using NexaFramework.Workflow.Definitions;
using NexaOps.Common;
using NexaOps.Common.Workflows;

namespace NexaEmulator.Workflows
{
    /// <summary>편집할 수 있는 노드 하나.</summary>
    public sealed class NodeModel
    {
        public NodeModel(string id, string typeId)
        {
            Id = id;
            TypeId = typeId;
        }

        public string Id { get; set; }

        public string TypeId { get; set; }

        public string? Label { get; set; }

        public double X { get; set; }

        public double Y { get; set; }

        public WorkflowJoinPolicy JoinPolicy { get; set; } = WorkflowJoinPolicy.All;

        public Dictionary<string, JsonElement> Properties { get; } = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

        /// <summary>모르는 노드 형식의 포트(파일에 적힌 대로 되돌려 쓴다).</summary>
        internal List<WorkflowPortDefinition> OriginalPorts { get; } = new List<WorkflowPortDefinition>();

        internal IReadOnlyDictionary<string, JsonElement> Extensions { get; set; } = JsonValues.Empty;

        public NodeTypeInfo? Type => EmulatorNodeTypes.Find(TypeId);

        /// <summary>같은 형식·속성·이름표·위치의 노드를 새 id로 만든다(연결은 따라가지 않는다).</summary>
        public NodeModel CloneAs(string id)
        {
            var copy = new NodeModel(id, TypeId) { Label = Label, X = X, Y = Y, JoinPolicy = JoinPolicy, Extensions = Extensions };
            foreach (var property in Properties) copy.Properties[property.Key] = property.Value.Clone();
            copy.OriginalPorts.AddRange(OriginalPorts);
            return copy;
        }

        public IReadOnlyList<string> OutputPorts =>
            Type?.OutputPorts ?? OriginalPorts.Where(p => p.Direction == PortDirection.Output).Select(p => p.Id).ToList();

        public string GetText(string name) => Properties.TryGetValue(name, out var value) ? Condition.ToText(value) : string.Empty;

        /// <summary>편집 칸의 글자를 속성 값으로 넣는다. 비어 있으면 속성을 뺀다.</summary>
        public void SetText(NodePropertyInfo property, string? text)
        {
            if (property is null) throw new ArgumentNullException(nameof(property));
            var value = (text ?? string.Empty).Trim();
            if (value.Length == 0)
            {
                Properties.Remove(property.Name);
                return;
            }

            switch (property.Kind)
            {
                case NodePropertyKind.Integer:
                    if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number < 0)
                        throw new FormatException(property.DisplayName + "은 0 이상의 정수여야 한다: '" + text + "'");
                    Properties[property.Name] = JsonValues.Number(number);
                    break;
                case NodePropertyKind.Operator:
                    Properties[property.Name] = JsonValues.String(Condition.Normalize(value));
                    break;
                case NodePropertyKind.Match:
                    // 기본(all)은 적지 않는다.
                    if (ConditionList.NormalizeMatch(value) == ConditionList.All) Properties.Remove(property.Name);
                    else Properties[property.Name] = JsonValues.String(ConditionList.Any);
                    break;
                case NodePropertyKind.Conditions:
                case NodePropertyKind.Writes:
                case NodePropertyKind.Reads:
                case NodePropertyKind.Args:
                    Properties[property.Name] = JsonValues.String(value.Replace("\r\n", "\n"));
                    break;
                default:
                    Properties[property.Name] = JsonValues.String(text ?? string.Empty);
                    break;
            }
        }

        private string Target()
        {
            var item = GetText("item");
            return GetText("tag") + (item.Length == 0 ? string.Empty : "." + item);
        }

        /// <summary>함께 볼 조건을 " 그리고 B = 1"처럼. 없으면 빈 글.</summary>
        private string AlsoSummary()
        {
            var also = GetText("also");
            if (also.Trim().Length == 0) return string.Empty;
            try
            {
                var joiner = ConditionList.Joiner(GetText("match"));
                return joiner + string.Join(joiner, ConditionList.Parse(also).Select(c => c.ToString()));
            }
            catch (FormatException)
            {
                return " + " + also.Trim();
            }
        }

        /// <summary>넘길 값을 괄호에.</summary>
        private string PassedText()
        {
            var lines = Lines(GetText("args"));
            return lines.Count == 0 ? string.Empty : " (" + string.Join(", ", lines) + ")";
        }

        private static List<string> Lines(string text) => text.Split(new[] { '\n', ';' }).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

        /// <summary>쓸 값 목록을 앞의 두 줄과 남은 수로.</summary>
        private string WritesSummary()
        {
            try
            {
                var tag = GetText("tag").Trim();
                var entries = WriteList.Combine(tag, GetText("item"), GetText("value"), GetText("writes"));
                return string.Join(", ", entries.Take(2).Select(e => (e.Tag is null ? tag + "." : string.Empty) + e)) + (entries.Count > 2 ? " 외 " + (entries.Count - 2) + "개" : string.Empty);
            }
            catch (FormatException)
            {
                return GetText("writes").Trim();
            }
        }

        /// <summary>캔버스에 보일 짧은 설명.</summary>
        public string Summary()
        {
            switch (TypeId)
            {
                case "plc.write":
                    var item = GetText("item");
                    var value = GetText("value");
                    if (GetText("writes").Trim().Length > 0) return WritesSummary();
                    return GetText("tag") + (item.Length == 0 ? string.Empty : "." + item) + " ← " + (value.Length == 0 ? "(빈 값)" : value);
                case "plc.wait":
                    return Target() + " " + Condition.Describe(GetText("op")) + " " + GetText("value") + AlsoSummary() +
                           " (" + GetText("timeoutMs") + "ms)";
                case "plc.check":
                    return Target() + " " + Condition.Describe(GetText("op")) + " " + GetText("value") + AlsoSummary() + " ?";
                case "plc.copy":
                    var from = GetText("fromItem");
                    return Target() + " ← " + GetText("fromTag") + (from.Length == 0 ? string.Empty : "." + from);
                case "plc.read":
                    var lines = Lines(GetText("reads"));
                    return string.Join(", ", lines.Take(2)) + (lines.Count > 2 ? " 외 " + (lines.Count - 2) + "개" : string.Empty);
                case "delay":
                    return GetText("ms") + "ms";
                case "log":
                    return GetText("message");
                case "var.set":
                    return "$" + GetText("name").TrimStart('$') + " = " + GetText("value");
                case "var.random":
                    return "$" + GetText("name").TrimStart('$') + " = " + GetText("min") + "~" + GetText("max");
                case "var.check":
                    return "$" + GetText("name").TrimStart('$') + " " + Condition.Describe(GetText("op")) + " " + GetText("value") + " ?";
                case "flow.chance":
                    return GetText("percent") + "%";
                case "flow.call":
                    return "→ " + GetText("workflow") + PassedText();
                case "flow.repeat":
                    var items = GetText("items").Trim();
                    var count = GetText("count");
                    var condition = GetText("while").Trim();
                    return "→ " + GetText("workflow") + " " + (items.Length > 0 ? "[" + items + "]" : count == "0" ? string.Empty : "×" + count) +
                           (condition.Length == 0 ? string.Empty : (items.Length == 0 && count == "0" ? string.Empty : ", ") + condition + " 동안") + PassedText();
                default:
                    return string.Join(", ", Properties.Select(p => p.Key + "=" + Condition.ToText(p.Value)));
            }
        }
    }

    /// <summary>편집할 수 있는 연결 하나. 출력 포트에서 다음 노드의 입력("in")으로.</summary>
    public sealed class EdgeModel
    {
        public EdgeModel(string id, string fromNode, string fromPort, string toNode, string toPort = EmulatorNodeTypes.InputPort)
        {
            Id = id;
            FromNode = fromNode;
            FromPort = fromPort;
            ToNode = toNode;
            ToPort = toPort;
        }

        public string Id { get; set; }

        public string FromNode { get; set; }

        public string FromPort { get; set; }

        public string ToNode { get; set; }

        public string ToPort { get; set; }

        public override string ToString() => FromNode + "." + FromPort + " → " + ToNode;
    }

    /// <summary>
    /// 워크플로우 파일(NexaFramework.Workflow canonical v2)을 편집하기 쉽게 펼친 것.
    /// 파일로 쓸 때는 NexaFramework.Workflow의 코덱을 거친다.
    /// </summary>
    public sealed class WorkflowModel
    {
        private IReadOnlyDictionary<string, JsonElement> _definitionExtensions = JsonValues.Empty;
        private IReadOnlyDictionary<string, JsonElement> _metadataExtensions = JsonValues.Empty;
        private IReadOnlyDictionary<string, JsonElement> _graphExtensions = JsonValues.Empty;
        private IReadOnlyDictionary<string, JsonElement> _editorExtensions = JsonValues.Empty;

        public WorkflowModel(string id, string name)
        {
            Id = id;
            Name = name;
        }

        public string Id { get; set; }

        public string Name { get; set; }

        public string? Description { get; set; }

        public TriggerSpec Trigger { get; set; } = new TriggerSpec();

        public List<NodeModel> Nodes { get; } = new List<NodeModel>();

        public List<EdgeModel> Edges { get; } = new List<EdgeModel>();

        public NodeModel? FindNode(string id) => Nodes.FirstOrDefault(n => n.Id == id);

        public static WorkflowModel Load(string path) => Parse(File.ReadAllBytes(path), Path.GetFileName(path));

        /// <summary>코덱 진단의 "Unknown member 'x'"에서 x를 꺼낸다.</summary>
        private static readonly System.Text.RegularExpressions.Regex UnknownMember =
            new System.Text.RegularExpressions.Regex("Unknown member '([^']+)'", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        /// <summary>
        /// 워크플로우 파일의 내용을 읽는다. 축약형이면 먼저 채운다(<see cref="CompactWorkflow"/>).
        /// 읽지 못하면 <paramref name="source"/>(파일 이름)와 이유를 적은 <see cref="InvalidDataException"/>.
        /// </summary>
        internal static WorkflowModel Parse(byte[] content, string source)
        {
            var expanded = CompactWorkflow.Expand(content, source);
            var read = new WorkflowDocumentCodec().Read(expanded);
            if (!read.IsSuccess || read.Definition is null)
            {
                // 코덱은 "Unknown member 'x'"만 알린다. 노드나 연결에 잘못 적은 키면 그 형식의 속성 이름과 적는 법을 붙인다.
                var unknown = new HashSet<string>(read.Diagnostics
                    .Select(d => UnknownMember.Match(d.Message ?? string.Empty))
                    .Where(m => m.Success)
                    .Select(m => m.Groups[1].Value), StringComparer.Ordinal);
                var hint = CompactWorkflow.KeyHint(expanded, unknown);
                throw new InvalidDataException(source + "을 읽지 못했다: " +
                                               string.Join(" / ", read.Diagnostics.Select(d => d.Code + " " + d.Message)) +
                                               (hint is null ? string.Empty : " " + hint));
            }

            return FromDefinition(read.Definition);
        }

        public void Save(string path)
        {
            var content = ToBytes();
            var directory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            AtomicFile.WriteAllBytes(path, content);
        }

        /// <summary><see cref="Save"/>가 파일에 적는 내용.</summary>
        internal byte[] ToBytes()
        {
            var written = new WorkflowDocumentCodec().Write(ToDefinition());
            if (!written.IsSuccess)
                throw new InvalidDataException("워크플로우를 파일로 바꾸지 못했다: " +
                                               string.Join(" / ", written.Diagnostics.Select(d => d.Code + " " + d.Message)));

            // 코덱 출력은 한 줄이고 한글을 \uXXXX로 적는다. git 비교와 사람이 읽기 쉽게 들여쓰고 한글을 그대로 둔다(내용은 같다).
            using var document = JsonDocument.Parse(written.Utf8Json);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                document.WriteTo(writer);
            }

            return stream.ToArray();
        }

        public static WorkflowModel FromDefinition(WorkflowDefinition definition)
        {
            if (definition is null) throw new ArgumentNullException(nameof(definition));
            var metadata = definition.Metadata;
            var model = new WorkflowModel(metadata?.Id ?? "workflow", metadata?.Name ?? metadata?.Id ?? "workflow")
            {
                Description = metadata?.Description,
                Trigger = TriggerSpec.FromExtensions(metadata?.Extensions),
                _definitionExtensions = definition.Extensions ?? JsonValues.Empty,
                _metadataExtensions = metadata?.Extensions ?? JsonValues.Empty,
                _graphExtensions = definition.Graph?.Extensions ?? JsonValues.Empty,
                _editorExtensions = definition.Editor?.Extensions ?? JsonValues.Empty,
            };

            foreach (var node in definition.Graph?.Nodes ?? Array.Empty<WorkflowNodeDefinition>())
            {
                var item = new NodeModel(node.Id, node.TypeId) { JoinPolicy = node.JoinPolicy, Extensions = node.Extensions ?? JsonValues.Empty };
                foreach (var property in node.Properties ?? JsonValues.Empty) item.Properties[property.Key] = property.Value.Clone();
                item.OriginalPorts.AddRange(node.Ports ?? Array.Empty<WorkflowPortDefinition>());
                if (definition.Editor?.Nodes != null && definition.Editor.Nodes.TryGetValue(node.Id, out var editor) && editor != null)
                {
                    item.Label = editor.Label;
                    if (editor.Position != null)
                    {
                        item.X = editor.Position.X;
                        item.Y = editor.Position.Y;
                    }
                }

                model.Nodes.Add(item);
            }

            foreach (var edge in definition.Graph?.Edges ?? Array.Empty<WorkflowEdgeDefinition>())
                model.Edges.Add(new EdgeModel(edge.Id, edge.From.NodeId, edge.From.PortId, edge.To.NodeId, edge.To.PortId));

            if (model.Nodes.Count > 0 && model.Nodes.All(n => n.X == 0 && n.Y == 0)) model.Layout();
            return model;
        }

        public WorkflowDefinition ToDefinition()
        {
            var nodes = Nodes.Select(n => new WorkflowNodeDefinition(
                n.Id,
                n.TypeId,
                Ports(n),
                new Dictionary<string, JsonElement>(n.Properties, StringComparer.Ordinal),
                n.JoinPolicy,
                n.Extensions)).ToList();
            var edges = Edges.Select(e => new WorkflowEdgeDefinition(
                e.Id,
                new WorkflowEndpoint(e.FromNode, e.FromPort, JsonValues.Empty),
                new WorkflowEndpoint(e.ToNode, e.ToPort, JsonValues.Empty),
                JsonValues.Empty)).ToList();

            var editorNodes = Nodes.ToDictionary(
                n => n.Id,
                n => new WorkflowNodeEditorMetadata(new WorkflowEditorPosition(Math.Round(n.X), Math.Round(n.Y)),
                    string.IsNullOrWhiteSpace(n.Label) ? null : n.Label, null, JsonValues.Empty),
                StringComparer.Ordinal);

            return new WorkflowDefinition(
                new WorkflowGraphDefinition(nodes, edges, _graphExtensions),
                new WorkflowMetadata(Id, Name, string.IsNullOrWhiteSpace(Description) ? null : Description, null, Trigger.ToExtensions(_metadataExtensions)),
                new WorkflowEditorMetadata(editorNodes, new Dictionary<string, WorkflowEdgeEditorMetadata>(StringComparer.Ordinal), _editorExtensions),
                _definitionExtensions);
        }

        /// <summary>NexaFramework.Workflow 컴파일러로 검사한다. 실패하면 Workflow는 null이고 Errors에 이유가 있다.</summary>
        public (CompiledWorkflow? Workflow, IReadOnlyList<string> Errors) Compile()
        {
            var errors = new List<string>();
            var trigger = Trigger.Problem();
            if (trigger != null) errors.Add(trigger);
            errors.AddRange(Nodes.Where(n => n.TypeId == "plc.write" && n.GetText("tag").Trim().Length == 0 && n.GetText("writes").Trim().Length == 0)
                .Select(n => "쓸 태그나 쓸 값 목록을 적어야 한다. (" + n.Id + ")"));
            errors.AddRange(Nodes.Where(n => n.TypeId == "flow.repeat" && n.GetText("count").Trim().Length == 0 && n.GetText("items").Trim().Length == 0)
                .Select(n => "횟수나 돌 값을 적어야 한다. (" + n.Id + ")"));

            WorkflowCompilationResult result;
            try
            {
                result = new WorkflowCompiler().Compile(ToDefinition(), EmulatorNodeTypes.Catalog);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
            {
                errors.Add(ex.Message);
                return (null, errors);
            }

            if (!result.IsSuccess)
                errors.AddRange(result.Diagnostics.Select(d => d.Code + ": " + d.Message + (d.NodeId is null ? string.Empty : " (" + d.NodeId + ")") +
                                                               (d.Code.EndsWith("GRAPH_CYCLE", StringComparison.Ordinal) ? HowToBreakCycle() : string.Empty)));
            return (errors.Count == 0 ? result.Workflow : null, errors);
        }

        /// <summary>
        /// 되돌아가는 연결과 대신 하는 법. "directed cycle"과 노드 하나만 알리면 작은 모델은 같은 연결을 지웠다 다시 넣기를 되풀이한다.
        /// "새 노드를 만들라"는 말만으로도 그랬으므로, 더할 노드와 바꿀 연결을 그대로 옮겨 적을 수 있게 적는다.
        /// </summary>
        private string HowToBreakCycle()
        {
            var back = BackEdges();
            if (back.Count == 0) return string.Empty;
            string To(string? node) => string.Join(", ", back.Take(3).Select(e => "\"" + e.FromNode + "." + e.FromPort + " -> " + (node ?? e.ToNode) + "\""));
            // "finish"는 노드 없이도 끝으로 읽히는 말(CompactWorkflow.Ends)이다. 8B 모델은 연결만 바꾸고 노드를 빠뜨렸는데 검사는 "문제 없음"이었다.
            var id = "reset";
            for (int i = 2; Nodes.Any(n => n.Id == id); i++) id = "reset" + i;
            bool known = Trigger.Kind == TriggerKind.Write && !string.IsNullOrWhiteSpace(Trigger.Tag) && !string.IsNullOrWhiteSpace(Trigger.Item) &&
                         !NameTemplate.HasVariables(Trigger.Tag!) && !NameTemplate.HasVariables(Trigger.Item!);
            var writes = known ? Trigger.Tag + "." + Trigger.Item + " = 0" : "블록.항목 = 값";
            return " 되돌아가는 연결: " + To(null) + ". 워크플로우는 앞으로만 가므로 이 연결을 지운다. 앞의 노드로 돌아가도 그 노드는 같은 값을 다시 쓸 뿐이다." +
                   " 그때 할 일은 새 노드로 만든다. 예" + (known ? "(요청을 0으로 되돌릴 때)" : string.Empty) + ": nodes에 { \"id\": \"" + id + "\", \"type\": \"plc.write\", \"properties\": { \"writes\": \"" + writes +
                   "\" } }를 더하고 edges의 이 연결을 " + To(id) + "로 바꾼다. 여러 번 되풀이하려면 flow.repeat를 쓴다.";
        }

        /// <summary>앞에서부터 따라갈 때 이미 지나온 노드로 가는 연결.</summary>
        private List<EdgeModel> BackEdges()
        {
            var back = new List<EdgeModel>();
            var state = new Dictionary<string, bool>(StringComparer.Ordinal); // true = 지금 따라가는 길 위, false = 다 봤다
            void Visit(string node)
            {
                state[node] = true;
                foreach (var edge in Edges.Where(e => e.FromNode == node))
                {
                    if (!state.TryGetValue(edge.ToNode, out var onPath)) Visit(edge.ToNode);
                    else if (onPath) back.Add(edge);
                }

                state[node] = false;
            }

            var entered = new HashSet<string>(Edges.Select(e => e.ToNode), StringComparer.Ordinal);
            foreach (var node in Nodes.OrderBy(n => entered.Contains(n.Id) ? 1 : 0))
                if (!state.ContainsKey(node.Id)) Visit(node.Id);
            return back;
        }

        /// <summary>태그·항목 이름이 장치에 있는지. 없는 것을 글로 돌려준다(실행은 막지 않는다).</summary>
        public IReadOnlyList<string> CheckTags(TagCatalog catalog) => FindTagProblems(catalog).Select(p => p.ToString()).ToList();

        /// <summary><see cref="CheckTags"/>와 같은 문제를 노드·속성·없는 이름과 함께.</summary>
        public IReadOnlyList<TagProblem> FindTagProblems(TagCatalog catalog)
        {
            var problems = new List<TagProblem>();
            void Add(NodeModel node, string? property, string message) => problems.Add(new TagProblem("노드 " + node.Id, message, null, node.Id, property));
            void AddAll(NodeModel? node, string property, IEnumerable<TagProblem> found) => problems.AddRange(found.Select(p => p.At(node?.Id, property)));
            void Check(string where, NodeModel? node, string tagProperty, string tag, string itemProperty, string item, bool emptyItemMeansBlock)
            {
                if (tag.Length == 0) return;
                if (NameTemplate.HasVariables(tag) || NameTemplate.HasVariables(item))
                {
                    var problem = NameTemplate.Problem(tag, item.Length == 0 ? null : item, catalog, !emptyItemMeansBlock);
                    if (problem != null) problems.Add(new TagProblem(where, problem.Value.Message, null, node?.Id, problem.Value.OfItem ? itemProperty : tagProperty));
                    return;
                }

                var block = catalog.FindBlock(tag);
                if (block is null)
                {
                    var missing = catalog.MissingBlock(tag);
                    problems.Add(new TagProblem(where, "태그(블록) '" + tag + "'가 없다." + missing.HintFor(tagProperty, itemProperty), missing, node?.Id, tagProperty));
                }
                else if (item.Length > 0 && block.FindItem(item) is null)
                {
                    var missing = catalog.MissingItem(block, tag, item);
                    problems.Add(new TagProblem(where, "블록 " + block.Name + "에 항목 '" + item + "'가 없다." + missing.HintFor(tagProperty, itemProperty), missing, node?.Id, itemProperty));
                }
                else if (item.Length == 0 && !emptyItemMeansBlock && block.Items.Count != 1)
                    problems.Add(new TagProblem(where, "블록 " + block.Name + "에는 항목이 " + block.Items.Count + "개라 항목을 적어야 한다.", null, node?.Id, itemProperty));
            }

            if (Trigger.Kind == TriggerKind.Write)
            {
                Check("트리거", null, "tag", Trigger.Tag ?? string.Empty, "item", Trigger.Item ?? string.Empty, false);
                AddAll(null, "value", ValueTemplate.Find("트리거 값", Trigger.Value ?? string.Empty, catalog));
                problems.AddRange(Trigger.FindUnknownVariables());
                if (!string.IsNullOrWhiteSpace(Trigger.Also)) AddAll(null, "also", ConditionList.Find("트리거 함께 볼 조건", Trigger.Also, Trigger.Match, catalog));
            }

            foreach (var node in Nodes.Where(n => n.TypeId.StartsWith("plc.", StringComparison.Ordinal)))
            {
                Check("노드 " + node.Id, node, "tag", node.GetText("tag"), "item", node.GetText("item"), node.TypeId == "plc.write");
                if (node.TypeId == "plc.read") AddAll(node, "reads", ReadList.Find("노드 " + node.Id + " 읽을 값 목록", node.GetText("reads"), catalog));
                if (node.TypeId == "plc.copy") Check("노드 " + node.Id + "(읽을 쪽)", node, "fromTag", node.GetText("fromTag"), "fromItem", node.GetText("fromItem"), false);
                if (node.TypeId != "plc.copy") AddAll(node, "value", ValueTemplate.Find("노드 " + node.Id + " 값", node.GetText("value"), catalog));
                if (node.GetText("also").Trim().Length > 0 || node.GetText("match").Trim().Length > 0)
                    AddAll(node, "also", ConditionList.Find("노드 " + node.Id + " 함께 볼 조건", node.GetText("also"), node.GetText("match"), catalog));
                var writes = node.TypeId == "plc.write" && node.GetText("writes").Trim().Length > 0;
                if (writes)
                {
                    if (node.GetText("tag").Trim().Length == 0 && (node.GetText("item").Trim().Length > 0 || node.GetText("value").Trim().Length > 0))
                        Add(node, "tag", "항목이나 값을 적었으면 쓸 태그도 적어야 한다.");
                    AddAll(node, "writes", WriteList.Find("노드 " + node.Id + " 쓸 값 목록", node.GetText("tag"), node.GetText("item"), node.GetText("value"), node.GetText("writes"), catalog));
                }

                if (node.TypeId == "plc.write" && node.GetText("value").Trim().Length == 0 && (!writes || node.GetText("item").Trim().Length > 0))
                {
                    var block = catalog.FindBlock(node.GetText("tag"));
                    var item = node.GetText("item");
                    var targets = block is null ? Enumerable.Empty<PlcItem>()
                        : item.Length == 0 ? block.Items.Take(1)
                        : block.Items.Where(i => string.Equals(i.Name, item, StringComparison.OrdinalIgnoreCase));
                    if (targets.Any(i => i.Representation != ItemRepresentation.A))
                        Add(node, "value", "값이 비어 있다. 빈 값은 글자(A) 항목에만 쓸 수 있다.");
                }

                if (node.TypeId == "plc.write") AddAll(node, "value", FindWrongValues(node, catalog));
            }
            foreach (var node in Nodes.Where(n => n.TypeId == "log"))
                AddAll(node, "message", ValueTemplate.Find("노드 " + node.Id + " 내용", node.GetText("message"), catalog));
            foreach (var node in Nodes.Where(n => n.TypeId.StartsWith("var.", StringComparison.Ordinal)))
            {
                var name = node.GetText("name").Trim().TrimStart('$');
                if (!RunVariables.IsValidName(name)) Add(node, "name", "변수 이름 '" + node.GetText("name") + "'이 틀렸다(글자·숫자·_, 숫자로 시작하지 않음).");
                if (node.TypeId != "var.random") AddAll(node, "value", ValueTemplate.Find("노드 " + node.Id + " 값", node.GetText("value"), catalog));
                if (node.TypeId == "var.random" && int.TryParse(node.GetText("min"), out var min) && int.TryParse(node.GetText("max"), out var max) && min > max)
                    Add(node, "max", "최소 " + min + "가 최대 " + max + "보다 크다.");
            }

            foreach (var node in Nodes.Where(n => n.TypeId == "flow.chance"))
                if (int.TryParse(node.GetText("percent"), out var percent) && percent > 100) Add(node, "percent", "확률 " + percent + "는 0~100%다.");
            foreach (var node in Nodes.Where(n => n.TypeId == "flow.call" || n.TypeId == "flow.repeat"))
            {
                var target = node.GetText("workflow").Trim();
                if (target.Length > 0 && (string.Equals(target, Id, StringComparison.OrdinalIgnoreCase) || string.Equals(target, Name, StringComparison.OrdinalIgnoreCase)))
                    Add(node, "workflow", "자기 자신(" + target + ")을 부른다. 호출은 " + WorkflowEngine.MaxCallDepth + "단계에서 멈춘다.");
                if (node.GetText("args").Trim().Length > 0) AddAll(node, "args", ArgumentList.Find("노드 " + node.Id + " 넘길 값", node.GetText("args"), catalog));
                if (node.TypeId != "flow.repeat") continue;
                AddAll(node, "items", ValueTemplate.Find("노드 " + node.Id + " 돌 값", node.GetText("items"), catalog));
                var index = node.GetText("index").Trim().TrimStart('$');
                if (index.Length > 0 && !RunVariables.IsValidName(index)) Add(node, "index", "차례 변수 이름 '" + index + "'이 틀렸다.");
                if (node.GetText("while").Trim().Length > 0 || node.GetText("match").Trim().Length > 0)
                    AddAll(node, "while", ConditionList.Find("노드 " + node.Id + " 조건", node.GetText("while"), node.GetText("match"), catalog));
                else if (node.GetText("count").Trim() == "0" && node.GetText("items").Trim().Length == 0) Add(node, "while", "횟수가 0이면 돌 때마다 볼 조건(while)을 적는다.");
            }

            return problems;
        }

        /// <summary>쓰기 노드의 값 칸에 적은 고정 값이 항목에 들어가는지, 쉼표 값의 수가 항목 수와 맞는지.</summary>
        private static IEnumerable<TagProblem> FindWrongValues(NodeModel node, TagCatalog catalog)
        {
            var where = "노드 " + node.Id + " 값";
            var (tag, item, value) = (node.GetText("tag"), node.GetText("item"), node.GetText("value"));
            if (NameTemplate.HasVariables(item)) yield break;
            if (WriteValueCheck.OfItem(tag, item, value, catalog) is string error) yield return new TagProblem(where, error);
            if (item.Trim().Length > 0) yield break;
            foreach (var (message, lines) in WriteValueCheck.OfBlock(tag, value, catalog))
            {
                var writes = node.GetText("writes").Trim();
                yield return new TagProblem(where, message, fix: lines is null ? null : new TagFix("항목별 줄로 바꾸기", "쉼표 값을 쓸 값 목록의 줄로 옮긴다(항목 = 값)", new Dictionary<string, string>
                {
                    ["value"] = string.Empty,
                    ["writes"] = WriteList.Format(lines) + (writes.Length == 0 ? string.Empty : "\n" + writes),
                }));
            }
        }

        public string NewNodeId(string typeId)
        {
            var prefix = typeId.Contains(".") ? typeId.Substring(typeId.LastIndexOf('.') + 1) : typeId;
            for (var i = 1; ; i++)
            {
                var id = prefix + i.ToString(CultureInfo.InvariantCulture);
                if (FindNode(id) is null) return id;
            }
        }

        public string NewEdgeId()
        {
            for (var i = 1; ; i++)
            {
                var id = "e" + i.ToString(CultureInfo.InvariantCulture);
                if (Edges.All(e => e.Id != id)) return id;
            }
        }

        /// <summary>새 노드를 기본 속성 값으로 만든다.</summary>
        public NodeModel AddNode(NodeTypeInfo type, double x, double y)
        {
            var node = new NodeModel(NewNodeId(type.TypeId), type.TypeId) { X = x, Y = y };
            foreach (var property in type.Properties.Where(p => p.DefaultValue != null)) node.SetText(property, property.DefaultValue);
            Nodes.Add(node);
            return node;
        }

        /// <summary>
        /// 다른 노드(이 워크플로우나 다른 워크플로우의)를 복사해 넣는다. 새 id를 받고, 겹치지 않게 비켜 놓는다.
        /// </summary>
        public NodeModel PasteNode(NodeModel source, double x, double y)
        {
            if (source is null) throw new ArgumentNullException(nameof(source));
            while (Nodes.Any(n => Math.Abs(n.X - x) < 20 && Math.Abs(n.Y - y) < 20))
            {
                x += 30;
                y += 30;
            }

            var node = source.CloneAs(NewNodeId(source.TypeId));
            node.X = x;
            node.Y = y;
            Nodes.Add(node);
            return node;
        }

        /// <summary>지금 내용을 파일과 같은 모양(JSON)으로 적어 둔다. 되돌리기에 쓴다.</summary>
        public byte[] Snapshot()
        {
            var written = new WorkflowDocumentCodec().Write(ToDefinition());
            if (!written.IsSuccess)
                throw new InvalidDataException("워크플로우를 적어 두지 못했다: " +
                                               string.Join(" / ", written.Diagnostics.Select(d => d.Code + " " + d.Message)));
            return written.Utf8Json.ToArray();
        }

        /// <summary><see cref="Snapshot"/>으로 적어 둔 내용으로 이 객체를 되돌린다(같은 객체를 쓰는 화면이 그대로 따라온다).</summary>
        public void Restore(byte[] snapshot)
        {
            var read = new WorkflowDocumentCodec().Read(snapshot);
            if (!read.IsSuccess || read.Definition is null)
                throw new InvalidDataException("적어 둔 워크플로우를 읽지 못했다: " +
                                               string.Join(" / ", read.Diagnostics.Select(d => d.Code + " " + d.Message)));
            var other = FromDefinition(read.Definition);
            Id = other.Id;
            Name = other.Name;
            Description = other.Description;
            Trigger = other.Trigger;
            _definitionExtensions = other._definitionExtensions;
            _metadataExtensions = other._metadataExtensions;
            _graphExtensions = other._graphExtensions;
            _editorExtensions = other._editorExtensions;
            Nodes.Clear();
            Nodes.AddRange(other.Nodes);
            Edges.Clear();
            Edges.AddRange(other.Edges);
        }

        public void RemoveNode(string id)
        {
            Nodes.RemoveAll(n => n.Id == id);
            Edges.RemoveAll(e => e.FromNode == id || e.ToNode == id);
        }

        /// <summary>위치가 없으면 연결 깊이에 따라 왼쪽에서 오른쪽으로 놓는다.</summary>
        public void Layout()
        {
            if (Nodes.Count == 0) return;
            var depth = Nodes.ToDictionary(n => n.Id, _ => 0, StringComparer.Ordinal);
            for (var pass = 0; pass < Nodes.Count; pass++)
            {
                var changed = false;
                foreach (var edge in Edges)
                {
                    if (!depth.TryGetValue(edge.FromNode, out var from) || !depth.ContainsKey(edge.ToNode)) continue;
                    if (depth[edge.ToNode] < from + 1)
                    {
                        depth[edge.ToNode] = from + 1;
                        changed = true;
                    }
                }

                if (!changed) break;
            }

            // 열마다 들어오는 연결의 자리(앞 노드의 줄 + 포트 순서)로 줄을 세우고, 가장 긴 열을 기준으로 가운데에 놓는다.
            var columns = Nodes.GroupBy(n => depth[n.Id]).OrderBy(g => g.Key).ToList();
            var tallest = columns.Max(c => c.Count());
            var rows = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var column in columns)
            {
                var ordered = column
                    .Select((node, index) => (Node: node, Key: IncomingRow(node, rows) ?? index))
                    .OrderBy(x => x.Key)
                    .Select(x => x.Node)
                    .ToList();
                var offset = (tallest - ordered.Count) / 2.0;
                for (var i = 0; i < ordered.Count; i++)
                {
                    var node = ordered[i];
                    rows[node.Id] = offset + i;
                    node.X = LayoutMargin + column.Key * LayoutColumnStep;
                    node.Y = LayoutMargin + (offset + i) * LayoutRowStep;
                }
            }
        }

        /// <summary>자동 배치 간격. 화면의 노드 카드(210×96)에 맞춘다.</summary>
        public const double LayoutColumnStep = 270;

        public const double LayoutRowStep = 124;

        public const double LayoutMargin = 40;

        private double? IncomingRow(NodeModel node, IReadOnlyDictionary<string, double> placed)
        {
            var keys = new List<double>();
            foreach (var edge in Edges.Where(e => e.ToNode == node.Id))
            {
                if (!placed.TryGetValue(edge.FromNode, out var parentRow)) continue;
                var ports = FindNode(edge.FromNode)?.OutputPorts.ToList() ?? new List<string>();
                var index = Math.Max(0, ports.IndexOf(edge.FromPort));
                keys.Add(parentRow + (index + 1.0) / (ports.Count + 1) - 0.5);
            }

            return keys.Count == 0 ? (double?)null : keys.Average();
        }

        private static IReadOnlyList<WorkflowPortDefinition> Ports(NodeModel node)
        {
            var type = node.Type;
            if (type is null) return node.OriginalPorts;
            var ports = new List<WorkflowPortDefinition>
            {
                new WorkflowPortDefinition(EmulatorNodeTypes.InputPort, PortDirection.Input, null, JsonValues.Empty),
            };
            ports.AddRange(type.OutputPorts.Select(p => new WorkflowPortDefinition(p, PortDirection.Output, null, JsonValues.Empty)));
            return ports;
        }
    }
}
