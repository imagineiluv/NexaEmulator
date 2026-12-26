using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NexaGEM.Abstractions;
using NexaSimulator.Desktop;
using NexaSimulator.Desktop.ViewModels;
using NexaSimulator.Secs;
using Xunit;

namespace NexaSimulator.Tests
{
    /// <summary>로그로 보내기 창: 로그를 넣으면 형식을 확인하고, 고른 것을 그대로 보낸다.</summary>
    public sealed partial class SecsWindowTests
    {
        private const string MixedLog =
            "10:00:00 SEND S5F1 W <L <B 0x81> <U4 1001> <A \"PRESSURE\">>\n" + // 정의와 같다
            "10:00:01 RECV S5F2 <B 0x00>\n" +                                // 상대가 보낸 것
            "10:00:02 SEND S5F1 W <L <B 0x81> <U4 1001>>\n" +               // 항목 하나가 모자란다
            "10:00:03 SEND S5F1 W <L <B 0x81> <U4 10\n" +                   // 잘렸다
            "10:00:04 SEND S7F19 W\n" +                                      // SMD에 없다
            "10:00:05 SEND S2F18 <A \"2026010112000000\">\n";               // 응답. SMD에는 호스트가 보내는 것으로 있다

        private static string TextOf(FrameworkElement window, string name) => ((TextBlock)window.FindName(name)).Text;

        /// <summary>형식이 맞고 이쪽이 보낸 요청만 골라 둔다. 읽지 못한 것은 고를 수 없다.</summary>
        [Fact]
        public void A_pasted_log_is_checked_and_only_good_requests_are_picked() => _wpf.Run(() =>
        {
            var window = Open();
            try
            {
                Assert.True(window.OpenSmd(SampleSmd()));
                var send = window.CreateSendLog(fromViewer: false);
                Assert.Same(send, window.CreateSendLog(fromViewer: false)); // 하나만 둔다.
                Assert.Empty(send.Rows);
                Assert.Contains("형식 확인", TextOf(send, "EmptyText"));

                send.LoadText(MixedLog);
                Assert.Equal(new[] { "S5F1 W", "S5F2", "S5F1 W", "S5F1 W", "S7F19 W", "S2F18" }, send.Rows.Select(r => r.SxFy));
                Assert.Equal(
                    new[] { SecsCheck.Same, SecsCheck.Same, SecsCheck.Different, SecsCheck.Unreadable, SecsCheck.Unknown, SecsCheck.Unknown },
                    send.Rows.Select(r => r.Format));
                Assert.Equal(new[] { true, false, false, false, true, false }, send.Rows.Select(r => r.IsPicked));
                Assert.Equal("로그 6건 중 2건 선택 (제외: 상대가 보낸 것 1, 형식 다름 1, 읽지 못함 1, 응답 1)", TextOf(send, "NotesText"));
                Assert.Equal("보내기 (2건)", TextOf(send, "SendButtonText"));
                Assert.False(((Button)send.FindName("SendButton")).IsEnabled); // 연결하지 않았다.
                Assert.Equal("레시피 목록", send.Rows[4].Title);

                // 고른 줄의 다른 점이 본문 위에 나온다.
                ((DataGrid)send.FindName("RowGrid")).SelectedIndex = 2;
                Assert.StartsWith("! ", Box(send, "BodyBox").Text);

                // 형식이 다른 것도 사람이 켜면 보낸다. 읽지 못한 것은 켜지지 않는다.
                send.Rows[2].IsPicked = true;
                send.Rows[3].IsPicked = true;
                Assert.True(send.Rows[2].IsPicked);
                Assert.False(send.Rows[3].IsPicked);

                // 호스트가 남긴 로그면 보낸 쪽이 뒤집힌다.
                ((ComboBox)send.Input.FindName("WriterBox")).SelectedIndex = 1;
                Assert.Equal("상대가 보낸 것", send.Rows[4].LeftOut);
                ((ComboBox)send.Input.FindName("WriterBox")).SelectedIndex = 0;

                // SMD가 바뀌면 다시 확인한다. 사람이 끈 것은 그대로 둔다.
                send.Rows[0].IsPicked = false;
                window.Smd.AddCopy(SmdFromLog.Build(new[] { send.Rows[4].Entry }, EquipmentRole.Equipment, null).File.Messages[0], "S7F19_List");
                send.SmdChanged();
                send.Recheck();
                Assert.Equal(SecsCheck.Same, send.Rows[4].Format);
                Assert.Equal("S7F19_List", send.Rows[4].Title);
                Assert.False(send.Rows[0].IsPicked);
                Assert.True(send.Rows[4].IsPicked);

                // 한글은 A 항목에 담기지 않아 ?로 나간다. 형식이 맞아도 고르지 않고 까닭을 보인다.
                send.LoadText("SEND S5F1 W <L <B 0x81> <U4 1001> <A \"압력\">>");
                Assert.Equal(SecsCheck.Different, send.Rows[0].Format);
                Assert.Equal("다름 1", send.Rows[0].CheckText);
                Assert.False(send.Rows[0].IsPicked);
                Assert.Contains("?로 바뀌어", Box(send, "BodyBox").Text);

                // 하나만 넣으면 응답이라도 고른다.
                send.LoadText("S2F18 <A \"2026010112000000\">");
                Assert.True(Assert.Single(send.Rows).IsPicked);
                send.Close();
                Assert.NotSame(send, window.CreateSendLog(fromViewer: false));
            }
            finally
            {
                window.AskOverride = _ => MessageBoxResult.No;
                window.Close();
            }
        });

