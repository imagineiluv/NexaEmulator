using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NexaFramework.Workflow.Definitions;
using NexaFramework.Workflow.Nodes;
using NexaFramework.Workflow.Runtime;
using NexaEmulator.Runtime;

namespace NexaEmulator.Workflows
{
    public enum NodePropertyKind
    {
        /// <summary>글자(JSON 문자열로 저장).</summary>
        Text,
        /// <summary>0 이상의 정수(JSON 숫자로 저장).</summary>
        Integer,
        /// <summary>비교 연산자(eq, ne, gt, ge, lt, le).</summary>
        Operator,
        /// <summary>조건 묶기(all 모두, any 하나라도). 비우면 all.</summary>
        Match,
    }

    /// <summary>노드 속성 하나의 설명. 편집 화면이 이것으로 입력 칸을 만든다.</summary>
    public sealed class NodePropertyInfo
    {
        public NodePropertyInfo(string name, string displayName, NodePropertyKind kind, bool required, string? defaultValue = null)
        {
            Name = name;
            DisplayName = displayName;
            Kind = kind;
            Required = required;
            DefaultValue = defaultValue;
        }

        public string Name { get; }

        public string DisplayName { get; }

        public NodePropertyKind Kind { get; }

        public bool Required { get; }

        public string? DefaultValue { get; }
    }

    /// <summary>에뮬레이터가 제공하는 노드 종류 하나.</summary>
    public sealed class NodeTypeInfo
    {
        public NodeTypeInfo(string typeId, string displayName, string description, Type implementation, string[] outputPorts, NodePropertyInfo[] properties)
        {
            TypeId = typeId;
            DisplayName = displayName;
            Description = description;
            Implementation = implementation;
            OutputPorts = outputPorts;
            Properties = properties;
        }

        public string TypeId { get; }

        public string DisplayName { get; }

        public string Description { get; }

        public Type Implementation { get; }

        /// <summary>출력 포트. 입력 포트는 모두 "in" 하나다.</summary>
        public IReadOnlyList<string> OutputPorts { get; }

        public IReadOnlyList<NodePropertyInfo> Properties { get; }

        public override string ToString() => DisplayName + " (" + TypeId + ")";
    }

    /// <summary>에뮬레이터 노드 목록과 NexaFramework.Workflow 노드 카탈로그.</summary>
    public static class EmulatorNodeTypes
    {
        public const string InputPort = "in";

        private static readonly NodePropertyInfo Tag = new NodePropertyInfo("tag", "태그(IOName 또는 블록)", NodePropertyKind.Text, true);
        private static readonly NodePropertyInfo Item = new NodePropertyInfo("item", "항목(하나뿐이면 비워도 됨)", NodePropertyKind.Text, false);
        private static readonly NodePropertyInfo Op = new NodePropertyInfo("op", "비교", NodePropertyKind.Operator, true, "eq");
        private static readonly NodePropertyInfo Value = new NodePropertyInfo("value", "값({태그.항목}은 그 값)", NodePropertyKind.Text, true);
        private static readonly NodePropertyInfo Also = new NodePropertyInfo("also", "함께 볼 조건(;로 나눔. 예: EQ_STATUS.MODE = 1; EQ_SIGNAL.READY ≠ 0)", NodePropertyKind.Text, false);
        private static readonly NodePropertyInfo Match = new NodePropertyInfo("match", "조건 묶기(모두 또는 하나라도)", NodePropertyKind.Match, false);

