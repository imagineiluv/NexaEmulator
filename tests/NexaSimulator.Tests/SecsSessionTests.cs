using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using NexaSimulator.Secs;
using NexaGEM.Abstractions;
using NexaGEM.Abstractions.Exceptions;
using Xunit;

namespace NexaSimulator.Tests
{
    public class SecsSessionTests
    {
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

        [Fact]
        public async Task Two_simulators_talk_and_reconnect()
        {
            var port = FreePort();
            var smd = SmdFile.Create();
            smd.Add("S2F42", 2, 42, false, "H<-E").SetBody("L")!.Add("B").Value = "4";
            var seen = new ConcurrentQueue<LogEntry>();

            var equipment = Equipment(port, smd, seen);
            var host = Host(port, sendS1F13: true);
            try
            {
                var up = Connected(host);
                host.Start();
                await Within(up);

                var reply = await Within(host.SendAsync(2, 41, true, Item.L(Item.A("START"), Item.L())));
                Assert.Equal(Item.L(Item.B(4)), reply!.Root);

                // SMD에 답이 없는 요청에는 답하지 않는다.
                await Assert.ThrowsAsync<SecsTimeoutException>(() => host.SendAsync(7, 19, true, null));

                var log = seen.Where(e => e.Stream == 2).ToArray();
                Assert.Equal(new[] { LogDirection.Received, LogDirection.Sent }, log.Select(e => e.Direction));
                Assert.Equal(log[0].SystemBytes, log[1].SystemBytes);
                Assert.Contains(seen, e => e.Stream == 1 && e.Function == 14 && e.Direction == LogDirection.Sent);

                var again = Connected(host);
                await Within(equipment.DisposeAsync().AsTask());
                equipment = Equipment(port, smd, seen);
                await Within(again);
                Assert.NotNull(await Within(host.SendAsync(1, 1, true, null)));
            }
            finally
            {
                await Within(host.DisposeAsync().AsTask());
                await Within(equipment.DisposeAsync().AsTask());
            }
        }

        [Fact]
        public async Task A_reply_sent_by_hand_answers_the_waiting_request()
        {
            var port = FreePort();
            var seen = new ConcurrentQueue<LogEntry>();
            var equipment = new SecsSession(new SecsSessionSettings { Port = port, DeviceId = 3 });
            equipment.Message += seen.Enqueue;
            var host = Host(port);
            try
            {
                Assert.Contains("연결", (await Assert.ThrowsAsync<InvalidOperationException>(() => equipment.SendAsync(2, 42, false, null))).Message);
                var both = Task.WhenAll(Connected(equipment), Connected(host));
                equipment.Start();
                host.Start();
                await Within(both);

                // 요청이 오기 전에는 답을 보낼 수 없고, 무엇을 기다리는지 알려 준다.
                Assert.Contains("S2F41", (await Assert.ThrowsAsync<InvalidOperationException>(() => equipment.SendAsync(2, 42, false, null))).Message);

                var asked = host.SendAsync(2, 41, true, Item.A("GO"));
                await TestSupport.EventuallyAsync(() => equipment.CanReply(2, 42), "요청이 도착해야 한다");
                await equipment.SendAsync(2, 42, false, Item.B(0));
                Assert.Equal(Item.B(0), (await Within(asked))!.Root);
                Assert.False(equipment.CanReply(2, 42));

                // SxF0(중단)은 같은 Stream의 어느 요청에나 답이 된다.
                var aborted = host.SendAsync(2, 41, true, null);
                await TestSupport.EventuallyAsync(() => equipment.CanReply(2, 0), "요청이 도착해야 한다");
                await equipment.SendAsync(2, 0, false, Item.A("본문은 버린다"));
                Assert.Equal(0, (await Within(aborted))!.Function);

                var replies = seen.Where(e => e.Direction == LogDirection.Sent).ToArray();
                var requests = seen.Where(e => e.Direction == LogDirection.Received).ToArray();
                Assert.Equal(new[] { "S2F42", "S2F0" }, replies.Select(e => e.SxFy));
                Assert.Equal(requests.Select(e => e.SystemBytes), replies.Select(e => e.SystemBytes));
                Assert.Null(replies[1].Body);
            }
            finally
            {
                await Within(host.DisposeAsync().AsTask());
                await Within(equipment.DisposeAsync().AsTask());
            }
        }

