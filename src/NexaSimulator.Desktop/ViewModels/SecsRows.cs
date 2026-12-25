using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using NexaSimulator.Secs;
using NexaGEM.Abstractions;

namespace NexaSimulator.Desktop.ViewModels
{
    /// <summary>SMD와 비교한 결과.</summary>
    public enum SecsCheck
    {
        /// <summary>비교할 SMD가 없다.</summary>
        None,

        /// <summary>정의와 맞다.</summary>
        Same,

        /// <summary>정의와 다르다.</summary>
        Different,

        /// <summary>SMD에 그 메시지가 없다.</summary>
        Unknown,

        /// <summary>본문을 읽지 못했다.</summary>
        Unreadable,
    }

    /// <summary>주고받은 메시지 목록과 로그 뷰어의 한 줄.</summary>
    public sealed class SecsLogRow : INotifyPropertyChanged
    {
        private string? _body;
        private string? _noReplyTip;

        /// <param name="entry">메시지.</param>
        /// <param name="smd">비교할 SMD. 메시지가 하나도 없으면 비교하지 않는다.</param>
        /// <param name="writer">로그를 남긴 쪽(보냄·받음을 누가 보냈는지로 바꾼다).</param>
        /// <param name="values">정의에 적힌 값과도 비교한다.</param>
        public SecsLogRow(LogEntry entry, SmdFile? smd, EquipmentRole writer, bool values = false)
        {
            Entry = entry ?? throw new ArgumentNullException(nameof(entry));
            if (entry.Problem is not null)
            {
                Check = SecsCheck.Unreadable;
                Differences = new[] { entry.Problem };
            }
            else if (smd is null || smd.Messages.Count == 0)
            {
                Check = SecsCheck.None;
                Differences = new string[0];
            }
            else
            {
                var found = SmdCheck.Find(smd, entry.Stream, entry.Function, entry.Body?.Item, SenderOf(entry.Direction, writer), values);
                Definition = found.Definition;
                Differences = found.Differences;
                Check = found.Definition is null ? SecsCheck.Unknown : found.Differences.Count == 0 ? SecsCheck.Same : SecsCheck.Different;
            }

            // 로그에 적힌 개수와 내용이 다른 곳(<L [3]인데 항목이 2개)도 다른 점으로 보인다. SMD가 없어도 본다.
            if (entry.Problem is null && entry.Notes.Count > 0)
            {
                Differences = entry.Notes.Concat(Differences).ToList();
                if (Check == SecsCheck.None || Check == SecsCheck.Same) Check = SecsCheck.Different;
            }
        }

        /// <inheritdoc />
        public event PropertyChangedEventHandler? PropertyChanged;

        public LogEntry Entry { get; }

        /// <summary>가장 맞는 정의. 없으면 null.</summary>
        public SmdMessage? Definition { get; }

        public SecsCheck Check { get; }

        /// <summary>정의와 다른 점(읽지 못했으면 그 까닭).</summary>
        public IReadOnlyList<string> Differences { get; }

        public string Time => Entry.Time ?? string.Empty;

        /// <summary>날짜를 뺀 시각(HH:mm:ss.fff). 날짜로 시작하지 않으면 <see cref="TimeText"/> 그대로다.</summary>
        public string ShortTime
        {
            get
            {
                var time = TimeText;
                return time.Length > 11 && time[4] == '-' && time[7] == '-' && time[10] == ' ' ? time.Substring(11) : time;
            }
        }

        /// <summary>로그 뷰어의 시각. 구분 글자 없이 붙여 쓴 시각(221530123)은 읽기 쉽게 끊어 보인다(22:15:30.123). 그 밖에는 적힌 대로다.</summary>
        public string TimeText
        {
            get
            {
                var time = Time.Trim();
                if (time.Length == 0 || !time.All(c => c >= '0' && c <= '9')) return Time;
                string Clock(string text) => text.Substring(0, 2) + ":" + text.Substring(2, 2) + ":" + text.Substring(4, 2) + (text.Length > 6 ? "." + text.Substring(6) : string.Empty);
                switch (time.Length)
                {
                    case 6:
                    case 9:
                        return Clock(time);
                    case 14:
                    case 17:
                        return time.Substring(0, 4) + "-" + time.Substring(4, 2) + "-" + time.Substring(6, 2) + " " + Clock(time.Substring(8));
                    default:
                        return Time;
                }
            }
        }

        public string DirectionText => Entry.DirectionText;

        /// <summary>방향 그림(Segoe MDL2): 보냄은 위로, 받음은 아래로. 방향을 모르면 없다.</summary>
        public string DirectionGlyph => Entry.Direction == LogDirection.Sent ? "\uE74A" : Entry.Direction == LogDirection.Received ? "\uE74B" : string.Empty;

        /// <summary>보냄이면 참(색을 고를 때 쓴다).</summary>
        public bool IsSent => Entry.Direction == LogDirection.Sent;

        public string SxFy => Entry.SxFy;

        public string Name => Definition?.Name ?? string.Empty;

        public string SystemBytes => Entry.SystemBytesText;

        /// <summary>비교 칸의 글.</summary>
        public string CheckText
        {
            get
            {
                switch (Check)
                {
                    case SecsCheck.Same: return "맞음";
                    case SecsCheck.Different: return "다름 " + Differences.Count;
                    case SecsCheck.Unknown: return "정의 없음";
                    case SecsCheck.Unreadable: return "읽지 못함";
                    default: return string.Empty;
                }
            }
        }

