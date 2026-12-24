using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NexaSimulator.Scenarios
{
    /// <summary>화면의 단계 표에서 하는 일: 펴 보기, 넣기, 옮기기, 되풀이로 묶기와 풀기, 지우기. 단계 목록을 그 자리에서 고친다.</summary>
    public static class ScenarioEdit
    {
        /// <summary>표의 한 줄: 단계, 번호("3-2"), 깊이(맨 바깥이 0).</summary>
        public static IReadOnlyList<(SecsStep Step, string Number, int Depth)> Flatten(IReadOnlyList<SecsStep> steps)
        {
            var rows = new List<(SecsStep, string, int)>();
            void Add(IReadOnlyList<SecsStep> list, string prefix, int depth)
            {
                for (var i = 0; i < list.Count; i++)
                {
                    var number = prefix + (i + 1).ToString(CultureInfo.InvariantCulture);
                    rows.Add((list[i], number, depth));
                    if (list[i].Steps is { } inner) Add(inner, number + "-", depth + 1);
                }
            }

            Add(steps, string.Empty, 0);
            return rows;
        }

        /// <summary>단계를 넣는다: <paramref name="at"/>이 되풀이면 그 안의 끝에, 아니면 바로 뒤에. 고른 것이 없으면 맨 뒤에.</summary>
        public static void Insert(List<SecsStep> steps, SecsStep? at, SecsStep added)
        {
            if (at?.Steps != null)
            {
                at.Steps.Add(added);
                return;
            }

            var place = at is null ? null : Find(steps, at, null);
            if (place is null) steps.Add(added);
            else place.List.Insert(place.Index + 1, added);
        }

        /// <summary>표에서 보이는 순서로 한 칸 옮긴다. 되풀이를 만나면 그 안으로 들어가고, 되풀이의 끝에서는 밖으로 나온다. 옮길 곳이 없으면 거짓.</summary>
        public static bool Move(List<SecsStep> steps, SecsStep step, bool down)
        {
            var place = Find(steps, step, null);
            if (place is null) return false;
            var next = place.Index + (down ? 1 : -1);
            if (next >= 0 && next < place.List.Count)
            {
                var neighbor = place.List[next];
                place.List.RemoveAt(place.Index);
                if (neighbor.Steps != null && Depth(step) + DepthOf(steps, neighbor) + 1 <= SecsStep.MaxDepth) neighbor.Steps.Insert(down ? 0 : neighbor.Steps.Count, step);
                else place.List.Insert(next, step);
                return true;
            }

            if (place.Owner is null) return false;
            var outer = Find(steps, place.Owner, null)!;
            place.List.RemoveAt(place.Index);
            outer.List.Insert(down ? outer.Index + 1 : outer.Index, step);
            return true;
        }

        /// <summary>고른 단계를 되풀이 하나로 묶는다. 한 목록에서 이어져 있어야 한다. 묶지 못하면 null.</summary>
        public static SecsStep? Group(List<SecsStep> steps, IEnumerable<SecsStep> chosen, int repeat)
        {
            var tops = Tops(steps, chosen);
            if (tops.Count == 0 || tops.Any(p => !ReferenceEquals(p.List, tops[0].List))) return null;
            for (var i = 1; i < tops.Count; i++)
                if (tops[i].Index != tops[i - 1].Index + 1) return null;
            var (list, first) = (tops[0].List, tops[0].Index);
            var inside = list.GetRange(first, tops.Count);
            var depth = tops[0].Owner is null ? 0 : DepthOf(steps, tops[0].Owner!) + 1;
            if (depth + 1 + inside.Max(Depth) > SecsStep.MaxDepth) return null;
            var group = new SecsStep { Repeat = repeat, Steps = inside };
            list.RemoveRange(first, inside.Count);
            list.Insert(first, group);
            return group;
        }

        /// <summary>되풀이를 풀어 안의 단계를 그 자리에 놓는다. 되풀이가 아니면 거짓.</summary>
        public static bool Ungroup(List<SecsStep> steps, SecsStep group)
        {
            if (group.Steps is null || !(Find(steps, group, null) is { } place)) return false;
            place.List.RemoveAt(place.Index);
            place.List.InsertRange(place.Index, group.Steps);
            return true;
        }

        /// <summary>단계를 지운다. 되풀이를 지우면 안의 단계도 지워진다.</summary>
        public static void Remove(List<SecsStep> steps, IEnumerable<SecsStep> chosen)
        {
            foreach (var step in chosen.ToList())
                if (Find(steps, step, null) is { } place) place.List.RemoveAt(place.Index);
        }

        /// <summary>단계를 복제해 바로 뒤에 넣고, 새 단계를 준다.</summary>
        public static SecsStep? Duplicate(List<SecsStep> steps, SecsStep step)
        {
            if (!(Find(steps, step, null) is { } place)) return null;
            var copy = step.Clone();
            place.List.Insert(place.Index + 1, copy);
            return copy;
        }

        /// <summary>고른 것 가운데 다른 고른 되풀이 안에 든 것을 뺀 자리(앞에서부터).</summary>
        private static List<Place> Tops(List<SecsStep> steps, IEnumerable<SecsStep> chosen)
        {
            var set = new HashSet<SecsStep>(chosen);
            var tops = new List<Place>();
            void Visit(List<SecsStep> list, SecsStep? owner)
            {
                for (var i = 0; i < list.Count; i++)
                {
                    if (set.Contains(list[i])) tops.Add(new Place(list, i, owner));
                    else if (list[i].Steps is { } inner) Visit(inner, list[i]);
                }
            }

            Visit(steps, null);
            return tops;
        }

        private static Place? Find(List<SecsStep> steps, SecsStep step, SecsStep? owner)
        {
            for (var i = 0; i < steps.Count; i++)
            {
                if (ReferenceEquals(steps[i], step)) return new Place(steps, i, owner);
                if (steps[i].Steps is { } inner && Find(inner, step, steps[i]) is { } found) return found;
            }

            return null;
        }

        /// <summary>이 단계 안에 되풀이가 몇 겹 있는지(되풀이가 아니면 0).</summary>
        private static int Depth(SecsStep step) => step.Steps is null ? 0 : 1 + (step.Steps.Count == 0 ? 0 : step.Steps.Max(Depth));

        /// <summary>이 단계가 되풀이 몇 겹 안에 있는지.</summary>
        private static int DepthOf(List<SecsStep> steps, SecsStep step) => Flatten(steps).First(r => ReferenceEquals(r.Step, step)).Depth;

        private sealed class Place
        {
            public Place(List<SecsStep> list, int index, SecsStep? owner)
            {
                List = list;
                Index = index;
                Owner = owner;
            }

            public List<SecsStep> List { get; }

            public int Index { get; }

            /// <summary>이 목록을 가진 되풀이. 맨 바깥이면 null.</summary>
            public SecsStep? Owner { get; }
        }
    }
}
