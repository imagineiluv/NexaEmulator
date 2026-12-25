using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using NexaSimulator.Desktop.ViewModels;
using NexaSimulator.Runtime;
using NexaSimulator.Secs;
using NexaGEM.Abstractions;
using NexaGEM.SecsCore.Diagnostics;
using Xunit;

namespace NexaSimulator.Tests
{
    public class SecsLogTests
    {
        private static readonly Item Everything = Item.L(
            Item.A("a \"b\" C:\\new\r\n>"), Item.J("j"), Item.B(0, 255), Item.Boolean(true, false),
            Item.U1(1), Item.U2(2, 3), Item.U4(4), Item.U8(ulong.MaxValue), Item.I1(-1), Item.I2(-2), Item.I4(-3), Item.I8(long.MinValue),
            Item.F4(1.5f), Item.F8(0.1), Item.L(), Item.A(string.Empty), Item.U4(), Item.A("S1F1 W"));

        private static LogEntry Line(string? time, LogDirection direction, byte stream, byte function, bool wait, uint? systemBytes) =>
            new LogEntry(time, direction, stream, function, wait, systemBytes);

        [Fact]
        public void Requests_and_replies_are_paired_by_system_bytes()
        {
            var entries = new[]
            {
                Line("2026-12-24 10:00:00.000", LogDirection.Sent, 1, 13, true, 1),      // 0: 답이 늦게 온다
                Line("2026-12-24 10:00:00.010", LogDirection.Sent, 1, 13, true, 2),      // 1
                Line("2026-12-24 10:00:00.022", LogDirection.Received, 1, 14, false, 2), // 2: 1의 답
                Line("2026-12-24 10:00:01.500", LogDirection.Received, 1, 14, false, 1), // 3: 0의 답
                Line("2026-12-24 10:00:02.000", LogDirection.Received, 2, 41, true, 1),  // 4: 상대가 같은 번호를 쓴다
                Line("2026-12-24 10:00:02.000", LogDirection.Sent, 6, 11, true, 9),      // 5: 답이 없다
                Line("2026-12-24 10:00:02.005", LogDirection.Sent, 2, 0, false, 1),      // 6: 4를 중단
                Line("2026-12-24 10:00:03.000", LogDirection.Received, 6, 12, false, 77),// 7: 요청이 없다
                Line("2026-12-24 10:00:04.000", LogDirection.Sent, 6, 11, false, 10),    // 8: 답을 바라지 않는다
                Line("2026-12-24 10:00:05.000", LogDirection.Sent, 5, 1, true, 11),      // 9
                Line("2026-12-24 10:00:05.001", LogDirection.Sent, 5, 2, false, 11),     // 10: 같은 쪽이 보낸 것은 답이 아니다
            };
            var pairs = SecsPairs.Find(entries);
            Assert.Equal(
                new[]
                {
                    "Request 3 1.50 s", "Request 2 12 ms", "Reply 1 12 ms", "Reply 0 1.50 s", "Request 6 5 ms", "NoReply -1 답 없음", "Reply 4 5 ms",
                    "NoRequest -1 요청 없음", "None -1 ", "NoReply -1 답 없음", "NoRequest -1 요청 없음",
                },
                pairs.Select(p => p.Kind + " " + p.Partner + " " + p.Text));
        }

        [Fact]
        public void Without_system_bytes_replies_go_to_the_oldest_waiting_request()
        {
            var entries = new[]
            {
                Line("10:00:00", LogDirection.Unknown, 6, 11, false, null), // W를 적지 않는 로그
                Line("10:00:00", LogDirection.Unknown, 6, 11, false, null),
                Line("10:00:01", LogDirection.Unknown, 6, 12, false, null),
                Line(null, LogDirection.Unknown, 6, 12, false, null),
                Line("10:00:09", LogDirection.Unknown, 6, 12, false, null),
            };
            var pairs = SecsPairs.Find(entries);
            Assert.Equal(new[] { 2, 3, 0, 1, -1 }, pairs.Select(p => p.Partner));
            Assert.Equal(new[] { "1.00 s", "짝 있음", "1.00 s", "짝 있음", "요청 없음" }, pairs.Select(p => p.Text));
            Assert.Empty(SecsPairs.Find(new LogEntry[0]));
        }

