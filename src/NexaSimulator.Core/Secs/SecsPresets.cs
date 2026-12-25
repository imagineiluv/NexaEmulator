using System;
using System.Collections.Generic;
using System.Linq;

namespace NexaSimulator.Secs
{
    /// <summary>SMD에 바로 넣을 수 있는 표준 메시지 하나. 본문 값은 예시라서 넣은 뒤 고쳐 쓴다.</summary>
    public sealed class SecsPreset
    {
        internal SecsPreset(string name, string description, byte stream, byte function, bool wait, string direction, string? body)
        {
            Name = name;
            Description = description;
            Stream = stream;
            Function = function;
            Wait = wait;
            Direction = direction;
            Body = body;
        }

        /// <summary>메시지 이름.</summary>
        public string Name { get; }

        /// <summary>설명.</summary>
        public string Description { get; }

        public byte Stream { get; }

        public byte Function { get; }

        /// <summary>W 비트.</summary>
        public bool Wait { get; }

        /// <summary>H-&gt;E, H&lt;-E, H&lt;-&gt;E.</summary>
        public string Direction { get; }

        /// <summary>본문 글(<c>&lt;L 이름=&lt;A "x"&gt; …&gt;</c>). 본문이 없으면 null.</summary>
        public string? Body { get; }

        /// <summary>목록에 보일 한 줄.</summary>
        public string Label => "S" + Stream + "F" + Function + (Wait ? " W" : string.Empty) + "  " + Description;

        /// <summary>SMD에 넣는다. 같은 이름이 있으면 뒤에 _2, _3을 붙인다.</summary>
        public SmdMessage AddTo(SmdFile file)
        {
            if (file is null) throw new ArgumentNullException(nameof(file));
            var message = file.Add(file.UniqueName(Name), Stream, Function, Wait, Direction);
            message.Description = Description;
            FillBody(message);
            return message;
        }

        /// <summary>메시지의 본문을 예시로 바꾼다. 본문이 없는 종류면 그대로 두고 거짓을 돌려준다.</summary>
        public bool FillBody(SmdMessage message)
        {
            if (message is null) throw new ArgumentNullException(nameof(message));
            if (Body is null) return false;
            var body = SmlText.Read(Body);
            message.SetBody(body.Item, body);
            return true;
        }
    }

    /// <summary>자주 쓰는 표준 메시지(SEMI E5의 Stream·Function과 본문 구조). 요청과 응답을 나란히 둔다.</summary>
    public static class SecsPresets
    {
        private const string ToEquipment = "H->E";
        private const string ToHost = "H<-E";
        private const string Both = "H<->E";

