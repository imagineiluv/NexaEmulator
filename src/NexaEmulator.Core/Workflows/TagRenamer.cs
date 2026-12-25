using System;
using System.Collections.Generic;
using System.Linq;
using NexaEmulator.Tags;
using NexaOps.Common.Workflows;

namespace NexaEmulator.Workflows
{
    /// <summary>이름을 바꿔 글이 달라진 칸 하나.</summary>
    public sealed class NameChange
    {
        public NameChange(string where, string before, string after)
        {
            Where = where ?? throw new ArgumentNullException(nameof(where));
            Before = before ?? throw new ArgumentNullException(nameof(before));
            After = after ?? throw new ArgumentNullException(nameof(after));
        }

        /// <summary>노드와 칸. 예: 노드 reply · 태그.</summary>
        public string Where { get; }

        public string Before { get; }

        public string After { get; }

        public override string ToString() => Where + ": " + Before + " → " + After;
    }

    /// <summary>워크플로우의 모든 칸에서 태그·항목 이름을 바꾼다. 값의 자리표시, 조건, 목록 안의 이름까지 바꾸고 나머지 글은 그대로 둔다.</summary>
    public static class TagRenamer
    {
        /// <summary>모델의 이름을 바꾸고, 달라진 칸을 트리거·노드 순서로 돌려준다.</summary>
        public static IReadOnlyList<NameChange> Rewrite(WorkflowModel model, TagRename rename)
        {
            if (model is null) throw new ArgumentNullException(nameof(model));
            if (rename is null) throw new ArgumentNullException(nameof(rename));
            var changes = new List<NameChange>();
            var trigger = model.Trigger.Clone();
            string? Changed(string name, string? before, string? after)
            {
                if (before == after) return before;
                changes.Add(new NameChange("트리거 · " + name, before ?? string.Empty, after ?? string.Empty));
                return after;
            }

            var (tag, item) = Pair(trigger.Tag, trigger.Item, rename);
            var (value, also) = (Text("value", trigger.Value, null, rename), Text("also", trigger.Also, null, rename));
            trigger.Tag = Changed("태그", trigger.Tag, tag);
            trigger.Item = Changed("항목", trigger.Item, item);
            trigger.Value = Changed("값", trigger.Value, value);
            trigger.Also = Changed("함께 볼 조건", trigger.Also, also);
            if (changes.Count > 0) model.Trigger = trigger;

            foreach (var node in model.Nodes.Where(n => n.Type != null)) Rewrite(node, rename, changes);
            return changes;
        }

        private static void Rewrite(NodeModel node, TagRename rename, List<NameChange> changes)
        {
            // 목록 줄의 항목은 노드의 태그를 앞 이름으로 보고 바꾸므로, 새 글을 모두 만든 뒤에 넣는다.
            var nodeTag = node.GetText("tag");
            var texts = new List<(NodePropertyInfo Property, string Before, string After)>();
            foreach (var property in node.Type!.Properties)
            {
                var before = node.GetText(property.Name);
                string after;
                if (property.Kind == NodePropertyKind.Tag)
                    after = Pair(before, node.GetText(node.Type.Properties.FirstOrDefault(p => p.TagProperty == property.Name)?.Name ?? string.Empty), rename).Tag ?? string.Empty;
                else if (property.Kind == NodePropertyKind.Item)
                    after = Pair(node.GetText(property.TagProperty!), before, rename).Item ?? string.Empty;
                else if (property.Kind == NodePropertyKind.Integer || property.Kind == NodePropertyKind.Operator || property.Kind == NodePropertyKind.Match)
                    continue;
                else
                    after = Text(property.Name, before, nodeTag, rename)!;
                if (after != before) texts.Add((property, before, after));
            }

            foreach (var (property, before, after) in texts)
            {
                node.SetText(property, after);
                changes.Add(new NameChange("노드 " + node.Id + " · " + property.DisplayName.Split('(')[0], before, after));
            }
        }

        /// <summary>태그 칸과 항목 칸. 태그가 비면 바꿀 것이 없고, 항목이 비면 빈 채로 둔다.</summary>
        private static (string? Tag, string? Item) Pair(string? tag, string? item, TagRename rename)
        {
            if (string.IsNullOrWhiteSpace(tag)) return (tag, item);
            var (newTag, newItem) = rename(tag!.Trim(), string.IsNullOrWhiteSpace(item) ? null : item!.Trim());
            return (newTag == tag.Trim() ? tag : newTag, newItem is null || newItem == item!.Trim() ? item : newItem);
        }

        /// <summary>글 칸 하나(값, 조건, 목록)에서 이름만 바꾼 글. 칸 이름에 따라 글의 꼴이 다르다.</summary>
        /// <param name="nodeTag">쓸 값 목록에서 항목만 적은 줄의 블록(노드의 태그).</param>
        public static string? Text(string property, string? text, string? nodeTag, TagRename rename)
        {
            if (string.IsNullOrEmpty(text)) return text;
            switch (property)
            {
                case "also":
                case "while":
                    return ConditionList.Rewrite(text!, rename);
                case "args":
                    return ArgumentList.Rewrite(text!, rename);
                case "reads":
                    return ReadList.Rewrite(text!, rename);
                case "writes":
                    return WriteList.Rewrite(text!, nodeTag, rename);
                default:
                    return ValueTemplate.Rewrite(text!, rename);
            }
        }

        /// <summary>IOName을 그 블록 이름으로 바꾸는 함수. 블록 이름과 모르는 이름은 그대로 둔다.</summary>
        /// <param name="skipped">IOName이지만 바꾸지 못한 이름과 그 이유를 받는 곳.</param>
        public static TagRename ToBlockNames(TagCatalog catalog, Action<string>? skipped = null)
        {
            if (catalog is null) throw new ArgumentNullException(nameof(catalog));
            return (tag, item) =>
            {
                if (NameTemplate.HasVariables(tag))
                {
                    if (NameTemplate.FindBlocks(tag, catalog).Count > 0 && !NameTemplate.MatchesBlockName(tag, catalog))
                        skipped?.Invoke("'" + tag + "'은 변수가 든 IOName이라 바꾸지 못한다. 맞는 블록 이름의 꼴로 직접 고친다.");
                    return (tag, item);
                }

                var block = catalog.FindBlock(tag);
                if (block is null || string.Equals(block.Name, tag, StringComparison.OrdinalIgnoreCase)) return (tag, item);
                if (ReferenceEquals(catalog.FindBlock(block.Name), block)) return (block.Name, item);
                // 이 블록 이름이 다른 블록의 IOName이기도 하면, 바꾼 이름이 IOConfig가 있는 동안 그 블록을 가리킨다.
                skipped?.Invoke("'" + tag + "'의 블록 이름 " + block.Name + "이 다른 블록의 IOName과 같아 바꾸지 않았다.");
                return (tag, item);
            };
        }
    }
}