        [Fact]
        public void Auto_reply_modes_choose_which_requests_get_an_answer()
        {
            var smd = SmdFile.Create();
            smd.Add("S2F41", 2, 41, true, "H->E");
            smd.Add("S2F42", 2, 42, false, "H<-E").SetBody("B")!.Value = "0";
            smd.Add("S6F12_Host", 6, 12, false, "H->E").SetBody("B")!.Value = "0";
            var command = new SecsMessage(2, 41, true, 9u);

            Assert.Null(ReplyFinder.Find(smd, command, EquipmentRole.Equipment, AutoReplyMode.Off));
            Assert.Null(ReplyFinder.Find(smd, command, EquipmentRole.Equipment, AutoReplyMode.Marked));
            var reply = ReplyFinder.Find(smd, command, EquipmentRole.Equipment, AutoReplyMode.All)!;
            Assert.Equal((2, 42, 9u, Item.B(0)), ((int)reply.Stream, (int)reply.Function, reply.SystemBytes, reply.Root));

            smd.Messages[0].AutoReply = true;
            Assert.NotNull(ReplyFinder.Find(smd, command, EquipmentRole.Equipment, AutoReplyMode.Marked));

            // 이 역할이 보내는 방향의 답만 쓴다. 장비는 S6F12(H->E)를 보내지 않는다.
            var report = new SecsMessage(6, 11, true, 1u);
            Assert.Null(ReplyFinder.Find(smd, report, EquipmentRole.Equipment, AutoReplyMode.All));
            Assert.NotNull(ReplyFinder.Find(smd, report, EquipmentRole.Host, AutoReplyMode.All));

            // 정의가 없어도 S1F1과 S1F13에는 답한다(모두 답하기일 때만). 응답 메시지에는 답하지 않는다.
            Assert.NotNull(ReplyFinder.Find(smd, new SecsMessage(1, 1, true, 1u), EquipmentRole.Equipment, AutoReplyMode.All));
            Assert.Equal(Item.L(Item.B(0), Item.L()), ReplyFinder.Find(smd, new SecsMessage(1, 13, true, 1u), EquipmentRole.Host, AutoReplyMode.All)!.Root);
            Assert.Null(ReplyFinder.Find(smd, new SecsMessage(1, 1, true, 1u), EquipmentRole.Equipment, AutoReplyMode.Marked));
            Assert.Null(ReplyFinder.Find(smd, new SecsMessage(2, 42, false, 1u), EquipmentRole.Host, AutoReplyMode.All));
        }

        [Fact]
        public async Task Wrong_replies_are_sent_when_asked()
        {
            var port = FreePort();
            var smd = SmdFile.Create();
            smd.Add("S2F42", 2, 42, false, "H<-E").SetBody("B")!.Value = "0";
            var seen = new ConcurrentQueue<LogEntry>();
            var equipment = Equipment(port, smd, seen);
            var host = Host(port);
            try
            {
                var up = Connected(host);
                host.Start();
                await Within(up);

                // 틀린 SystemBytes: 답은 나가지만 상대는 자기 요청의 답으로 보지 않는다.
                equipment.ReplyFault = ReplyFault.WrongSystemBytes;
                await Assert.ThrowsAsync<SecsTimeoutException>(() => host.SendAsync(2, 41, true, Item.A("GO")));
                var asked = seen.Single(e => e.Stream == 2 && e.Function == 41);
                var wrong = seen.Single(e => e.Stream == 2 && e.Function == 42);
                Assert.Equal(asked.SystemBytes + 1, wrong.SystemBytes);

                // S9F7: 답 대신 요청의 머리 10바이트를 실어 보낸다.
                equipment.ReplyFault = ReplyFault.S9F7;
                await Assert.ThrowsAsync<SecsTimeoutException>(() => host.SendAsync(2, 41, true, Item.A("GO")));
                var again = seen.Last(e => e.Stream == 2 && e.Function == 41);
                var s9 = seen.Single(e => e.Stream == 9);
                Assert.Equal((7, false, LogDirection.Sent), (s9.Function, s9.Wait, s9.Direction));
                var sb = again.SystemBytes!.Value;
                Assert.Equal(Item.B(0, 3, 0x82, 41, 0, 0, (byte)(sb >> 24), (byte)(sb >> 16), (byte)(sb >> 8), (byte)sb), s9.Body!.Item);
                Assert.Equal(1, seen.Count(e => e.Stream == 2 && e.Function == 42));

                equipment.ReplyFault = ReplyFault.None;
                Assert.Equal(Item.B(0), (await Within(host.SendAsync(2, 41, true, Item.A("GO"))))!.Root);
            }
            finally
            {
                await Within(host.DisposeAsync().AsTask());
                await Within(equipment.DisposeAsync().AsTask());
            }
        }