        /// <summary>SMD 없이도 로그에 적힌 그대로 순서대로 나가고, 줄마다 답이 표시된다. 중지하면 남은 것을 보내지 않는다.</summary>
        [Fact]
        public async Task Messages_of_a_pasted_log_go_out_as_written()
        {
            var port = FreePort();
            SecsWindow window = null!;
            SendLogWindow send = null!;
            _wpf.Run(() =>
            {
                window = Open();
                Box(window, "PortBox").Text = port.ToString();
                Box(window, "DeviceIdBox").Text = "3";
                Box(window, "T3Box").Text = "20";
                ((ComboBox)window.FindName("AutoReplyBox")).SelectedIndex = 2;
                send = window.CreateSendLog(fromViewer: false);
                send.LoadText(
                    "10:00:00 SEND S6F11 W <L [3] <U4 1> <U4 100> <L [1] <L [2] <U4 10> <L [2] <A \"LOT001\"> <F4 23.5>>>>>\n" +
                    "10:00:01 SEND S5F1 <L [3] <B 0x81> <U4 7> <A \"HOT\">>\n" +
                    "10:00:02 SEND S5F1 <L [3] <B 0x81> <U4 7>>\n"); // 적힌 개수와 다르다
                Assert.Equal(new[] { "SMD 없음", "SMD 없음", "다름 1" }, send.Rows.Select(r => r.CheckText));
                Assert.Equal(new[] { true, true, false }, send.Rows.Select(r => r.IsPicked));
                Assert.Equal(Visibility.Visible, ((Button)send.FindName("ConnectButton")).Visibility);
                Press(send, "ConnectButton");
                Assert.True(window.IsStarted);
                Assert.Equal(Visibility.Collapsed, ((Button)send.FindName("ConnectButton")).Visibility);
            });

            var received = new List<SecsMessage>();
            var host = new SecsSession(new SecsSessionSettings { Role = EquipmentRole.Host, Mode = ConnectionMode.Active, Port = port, DeviceId = 3, T3 = 3, T5 = 1 })
            {
                // S1F1에는 답하지 않는다.
                ReplyPicker = request =>
                {
                    lock (received) received.Add(request);
                    return Task.FromResult(request.Stream == 6 ? request.CreateReply(Item.B(0)) : null);
                },
            };
            try
            {
                host.Start();
                await TestSupport.EventuallyAsync(() => On(() => ((Button)send.FindName("SendButton")).IsEnabled), "연결돼도 보내기가 켜지지 않는다", 15000);
                Task run = Task.CompletedTask;
                _wpf.Run(() => run = send.SendPickedAsync());
                await Within(run);
                _wpf.Run(() =>
                {
                    Assert.StartsWith("S6F12 받음", send.Rows[0].ResultText);
                    Assert.Equal("보냄", send.Rows[1].ResultText);
                    Assert.Equal(string.Empty, send.Rows[2].ResultText);
                    Assert.Contains("2건 보내기 끝", TextOf(send, "StateText"));
                    Assert.False(send.Input.IsLocked);
                });
                await TestSupport.EventuallyAsync(() => On(() => window.LiveCount) == 3, "보낸 메시지가 메인 창에 보이지 않는다");
                _wpf.Run(() =>
                {
                    var sent = Grid(window, "LiveGrid").Items.Cast<SecsLogRow>().Where(r => r.IsSent).ToArray();
                    Assert.Equal(send.Rows.Take(2).Select(r => r.Entry.Body!.Item), sent.Select(r => r.Entry.Body!.Item));

                    // 답할 요청이 없는 응답은 보내지 못한 까닭이 나온다.
                    send.LoadText("S2F18 <A \"2026010112000000\">");
                    run = send.SendPickedAsync();
                });
                await Within(run);
                _wpf.Run(() =>
                {
                    Assert.Equal("보내지 못함", send.Rows[0].ResultText);
                    Assert.Contains("S2F17", send.Rows[0].ResultTip);
                    Assert.Contains("확인 필요 1건", TextOf(send, "StateText"));

                    // 답을 기다리는 중에 중지한다. T3(20초)을 기다리지 않고 다음 것도 보내지 않는다.
                    send.LoadText("SEND S1F1 W\nSEND S5F1 <L <B 1> <U4 9> <A \"NO\">>\n");
                    Assert.True(send.HandleKey(Key.F5, ModifierKeys.None));
                    Assert.True(send.IsSending);
                    Assert.True(send.Input.IsLocked);
                    Assert.False(((Button)send.FindName("SendButton")).IsEnabled);
                });
                await TestSupport.EventuallyAsync(() =>
                {
                    lock (received) return received.Any(m => m.Stream == 1 && m.Function == 1);
                }, "S1F1이 가지 않았다");
                _wpf.Run(() => Press(send, "StopButton"));
                await TestSupport.EventuallyAsync(() => On(() => !send.IsSending), "중지되지 않는다");
                _wpf.Run(() =>
                {
                    Assert.Equal(new[] { "중지", string.Empty }, send.Rows.Select(r => r.ResultText));
                    Assert.Contains("2건 중 1건에서 멈춤", TextOf(send, "StateText"));
                });
            }
            finally
            {
                await Within(host.DisposeAsync().AsTask());
                _wpf.Run(() =>
                {
                    window.StopSession();
                    send.Close();
                    window.Close();
                });
            }

            lock (received) Assert.DoesNotContain(received, m => m.Stream == 5 && m.Root!.ToString()!.Contains("NO"));
        }
    }
}
