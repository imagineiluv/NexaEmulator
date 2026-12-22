using System;
using System.Collections.Generic;
using System.Linq;
using NexaEmulator.Tags;

namespace NexaEmulator.Workflows
{
    /// <summary>워크플로우를 부르기 전에 정할 변수들(flow.call·flow.repeat의 args). 줄바꿈이나 <c>;</c>로 나눈 <c>변수 = 값</c>. 값에 자리표시를 쓸 수 있다.</summary>
    public static class ArgumentList
    {
        /// <summary>목록 글을 읽는다. 비었으면 빈 목록. 틀리면 이유를 담은 <see cref="FormatException"/>.</summary>
        public static IReadOnlyList<KeyValuePair<string, string>> Parse(string? text) =>
            AssignmentLine.Parse(text, "넘길 값", "변수 = 값").Select(l =>
            {
                var name = l.Target.StartsWith("$", StringComparison.Ordinal) ? l.Target.Substring(1) : l.Target;
                if (!RunVariables.IsValidName(name)) throw new FormatException("넘길 값의 변수 이름 '" + name + "'이 틀렸다(글자·숫자·_, 숫자로 시작하지 않음).");
                return new KeyValuePair<string, string>(name, l.Value);
            }).ToList();

        /// <summary>값의 자리표시에서 태그 이름만 바꾼다. 읽지 못하는 글은 그대로 둔다.</summary>
        public static string Rewrite(string text, TagRename rename)
        {
            if (text is null) throw new ArgumentNullException(nameof(text));
            if (rename is null) throw new ArgumentNullException(nameof(rename));
            IReadOnlyList<AssignmentLine> lines;
            try
            {
                lines = AssignmentLine.Parse(text, "넘길 값", "변수 = 값");
            }
            catch (FormatException)
            {
                return text;
            }

            foreach (var line in lines.Reverse())
            {
                var value = ValueTemplate.Rewrite(line.Value, rename);
                if (value != line.Value) text = text.Remove(line.ValueStart, line.ValueLength).Insert(line.ValueStart, AssignmentLine.Quote(value));
            }

            return text;
        }

        /// <summary>값을 모두 먼저 바꾼 뒤 변수에 넣는다(<c>a = {$b}; b = {$a}</c>는 서로 바꾼다). 넣은 것을 적은 글을 돌려준다.</summary>
        internal static string Apply(IReadOnlyList<KeyValuePair<string, string>> arguments, Func<string, string> expand, IDictionary<string, string> variables)
        {
            var values = arguments.Select(a => new KeyValuePair<string, string>(a.Key, expand(a.Value))).ToList();
            foreach (var pair in values) variables[pair.Key] = pair.Value;
            return string.Join(", ", values.Select(v => v.Key + " = " + v.Value));
        }

        /// <summary>편집기 경고: 읽을 수 없는 글, 같은 변수 두 번, 틀린 자리표시.</summary>
        internal static IReadOnlyList<TagProblem> Find(string where, string? text, TagCatalog catalog)
        {
            var problems = new List<TagProblem>();
            try
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var argument in Parse(text))
                {
                    if (!seen.Add(argument.Key)) problems.Add(new TagProblem(where, "변수 $" + argument.Key + "를 두 번 정한다. 뒤의 값만 남는다."));
                    problems.AddRange(ValueTemplate.Find(where + " " + argument.Key, argument.Value, catalog));
                }
            }
            catch (FormatException ex)
            {
                problems.Add(new TagProblem(where, ex.Message));
            }

            return problems;
        }
    }
}