        [Theory]
        [InlineData("2026-12-24 23:59:59.900", "2026-12-25 00:00:00.100", "200 ms")]
        [InlineData("23:59:59.900", "00:00:00.100", "200 ms")] // 날짜 없는 로그가 자정을 넘겼다
        [InlineData("221530123", "221530200", "77 ms")]
        [InlineData("[20261224 221530]", "[20261224 221542]", "짝 있음")] // 읽지 못하는 모양
        [InlineData("20261224221530123", "20261224221542623", "12.5 s")]
        [InlineData("2026/12/24T10:00:00,5", "2026/12/24T10:00:00,75", "250 ms")]
        [InlineData("2026-12-24 10:00:01.000", "2026-12-24 10:00:00.000", "짝 있음")] // 시각이 거꾸로다
        [InlineData("2026-12-24 10:00:01.000", "10:00:02.000", "짝 있음")] // 한쪽만 날짜가 있다
        [InlineData("25:00:00", "25:00:01", "짝 있음")]
        [InlineData("999999999", "999999999", "짝 있음")]
        public void Reply_time_is_read_from_the_usual_time_texts(string from, string to, string expected)
        {
            var pairs = SecsPairs.Find(new[] { Line(from, LogDirection.Sent, 1, 1, true, 5), Line(to, LogDirection.Received, 1, 2, false, 5) });
            Assert.Equal(expected, pairs[0].Text);
            Assert.Equal(expected, pairs[1].Text);
        }

        [Fact]
        public void Own_log_reads_back_the_same()
        {
            var entry = new LogEntry("2026-12-23 22:00:01.005", LogDirection.Received, 6, 11, true, 0xAB12, NamedItem.From(Everything));
            var read = SecsLog.Read(entry.ToText() + entry.ToText());
            Assert.Equal(2, read.Count);
            Assert.All(read, r =>
            {
                Assert.Null(r.Problem);
                Assert.Equal((entry.Time, entry.Direction, entry.SxFy, entry.SystemBytes), (r.Time, r.Direction, r.SxFy, r.SystemBytes));
                Assert.Equal(Everything, r.Body!.Item);
            });
        }

        /// <summary>표에 보이는 시각: 붙여 쓴 것만 끊어 보이고 그 밖에는 적힌 대로다. 로그에 없는 밀리초를 지어내지 않는다.</summary>
        [Theory]
        [InlineData("221530123", "22:15:30.123", "22:15:30.123")]
        [InlineData("221530", "22:15:30", "22:15:30")]
        [InlineData("20261224221530", "2026-12-24 22:15:30", "22:15:30")]
        [InlineData("20261224221530123", "2026-12-24 22:15:30.123", "22:15:30.123")]
        [InlineData("2026-12-24 22:15:30.123", "2026-12-24 22:15:30.123", "22:15:30.123")]
        [InlineData("[20261224 221530]", "[20261224 221530]", "[20261224 221530]")]
        [InlineData("12345", "12345", "12345")]
        [InlineData(null, "", "")]
        public void A_packed_time_is_shown_readably(string? time, string text, string shortText)
        {
            var row = new SecsLogRow(Line(time, LogDirection.Sent, 1, 1, true, 5), null, EquipmentRole.Equipment);
            Assert.Equal((text, shortText), (row.TimeText, row.ShortTime));
        }

        /// <summary>비교 결과마다 색이 다르고, 비교하지 않은 줄은 칸이 빈다. 방향은 화살표로도 보인다.</summary>
        [Fact]
        public void A_row_tells_its_check_by_colour_and_its_direction_by_an_arrow()
        {
            var smd = SmdFile.Create();
            smd.Add("S1F1_AreYouThere", 1, 1, true, "H<->E");
            SecsLogRow Row(LogEntry entry, SmdFile? file = null) => new SecsLogRow(entry, file, EquipmentRole.Equipment);

            var same = Row(Line("10:00:00", LogDirection.Sent, 1, 1, true, 1), smd);
            var different = Row(new LogEntry("10:00:00", LogDirection.Sent, 1, 1, true, 1, NamedItem.From(Item.L(Item.U4(1)))), smd);
            var unknown = Row(Line("10:00:00", LogDirection.Received, 7, 1, true, 2), smd);
            var unreadable = Row(new LogEntry("10:00:00", LogDirection.Received, 1, 2, false, 1, null, "본문을 풀지 못했다"), smd);
            var unchecked_ = Row(Line("10:00:00", LogDirection.Unknown, 1, 1, true, 1));

            Assert.Equal(new[] { SecsCheck.Same, SecsCheck.Different, SecsCheck.Unknown, SecsCheck.Unreadable, SecsCheck.None },
                new[] { same.Check, different.Check, unknown.Check, unreadable.Check, unchecked_.Check });
            Assert.Equal(new[] { "success", "warning", "muted", "danger", "" },
                new[] { same.CheckTone, different.CheckTone, unknown.CheckTone, unreadable.CheckTone, unchecked_.CheckTone });
            Assert.NotEqual(same.DirectionGlyph, unknown.DirectionGlyph);
            Assert.All(new[] { same, unknown }, row => Assert.Single(row.DirectionGlyph));
            Assert.Equal(string.Empty, unchecked_.DirectionGlyph);
        }

