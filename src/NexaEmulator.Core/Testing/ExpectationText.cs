using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NexaEmulator.Workflows;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace NexaEmulator.Testing
{
    /// <summary>기대 파일(*.expect.yaml)의 글에서 조건의 태그 이름만 바꾼다. 주석과 줄 모양은 그대로 둔다.</summary>
    public static class ExpectationText
    {
        private static readonly string[] Conditions = { "when", "then", "never" };

        /// <param name="ofDevice">기대의 device(없으면 null)를 받아, 그 기대를 바꿀지.</param>
        /// <param name="changes">달라진 조건을 더할 곳.</param>
        /// <exception cref="InvalidDataException">기대 파일로 읽지 못하거나, 바꾼 글이 뜻한 조건으로 읽히지 않는다.</exception>
        public static string Rewrite(string yaml, string source, Func<string?, bool> ofDevice, TagRename rename, ICollection<NameChange> changes)
        {
            if (yaml is null) throw new ArgumentNullException(nameof(yaml));
            if (ofDevice is null) throw new ArgumentNullException(nameof(ofDevice));
            if (rename is null) throw new ArgumentNullException(nameof(rename));
            if (changes is null) throw new ArgumentNullException(nameof(changes));
            var file = ExpectationFile.Parse(yaml, source);
            var expected = file.Expectations.Select(e => ofDevice(string.IsNullOrWhiteSpace(e.Device) ? null : e.Device!.Trim())
                ? (When: Rewrite(e.When, rename), Then: Rewrite(e.Then, rename), Never: Rewrite(e.Never, rename))
                : (e.When, e.Then, e.Never)).ToList();

            var stream = new YamlStream();
            using (var reader = new StringReader(yaml)) stream.Load(reader);
            var found = new List<NameChange>();
            var edits = new List<(int Start, int End, string Text)>();
            var list = Child(stream.Documents[0].RootNode, "expectations") as YamlSequenceNode;
            for (var i = 0; i < file.Expectations.Count; i++)
            {
                if (!ofDevice(string.IsNullOrWhiteSpace(file.Expectations[i].Device) ? null : file.Expectations[i].Device!.Trim())) continue;
                foreach (var name in Conditions)
                {
                    if (!(Child(list!.Children[i], name) is YamlScalarNode scalar) || scalar.Value is null) continue;
                    var after = Rewrite(scalar.Value, rename)!;
                    if (after == scalar.Value) continue;
                    var (start, end) = ((int)scalar.Start.Index, (int)scalar.End.Index);
                    var quoted = scalar.Style == ScalarStyle.SingleQuoted || scalar.Style == ScalarStyle.DoubleQuoted ? 1 : 0;
                    edits.Add((start + quoted, end - quoted, Rewrite(yaml.Substring(start + quoted, end - start - 2 * quoted), rename)!));
                    found.Add(new NameChange("기대 " + (i + 1) + "번째 · " + name, scalar.Value.Trim(), after.Trim()));
                }
            }

            if (edits.Count == 0) return yaml;
            var result = new StringBuilder(yaml);
            foreach (var (start, end, text) in edits.OrderByDescending(e => e.Start)) result.Remove(start, end - start).Insert(start, text);

            var written = result.ToString();
            var read = ExpectationFile.Parse(written, source).Expectations.Select(e => (e.When, e.Then, e.Never)).ToList();
            if (!read.SequenceEqual(expected)) throw new InvalidDataException(source + ": 조건을 적은 꼴이 달라 바꾸지 못했다. 직접 고친다.");
            foreach (var change in found) changes.Add(change);
            return written;
        }

        private static string? Rewrite(string? text, TagRename rename) => text is null ? null : ConditionList.Rewrite(text, rename);

        private static YamlNode? Child(YamlNode node, string name) =>
            (node as YamlMappingNode)?.Children.FirstOrDefault(c => (c.Key as YamlScalarNode)?.Value == name).Value;
    }
}