        public static IReadOnlyList<NodeTypeInfo> All { get; } = new[]
        {
            new NodeTypeInfo("plc.write", "값 쓰기", "항목에 값을 쓴다. 항목을 비우면 블록 전체에 쉼표로 이은 값을 항목 순서대로 쓴다. 값을 비우면 빈 글자를 쓴다(글자 항목 지우기). " +
                "값에 {태그.항목}을 넣으면 그 항목의 지금 값으로, {태그.항목+1}은 1을 더한 값으로 바뀐다. {태그.항목+1%}는 항목 폭을 넘으면 돌아간다(65535+1은 0). 중괄호 글자는 {{ }}.",
                typeof(PlcWriteNode), new[] { "out" },
                new[] { Tag, new NodePropertyInfo("item", "항목(비우면 블록 전체)", NodePropertyKind.Text, false),
                    new NodePropertyInfo("value", "값(비우면 빈 글자, {태그.항목}은 그 값)", NodePropertyKind.Text, false) }),
            new NodeTypeInfo("plc.wait", "값 기다리기", "항목 값이 조건을 만족할 때까지 기다린다. 시간이 지나면 timeout 포트로 나간다. " +
                "함께 볼 조건을 적으면 그 조건들과 묶어서(모두 또는 하나라도) 같은 순간에 만족할 때까지 기다린다.",
                typeof(PlcWaitNode), new[] { "matched", "timeout" },
                new[] { Tag, Item, Op, Value, new NodePropertyInfo("timeoutMs", "제한 시간(ms)", NodePropertyKind.Integer, true, "5000"), Also, Match }),
            new NodeTypeInfo("plc.check", "값 확인", "항목 값을 한 번 보고 조건에 따라 true 또는 false 포트로 나간다. " +
                "함께 볼 조건을 적으면 그 조건들과 묶어서(모두 또는 하나라도) 본다.",
                typeof(PlcCheckNode), new[] { "true", "false" },
                new[] { Tag, Item, Op, Value, Also, Match }),
            new NodeTypeInfo("plc.copy", "값 복사", "읽을 항목의 지금 값을 쓸 항목에 그대로 쓴다. 클라이언트가 쓴 ID를 다른 항목으로 되돌려 줄 때 쓴다.",
                typeof(PlcCopyNode), new[] { "out" },
                new[]
                {
                    new NodePropertyInfo("fromTag", "읽을 태그", NodePropertyKind.Text, true),
                    new NodePropertyInfo("fromItem", "읽을 항목(하나뿐이면 비워도 됨)", NodePropertyKind.Text, false),
                    new NodePropertyInfo("tag", "쓸 태그", NodePropertyKind.Text, true),
                    new NodePropertyInfo("item", "쓸 항목(하나뿐이면 비워도 됨)", NodePropertyKind.Text, false),
                }),
            new NodeTypeInfo("delay", "기다리기", "정한 시간만큼 기다린다.",
                typeof(DelayNode), new[] { "out" },
                new[] { new NodePropertyInfo("ms", "시간(ms)", NodePropertyKind.Integer, true, "500") }),
            new NodeTypeInfo("log", "기록", "진행 기록에 글을 남긴다.",
                typeof(LogNode), new[] { "out" },
                new[] { new NodePropertyInfo("message", "내용({태그.항목}은 그 값)", NodePropertyKind.Text, true) }),
        };

        private static readonly Lazy<INodeCatalog> LazyCatalog = new Lazy<INodeCatalog>(BuildCatalog);

        public static INodeCatalog Catalog => LazyCatalog.Value;

        public static NodeTypeInfo? Find(string? typeId) =>
            All.FirstOrDefault(t => string.Equals(t.TypeId, typeId, StringComparison.Ordinal));

        private static INodeCatalog BuildCatalog()
        {
            var builder = new NodeCatalogBuilder();
            foreach (var type in All)
            {
                var ports = new List<NodePortDescriptor> { new NodePortDescriptor(InputPort, PortDirection.Input, "입력", null) };
                ports.AddRange(type.OutputPorts.Select(p => new NodePortDescriptor(p, PortDirection.Output, p, null)));
                builder.Add(new NodeDescriptor(type.TypeId, type.Implementation, ports, Schema(type)));
            }

            return builder.Build();
        }

        private static JsonElement Schema(NodeTypeInfo type) => JsonValues.Build(w =>
        {
            w.WriteStartObject();
            w.WriteString("type", "object");
            w.WritePropertyName("properties");
            w.WriteStartObject();
            foreach (var property in type.Properties)
            {
                w.WritePropertyName(property.Name);
                w.WriteStartObject();
                switch (property.Kind)
                {
                    case NodePropertyKind.Integer:
                        w.WriteString("type", "integer");
                        w.WriteNumber("minimum", 0);
                        break;
                    case NodePropertyKind.Operator:
                        w.WritePropertyName("enum");
                        w.WriteStartArray();
                        foreach (var op in Condition.Operators) w.WriteStringValue(op);
                        w.WriteEndArray();
                        break;
                    case NodePropertyKind.Match:
                        w.WritePropertyName("enum");
                        w.WriteStartArray();
                        foreach (var match in ConditionList.Matches) w.WriteStringValue(match);
                        w.WriteEndArray();
                        break;
                    default:
                        // value는 글자·숫자·참거짓을 모두 받는다.
                        if (property.Name != "value") w.WriteString("type", "string");
                        break;
                }

                w.WriteEndObject();
            }

            w.WriteEndObject();
            w.WritePropertyName("required");
            w.WriteStartArray();
            foreach (var property in type.Properties.Where(p => p.Required)) w.WriteStringValue(property.Name);
            w.WriteEndArray();
            w.WriteBoolean("additionalProperties", false);
            w.WriteEndObject();
        });
    }

