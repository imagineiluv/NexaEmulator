using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using NexaEmulator.Tags;
using NexaLogic.Plc.Simulator;

namespace NexaEmulator.Runtime
{
    /// <summary>통신 이상을 넣을 요청.</summary>
    public enum FaultScope
    {
        /// <summary>모든 요청.</summary>
        All,

        /// <summary>읽기 명령(04xx)만.</summary>
        Reads,

        /// <summary>쓰기 명령(14xx)만.</summary>
        Writes,
    }

    /// <summary>고른 요청에 돌려줄 응답.</summary>
    public enum FaultResponse
    {
        /// <summary>시뮬레이터 응답 그대로(지연만 넣을 때).</summary>
        Normal,

        /// <summary>요청을 시뮬레이터에 넘기지 않고 이상 종료 코드로 응답한다(쓰기는 메모리에 들어가지 않는다).</summary>
        ErrorEndCode,

        /// <summary>요청을 버리고 응답하지 않는다(클라이언트는 시간 초과를 겪는다).</summary>
        NoResponse,

        /// <summary>
        /// 시뮬레이터 응답을 깨뜨려 보낸다: 종료 코드 뒤 데이터의 바이트를 뒤집는다(바이너리는 비트 반전, ASCII는 16진 글자 반전).
        /// 데이터가 없는 응답(쓰기)은 서브헤더를 깨뜨린다. 쓰기는 메모리에 들어간다.
        /// </summary>
        Corrupt,

        /// <summary>시뮬레이터 응답의 앞 절반만 보내고 그 연결을 끊는다(프레임이 끊긴 채 오는 것).</summary>
        Partial,
    }

    /// <summary>
    /// 장치 하나에 넣는 통신 이상. 화면에서 켜고 끄며, <see cref="PlcDevice.SetFaults"/>로 적용한다.
    /// 응답 지연·오류 응답·응답 안 함은 <see cref="Scope"/>와 <see cref="Tag"/>로 고른 요청에만, 주기 끊기는 모든 연결에 넣는다.
    /// </summary>
    public sealed class CommFaults
    {
        public const int MaxDelayMs = 60000;
        public const int MaxDisconnectSeconds = 3600;
        public const int MaxWindowSeconds = 86400;

        public FaultScope Scope { get; set; }

        /// <summary>
        /// 이 태그(블록)와 주소가 겹치는 읽기·쓰기만 고른다: 일괄(0401·1401), 랜덤(0403·1402), 다중 블록(0406·1406).
        /// 랜덤·다중 블록은 요청에 적힌 장치 중 하나라도 겹치면 고른다. 비우면 주소로 고르지 않는다.
        /// </summary>
        public string? Tag { get; set; }

        /// <summary>고른 요청의 응답을 이만큼 늦게 보낸다(ms). 쓰기는 바로 메모리에 들어가고 응답만 늦다.</summary>
        public int DelayMs { get; set; }

        public FaultResponse Response { get; set; }

        /// <summary><see cref="FaultResponse.ErrorEndCode"/>일 때 돌려줄 종료 코드(예: C059 명령 오류, C056 범위 밖, C05B 장치 오류).</summary>
        public ushort EndCode { get; set; } = 0xC059;

        /// <summary>고른 요청 중 앞의 이만큼에만 넣는다. 0이면 끌 때까지 계속.</summary>
        public int Count { get; set; }

        /// <summary>이 간격(초)마다 모든 클라이언트 연결을 끊는다. 0이면 끊지 않는다.</summary>
        public int DisconnectEverySeconds { get; set; }

        /// <summary>고른 요청마다 이 확률(%)로만 넣는다. 100이면 모두. 횟수는 실제로 넣은 것만 센다.</summary>
        public int Probability { get; set; } = 100;

        /// <summary>이 MC 명령만 고른다(16진 4자리를 쉼표로, 예: "0401, 1406"). 비우면 명령으로 고르지 않는다.</summary>
        public string? Commands { get; set; }

        /// <summary>적용하고 이만큼(초) 지난 뒤부터 넣는다. 0이면 바로.</summary>
        public int StartAfterSeconds { get; set; }

