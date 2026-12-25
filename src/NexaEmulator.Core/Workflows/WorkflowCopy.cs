using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NexaEmulator.Tags;
using NexaOps.Common.Workflows;

namespace NexaEmulator.Workflows
{
    /// <summary>
    /// 번호 바꿔 복제: 이름·id·블록 이름의 글(01)을 다른 글(02)로 바꾼 사본을 만든다. 포트마다 워크플로우 파일을 하나씩 둘 때 쓴다.
    /// </summary>
    public static class WorkflowCopy
    {
        private static readonly Regex Number = new Regex("(?<prefix>[A-Za-z]*)(?<number>[0-9]+)", RegexOptions.CultureInvariant);

        /// <summary>
        /// 글에서 <paramref name="from"/>을 <paramref name="to"/>로 바꾼다. 대소문자를 가리지 않고, 소문자로 적힌 곳은 소문자로 바꾼다.
        /// 숫자의 일부(010의 01)와 변수({$port01})는 바꾸지 않는다.
        /// </summary>
        public static string Replace(string text, string from, string to)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(from)) return text;
            var pattern = @"\{[^{}]*\}|" + (char.IsDigit(from[0]) ? "(?<![0-9])" : string.Empty) + Regex.Escape(from) + (char.IsDigit(from[from.Length - 1]) ? "(?![0-9])" : string.Empty);
            return Regex.Replace(text, pattern, m => m.Value[0] == '{' ? m.Value : m.Value != from && m.Value == from.ToLowerInvariant() ? to.ToLowerInvariant() : to,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        /// <summary>
        /// 사본을 만드는 계획. 만들 수 없으면 <see cref="RenamePlan.Problem"/>에 이유가 있다. MAP에 없는 이름은 <see cref="RenamePlan.Notes"/>에 남기고 만들 수는 있게 둔다.
        /// </summary>
        /// <param name="path">복제할 워크플로우 파일. 사본은 같은 폴더에 만든다.</param>
        /// <param name="workflows">폴더의 워크플로우들(id가 겹치는지, 부르는 워크플로우의 짝이 있는지 본다).</param>
        public static RenamePlan Create(WorkflowModel source, string path, string from, string to, TagCatalog catalog, IReadOnlyList<WorkflowEntry> workflows)
        {
            if (source is null) throw new ArgumentNullException(nameof(source));
            if (path is null) throw new ArgumentNullException(nameof(path));
            if (catalog is null) throw new ArgumentNullException(nameof(catalog));
            if (workflows is null) throw new ArgumentNullException(nameof(workflows));
            (from, to) = ((from ?? string.Empty).Trim(), (to ?? string.Empty).Trim());
            if (from.Length == 0 || to.Length == 0) return RenamePlan.Blocked("바꿀 글과 새 글을 적는다. 예: 01 → 02");
            if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) return RenamePlan.Blocked("바꿀 글과 새 글이 같다.");
            if ((from + to).IndexOfAny(new[] { '{', '}', '.' }) >= 0 || to.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return RenamePlan.Blocked("중괄호, 마침표, 파일 이름에 못 쓰는 글자는 쓸 수 없다.");

            var copy = WorkflowModel.Parse(source.ToBytes(), Path.GetFileName(path));
            var names = TagRenamer.Rewrite(copy, Rename(from, to, catalog));
            if (names.Count == 0) return RenamePlan.Blocked("'" + from + "'이 든 블록 이름이 없다. 번호는 전체를 적는다(예: 01, PORT01).");

            string Changed(string text, string otherwise) => Replace(text, from, to) is var after && after != text ? after : otherwise;
            copy.Id = Changed(source.Id, source.Id + "-" + to);
            copy.Name = Changed(source.Name, source.Name + " (" + to + ")");
            if (copy.Description != null) copy.Description = Replace(copy.Description, from, to);
            var file = Path.GetFileNameWithoutExtension(path);
            var target = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Changed(file, file + "-" + to) + Path.GetExtension(path));
            var same = workflows.FirstOrDefault(w => string.Equals(w.Id, copy.Id, StringComparison.OrdinalIgnoreCase));
            if (same != null) return RenamePlan.Blocked("id가 " + copy.Id + "인 워크플로우가 이미 있다: " + Path.GetFileName(same.FilePath));
            if (File.Exists(target)) return RenamePlan.Blocked("파일이 이미 있다: " + Path.GetFileName(target));

            var changes = new List<NameChange> { new NameChange("이름", source.Name, copy.Name), new NameChange("id", source.Id, copy.Id) };
            if (copy.Description != source.Description) changes.Add(new NameChange("설명", source.Description!, copy.Description!));
            changes.AddRange(names);
            changes.AddRange(ChangeCalls(source, copy, from, to, workflows));

            var problems = copy.FindTagProblems(catalog);
            var left = to.IndexOf(from, StringComparison.OrdinalIgnoreCase) >= 0 || from.Length < 2 ? Enumerable.Empty<string>() : Left(copy, from, to);
            return RenamePlan.NewFile(target, copy.ToBytes(), changes, problems.Select(p => p.ToString()).Concat(left),
                "새 파일 " + Path.GetFileName(target) + "을 만든다. " + (problems.Count == 0 ? "바뀐 이름은 모두 MAP에 있다." : "맞지 않는 이름이나 값이 " + problems.Count + "개 있다. 아래를 보고 만든다."));
        }