        [Fact]
        public void The_log_file_writer_makes_a_file_the_viewer_reads() => WithFolder(folder =>
        {
            var names = SmdFile.Create().Add("S6F11", 6, 11, true, "H<-E").SetBody("L")!;
            names.Add("U4").Name = "CEID";
            var sent = new LogEntry("2026-12-23 22:00:01.005", LogDirection.Sent, 6, 11, true, 7, NamedItem.From(Item.L(Item.U4(5000))));
            var broken = new LogEntry("2026-12-23 22:00:01.010", LogDirection.Received, 6, 12, false, 7, null, "본문을 풀지 못했다: FF");
            string path;
            using (var writer = new SecsLogWriter(folder))
            {
                writer.Write(sent, names);
                writer.Write(broken);
                path = writer.PathFor(DateTime.Today);
            }

            // 닫았다 다시 열어도 같은 파일에 이어 적는다.
            using (var writer = new SecsLogWriter(folder)) writer.Write(sent);

            var read = SecsLog.Open(path).Entries;
            Assert.Equal(new[] { "S6F11 W", "S6F12", "S6F11 W" }, read.Select(r => r.SxFy));
            Assert.Equal(new[] { LogDirection.Sent, LogDirection.Received, LogDirection.Sent }, read.Select(r => r.Direction));
            Assert.Equal("CEID", read[0].Body!.Children[0].Name);
            Assert.Equal(Item.L(Item.U4(5000)), read[2].Body!.Item);
            Assert.Null(read[1].Body);
        });

        [Fact]
        public void The_log_file_writer_deletes_only_its_own_old_files() => WithFolder(folder =>
        {
            var entry = new LogEntry("2026-12-24 09:00:00.000", LogDirection.Sent, 1, 1, true, 1, null);
            string Old(int daysAgo) => Path.Combine(folder, "secs-" + DateTime.Today.AddDays(-daysAgo).ToString("yyyyMMdd") + ".log");
            var others = new[] { Path.Combine(folder, "comm-20200101.log"), Path.Combine(folder, "secs-notes.log"), Path.Combine(folder, "secs-20200101.txt") };
            foreach (var path in others.Concat(new[] { Old(30), Old(15), Old(14), Old(1) })) File.WriteAllText(path, "x");

            // 0이면 지우지 않는다.
            using (var writer = new SecsLogWriter(folder, 0)) writer.Write(entry);
            Assert.True(File.Exists(Old(30)));

            // 14일보다 오래된 secs- 파일만 지운다.
            using (var writer = new SecsLogWriter(folder)) writer.Write(entry);
            Assert.False(File.Exists(Old(30)));
            Assert.False(File.Exists(Old(15)));
            Assert.True(File.Exists(Old(14)));
            Assert.True(File.Exists(Old(1)));
            Assert.All(others, path => Assert.True(File.Exists(path), path));
        });

        [Fact]
        public void The_log_file_writer_tells_once_when_it_cannot_write() => WithFolder(folder =>
        {
            // 폴더 자리에 파일이 있으면 만들 수 없다.
            var blocked = Path.Combine(folder, "blocked");
            File.WriteAllText(blocked, "x");
            var told = 0;
            using var writer = new SecsLogWriter(blocked);
            writer.Failed += _ => told++;
            var entry = new LogEntry(null, LogDirection.Sent, 1, 1, true, 1);
            writer.Write(entry);
            writer.Write(entry);
            Assert.Equal(1, told);
        });

