using System;
using System.Collections.Generic;
using System.Linq;

namespace NexaEmulator.Workflows
{
    /// <summary>캔버스 위의 점.</summary>
    public readonly struct RoutePoint
    {
        public RoutePoint(double x, double y)
        {
            X = x;
            Y = y;
        }

        public double X { get; }

        public double Y { get; }

        public override string ToString() => "(" + X + ", " + Y + ")";
    }

    /// <summary>노드 카드가 차지하는 사각형.</summary>
    public readonly struct NodeBox
    {
        public NodeBox(double left, double top, double width, double height)
        {
            Left = left;
            Top = top;
            Right = left + width;
            Bottom = top + height;
        }

        public double Left { get; }

        public double Top { get; }

        public double Right { get; }

        public double Bottom { get; }
    }

    /// <summary>
    /// 연결선이 지나갈 길. 앞 노드 오른쪽 포트에서 나와 다음 노드 왼쪽으로 들어간다.
    /// 다음 노드가 오른쪽에 넉넉히 있으면 곡선 하나로 잇는다.
    /// 왼쪽(또는 바로 아래·위)에 있으면 카드를 가로지르지 않게 바깥으로 돌아가는 꺾은선을 쓴다.
    /// </summary>
    public static class EdgeRoute
    {
        /// <summary>돌아가는 선이 카드에서 떨어지는 거리.</summary>
        public const double Clearance = 24;

        /// <summary>같은 노드에서 돌아가는 선이 여럿일 때 포트마다 벌리는 간격.</summary>
        public const double LaneSpread = 10;

        /// <summary>끝점이 시작점보다 이만큼 오른쪽에 있어야 곡선으로 잇는다.</summary>
        public const double MinForward = 30;

        /// <summary>
        /// 곡선으로 이으면 true, <see cref="Detour"/>로 돌아가야 하면 false.
        /// 다음 노드가 넉넉히 오른쪽에 있으면 곡선이다. 좁더라도 같은 높이에서 오른쪽에 붙어 있으면
        /// 돌아갈 길이 그 노드에 막히므로 짧은 곡선으로 잇는다.
        /// </summary>
        public static bool IsForward(NodeBox from, NodeBox to, RoutePoint start, RoutePoint end)
        {
            if (end.X - start.X >= MinForward) return true;
            return !IsStacked(from, to) && to.Left >= from.Right;
        }

        /// <summary>위아래로 떨어져 있어 두 카드 사이로 선이 지나갈 수 있으면 true.</summary>
        private static bool IsStacked(NodeBox from, NodeBox to) =>
            to.Top - from.Bottom >= 2 * Clearance || from.Top - to.Bottom >= 2 * Clearance;

        /// <summary>
        /// 곡선의 조절점 거리. 넓으면 간격의 절반, 좁아도 조절점이 반대쪽 끝을 넘어가지 않게 간격보다 크지 않다
        /// (넘어가면 선이 시작점 뒤로 휘었다가 돌아온다).
        /// </summary>
        public static double CurveBend(RoutePoint start, RoutePoint end)
        {
            var dx = Math.Max(0, end.X - start.X);
            return Math.Max(dx / 2, Math.Min(40, dx));
        }

        /// <summary>꺾을 때마다 더하는 비용(길이 단위). 조금 길어도 덜 꺾이는 길을 고른다.</summary>
        private const double BendCost = 60;

        /// <summary>카드 하나를 지날 때 더하는 비용. 피할 길이 전혀 없을 때만 지난다.</summary>
        private const double CrossCost = 100000;