        /// <summary>처음 보일 글: 다음 번호의 블록이 MAP에 다 있고 아직 사본이 없는 것. 못 찾으면 첫 번호와 그 다음 번호, 번호가 없으면 빈 글.</summary>
        public static (string From, string To) Suggest(WorkflowModel source, string path, TagCatalog catalog, IReadOnlyList<WorkflowEntry> workflows)
        {
            if (source is null) throw new ArgumentNullException(nameof(source));
            var tags = new List<string>();
            TagRenamer.Rewrite(WorkflowModel.Parse(source.ToBytes(), Path.GetFileName(path)), (tag, item) =>
            {
                tags.Add(tag);
                return (tag, item);
            });
            var numbers = tags.SelectMany(t => Number.Matches(Regex.Replace(t, @"\{[^{}]*\}", " ")).Cast<Match>())
                .SelectMany(m => new[] { (Prefix: string.Empty, Number: m.Groups["number"].Value), (Prefix: m.Groups["prefix"].Value, Number: m.Groups["number"].Value) })
                .Where(n => n.Number.Length < 9).Distinct().ToList();
            string Next(string number, int step) => (int.Parse(number, CultureInfo.InvariantCulture) + step).ToString("D" + number.Length, CultureInfo.InvariantCulture);
            foreach (var (prefix, number) in numbers)
            {
                for (var step = 1; step <= 100; step++)
                {
                    var (from, to) = (prefix + number, prefix + Next(number, step));
                    if (tags.Any(t => Replace(t, from, to) is var name && name != t && !Exists(name, catalog))) break;
                    if (Create(source, path, from, to, catalog, workflows).Problem is null) return (from, to);
                }
            }

            return numbers.Count == 0 ? (string.Empty, string.Empty) : (numbers[0].Number, Next(numbers[0].Number, 1));
        }

        private static bool Exists(string tag, TagCatalog catalog) =>
            NameTemplate.HasVariables(tag) ? NameTemplate.FindBlocks(tag, catalog).Count > 0 : catalog.FindBlock(tag) != null;

        /// <summary>블록 이름의 글을 바꾼다. 항목은 바꾼 이름이라야 맞을 때만 바꾼다(PORT_ID_01_BLOCK의 PORT_ID_01, 한 블록에 포트마다 있는 READY_01).</summary>
        private static TagRename Rename(string from, string to, TagCatalog catalog) => (tag, item) =>
        {
            var name = Replace(tag, from, to);
            if (item is null || NameTemplate.HasVariables(name) || !(catalog.FindBlock(name) is PlcBlock block)) return (name, item);
            var other = Replace(item, from, to);
            var keep = block.FindItem(other) is null || (name != tag && block.FindItem(item) != null);
            return (name, keep ? item : other);
        };

        /// <summary>부르는 워크플로우도 번호를 바꾼 짝이 있으면 그것을 부른다. 자기 자신을 부르면 사본을 부른다.</summary>
        private static IEnumerable<NameChange> ChangeCalls(WorkflowModel source, WorkflowModel copy, string from, string to, IReadOnlyList<WorkflowEntry> workflows)
        {
            bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            foreach (var node in copy.Nodes)
            {
                if (!(node.Type?.Properties.FirstOrDefault(p => p.Name == "workflow") is NodePropertyInfo property)) continue;
                var before = node.GetText(property.Name);
                var other = Replace(before.Trim(), from, to);
                var after = Same(before.Trim(), source.Id) ? copy.Id : Same(before.Trim(), source.Name) ? copy.Name
                    : workflows.Any(w => Same(w.Id, other) || Same(w.Name, other)) ? other : before;
                if (after == before) continue;
                node.SetText(property, after);
                yield return new NameChange("노드 " + node.Id + " · " + property.DisplayName.Split('(')[0], before, after);
            }
        }

        /// <summary>이름이 아니라서 그대로 둔 글(기록 내용, 값, 넘길 값)에 바꿀 글이 남은 곳.</summary>
        private static IEnumerable<string> Left(WorkflowModel copy, string from, string to)
        {
            foreach (var node in copy.Nodes.Where(n => n.Type != null))
            {
                foreach (var property in node.Type!.Properties)
                {
                    var line = node.GetText(property.Name).Split('\n').FirstOrDefault(l => Replace(l, from, to) != l);
                    if (line != null && property.Kind != NodePropertyKind.Tag && property.Kind != NodePropertyKind.Item)
                        yield return "노드 " + node.Id + " · " + property.DisplayName.Split('(')[0] + ": 글 '" + line.Trim() + "'은 그대로 두었다. 번호를 뜻하면 사본에서 고친다.";
                }
            }
        }
    }
}
