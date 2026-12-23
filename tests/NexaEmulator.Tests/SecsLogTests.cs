using System;
using System.IO;
using System.Linq;
using System.Text;
using NexaEmulator.Secs;
using NexaGEM.Abstractions;
using NexaGEM.SecsCore.Diagnostics;
using Xunit;

namespace NexaEmulator.Tests
{
    public class SecsLogTests
    {
        private static readonly Item Everything = Item.L(
            Item.A("a \"b\" C:\\new\r\n>"), Item.J("j"), Item.B(0, 255), Item.Boolean(true, false),
            Item.U1(1), Item.U2(2, 3), Item.U4(4), Item.U8(ulong.MaxValue), Item.I1(-1), Item.I2(-2), Item.I4(-3), Item.I8(long.MinValue),
            Item.F4(1.5f), Item.F8(0.1), Item.L(), Item.A(string.Empty), Item.U4(), Item.A("S1F1 W"));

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
            var element = Assert.Single(list.Children);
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
