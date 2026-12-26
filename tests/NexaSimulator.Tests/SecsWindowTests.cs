using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using NexaGEM.Abstractions;
using NexaGEM.Abstractions.Exceptions;
using NexaOps.Common;
using NexaOps.Common.Wpf;
using NexaSimulator.Desktop;
using NexaSimulator.Desktop.Controls;
using NexaSimulator.Desktop.ViewModels;
using NexaSimulator.Secs;
using Xunit;

namespace NexaSimulator.Tests
{
    /// <summary>SECS 시뮬레이터 창.</summary>
    [Collection(WpfCollection.Name)]
    public sealed partial class SecsWindowTests : IDisposable
    {
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

        private readonly WpfThread _wpf;
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "nexa-secs-window-" + Guid.NewGuid().ToString("N"));

        public SecsWindowTests(WpfThread wpf)
        {
            _wpf = wpf;
            Directory.CreateDirectory(_folder);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_folder, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        [Fact]
        public void Editing_a_message_changes_the_smd_and_a_wrong_value_is_explained() => _wpf.Run(() =>
        {
            var window = Open();
            try
            {
                Assert.True(window.OpenSmd(SampleSmd()));
                var messages = Grid(window, "MessageGrid");
                Assert.Equal(16, messages.Items.Count);
                Assert.False(window.IsSmdDirty);

                var alarm = window.Smd.Messages.First(m => m.Name == "S5F1_AlarmReport");
                messages.SelectedItem = alarm;
                Assert.Equal("S5F1_AlarmReport", Box(window, "NameBox").Text);
                Assert.Equal("S5F1  알람 알림", Kind(window).Input.Text);
                var items = Grid(window, "ItemGrid");
                Assert.Equal(4, items.Items.Count); // 리스트와 그 안의 셋

                Box(window, "NameBox").Text = "S5F1_Alarm";
                Box(window, "NameBox").RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
                Assert.Equal("S5F1_Alarm", alarm.Name);
                Assert.True(window.IsSmdDirty);
                Assert.EndsWith("*", ((TextBlock)window.FindName("SmdNameText")).Text);

                // 같은 이름은 둘 수 없다.
                var error = (TextBlock)window.FindName("EditorErrorText");
                Box(window, "NameBox").Text = "S5F2_AlarmAck";
                Box(window, "NameBox").RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
                Assert.Equal("S5F1_Alarm", alarm.Name);
                Assert.Equal(Visibility.Visible, error.Visibility);
                Assert.Contains("같은 이름", error.Text);
                Box(window, "NameBox").Text = "S5F1_Alarm";
                Box(window, "NameBox").RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
                Assert.Equal(Visibility.Collapsed, error.Visibility);

                // 항목 값은 적는 대로 SMD와 본문 글에 들어간다.
                items.SelectedIndex = 2;
                Assert.Equal("ALID", Box(window, "ItemNameBox").Text);
                Box(window, "ItemValueBox").Text = "2002";
                Assert.Equal("2002", alarm.Body!.Children[1].Value);
                Assert.Contains("2002", Box(window, "BodyTextBox").Text);

                Box(window, "ItemValueBox").Text = "abc";
                Assert.Equal(Visibility.Visible, error.Visibility);
                Assert.Contains("ALID", error.Text);
                Box(window, "ItemValueBox").Text = "7";
                Assert.Equal(Visibility.Collapsed, error.Visibility);

                // 항목을 넣고, 옮기고, 지운다.
                ((ComboBox)window.FindName("NewItemFormatBox")).SelectedItem = "U2";
                Press(window, "AddItemButton"); // 고른 ALID 바로 뒤에 들어간다.
                Assert.Equal(new[] { "B", "U4", "U2", "A" }, alarm.Body.Children.Select(c => c.Format));
                Press(window, "MoveItemUpButton");
                Assert.Equal(new[] { "B", "U2", "U4", "A" }, alarm.Body.Children.Select(c => c.Format));
                Press(window, "DeleteItemButton");
                Assert.Equal(new[] { "B", "U4", "A" }, alarm.Body.Children.Select(c => c.Format));
                Assert.Equal(4, items.Items.Count);
            }
            finally
            {
                window.Close();
            }
        });

        /// <summary>로그 글을 붙여 넣으면 만들 메시지가 나온다. SMD에 이미 있는 것은 빼고 골라 두고, 고른 것만 넣는다.</summary>
        [Fact]
        public void Pasted_log_text_becomes_messages_in_the_smd() => _wpf.Run(() =>
        {
            var window = Open();
            try
            {
                Assert.True(window.OpenSmd(SampleSmd()));
                var before = window.Smd.Messages.Count;
                Assert.Contains(window.Smd.Messages, m => m.SxFy == "S6F12");
                Assert.DoesNotContain(window.Smd.Messages, m => m.SxFy == "S7F19");

                var convert = window.CreateConvert(fromViewer: false);
                Assert.False(((Button)convert.FindName("AddButton")).IsEnabled);
                Assert.False(convert.Submit(asNewFile: false)); // 고른 것이 없으면 넣지 않는다.

                convert.LoadText("이 줄에는 메시지가 없다");
                Assert.Empty(convert.Rows);
                Assert.Contains("S6F11", ((TextBlock)convert.FindName("EmptyText")).Text);

                convert.LoadText("10:00:00 RECV S7F19 W\n10:00:01 SEND S7F20 <L <A \"R1\"> <A \"R22\">>\n10:00:02 RECV S7F19 W\n10:00:03 RECV S6F12 <B 0x00>\n");
                Assert.Equal(new[] { "S6F12", "S7F19 W", "S7F20" }, convert.Rows.Select(r => r.SxFy));
                Assert.Equal(new[] { 1, 2, 1 }, convert.Rows.Select(r => r.Count));
                Assert.Equal(new[] { "있음", "없음", "없음" }, convert.Rows.Select(r => r.State));
                Assert.Equal(new[] { false, true, true }, convert.Rows.Select(r => r.IsPicked));
                Assert.Equal("S7F19  레시피 목록", convert.Rows[1].Title);
                Assert.Contains("2개", ((TextBlock)convert.FindName("AddButtonText")).Text);
                ((DataGrid)convert.FindName("RowGrid")).SelectedIndex = 2;
                Assert.Contains("\"R22\"", Box(convert, "BodyBox").Text);

                // 로그를 남긴 쪽을 바꾸면 방향이 뒤집힌다.
                Assert.Equal("H->E", convert.Rows[1].Direction);
                ((ComboBox)convert.Input.FindName("WriterBox")).SelectedIndex = 1;
                Assert.Equal("H<-E", convert.Rows[1].Direction);
                ((ComboBox)convert.Input.FindName("WriterBox")).SelectedIndex = 0;

                convert.Rows[2].IsPicked = false;
                Assert.True(convert.Submit(asNewFile: false));
                Assert.Equal(before + 1, window.Smd.Messages.Count);
                Assert.True(window.IsSmdDirty);
                Assert.Equal("S7F19", ((SmdMessage)Grid(window, "MessageGrid").SelectedItem).SxFy);
            }
            finally
            {
                window.AskOverride = _ => MessageBoxResult.No;
                window.Close();
            }
        });

        /// <summary>새 SMD로 열 때 저장하지 않은 변경을 그대로 두겠다고 하면 아무것도 바꾸지 않는다. 긴 파일은 앞부분만 보이고 전체를 변환한다.</summary>
        [Fact]
        public void Converting_to_a_new_smd_asks_first_and_reads_long_files_whole() => _wpf.Run(() =>
        {
            var window = Open();
            try
            {
                Press(window, "AddMessageButton");
                var smd = window.Smd;
                var log = Path.Combine(_folder, "long.log");
                File.WriteAllText(log, new string(' ', 60) + "\n" + string.Concat(Enumerable.Repeat("10:00:00 SEND S1F1 W\n", LogInput.ShownTextLimit / 20)) + "10:00:01 SEND S5F1 W <L <B 1> <U4 9>>\n");
                var convert = window.CreateConvert(fromViewer: false);
                Assert.True(convert.LoadFile(log));
                Assert.Equal(LogInput.ShownTextLimit, ((TextBox)convert.Input.FindName("LogBox")).Text.Length);
                Assert.True(((TextBox)convert.Input.FindName("LogBox")).IsReadOnly);
                Assert.Contains("앞부분만", ((TextBlock)convert.Input.FindName("SourceText")).Text);
                Assert.Contains(convert.Rows, r => r.SxFy == "S5F1 W"); // 보이지 않는 끝 줄

                window.AskOverride = _ => MessageBoxResult.Cancel;
                Assert.False(convert.Submit(asNewFile: true));
                Assert.Same(smd, window.Smd);
                window.AskOverride = _ => MessageBoxResult.No;
                Assert.True(convert.Submit(asNewFile: true));
                Assert.NotSame(smd, window.Smd);
                Assert.Contains(window.Smd.Messages, m => m.SxFy == "S5F1");
                Assert.False(convert.LoadFile(Path.Combine(_folder, "없는 파일.log")));
            }
            finally
            {
                window.AskOverride = _ => MessageBoxResult.No;
                window.Close();
            }
        });

        private static KindPicker Kind(SecsWindow window) => (KindPicker)window.FindName("KindBox");

        private static void PressIn(KindPicker picker, Key key) =>
            picker.Input.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(picker)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });

        /// <summary>빈 메시지에 종류를 고르면 이름·설명·본문 예시까지 채운다. 이미 만든 메시지는 종류, W, 방향만 바꾼다.</summary>
        [Fact]
        public void Picking_a_kind_by_name_fills_a_new_message() => _wpf.Run(() =>
        {
            var window = Open();
            try
            {
                Press(window, "AddMessageButton");
                var message = Assert.Single(window.Smd.Messages);
                Assert.Equal("NewMessage", message.Name);
                var picker = Kind(window);
                picker.Input.Text = "이벤트 리포트";
                picker.Open(true);
                Assert.Equal("S6F11", picker.Matches.First(k => k.Wait && k.Name == "이벤트 리포트").SxFy);
                while (((ListBox)picker.FindName("Rows")).SelectedItem is SecsKind row && row.SxFy != "S6F11") PressIn(picker, Key.Down);
                PressIn(picker, Key.Enter);
                Assert.False(picker.IsOpen);
                Assert.Equal("S6F11 W", message.SxFyW);
                Assert.Equal("H<-E", message.Direction);
                Assert.Equal("S6F11_EventReport", Box(window, "NameBox").Text);
                Assert.Equal("이벤트 리포트", Box(window, "DescriptionBox").Text);
                Assert.NotEmpty(Grid(window, "ItemGrid").Items);

                // 이미 내용이 있는 메시지: 이름과 본문은 그대로다.
                var body = message.Body!.ToItem();
                picker.Input.Text = "s5f2";
                Assert.True(picker.Commit());
                Assert.Equal("S5F2", message.SxFyW);
                Assert.Equal("H->E", message.Direction);
                Assert.Equal("S6F11_EventReport", message.Name);
                Assert.Equal(body, message.Body!.ToItem());

                // 목록에 없는 종류도 받는다. 읽지 못하는 글은 까닭을 보이고 메시지를 건드리지 않는다.
                picker.Input.Text = "S16F1";
                picker.Open(true);
                PressIn(picker, Key.Enter);
                Assert.Equal("S16F1", message.SxFy);
                picker.Input.Text = "S200F1";
                Assert.False(picker.Commit());
                Assert.Equal("S16F1", message.SxFy);
                Assert.Contains("S200F1", ((TextBlock)window.FindName("EditorErrorText")).Text);
                PressIn(picker, Key.Escape);
                Assert.Equal("S16F1", picker.Input.Text);
            }
            finally
            {
                window.Close();
            }
        });

        [Fact]
        public void Body_text_and_standard_messages_fill_the_smd() => _wpf.Run(() =>
        {
            var window = Open();
            try
            {
                Assert.Empty(window.Smd.Messages);
                var presets = (ComboBox)window.FindName("PresetBox");
                presets.SelectedItem = SecsPresets.Find(2, 41);
                var command = Assert.Single(window.Smd.Messages);
                Assert.Equal("S2F41 W", command.SxFyW);
                Assert.Null(presets.SelectedItem); // 다음에 같은 것을 또 고를 수 있게 비운다.
                Assert.Same(command, Grid(window, "MessageGrid").SelectedItem);
                Assert.Equal(Visibility.Visible, ((FrameworkElement)window.FindName("EditorPanel")).Visibility);

                // 본문을 글로 바꾼다. 이름도 같이 읽는다.
                var apply = (Button)window.FindName("ApplyBodyTextButton");
                Assert.False(apply.IsEnabled);
                Box(window, "BodyTextBox").Text = "<L RCMD=<A \"STOP\"> <L COUNT=<U2 3>>>";
                Assert.True(apply.IsEnabled);
                Press(window, "ApplyBodyTextButton");
                Assert.Equal(Item.L(Item.A("STOP"), Item.L(Item.U2(3))), command.Body!.ToItem());
                Assert.Equal("RCMD", command.Body.Children[0].Name);
                Assert.Equal(4, Grid(window, "ItemGrid").Items.Count);

                // 읽지 못하는 글은 본문을 그대로 두고 까닭을 보인다.
                var error = (TextBlock)window.FindName("EditorErrorText");
                Box(window, "BodyTextBox").Text = "<L <A \"STOP\">";
                Press(window, "ApplyBodyTextButton");
                Assert.Equal(Visibility.Visible, error.Visibility);
                Assert.Equal(Item.L(Item.A("STOP"), Item.L(Item.U2(3))), command.Body.ToItem());

                // 비우면 본문이 없다.
                Box(window, "BodyTextBox").Text = string.Empty;
                Press(window, "ApplyBodyTextButton");
                Assert.Null(command.Body);
                Assert.Equal(Visibility.Collapsed, error.Visibility);

                // 저장하고 다시 읽는다.
                var path = Path.Combine(_folder, "made.smd");
                Press(window, "AddMessageButton");
                Assert.Equal(2, window.Smd.Messages.Count);
                window.Smd.Save(path);
                Assert.Equal(2, SmdFile.Load(path).Messages.Count);

                // 지운다(묻는 말에 예).
                window.AskOverride = _ => MessageBoxResult.Yes;
                Press(window, "DeleteMessageButton");
                Assert.Same(command, Assert.Single(window.Smd.Messages));
                window.AskOverride = _ => MessageBoxResult.No;
            }
            finally
            {
                window.Close();
            }
        });

        [Fact]
        public void Smd_check_points_at_counts_that_do_not_match_and_typed_counts_are_checked() => _wpf.Run(() =>
        {
            const string Broken =
                "<SECSMessage>" +
                "<Hello><Header><MessageName>Hello</MessageName><Stream>1</Stream><Function>1</Function><Direction>H&lt;-&gt;E</Direction><Wait>False</Wait></Header><DataItem /></Hello>" +
                "<Event><Header><MessageName>Event</MessageName><Stream>6</Stream><Function>11</Function><Direction>H&lt;-E</Direction><Wait>False</Wait></Header>" +
                "<DataItem><L ItemName=\"\" Count=\"3\" Fixed=\"True\"><U4 ItemName=\"CEID\" Count=\"1\" Fixed=\"True\">7</U4><A ItemName=\"LOTID\" Count=\"10\" Fixed=\"False\">LOT001</A></L></DataItem></Event>" +
                "</SECSMessage>";
            var smd = Path.Combine(_folder, "broken.smd");
            File.WriteAllText(smd, Broken);

            var window = Open();
            try
            {
                var status = (TextBlock)window.FindName("StatusText");
                var bar = (NoticeBar)window.FindName("NoticeBar");

                // 보기 파일에는 고칠 곳이 없다.
                Assert.True(window.OpenSmd(SampleSmd()));
                Assert.DoesNotContain("고칠 곳", status.Text);
                Assert.DoesNotContain(window.CheckSmd(), p => !p.IsNote);
                Assert.Contains("메시지 " + window.Smd.Messages.Count + "개를 검사했다", status.Text);

                // 리스트는 3개라고 적혀 있는데 항목이 2개인 파일: 열 때 알린다.
                Assert.True(window.OpenSmd(smd));
                Assert.Contains("고칠 곳이 1군데 있다", status.Text);
                Assert.Equal(NoticeLevel.Warning, bar.Current!.Level);
                Assert.Contains("S6F11 Event", bar.Current.Detail);
                Assert.Contains("개수는 3로 적혀 있는데 항목이 2개다", bar.Current.Detail);

                // 'SMD 검사'는 찾기에 가려져 있어도 그 메시지를 골라 준다.
                var messages = Grid(window, "MessageGrid");
                Box(window, "MessageSearchBox").Text = "hello";
                Assert.Equal("Hello", ((SmdMessage)messages.SelectedItem).Name);
                Press(window, "CheckSmdButton");
                Assert.Equal(string.Empty, Box(window, "MessageSearchBox").Text);
                Assert.Equal("Event", ((SmdMessage)messages.SelectedItem).Name);
                Assert.Contains("메시지 2개를 검사했다. 고칠 곳이 1군데 있다.", status.Text);

                // 항목을 하나 더 넣으면 개수가 맞는다.
                var body = window.Smd.Messages[1].Body!;
                Grid(window, "ItemGrid").SelectedItem = body;
                Press(window, "AddItemButton");
                Assert.Equal(3, body.Children.Count);
                Assert.Empty(window.CheckSmd());
                Assert.Contains("고칠 곳이 없다", status.Text);

                // 글로 적은 본문: 개수 표기가 내용과 다르면 적용은 하되 알린다.
                ((RadioButton)window.FindName("TextViewButton")).IsChecked = true;
                Box(window, "BodyTextBox").Text = "<L [3] CEID=<U4 [1] 7> LOTID=<A [9] \"LOT001\">>";
                Press(window, "ApplyBodyTextButton");
                Assert.Equal(Item.L(Item.U4(7), Item.A("LOT001")), window.Smd.Messages[1].Body!.ToItem());
                Assert.Contains("적힌 개수와 내용이 다른 곳이 2군데 있다", status.Text);
                Assert.Contains("L: 개수 표기는 3인데 항목이 2개다.", bar.Current!.Detail);
                Assert.Contains("L/LOTID: 개수 표기는 9인데 글자가 6개다.", bar.Current.Detail);

                // 개수가 맞는 글이면 전처럼 조용히 적용한다.
                Box(window, "BodyTextBox").Text = "<L [2] CEID=<U4 [1] 8> LOTID=<A [6] \"LOT002\">>";
                Press(window, "ApplyBodyTextButton");
                Assert.Contains("글을 본문에 적용했다.", status.Text);
                Assert.DoesNotContain("다른 곳", status.Text);
                Assert.Empty(window.CheckSmd().Where(p => !p.IsNote));
            }
            finally
            {
                window.AskOverride = _ => MessageBoxResult.No;
                window.Close();
            }
        });

        [Fact]
        public void Viewer_marks_a_log_whose_written_count_does_not_match_its_body() => _wpf.Run(() =>
        {
            var log = Path.Combine(_folder, "counts.log");
            File.WriteAllLines(log, new[]
            {
                "10:00:00.000 RECV S6F11 W",
                "  <L [3]",
                "    <U4 [1] 7>",
                "    <A [6] 'LOT001'>",
                "  >.",
                "10:00:00.050 SEND S6F12 <B [1] 0x00>",
            });

            var window = Open();
            try
            {
                ((TabControl)window.FindName("Tabs")).SelectedItem = window.FindName("ViewerTab");
                WpfThread.Settle();
                Assert.True(window.OpenLog(log));
                var rows = Grid(window, "ViewerGrid").Items.Cast<SecsLogRow>().ToArray();
                Assert.Equal(new[] { "S6F11 W", "S6F12" }, rows.Select(r => r.SxFy));

                // SMD가 없어도 적힌 개수와 내용이 다른 메시지는 다르다고 나온다.
                Assert.Equal(new[] { SecsCheck.Different, SecsCheck.None }, rows.Select(r => r.Check));
                Assert.Equal("L: 개수 표기는 3인데 항목이 2개다.", Assert.Single(rows[0].Differences));
                Assert.Contains("적힌 개수와 내용이 다름 1", ((TextBlock)window.FindName("ViewerSummaryText")).Text);
                Assert.Contains("! L: 개수 표기는 3인데 항목이 2개다.", Box(window, "ViewerBodyBox").Text);

                ((CheckBox)window.FindName("ProblemsOnlyBox")).IsChecked = true;
                ((CheckBox)window.FindName("ProblemsOnlyBox")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Equal("S6F11 W", Assert.Single(Grid(window, "ViewerGrid").Items.Cast<SecsLogRow>()).SxFy);
            }
            finally
            {
                window.Close();
            }
        });

        [Fact]
        public void Typed_body_text_is_applied_on_leaving_it_and_an_unreadable_one_is_not_dropped_silently() => _wpf.Run(() =>
        {
            var layout = new LayoutStore();
            var smd = Path.Combine(_folder, "typed.smd");
            File.Copy(SampleSmd(), smd);

            var window = Open(layout);
            Assert.True(window.OpenSmd(smd));
            var messages = Grid(window, "MessageGrid");
            var items = (RadioButton)window.FindName("ItemsViewButton");
            var text = (RadioButton)window.FindName("TextViewButton");
            var itemsView = (FrameworkElement)window.FindName("ItemsView");
            var textView = (FrameworkElement)window.FindName("TextView");
            var error = (TextBlock)window.FindName("EditorErrorText");
            var start = window.Smd.Messages.First(m => m.Name == "S2F41_Start");
            var stop = window.Smd.Messages.First(m => m.Name == "S2F41_Stop");

            // 처음에는 항목 보기다. '글'을 누르면 글 보기로 바뀐다.
            messages.SelectedItem = start;
            Assert.True(items.IsChecked);
            Assert.Equal(Visibility.Visible, itemsView.Visibility);
            Assert.Equal(Visibility.Collapsed, textView.Visibility);
            text.IsChecked = true;
            Assert.Equal(Visibility.Collapsed, itemsView.Visibility);
            Assert.Equal(Visibility.Visible, textView.Visibility);

            // 글을 적고 '적용'을 누르지 않은 채 항목 보기로 돌아가면 적용한다.
            Box(window, "BodyTextBox").Text = "<L RCMD=<A \"GO\">>";
            Assert.False(window.IsSmdDirty);
            items.IsChecked = true;
            Assert.Equal(Item.L(Item.A("GO")), start.Body!.ToItem());
            Assert.True(window.IsSmdDirty);
            Assert.Equal(Visibility.Visible, itemsView.Visibility);

            // 다른 메시지를 골라도 적용한다.
            text.IsChecked = true;
            Box(window, "BodyTextBox").Text = "<L RCMD=<A \"AGAIN\">>";
            messages.SelectedItem = stop;
            Assert.Equal(Item.L(Item.A("AGAIN")), start.Body.ToItem());

            // 읽지 못하는 글이면 글 보기에 남아 까닭을 보이고, 본문은 그대로다.
            var before = stop.Body!.ToItem();
            Box(window, "BodyTextBox").Text = "<L <A \"x\">";
            items.IsChecked = true;
            Assert.True(text.IsChecked);
            Assert.Equal(Visibility.Visible, textView.Visibility);
            Assert.Equal(Visibility.Visible, error.Visibility);
            Assert.Equal(before, stop.Body.ToItem());

            // 그 글을 둔 채로는 저장하지 않는다. 닫을 때도 묻고, 저장하라고 하면 닫지 않는다.
            Press(window, "SaveSmdButton");
            Assert.True(window.IsSmdDirty);
            Assert.NotEqual(Item.L(Item.A("AGAIN")), SmdFile.Load(smd).Messages.First(m => m.Name == "S2F41_Start").Body!.ToItem());
            window.AskOverride = _ => MessageBoxResult.Yes;
            window.Close();
            Assert.True(window.IsVisible);

            // 글을 고치면 저장하고 닫는다. 고른 보기는 다음 창이 기억한다.
            Box(window, "BodyTextBox").Text = "<L RCMD=<A \"HALT\">>";
            window.Close();
            Assert.False(window.IsVisible);
            var saved = SmdFile.Load(smd);
            Assert.Equal(Item.L(Item.A("AGAIN")), saved.Messages.First(m => m.Name == "S2F41_Start").Body!.ToItem());
            Assert.Equal(Item.L(Item.A("HALT")), saved.Messages.First(m => m.Name == "S2F41_Stop").Body!.ToItem());
            Assert.Equal("text", layout["secs.bodyview"]);

            var again = Open(layout);
            try
            {
                Assert.True(((RadioButton)again.FindName("TextViewButton")).IsChecked);
                Assert.Equal(Visibility.Visible, ((FrameworkElement)again.FindName("TextView")).Visibility);
                Assert.Equal(Visibility.Collapsed, ((FrameworkElement)again.FindName("ItemsView")).Visibility);
            }
            finally
            {
                again.Close();
            }
        });

        [Fact]
        public void Viewer_reads_a_vendor_log_and_makes_an_smd_that_matches_it() => _wpf.Run(() =>
        {
            var window = Open();
            try
            {
                var tabs = (TabControl)window.FindName("Tabs");
                tabs.SelectedItem = window.FindName("ViewerTab");
                WpfThread.Settle();
                Assert.False(((Button)window.FindName("MakeSmdButton")).IsEnabled);

                Assert.True(window.OpenLog(TestSupport.Sample("secs", "example-vendor.log")));
                Assert.Equal(4, window.ViewerCount);
                Assert.Equal("예제 업체", ((LogFormat)((ComboBox)window.FindName("FormatBox")).SelectedItem).Name);
                var grid = Grid(window, "ViewerGrid");
                Assert.Equal(new[] { "S6F11 W", "S6F12", "S2F41 W", "S2F42" }, grid.Items.Cast<SecsLogRow>().Select(r => r.SxFy));
                Assert.All(grid.Items.Cast<SecsLogRow>(), r => Assert.Equal(SecsCheck.None, r.Check)); // 비교할 SMD가 없다.
                Assert.Contains("5000", Box(window, "ViewerBodyBox").Text);

                // 요청과 응답을 짝짓고 걸린 시간을 보인다. 고른 요청 아래에 응답이 나온다.
                Assert.Equal(new[] { "77 ms", "77 ms", "40 ms", "40 ms" }, grid.Items.Cast<SecsLogRow>().Select(r => r.PairText));
                Assert.Contains("── 응답 S6F12 · 22:15:30.200 · 77 ms 뒤 ──", Box(window, "ViewerBodyBox").Text);
                // 붙여 쓴 시각은 읽기 쉽게 끊어 보이고, 찾기는 어느 쪽으로 적어도 된다.
                Assert.Equal("22:15:30.123", grid.Items.Cast<SecsLogRow>().First().TimeText);
                Assert.True(grid.Items.Cast<SecsLogRow>().First().Matches("22:15:30"));
                Assert.True(grid.Items.Cast<SecsLogRow>().First().Matches("221530123"));
                Assert.Contains("요청·응답 2쌍, 답 없는 요청 0, 가장 느린 응답 77 ms(S6F11 W)", ((TextBlock)window.FindName("ViewerSummaryText")).Text);
                grid.SelectedIndex = 3;
                Assert.Contains("── 요청 S2F41 W · 22:15:31.000 · 40 ms 앞 ──", Box(window, "ViewerBodyBox").Text);
                Assert.Contains("LOT001", Box(window, "ViewerBodyBox").Text);
                ((CheckBox)window.FindName("UnpairedOnlyBox")).IsChecked = true;
                ((CheckBox)window.FindName("UnpairedOnlyBox")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Empty(grid.Items);
                ((CheckBox)window.FindName("UnpairedOnlyBox")).IsChecked = false;
                ((CheckBox)window.FindName("UnpairedOnlyBox")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

                Box(window, "ViewerSearchBox").Text = "s2f41 lot001";
                Assert.Equal("S2F41 W", Assert.Single(grid.Items.Cast<SecsLogRow>()).SxFy);
                Box(window, "ViewerSearchBox").Text = string.Empty;
                Assert.Equal(4, grid.Items.Count);

                // 변환 창은 읽은 로그를 그대로 받는다. 비어 있던 SMD라 모두 골라져 있다.
                var convert = window.CreateConvert(fromViewer: true);
                Assert.Equal("example-vendor.log", ((TextBlock)convert.Input.FindName("SourceText")).Text);
                Assert.All(convert.Rows, r => Assert.True(r.IsPicked));
                Assert.True(convert.Submit(asNewFile: true));
                Assert.Equal(4, window.Smd.Messages.Count);
                Assert.True(window.IsSmdDirty);
                Assert.Same(window.FindName("SimulatorTab"), tabs.SelectedItem);
                Assert.Equal(new[] { "S2F41 H->E", "S2F42 H<-E", "S6F11 H<-E", "S6F12 H->E" }, window.Smd.Messages.Select(m => m.SxFy + " " + m.Direction));

                // 만든 SMD와 비교하면 모두 맞고, 정의를 고치면 다르다고 나온다.
                tabs.SelectedItem = window.FindName("ViewerTab");
                WpfThread.Settle();
                Assert.All(grid.Items.Cast<SecsLogRow>(), r => Assert.Equal(SecsCheck.Same, r.Check));

                // '값도 비교'를 켜면 정의에 적힌 값과 다른 메시지도 다르다고 나온다.
                window.Smd.Messages.First(m => m.Stream == 6 && m.Function == 12).Body!.Value = "1";
                var values = (CheckBox)window.FindName("ValuesBox");
                values.IsChecked = true;
                values.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                var valueRow = grid.Items.Cast<SecsLogRow>().Single(r => r.Check == SecsCheck.Different);
                Assert.Equal("S6F12", valueRow.SxFy);
                Assert.Contains("정의는 1", valueRow.CheckTip);
                values.IsChecked = false;
                values.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.All(grid.Items.Cast<SecsLogRow>(), r => Assert.Equal(SecsCheck.Same, r.Check));

                window.Smd.Messages.First(m => m.Stream == 6 && m.Function == 12).SetBody("U1");
                window.Smd.Remove(window.Smd.Messages.First(m => m.Stream == 2 && m.Function == 42));
                ((ComboBox)window.FindName("WriterBox")).SelectedIndex = 1; // 다시 비교하게 한다(호스트가 남긴 로그로 보면 방향이 뒤집힌다).
                ((ComboBox)window.FindName("WriterBox")).SelectedIndex = 0;
                var checks = grid.Items.Cast<SecsLogRow>().Select(r => r.Check).ToArray();
                Assert.Equal(new[] { SecsCheck.Same, SecsCheck.Different, SecsCheck.Same, SecsCheck.Unknown }, checks);

                ((CheckBox)window.FindName("ProblemsOnlyBox")).IsChecked = true;
                ((CheckBox)window.FindName("ProblemsOnlyBox")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Equal(new[] { "S6F12", "S2F42" }, grid.Items.Cast<SecsLogRow>().Select(r => r.SxFy));
                Assert.StartsWith("! ", Box(window, "ViewerBodyBox").Text);
            }
            finally
            {
                window.Close();
            }
        });

        [Fact]
        public async Task Talks_to_a_host_answers_by_itself_and_keeps_a_log_file()
        {
            var port = FreePort();
            SecsWindow window = null!;
            _wpf.Run(() =>
            {
                window = Open();
                Assert.True(window.OpenSmd(SampleSmd()));
                Box(window, "PortBox").Text = port.ToString();
                Box(window, "DeviceIdBox").Text = "3";
                Box(window, "T3Box").Text = "3";
                Assert.False(((Button)window.FindName("SendButton")).IsEnabled);
                Assert.True(window.StartSession());
                Assert.True(window.IsStarted);
                Assert.False(Box(window, "PortBox").IsEnabled);
            });

            var host = new SecsSession(new SecsSessionSettings { Role = EquipmentRole.Host, Mode = ConnectionMode.Active, Port = port, DeviceId = 3, T3 = 3, T5 = 1 })
            {
                ReplyPicker = request => Task.FromResult(request.Stream == 6 ? request.CreateReply(Item.B(0)) : null),
            };
            try
            {
                var up = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                host.StateChanged += (connected, _) =>
                {
                    if (connected) up.TrySetResult(true);
                };
                host.Start();
                await Within(up.Task);
                await TestSupport.EventuallyAsync(() => On(() => window.IsConnected), "창이 연결되지 않았다");
                _wpf.Run(() => Assert.Equal("연결됨", ((TextBlock)window.FindName("StateText")).Text));

                // 호스트가 물으면 SMD에 적힌 답을 스스로 보낸다.
                var reply = await Within(host.SendAsync(1, 1, true, null));
                Assert.Equal(Item.L(Item.A("EXAMPLE"), Item.A("1.0.0")), reply!.Root);
                await TestSupport.EventuallyAsync(() => On(() => window.LiveCount) == 2, "주고받은 두 줄이 보이지 않는다");

                // 고른 메시지를 보내고 답을 받는다.
                Task send = Task.CompletedTask;
                _wpf.Run(() =>
                {
                    Grid(window, "MessageGrid").SelectedItem = window.Smd.Messages.First(m => m.Name == "S6F11_LotStarted");
                    Assert.True(((Button)window.FindName("SendButton")).IsEnabled);
                    send = window.SendSelectedAsync();
                });
                await Within(send);
                await TestSupport.EventuallyAsync(() => On(() => window.LiveCount) == 4, "보낸 메시지와 답이 보이지 않는다");
                _wpf.Run(() =>
                {
                    Assert.Contains("S6F12을 받았다", ((TextBlock)window.FindName("StatusText")).Text);
                    var rows = Grid(window, "LiveGrid").Items.Cast<SecsLogRow>().ToArray();
                    Assert.Equal(new[] { "받음", "보냄", "보냄", "받음" }, rows.Select(r => r.DirectionText));
                    Assert.Equal(new[] { "S1F1_AreYouThere", "S1F2_OnLineData", "S6F11_LotStarted", "S6F12_EventReportAck" }, rows.Select(r => r.Name));
                    Assert.All(rows, r => Assert.Equal(SecsCheck.Same, r.Check));
                    Assert.Equal("보냄 2 · 받음 2", ((TextBlock)window.FindName("LiveCountText")).Text);

                    // '기록 안 함'을 켠 메시지는 목록과 파일에 남지 않는다.
                    window.Smd.Messages.First(m => m.Name == "S1F1_AreYouThere").NoLogging = true;
                });
                Assert.NotNull(await Within(host.SendAsync(1, 1, true, null)));
                await TestSupport.EventuallyAsync(() => On(() => window.LiveCount) == 5, "답 한 줄만 더 보여야 한다");

                // 자동 응답을 끄면 응답 메시지를 골라 손으로 답한다.
                _wpf.Run(() =>
                {
                    ((ComboBox)window.FindName("AutoReplyBox")).SelectedIndex = 2;
                    Grid(window, "MessageGrid").SelectedItem = window.Smd.Messages.First(m => m.Name == "S2F18_DateTimeData");
                    Assert.Contains("요청을 보낸 뒤에", ((TextBlock)window.FindName("SendHintText")).Text);
                });
                var asked = host.SendAsync(2, 17, true, null);
                await TestSupport.EventuallyAsync(
                    () => On(() => ((TextBlock)window.FindName("SendHintText")).Text.Contains("S2F17 요청에 이 메시지로 답한다")), "받은 요청이 보내기 설명에 나오지 않는다");
                _wpf.Run(() => send = window.SendSelectedAsync());
                await Within(send);
                Assert.Equal(Item.A("2026010112000000"), (await Within(asked))!.Root);
                await TestSupport.EventuallyAsync(() => On(() => window.LiveCount) == 7, "손으로 보낸 답이 보이지 않는다");

                // 형식 검사: 리스트의 항목 수가 정의와 다른 메시지를 받으면 알리고 센다. 같은 것을 또 받으면 세기만 한다.
                await Within(host.SendAsync(2, 41, false, Item.L(Item.A("START"))));
                await TestSupport.EventuallyAsync(() => On(() => window.LiveCount) == 8, "형식이 다른 메시지가 보이지 않는다");
                _wpf.Run(() =>
                {
                    var row = Grid(window, "LiveGrid").Items.Cast<SecsLogRow>().Last();
                    Assert.Equal(SecsCheck.Different, row.Check);
                    var bar = (NoticeBar)window.FindName("NoticeBar");
                    Assert.Equal(NoticeLevel.Warning, bar.Current!.Level);
                    Assert.StartsWith("받은 S2F41", bar.Current.Title);
                    Assert.Contains("형식이 SMD 정의와 다르다", bar.Current.Title);
                    Assert.Contains("개", bar.Current.Detail);
                    Assert.Equal("형식 다름 1", ((TextBlock)window.FindName("LiveDifferentText")).Text);
                    Assert.Equal(Visibility.Visible, ((FrameworkElement)window.FindName("LiveDifferentPill")).Visibility);
                    bar.Hide();
                });
                await Within(host.SendAsync(2, 41, false, Item.L(Item.A("START"))));
                await TestSupport.EventuallyAsync(() => On(() => window.LiveCount) == 9, "두 번째 메시지가 보이지 않는다");
                _wpf.Run(() =>
                {
                    Assert.Equal("형식 다름 2", ((TextBlock)window.FindName("LiveDifferentText")).Text);
                    Assert.Null(((NoticeBar)window.FindName("NoticeBar")).Current);
                });
            }
            finally
            {
                await Within(host.DisposeAsync().AsTask());
                _wpf.Run(() =>
                {
                    window.StopSession();
                    Assert.False(window.IsStarted);
                    Assert.True(Box(window, "PortBox").IsEnabled);
                    window.Close();
                });
            }

            // 창을 닫은 뒤의 기록 파일: 뷰어가 그대로 읽는다.
            var file = Assert.Single(Directory.GetFiles(_folder, "secs-*.log"));
            var entries = SecsLog.Open(file).Entries;
            Assert.Equal(new[] { "S1F1 W", "S1F2", "S6F11 W", "S6F12", "S1F2", "S2F17 W", "S2F18", "S2F41", "S2F41" }, entries.Select(e => e.SxFy));
            Assert.All(entries, e => Assert.Null(e.Problem));
        }

        /// <summary>T3이 지난 것은 보내지 못한 것이 아니다. "보내지 못했다"로 알리면 같은 명령을 두 번 보내게 된다.</summary>
        [Fact]
        public async Task A_missing_reply_is_not_told_as_a_failed_send()
        {
            var port = FreePort();
            SecsWindow window = null!;
            _wpf.Run(() =>
            {
                window = Open();
                Assert.True(window.OpenSmd(SampleSmd()));
                Box(window, "PortBox").Text = port.ToString();
                Box(window, "DeviceIdBox").Text = "3";
                Box(window, "T3Box").Text = "1";
                Assert.True(window.StartSession());
            });

            var received = 0;
            var host = new SecsSession(new SecsSessionSettings { Role = EquipmentRole.Host, Mode = ConnectionMode.Active, Port = port, DeviceId = 3, T3 = 3, T5 = 1 })
            {
                // 첫 요청에만 답한다.
                ReplyPicker = request => Task.FromResult(request.Stream == 6 && Interlocked.Increment(ref received) == 1 ? request.CreateReply(Item.B(0)) : null),
            };
            try
            {
                host.Start();
                await TestSupport.EventuallyAsync(() => On(() => window.IsConnected), "창이 연결되지 않았다", 15000);
                Task Send()
                {
                    Task send = Task.CompletedTask;
                    _wpf.Run(() =>
                    {
                        Grid(window, "MessageGrid").SelectedItem = window.Smd.Messages.First(m => m.Name == "S6F11_LotStarted");
                        send = window.SendSelectedAsync();
                    });
                    return Within(send);
                }

                await Send();
                await Send();
                Assert.Equal(2, Volatile.Read(ref received)); // 상대는 두 번째 요청도 받았다.
                await TestSupport.EventuallyAsync(
                    () => On(() => Grid(window, "LiveGrid").Items.Cast<SecsLogRow>().Count(r => r.IsUnanswered)) == 1, "답 없는 줄이 표시되지 않는다");
                _wpf.Run(() =>
                {
                    var notice = ((NoticeBar)window.FindName("NoticeBar")).Current!;
                    Assert.Equal(NoticeLevel.Warning, notice.Level);
                    Assert.Equal("S6F11 S6F11_LotStarted 답 없음.", notice.Title);
                    Assert.Equal("T3 1초 지남. 상대 상태 확인.", notice.Detail);
                    var rows = Grid(window, "LiveGrid").Items.Cast<SecsLogRow>().ToArray();
                    Assert.Equal(new[] { "S6F11 W", "S6F12", "S6F11 W" }, rows.Select(r => r.SxFy));
                    Assert.Equal(new[] { "", "", "답 없음" }, rows.Select(r => r.PairText)); // 답을 받은 첫 줄은 그대로다.
                    Assert.Equal("요청은 보냄. T3 1초 안에 답 없음.", rows[2].PairTip);
                });

                // 보낼 수 없는 것은 여전히 보내지 못했다고 알린다: 답할 요청이 없는 응답.
                Task failed = Task.CompletedTask;
                _wpf.Run(() =>
                {
                    Grid(window, "MessageGrid").SelectedItem = window.Smd.Messages.First(m => m.Name == "S2F18_DateTimeData");
                    failed = window.SendSelectedAsync();
                });
                await Within(failed);
                _wpf.Run(() =>
                {
                    Assert.Contains("보내지 못했다", ((NoticeBar)window.FindName("NoticeBar")).Current!.Title);
                    Assert.Equal(3, window.LiveCount);
                });
            }
            finally
            {
                await Within(host.DisposeAsync().AsTask());
                _wpf.Run(() =>
                {
                    window.StopSession();
                    window.Close();
                });
            }
        }

        [Fact]
        public async Task Delays_replies_drops_the_link_resends_and_takes_a_message_into_the_smd()
        {
            var port = FreePort();
            SecsWindow window = null!;
            _wpf.Run(() =>
            {
                window = Open();
                Box(window, "PortBox").Text = port.ToString();
                Box(window, "DeviceIdBox").Text = "3";
                Box(window, "T3Box").Text = "3";
                Assert.False(((Button)window.FindName("DropButton")).IsEnabled);
                Assert.False(window.DropConnection()); // 연결이 없으면 끊을 것도 없다.
                Assert.True(window.StartSession());
            });

            var host = new SecsSession(new SecsSessionSettings { Role = EquipmentRole.Host, Mode = ConnectionMode.Active, Port = port, DeviceId = 3, T3 = 1, T5 = 1 })
            {
                ReplyPicker = request => Task.FromResult<SecsMessage?>(request.CreateReply(Item.L())),
            };
            try
            {
                var up = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var down = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var upAgain = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                host.StateChanged += (connected, _) =>
                {
                    if (connected && !up.TrySetResult(true) && down.Task.IsCompleted) upAgain.TrySetResult(true);
                    if (!connected && up.Task.IsCompleted) down.TrySetResult(true);
                };
                host.Start();
                await Within(up.Task);
                await TestSupport.EventuallyAsync(() => On(() => window.IsConnected), "창이 연결되지 않았다");

                // 응답 지연: 연결 중에 바꿔도 다음 답부터 늦는다.
                _wpf.Run(() =>
                {
                    Assert.True(((Button)window.FindName("DropButton")).IsEnabled);
                    Box(window, "ReplyDelayBox").Text = "300";
                    Assert.Contains("300ms 늦춘다", ((TextBlock)window.FindName("StatusText")).Text);
                });
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Assert.NotNull(await Within(host.SendAsync(1, 1, true, null)));
                Assert.True(clock.ElapsedMilliseconds >= 250, "답이 늦지 않았다: " + clock.ElapsedMilliseconds + "ms");

                // 상대의 T3(1초)보다 늦추면 상대는 시간 초과를 본다. 늦은 답은 그래도 나간다.
                _wpf.Run(() => Box(window, "ReplyDelayBox").Text = "1500");
                await Assert.ThrowsAsync<SecsTimeoutException>(() => host.SendAsync(1, 1, true, null));
                await TestSupport.EventuallyAsync(() => On(() => window.LiveCount) == 4, "늦은 답이 보이지 않는다");

                // 틀린 값은 알리고 앞의 값을 쓴다. 0이면 다시 바로 답한다.
                _wpf.Run(() =>
                {
                    Box(window, "ReplyDelayBox").Text = "abc";
                    Assert.Contains("0~600000", ((TextBlock)window.FindName("StatusText")).Text);
                    Box(window, "ReplyDelayBox").Text = "0";
                });

                // 받은 메시지를 골라 그대로 다시 보낸다(이번에는 이쪽이 묻는다).
                Task send = Task.CompletedTask;
                _wpf.Run(() =>
                {
                    var live = Grid(window, "LiveGrid");
                    live.SelectedIndex = 0;
                    Assert.Equal("받음", ((SecsLogRow)live.SelectedItem).DirectionText);
                    Assert.True(((Button)window.FindName("ResendButton")).IsEnabled);
                    send = window.ResendSelectedAsync();
                });
                await Within(send);
                await TestSupport.EventuallyAsync(() => On(() => window.LiveCount) == 6, "다시 보낸 메시지와 답이 보이지 않는다");
                _wpf.Run(() =>
                {
                    Assert.Contains("S1F2을 받았다", ((TextBlock)window.FindName("StatusText")).Text);
                    var rows = Grid(window, "LiveGrid").Items.Cast<SecsLogRow>().ToArray();
                    Assert.Equal(new[] { "보냄", "받음" }, rows.Skip(4).Select(r => r.DirectionText));
                    Assert.Equal("S1F1 W", rows[4].SxFy);

                    // 고른 메시지를 SMD의 정의로 넣는다. 받은 것이므로 호스트가 보내는 방향이다.
                    Assert.Empty(window.Smd.Messages);
                    Assert.True(window.AddSelectedLiveToSmd());
                    var made = Assert.Single(window.Smd.Messages);
                    Assert.Equal("S1F1 W", made.SxFyW);
                    Assert.Equal("H->E", made.Direction);
                    Assert.True(window.IsSmdDirty);
                    Assert.Same(made, Grid(window, "MessageGrid").SelectedItem);
                });

                // 끊기: 멈추지 않았으므로 상대가 다시 붙는다.
                _wpf.Run(() => Assert.True(window.DropConnection()));
                await Within(down.Task);
                await Within(upAgain.Task);
                await TestSupport.EventuallyAsync(() => On(() => window.IsConnected), "끊은 뒤 다시 연결되지 않았다");
                _wpf.Run(() => Assert.True(window.IsStarted));
                Assert.NotNull(await Within(host.SendAsync(1, 1, true, null)));
            }
            finally
            {
                await Within(host.DisposeAsync().AsTask());
                _wpf.Run(() =>
                {
                    window.StopSession();
                    Assert.False(((Button)window.FindName("DropButton")).IsEnabled);
                    window.Close();
                });
            }
        }

        [Fact]
        public void The_command_line_picks_the_smd_the_profile_and_the_connection()
        {
            var options = StartupOptions.Parse(new[] { "x.smd", "--profile", "host", "--ROLE", "Host", "--mode", "ACTIVE", "--address", "10.0.0.5", "--port", "7002", "--device", "3", "--connect" });
            Assert.Equal("x.smd", options.SmdPath);
            Assert.Equal("host", options.Profile);
            Assert.Equal(EquipmentRole.Host, options.Role);
            Assert.Equal(ConnectionMode.Active, options.Mode);
            Assert.Equal("10.0.0.5", options.Address);
            Assert.Equal(7002, options.Port);
            Assert.Equal(3, options.DeviceId);
            Assert.True(options.Connect);
            Assert.EndsWith(Path.Combine("NexaSimulator", "layout-host.txt"), options.LayoutFile);

            // 아무것도 주지 않으면 기억한 대로 띄운다.
            var plain = StartupOptions.Parse(new string[0]);
            Assert.Null(plain.SmdPath);
            Assert.Null(plain.Role);
            Assert.False(plain.Connect);
            Assert.EndsWith(Path.Combine("NexaSimulator", "layout.txt"), plain.LayoutFile);
            var layout = new LayoutStore();
            plain.ApplyTo(layout);
            Assert.Empty(layout.Names);
            options.ApplyTo(layout);
            Assert.Equal("host", layout["secs.role"]);
            Assert.Equal("active", layout["secs.mode"]);
            Assert.Equal("10.0.0.5", layout["secs.address"]);
            Assert.Equal("7002", layout["secs.port"]);
            Assert.Equal("3", layout["secs.device"]);

            string Refused(params string[] args) => Assert.Throws<ArgumentException>(() => StartupOptions.Parse(args)).Message;
            Assert.Contains("알 수 없는 옵션 '--secs'", Refused("--secs"));
            Assert.Contains("--role은 host 또는 equipment다('both')", Refused("--role", "both"));
            Assert.Contains("--mode는 active 또는 passive다('listen')", Refused("--mode", "listen"));
            Assert.Contains("--port '0'는 1~65535 안의 수가 아니다", Refused("--port", "0"));
            Assert.Contains("--device '40000'는 0~32767 안의 수가 아니다", Refused("--device", "40000"));
            Assert.Contains("--profile 'a/b'는 글자·숫자·-·_만 쓴 40자 이하의 이름이 아니다", Refused("--profile", "a/b"));
            Assert.Contains("--port 뒤에 값을 적는다(예: --port 5000)", Refused("--port"));
            Assert.Contains("SMD 파일은 하나만 준다('a.smd', 'b.smd')", Refused("a.smd", "b.smd"));
            Assert.Contains("--profile", StartupOptions.Usage);
        }

        [Fact]
        public void Startup_opens_the_smd_and_remembers_the_layout_in_its_own_file() => _wpf.Run(() =>
        {
            SecsWindow Start(StartupOptions options, string layoutFile, string? legacy)
            {
                var opened = SimulatorStartup.Open(options, layoutFile, legacy, _folder, ScenarioFolder);
                opened.WindowStartupLocation = WindowStartupLocation.Manual;
                opened.Left = -5000;
                opened.Top = -5000;
                opened.ShowActivated = false;
                opened.ShowInTaskbar = false;
                opened.AskOverride = _ => MessageBoxResult.No;
                opened.Show();
                WpfThread.Settle();
                return opened;
            }

            // SECS 창이 PLC 에뮬레이터 안에 있던 때(0.4.x)의 배치 파일: SECS 쪽 줄만 가져온다.
            var legacyFile = Path.Combine(_folder, "legacy-layout.txt");
            const string Legacy = "side=300\nsecs.port=7001\nsecs.role=host\ngrid.SecsLive.@hidden=본문\ngrid.TagGrid.@hidden=Name\n";
            File.WriteAllText(legacyFile, Legacy);
            var layoutFile = Path.Combine(_folder, "own", "layout-eq.txt");
            var window = Start(StartupOptions.Parse(new[] { SampleSmd(), "--profile", "eq", "--device", "9" }), layoutFile, legacyFile);
            Assert.Equal("SECS 시뮬레이터 · eq", window.Title);
            Assert.Equal("7001", Box(window, "PortBox").Text);
            Assert.Equal(1, ((ComboBox)window.FindName("RoleBox")).SelectedIndex);
            Assert.Equal("9", Box(window, "DeviceIdBox").Text); // 명령줄이 기억한 값보다 앞선다.
            Assert.Equal(16, window.Smd.Messages.Count);
            Assert.False(window.IsStarted);
            Box(window, "PortBox").Text = "7002";
            window.Close();

            var saved = LayoutStore.Parse(File.ReadAllText(layoutFile));
            Assert.Null(saved["side"]);
            Assert.Null(saved["grid.TagGrid.@hidden"]);
            Assert.Equal("7002", saved["secs.port"]);
            Assert.Equal("9", saved["secs.device"]);
            Assert.Equal("본문", saved["grid.SecsLive.@hidden"]);
            Assert.EndsWith("example.smd", saved["secs.smd"]);
            Assert.Equal(Legacy, File.ReadAllText(legacyFile)); // 옛 파일에는 쓰지 않는다.

            // 자기 파일이 생긴 뒤에는 옛 파일을 보지 않는다. 프로필이 없으면 제목에 이름이 없다.
            File.WriteAllText(legacyFile, "secs.port=1\n");
            var again = Start(new StartupOptions(), layoutFile, legacyFile);
            Assert.Equal("SECS 시뮬레이터", again.Title);
            Assert.Equal("7002", Box(again, "PortBox").Text);
            Assert.Equal(16, again.Smd.Messages.Count); // 마지막에 쓴 SMD를 다시 연다.
            again.Close();

            // --connect: 뜨자마자 연결을 시작한다.
            var port = FreePort();
            var connecting = Start(StartupOptions.Parse(new[] { "--port", port.ToString(), "--connect" }), Path.Combine(_folder, "layout-connect.txt"), null);
            try
            {
                Assert.True(connecting.IsStarted);
            }
            finally
            {
                connecting.StopSession();
                connecting.Close();
            }
        });

        /// <summary>작은 창에서도 메시지 목록이 보이고 아래 칸이 잘리지 않는다. 연결 설정은 스스로 접히고, 사람이 펴면 그대로 둔다.</summary>
        [Fact]
        public void The_message_list_and_the_live_list_stay_visible_in_the_smallest_window() => _wpf.Run(() =>
        {
            var layout = new LayoutStore();
            var window = Open(layout);
            FrameworkElement Part(string name) => (FrameworkElement)window.FindName(name);
            try
            {
                Assert.True(window.OpenSmd(SampleSmd()));
                window.Width = 1500;
                window.Height = 900;
                window.UpdateLayout();
                Assert.Equal(Visibility.Visible, Part("ConnectionFields").Visibility);

                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
                window.UpdateLayout();
                Assert.Equal(Visibility.Collapsed, Part("ConnectionFields").Visibility);
                // 머리글(34)과 세 줄(30씩)은 온전히 보인다.
                Assert.True(Part("MessageGrid").ActualHeight >= 124, "메시지 목록 높이 " + Part("MessageGrid").ActualHeight);

                // 아래 칸의 바닥이 탭의 바닥을 넘지 않는다.
                var tabs = Part("Tabs");
                var live = Part("LiveGrid");
                var bottom = live.TranslatePoint(new Point(0, live.ActualHeight), tabs).Y;
                Assert.True(bottom <= tabs.ActualHeight, "아래 칸 바닥 " + bottom + ", 탭 높이 " + tabs.ActualHeight);

                // 사람이 펴면 창이 작아도 펴 두고, 다음 창도 그대로다.
                var fold = (CheckBox)window.FindName("LinkFoldBox");
                fold.IsChecked = true;
                fold.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                window.UpdateLayout();
                Assert.Equal(Visibility.Visible, Part("ConnectionFields").Visibility);
            }
            finally
            {
                window.Close();
            }

            Assert.Equal("1", layout["secs.link"]);
        });

        /// <summary>덜 쓰는 설정은 접혀 있고, 켜 둔 통신 이상은 접혀 있어도 칩으로 보인다. 펴 둔 것과 켜 둔 것은 다음 창에서도 같다.</summary>
        [Fact]
        public void Rarely_used_settings_fold_away_and_faults_left_on_stay_in_sight() => _wpf.Run(() =>
        {
            var layout = new LayoutStore();
            Visibility Shown(Window w, string name) => ((FrameworkElement)w.FindName(name)).Visibility;
            var window = Open(layout);
            try
            {
                Assert.Equal(Visibility.Collapsed, Shown(window, "MorePanel"));
                Assert.All(new[] { "DelayChip", "FaultChip", "HoldChip" }, chip => Assert.Equal(Visibility.Collapsed, Shown(window, chip)));

                var more = (CheckBox)window.FindName("MoreBox");
                more.IsChecked = true;
                more.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Equal(Visibility.Visible, Shown(window, "MorePanel"));

                Box(window, "ReplyDelayBox").Text = "300";
                Assert.Equal(Visibility.Visible, Shown(window, "DelayChip"));
                Assert.Equal("응답 지연 300ms", ((TextBlock)window.FindName("DelayChipText")).Text);
                ((ComboBox)window.FindName("ReplyFaultBox")).SelectedIndex = (int)ReplyFault.S9F7;
                Assert.Equal("틀린 응답: S9F7 틀린 데이터", ((TextBlock)window.FindName("FaultChipText")).Text);
                var hold = (CheckBox)window.FindName("HoldSelectBox");
                hold.IsChecked = true;
                hold.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Equal(Visibility.Visible, Shown(window, "HoldChip"));

                // 끄면 칩도 사라진다.
                Box(window, "ReplyDelayBox").Text = "0";
                Assert.Equal(Visibility.Collapsed, Shown(window, "DelayChip"));

                // 기록 파일은 이름만 보이고 전체 경로는 풍선 도움말에 있다.
                var file = (TextBlock)window.FindName("LiveFileText");
                Assert.StartsWith("기록 파일: secs-", file.Text);
                Assert.DoesNotContain(_folder, file.Text);
                Assert.StartsWith(_folder, (string)file.ToolTip);
            }
            finally
            {
                window.Close();
            }

            var next = Open(layout);
            try
            {
                Assert.Equal(Visibility.Visible, Shown(next, "MorePanel"));
                Assert.Equal(Visibility.Visible, Shown(next, "FaultChip"));
                Assert.Equal(Visibility.Visible, Shown(next, "HoldChip"));
                Assert.Equal(Visibility.Collapsed, Shown(next, "DelayChip"));
            }
            finally
            {
                next.Close();
            }
        });

        [Fact]
        public void Fault_choices_and_the_reply_delay_of_a_message_are_kept() => _wpf.Run(() =>
        {
            var layout = new LayoutStore();
            var smd = Path.Combine(_folder, "faults.smd");
            File.Copy(SampleSmd(), smd);
            var window = Open(layout);
            try
            {
                Assert.True(window.OpenSmd(smd));
                var status = (TextBlock)window.FindName("StatusText");
                var fault = (ComboBox)window.FindName("ReplyFaultBox");
                var hold = (CheckBox)window.FindName("HoldSelectBox");
                Assert.Equal(0, fault.SelectedIndex);
                Assert.Equal(Enum.GetValues(typeof(ReplyFault)).Length, fault.Items.Count);
                fault.SelectedIndex = (int)ReplyFault.S9F7;
                Assert.Contains("S9F7", status.Text);
                Assert.StartsWith("S9F7", (string)((ComboBoxItem)fault.SelectedItem).Content);
                fault.SelectedIndex = (int)ReplyFault.WrongSystemBytes;
                Assert.Contains("틀린 SystemBytes", status.Text);
                hold.IsChecked = true;
                hold.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Contains("Select를 하지 않는다", status.Text);

                // 메시지마다 다른 응답 지연은 SMD에 적힌다.
                var start = window.Smd.Messages.First(m => m.Name == "S2F41_Start");
                Grid(window, "MessageGrid").SelectedItem = start;
                var delay = Box(window, "MessageDelayBox");
                Assert.Equal("0", delay.Text);
                delay.Text = "250";
                delay.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
                Assert.Equal(250, start.ReplyDelayMs);
                Assert.True(window.IsSmdDirty);
                delay.Text = "abc";
                delay.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
                Assert.Equal(250, start.ReplyDelayMs);
                Assert.Contains("응답 지연", ((TextBlock)window.FindName("EditorErrorText")).Text);
            }
            finally
            {
                window.Close();
            }

            // 다음 창이 고른 것을 기억한다.
            var next = Open(layout);
            try
            {
                Assert.Equal((int)ReplyFault.WrongSystemBytes, ((ComboBox)next.FindName("ReplyFaultBox")).SelectedIndex);
                Assert.True(((CheckBox)next.FindName("HoldSelectBox")).IsChecked);
            }
            finally
            {
                next.Close();
            }
        });

        [Fact]
        public void Wrong_connection_settings_are_explained_and_nothing_starts() => _wpf.Run(() =>
        {
            var window = Open();
            try
            {
                Box(window, "PortBox").Text = "70000";
                Assert.False(window.StartSession());
                Assert.False(window.IsStarted);
                Assert.Contains("연결 설정이 틀렸다", ((TextBlock)window.FindName("StatusText")).Text);

                Box(window, "PortBox").Text = "five";
                Assert.False(window.StartSession());
                Assert.False(window.IsStarted);
            }
            finally
            {
                window.Close();
            }
        });

        [Fact]
        public void Closing_asks_about_an_unsaved_smd_and_the_next_window_remembers_the_settings() => _wpf.Run(() =>
        {
            var layout = new LayoutStore();
            var smd = Path.Combine(_folder, "mine.smd");
            File.Copy(SampleSmd(), smd);

            var window = Open(layout);
            Assert.True(window.OpenSmd(smd));
            Box(window, "PortBox").Text = "5123";
            ((ComboBox)window.FindName("RoleBox")).SelectedIndex = 1;
            Press(window, "AddMessageButton");
            Assert.True(window.IsSmdDirty);

            window.AskOverride = _ => MessageBoxResult.Cancel;
            window.Close();
            Assert.True(window.IsVisible);
            Assert.False(window.ConfirmClose());

            // 예라고 답하면 저장하고 닫는다.
            window.AskOverride = _ => MessageBoxResult.Yes;
            window.Close();
            Assert.False(window.IsVisible);
            Assert.Equal(17, SmdFile.Load(smd).Messages.Count);
            Assert.Equal("5123", layout["secs.port"]);
            Assert.Equal("host", layout["secs.role"]);

            var again = Open(layout);
            try
            {
                Assert.Equal("5123", Box(again, "PortBox").Text);
                Assert.Equal(1, ((ComboBox)again.FindName("RoleBox")).SelectedIndex);
                Assert.Equal(17, again.Smd.Messages.Count); // 마지막에 쓴 SMD를 다시 연다.
                Assert.False(again.IsSmdDirty);
                Assert.True(again.ConfirmClose());
            }
            finally
            {
                again.Close();
            }
        });

        /// <summary>PLC 에뮬레이터에서 떼어 낸 뒤로는 이 창이 밝게·어둡게를 바꾸는 자리다. 띄울 때 쓰고 있는 테마가 골라져 있다.</summary>
        [Fact]
        public void Theme_buttons_show_the_theme_in_use() => _wpf.Run(() =>
        {
            var window = Open();
            try
            {
                var light = (RadioButton)window.FindName("LightThemeButton");
                var dark = (RadioButton)window.FindName("DarkThemeButton");
                Assert.Equal(!ThemeManager.IsDark, light.IsChecked);
                Assert.Equal(ThemeManager.IsDark, dark.IsChecked);
                Assert.Equal("밝은 화면", AutomationProperties.GetName(light));
                Assert.Equal("어두운 화면", AutomationProperties.GetName(dark));
            }
            finally
            {
                window.Close();
            }
        });

        [Fact]
        public void Several_messages_are_copied_and_deleted_at_once() => _wpf.Run(() =>
        {
            var window = Open();
            try
            {
                Assert.True(window.OpenSmd(SampleSmd()));
                var grid = Grid(window, "MessageGrid");
                var all = window.Smd.Messages.Count;
                var picked = window.Smd.Messages.Take(3).ToArray();
                void Pick()
                {
                    grid.SelectedItems.Clear();
                    foreach (var message in picked) grid.SelectedItems.Add(message);
                }

                // 묻는 말에 개수와 이름이 있다. 아니오면 그대로다.
                Pick();
                string? asked = null;
                window.AskOverride = text =>
                {
                    asked = text;
                    return MessageBoxResult.No;
                };
                Press(window, "DeleteMessageButton");
                Assert.Equal(all, window.Smd.Messages.Count);
                Assert.Contains("메시지 3개 삭제?", asked);
                Assert.Contains(picked[0].Name, asked);

                // 복사하면 고른 것만큼 는다.
                Press(window, "CopyMessageButton");
                Assert.Equal(all + 3, window.Smd.Messages.Count);
                Assert.Contains("메시지 3개 복사됨", ((TextBlock)window.FindName("StatusText")).Text);

                // Delete 키: 한 번만 묻고 고른 셋을 지운 뒤 아래 줄을 고른다.
                Pick();
                var asks = 0;
                window.AskOverride = _ =>
                {
                    asks++;
                    return MessageBoxResult.Yes;
                };
                Assert.True(window.HandleKey(Key.Delete, ModifierKeys.None, grid));
                Assert.Equal(1, asks);
                Assert.Equal(all, window.Smd.Messages.Count);
                Assert.All(picked, message => Assert.DoesNotContain(message, window.Smd.Messages));
                Assert.Contains("메시지 3개 삭제됨", ((TextBlock)window.FindName("StatusText")).Text);
                Assert.NotNull(grid.SelectedItem);

                // 하나만 고르면 그 이름으로 묻는다.
                var one = (SmdMessage)grid.SelectedItem;
                window.AskOverride = text =>
                {
                    asked = text;
                    return MessageBoxResult.Yes;
                };
                Assert.True(window.HandleKey(Key.Delete, ModifierKeys.None, grid));
                Assert.Equal("'" + one.Name + "'(" + one.SxFy + ") 삭제?", asked);
                Assert.Equal(all - 1, window.Smd.Messages.Count);

                // 글 칸에서 누른 Delete는 건드리지 않는다(글자를 지우는 키다).
                Assert.False(window.HandleKey(Key.Delete, ModifierKeys.None, Box(window, "NameBox")));
                Assert.Equal(all - 1, window.Smd.Messages.Count);
            }
            finally
            {
                window.AskOverride = _ => MessageBoxResult.No;
                window.Close();
            }
        });

        /// <summary>F1과 물음표 단추가 도움말을 연다. 지금 탭에 맞는 주제를 보이고, 창은 하나만 띄운다.</summary>
        [Fact]
        public void F1_opens_one_help_window_on_the_topic_of_the_tab() => _wpf.Run(() =>
        {
            var window = Open();
            try
            {
                Assert.True(window.HandleKey(Key.F1, ModifierKeys.None, Box(window, "PortBox")));
                var help = Assert.Single(window.OwnedWindows.OfType<NexaOps.Common.Wpf.HelpWindow>());
                Assert.Equal("처음 쓰기", help.CurrentTopic);

                ((TabControl)window.FindName("Tabs")).SelectedItem = window.FindName("ViewerTab");
                Press(window, "HelpButton");
                Assert.Same(help, Assert.Single(window.OwnedWindows.OfType<NexaOps.Common.Wpf.HelpWindow>()));
                Assert.Equal("로그로 SMD 만들기", help.CurrentTopic);

                // 닫았다가 다시 열 수 있다.
                help.Close();
                Assert.Empty(window.OwnedWindows);
                Assert.NotSame(help, window.ShowHelp());
            }
            finally
            {
                window.Close();
            }
        });

        [Fact]
        public void Keys_change_body_items() => _wpf.Run(() =>
        {
            var window = Open();
            try
            {
                Assert.True(window.OpenSmd(SampleSmd()));
                var items = Grid(window, "ItemGrid");
                var start = window.Smd.Messages.First(m => m.Name == "S2F41_Start");
                Grid(window, "MessageGrid").SelectedItem = start;
                var before = start.Body!.ToItem();
                var count = start.Body.Children.Count;

                // 첫 항목을 복제하고(Ctrl+D), 위로 올리고(Alt+↑), 지운다(Delete). 본문은 처음과 같다.
                items.SelectedIndex = 1;
                Assert.True(window.HandleKey(Key.D, ModifierKeys.Control, items));
                Assert.Equal(count + 1, start.Body.Children.Count);
                Assert.True(window.HandleKey(Key.Up, ModifierKeys.Alt, items));
                Assert.True(window.HandleKey(Key.Delete, ModifierKeys.None, items));
                Assert.Equal(before, start.Body.ToItem());

                // Insert는 고른 항목 아래에 넣는다.
                items.SelectedIndex = 1;
                Assert.True(window.HandleKey(Key.Insert, ModifierKeys.None, items));
                Assert.Equal(count + 1, start.Body.Children.Count);

                // 항목 표 밖에서는 이 키들을 건드리지 않는다.
                Assert.False(window.HandleKey(Key.Insert, ModifierKeys.None, Box(window, "NameBox")));
                Assert.False(window.HandleKey(Key.Up, ModifierKeys.Alt, Grid(window, "MessageGrid")));
                Assert.Equal(count + 1, start.Body.Children.Count);

                // 로그 뷰어 탭에서는 보내기 키가 듣지 않는다.
                ((TabControl)window.FindName("Tabs")).SelectedItem = window.FindName("ViewerTab");
                Assert.False(window.HandleKey(Key.F5, ModifierKeys.None, null));
                Assert.True(window.HandleKey(Key.F, ModifierKeys.Control, null));
            }
            finally
            {
                window.Close();
            }
        });

        [Fact]
        public async Task Keys_send_the_picked_message_and_resend_a_row()
        {
            var port = FreePort();
            SecsWindow window = null!;
            _wpf.Run(() =>
            {
                window = Open();
                Assert.True(window.OpenSmd(SampleSmd()));
                Box(window, "PortBox").Text = port.ToString();
                Box(window, "DeviceIdBox").Text = "3";
                Box(window, "T3Box").Text = "3";
                Grid(window, "MessageGrid").SelectedItem = window.Smd.Messages.First(m => m.Name == "S6F11_LotStarted");

                // 연결 전에는 보내지 않고 까닭을 상태 줄에 보인다.
                Assert.True(window.HandleKey(Key.F5, ModifierKeys.None, null));
                Assert.Equal(((TextBlock)window.FindName("SendHintText")).Text, ((TextBlock)window.FindName("StatusText")).Text);
                Assert.Equal(0, window.LiveCount);

                // 글 보기 안의 Ctrl+Enter는 창이 가로채지 않는다(글을 본문에 적용하는 키다).
                Assert.False(window.HandleKey(Key.Enter, ModifierKeys.Control, Box(window, "BodyTextBox")));
                Assert.True(window.StartSession());
            });

            var host = new SecsSession(new SecsSessionSettings { Role = EquipmentRole.Host, Mode = ConnectionMode.Active, Port = port, DeviceId = 3, T3 = 3, T5 = 1 })
            {
                ReplyPicker = request => Task.FromResult(request.Stream == 6 ? request.CreateReply(Item.B(0)) : null),
            };
            try
            {
                var up = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                host.StateChanged += (connected, _) =>
                {
                    if (connected) up.TrySetResult(true);
                };
                host.Start();
                await Within(up.Task);
                await TestSupport.EventuallyAsync(() => On(() => window.IsConnected), "창이 연결되지 않았다");

                // F5, Ctrl+Enter, 목록의 Enter가 모두 고른 메시지를 보낸다.
                _wpf.Run(() => Assert.True(window.HandleKey(Key.F5, ModifierKeys.None, null)));
                await TestSupport.EventuallyAsync(() => On(() => window.LiveCount) == 2, "F5로 보낸 메시지와 답이 보이지 않는다");
                _wpf.Run(() => Assert.True(window.HandleKey(Key.Enter, ModifierKeys.Control, Box(window, "NameBox"))));
                await TestSupport.EventuallyAsync(() => On(() => window.LiveCount) == 4, "Ctrl+Enter로 보낸 메시지와 답이 보이지 않는다");
                _wpf.Run(() => Assert.True(window.HandleKey(Key.Enter, ModifierKeys.None, Grid(window, "MessageGrid"))));
                await TestSupport.EventuallyAsync(() => On(() => window.LiveCount) == 6, "Enter로 보낸 메시지와 답이 보이지 않는다");

                // Ctrl+R은 주고받은 메시지에서 고른 줄을 다시 보낸다.
                _wpf.Run(() =>
                {
                    var live = Grid(window, "LiveGrid");
                    live.SelectedItem = live.Items.Cast<SecsLogRow>().First(row => row.Name == "S6F11_LotStarted");
                    Assert.True(window.HandleKey(Key.R, ModifierKeys.Control, null));
                });
                await TestSupport.EventuallyAsync(() => On(() => window.LiveCount) == 8, "Ctrl+R로 다시 보낸 메시지와 답이 보이지 않는다");
            }
            finally
            {
                await Within(host.DisposeAsync().AsTask());
                _wpf.Run(() =>
                {
                    window.StopSession();
                    window.Close();
                });
            }
        }

        /// <summary>배율이 크면 창이 화면보다 커진다. 두 창 모두 작업 영역 안에 열려 아래쪽 단추와 상태 줄이 보인다.</summary>
        [Fact]
        public void The_main_and_convert_windows_open_inside_the_work_area() => _wpf.Run(() =>
        {
            var main = new SecsWindow(new LayoutStore(), _folder, new[] { TestSupport.Sample("secs", "log-formats") }, scenarioFolder: ScenarioFolder)
            {
                AskOverride = _ => MessageBoxResult.No,
            };
            try
            {
                OpensInside(main);
                OpensInside(main.CreateConvert(fromViewer: false));
            }
            finally
            {
                main.Close();
            }

            void OpensInside(Window window)
            {
                var area = SystemParameters.WorkArea;
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = area.Left;
                window.Top = area.Top;
                window.Height = 5000;
                // CI의 화면(너비 1024)은 메인 창의 최소 너비보다 좁다. 최소 크기는 이 시험이 보는 것이 아니므로 화면까지만 둔다.
                window.MinWidth = Math.Min(window.MinWidth, area.Width);
                window.ShowActivated = false;
                window.ShowInTaskbar = false;
                window.Show();
                WpfThread.Settle();
                var bounds = new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight);
                if (window != main) window.Close();
                Assert.True(area.Contains(bounds), window.Title + " 창 " + bounds + "이 작업 영역 " + area + " 밖에 있다.");
            }
        });

        private SecsWindow Open(LayoutStore? layout = null)
        {
            var window = new SecsWindow(layout ?? new LayoutStore(), _folder, new[] { TestSupport.Sample("secs", "log-formats") }, scenarioFolder: ScenarioFolder)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -5000,
                Top = -5000,
                ShowActivated = false,
                ShowInTaskbar = false,
                AskOverride = _ => MessageBoxResult.No,
            };
            window.Show();
            WpfThread.Settle();
            return window;
        }

        /// <summary>시험의 시나리오 폴더. 이 PC의 사용자 폴더를 읽지 않게 따로 둔다.</summary>
        private string ScenarioFolder => Path.Combine(_folder, "scenarios");

        private static string SampleSmd() => TestSupport.Sample("secs", "example.smd");

        private static TextBox Box(Window window, string name) => (TextBox)window.FindName(name);

        private static DataGrid Grid(Window window, string name) => (DataGrid)window.FindName(name);

        private static void Press(Window window, string name) => ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        /// <summary>화면 스레드에서 값을 읽는다.</summary>
        private T On<T>(Func<T> read)
        {
            T value = default!;
            _wpf.Run(() => value = read());
            return value;
        }

        private static async Task Within(Task task)
        {
            if (await Task.WhenAny(task, Task.Delay(Limit)) != task) throw new TimeoutException("제한 시간 안에 끝나지 않았다.");
            await task;
        }

        private static async Task<T> Within<T>(Task<T> task)
        {
            if (await Task.WhenAny(task, Task.Delay(Limit)) != task) throw new TimeoutException("제한 시간 안에 끝나지 않았다.");
            return await task;
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }
    }
}
