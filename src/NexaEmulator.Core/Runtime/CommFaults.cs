using System;
using System.Collections.Generic;
using System.Globalization;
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
    }

    /// <summary>
    /// 장치 하나에 넣는 통신 이상. 화면에서 켜고 끄며, <see cref="PlcDevice.SetFaults"/>로 적용한다.
    /// 응답 지연·오류 응답·응답 안 함은 <see cref="Scope"/>와 <see cref="Tag"/>로 고른 요청에만, 주기 끊기는 모든 연결에 넣는다.
    /// </summary>
    public sealed class CommFaults
    {
        public const int MaxDelayMs = 60000;
        public const int MaxDisconnectSeconds = 3600;

        public FaultScope Scope { get; set; }

        /// <summary>이 태그(블록)와 주소가 겹치는 일괄 읽기·쓰기(0401·1401)만 고른다. 비우면 주소로 고르지 않는다.</summary>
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

        /// <summary>요청에 넣는 이상(지연·오류·응답 안 함)이 있는지.</summary>
        public bool AffectsRequests => DelayMs > 0 || Response != FaultResponse.Normal;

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
        }

        /// <summary>화면·기록에 쓸 한 줄 설명.</summary>
        public string Describe()
        {
            if (!IsActive) return "없음";
            var parts = new List<string>();
            if (AffectsRequests)
            {
                var target = Scope == FaultScope.Reads ? "읽기" : Scope == FaultScope.Writes ? "쓰기" : "모든 요청";
                if (!string.IsNullOrWhiteSpace(Tag)) target += "(" + Tag!.Trim() + ")";
                var what = new List<string>();
                if (DelayMs > 0) what.Add(DelayMs.ToString(CultureInfo.InvariantCulture) + "ms 지연");
                if (Response == FaultResponse.ErrorEndCode) what.Add("오류 " + EndCode.ToString("X4", CultureInfo.InvariantCulture) + " 응답");
                if (Response == FaultResponse.NoResponse) what.Add("응답 안 함");
                parts.Add(target + ": " + string.Join(", ", what) + (Count > 0 ? " (앞 " + Count.ToString(CultureInfo.InvariantCulture) + "번)" : string.Empty));
            }

            if (DisconnectEverySeconds > 0) parts.Add(DisconnectEverySeconds.ToString(CultureInfo.InvariantCulture) + "초마다 끊기");
            return string.Join(" · ", parts);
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
        }

        public CommFaults Faults { get; }

        public PlcBlock? Block { get; }

        public bool Matches(McRequest request)
        {
            if (Faults.Scope == FaultScope.Reads && !request.IsRead) return false;
            if (Faults.Scope == FaultScope.Writes && !request.IsWrite) return false;
            if (Block is null) return true;
            if (request.Device is null) return false;
            var device = request.Device.Value;
            var points = request.WordUnit && McDeviceInfo.IsBitDevice(device) ? request.Points * 16 : request.Points;
            return Block.Overlaps(device, request.Head, points);
        }
    }
}