        [Fact]
        public void Reads_the_NexaGEM_trace_file() => WithFile(path =>
        {
            var body = Item.L(Item.A("x"), Item.U4(7));
            using (var logger = new FileSecsMessageLogger(path))
            {
                logger.LogSent(new SecsMessage(1, 13, true, 5u, body), 30, body.ToString());
                logger.LogReceived(new SecsMessage(1, 14, false, 5u), 10, string.Empty);
            }

            var read = SecsLog.Open(path).Entries;
            Assert.Equal(2, read.Count);
            Assert.Equal((LogDirection.Sent, true, 5u), (read[0].Direction, read[0].Wait, read[0].SystemBytes!.Value));
            Assert.Equal(body, read[0].Body!.Item);
            Assert.Equal((LogDirection.Received, "S1F14"), (read[1].Direction, read[1].SxFy));
            Assert.Null(read[1].Body);
        });

        [Fact]
        public void Joins_the_separate_body_line_of_the_NexaGEM_logger()
        {
            var read = SecsLog.Read(Lines(
                "2026-12-11 09:01:29.100 [DBG] NexaGEM.SecsCore.SecsConnection: 수신 S6F11 W SB=0x00000003",
                "2026-12-11 09:01:29.101 [TRC] NexaGEM.SecsCore.SecsConnection: 수신 S6F11 W 본문 <L[2] DATAID=<U4[1] 1> CEID=<U4[1] 5000>>",
                "2026-12-11 09:01:29.102 [DBG] NexaGEM.SecsCore.SecsConnection: 송신 S6F12 SB=0x00000003 (13B)"));
            Assert.Equal(2, read.Count);
            Assert.Equal(new[] { "DATAID", "CEID" }, read[0].Body!.Children.Select(c => c.Name));
            Assert.Equal(LogDirection.Sent, read[1].Direction);
        }

        [Fact]
        public void Reads_multi_line_sml_and_survives_a_cut_body()
        {
            var read = SecsLog.Read(Lines(
                "10:00:00 RECV S2F41 W",
                "  <L [2]",
                "    <A [5] 'START'> /* RCMD */",
                "    <L,1",
                "      <A,2 \"OK\">",
                "    >",
                "  >.",
                "10:00:01 S2F42 [OUT]",
                "10:00:02 RECV S6F11 W <L [2] <A \"cut",
                "10:00:03 RECV S1F1 W"));
            Assert.Equal(new[] { "S2F41 W", "S2F42", "S6F11 W", "S1F1 W" }, read.Select(r => r.SxFy));
            Assert.Equal(Item.L(Item.A("START"), Item.L(Item.A("OK"))), read[0].Body!.Item);
            Assert.Equal(LogDirection.Sent, read[1].Direction);
            Assert.NotNull(read[2].Problem);
        }

        [Fact]
        public void A_count_in_the_log_that_does_not_match_the_body_is_noted()
        {
            var read = SecsLog.Read(Lines(
                "10:00:00 RECV S6F11 W",
                "  <L [3]",
                "    <U4 [1] 7>",
                "    <A [6] 'LOT01'>",
                "  >.",
                "10:00:01 SEND S6F12 <B [1] 0x00>"));
            Assert.Equal(Item.L(Item.U4(7), Item.A("LOT01")), read[0].Body!.Item);
            Assert.Null(read[0].Problem);
            Assert.Equal(
                new[] { "L/A[2]: 개수 표기는 6인데 글자가 5개다.", "L: 개수 표기는 3인데 항목이 2개다." },
                read[0].Notes);
            Assert.Empty(read[1].Notes);
        }

        [Fact]
        public void Reads_a_code_page_949_log() => WithFile(path =>
        {
            File.WriteAllBytes(path, Encoding.GetEncoding(949).GetBytes("10:00:00 송신 S1F1 W"));
            Assert.Equal(LogDirection.Sent, Assert.Single(SecsLog.Open(path).Entries).Direction);
        });

        [Fact]
        public void A_format_file_adds_a_vendor_log()
        {
            var log = File.ReadAllText(TestSupport.Sample("secs", "example-vendor.log"));
            var vendor = LogFormat.Parse(File.ReadAllText(TestSupport.Sample("secs", "log-formats", "example-vendor.json")));
            Assert.Empty(SecsLog.Detect(log).Entries);

            var file = SecsLog.Detect(log, new[] { vendor });
            Assert.Same(vendor, file.Format);
            Assert.Equal(
                new[] { (LogDirection.Sent, "S6F11 W", 258u), (LogDirection.Received, "S6F12", 258u) },
                file.Entries.Take(2).Select(e => (e.Direction, e.SxFy, e.SystemBytes!.Value)));
            Assert.Equal(Item.L(Item.U4(1), Item.U4(5000), Item.L()), file.Entries[0].Body!.Item);
            Assert.All(file.Entries, e => Assert.Null(e.Problem));

            // 업체 형식이 있어도 다른 로그는 자동 형식으로 읽는다.
            Assert.Same(LogFormat.Auto, SecsLog.Detect("10:00:00 SEND S1F1 W", new[] { vendor }).Format);
        }