        /// <summary>모든 표준 메시지. Stream, Function 차례다.</summary>
        public static IReadOnlyList<SecsPreset> All { get; } = new[]
        {
            new SecsPreset("S1F1_AreYouThere", "살아 있는지 묻기", 1, 1, true, Both, null),
            new SecsPreset("S1F2_OnLineData", "살아 있음(장비의 답)", 1, 2, false, ToHost, "<L MDLN=<A \"NEXASIM\"> SOFTREV=<A \"1.0\">>"),
            new SecsPreset("S1F3_StatusRequest", "상태 값(SV) 묻기", 1, 3, true, ToEquipment, "<L SVID=<U4 1>>"),
            new SecsPreset("S1F4_StatusData", "상태 값 답", 1, 4, false, ToHost, "<L SV=<A \"\">>"),
            new SecsPreset("S1F13_EstablishComm", "통신 시작 요청(장비가 보냄)", 1, 13, true, ToHost, "<L MDLN=<A \"NEXASIM\"> SOFTREV=<A \"1.0\">>"),
            new SecsPreset("S1F14_EstablishCommAck", "통신 시작 답(호스트가 보냄)", 1, 14, false, ToEquipment, "<L COMMACK=<B 0x00> <L>>"),
            new SecsPreset("S1F15_RequestOffLine", "오프라인 요청", 1, 15, true, ToEquipment, null),
            new SecsPreset("S1F16_OffLineAck", "오프라인 답", 1, 16, false, ToHost, "OFLACK=<B 0x00>"),
            new SecsPreset("S1F17_RequestOnLine", "온라인 요청", 1, 17, true, ToEquipment, null),
            new SecsPreset("S1F18_OnLineAck", "온라인 답", 1, 18, false, ToHost, "ONLACK=<B 0x00>"),
            new SecsPreset("S2F13_ConstantRequest", "장비 상수(EC) 묻기", 2, 13, true, ToEquipment, "<L ECID=<U4 1>>"),
            new SecsPreset("S2F14_ConstantData", "장비 상수 답", 2, 14, false, ToHost, "<L ECV=<A \"\">>"),
            new SecsPreset("S2F15_ConstantSend", "장비 상수 바꾸기", 2, 15, true, ToEquipment, "<L <L ECID=<U4 1> ECV=<A \"\">>>"),
            new SecsPreset("S2F16_ConstantAck", "장비 상수 바꾸기 답", 2, 16, false, ToHost, "EAC=<B 0x00>"),
            new SecsPreset("S2F17_DateTimeRequest", "시각 묻기", 2, 17, true, Both, null),
            new SecsPreset("S2F18_DateTimeData", "시각 답", 2, 18, false, Both, "TIME=<A \"2026010112000000\">"),
            new SecsPreset("S2F31_DateTimeSet", "시각 맞추기", 2, 31, true, ToEquipment, "TIME=<A \"2026010112000000\">"),
            new SecsPreset("S2F32_DateTimeAck", "시각 맞추기 답", 2, 32, false, ToHost, "TIACK=<B 0x00>"),
            new SecsPreset("S2F33_DefineReport", "리포트 정의", 2, 33, true, ToEquipment, "<L DATAID=<U4 1> <L <L RPTID=<U4 1> <L VID=<U4 1>>>>>"),
            new SecsPreset("S2F34_DefineReportAck", "리포트 정의 답", 2, 34, false, ToHost, "DRACK=<B 0x00>"),
            new SecsPreset("S2F35_LinkEventReport", "이벤트에 리포트 잇기", 2, 35, true, ToEquipment, "<L DATAID=<U4 1> <L <L CEID=<U4 1> <L RPTID=<U4 1>>>>>"),
            new SecsPreset("S2F36_LinkEventReportAck", "이벤트에 리포트 잇기 답", 2, 36, false, ToHost, "LRACK=<B 0x00>"),
            new SecsPreset("S2F37_EnableEvent", "이벤트 켜기·끄기", 2, 37, true, ToEquipment, "<L CEED=<BOOLEAN True> <L CEID=<U4 1>>>"),
            new SecsPreset("S2F38_EnableEventAck", "이벤트 켜기·끄기 답", 2, 38, false, ToHost, "ERACK=<B 0x00>"),
            new SecsPreset("S2F41_HostCommand", "원격 명령", 2, 41, true, ToEquipment, "<L RCMD=<A \"START\"> <L <L CPNAME=<A \"LOTID\"> CPVAL=<A \"LOT001\">>>>"),
            new SecsPreset("S2F42_HostCommandAck", "원격 명령 답", 2, 42, false, ToHost, "<L HCACK=<B 0x00> <L>>"),
            new SecsPreset("S5F1_AlarmReport", "알람 알림", 5, 1, true, ToHost, "<L ALCD=<B 0x80> ALID=<U4 1> ALTX=<A \"ALARM\">>"),
            new SecsPreset("S5F2_AlarmAck", "알람 알림 답", 5, 2, false, ToEquipment, "ACKC5=<B 0x00>"),
            new SecsPreset("S5F3_EnableAlarm", "알람 켜기·끄기", 5, 3, true, ToEquipment, "<L ALED=<B 0x80> ALID=<U4 1>>"),
            new SecsPreset("S5F4_EnableAlarmAck", "알람 켜기·끄기 답", 5, 4, false, ToHost, "ACKC5=<B 0x00>"),
            new SecsPreset("S6F11_EventReport", "이벤트 리포트", 6, 11, true, ToHost, "<L DATAID=<U4 1> CEID=<U4 1> <L <L RPTID=<U4 1> <L V=<A \"\">>>>>"),
            new SecsPreset("S6F12_EventReportAck", "이벤트 리포트 답", 6, 12, false, ToEquipment, "ACKC6=<B 0x00>"),
            new SecsPreset("S10F1_TerminalRequest", "단말 글(장비가 보냄)", 10, 1, true, ToHost, "<L TID=<B 0x00> TEXT=<A \"HELLO\">>"),
            new SecsPreset("S10F2_TerminalRequestAck", "단말 글 답", 10, 2, false, ToEquipment, "ACKC10=<B 0x00>"),
            new SecsPreset("S10F3_TerminalDisplay", "단말에 글 보이기(호스트가 보냄)", 10, 3, true, ToEquipment, "<L TID=<B 0x00> TEXT=<A \"HELLO\">>"),
            new SecsPreset("S10F4_TerminalDisplayAck", "단말에 글 보이기 답", 10, 4, false, ToHost, "ACKC10=<B 0x00>"),
        };

        /// <summary>같은 Stream·Function의 표준 메시지. 없으면 null.</summary>
        public static SecsPreset? Find(byte stream, byte function) => All.FirstOrDefault(p => p.Stream == stream && p.Function == function);
    }
}