        /// <summary>
        /// 카드를 피해 돌아가는 꺾은선의 꼭짓점(시작점·끝점 포함). 모든 마디가 가로나 세로다.
        /// 앞 노드 오른쪽으로 나가서, 모든 카드에서 <see cref="Clearance"/>만큼 떨어진 줄들 위로만 다니며,
        /// 다음 노드 왼쪽에서 오른쪽으로 들어간다(화살표 방향이 그대로 맞는다).
        /// 그 줄들 가운데 짧고 덜 꺾이는 길을 고르고, 카드는 피할 길이 없을 때만 지난다.
        /// </summary>
        /// <param name="cards">캔버스의 모든 카드. 앞·다음 노드는 넣지 않아도 피한다.</param>
        /// <param name="lane">앞 노드의 포트 순번. 같은 노드에서 나가는 선끼리 겹치지 않게 첫 세로 줄을 벌린다.</param>
        public static IReadOnlyList<RoutePoint> Detour(NodeBox from, NodeBox to, RoutePoint start, RoutePoint end, IEnumerable<NodeBox>? cards = null, int lane = 0)
        {
            var obstacles = new List<NodeBox> { from, to };
            if (cards != null) obstacles.AddRange(cards);

            var exit = new RoutePoint(from.Right + Clearance + Math.Max(0, lane) * LaneSpread, start.Y);
            var entry = new RoutePoint(to.Left - Clearance, end.Y);

            // 다닐 수 있는 줄: 나가는 점·들어가는 점, 카드마다 네 바깥 줄, 위아래로 떨어진 두 카드 사이의 가운데 줄.
            var xs = new SortedSet<double> { exit.X, entry.X };
            var ys = new SortedSet<double> { exit.Y, entry.Y };
            foreach (var box in obstacles)
            {
                xs.Add(box.Left - Clearance);
                xs.Add(box.Right + Clearance);
                ys.Add(box.Top - Clearance);
                ys.Add(box.Bottom + Clearance);
            }

            var middles = new HashSet<double>();
            if (to.Top - from.Bottom >= 2 * Clearance) middles.Add((from.Bottom + to.Top) / 2);
            if (from.Top - to.Bottom >= 2 * Clearance) middles.Add((to.Bottom + from.Top) / 2);
            ys.UnionWith(middles);

            var x = xs.ToArray();
            var y = ys.ToArray();
            var path = Search(x, y, Array.IndexOf(x, exit.X), Array.IndexOf(y, exit.Y), Array.IndexOf(x, entry.X), Array.IndexOf(y, entry.Y), obstacles, middles);

            var points = new List<RoutePoint> { start };
            foreach (var point in path) Append(points, point);
            Append(points, end);
            return points;
        }

        // 방향: 0 오른쪽, 1 왼쪽, 2 아래, 3 위. d ^ 1이 반대 방향이다.
        private static readonly int[] StepX = { 1, -1, 0, 0 };
        private static readonly int[] StepY = { 0, 0, 1, -1 };

        /// <summary>줄이 만나는 점들 위에서 비용이 가장 적은 길(다익스트라). 상태는 (점, 들어온 방향)이다.</summary>
        private static List<RoutePoint> Search(double[] x, double[] y, int fromX, int fromY, int toX, int toY, List<NodeBox> obstacles, HashSet<double> middles)
        {
            var count = x.Length * y.Length * 4;
            var cost = new double[count];
            var previous = new int[count];
            for (var i = 0; i < count; i++)
            {
                cost[i] = double.PositiveInfinity;
                previous[i] = -1;
            }

            int State(int xi, int yi, int direction) => (xi * y.Length + yi) * 4 + direction;

            var queue = new MinHeap();
            var first = State(fromX, fromY, 0); // 앞 노드에서 오른쪽으로 나왔다.
            cost[first] = 0;
            queue.Push(0, first);
            var best = -1;
            var bestCost = double.PositiveInfinity;

            while (queue.Count > 0)
            {
                var (current, state) = queue.Pop();
                if (current > cost[state]) continue;
                if (current >= bestCost) break;

                var direction = state % 4;
                var cell = state / 4;
                var xi = cell / y.Length;
                var yi = cell % y.Length;

                if (xi == toX && yi == toY)
                {
                    // 마지막 마디는 오른쪽으로 들어간다: 오른쪽으로 왔으면 그대로, 위·아래로 왔으면 한 번 꺾는다.
                    var total = current + (direction == 0 ? 0 : direction == 1 ? CrossCost : BendCost);
                    if (total < bestCost)
                    {
                        bestCost = total;
                        best = state;
                    }
                }

                for (var next = 0; next < 4; next++)
                {
                    if (next == (direction ^ 1)) continue; // 온 길로 되돌아가지 않는다.
                    var nx = xi + StepX[next];
                    var ny = yi + StepY[next];
                    if (nx < 0 || ny < 0 || nx >= x.Length || ny >= y.Length) continue;

                    var a = new RoutePoint(x[xi], y[yi]);
                    var b = new RoutePoint(x[nx], y[ny]);
                    var length = Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y);
                    var step = length + (next == direction ? 0 : BendCost);

                    // 길이·꺾임이 같으면 두 카드 사이의 가운데 줄을 고른다(한쪽 카드에 붙지 않게).
                    if (StepY[next] == 0 && middles.Contains(a.Y)) step -= 0.01 * length;
                    foreach (var box in obstacles)
                    {
                        if (Crosses(a, b, box)) step += CrossCost;
                    }

                    var nextState = State(nx, ny, next);
                    if (current + step < cost[nextState])
                    {
                        cost[nextState] = current + step;
                        previous[nextState] = state;
                        queue.Push(cost[nextState], nextState);
                    }
                }
            }

