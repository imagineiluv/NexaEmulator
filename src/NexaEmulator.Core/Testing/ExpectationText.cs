using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NexaEmulator.Workflows;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using NexaOps.Common.Workflows;

namespace NexaEmulator.Testing
{
    /// <summary>기대 파일(*.expect.yaml)의 글에서 조건(when·then·never, client의 wait)과 client 쓰기(write)의 태그 이름만 바꾼다. 주석과 줄 모양은 그대로 둔다.</summary>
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
            var expected = Texts(file, ofDevice, rename);

            var stream = new YamlStream();
            using (var reader = new StringReader(yaml)) stream.Load(reader);
            var found = new List<NameChange>();
            var edits = new List<(int Start, int End, string Text)>();
            var root = stream.Documents[0].RootNode;

            void Edit(YamlNode? item, string name, string label, Func<string, string> rewrite)
            {
                if (!(Child(item, name) is YamlScalarNode scalar) || scalar.Value is null) return;
                var after = rewrite(scalar.Value);
                if (after == scalar.Value) return;
                var (start, end) = ((int)scalar.Start.Index, (int)scalar.End.Index);
                var quoted = scalar.Style == ScalarStyle.SingleQuoted || scalar.Style == ScalarStyle.DoubleQuoted ? 1 : 0;
                var raw = yaml.Substring(start + quoted, end - start - 2 * quoted);

                // 블록(| >)은 머리 줄(표시와 주석) 다음부터가 글이다. 쓰기 목록은 머리 줄이 섞이면 읽지 못한다.
                var body = scalar.Style == ScalarStyle.Literal || scalar.Style == ScalarStyle.Folded ? raw.IndexOf('\n') + 1 : 0;
                edits.Add((start + quoted, end - quoted, raw.Substring(0, body) + rewrite(raw.Substring(body))));
                found.Add(new NameChange(label + " · " + name, scalar.Value.Trim(), after.Trim()));
            }

            var list = Child(root, "expectations") as YamlSequenceNode;
            for (var i = 0; i < file.Expectations.Count; i++)
            {
                if (!ofDevice(DeviceOf(file.Expectations[i].Device))) continue;
                foreach (var name in Conditions) Edit(list!.Children[i], name, "기대 " + (i + 1) + "번째", t => ConditionList.Rewrite(t, rename));
            }

            var steps = Child(root, "client") as YamlSequenceNode;
            for (var i = 0; i < file.Client.Count; i++)
            {
                if (!ofDevice(DeviceOf(file.Client[i].Device))) continue;
                Edit(steps!.Children[i], "write", "client " + (i + 1) + "번째", t => WriteList.Rewrite(t, null, rename));
                Edit(steps!.Children[i], "wait", "client " + (i + 1) + "번째", t => ConditionList.Rewrite(t, rename));
            }

            if (edits.Count == 0)
            {
                // 나눠 적은 조건(when: { REQ: 1 })은 글 하나가 아니라 바꾸지 못한다. 바꿀 것이 있었으면 조용히 넘어가지 않는다.
                if (!Texts(file, _ => false, rename).SequenceEqual(expected)) throw new InvalidDataException(source + ": 조건을 적은 꼴이 달라 바꾸지 못했다. 직접 고친다.");
                return yaml;
            }

            var result = new StringBuilder(yaml);
            foreach (var (start, end, text) in edits.OrderByDescending(e => e.Start)) result.Remove(start, end - start).Insert(start, text);

            var written = result.ToString();
            var read = Texts(ExpectationFile.Parse(written, source), _ => false, rename);
            if (!read.SequenceEqual(expected)) throw new InvalidDataException(source + ": 조건을 적은 꼴이 달라 바꾸지 못했다. 직접 고친다.");
            foreach (var change in found) changes.Add(change);
            return written;
        }

        /// <summary>조건·쓰기 글을 차례로. <paramref name="ofDevice"/>가 참인 것은 이름을 바꾼 글이다(바꾼 파일을 다시 읽어 견준다).</summary>
        private static List<string?> Texts(ExpectationFile file, Func<string?, bool> ofDevice, TagRename rename)
        {
            string? Condition(string? text, bool change) => text is null || !change ? text : ConditionList.Rewrite(text, rename);
            var texts = new List<string?>();
            foreach (var e in file.Expectations)
            {
                var change = ofDevice(DeviceOf(e.Device));
                texts.AddRange(new[] { Condition(e.When, change), Condition(e.Then, change), Condition(e.Never, change) });
            }

            foreach (var step in file.Client)
            {
                var change = ofDevice(DeviceOf(step.Device));
                texts.Add(step.Write is null || !change ? step.Write : WriteList.Rewrite(step.Write, null, rename));
                texts.Add(Condition(step.Wait, change));
            }

            return texts;
        }

        private static string? DeviceOf(string? device) => string.IsNullOrWhiteSpace(device) ? null : device!.Trim();

        private static YamlNode? Child(YamlNode? node, string name) =>
            (node as YamlMappingNode)?.Children.FirstOrDefault(c => (c.Key as YamlScalarNode)?.Value == name).Value;
    }
}