        [Fact]
        public void The_format_folder_skips_a_broken_file_and_says_why() => WithFolder(folder =>
        {
            File.Copy(TestSupport.Sample("secs", "log-formats", "example-vendor.json"), Path.Combine(folder, "a.json"));
            File.WriteAllText(Path.Combine(folder, "b.json"), "{ \"name\": \"x\", \"header\": \"(\" }");
            var problems = new System.Collections.Generic.List<string>();
            var formats = LogFormat.LoadFolder(folder, problems);
            Assert.Single(formats);
            Assert.StartsWith("b.json:", Assert.Single(problems));
            Assert.Empty(LogFormat.LoadFolder(Path.Combine(folder, "none"), problems));
        });

        [Theory]
        [InlineData("{ \"name\": \"x\", \"header\": \"S(?<s>1)\" }")]
        [InlineData("{ \"name\": \"x\", \"header\": \"(\" }")]
        [InlineData("{ \"name\": \"x\" }")]
        [InlineData("[]")]
        [InlineData("{ \"name\": 1, \"header\": \"S(?<s>1)F(?<f>1)\" }")]
        public void A_broken_format_file_is_refused(string json) => Assert.Throws<FormatException>(() => LogFormat.Parse(json));

        [Fact]
        public void Smd_from_log_merges_the_same_shape_and_splits_others()
        {
            var log = SecsLog.Read(Lines(
                "10:00:00 SEND S6F11 W <L <U4 1> <L <A \"AB\">>>",
                "10:00:01 SEND S6F11 W <L <U4 2> <L <A \"ABCD\"> <A \"X\">>>",
                "10:00:02 SEND S6F11 W <L <A \"other\">>",
                "10:00:03 RECV S6F12 <B 0x00>"));
            var result = SmdFromLog.Build(log, EquipmentRole.Equipment);
            Assert.Equal(new[] { "S6F11", "S6F11_2", "S6F12" }, result.File.Messages.Select(m => m.Name));
            Assert.Equal(new[] { "H<-E", "H<-E", "H->E" }, result.File.Messages.Select(m => m.Direction));
            var list = result.File.Messages[0].Body!.Children[1];
            Assert.False(list.Fixed);
            var element = Assert.Single(list.Children); // 처음 본 메시지의 항목 수
            Assert.Equal((4, false), (element.Count!.Value, element.Fixed));
            Assert.True(result.File.Messages[0].Wait);
            Assert.Equal(4, result.Used);
            Assert.Contains(result.Notes, n => n.Contains("S6F11"));

            // 만든 정의로 원래 로그를 검사하면 모두 맞아야 한다.
            foreach (var entry in log)
            {
                var (definition, differences) = SmdCheck.Find(result.File, entry.Stream, entry.Function, entry.Body?.Item, null);
                Assert.NotNull(definition);
                Assert.Empty(differences);
            }
        }

