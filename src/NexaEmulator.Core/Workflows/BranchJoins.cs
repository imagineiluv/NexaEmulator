using System;
using System.Collections.Generic;
using System.Linq;

namespace NexaEmulator.Workflows
{
    /// <summary>
    /// 갈라진 길이 다시 만나는 노드를 찾는다. <c>check.true -> a -> end</c>, <c>check.false -> end</c>에서 end는 들어오는 연결을 모두
    /// 기다리면(<c>joinPolicy: all</c>, 기본값) 영영 돌지 않는다: check는 한 번에 한 포트로만 나간다. 실행은 그래도 성공으로 끝나서
    /// 결과만 봐서는 모른다. 나가는 포트가 둘 이상인 노드 형식은 모두 그중 하나로만 나간다.
    /// </summary>
    internal static class BranchJoins
    {
        internal readonly struct Node
        {
            public Node(string id, bool branches, bool any)
            {
                Id = id;
                Branches = branches;
                Any = any;
            }

            public string Id { get; }

            /// <summary>나가는 포트가 둘 이상이다.</summary>
            public bool Branches { get; }

            /// <summary>연결 하나만 와도 돈다(<c>joinPolicy: any</c>).</summary>
            public bool Any { get; }
        }

        /// <summary>모두 기다리면 돌지 않는 노드 하나와, 그 앞에서 갈라진 노드와 두 포트.</summary>
        internal sealed class Join
        {
            public Join(string node, string branch, string port, string otherPort, bool oneAtATime)
            {
                Node = node;
                Branch = branch;
                Port = port;
                OtherPort = otherPort;
                OneAtATime = oneAtATime;
            }

            public string Node { get; }

            public string Branch { get; }

            public string Port { get; }

            public string OtherPort { get; }

            /// <summary>들어오는 연결 가운데 어느 둘도 한 실행에서 함께 오지 않는다. 그러면 any로 바꿔도 두 번 돌거나 일찍 돌지 않는다.</summary>
            public bool OneAtATime { get; }
        }

        /// <summary>돌지 않을 노드를 앞에서부터. 연결이 되돌아가는 곳은 보지 않는다(코덱이 알린다).</summary>
        public static IReadOnlyList<Join> Find(IReadOnlyCollection<Node> nodes, IReadOnlyCollection<(string From, string Port, string To)> edges)
        {
            var known = new Dictionary<string, Node>(StringComparer.Ordinal);
            foreach (var node in nodes) known[node.Id] = node;
            var incoming = edges.Where(e => known.ContainsKey(e.From) && known.ContainsKey(e.To)).Distinct().ToLookup(e => e.To, StringComparer.Ordinal);

            // 노드마다, 그 노드가 돌았으면 반드시 지난 갈래(갈라진 노드 → 포트).
            var passed = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            var found = new List<Join>();
            var left = known.Values.ToList();
            while (left.Count > 0)
            {
                var ready = left.Where(n => incoming[n.Id].All(e => passed.ContainsKey(e.From))).ToList();
                if (ready.Count == 0) break;
                foreach (var node in ready)
                {
                    var ways = incoming[node.Id].Select(e => Way(passed[e.From], known[e.From], e.Port)).ToList();
                    var join = node.Any ? null : Blocked(node.Id, ways);
                    if (join != null) found.Add(join);

                    // 돌지 않는 노드는 고쳤을 때처럼 본다. 그 뒤 노드까지 되풀이해 알리지 않는다.
                    passed[node.Id] = node.Any || join != null ? Common(ways) : All(ways);
                }

                left.RemoveAll(n => passed.ContainsKey(n.Id));
            }

            return found;
        }

        private static Dictionary<string, string> Way(Dictionary<string, string> before, Node from, string port)
        {
            var way = new Dictionary<string, string>(before, StringComparer.Ordinal);
            if (from.Branches) way[from.Id] = port;
            return way;
        }

        private static Join? Blocked(string node, List<Dictionary<string, string>> ways)
        {
            Join? first = null;
            var oneAtATime = true;
            for (var i = 0; i < ways.Count; i++)
            {
                for (var j = i + 1; j < ways.Count; j++)
                {
                    var branch = ways[i].Keys.FirstOrDefault(k => ways[j].TryGetValue(k, out var other) && other != ways[i][k]);
                    if (branch is null) oneAtATime = false;
                    else first ??= new Join(node, branch, ways[i][branch], ways[j][branch], true);
                }
            }

            return first is null || oneAtATime ? first : new Join(node, first.Branch, first.Port, first.OtherPort, false);
        }

        private static Dictionary<string, string> Common(List<Dictionary<string, string>> ways) =>
            ways.Count == 0
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : ways[0].Where(p => ways.All(w => w.TryGetValue(p.Key, out var port) && port == p.Value)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

        private static Dictionary<string, string> All(List<Dictionary<string, string>> ways)
        {
            var all = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in ways.SelectMany(w => w)) all[pair.Key] = pair.Value;
            return all;
        }
    }
}