    /// <summary>실행 하나의 정보. 노드가 장치에 접근하고 진행을 알리는 통로.</summary>
    internal sealed class RunContext
    {
        private readonly Action<RunEvent> _sink;

        public RunContext(int runId, string workflowId, string workflowName, PlcDevice device, Action<RunEvent> sink)
        {
            RunId = runId;
            WorkflowId = workflowId;
            WorkflowName = workflowName;
            Device = device;
            _sink = sink;
        }

        public int RunId { get; }

        public string WorkflowId { get; }

        public string WorkflowName { get; }

        public PlcDevice Device { get; }

        public void Emit(RunEventKind kind, string? nodeId, string? status, string message) =>
            _sink(new RunEvent(RunId, Device.Name, WorkflowId, WorkflowName, kind, nodeId, status, message, DateTimeOffset.Now));
    }

    internal sealed class EmulatorScopeFactory : IWorkflowRunScopeFactory
    {
        private readonly RunContext _run;

        public EmulatorScopeFactory(RunContext run)
        {
            _run = run;
        }

        public IWorkflowRunScope CreateScope() => new Scope(_run);

        private sealed class Scope : IWorkflowRunScope
        {
            private readonly RunContext _run;

            public Scope(RunContext run)
            {
                _run = run;
            }

            public IWorkflowNode Create(NodeActivationMetadata activation)
            {
                var type = activation.ImplementationType;
                if (type == typeof(PlcWriteNode)) return new PlcWriteNode(_run);
                if (type == typeof(PlcWaitNode)) return new PlcWaitNode(_run);
                if (type == typeof(PlcCheckNode)) return new PlcCheckNode(_run);
                if (type == typeof(PlcCopyNode)) return new PlcCopyNode(_run);
                if (type == typeof(DelayNode)) return new DelayNode(_run);
                if (type == typeof(LogNode)) return new LogNode(_run);
                throw new InvalidOperationException("에뮬레이터가 만들 수 없는 노드 형식이다: " + type);
            }

            public ValueTask DisposeAsync() => default;
        }
    }

    /// <summary>시작·끝을 진행 기록에 남기고, 예외를 노드 실패로 바꾼다.</summary>
    internal abstract class EmulatorNode : IWorkflowNode
    {
        protected EmulatorNode(RunContext run)
        {
            Run = run;
        }

        protected RunContext Run { get; }

        public async ValueTask<WorkflowNodeResult> ExecuteAsync(WorkflowNodeContext context, CancellationToken cancellationToken)
        {
            Run.Emit(RunEventKind.NodeStarted, context.NodeId, null, context.NodeTypeId);
            try
            {
                var (port, message) = await ExecuteCoreAsync(context, cancellationToken).ConfigureAwait(false);
                Run.Emit(RunEventKind.NodeFinished, context.NodeId, port ?? "out", message);
                return port is null
                    ? new WorkflowNodeResult(WorkflowNodeStatus.Succeeded)
                    : new WorkflowNodeResult(WorkflowNodeStatus.Succeeded, null, new[] { port });
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Run.Emit(RunEventKind.NodeFinished, context.NodeId, "취소", "실행이 취소됐다.");
                throw;
            }
            catch (Exception ex)
            {
                Run.Emit(RunEventKind.NodeFinished, context.NodeId, "실패", ex.Message);
                return WorkflowNodeResult.Failed(ex.Message);
            }
        }

        /// <summary>고른 출력 포트(출력이 하나뿐이면 null)와 기록할 글.</summary>
        protected abstract Task<(string? Port, string Message)> ExecuteCoreAsync(WorkflowNodeContext context, CancellationToken cancellationToken);

        protected static string Text(WorkflowNodeContext context, string name, string? fallback = null)
        {
            if (context.Properties.TryGetValue(name, out var value)) return Condition.ToText(value);
            if (fallback != null) return fallback;
            throw new InvalidOperationException("노드 " + context.NodeId + "에 속성 '" + name + "'이 없다.");
        }

        protected static string? OptionalText(WorkflowNodeContext context, string name)
        {
            if (!context.Properties.TryGetValue(name, out var value)) return null;
            var text = Condition.ToText(value);
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }

        /// <summary>값 글의 자리표시({태그.항목}, {태그.항목+1})를 지금 값으로 바꾼다(<see cref="ValueTemplate"/>).</summary>
        protected string Expand(string text) => ValueTemplate.Expand(text, Run.Device);

