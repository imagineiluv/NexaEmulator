using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NexaEmulator.Configuration;
using NexaEmulator.Runtime;
using NexaEmulator.Testing;
using NexaOps.Common;
using YamlDotNet.Core;

namespace NexaEmulator.Workflows
{
    /// <summary>바꿀 칸 하나와 그 칸이 든 파일(미리보기 한 줄).</summary>
    public sealed class RenameRow
    {
        internal RenameRow(string path, NameChange change)
        {
            FilePath = path;
            Change = change;
        }

        public string FilePath { get; }

        public string File => Path.GetFileName(FilePath);

        public NameChange Change { get; }
    }

    /// <summary>
    /// 여러 파일의 태그 이름을 한꺼번에 바꾸는 계획. 만들 때는 읽기만 하고, <see cref="Apply"/>가 파일을 쓴다.
    /// </summary>
    public sealed class RenamePlan
    {
        /// <summary>쓸 파일. Before가 null이면 새 파일이다.</summary>
        private readonly List<(string Path, byte[]? Before, byte[] After)> _files = new List<(string, byte[]?, byte[])>();
        private readonly List<RenameRow> _rows = new List<RenameRow>();
        private readonly List<string> _notes = new List<string>();

        private RenamePlan()
        {
        }

        /// <summary>한 줄 요약. 쓸 수 없는 계획이면 그 이유(<see cref="Problem"/>)다.</summary>
        public string Summary { get; private set; } = string.Empty;

        /// <summary>이대로는 쓸 수 없는 이유. 없으면 null.</summary>
        public string? Problem { get; private set; }

        /// <summary>쓸 것이 있는지.</summary>
        public bool CanApply => _files.Count > 0;

        internal static RenamePlan Blocked(string problem) => new RenamePlan { Problem = problem, Summary = problem };

        /// <summary>이름을 바꾼 새 파일 하나를 만드는 계획.</summary>
        internal static RenamePlan NewFile(string path, byte[] content, IEnumerable<NameChange> changes, IEnumerable<string> notes, string summary)
        {
            var plan = new RenamePlan { Summary = summary };
            plan._files.Add((path, null, content));
            plan._rows.AddRange(changes.Select(c => new RenameRow(path, c)));
            plan._notes.AddRange(notes);
            return plan;
        }

        /// <summary>바꿀 칸들(파일 순서).</summary>
        public IReadOnlyList<RenameRow> Rows => _rows;

        /// <summary>바꾸지 못해 사람이 볼 것. "파일: 이유".</summary>
        public IReadOnlyList<string> Notes => _notes;

        /// <summary>바뀌는 파일.</summary>
        public IReadOnlyList<string> Files => _files.Select(f => f.Path).ToList();

        /// <param name="workflows">*.workflow 파일들.</param>
        /// <param name="expectations">*.expect.yaml 파일들.</param>
        /// <param name="ofDevice">기대의 device(없으면 null)를 받아, 그 기대가 이름을 바꿀 장치의 것인지.</param>
        /// <param name="rules">이름을 바꾸는 함수를 만든다. 넘겨받은 곳에는 바꾸지 못한 이름과 이유를 알린다.</param>
        public static RenamePlan Create(IEnumerable<string> workflows, IEnumerable<string> expectations, Func<string?, bool> ofDevice, Func<Action<string>, TagRename> rules)
        {
            if (workflows is null) throw new ArgumentNullException(nameof(workflows));
            if (expectations is null) throw new ArgumentNullException(nameof(expectations));
            if (rules is null) throw new ArgumentNullException(nameof(rules));
            var plan = new RenamePlan();
            foreach (var path in workflows)
                plan.Add(path, rules, (bytes, rename, changes) =>
                {
                    var model = WorkflowModel.Parse(bytes, Path.GetFileName(path));
                    changes.AddRange(TagRenamer.Rewrite(model, rename));
                    return changes.Count == 0 ? bytes : model.ToBytes();
                });
            foreach (var path in expectations)
                plan.Add(path, rules, (bytes, rename, changes) =>
                {
                    var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
                    var text = ExpectationText.Rewrite(new UTF8Encoding(false, true).GetString(bytes, bom, bytes.Length - bom), Path.GetFileName(path), ofDevice, rename, changes);
                    return changes.Count == 0 ? bytes : bytes.Take(bom).Concat(Encoding.UTF8.GetBytes(text)).ToArray();
                });
            plan.Summary = plan.CanApply ? "파일 " + plan._files.Count + "개의 " + plan._rows.Count + "곳을 바꾼다." : "바꿀 곳이 없다.";
            return plan;
        }

        private void Add(string path, Func<Action<string>, TagRename> rules, Func<byte[], TagRename, List<NameChange>, byte[]> rewrite)
        {
            var file = Path.GetFileName(path);
            var changes = new List<NameChange>();
            var skipped = new List<string>();
            try
            {
                var before = File.ReadAllBytes(path);
                var after = rewrite(before, rules(skipped.Add), changes);
                if (changes.Count > 0) _files.Add((path, before, after));
                _rows.AddRange(changes.Select(c => new RenameRow(path, c)));
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is YamlException || ex is DecoderFallbackException)
            {
                skipped.Add("읽지 못해 건너뛴다. " + ex.Message);
            }

            _notes.AddRange(skipped.Distinct().Select(s => file + ": " + s));
        }

        /// <summary>
        /// 바뀌는 파일을 쓴다. 쓰기 전에 앞 내용을 <paramref name="backupFolder"/>에 같은 이름으로 남긴다.
        /// 계획을 만든 뒤에 바뀐 파일은 건드리지 않고 알린다.
        /// </summary>
        public WriteReport Apply(string backupFolder)
        {
            if (string.IsNullOrWhiteSpace(backupFolder)) throw new ArgumentException("백업 폴더가 비어 있다.", nameof(backupFolder));
            var written = new List<string>();
            var problems = new List<string>();
            foreach (var (path, before, after) in _files)
            {
                try
                {
                    if (before is null)
                    {
                        if (File.Exists(path)) problems.Add(Path.GetFileName(path) + ": 그사이에 같은 이름의 파일이 생겨 쓰지 않았다.");
                        else
                        {
                            AtomicFile.WriteAllBytes(path, after);
                            written.Add(path);
                        }

                        continue;
                    }

                    if (!File.ReadAllBytes(path).SequenceEqual(before))
                    {
                        problems.Add(Path.GetFileName(path) + ": 미리 보는 동안 파일이 바뀌어 건드리지 않았다. 다시 한다.");
                        continue;
                    }

                    AtomicFile.WriteAllBytes(Path.Combine(backupFolder, Path.GetFileName(path)), before);
                    AtomicFile.WriteAllBytes(path, after);
                    written.Add(path);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    problems.Add(Path.GetFileName(path) + ": 쓰지 못했다. " + ex.Message);
                }
            }

            return new WriteReport(written, problems);
        }
    }
}
