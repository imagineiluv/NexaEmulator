using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace NexaSimulator.Secs
{
    /// <summary>메시지 종류 하나(Stream과 Function). 숫자 대신 이름으로 고를 때 쓴다.</summary>
    public sealed class SecsKind
    {
        internal SecsKind(byte stream, byte function, string key, string name, bool wait, string direction)
        {
            Stream = stream;
            Function = function;
            Key = key;
            Name = name;
            Wait = wait;
            Direction = direction;
        }

        public byte Stream { get; }

        public byte Function { get; }

        /// <summary>새 메시지에 붙일 이름(S6F11_EventReport).</summary>
        public string Key { get; }

        /// <summary>한글 이름(이벤트 리포트).</summary>
        public string Name { get; }

        /// <summary>요청이면 보통 W를 켠다.</summary>
        public bool Wait { get; }

        /// <summary>H-&gt;E, H&lt;-E, H&lt;-&gt;E.</summary>
        public string Direction { get; }

        public string SxFy => SecsKinds.Format(Stream, Function);

        /// <summary>이 방향으로 오간 메시지의 이름. 보통과 반대 방향이면 "(장비가 보냄)" 같은 말을 뺀다.</summary>
        public string NameFor(string direction)
        {
            var side = Name.LastIndexOf("(", StringComparison.Ordinal);
            return direction == Direction || side < 0 || !Name.EndsWith("가 보냄)", StringComparison.Ordinal) ? Name : Name.Substring(0, side);
        }

        public override string ToString() => SxFy + "  " + Name;
    }

    /// <summary>
    /// 이름으로 고를 수 있는 메시지 종류. 표준 메시지(<see cref="SecsPresets"/>)에 본문 예시가 없는 종류를 더했다.
    /// 목록에 없는 종류도 S99F1처럼 적어서 쓸 수 있다.
    /// </summary>
    public static class SecsKinds
    {
        private const string ToEquipment = "H->E";
        private const string ToHost = "H<-E";
        private const string Both = "H<->E";

        private static readonly Regex Notation = new Regex(@"^\s*S?\s*(\d{1,3})\s*[F/,.]\s*(\d{1,3})(?=\s|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>모든 종류. Stream, Function 차례다.</summary>
        public static IReadOnlyList<SecsKind> All { get; } = SecsPresets.All
            .Select(p => new SecsKind(p.Stream, p.Function, p.Name, p.Description, p.Wait, p.Direction))
            .Concat(Pairs())
            .OrderBy(k => k.Stream).ThenBy(k => k.Function)
            .ToList();

        public static string Format(byte stream, byte function) =>
            "S" + stream.ToString(CultureInfo.InvariantCulture) + "F" + function.ToString(CultureInfo.InvariantCulture);

        /// <summary>목록에 있는 종류. 없으면 null.</summary>
        public static SecsKind? Find(byte stream, byte function) => All.FirstOrDefault(k => k.Stream == stream && k.Function == function);

        /// <summary>칸에 보일 글(S6F11  이벤트 리포트). 이름을 모르면 SxFy만.</summary>
        public static string Describe(byte stream, byte function) =>
            Find(stream, function)?.ToString() ?? Format(stream, function) + (function == 0 ? "  중단" : string.Empty);

        /// <summary>글 앞의 SxFy를 읽는다. "S6F11", "s6f11 이벤트 리포트", "6/11"을 받는다.</summary>
        public static bool TryParse(string? text, out byte stream, out byte function)
        {
            stream = function = 0;
            var match = Notation.Match(text ?? string.Empty);
            return match.Success &&
                   byte.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out stream) && stream <= 127 &&
                   byte.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out function);
        }

        /// <summary>
        /// 이름이나 번호로 찾는다. 글에 SxFy가 다 적혀 있으면 그 번호로 시작하는 것만(똑같은 것을 맨 앞에), 아니면 낱말이 모두 든 것.
        /// </summary>
        public static IReadOnlyList<SecsKind> Search(string? text)
        {
            if (TryParse(text, out var stream, out var function))
            {
                var typed = Format(stream, function);
                return All.Where(k => k.SxFy.StartsWith(typed, StringComparison.Ordinal)).ToList();
            }

            var words = (text ?? string.Empty).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return All.Where(k => words.All(w =>
                k.SxFy.StartsWith(w, StringComparison.OrdinalIgnoreCase) ||
                k.Name.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                k.Key.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
        }

        private static IEnumerable<SecsKind> Pairs() => new[]
        {
            Pair(1, 11, "StatusNamelist", "상태 값 이름 목록", ToEquipment),
            Pair(1, 21, "DataVariableNamelist", "데이터 값 이름 목록", ToEquipment),
            Pair(1, 23, "EventNamelist", "이벤트 이름 목록", ToEquipment),
            Pair(2, 21, "RemoteCommand", "원격 명령(옛 방식)", ToEquipment),
            Pair(2, 23, "TraceInitialize", "주기 수집 설정", ToEquipment),
            Pair(2, 25, "LoopbackTest", "되돌려 받기 시험", Both),
            Pair(2, 29, "ConstantNamelist", "장비 상수 이름 목록", ToEquipment),
            Pair(2, 39, "MultiBlockInquire", "긴 메시지 전송 허가(호스트가 보냄)", ToEquipment),
            Pair(2, 43, "ResetSpooling", "스풀링 대상 설정", ToEquipment),
            Pair(2, 45, "DefineLimits", "한계 값 설정", ToEquipment),
            Pair(2, 47, "LimitsRequest", "한계 값 묻기", ToEquipment),
            Pair(2, 49, "EnhancedRemoteCommand", "확장 원격 명령", ToEquipment),
            Pair(3, 17, "CarrierAction", "캐리어 동작 요청", ToEquipment),
            Pair(3, 25, "PortAction", "포트 동작 요청", ToEquipment),
            Pair(3, 27, "ChangeAccess", "포트 접근 방식 변경", ToEquipment),
            Pair(5, 5, "ListAlarms", "알람 목록", ToEquipment),
            Pair(5, 7, "ListEnabledAlarms", "켜진 알람 목록", ToEquipment),
            Pair(6, 1, "TraceData", "주기 수집 데이터", ToHost),
            Pair(6, 5, "MultiBlockInquire", "긴 메시지 전송 허가(장비가 보냄)", ToHost),
            Pair(6, 15, "EventReportRequest", "이벤트 리포트 요청", ToEquipment),
            Pair(6, 19, "ReportRequest", "리포트 하나 요청", ToEquipment),
            Pair(6, 23, "SpooledDataRequest", "스풀 데이터 요청·삭제", ToEquipment),
            Pair(7, 1, "ProcessProgramInquire", "레시피 전송 허가", Both),
            Pair(7, 3, "ProcessProgramSend", "레시피 보내기", Both),
            Pair(7, 5, "ProcessProgramRequest", "레시피 요청", Both),
            Pair(7, 17, "DeleteProcessProgram", "레시피 삭제", ToEquipment),
            Pair(7, 19, "ProcessProgramList", "레시피 목록", ToEquipment),
            Pair(7, 23, "FormattedProcessProgramSend", "레시피 보내기(항목별)", Both),
            Pair(7, 25, "FormattedProcessProgramRequest", "레시피 요청(항목별)", Both),
            Pair(10, 5, "TerminalDisplayMulti", "단말에 여러 줄 글 보이기", ToEquipment),
            Pair(14, 1, "GetAttribute", "객체 속성 읽기", Both),
            Pair(14, 3, "SetAttribute", "객체 속성 쓰기", Both),
            Pair(14, 9, "CreateObject", "객체 만들기", Both),
            Pair(14, 11, "DeleteObject", "객체 삭제", Both),
            Pair(16, 5, "ProcessJobCommand", "프로세스 잡 명령", ToEquipment),
            Pair(16, 11, "ProcessJobCreate", "프로세스 잡 만들기", ToEquipment),
            Pair(16, 15, "ProcessJobMultiCreate", "프로세스 잡 여러 개 만들기", ToEquipment),
            Pair(16, 17, "ProcessJobDequeue", "프로세스 잡 대기 취소", ToEquipment),
            Pair(16, 19, "ProcessJobList", "프로세스 잡 목록", ToEquipment),
            Pair(16, 27, "ControlJobCommand", "컨트롤 잡 명령", ToEquipment),
        }.SelectMany(p => p).Concat(new[]
        {
            Error(1, "UnknownDeviceId", "오류: 모르는 Device ID"),
            Error(3, "UnknownStream", "오류: 모르는 Stream"),
            Error(5, "UnknownFunction", "오류: 모르는 Function"),
            Error(7, "IllegalData", "오류: 본문 해석 불가"),
            Error(9, "TransactionTimeout", "오류: 응답 시간 초과(T3)"),
            Error(11, "DataTooLong", "오류: 너무 긴 데이터"),
            Error(13, "ConversationTimeout", "오류: 대화 시간 초과"),
        });

        /// <summary>요청과 그 답. 답은 반대쪽이 보낸다.</summary>
        private static SecsKind[] Pair(byte stream, byte function, string key, string name, string direction)
        {
            var reply = (byte)(function + 1);
            var back = direction == ToEquipment ? ToHost : direction == ToHost ? ToEquipment : Both;
            return new[]
            {
                new SecsKind(stream, function, Format(stream, function) + "_" + key, name, true, direction),
                new SecsKind(stream, reply, Format(stream, reply) + "_" + key + "Reply", name + " 답", false, back),
            };
        }

        private static SecsKind Error(byte function, string key, string name) => new SecsKind(9, function, Format(9, function) + "_" + key, name, false, ToHost);
    }
}
