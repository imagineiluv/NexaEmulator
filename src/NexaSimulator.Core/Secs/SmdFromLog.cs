using System;
using System.Collections.Generic;
using System.Linq;
using NexaGEM.Abstractions;

namespace NexaSimulator.Secs
{
    /// <summary>로그에서 만든 SMD와, 만들면서 알릴 것.</summary>
    public sealed class SmdFromLogResult
    {
        private readonly IReadOnlyDictionary<SmdMessage, int> _counts;

        public SmdFromLogResult(SmdFile file, int used, IReadOnlyList<string> notes, IReadOnlyDictionary<SmdMessage, int> counts)
        {
            _counts = counts;
            File = file;
            Used = used;
            Notes = notes;
        }

        /// <summary>만든 SMD.</summary>
        public SmdFile File { get; }

        /// <summary>정의를 만드는 데 쓴 로그 건수.</summary>
        public int Used { get; }

        /// <summary>뺀 것, 따로 적은 것 같은 알림.</summary>
        public IReadOnlyList<string> Notes { get; }

        /// <summary>이 정의 하나로 합친 로그 건수.</summary>
        public int CountOf(SmdMessage message) => _counts.TryGetValue(message, out var count) ? count : 0;
    }

    /// <summary>로그에 지나간 메시지에서 SMD 정의를 만든다.</summary>
    /// <remarks>
    /// 같은 방향의 같은 SxFy는 구조가 맞으면 정의 하나로 합친다. 개수가 달랐던 리스트는 항목이 되풀이되는 가변 리스트로,
    /// 길이가 달랐던 값은 가장 긴 길이의 가변 항목으로 적는다. 합칠 수 없으면 이름에 _2, _3을 붙여 따로 적는다.
    /// 값과 가변 리스트의 항목 수는 로그에서 처음 본 메시지의 것이다. 그대로 보내면 그 메시지가 나간다(빈 리스트였으면 다음에 본 항목을 적는다).
    /// </remarks>
    public static class SmdFromLog
    {
        /// <summary>정의를 만든다.</summary>
        /// <param name="entries">로그.</param>
        /// <param name="writer">로그를 남긴 쪽. 보냄과 받음을 H-&gt;E, H&lt;-E로 바꿀 때 쓴다.</param>
        /// <param name="names">메시지와 항목 이름을 가져올 SMD(선택). 로그에 항목 이름이 있으면 로그가 먼저다.</param>
        public static SmdFromLogResult Build(IEnumerable<LogEntry> entries, EquipmentRole writer, SmdFile? names = null)
        {
            var notes = new List<string>();
            var groups = new List<Group>();
            var used = 0;
            foreach (var entry in entries)
            {
                if (entry.Problem is not null)
                {
                    notes.Add((entry.Time + " " + entry.SxFy).Trim() + ": 본문을 읽지 못해 뺐다.");
                    continue;
                }

                used++;
                var direction = DirectionOf(entry.Direction, writer);
                var shape = entry.Body is null ? null : Shape.From(entry.Body);
                var merged = false;
                foreach (var group in groups.Where(g => g.Stream == entry.Stream && g.Function == entry.Function && g.Direction == direction))
                {
                    if (!Shape.TryMerge(group.Body, shape, out var body)) continue;
                    group.Body = body;
                    group.Wait |= entry.Wait;
                    group.Count++;
                    merged = true;
                    break;
                }

                if (!merged) groups.Add(new Group(entry.Stream, entry.Function, direction) { Wait = entry.Wait, Body = shape });
            }

            var file = SmdFile.Create();
            var counts = new Dictionary<SmdMessage, int>();
            foreach (var group in groups.OrderBy(g => g.Stream).ThenBy(g => g.Function))
            {
                var known = names?.Messages.FirstOrDefault(m =>
                    m.Stream == group.Stream && m.Function == group.Function && SmdCheck.Compare(group.Body?.Sample, m.Body).Count == 0);
                var message = file.Add(
                    file.UniqueName(known?.Name ?? "S" + group.Stream + "F" + group.Function), group.Stream, group.Function, group.Wait, group.Direction);
                message.Description = known?.Description ?? SecsKinds.Find(group.Stream, group.Function)?.NameFor(group.Direction) ?? string.Empty;
                counts[message] = group.Count;
                if (group.Body is not null) Fill(message.SetBody(SmlText.TagOf(group.Body.Format))!, group.Body, group.Body.Sample, known?.Body, false);
            }

            foreach (var many in groups.GroupBy(g => (g.Stream, g.Function, g.Direction)).Where(g => g.Count() > 1))
                notes.Add("S" + many.Key.Stream + "F" + many.Key.Function + " (" + many.Key.Direction + "): 구조가 다른 것이 " + many.Count() + "가지라 따로 적었다.");
            if (groups.Any(g => g.Direction == "H<->E")) notes.Add("로그에 방향이 없는 메시지는 H<->E로 적었다.");
            return new SmdFromLogResult(file, used, notes, counts);
        }