        /// <summary>넣기 시작해 이만큼(초) 동안만 넣는다. 0이면 끌 때까지. 주기 끊기에도 같이 쓴다.</summary>
        public int DurationSeconds { get; set; }

        /// <summary>요청에 넣는 이상(지연·오류·응답 안 함·깨진 응답·부분 응답)이 있는지.</summary>
        public bool AffectsRequests => DelayMs > 0 || Response != FaultResponse.Normal;

        /// <summary>적용하고 <paramref name="elapsed"/>가 지난 지금 넣을 때인지(시간 창).</summary>
        public bool InWindow(TimeSpan elapsed) =>
            elapsed.TotalSeconds >= StartAfterSeconds && (DurationSeconds == 0 || elapsed.TotalSeconds < StartAfterSeconds + DurationSeconds);

        public bool IsActive => AffectsRequests || DisconnectEverySeconds > 0;

        public CommFaults Clone() => (CommFaults)MemberwiseClone();

        /// <summary>값이 범위를 벗어나면 <see cref="ArgumentException"/>.</summary>
        public void Validate()
        {
            if (DelayMs < 0 || DelayMs > MaxDelayMs) throw new ArgumentException("응답 지연은 0~" + MaxDelayMs + "ms다.");
            if (Count < 0) throw new ArgumentException("횟수는 0 이상이다(0은 계속).");
            if (DisconnectEverySeconds < 0 || DisconnectEverySeconds > MaxDisconnectSeconds)
                throw new ArgumentException("주기 끊기는 0~" + MaxDisconnectSeconds + "초다.");
            if (Response == FaultResponse.ErrorEndCode && EndCode == 0) throw new ArgumentException("오류 응답의 종료 코드는 0이 아니어야 한다.");
            if (!Enum.IsDefined(typeof(FaultResponse), Response)) throw new ArgumentException("응답 " + (int)Response + "는 없는 값이다.");
            if (Probability < 1 || Probability > 100) throw new ArgumentException("확률은 1~100%다.");
            if (StartAfterSeconds < 0 || StartAfterSeconds > MaxWindowSeconds) throw new ArgumentException("시작은 0~" + MaxWindowSeconds + "초다.");
            if (DurationSeconds < 0 || DurationSeconds > MaxWindowSeconds) throw new ArgumentException("동안은 0~" + MaxWindowSeconds + "초다(0은 끌 때까지).");
            ParseCommands(Commands);
        }

