using System;
using System.Linq;
using NexaEmulator.Presentation;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>알림 목록과 배지: 덮이지 않고 남는지, 안 본 경고·오류만 세는지, 오래된 것부터 버리는지.</summary>
    public class NoticeLogTests
    {
        [Fact]
        public void Badge_counts_unseen_warnings_and_errors_only()
        {
            var log = new NoticeLog();
            var changes = 0;
            log.Changed += (s, e) => changes++;

            log.Add(NoticeLevel.Info, "1개 장치 시작");
            log.Add(NoticeLevel.Success, "검사: 문제 없음");
            Assert.Equal(string.Empty, log.BadgeText());

            log.Add(NoticeLevel.Warning, "트리거: 주소가 없다");
            log.Add(NoticeLevel.Error, "저장하지 못했다", "  디스크가 가득 찼다  ");
            log.Add(NoticeLevel.Warning, "밖에서 바뀌었다");

            Assert.Equal("오류 1 · 경고 2", log.BadgeText());
            Assert.Equal(3, log.Problems);
            Assert.Equal(new[] { "밖에서 바뀌었다", "저장하지 못했다", "트리거: 주소가 없다", "검사: 문제 없음", "1개 장치 시작" }, log.Items.Select(n => n.Title));
            Assert.Equal("디스크가 가득 찼다", log.Items[1].Detail);
            Assert.Null(log.Items[0].Detail);

            log.MarkAllRead();
            Assert.Equal(string.Empty, log.BadgeText());
            Assert.Equal(5, log.Items.Count);
            Assert.Equal(3, log.Problems);
            Assert.Equal(6, changes);

            log.MarkAllRead();
            Assert.Equal(6, changes);

            log.Clear();
            Assert.Empty(log.Items);
            Assert.Equal(0, log.Problems);
        }

        [Fact]
        public void Only_success_closes_itself_and_info_stays_off_the_bar()
        {
            var at = new DateTimeOffset(2026, 12, 19, 9, 30, 0, TimeSpan.FromHours(9));
            var log = new NoticeLog(() => at);

            var info = log.Add(NoticeLevel.Info, "a");
            var success = log.Add(NoticeLevel.Success, "b");
            var warning = log.Add(NoticeLevel.Warning, "c");
            var error = log.Add(NoticeLevel.Error, "d");

            Assert.Equal(at, info.Time);
            Assert.Equal(new[] { false, true, true, true }, new[] { info, success, warning, error }.Select(n => n.ShowsBar));
            Assert.Equal(new[] { false, true, false, false }, new[] { info, success, warning, error }.Select(n => n.ClosesItself));
        }

        [Fact]
        public void Oldest_notices_are_dropped_past_the_capacity()
        {
            var log = new NoticeLog();
            for (var i = 0; i < NoticeLog.Capacity + 5; i++) log.Add(NoticeLevel.Info, "n" + i);

            Assert.Equal(NoticeLog.Capacity, log.Items.Count);
            Assert.Equal("n" + (NoticeLog.Capacity + 4), log.Items.First().Title);
            Assert.Equal("n5", log.Items.Last().Title);
        }
    }
}