        /// <summary>가변 리스트라도 처음 본 메시지의 항목을 모두 적는다. 만든 정의를 그대로 보내면 로그와 같아야 한다.</summary>
        [Fact]
        public void Smd_from_log_sends_the_first_message_as_it_was()
        {
            var log = SecsLog.Read(Lines(
                "10:00:00 SEND S6F1 <L <U4 1> <L <L <A \"X\"> <L <U1 1> <U1 2>>> <L <A \"YY\"> <L>>>>",
                "10:00:01 SEND S6F1 <L <U4 2> <L <L <A \"LONG\"> <L <U1 3>>>>>",
                "10:00:02 SEND S7F20 <L>",
                "10:00:03 SEND S7F20 <L <A \"R1\"> <A \"R2\">>",
                "10:00:04 SEND S7F20 <L <A \"R3\">>"));
            var made = SmdFromLog.Build(log, EquipmentRole.Equipment).File;
            Assert.Equal(new[] { "S6F1", "S7F20" }, made.Messages.Select(m => m.Name));

            // 파일로 갔다가 돌아와도 같다.
            foreach (var file in new[] { made, SmdFile.Parse(made.ToXml()) })
            {
                Assert.True(file.Messages[0].Body!.Children[1].Repeats);
                Assert.Equal(Item.L(Item.U4(1), Item.L(Item.L(Item.A("X"), Item.L(Item.U1(1), Item.U1(2))), Item.L(Item.A("YY"), Item.L()))), file.Messages[0].Body!.ToItem());
                Assert.Equal(Item.L(Item.A("R1"), Item.A("R2")), file.Messages[1].Body!.ToItem());
                foreach (var entry in log)
                    Assert.Empty(SmdCheck.Find(file, entry.Stream, entry.Function, entry.Body!.Item, null).Differences);
                Assert.NotEmpty(SmdCheck.Compare(Item.L(Item.U4(1)), file.Messages[1].Body)); // 되풀이되는 항목의 모양은 본다.
                Assert.DoesNotContain(SmdLint.Check(file), p => p.Text.Contains("항목"));
            }
        }

        /// <summary>시각과 방향을 적은 줄 다음에 SML 머리가 또 나오는 로그. 두 줄은 한 건이다.</summary>
        [Fact]
        public void A_sml_header_after_the_log_line_is_the_same_message()
        {
            var read = SecsLog.Read(Lines(
                "2026-12-25 20:33:05.066 # seq=4 sys=564511B5 dir=Out S6F11W EventReport",
                "'S6F11'W",
                "    <L [1] ",
                "        <U4 [1] 7>",
                "    >",
                ".",
                "",
                "2026-12-25 20:33:05.070 # seq=5 sys=564511B5 dir=In S6F12 ",
                "'S6F12'",
                "    <B [1] 0x00>",
                ".",
                "2026-12-25 20:34:33.451 # seq=7 sys=00000003 dir=Out S1F1W ",
                "'S1F1'W",
                "."));
            Assert.Equal(new[] { "S6F11 W", "S6F12", "S1F1 W" }, read.Select(r => r.SxFy));
            Assert.Equal(new[] { LogDirection.Sent, LogDirection.Received, LogDirection.Sent }, read.Select(r => r.Direction));
            Assert.Equal(new uint?[] { 0x564511B5, 0x564511B5, 3 }, read.Select(r => r.SystemBytes));
            Assert.Equal(Item.L(Item.U4(7)), read[0].Body!.Item);
            Assert.NotNull(read[1].Body);

            // 아무것도 적지 않은 줄끼리는 저마다 한 건이고, 시각이 있는 줄도 그렇다.
            Assert.Equal(2, SecsLog.Read(Lines("S1F1 W", "S1F1 W")).Count);
            Assert.Equal(2, SecsLog.Read(Lines("10:00:00 SEND S1F1 W", "10:00:01 SEND S1F1 W")).Count);
        }

        [Fact]
        public void Smd_from_log_takes_names_from_a_reference()
        {
            var names = SmdFile.Create();
            var body = names.Add("AlarmReport", 5, 1, true, "H<-E").SetBody("L")!;
            body.Add("B").Name = "ALCD";
            body.Add("U4").Name = "ALID";
            var made = SmdFromLog.Build(SecsLog.Read("SEND S5F1 W <L <B 1> <U4 9>>"), EquipmentRole.Equipment, names).File.Messages[0];
            Assert.Equal("AlarmReport", made.Name);
            Assert.Equal(new[] { "ALCD", "ALID" }, made.Body!.Children.Select(c => c.Name));
        }

        [Fact]
        public void Smd_from_log_leaves_out_what_it_could_not_read()
        {
            var result = SmdFromLog.Build(SecsLog.Read(Lines("10:00:00 RECV S6F11 W <L <A \"cut", "10:00:01 S1F1 W")), EquipmentRole.Host);
            Assert.Equal(1, result.Used);
            Assert.Equal("S1F1", Assert.Single(result.File.Messages).Name);
            Assert.Equal("H<->E", result.File.Messages[0].Direction);
            Assert.Contains(result.Notes, n => n.Contains("S6F11"));
        }

        private static string Lines(params string[] lines) => string.Join("\n", lines) + "\n";