        [Theory]
        [InlineData(ConnectionMode.Passive)]
        [InlineData(ConnectionMode.Active)]
        public async Task Without_select_the_peer_gives_up_and_a_later_connection_works(ConnectionMode mode)
        {
            var port = FreePort();
            var holderStates = new ConcurrentQueue<string>();
            var peerStates = new ConcurrentQueue<string>();
            var holder = new SecsSession(new SecsSessionSettings { Mode = mode, Port = port, DeviceId = 3, T5 = 1, T7 = 1 }) { HoldSelect = true };
            var peer = new SecsSession(new SecsSessionSettings
            {
                Role = EquipmentRole.Host, Mode = mode == ConnectionMode.Passive ? ConnectionMode.Active : ConnectionMode.Passive,
                Port = port, DeviceId = 3, T5 = 1, T6 = 1, T7 = 1,
            });
            holder.StateChanged += (_, text) => holderStates.Enqueue(text);
            peer.StateChanged += (_, text) => peerStates.Enqueue(text);
            try
            {
                var both = Task.WhenAll(Connected(holder), Connected(peer));
                holder.Start();
                peer.Start();

                // TCP는 붙지만 Select가 없어서 상대가 시간 초과를 본다(접속한 쪽은 T6, 기다린 쪽은 T7).
                await TestSupport.EventuallyAsync(() => holderStates.Any(s => s.Contains("Select 없이 붙어 있던 연결이 끊겼다")), "붙들고 있던 연결이 끝나지 않았다");
                await TestSupport.EventuallyAsync(() => peerStates.Any(s => s.Contains(mode == ConnectionMode.Passive ? "T6 시간이 지났다" : "T7 시간이 지났다")), "상대가 시간 초과를 보지 못했다");
                Assert.Contains(holderStates, s => s.StartsWith("TCP만 붙였다"));
                Assert.False(holder.IsConnected);
                Assert.False(peer.IsConnected);
                Assert.False(both.IsCompleted);

                // 끄면 다음 연결부터는 제대로 붙는다.
                holder.HoldSelect = false;
                await Within(both);
            }
            finally
            {
                await Within(holder.DisposeAsync().AsTask());
                await Within(peer.DisposeAsync().AsTask());
            }
        }

        [Fact]
        public async Task Says_when_the_port_is_taken()
        {
            var other = new TcpListener(IPAddress.Loopback, 0);
            other.Start();
            var session = new SecsSession(new SecsSessionSettings { Port = ((IPEndPoint)other.LocalEndpoint).Port });
            try
            {
                var told = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                session.StateChanged += (_, text) => told.TrySetResult(text);
                session.Start();
                Assert.Contains("다른 프로그램", await Within(told.Task));
            }
            finally
            {
                await Within(session.DisposeAsync().AsTask());
                other.Stop();
            }
        }

        [Theory]
        [InlineData(ConnectionMode.Passive)]
        [InlineData(ConnectionMode.Active)]
        public async Task Stops_promptly_while_waiting_to_connect(ConnectionMode mode)
        {
            // Active는 응답 없는 주소(TEST-NET-1)로 접속을 건다.
            var port = FreePort();
            var session = new SecsSession(new SecsSessionSettings
            {
                Mode = mode, Address = mode == ConnectionMode.Passive ? "127.0.0.1" : "192.0.2.1", Port = port,
            });
            var waiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            session.StateChanged += (_, text) => waiting.TrySetResult(true);
            session.Start();
            await Within(waiting.Task);
            await Task.Delay(300);

            var watch = Stopwatch.StartNew();
            await Within(session.DisposeAsync().AsTask());
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), "멈추는 데 " + watch.ElapsedMilliseconds + " ms가 걸렸다");

            if (mode != ConnectionMode.Passive) return;
            // 포트를 놓았는지: 같은 포트를 다시 열 수 있어야 한다.
            var again = new TcpListener(IPAddress.Loopback, port);
            again.Start();
            again.Stop();
        }

        [Theory]
        [InlineData(0, 5, "포트")]
        [InlineData(5000, 0, "T3")]
        public void Wrong_settings_are_refused_with_the_field_name(int port, int t3, string part)
        {
            var settings = new SecsSessionSettings { Port = port, T3 = t3 };
            Assert.Contains(part, settings.Problem());
            Assert.Contains(part, Assert.Throws<ArgumentException>(() => new SecsSession(settings)).Message);
            Assert.Null(new SecsSessionSettings().Problem());
        }

        private static SecsSession Host(int port, bool sendS1F13 = false) =>
            new SecsSession(new SecsSessionSettings
            {
                Role = EquipmentRole.Host, Mode = ConnectionMode.Active, Port = port, DeviceId = 3, T3 = 2, T5 = 1, SendS1F13 = sendS1F13,
            });

        private static SecsSession Equipment(int port, SmdFile smd, ConcurrentQueue<LogEntry> seen)
        {
            var session = new SecsSession(new SecsSessionSettings { Port = port, DeviceId = 3 })
            {
                ReplyPicker = request => Task.FromResult(ReplyFinder.Find(smd, request, EquipmentRole.Equipment)),
            };
            session.Message += seen.Enqueue;
            session.Start();
            return session;
        }

        private static Task Connected(SecsSession session)
        {
            var up = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            session.StateChanged += (connected, _) =>
            {
                if (connected) up.TrySetResult(true);
            };
            return up.Task;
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
