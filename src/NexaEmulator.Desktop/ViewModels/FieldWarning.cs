using System;
using System.Collections.Generic;
using System.Linq;
using NexaEmulator.Workflows;

namespace NexaEmulator.Desktop.ViewModels
{
    /// <summary>입력 칸 아래의 노란 경고 하나와, 눌러서 고치는 이름.</summary>
    public sealed class FieldWarning
    {
        private FieldWarning(string text, IReadOnlyList<FieldFix> fixes)
        {
            Text = text;
            Fixes = fixes;
        }

        public string Text { get; }

        public IReadOnlyList<FieldFix> Fixes { get; }

        /// <summary>칸 하나(<paramref name="property"/>)의 경고들. 고치기는 지금 글 <paramref name="value"/>에서 없는 이름만 바꾼 글이다. <paramref name="nodeTag"/>는 항목만 적은 줄의 블록(노드의 태그).</summary>
        public static IReadOnlyList<FieldWarning> For(IEnumerable<TagProblem> problems, string property, string value, string? nodeTag = null) =>
            problems.Where(p => p.Property == property).Select(p => new FieldWarning(p.Message, Fix(p, value, nodeTag))).ToList();

        private static IReadOnlyList<FieldFix> Fix(TagProblem problem, string value, string? nodeTag)
        {
            if (problem.Fix is TagFix change) return new[] { new FieldFix(problem.Property!, change) };
            if (!(problem.Missing is Tags.MissingName missing)) return Array.Empty<FieldFix>();
            return missing.Suggestions.Select(name => new FieldFix(problem.Property!, name, Replace(problem.Property!, value, nodeTag, missing, name)))
                .Where(f => f.Value != value).ToList();
        }

        private static string Replace(string property, string value, string? nodeTag, Tags.MissingName missing, string name)
        {
            (string, string?) Rename(string tag, string? item)
            {
                if (missing.IsItem)
                    return Same(tag, missing.Tag!) && Same(item, missing.Name) ? (tag, name) : (tag, item);
                return Same(tag, missing.Name) ? (name, item) : (tag, item);
            }

            switch (property)
            {
                case "tag":
                case "fromTag":
                case "item":
                case "fromItem":
                    return name;
                case "also":
                case "while":
                    return ConditionList.Rewrite(value, Rename);
                case "args":
                    return ArgumentList.Rewrite(value, Rename);
                case "reads":
                    return ReadList.Rewrite(value, Rename);
                case "writes":
                    return WriteList.Rewrite(value, nodeTag, Rename);
                default:
                    return ValueTemplate.Rewrite(value, Rename);
            }
        }

        private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>경고의 고치기 단추 하나.</summary>
    public sealed class FieldFix
    {
        public FieldFix(string property, string name, string value)
        {
            Property = property;
            Name = name;
            Value = value;
            Hint = "이 이름으로 고친다";
            Changes = new Dictionary<string, string> { [property] = value };
        }

        /// <summary>칸 여러 개를 함께 바꾸는 고치기.</summary>
        public FieldFix(string property, TagFix fix)
        {
            Property = property;
            Name = fix.Name;
            Hint = fix.Hint;
            Changes = fix.Values;
            Value = fix.Values.TryGetValue(property, out var value) ? value : string.Empty;
        }

        public string Property { get; }

        /// <summary>단추에 보이는 이름.</summary>
        public string Name { get; }

        public string Hint { get; }

        /// <summary>속성 이름 → 새 글. 노드의 칸이면 모두 한 번에 바꾼다.</summary>
        public IReadOnlyDictionary<string, string> Changes { get; }

        /// <summary>누르면 칸에 넣을 글.</summary>
        public string Value { get; }
    }
}