            var path = new List<RoutePoint>();
            for (var state = best; state >= 0; state = previous[state])
            {
                var cell = state / 4;
                path.Add(new RoutePoint(x[cell / y.Length], y[cell % y.Length]));
            }

            path.Reverse();
            return path;
        }

        /// <summary>가로·세로 마디가 카드 안쪽을 지나면 true. 테두리에 닿기만 하는 것은 지나는 것이 아니다.</summary>
        private static bool Crosses(RoutePoint a, RoutePoint b, NodeBox box) =>
            Math.Min(a.X, b.X) < box.Right && Math.Max(a.X, b.X) > box.Left &&
            Math.Min(a.Y, b.Y) < box.Bottom && Math.Max(a.Y, b.Y) > box.Top;

        /// <summary>꼭짓점만 남긴다: 같은 점은 한 번만, 한 직선 위의 가운데 점은 뺀다.</summary>
        private static void Append(List<RoutePoint> points, RoutePoint point)
        {
            var n = points.Count;
            if (n > 0 && points[n - 1].X == point.X && points[n - 1].Y == point.Y) return;
            if (n >= 2)
            {
                var a = points[n - 2];
                var b = points[n - 1];
                if ((a.X == b.X && b.X == point.X) || (a.Y == b.Y && b.Y == point.Y))
                {
                    points[n - 1] = point;
                    return;
                }
            }

            points.Add(point);
        }

        /// <summary>비용이 작은 것부터 꺼내는 이진 힙(net48에는 PriorityQueue가 없다).</summary>
        private sealed class MinHeap
        {
            private readonly List<(double Cost, int State)> _items = new List<(double Cost, int State)>();

            public int Count => _items.Count;

            public void Push(double cost, int state)
            {
                _items.Add((cost, state));
                var i = _items.Count - 1;
                while (i > 0)
                {
                    var parent = (i - 1) / 2;
                    if (_items[parent].Cost <= _items[i].Cost) break;
                    (_items[parent], _items[i]) = (_items[i], _items[parent]);
                    i = parent;
                }
            }

            public (double Cost, int State) Pop()
            {
                var top = _items[0];
                var last = _items[_items.Count - 1];
                _items.RemoveAt(_items.Count - 1);
                if (_items.Count == 0) return top;

                _items[0] = last;
                var i = 0;
                while (true)
                {
                    var left = 2 * i + 1;
                    var right = left + 1;
                    var smallest = i;
                    if (left < _items.Count && _items[left].Cost < _items[smallest].Cost) smallest = left;
                    if (right < _items.Count && _items[right].Cost < _items[smallest].Cost) smallest = right;
                    if (smallest == i) break;
                    (_items[smallest], _items[i]) = (_items[i], _items[smallest]);
                    i = smallest;
                }

                return top;
            }
        }
    }
}