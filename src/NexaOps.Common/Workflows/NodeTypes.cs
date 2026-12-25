using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NexaFramework.Workflow.Definitions;
using NexaFramework.Workflow.Nodes;

namespace NexaOps.Common.Workflows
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
        /// <summary>태그(블록 이름이나 IOName). 글자처럼 저장하고, 편집 화면이 고르는 목록을 보인다.</summary>
        Tag,
        /// <summary>블록의 항목. 어느 태그 칸의 항목인지는 <see cref="NodePropertyInfo.TagProperty"/>.</summary>
        Item,
        /// <summary>함께 볼 조건 목록(ConditionList).</summary>
        Conditions,
        /// <summary>쓸 값 목록(WriteList). 한 줄에 하나.</summary>
        Writes,
        /// <summary>변수로 읽을 값 목록(ReadList). 한 줄에 하나.</summary>
        Reads,
        /// <summary>부르기 전에 정할 변수 목록(ArgumentList). 한 줄에 하나.</summary>
        Args,
    }

    /// <summary>노드 속성 하나의 설명. 편집 화면이 이것으로 입력 칸을 만든다.</summary>
    public sealed class NodePropertyInfo
    {
        public NodePropertyInfo(string name, string displayName, NodePropertyKind kind, bool required, string? defaultValue = null, string? tagProperty = null)
        {
            TagProperty = tagProperty;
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

        /// <summary>항목 속성이면 그 항목이 든 블록을 적는 속성 이름(item → tag, fromItem → fromTag).</summary>
        public string? TagProperty { get; }
    }

    /// <summary>제품이 제공하는 노드 종류 하나.</summary>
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

    /// <summary>노드 설명으로 NexaFramework.Workflow의 노드 카탈로그를 만든다.</summary>
    public static class NodeCatalogs
    {
        /// <summary>모든 노드의 입력 포트.</summary>
        public const string InputPort = "in";

        public static INodeCatalog Build(IEnumerable<NodeTypeInfo> types)
        {
            var builder = new NodeCatalogBuilder();
            foreach (var type in types)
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
                        foreach (var match in new[] { "all", "any" }) w.WriteStringValue(match);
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

}
