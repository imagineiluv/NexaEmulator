using System;
using System.Collections.Generic;
using System.Linq;
using NexaEmulator.Workflows;
using Xunit;

namespace NexaEmulator.Tests
{
    public class EdgeRouteTests
    {
        private const double Width = 210;
        private const double Height = 96;

        [Theory]
        [InlineData(30)]
        [InlineData(50)]
        [InlineData(80)]
        [InlineData(300)]
        public void Forward_curve_never_bends_back_past_either_end(double dx)
        {
            var from = new NodeBox(40, 52, Width, Height);
            var to = new NodeBox(252 + dx, 252, Width, Height);
            var start = new RoutePoint(from.Right, 100);
            var end = new RoutePoint(to.Left - 2, 300);

            Assert.True(EdgeRoute.IsForward(from, to, start, end));
            var bend = EdgeRoute.CurveBend(start, end);
            // 조절점 c1 = start + bend, c2 = end - bend가 두 끝 사이에 있어야 선이 뒤로 휘지 않는다.
            Assert.InRange(bend, dx / 2, dx);
        }

        [Theory]
        [InlineData("왼쪽 아래", 40, 300)]
        [InlineData("왼쪽 위", 40, -260)]
        [InlineData("같은 열 아래", 300, 200)]
        [InlineData("같은 열 위", 300, -200)]
        [InlineData("같은 줄 왼쪽", 40, 0)]
        [InlineData("왼쪽 조금 아래", 40, 50)]
        [InlineData("왼쪽으로 반쯤 겹침", 200, 40)]
        [InlineData("오른쪽 가까이 아래", 520, 200)]
        public void Detour_goes_around_both_cards(string _, double toLeft, double dy)
        {
            var from = new NodeBox(300, 300, Width, Height);
            var to = new NodeBox(toLeft, 300 + dy, Width, Height);
            var start = new RoutePoint(from.Right, from.Top + Height / 2);
            var end = new RoutePoint(to.Left - 2, to.Top + Height / 2);
            Assert.False(EdgeRoute.IsForward(from, to, start, end));

            var route = EdgeRoute.Detour(from, to, start, end);

            AssertClean(route, start, end, from, to);
            Assert.True(route.Count <= 6, "너무 많이 꺾인다: " + string.Join(" → ", route));
        }

        [Fact]
        public void Detour_goes_around_a_third_card_in_the_way()
        {
            // 화면에서 본 배치: check1을 ok 아래로 끌어 내렸고, 그 사이에 ng가 있다.
            var ok = new NodeBox(310, 40, Width, Height);
            var ng = new NodeBox(440, 260, Width, Height);
            var check1 = new NodeBox(380, 430, Width, Height);
            var cards = new[] { ok, ng, check1 };

            var start = new RoutePoint(check1.Right, check1.Top + Height / 3);
            var end = new RoutePoint(ok.Left - 2, ok.Top + Height / 2);
            var route = EdgeRoute.Detour(check1, ok, start, end, cards);

            AssertClean(route, start, end, cards);
        }

        [Fact]
        public void A_card_touching_on_the_right_at_the_same_height_gets_a_short_curve()
        {
            // 돌아가려면 오른쪽으로 나가야 하는데 그 자리를 다음 노드가 막고 있다.
            var from = new NodeBox(300, 300, Width, Height);
            var to = new NodeBox(515, 310, Width, Height);

            Assert.True(EdgeRoute.IsForward(from, to, new RoutePoint(from.Right, 348), new RoutePoint(to.Left - 2, 358)));
        }

        [Fact]
        public void Detour_uses_the_gap_between_stacked_cards_and_the_shorter_side_when_they_overlap()
        {
            var from = new NodeBox(300, 300, Width, Height);

            // 위아래로 떨어져 있으면 두 카드 사이의 가운데 줄로 지나간다.
            var below = new NodeBox(40, 500, Width, Height);
            var gap = EdgeRoute.Detour(from, below, new RoutePoint(from.Right, 348), new RoutePoint(38, 548));
            Assert.Equal(6, gap.Count);
            Assert.Equal((from.Bottom + below.Top) / 2, gap[2].Y);
            Assert.Equal(from.Right + EdgeRoute.Clearance, gap[1].X);
            Assert.Equal(below.Left - EdgeRoute.Clearance, gap[3].X);

            // 겹치면 두 카드 바깥으로, 위·아래 중 짧은 쪽으로 돈다.
            var lower = new NodeBox(40, 340, Width, Height);
            var under = EdgeRoute.Detour(from, lower, new RoutePoint(from.Right, 380), new RoutePoint(38, 388));
            Assert.Equal(lower.Bottom + EdgeRoute.Clearance, under[2].Y);
            var higher = new NodeBox(40, 260, Width, Height);
            var over = EdgeRoute.Detour(from, higher, new RoutePoint(from.Right, 320), new RoutePoint(38, 308));
            Assert.Equal(higher.Top - EdgeRoute.Clearance, over[2].Y);
        }

        [Fact]
        public void Detours_from_different_ports_of_one_node_do_not_share_a_lane()
        {
            var from = new NodeBox(300, 300, Width, Height);
            var to = new NodeBox(40, 520, Width, Height);
            var end = new RoutePoint(38, 568);

            var first = EdgeRoute.Detour(from, to, new RoutePoint(from.Right, 332), end, lane: 0);
            var second = EdgeRoute.Detour(from, to, new RoutePoint(from.Right, 364), end, lane: 1);

            Assert.Equal(EdgeRoute.LaneSpread, second[1].X - first[1].X);
        }

        /// <summary>
        /// 시작점에서 끝점까지 가로·세로 마디로만 잇고, 어느 카드도 지나지 않으며,
        /// 첫 마디는 오른쪽으로 나가고 마지막 마디는 오른쪽으로 들어가는지(포트·화살표 방향).
        /// </summary>
        private static void AssertClean(IReadOnlyList<RoutePoint> route, RoutePoint start, RoutePoint end, params NodeBox[] cards)
        {
            var text = string.Join(" → ", route);
            Assert.Equal(start, route[0]);
            Assert.Equal(end, route[route.Count - 1]);
            for (var i = 1; i < route.Count; i++)
            {
                var a = route[i - 1];
                var b = route[i];
                Assert.True(a.X == b.X || a.Y == b.Y, "마디 " + i + "가 가로나 세로가 아니다: " + text);
                foreach (var card in cards)
                {
                    Assert.False(Crosses(a, b, card), "마디 " + i + "가 카드 (" + card.Left + ", " + card.Top + ")를 지난다: " + text);
                }
            }

            Assert.True(route[1].X > route[0].X, "오른쪽으로 나가지 않는다: " + text);
            Assert.True(route[route.Count - 1].X > route[route.Count - 2].X, "오른쪽으로 들어가지 않는다: " + text);
        }

        /// <summary>가로·세로 마디가 카드 안쪽을 지나면 true. 카드 테두리에 닿기만 하는 것은 괜찮다(포트가 테두리에 있다).</summary>
        private static bool Crosses(RoutePoint a, RoutePoint b, NodeBox box) =>
            Math.Min(a.X, b.X) < box.Right && Math.Max(a.X, b.X) > box.Left &&
            Math.Min(a.Y, b.Y) < box.Bottom && Math.Max(a.Y, b.Y) > box.Top;
    }
}