        /// <summary>비교 칸의 색: 맞음은 success, 다름은 warning, 읽지 못함은 danger, 정의 없음은 muted. 비교하지 않았으면 빈 글(칸을 비운다).</summary>
        public string CheckTone
        {
            get
            {
                switch (Check)
                {
                    case SecsCheck.Same: return "success";
                    case SecsCheck.Different: return "warning";
                    case SecsCheck.Unreadable: return "danger";
                    case SecsCheck.Unknown: return "muted";
                    default: return string.Empty;
                }
            }
        }

        /// <summary>비교 칸의 풍선 도움말.</summary>
        public string? CheckTip => Differences.Count == 0 ? null : string.Join("\n", Differences);

        /// <summary>문제가 있는 줄인지(다름, 정의 없음, 읽지 못함).</summary>
        public bool IsProblem => Check == SecsCheck.Different || Check == SecsCheck.Unknown || Check == SecsCheck.Unreadable;

        /// <summary>요청·응답 짝. 로그 뷰어가 채운다. 주고받은 메시지 목록에서는 답을 받지 못한 요청만 채운다.</summary>
        public SecsPair Pair { get; set; } = SecsPair.None;

        /// <summary>이미 보이는 줄을 답을 받지 못한 요청으로 바꾼다.</summary>
        public void MarkNoReply(string tip)
        {
            Pair = SecsPair.Unanswered;
            _noReplyTip = tip;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }

        /// <summary>응답 칸의 글(걸린 시간, 답 없음, 요청 없음).</summary>
        public string PairText => Pair.Text;

        /// <summary>응답 칸의 풍선 도움말.</summary>
        public string? PairTip
        {
            get
            {
                switch (Pair.Kind)
                {
                    case PairKind.Request: return "응답을 받았다" + (Pair.Elapsed is null ? "(시각을 읽지 못해 걸린 시간은 모른다)." : ". 요청에서 응답까지 걸린 시간이다.");
                    case PairKind.Reply: return "요청에 맞는 응답이다" + (Pair.Elapsed is null ? "(시각을 읽지 못해 걸린 시간은 모른다)." : ". 요청에서 이 응답까지 걸린 시간이다.");
                    case PairKind.NoReply: return _noReplyTip ?? "응답을 바란 요청(W)인데 로그에 응답이 없다.";
                    case PairKind.NoRequest: return "로그에 이 응답의 요청이 없다(로그가 중간부터 시작했을 수 있다).";
                    default: return null;
                }
            }
        }

        /// <summary>응답이 없는 요청인지(색을 고를 때 쓴다).</summary>
        public bool IsUnanswered => Pair.Kind == PairKind.NoReply;

        /// <summary>짝이 없는 줄인지(답 없는 요청, 요청 없는 응답).</summary>
        public bool IsUnpaired => Pair.Kind == PairKind.NoReply || Pair.Kind == PairKind.NoRequest;

        /// <summary>본문 미리 보기 한 줄.</summary>
        public string Preview => Entry.Body is null ? string.Empty : SmlText.WriteLine(Entry.Body.Item);

        /// <summary>고른 줄 아래에 보일 글: 다른 점과 본문(정의가 맞으면 항목 이름을 붙인다).</summary>
        public string BodyText
        {
            get
            {
                if (_body is not null) return _body;
                var lines = new List<string>();
                if (Differences.Count > 0) lines.AddRange(Differences.Select(d => "! " + d));
                if (Entry.Body is not null)
                {
                    if (lines.Count > 0) lines.Add(string.Empty);
                    lines.Add(SmlText.Write(Entry.Body.Item, Check == SecsCheck.Same ? Definition?.Body : null));
                }
                else if (Entry.Problem is null)
                {
                    lines.Add("(본문 없음)");
                }

                return _body = string.Join("\n", lines);
            }
        }

        /// <summary>찾기 글이 든 줄인지. 낱말을 띄어 쓰면 모두 들어 있어야 한다.</summary>
        public bool Matches(string search)
        {
            if (string.IsNullOrWhiteSpace(search)) return true;
            var text = Time + " " + TimeText + " " + DirectionText + " " + SxFy.Replace(" ", string.Empty) + " " + SxFy + " " + Name + " " + SystemBytes + " " + CheckText + " " + PairText + " " + Preview;
            return search.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).All(word => text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>그 방향의 메시지를 보낸 쪽. 방향을 모르면 null.</summary>
        public static EquipmentRole? SenderOf(LogDirection direction, EquipmentRole writer)
        {
            if (direction == LogDirection.Unknown) return null;
            if (direction == LogDirection.Sent) return writer;
            return writer == EquipmentRole.Host ? EquipmentRole.Equipment : EquipmentRole.Host;
        }
    }

    /// <summary>본문 항목 목록의 한 줄(들여쓰기로 깊이를 보인다).</summary>
    public sealed class SecsItemRow
    {
        public SecsItemRow(SmdItem item, int depth)
        {
            Item = item;
            Indent = new Thickness(depth * 18, 0, 0, 0);
        }

        public SmdItem Item { get; }

        public Thickness Indent { get; }

        /// <summary>맨 위 항목부터 차례로 편 목록.</summary>
        public static List<SecsItemRow> Flatten(SmdItem? root)
        {
            var rows = new List<SecsItemRow>();
            if (root is not null) Add(rows, root, 0);
            return rows;
        }

        private static void Add(List<SecsItemRow> rows, SmdItem item, int depth)
        {
            rows.Add(new SecsItemRow(item, depth));
            foreach (var child in item.Children) Add(rows, child, depth + 1);
        }
    }
}
