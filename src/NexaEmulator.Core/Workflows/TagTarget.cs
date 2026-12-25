using System;
using System.Collections.Generic;
using System.Linq;
using NexaEmulator.Tags;
using NexaOps.Common.Workflows;

namespace NexaEmulator.Workflows
{
    /// <summary>태그 표에서 고른 항목을 넣을 수 있는 곳: 고른 노드의 태그 칸, 함께 볼 조건.</summary>
    public sealed class TagTarget
    {
        private readonly Func<PlcBlock, PlcItem, string, string?>? _apply;

        private TagTarget(string text, string where, Func<PlcBlock, PlcItem, string, string?>? apply = null)
        {
            Text = text;
            Where = where;
            _apply = apply;
        }

        /// <summary>메뉴 글. 예: 고른 노드의 태그로.</summary>
        public string Text { get; }

        /// <summary>넣을 곳의 이름. 넣을 수 없으면 그 이유.</summary>
        public string Where { get; }

        public bool CanApply => _apply != null;

        /// <summary>항목을 넣고 무엇을 했는지 돌려준다. 이미 그대로라 바뀐 것이 없으면 null.</summary>
        /// <param name="value">조건에 적을 값(항목의 지금 값).</param>
        /// <exception cref="FormatException">글로 적을 수 없다. 아무것도 바꾸지 않았다.</exception>
        public string? Apply(PlcBlock block, PlcItem item, string value)
        {
            if (_apply is null) throw new InvalidOperationException(Text + ": " + Where);
            return _apply(block, item, value);
        }

        /// <param name="workflow">편집기에 연 워크플로우. 없으면 null.</param>
        /// <param name="node">고른 노드. 없으면 null.</param>
        public static IReadOnlyList<TagTarget> Of(WorkflowModel? workflow, NodeModel? node)
        {
            const string tagText = "고른 노드의 태그로";
            const string alsoText = "고른 노드의 함께 볼 조건에 더하기";
            const string triggerText = "트리거의 함께 볼 조건에 더하기";
            if (workflow is null) return new[] { tagText, alsoText, triggerText }.Select(t => new TagTarget(t, "연 워크플로우 없음")).ToList();

            var targets = new List<TagTarget>();
            var name = node is null ? "고른 노드 없음" : string.IsNullOrWhiteSpace(node.Label) ? node.Id : node.Label!;
            var properties = node?.Type?.Properties ?? Array.Empty<NodePropertyInfo>();
            foreach (var tag in properties.Where(p => p.Kind == NodePropertyKind.Tag))
                targets.Add(new TagTarget("고른 노드의 " + Short(tag) + "로", name, (block, item, _) => SetTag(node!, name, tag, block, item)));
            if (targets.Count == 0) targets.Add(new TagTarget(tagText, node is null ? name : name + "에는 태그 칸이 없음"));

            var conditions = properties.FirstOrDefault(p => p.Kind == NodePropertyKind.Conditions);
            targets.Add(conditions is null
                ? new TagTarget(alsoText, node is null ? name : name + "에는 조건 칸이 없음")
                : new TagTarget("고른 노드의 " + Short(conditions) + "에 더하기", name, (block, item, value) =>
                {
                    var text = node!.GetText(conditions.Name);
                    var added = AddCondition(text, block, item, value, out var line);
                    if (added is null) return null;
                    node.SetText(conditions, added);
                    return name + "의 " + Short(conditions) + "에 더했다: " + line;
                }));

            var trigger = workflow.Trigger;
            targets.Add(trigger.Kind != TriggerKind.Write
                ? new TagTarget(triggerText, "쓰기 트리거가 아님")
                : new TagTarget(triggerText, trigger.Tag ?? string.Empty, (block, item, value) =>
                {
                    var added = AddCondition(trigger.Also, block, item, value, out var line);
                    if (added is null) return null;
                    var changed = trigger.Clone();
                    changed.Also = added;
                    workflow.Trigger = changed;
                    return "트리거의 함께 볼 조건에 더했다: " + line;
                }));
            return targets;
        }

        private static string? SetTag(NodeModel node, string name, NodePropertyInfo tag, PlcBlock block, PlcItem item)
        {
            var itemProperty = node.Type!.Properties.FirstOrDefault(p => p.TagProperty == tag.Name);
            // 목록으로 쓰고 읽는 노드의 태그는 목록 줄들의 블록이다. 항목까지 채우면 쓸 항목이 하나 더 생긴다.
            var usesList = node.Type.Properties.Any(p => (p.Kind == NodePropertyKind.Writes || p.Kind == NodePropertyKind.Reads) && node.GetText(p.Name).Trim().Length > 0);
            var setItem = itemProperty != null && !(usesList && node.GetText(itemProperty.Name).Trim().Length == 0);
            if (node.GetText(tag.Name) == block.Name && (!setItem || node.GetText(itemProperty!.Name) == item.Name)) return null;
            node.SetText(tag, block.Name);
            if (setItem) node.SetText(itemProperty!, item.Name);
            return name + "의 " + Short(tag) + "를 바꿨다: " + block.Name + (setItem ? "." + item.Name : " (항목은 목록에 적은 그대로)");
        }

        /// <summary>조건 글의 끝에 "블록.항목 = 값"을 더한다. 같은 조건이 이미 있으면 null.</summary>
        private static string? AddCondition(string? text, PlcBlock block, PlcItem item, string value, out string line)
        {
            var lines = ListText.Parse(ListKind.Conditions, text).ToList();
            var added = new ListLine(block.Name, item.Name, value.Trim());
            line = ListText.Format(ListKind.Conditions, new[] { added });
            if (lines.Any(l => l.SameAs(added))) return null;
            if (ListText.Problem(ListKind.Conditions, added) is string problem) throw new FormatException(problem);
            lines.Add(added);
            return ListText.Format(ListKind.Conditions, lines, text);
        }

        /// <summary>속성 이름에서 괄호 안의 설명을 뺀 것. 예: 태그(블록) → 태그.</summary>
        private static string Short(NodePropertyInfo property) => property.DisplayName.Split('(')[0];
    }
}
