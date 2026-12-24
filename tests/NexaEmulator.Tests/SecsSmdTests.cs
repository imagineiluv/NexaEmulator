using System;
using System.IO;
using System.Linq;
using NexaEmulator.Secs;
using NexaGEM.Abstractions;
using NexaGEM.SecsCore.SecsII.Smd;
using Xunit;

namespace NexaEmulator.Tests
{
    public class SecsSmdTests
    {
        private static string ExampleSmd => TestSupport.Sample("secs", "example.smd");

        [Fact]
        public void Saving_an_untouched_file_keeps_every_definition()
        {
            // NexaGEM의 SMD 리더로 읽어, 저장 전후의 정의가 같은지 본다(같은 XML 형식을 쓰는지도 함께 확인한다).
            var original = SmdDictionaryReader.ReadFile(ExampleSmd);
            var path = Path.GetTempFileName();
            try
            {
                SmdFile.Load(ExampleSmd).Save(path);
                var saved = SmdDictionaryReader.ReadFile(path);
                Assert.NotEmpty(original.Messages);
                Assert.Equal(original.Messages.Select(Describe), saved.Messages.Select(Describe));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void Example_messages_can_all_be_sent()
        {
            var file = SmdFile.Load(ExampleSmd);
            Assert.True(file.Messages.Count >= 8, "예제 SMD의 메시지가 너무 적다");
            foreach (var message in file.Messages)
            {
                var secs = message.ToSecs();
                Assert.Equal((message.Stream, message.Function), (secs.Stream, secs.Function));
                Assert.Empty(SmdCheck.Compare(secs.Root, message.Body));
            }
        }

        [Fact]
        public void Unknown_header_fields_survive_an_edit()
        {
            var file = SmdFile.Parse(
                "<SECSMessage><!--메모--><M><Header><MessageName>M</MessageName><Stream>2</Stream><Function>41</Function>" +
                "<ItemKey>RCMD</ItemKey></Header><DataItem/></M></SECSMessage>");
            file.Messages[0].Name = "S2F41_START";
            Assert.Contains("<ItemKey>RCMD</ItemKey>", file.ToXml());
            Assert.Contains("<!--메모-->", file.ToXml());
            Assert.Contains("<S2F41_START>", file.ToXml());
        }

        [Fact]
        public void A_definition_built_by_hand_becomes_a_message()
        {
            var file = SmdFile.Create();
            var message = file.Add("S2F41_START", 2, 41, true, "H->E");
            var body = message.SetBody("L")!;
            body.Add("A").Value = "START";
            var parameters = body.Add("L");
            var pair = parameters.Add("L");
            pair.Add("A").Value = "LOTID";
            pair.Add("U2").Value = "1 2";
            pair.Duplicate();

            var expected = Item.L(Item.A("LOTID"), Item.U2(1, 2));
            Assert.Equal(Item.L(Item.A("START"), Item.L(expected, expected)), message.ToSecs().Root);
            Assert.Equal(message.ToSecs().Root, SmdFile.Parse(file.ToXml()).Messages[0].ToSecs().Root);
            Assert.Equal(2, parameters.Count);
        }

        [Fact]
        public void A_body_typed_as_text_replaces_the_tree_and_keeps_names()
        {
            var message = SmdFile.Create().Add("S6F11", 6, 11, true, "H<-E");
            var typed = SmlText.Read("<L DATAID=<U4 7> CEID=<U4 5000> <L <A \"a b\"> <B 0x01 0xFF> <BOOLEAN True False>>>");
            var body = message.SetBody(typed.Item, typed)!;

            Assert.Equal(new[] { "DATAID", "CEID", string.Empty }, body.Children.Select(c => c.Name));
            Assert.Equal(typed.Item, message.ToSecs().Root);
            // 트리에서 고친 값이 다시 글로 나온다.
            body.Children[1].Value = "5001";
            Assert.Contains("CEID=<U4 [1] 5001>", SmlText.Write(message.ToSecs().Root!, body).Replace("\r", string.Empty));
            Assert.Null(message.SetBody((Item?)null));
            Assert.Null(message.ToSecs().Root);
        }

        [Fact]
        public void Items_move_within_their_list_and_the_file_follows()
        {
            var file = SmdFile.Create();
            var body = file.Add("M", 1, 3, true, "H->E").SetBody("L")!;
            foreach (var name in new[] { "A", "B", "C" }) body.Add("U1").Name = name;

            Assert.True(body.Move(body.Children[2], -1));
            Assert.True(body.Move(body.Children[0], 1));
            Assert.False(body.Move(body.Children[0], -1));
            Assert.Equal(new[] { "C", "A", "B" }, body.Children.Select(c => c.Name));
            Assert.Equal(new[] { "C", "A", "B" }, SmdFile.Parse(file.ToXml()).Messages[0].Body!.Children.Select(c => c.Name));
        }

        [Fact]
        public void A_wrong_value_names_the_item()
        {
            var body = SmdFile.Create().Add("M", 1, 1, true, "H->E").SetBody("L")!;
            var item = body.Add("U1");
            item.Name = "ACK";
            item.Value = "300";
            Assert.Contains("ACK", Assert.Throws<SmdException>(() => body.ToItem()).Message);
        }

        [Theory]
        [InlineData("<a", "XML")]
        [InlineData("<S><M><Header><MessageName>M</MessageName><Stream>200</Stream><Function>1</Function></Header></M></S>", "Stream")]
        [InlineData("<S><M><Header><MessageName>M</MessageName><Stream>1</Stream><Function>1</Function></Header><DataItem><Q/></DataItem></M></S>", "Q")]
        public void Broken_files_say_what_is_wrong(string xml, string part) =>
            Assert.Contains(part, Assert.Throws<SmdException>(() => SmdFile.Parse(xml)).Message);

        [Fact]
        public void Check_reports_format_length_and_count()
        {
            var body = SmdFile.Create().Add("M", 6, 11, true, "H<-E").SetBody("L")!;
            body.Fixed = true;
            body.Add("U4").Name = "CEID";
            Assert.Empty(SmdCheck.Compare(Item.L(Item.U4(1)), body));
            Assert.Contains("U2", Assert.Single(SmdCheck.Compare(Item.L(Item.U2(1)), body)));
            Assert.Contains("CEID", Assert.Single(SmdCheck.Compare(Item.L(Item.U4(1, 2)), body)));
            Assert.Contains("2개", Assert.Single(SmdCheck.Compare(Item.L(Item.U4(1), Item.U4(1)), body)));
            body.Fixed = false;
            Assert.Empty(SmdCheck.Compare(Item.L(Item.U4(1), Item.U4(1)), body));
        }

        [Fact]
        public void Check_compares_values_only_when_asked()
        {
            var body = SmdFile.Create().Add("M", 2, 42, false, "H<-E").SetBody("L")!;
            body.Fixed = true;
            var ack = body.Add("B");
            ack.Name = "HCACK";
            ack.Value = "0";
            var time = body.Add("A");
            time.Value = "{now}";
            time.Count = null;
            body.Add("U4").Value = string.Empty;
            var list = body.Add("L");
            list.Fixed = false;
            var lot = list.Add("A");
            lot.Value = "LOT001";
            lot.Count = null;

            var same = Item.L(Item.B(0), Item.A("20261224100000"), Item.U4(7), Item.L(Item.A("x"), Item.A("y")));
            var nak = Item.L(Item.B(3), Item.A("20261224100000"), Item.U4(7), Item.L(Item.A("x")));
            Assert.Empty(SmdCheck.Compare(nak, body));
            Assert.Empty(SmdCheck.Compare(same, body, values: true)); // 자리표시, 빈 값, 되풀이되는 리스트 안의 값은 보지 않는다.
            var difference = Assert.Single(SmdCheck.Compare(nak, body, values: true));
            Assert.Contains("HCACK", difference);
            Assert.Contains("정의는 0", difference);

            // 같은 SxFy의 정의가 여럿이면 값까지 맞는 것을 고른다.
            var file = SmdFile.Create();
            foreach (var name in new[] { "Start", "Stop" })
            {
                var command = file.Add(name, 2, 41, true, "H->E").SetBody("A")!;
                command.Value = name.ToUpperInvariant();
                command.Count = null;
            }

            Assert.Equal("Stop", SmdCheck.Find(file, 2, 41, Item.A("STOP"), EquipmentRole.Host, values: true).Definition!.Name);
            Assert.Equal("Start", SmdCheck.Find(file, 2, 41, Item.A("STOP"), EquipmentRole.Host).Definition!.Name);
        }

        [Fact]
        public void Placeholders_become_the_time_and_a_growing_number_when_sent()
        {
            var message = SmdFile.Create().Add("S6F11", 6, 11, true, "H<-E");
            var body = message.SetBody("L")!;
            var id = body.Add("U4");
            id.Value = "{seq}";
            var text = body.Add("A");
            text.Value = "LOT{seq}-{seq} {now:yyyy} {other} {now}";
            var plain = body.Add("A");
            plain.Value = "{json: 1}";
            Assert.True(id.HasPlaceholder);
            Assert.True(text.HasPlaceholder);
            Assert.False(plain.HasPlaceholder);
            Assert.False(body.HasPlaceholder);

            // 미리 보기는 번호를 넘기지 않는다. 보낼 때마다 1씩 늘고, 한 값 안에서는 같은 번호를 쓴다.
            var preview = uint.Parse(SmlText.ValueOf(id.ToItem()));
            Assert.True(uint.Parse(SmlText.ValueOf(id.ToItem())) >= preview); // 다른 시험이 그사이 보냈을 수 있다.
            var first = message.ToSecs().Root!;
            var second = message.ToSecs().Root!;
            var number = uint.Parse(SmlText.ValueOf(first.Items[1]).Substring(3).Split('-')[0]);
            Assert.True(number >= preview);
            Assert.StartsWith("LOT" + number + "-" + number + " " + DateTime.Now.Year + " {other} " + DateTime.Now.Year, SmlText.ValueOf(first.Items[1]));
            Assert.Equal(14, SmlText.ValueOf(first.Items[1]).Split(' ').Last().Length);
            Assert.Equal("{json: 1}", SmlText.ValueOf(first.Items[2]));
            Assert.True(uint.Parse(SmlText.ValueOf(second.Items[0])) > uint.Parse(SmlText.ValueOf(first.Items[0])));

            // 숫자 자리에 숫자가 아닌 자리표시를 쓰면 어느 항목인지 알린다.
            id.Value = "{now:HH:mm}";
            Assert.Contains("U4", Assert.Throws<SmdException>(() => id.ToItem()).Message);
            Assert.NotEqual("{seq}", SmdValues.Resolve("{seq}", sending: false));
            Assert.Equal("{now:\\}", SmdValues.Resolve("{now:\\}", sending: false)); // 시각 형식이 아니면 그대로 둔다.
        }

        [Fact]
        public void Text_view_keeps_placeholders_that_were_not_edited()
        {
            var message = SmdFile.Create().Add("S6F11", 6, 11, true, "H<-E");
            var body = message.SetBody("L")!;
            body.Add("U4").Value = "{seq}";
            body.Add("A").Value = "{now:yyyy}";
            body.Add("A").Value = "{now:yyyy}";
            var shown = body.ToItem();
            var read = SmlText.Read("<L <U4 " + SmlText.ValueOf(shown.Items[0]) + "> <A \"" + SmlText.ValueOf(shown.Items[1]) + "\"> <A \"edited\">>");
            var after = message.SetBody(read.Item, read)!;
            SmdValues.KeepPlaceholders(body, shown, after);
            Assert.Equal("{seq}", after.Children[0].Value);
            Assert.Equal("{now:yyyy}", after.Children[1].Value);
            Assert.Equal("edited", after.Children[2].Value);
        }

        [Fact]
        public void Reply_delay_of_a_message_is_kept_in_its_header()
        {
            var file = SmdFile.Create();
            var request = file.Add("S2F41", 2, 41, true, "H->E");
            Assert.Equal(0, request.ReplyDelayMs);
            Assert.DoesNotContain("ReplyDelay", file.ToXml());
            request.ReplyDelayMs = 250;
            Assert.Contains("<ReplyDelay>250</ReplyDelay>", file.ToXml());
            Assert.Equal(250, SmdFile.Parse(file.ToXml()).Messages[0].ReplyDelayMs);
            var asked = new SecsMessage(2, 41, true, null);
            Assert.Equal(TimeSpan.FromMilliseconds(250), ReplyFinder.DelayFor(file, asked, EquipmentRole.Equipment));
            Assert.Equal(TimeSpan.Zero, ReplyFinder.DelayFor(file, asked, EquipmentRole.Host)); // 호스트가 받을 요청이 아니다.
            Assert.Equal(TimeSpan.Zero, ReplyFinder.DelayFor(file, new SecsMessage(1, 1, true, null), EquipmentRole.Equipment));
            request.ReplyDelayMs = 0;
            Assert.DoesNotContain("ReplyDelay", file.ToXml());
            Assert.Throws<SmdException>(() => request.ReplyDelayMs = -1);
            Assert.Throws<SmdException>(() => request.ReplyDelayMs = SmdMessage.MaxReplyDelayMs + 1);
        }

        [Fact]
        public void Every_standard_message_goes_into_a_file_and_back()
        {
            var file = SmdFile.Create();
            foreach (var preset in SecsPresets.All) preset.AddTo(file);

            var read = SmdFile.Parse(file.ToXml());
            Assert.Equal(SecsPresets.All.Count, read.Messages.Count);
            Assert.Equal(SecsPresets.All.Select(p => p.Name), read.Messages.Select(m => m.Name));
            foreach (var pair in SecsPresets.All.Zip(read.Messages, (preset, message) => (preset, message)))
            {
                Assert.Equal((pair.preset.Stream, pair.preset.Function, pair.preset.Wait, pair.preset.Direction),
                    (pair.message.Stream, pair.message.Function, pair.message.Wait, pair.message.Direction));
                Assert.Equal(pair.preset.Body is null ? null : SmlText.Read(pair.preset.Body).Item, pair.message.ToSecs().Root);
                // 요청은 홀수, 답은 짝수이고 답에는 W가 없다.
                Assert.Equal(pair.preset.Wait, pair.message.IsPrimary);
            }

            // 요청마다 답이 바로 뒤에 있다.
            foreach (var request in SecsPresets.All.Where(p => p.Wait))
                Assert.NotNull(SecsPresets.Find(request.Stream, (byte)(request.Function + 1)));
            // 두 번 넣으면 이름이 겹치지 않게 붙는다.
            Assert.Equal("S1F1_AreYouThere_2", SecsPresets.All[0].AddTo(file).Name);
        }

        private static string Describe(SmdMessageDefinition m) =>
            m.Name + "|" + m.ToSxFy() + "|" + m.Direction + "|" + m.WaitReply + "|" + m.AutoReply + "|" + Tree(m.Body);

        private static string Tree(SmdItemTemplate? t) =>
            t is null
                ? "-"
                : t.Format + ":" + t.Name + ":" + t.Count + ":" + t.IsFixed + ":" + t.DefaultText.Trim() + "(" + string.Join(",", t.Children.Select(Tree)) + ")";
    }
}