        /// <summary>기록에 쓸 값. 자리표시를 바꿨으면 원래 글을 괄호에 붙인다.</summary>
        protected static string Shown(string value, string template) =>
            (value.Length == 0 ? "(빈 값)" : value) + (value == template ? string.Empty : " (" + template + ")");

        /// <summary>기록에 쓸 "태그.항목"(항목을 비웠으면 태그만).</summary>
        protected static string Target(string tag, string? item) => item is null ? tag : tag + "." + item;

        protected static int Integer(WorkflowNodeContext context, string name)
        {
            var text = Text(context, name);
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < 0)
                throw new InvalidOperationException("노드 " + context.NodeId + "의 " + name + " '" + text + "'는 0 이상의 정수가 아니다.");
            return value;
        }
    }

    internal sealed class PlcWriteNode : EmulatorNode
    {
        public PlcWriteNode(RunContext run) : base(run)
        {
        }

        protected override Task<(string? Port, string Message)> ExecuteCoreAsync(WorkflowNodeContext context, CancellationToken cancellationToken)
        {
            var tag = Text(context, "tag");
            var item = OptionalText(context, "item");
            var template = OptionalText(context, "value") ?? string.Empty;
            var value = Expand(template);
            var shown = Shown(value, template);
            var block = Run.Device.RequireBlock(tag);
            if (item is null)
            {
                Run.Device.WriteBlock(block, value);
                return Task.FromResult<(string?, string)>((null, block.Name + " ← " + shown));
            }

            Run.Device.WriteItem(block, PlcDevice.RequireItem(block, item), value);
            return Task.FromResult<(string?, string)>((null, tag + "." + item + " ← " + shown));
        }
    }

    internal sealed class PlcCheckNode : EmulatorNode
    {
        public PlcCheckNode(RunContext run) : base(run)
        {
        }

        protected override Task<(string? Port, string Message)> ExecuteCoreAsync(WorkflowNodeContext context, CancellationToken cancellationToken)
        {
            var tag = Text(context, "tag");
            var item = OptionalText(context, "item");
            var op = Text(context, "op", "eq");
            var expected = Expand(Text(context, "value"));
            var also = OptionalText(context, "also");
            if (also != null)
            {
                var match = OptionalText(context, "match");
                var conditions = new List<TagCondition> { new TagCondition(tag, item, op, expected) };
                conditions.AddRange(ConditionList.Expand(ConditionList.Parse(also), Run.Device));
                var (all, text) = ConditionList.Evaluate(conditions, match, Run.Device);
                return Task.FromResult<(string?, string)>((all ? "true" : "false",
                    text + " → " + ConditionList.DescribeMatch(match) + " " + (all ? "참" : "거짓")));
            }

            var actual = Run.Device.ReadItem(tag, item);
            var result = Condition.Evaluate(actual, op, expected);
            return Task.FromResult<(string?, string)>((result ? "true" : "false",
                Target(tag, item) + " = " + actual + " (" + Condition.Describe(op) + " " + expected + " → " + (result ? "참" : "거짓") + ")"));
        }
    }

    internal sealed class PlcCopyNode : EmulatorNode
    {
        public PlcCopyNode(RunContext run) : base(run)
        {
        }

        protected override Task<(string? Port, string Message)> ExecuteCoreAsync(WorkflowNodeContext context, CancellationToken cancellationToken)
        {
            var fromTag = Text(context, "fromTag");
            var fromItem = OptionalText(context, "fromItem");
            var tag = Text(context, "tag");
            var item = OptionalText(context, "item");
            var device = Run.Device;
            var source = device.RequireBlock(fromTag);
            var block = device.RequireBlock(tag);

            // 같은 모양(표현·점수·배율)끼리는 워드를 그대로 옮긴다. 글자로 옮기면 DBL의 "4464.10"처럼 다시 쓸 때 바뀌는 값이 있다.
            var value = device.CopyItem(source, PlcDevice.RequireItem(source, fromItem), block, PlcDevice.RequireItem(block, item));
            return Task.FromResult<(string?, string)>((null, Target(tag, item) + " ← " + Target(fromTag, fromItem) + " (" + value + ")"));
        }
    }

    internal sealed class PlcWaitNode : EmulatorNode
    {
        public PlcWaitNode(RunContext run) : base(run)
        {
        }

        protected override async Task<(string? Port, string Message)> ExecuteCoreAsync(WorkflowNodeContext context, CancellationToken cancellationToken)
        {
            var tag = Text(context, "tag");
            var itemName = OptionalText(context, "item");
            var op = Text(context, "op", "eq");
            var expected = Expand(Text(context, "value")); // 기다리기 시작할 때 한 번 바꾼다
            var timeout = Integer(context, "timeoutMs");
            var device = Run.Device;
            var block = device.RequireBlock(tag);
            var item = PlcDevice.RequireItem(block, itemName);
            Condition.Normalize(op);

            // 함께 볼 조건이 있으면 그 블록들도 지켜보고, 묶은 조건이 같은 순간에 맞을 때 끝낸다.
            var also = OptionalText(context, "also");
            if (also != null) return await WaitAllAsync(tag, itemName, op, expected, also, OptionalText(context, "match"), timeout, cancellationToken).ConfigureAwait(false);

            var matched = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Check()
            {
                try
                {
                    var actual = device.ReadItem(block, item);
                    if (Condition.Evaluate(actual, op, expected)) matched.TrySetResult(actual);
                }
                catch (Exception ex)
                {
                    matched.TrySetException(ex);
                }
            }

            EventHandler<BlockWrittenEventArgs> handler = (s, e) =>
            {
                if (ReferenceEquals(e.Block, block)) Check();
            };

            device.BlockWritten += handler;
            try
            {
                Check();
                using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var delay = Task.Delay(timeout, timer.Token);
                var done = await Task.WhenAny(matched.Task, delay).ConfigureAwait(false);
                timer.Cancel();
                cancellationToken.ThrowIfCancellationRequested();
                var condition = Target(tag, itemName) + " " + Condition.Describe(op) + " " + expected;
                if (done == matched.Task) return ("matched", condition + " (값 " + await matched.Task.ConfigureAwait(false) + ")");
                return ("timeout", condition + " 를 " + timeout + "ms 동안 기다렸지만 오지 않았다(지금 값 " + device.ReadItem(block, item) + ").");
            }
            finally
            {
                device.BlockWritten -= handler;
            }
        }

        private async Task<(string? Port, string Message)> WaitAllAsync(string tag, string? item, string op, string expected, string also, string? match, int timeout,
            CancellationToken cancellationToken)
        {
            var device = Run.Device;
            var conditions = new List<TagCondition> { new TagCondition(tag, item, op, expected) };
            conditions.AddRange(ConditionList.Expand(ConditionList.Parse(also), device)); // 기다리기 시작할 때 한 번 바꾼다
            foreach (var condition in conditions) PlcDevice.RequireItem(device.RequireBlock(condition.Tag), condition.Item);
            var blocks = ConditionList.Blocks(conditions, device.Catalog);
            var joined = ConditionList.DescribeMatch(match);

            var matched = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Check()
            {
                try
                {
                    var (result, text) = ConditionList.Evaluate(conditions, match, device);
                    if (result) matched.TrySetResult(text);
                }
                catch (Exception ex)
                {
                    matched.TrySetException(ex);
                }
            }

            EventHandler<BlockWrittenEventArgs> handler = (s, e) =>
            {
                if (blocks.Contains(e.Block)) Check();
            };

            device.BlockWritten += handler;
            try
            {
                Check();
                using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var delay = Task.Delay(timeout, timer.Token);
                var done = await Task.WhenAny(matched.Task, delay).ConfigureAwait(false);
                timer.Cancel();
                cancellationToken.ThrowIfCancellationRequested();
                if (done == matched.Task) return ("matched", await matched.Task.ConfigureAwait(false) + " → " + joined + " 참");
                return ("timeout", "조건(" + joined + ")을 " + timeout + "ms 동안 기다렸지만 오지 않았다. 지금: " + ConditionList.Evaluate(conditions, match, device).Text);
            }
            finally
            {
                device.BlockWritten -= handler;
            }
        }
    }

    internal sealed class DelayNode : EmulatorNode
    {
        public DelayNode(RunContext run) : base(run)
        {
        }

        protected override async Task<(string? Port, string Message)> ExecuteCoreAsync(WorkflowNodeContext context, CancellationToken cancellationToken)
        {
            var ms = Integer(context, "ms");
            await Task.Delay(ms, cancellationToken).ConfigureAwait(false);
            return (null, ms + "ms");
        }
    }

    internal sealed class LogNode : EmulatorNode
    {
        public LogNode(RunContext run) : base(run)
        {
        }

        protected override Task<(string? Port, string Message)> ExecuteCoreAsync(WorkflowNodeContext context, CancellationToken cancellationToken) =>
            Task.FromResult<(string?, string)>((null, Expand(Text(context, "message"))));
    }
}