        private static void WithFile(Action<string> test)
        {
            var path = Path.GetTempFileName();
            try
            {
                test(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>창 없이 로그로 SMD를 만든다(--smd-from-log). 만든 SMD로 그 로그를 비교하면 모두 맞고, 있는 파일은 덮어쓰지 않는다.</summary>
        [Fact]
        public void The_console_makes_an_smd_from_a_log() => WithFolder(folder =>
        {
            var log = Path.Combine(folder, "vendor.log");
            File.Copy(TestSupport.Sample("secs", "example-vendor.log"), log);
            var formats = TestSupport.Sample("secs", "log-formats");
            (int Code, string Text) Run(params string[] args)
            {
                var output = new StringWriter();
                var code = HeadlessRunner.RunAsync(HeadlessOptions.Parse(args), output, CancellationToken.None).GetAwaiter().GetResult();
                return (code, output.ToString());
            }

            var made = Run("--smd-from-log", log, "--formats", formats);
            var smdPath = Path.Combine(folder, "vendor.smd");
            Assert.Equal(HeadlessExitCode.Ok, made.Code);
            Assert.Contains("형식 예제 업체, 메시지 4개", made.Text);
            Assert.Contains("정의 4개를 만들었다: " + smdPath, made.Text);
            var smd = SmdFile.Load(smdPath);
            Assert.Equal(new[] { "S2F41 H->E", "S2F42 H<-E", "S6F11 H<-E", "S6F12 H->E" }, smd.Messages.Select(m => m.SxFy + " " + m.Direction));
            var entries = SecsLog.Open(log, LogFormat.LoadFolder(formats, new List<string>())).Entries;
            Assert.All(entries, entry => Assert.Equal(SecsCheck.Same, new SecsLogRow(entry, smd, EquipmentRole.Equipment).Check));

            // 있는 파일은 덮어쓰지 않는다.
            var again = Run("--smd-from-log", log, "--formats", formats);
            Assert.Equal(HeadlessExitCode.Settings, again.Code);
            Assert.Contains("이미 있다", again.Text);

            // 다른 이름으로, 형식을 이름으로 고르고, 호스트가 남긴 로그로 읽으면 방향이 뒤집힌다.
            var other = Path.Combine(folder, "out", "host.smd");
            var host = Run("--smd-from-log", log, "--formats", formats, "--out", other, "--log-format", "예제 업체", "--log-writer", "host", "--names", smdPath);
            Assert.Equal(HeadlessExitCode.Ok, host.Code);
            Assert.Equal(new[] { "S2F41 H<-E", "S2F42 H->E", "S6F11 H->E", "S6F12 H<-E" }, SmdFile.Load(other).Messages.Select(m => m.SxFy + " " + m.Direction));

            // 없는 형식 이름은 있는 형식을 알려 준다. 메시지가 없는 파일로는 만들지 않는다.
            var unknown = Run("--smd-from-log", log, "--formats", formats, "--out", Path.Combine(folder, "x.smd"), "--log-format", "없는 형식");
            Assert.Equal(HeadlessExitCode.Settings, unknown.Code);
            Assert.Contains("있는 형식: ", unknown.Text);
            Assert.Contains("예제 업체", unknown.Text);
            var empty = Path.Combine(folder, "empty.log");
            File.WriteAllText(empty, "아무 메시지도 없는 글\n");
            var none = Run("--smd-from-log", empty, "--formats", formats);
            Assert.Equal(HeadlessExitCode.Settings, none.Code);
            Assert.Contains("메시지를 찾지 못했다", none.Text);
            Assert.False(File.Exists(Path.Combine(folder, "empty.smd")));
            Assert.Equal(HeadlessExitCode.Settings, Run("--smd-from-log", Path.Combine(folder, "missing.log")).Code);

            // 인자: 딸린 옵션은 --smd-from-log와 같이 쓰고, 설정 파일이나 다른 일과는 같이 쓰지 않는다.
            Assert.Contains("--out는 --smd-from-log와 같이 쓴다", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "--out", "b.smd" })).Message);
            Assert.Contains("설정 파일 없이", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "--smd-from-log", log })).Message);
            Assert.Contains("--check는 --smd-from-log와 같이 쓰지 않는다", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "--smd-from-log", log, "--check" })).Message);
            Assert.Contains("equipment 또는 host", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "--smd-from-log", log, "--log-writer", "both" })).Message);
            Assert.Contains("--smd-from-log", HeadlessOptions.Usage);
        });

        private static void WithFolder(Action<string> test)
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-secs-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                test(folder);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
