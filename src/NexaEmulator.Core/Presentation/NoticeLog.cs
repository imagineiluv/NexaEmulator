using System;
using System.Collections.Generic;
using System.Linq;

namespace NexaEmulator.Presentation
{
    /// <summary>알림의 무게. 경고·오류만 알림 배지에 센다.</summary>
    public enum NoticeLevel
    {
        Info,
        Success,
        Warning,
        Error,
    }

    /// <summary>화면에 알린 것 하나.</summary>
    public sealed class Notice
    {
        public Notice(DateTimeOffset time, NoticeLevel level, string title, string? detail)
        {
            Time = time;
            Level = level;
            Title = title ?? throw new ArgumentNullException(nameof(title));
            Detail = string.IsNullOrWhiteSpace(detail) ? null : detail!.Trim();
        }

        public DateTimeOffset Time { get; }

        public NoticeLevel Level { get; }

        /// <summary>한 줄 요약.</summary>
        public string Title { get; }

        /// <summary>자세한 내용(여러 줄일 수 있다). 없으면 null.</summary>
        public string? Detail { get; }

        /// <summary>알림 막대에 띄우는지. 성공·경고·오류는 띄우고, 정보는 상태 줄과 목록에만 남긴다.</summary>
        public bool ShowsBar => Level != NoticeLevel.Info;

        /// <summary>알림 막대가 저절로 닫히는지. 경고·오류는 닫을 때까지 둔다.</summary>
        public bool ClosesItself => Level == NoticeLevel.Success;
    }

    /// <summary>
    /// 알림 목록. 상태 줄에 잠깐 보이고 덮이던 글을 모아 두고, 아직 보지 않은 경고·오류 수를 센다(알림 배지).
    /// 화면 스레드에서만 쓴다.
    /// </summary>
    public sealed class NoticeLog
    {
        /// <summary>남겨 두는 알림 수. 넘으면 오래된 것부터 버린다.</summary>
        public const int Capacity = 300;

        private readonly List<Notice> _items = new List<Notice>();
        private readonly Func<DateTimeOffset> _clock;

        public NoticeLog()
            : this(() => DateTimeOffset.Now)
        {
        }

        public NoticeLog(Func<DateTimeOffset> clock)
        {
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        /// <summary>알림이 생기거나, 읽거나, 지워지면.</summary>
        public event EventHandler? Changed;

        /// <summary>새 것이 앞이다.</summary>
        public IReadOnlyList<Notice> Items => _items;

        public int UnreadWarnings { get; private set; }

        public int UnreadErrors { get; private set; }

        /// <summary>목록에 있는 경고·오류 수(읽은 것 포함).</summary>
        public int Problems => _items.Count(n => n.Level >= NoticeLevel.Warning);

        public Notice Add(NoticeLevel level, string title, string? detail = null)
        {
            var notice = new Notice(_clock(), level, title, detail);
            _items.Insert(0, notice);
            if (_items.Count > Capacity) _items.RemoveAt(_items.Count - 1);
            if (level == NoticeLevel.Warning) UnreadWarnings++;
            if (level == NoticeLevel.Error) UnreadErrors++;
            Changed?.Invoke(this, EventArgs.Empty);
            return notice;
        }

        /// <summary>목록을 열어 보았을 때. 배지 수를 0으로 한다(목록은 그대로).</summary>
        public void MarkAllRead()
        {
            if (UnreadWarnings == 0 && UnreadErrors == 0) return;
            UnreadWarnings = 0;
            UnreadErrors = 0;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Clear()
        {
            _items.Clear();
            UnreadWarnings = 0;
            UnreadErrors = 0;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>배지 글: 보지 않은 오류·경고 수. 없으면 빈 글.</summary>
        public string BadgeText()
        {
            var parts = new List<string>();
            if (UnreadErrors > 0) parts.Add("오류 " + UnreadErrors);
            if (UnreadWarnings > 0) parts.Add("경고 " + UnreadWarnings);
            return string.Join(" · ", parts);
        }
    }
}
