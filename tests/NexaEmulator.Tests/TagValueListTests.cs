using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>태그 값 목록: 꺼낸 모양, 표 읽기, 지금 값과 맞춰 보기(바꿈·같음·건너뜀), 블록마다 한 번 쓰기, 파일 글자 코드.</summary>
    public class TagValueListTests
    {
        private static TagCatalog SampleCatalog() =>
            TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");

        private static PlcDevice NewDevice() => new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, SampleCatalog());

        [Fact]
        public async Task Exported_list_has_a_header_and_quotes_only_fields_that_need_it()
        {
            await using var device = NewDevice();
            device.WriteItem("LOT_START_REQ", "LOT_ID", "A,B\"C");
            var entries = TagListEntry.Capture(device);
            Assert.Equal(device.Catalog.Blocks.Sum(b => b.Items.Count), entries.Count);

            var tsv = TagValueList.Format(entries, '\t').Split(new[] { "\r\n" }, StringSplitOptions.None);
            Assert.Equal("장치\tIOName\t블록\t항목\t주소\t표현\t값", tsv[0]);
            Assert.Equal(entries.Count + 2, tsv.Length);
            Assert.Equal(string.Empty, tsv.Last());
            Assert.Equal("EQ01_PLC\tEQ01_LOT_START_REQ\tLOT_START_REQ\tLOT_ID\tD2001\tA×10\t\"A,B\"\"C\"", tsv.Single(l => l.Contains("\tLOT_ID\t")));
            Assert.Equal("EQ01_PLC\tEQ01_LOT_START_REQ\tLOT_START_REQ\tQTY\tD2011\tI\t0", tsv.Single(l => l.Contains("\tQTY\t")));

            var csv = TagValueList.Format(entries, ',').Split(new[] { "\r\n" }, StringSplitOptions.None);
            Assert.Equal("장치,IOName,블록,항목,주소,표현,값", csv[0]);
            Assert.Equal("EQ01_PLC,EQ01_LOT_START_REQ,LOT_START_REQ,LOT_ID,D2001,A×10,\"A,B\"\"C\"", csv.Single(l => l.Contains(",LOT_ID,")));
        }

        [Fact]
        public async Task Exported_list_reads_back_as_all_same_in_both_formats()
        {
            await using var device = NewDevice();
            device.WriteBlock(device.RequireBlock("EQ_STATUS"), "1,0,2,7");
            device.WriteBlock(device.RequireBlock("LOT_START_REQ"), "1,LOT-0001,25");
            device.WriteBlock(device.RequireBlock("PROCESS_DATA"), "25.5,123456,1.5");
            device.WriteBlock(device.RequireBlock("EQ_SIGNAL"), "1,0,1");
            var entries = TagListEntry.Capture(device);

            foreach (var separator in new[] { '\t', ',' })
            {
                var plan = TagValueList.Plan(device, TagValueList.Format(entries, separator));
                Assert.Null(plan.Problem);
                Assert.Equal(entries.Count, plan.Rows.Count);
                Assert.All(plan.Rows, r => Assert.True(r.State == TagImportState.Same, r.Line + "째 줄 " + r.Name + ": " + r.StateText + " " + r.Reason));
                Assert.Equal(2, plan.Rows[0].Line);
            }
        }

        [Fact]
        public async Task Plan_compares_with_current_values_and_explains_skipped_lines()
        {
            await using var device = NewDevice();
            device.WriteItem("EQ_STATUS", "ALARM_CODE", "0");
            var text = "블록,항목,값\r\n" +
                       "EQ_STATUS,MODE,2\r\n" +
                       "EQ_STATUS,ALARM_CODE,00\r\n" +
                       "LOT_START_REQ,QTY,abc\r\n" +
                       "NO_SUCH,X,1\r\n" +
                       "\r\n" +
                       "EQ_STATUS,NOPE,1\r\n" +
                       "eq_status,mode,3\r\n" +
                       "LOT_START_REQ,,1\r\n" +
                       "EQ01_SIGNAL,BUSY,1\r\n" +
                       "PROCESS_DATA,PRESSURE,12.5\r\n" +
                       "EQ_STATUS,RUN,1\r\n" +
                       "LOT_START_REQ,LOT_ID\r\n";
            var plan = TagValueList.Plan(device, text);
            Assert.Null(plan.Problem);

            TagImportRow At(int line) => plan.Rows.Single(r => r.Line == line);
            Assert.Equal(TagImportState.Change, At(2).State);
            Assert.Equal("0", At(2).Current);
            Assert.Equal("EQ_STATUS.MODE", At(2).Name);
            Assert.Equal(TagImportState.Same, At(3).State); // 00과 0은 같은 값이다
            Assert.Contains("표현 I에 맞지 않는다", At(4).Reason);
            Assert.Contains("'NO_SUCH'가 없다", At(5).Reason);
            Assert.DoesNotContain(plan.Rows, r => r.Line == 6); // 빈 줄은 뺀다
            Assert.Contains("항목 'NOPE'가 없다", At(7).Reason);
            Assert.Contains("2째 줄", At(8).Reason);
            Assert.Contains("항목이 3개", At(9).Reason);
            Assert.Equal(TagImportState.Change, At(10).State); // IOName으로 찾는다
            Assert.Equal("EQ_SIGNAL.BUSY", At(10).Name);
            Assert.Equal(TagImportState.Change, At(11).State);
            Assert.Equal(TagImportState.Change, At(12).State);
            Assert.Equal("값 칸이 없다.", At(13).Reason);
            Assert.Equal(new[] { 4, 1, 6 }, new[] { plan.Changes, plan.Same, plan.Skipped });

            // 맞춰 보기만 하고 쓰지 않는다.
            Assert.Equal("0", device.ReadItem("EQ_STATUS", "MODE"));

            // 쓰기: 바뀌는 블록마다 메모리 쓰기 한 번(EQ_STATUS는 MODE와 RUN을 함께).
            var blocks = new List<string>();
            device.BlockWritten += (s, e) => { lock (blocks) blocks.Add(e.Block.Name); };
            var report = plan.Apply(device);
            Assert.Empty(report.Problems);
            Assert.Equal(new[] { "EQ_STATUS.MODE = 2", "EQ_STATUS.RUN = 1", "EQ_SIGNAL.BUSY = 1", "PROCESS_DATA.PRESSURE = 12.5" }, report.Written);
            Assert.Equal(new[] { "EQ_STATUS", "EQ_SIGNAL", "PROCESS_DATA" }, blocks);
            Assert.Equal("2", device.ReadItem("EQ_STATUS", "MODE"));
            Assert.Equal("1", device.ReadItem("EQ_STATUS", "RUN"));
            Assert.Equal("1", device.ReadItem("EQ_SIGNAL", "BUSY"));
            Assert.Equal("12.5", device.ReadItem("PROCESS_DATA", "PRESSURE"));
            Assert.Equal("0", device.ReadItem("LOT_START_REQ", "QTY"));

            await using var other = new PlcDevice("EQ02_PLC", IPAddress.Loopback, 0, SampleCatalog());
            Assert.Throws<InvalidOperationException>(() => plan.Apply(other));
        }

        [Fact]
        public async Task Columns_come_from_the_header_in_any_order_or_from_the_column_count()
        {
            await using var device = NewDevice();

            // 머리줄이 있으면 열 순서는 상관없다. 다른 장치 줄은 건너뛴다.
            var plan = TagValueList.Plan(device, "값\t항목\t블록\t장치\n5\tMODE\tEQ_STATUS\tEQ01_PLC\n6\tMODE\tEQ_STATUS\tEQ02_PLC\n");
            Assert.Equal(TagImportState.Change, plan.Rows[0].State);
            Assert.Equal("5", plan.Rows[0].NewValue);
            Assert.Equal("다른 장치(EQ02_PLC)의 줄이다.", plan.Rows[1].Reason);

            // 머리줄 없이 꺼낸 모양(열 7개), 3개(블록, 항목, 값), 2개(블록 또는 블록.항목, 값).
            plan = TagValueList.Plan(device, "EQ01_PLC,EQ01_STATUS,EQ_STATUS,MODE,W1001,I,4");
            Assert.Equal("EQ_STATUS.MODE", Assert.Single(plan.Rows).Name);
            Assert.Equal("4", plan.Rows[0].NewValue);
            Assert.Equal(1, plan.Rows[0].Line);
            plan = TagValueList.Plan(device, "LOT_START_REPLY,RESULT,2");
            Assert.Equal(TagImportState.Change, Assert.Single(plan.Rows).State);
            plan = TagValueList.Plan(device, "EQ_STATUS.ALARM_CODE,9\nLOT_START_REPLY,1");
            Assert.Equal("EQ_STATUS.ALARM_CODE", plan.Rows[0].Name);
            Assert.Equal(TagImportState.Change, plan.Rows[0].State);
            Assert.Contains("항목이 2개", plan.Rows[1].Reason);

            Assert.Equal("목록이 비어 있다.", TagValueList.Plan(device, "\r\n\r\n").Problem);
            Assert.Contains("블록·항목·값 열을 알 수 없다", TagValueList.Plan(device, "a,b,c,d").Problem);
            Assert.Equal("머리줄만 있고 값 줄이 없다.", TagValueList.Plan(device, "블록,값\n").Problem);
        }

        [Fact]
        public void Table_reader_keeps_quoted_separators_line_breaks_and_line_numbers()
        {
            var rows = TagValueList.ParseTable("﻿a,\"b,1\",\"say \"\"hi\"\"\"\r\n\r\nc,\"two\r\nlines\",x\"y\nlast");
            Assert.Equal(new[] { 1, 3, 5 }, rows.Select(r => r.Key));
            Assert.Equal(new[] { "a", "b,1", "say \"hi\"" }, rows[0].Value);
            Assert.Equal(new[] { "c", "two\r\nlines", "x\"y" }, rows[1].Value);
            Assert.Equal(new[] { "last" }, rows[2].Value);

            // 첫 줄에 탭이 있으면 탭 구분이다(쉼표는 값의 일부).
            var tabs = TagValueList.ParseTable("a\tb\n1,2\t \n");
            Assert.Equal(new[] { "1,2", " " }, tabs[1].Value);
        }

        [Fact]
        public void File_bytes_are_read_by_bom_then_utf8_then_korean_code_page()
        {
            const string text = "블록,값\r\nLOT,가나다";
            Assert.Equal(text, TagValueList.Decode(new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray()));
            Assert.Equal(text, TagValueList.Decode(Encoding.UTF8.GetBytes(text)));
            Assert.Equal(text, TagValueList.Decode(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray()));
            Assert.Equal(text, TagValueList.Decode(Encoding.GetEncoding(949).GetBytes(text)));
        }
    }
}