        private static string DirectionOf(LogDirection direction, EquipmentRole writer)
        {
            if (direction == LogDirection.Unknown) return "H<->E";
            return (direction == LogDirection.Sent) == (writer == EquipmentRole.Host) ? "H->E" : "H<-E";
        }

        /// <param name="target">채울 항목.</param>
        /// <param name="shape">합친 구조. 이름과 개수를 여기서 가져온다.</param>
        /// <param name="sample">값과 가변 리스트의 항목 수를 가져올 메시지의 항목.</param>
        /// <param name="known">이름을 가져올 정의.</param>
        /// <param name="keepEmpty">빈 리스트를 비운 채 둘지. 되풀이되는 리스트의 모양은 첫 항목이 보이므로 둘째부터는 채우지 않는다.</param>
        private static void Fill(SmdItem target, Shape shape, Item sample, SmdItem? known, bool keepEmpty)
        {
            target.Name = shape.Name.Length > 0 ? shape.Name : known?.Name ?? string.Empty;
            if (shape.Format == SecsFormat.List)
            {
                // 가변 리스트의 구조에는 되풀이되는 항목 하나만 있다. 빈 리스트로는 그 모양을 적을 수 없어 항목이 있던 것을 쓴다.
                var items = !keepEmpty && sample.Count == 0 && shape.Children.Count > 0 ? shape.Sample.Items : sample.Items;
                for (var i = 0; i < items.Count; i++)
                {
                    var child = shape.Children[shape.Fixed ? i : 0];
                    Fill(target.Add(SmlText.TagOf(child.Format)), child, items[i], SmlText.ChildFor(known, i), keepEmpty || (!shape.Fixed && i > 0));
                }
            }

            target.Count = shape.Count;
            target.Fixed = shape.Fixed;
            if (shape.Format != SecsFormat.List) target.Value = SmlText.ValueOf(sample);
            else if (!shape.Fixed && target.Children.Count > 1) target.Repeats = true;
        }

        private sealed class Group
        {
            public Group(byte stream, byte function, string direction)
            {
                Stream = stream;
                Function = function;
                Direction = direction;
            }

            public byte Stream { get; }

            public byte Function { get; }

            public string Direction { get; }

            public bool Wait { get; set; }

            public int Count { get; set; } = 1;

            public Shape? Body { get; set; }
        }

        private sealed class Shape
        {
            private static readonly IReadOnlyList<Shape> None = new Shape[0];

            private Shape(SecsFormat format, string name, int count, bool isFixed, Item sample, IReadOnlyList<Shape> children)
            {
                Format = format;
                Name = name;
                Count = count;
                Fixed = isFixed;
                Sample = sample;
                Children = children;
            }

            public SecsFormat Format { get; }

            public string Name { get; }

            public int Count { get; }

            public bool Fixed { get; }

            /// <summary>처음 본 값. 리스트면 항목이 있던 것 가운데 처음 본 것.</summary>
            public Item Sample { get; }

            public IReadOnlyList<Shape> Children { get; }

            public static Shape From(NamedItem item) =>
                new Shape(item.Item.Format, item.Name, item.Item.Count, true, item.Item, item.Children.Select(From).ToArray());

            public static bool TryMerge(Shape? a, Shape? b, out Shape? merged)
            {
                merged = a;
                if (a is null || b is null) return a is null && b is null;
                if (a.Format != b.Format) return false;
                var name = a.Name.Length > 0 ? a.Name : b.Name;
                if (a.Format != SecsFormat.List)
                {
                    merged = new Shape(a.Format, name, Math.Max(a.Count, b.Count), a.Fixed && b.Fixed && a.Count == b.Count, a.Sample, a.Children);
                    return true;
                }

                if (a.Fixed && b.Fixed && a.Children.Count == b.Children.Count)
                {
                    var children = new List<Shape>();
                    for (var i = 0; i < a.Children.Count; i++)
                    {
                        if (!TryMerge(a.Children[i], b.Children[i], out var child)) return false;
                        children.Add(child!);
                    }

                    merged = new Shape(a.Format, name, a.Count, a.Fixed, a.Sample, children);
                    return true;
                }

                // 개수가 다르면 모든 항목이 한 가지 구조로 합쳐질 때만 가변 리스트다.
                Shape? element = null;
                foreach (var child in a.Children.Concat(b.Children))
                {
                    if (element is null) element = child;
                    else if (!TryMerge(element, child, out element)) return false;
                }

                merged = new Shape(a.Format, name, Math.Max(a.Count, b.Count), false, a.Sample.Count > 0 ? a.Sample : b.Sample, element is null ? None : new[] { element });
                return true;
            }
        }
    }
}