        /// <summary>"0401, 1406"처럼 적은 명령들. 비었으면 빈 목록. 틀리면 <see cref="ArgumentException"/>.</summary>
        public static IReadOnlyList<ushort> ParseCommands(string? text)
        {
            var result = new List<ushort>();
            if (string.IsNullOrWhiteSpace(text)) return result;
            foreach (var part in text!.Split(new[] { ',', ';', ' ', '·' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var s = part.Trim();
                if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
                if (s.Length != 4 || !ushort.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
                    throw new ArgumentException("명령 '" + part.Trim() + "'는 0401 같은 16진 4자리가 아니다(쉼표로 나눈다).");
                if (!result.Contains(code)) result.Add(code);
            }

            return result;
        }

        /// <summary>화면·기록에 쓸 한 줄 설명.</summary>
        public string Describe()
        {
            if (!IsActive) return "없음";
            var parts = new List<string>();
            if (AffectsRequests)
            {
                var target = Scope == FaultScope.Reads ? "읽기" : Scope == FaultScope.Writes ? "쓰기" : "모든 요청";
                var filters = new List<string>();
                if (!string.IsNullOrWhiteSpace(Tag)) filters.Add(Tag!.Trim());
                var commands = SafeCommands();
                if (commands.Count > 0) filters.Add("명령 " + string.Join("·", commands.Select(c => c.ToString("X4", CultureInfo.InvariantCulture))));
                if (filters.Count > 0) target += "(" + string.Join(", ", filters) + ")";
                var what = new List<string>();
                if (DelayMs > 0) what.Add(DelayMs.ToString(CultureInfo.InvariantCulture) + "ms 지연");
                if (Response == FaultResponse.ErrorEndCode) what.Add("오류 " + EndCode.ToString("X4", CultureInfo.InvariantCulture) + " 응답");
                if (Response == FaultResponse.NoResponse) what.Add("응답 안 함");
                if (Response == FaultResponse.Corrupt) what.Add("깨진 응답");
                if (Response == FaultResponse.Partial) what.Add("응답 절반 뒤 끊기");
                var limits = new List<string>();
                if (Probability < 100) limits.Add(Probability.ToString(CultureInfo.InvariantCulture) + "% 확률");
                if (Count > 0) limits.Add("앞 " + Count.ToString(CultureInfo.InvariantCulture) + "번");
                parts.Add(target + ": " + string.Join(", ", what) + (limits.Count > 0 ? " (" + string.Join(", ", limits) + ")" : string.Empty));
            }

            if (DisconnectEverySeconds > 0) parts.Add(DisconnectEverySeconds.ToString(CultureInfo.InvariantCulture) + "초마다 끊기");
            if (StartAfterSeconds > 0 || DurationSeconds > 0)
                parts.Add((StartAfterSeconds > 0 ? StartAfterSeconds.ToString(CultureInfo.InvariantCulture) + "초 뒤부터 " : string.Empty) +
                          (DurationSeconds > 0 ? DurationSeconds.ToString(CultureInfo.InvariantCulture) + "초 동안" : "끌 때까지"));
            return string.Join(" · ", parts);
        }

        private IReadOnlyList<ushort> SafeCommands()
        {
            try
            {
                return ParseCommands(Commands);
            }
            catch (ArgumentException)
            {
                return Array.Empty<ushort>();
            }
        }

        /// <summary>"C059"나 "0xC059" 같은 16진 종료 코드를 읽는다.</summary>
        public static bool TryParseEndCode(string? text, out ushort code)
        {
            code = 0;
            var s = (text ?? string.Empty).Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            return s.Length > 0 && ushort.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code) && code != 0;
        }
    }

    /// <summary>클라이언트 접속·끊김 알림.</summary>
    public sealed class ClientConnectionEventArgs : EventArgs
    {
        public ClientConnectionEventArgs(int connectionId, EndPoint? remoteEndPoint)
        {
            ConnectionId = connectionId;
            RemoteEndPoint = remoteEndPoint;
            Timestamp = DateTimeOffset.Now;
        }

        /// <summary>장치 안에서 접속마다 1부터 붙이는 번호. 접속과 끊김 알림을 짝지을 때 쓴다.</summary>
        public int ConnectionId { get; }

        public EndPoint? RemoteEndPoint { get; }

        public DateTimeOffset Timestamp { get; }
    }

    /// <summary>통신 이상을 넣었다는 알림(오류 응답, 응답 안 함, 끊기, 지연 시작).</summary>
    public sealed class FaultInjectedEventArgs : EventArgs
    {
        public FaultInjectedEventArgs(int connectionId, EndPoint? remoteEndPoint, string message)
        {
            ConnectionId = connectionId;
            RemoteEndPoint = remoteEndPoint;
            Message = message;
            Timestamp = DateTimeOffset.Now;
        }

        public int ConnectionId { get; }

        public EndPoint? RemoteEndPoint { get; }

        public string Message { get; }

        public DateTimeOffset Timestamp { get; }
    }

    /// <summary>적용한 통신 이상과 주소로 고를 블록.</summary>
    internal sealed class FaultPlan
    {
        public static readonly FaultPlan None = new FaultPlan(new CommFaults(), null);

        public FaultPlan(CommFaults faults, PlcBlock? block)
        {
            Faults = faults.Clone();
            Block = block;
            Commands = new HashSet<ushort>(CommFaults.ParseCommands(faults.Commands));
        }

        /// <summary>고를 명령. 비었으면 명령으로 고르지 않는다.</summary>
        public HashSet<ushort> Commands { get; }

        public CommFaults Faults { get; }

        public PlcBlock? Block { get; }

        public bool Matches(McRequest request)
        {
            if (Faults.Scope == FaultScope.Reads && !request.IsRead) return false;
            if (Faults.Scope == FaultScope.Writes && !request.IsWrite) return false;
            if (Commands.Count > 0 && !Commands.Contains(request.Command)) return false;
            if (Block is null) return true;
            foreach (var range in request.Ranges)
                if (Block.Overlaps(range.Device, range.Head, range.Count)) return true;
            return false;
        }
    }
}
