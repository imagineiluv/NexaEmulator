using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaLogic.Plc.Simulator;
using NexaOps.Common;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>중계가 넣는 통신 이상: 응답 지연, 오류 응답, 응답 안 함, 끊기. 그리고 중계가 접속 주소를 그대로 알리는지.</summary>
    public class CommFaultTests
    {
        private static async Task<PlcDevice> StartAsync()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
            var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, catalog);
            await device.StartAsync();
            return device;
        }

        [Fact]
        public async Task Delay_holds_only_the_chosen_responses()
        {
            await using var device = await StartAsync();
            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
            device.SetFaults(new CommFaults { Scope = FaultScope.Reads, DelayMs = 300 });

            var clock = Stopwatch.StartNew();
            await client.ReadWordsAsync(McTestClient.D, 2000, 1);
            Assert.True(clock.ElapsedMilliseconds >= 250, "읽기는 늦게 온다: " + clock.ElapsedMilliseconds + "ms");

            // 쓰기는 고르지 않았다. 지연을 끄면 읽기도 바로 온다.
            clock.Restart();
            await client.WriteWordsAsync(McTestClient.D, 2000, 7);
            Assert.True(clock.ElapsedMilliseconds < 250, "쓰기는 바로 온다: " + clock.ElapsedMilliseconds + "ms");
            device.SetFaults(new CommFaults());
            clock.Restart();
            Assert.Equal(new ushort[] { 7 }, await client.ReadWordsAsync(McTestClient.D, 2000, 1));
            Assert.True(clock.ElapsedMilliseconds < 250);
        }

        [Fact]
        public async Task Error_response_rejects_writes_to_the_chosen_tag_for_the_given_count()
        {
            await using var device = await StartAsync();
            var notices = new List<FaultInjectedEventArgs>();
            device.FaultInjected += (s, e) => { lock (notices) notices.Add(e); };
            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
            device.SetFaults(new CommFaults { Scope = FaultScope.Writes, Tag = "EQ01_LOT_START_REQ", Response = FaultResponse.ErrorEndCode, EndCode = 0xC05B, Count = 1 });

            // 요청 블록(D2000~) 쓰기: 이상 종료, 메모리에 들어가지 않는다. 오류 정보는 경로·명령·하위 명령이다.
            var data = McTestClient.DeviceSpec(McTestClient.D, 2005, 1).Concat(new byte[] { 9, 0 }).ToArray();
            var (endCode, info) = await client.ExchangeAsync(0x1401, 0x0000, data);
            Assert.Equal(0xC05B, endCode);
            Assert.Equal(new byte[] { 0x00, 0xFF, 0xFF, 0x03, 0x00, 0x01, 0x14, 0x00, 0x00 }, info);
            Assert.Equal(new ushort[] { 0 }, await client.ReadWordsAsync(McTestClient.D, 2005, 1));

            // 다른 블록(응답 D2100)은 고르지 않았다. 횟수 1을 썼으니 요청 블록도 다시 된다.
            await client.WriteWordsAsync(McTestClient.D, 2100, 1);
            await client.WriteWordsAsync(McTestClient.D, 2005, 9);
            Assert.Equal(new ushort[] { 9 }, await client.ReadWordsAsync(McTestClient.D, 2005, 1));

            lock (notices)
            {
                var notice = Assert.Single(notices);
                Assert.Equal("오류 C05B 응답: 1401 0000 D2005×1", notice.Message);
                Assert.Equal(client.LocalEndPoint, notice.RemoteEndPoint);
            }
        }

        [Fact]
        public async Task Tag_faults_also_catch_multi_block_and_random_requests_that_touch_the_tag()
        {
            await using var device = await StartAsync();
            var notices = new List<FaultInjectedEventArgs>();
            device.FaultInjected += (s, e) => { lock (notices) notices.Add(e); };
            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
            device.WriteItem("EQ01_LOT_START_REQ", "QTY", "25");
            device.SetFaults(new CommFaults { Scope = FaultScope.Reads, Tag = "EQ01_LOT_START_REQ", Response = FaultResponse.ErrorEndCode, EndCode = 0xC056 });

            byte[] Blocks(params byte[][] specs) => new[] { (byte)specs.Length, (byte)0 }.Concat(specs.SelectMany(s => s)).ToArray();

            // 다중 블록 읽기(0406): 응답 블록(D2100)만 읽으면 그대로, 요청 블록(D2011)이 끼면 오류 응답.
            var (endCode, body) = await client.ExchangeAsync(0x0406, 0x0000, Blocks(McTestClient.DeviceSpec(McTestClient.D, 2100, 2)));
            Assert.Equal(0, endCode);
            Assert.Equal(4, body.Length);
            (endCode, body) = await client.ExchangeAsync(0x0406, 0x0000, Blocks(McTestClient.DeviceSpec(McTestClient.D, 2100, 2), McTestClient.DeviceSpec(McTestClient.D, 2011, 1)));
            Assert.Equal(0xC056, endCode);
            Assert.Equal(new byte[] { 0x00, 0xFF, 0xFF, 0x03, 0x00, 0x06, 0x04, 0x00, 0x00 }, body);

            // 비트 블록: 신호 블록(B1A0~)을 워드로 읽는 블록도 겹치면 고른다.
            device.SetFaults(new CommFaults { Scope = FaultScope.Reads, Tag = "EQ01_SIGNAL", Response = FaultResponse.ErrorEndCode, EndCode = 0xC056 });
            var bitBlock = new byte[] { 0, 1 }.Concat(McTestClient.DeviceSpec(McTestClient.B, 0x190, 2)).ToArray();
            Assert.Equal(0xC056, (await client.ExchangeAsync(0x0406, 0x0000, bitBlock)).EndCode);

            // 랜덤 읽기(0403): 2워드 점(D2010~2011)이 요청 블록과 겹친다.
            device.SetFaults(new CommFaults { Scope = FaultScope.Reads, Tag = "EQ01_LOT_START_REQ", Response = FaultResponse.ErrorEndCode, EndCode = 0xC056 });
            var random = new byte[] { 1, 1 }.Concat(McTestClient.DeviceSpec(McTestClient.D, 2100, 0).Take(4)).Concat(McTestClient.DeviceSpec(McTestClient.D, 2010, 0).Take(4)).ToArray();
            Assert.Equal(0xC056, (await client.ExchangeAsync(0x0403, 0x0000, random)).EndCode);

            // 비트 단위 랜덤 쓰기(1402)와 다중 블록 쓰기(1406): 쓰기는 메모리에 들어가지 않는다.
            device.SetFaults(new CommFaults { Scope = FaultScope.Writes, Tag = "EQ01_SIGNAL", Response = FaultResponse.ErrorEndCode, EndCode = 0xC05B });
            var setBit = new byte[] { 1 }.Concat(McTestClient.DeviceSpec(McTestClient.B, 0x1A1, 0).Take(4)).Concat(new byte[] { 1 }).ToArray();
            Assert.Equal(0xC05B, (await client.ExchangeAsync(0x1402, 0x0001, setBit)).EndCode);
            Assert.Equal("0", device.ReadItem("EQ01_SIGNAL", "BUSY"));
            device.SetFaults(new CommFaults { Scope = FaultScope.Writes, Tag = "EQ01_LOT_START_REQ", Response = FaultResponse.ErrorEndCode, EndCode = 0xC05B });
            var multiWrite = Blocks(McTestClient.DeviceSpec(McTestClient.D, 2100, 1).Concat(new byte[] { 5, 0 }).ToArray(),
                                    McTestClient.DeviceSpec(McTestClient.D, 2011, 1).Concat(new byte[] { 9, 0 }).ToArray());
            Assert.Equal(0xC05B, (await client.ExchangeAsync(0x1406, 0x0000, multiWrite)).EndCode);
            Assert.Equal("25", device.ReadItem("EQ01_LOT_START_REQ", "QTY"));
            Assert.Equal("0", device.ReadItem("EQ01_LOT_START_REPLY", "REPLY"));

            lock (notices)
            {
                Assert.Equal(new[]
                {
                    "오류 C056 응답: 0406 0000 D2100×2 외 1곳",
                    "오류 C056 응답: 0406 0000 B190×32점",
                    "오류 C056 응답: 0403 0000 D2100×1 외 1곳",
                    "오류 C05B 응답: 1402 0001 B1A1×1점",
                    "오류 C05B 응답: 1406 0000 D2100×1 외 1곳",
                }, notices.Select(n => n.Message));
            }
        }

        [Fact]
        public async Task No_response_drops_the_request_and_later_requests_still_answer()
        {
            await using var device = await StartAsync();
            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
            device.SetFaults(new CommFaults { Response = FaultResponse.NoResponse, Count = 1 });

            await client.WriteRequestAsync(0x0401, 0x0000, McTestClient.DeviceSpec(McTestClient.D, 2000, 1));
            var pending = client.ReadResponseAsync();
            Assert.NotSame(pending, await Task.WhenAny(pending, Task.Delay(400)));

            // 클라이언트가 시간 초과 뒤 다시 보내면 그 응답이 온다(버린 요청의 응답은 오지 않는다).
            await client.WriteRequestAsync(0x0401, 0x0000, McTestClient.DeviceSpec(McTestClient.D, 2000, 1));
            var (endCode, body) = await pending;
            Assert.Equal(0, endCode);
            Assert.Equal(2, body.Length);
            Assert.Equal(new ushort[] { 0 }, await client.ReadWordsAsync(McTestClient.D, 2000, 1));
        }

        [Fact]
        public async Task Connections_are_reported_with_the_client_address_and_can_be_cut()
        {
            await using var device = await StartAsync();
            var connected = new List<ClientConnectionEventArgs>();
            var disconnected = new List<ClientConnectionEventArgs>();
            var notices = new List<string>();
            device.ClientConnected += (s, e) => { lock (connected) connected.Add(e); };
            device.ClientDisconnected += (s, e) => { lock (disconnected) disconnected.Add(e); };
            device.FaultInjected += (s, e) => { lock (notices) notices.Add(e.Message); };

            using (var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port))
            {
                await client.ReadWordsAsync(McTestClient.D, 2000, 1);
                lock (connected) Assert.Equal(client.LocalEndPoint, Assert.Single(connected).RemoteEndPoint);
                Assert.Equal(1, device.ConnectedClientCount);

                device.DisconnectClients();
                await Assert.ThrowsAnyAsync<Exception>(() => client.ReadWordsAsync(McTestClient.D, 2000, 1));
                await TestSupport.EventuallyAsync(() => { lock (disconnected) return disconnected.Count == 1; }, "끊김 알림");
                lock (disconnected) Assert.Equal(connected[0].ConnectionId, disconnected[0].ConnectionId);
                Assert.Equal(0, device.ConnectedClientCount);
            }

            // 주기 끊기: 다시 붙은 연결도 끊긴다. 끄면 더 끊지 않는다.
            // 다시 붙은 연결은 장치가 받은 것만 보고 읽지 않는다. 끊기 타이머는 고장을 건 때부터 1초마다 돌아서, CI 기계가 잠깐 멈추면
            // 읽기 전에 끊길 수 있다(읽기는 위에서 봤다). 기다리는 시간도 넉넉히 둔다(맞으면 바로 넘어간다).
            device.SetFaults(new CommFaults { DisconnectEverySeconds = 1 });
            using (var again = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port))
            {
                await TestSupport.EventuallyAsync(() => { lock (connected) return connected.Count == 2; }, "다시 붙은 연결을 받는다", 10000);
                await TestSupport.EventuallyAsync(() => { lock (disconnected) return disconnected.Count == 2; }, "1초마다 끊긴다", 10000);
            }

            device.SetFaults(new CommFaults());
            using (var last = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port))
            {
                await Task.Delay(1300);
                await last.ReadWordsAsync(McTestClient.D, 2000, 1);
                lock (disconnected) Assert.Equal(2, disconnected.Count);
            }

            lock (notices)
            {
                Assert.Contains("화면에서 연결을 끊었다.", notices);
                Assert.Contains("1초마다 끊기: 연결을 끊었다.", notices);
            }
        }

        [Fact]
        public async Task Ascii_frames_pass_through_and_get_ascii_error_responses()
        {
            await using var device = await StartAsync();
            device.WriteItem("EQ01_LOT_START_REQ", "REQ", "1");
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, device.LocalEndPoint!.Port);
            var stream = tcp.GetStream();

            async Task<string> ExchangeAsync(string request)
            {
                var bytes = Encoding.ASCII.GetBytes(request);
                await stream.WriteAsync(bytes, 0, bytes.Length);
                var header = await ReadAsync(18);
                var length = Convert.ToInt32(header.Substring(14, 4), 16);
                return header + await ReadAsync(length);
            }

            async Task<string> ReadAsync(int count)
            {
                var buffer = new byte[count];
                var done = 0;
                while (done < count)
                {
                    var read = await stream.ReadAsync(buffer, done, count - done);
                    if (read == 0) throw new EndOfStreamException();
                    done += read;
                }

                return Encoding.ASCII.GetString(buffer);
            }

            // D2000 1점 읽기(감시 타이머 0010, 명령 0401, 하위 명령 0000, D* 002000, 0001점)
            const string read = "500000FF03FF00" + "0018" + "0010" + "0401" + "0000" + "D*" + "002000" + "0001";
            Assert.Equal("D00000FF03FF00" + "0008" + "0000" + "0001", await ExchangeAsync(read));

            device.SetFaults(new CommFaults { Scope = FaultScope.Reads, Tag = "EQ01_LOT_START_REQ", Response = FaultResponse.ErrorEndCode, EndCode = 0xC056 });
            Assert.Equal("D00000FF03FF00" + "0016" + "C056" + "00FF03FF00" + "0401" + "0000", await ExchangeAsync(read));

            // ASCII 다중 블록 읽기(0406): 워드 블록 2개 중 하나(D2011)가 요청 블록과 겹친다.
            const string blocks = "500000FF03FF00" + "0028" + "0010" + "0406" + "0000" + "02" + "00" + "D*" + "002100" + "0002" + "D*" + "002011" + "0001";
            Assert.Equal("D00000FF03FF00" + "0016" + "C056" + "00FF03FF00" + "0406" + "0000", await ExchangeAsync(blocks));
            device.SetFaults(new CommFaults());
            Assert.StartsWith("D00000FF03FF00" + "0010" + "0000", await ExchangeAsync(blocks));
        }

        [Fact]
        public async Task Relay_closes_the_client_when_the_simulator_does_not_answer_in_time()
        {
            // 받기만 하고 답하지 않는 시뮬레이터 자리.
            var mute = new TcpListener(IPAddress.Loopback, 0);
            mute.Start();
            var held = new List<TcpClient>();
            var accepting = Task.Run(async () =>
            {
                while (true) held.Add(await mute.AcceptTcpClientAsync());
            });
            var warnings = new List<string>();
            EventHandler<AppLogEventArgs> onLog = (s, e) =>
            {
                if (e.Source.StartsWith("중계 연결 #", StringComparison.Ordinal)) lock (warnings) warnings.Add(e.Message);
            };
            AppLog.Logged += onLog;
            var relay = new McRelay(IPAddress.Loopback, 0, () => (IPEndPoint)mute.LocalEndpoint) { UpstreamTimeout = TimeSpan.FromMilliseconds(300) };
            try
            {
                relay.Start();
                using var client = await McTestClient.ConnectAsync(relay.LocalEndPoint.Port);
                var clock = Stopwatch.StartNew();
                await client.WriteRequestAsync(0x0401, 0x0000, McTestClient.DeviceSpec(McTestClient.D, 2000, 1));
                var reading = client.ReadResponseAsync();
                Assert.Same(reading, await Task.WhenAny(reading, Task.Delay(5000)));
                await Assert.ThrowsAnyAsync<Exception>(() => reading);
                Assert.True(clock.ElapsedMilliseconds >= 250, "제한 시간 전에 닫았다: " + clock.ElapsedMilliseconds + "ms");
                lock (warnings)
                {
                    var warning = Assert.Single(warnings);
                    Assert.StartsWith("300ms 안에 시뮬레이터 응답이 오지 않았다: 0401 0000 D2000×1. 클라이언트 연결(", warning);
                }
            }
            finally
            {
                AppLog.Logged -= onLog;
                await relay.DisposeAsync();
                mute.Stop();
                foreach (var tcp in held.ToArray()) tcp.Dispose();
                _ = accepting.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
            }
        }

        [Fact]
        public async Task Settings_are_checked_and_described()
        {
            await using var device = await StartAsync();
            Assert.Throws<KeyNotFoundException>(() => device.SetFaults(new CommFaults { Tag = "NO_SUCH_TAG", DelayMs = 10 }));
            Assert.Throws<ArgumentException>(() => device.SetFaults(new CommFaults { DelayMs = -1 }));
            Assert.Throws<ArgumentException>(() => device.SetFaults(new CommFaults { DisconnectEverySeconds = CommFaults.MaxDisconnectSeconds + 1 }));
            Assert.False(device.Faults.IsActive);

            var faults = new CommFaults { Scope = FaultScope.Writes, Tag = " EQ01_LOT_START_REPLY ", DelayMs = 200, Response = FaultResponse.ErrorEndCode, EndCode = 0xC059, Count = 2, DisconnectEverySeconds = 30 };
            device.SetFaults(faults);
            faults.DelayMs = 999; // 적용한 것은 복사본이다
            var applied = device.Faults;
            Assert.Equal(200, applied.DelayMs);
            Assert.Equal("EQ01_LOT_START_REPLY", applied.Tag);
            Assert.Equal("쓰기(EQ01_LOT_START_REPLY): 200ms 지연, 오류 C059 응답 (앞 2번) · 30초마다 끊기", applied.Describe());
            Assert.Equal("없음", new CommFaults().Describe());

            Assert.True(CommFaults.TryParseEndCode("0xc05b", out var code));
            Assert.Equal(0xC05B, code);
            Assert.False(CommFaults.TryParseEndCode("0", out _));
            Assert.False(CommFaults.TryParseEndCode("XYZ", out _));
        }

        /// <summary>확률: 요청마다 0~99를 뽑아 확률보다 작을 때만 넣는다. 횟수는 넣은 것만 센다.</summary>
        [Fact]
        public async Task Probability_picks_requests_by_the_roll_and_count_only_counts_injected_ones()
        {
            await using var device = await StartAsync();
            var rolls = new Queue<int>(new[] { 10, 90, 49, 50, 0, 0 });
            device.Relay.Roll = () => rolls.Dequeue();
            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
            device.SetFaults(new CommFaults { Response = FaultResponse.ErrorEndCode, Probability = 50, Count = 3 });

            var codes = new List<int>();
            for (var i = 0; i < 6; i++)
                codes.Add((await client.ExchangeAsync(0x0401, 0x0000, McTestClient.DeviceSpec(McTestClient.D, 2000, 1))).EndCode);
            // 10 넣음, 90 안 넣음, 49 넣음, 50 안 넣음, 0 넣음(세 번째), 0은 횟수를 다 써서 안 넣음
            Assert.Equal(new[] { 0xC059, 0, 0xC059, 0, 0xC059, 0 }, codes);
            Assert.Equal("모든 요청: 오류 C059 응답 (50% 확률, 앞 3번)", device.Faults.Describe());
        }

        [Fact]
        public async Task Commands_pick_only_the_listed_mc_commands()
        {
            await using var device = await StartAsync();
            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
            device.SetFaults(new CommFaults { Response = FaultResponse.ErrorEndCode, EndCode = 0xC05B, Commands = "1401, 0x1406" });

            Assert.Equal(new ushort[] { 0 }, await client.ReadWordsAsync(McTestClient.D, 2000, 1));
            var (endCode, _) = await client.ExchangeAsync(0x1401, 0x0000, McTestClient.DeviceSpec(McTestClient.D, 2000, 1).Concat(new byte[] { 5, 0 }).ToArray());
            Assert.Equal(0xC05B, endCode);
            Assert.Equal("모든 요청(명령 1401·1406): 오류 C05B 응답", device.Faults.Describe());

            Assert.Contains("명령 '14O1'", Assert.Throws<ArgumentException>(() => device.SetFaults(new CommFaults { DelayMs = 1, Commands = "14O1" })).Message);
            Assert.Equal(new ushort[] { 0x0401, 0x1406 }, CommFaults.ParseCommands("0401;1406 0401"));
        }

        /// <summary>시간 창: 적용하고 1초 뒤부터 1초 동안만 넣는다.</summary>
        [Fact]
        public async Task Time_window_starts_late_and_stops_by_itself()
        {
            await using var device = await StartAsync();
            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
            device.SetFaults(new CommFaults { Response = FaultResponse.ErrorEndCode, StartAfterSeconds = 1, DurationSeconds = 1 });
            Assert.Equal("모든 요청: 오류 C059 응답 · 1초 뒤부터 1초 동안", device.Faults.Describe());

            async Task<int> ReadCode() => (await client.ExchangeAsync(0x0401, 0x0000, McTestClient.DeviceSpec(McTestClient.D, 2000, 1))).EndCode;
            Assert.Equal(0, await ReadCode());
            await Task.Delay(1400);
            Assert.Equal(0xC059, await ReadCode());
            await Task.Delay(1200);
            Assert.Equal(0, await ReadCode());

            var window = new CommFaults { StartAfterSeconds = 2, DurationSeconds = 3 };
            Assert.False(window.InWindow(TimeSpan.FromSeconds(1.9)));
            Assert.True(window.InWindow(TimeSpan.FromSeconds(2)));
            Assert.True(window.InWindow(TimeSpan.FromSeconds(4.9)));
            Assert.False(window.InWindow(TimeSpan.FromSeconds(5)));
            Assert.True(new CommFaults { StartAfterSeconds = 2 }.InWindow(TimeSpan.FromDays(1)));
        }

        /// <summary>깨진 응답: 읽기는 데이터를 뒤집고, 데이터가 없는 쓰기 응답은 서브헤더를 깨뜨린다(쓰기는 들어간다).</summary>
        [Fact]
        public async Task Corrupt_flips_the_data_or_the_subheader()
        {
            await using var device = await StartAsync();
            var notices = new List<string>();
            device.FaultInjected += (s, e) => { lock (notices) notices.Add(e.Message); };
            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
            await client.WriteWordsAsync(McTestClient.D, 2000, 0x1234);
            device.SetFaults(new CommFaults { Response = FaultResponse.Corrupt });

            var (endCode, body) = await client.ExchangeAsync(0x0401, 0x0000, McTestClient.DeviceSpec(McTestClient.D, 2000, 1));
            Assert.Equal(0, endCode);
            Assert.Equal(new byte[] { 0xCB, 0xED }, body); // 0x1234의 비트 반전 0xEDCB

            await client.WriteRequestAsync(0x1401, 0x0000, McTestClient.DeviceSpec(McTestClient.D, 2001, 1).Concat(new byte[] { 7, 0 }).ToArray());
            var raw = await client.ReadRawAsync(11);
            Assert.Equal(new byte[] { 0x2F, 0xFF }, raw.Take(2).ToArray());
            Assert.Equal(new byte[] { 0x00, 0x00 }, raw.Skip(9).ToArray()); // 종료 코드는 그대로 0
            Assert.Equal(7, device.Memory.ReadWords(McDevice.D, 2001, 1)[0]);
            lock (notices) Assert.Equal(new[] { "깨진 응답: 0401 0000 D2000×1", "깨진 응답: 1401 0000 D2001×1" }, notices);

            var ascii = Encoding.ASCII.GetBytes("D00000FF03FF00" + "0008" + "0000" + "12AB");
            Assert.Equal("D00000FF03FF00" + "0008" + "0000" + "ED54", Encoding.ASCII.GetString(McRequest.Corrupt(ascii, true)));
            var asciiWrite = Encoding.ASCII.GetBytes("D00000FF03FF00" + "0004" + "0000");
            Assert.StartsWith("2FFF00FF", Encoding.ASCII.GetString(McRequest.Corrupt(asciiWrite, true)));
        }

        [Fact]
        public async Task Partial_sends_half_the_response_and_closes()
        {
            await using var device = await StartAsync();
            var notices = new List<string>();
            device.FaultInjected += (s, e) => { lock (notices) notices.Add(e.Message); };
            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
            device.SetFaults(new CommFaults { Scope = FaultScope.Reads, Response = FaultResponse.Partial, Count = 1 });

            await client.WriteRequestAsync(0x0401, 0x0000, McTestClient.DeviceSpec(McTestClient.D, 2000, 2));
            var got = await client.ReadToEndAsync(); // 머리 9 + 종료 코드 2 + 데이터 4 = 15바이트의 앞 7바이트
            Assert.Equal(7, got.Length);
            Assert.Equal(new byte[] { 0xD0, 0x00 }, got.Take(2).ToArray());
            lock (notices) Assert.Equal("응답 7/15바이트만 보내고 끊었다: 0401 0000 D2000×2", Assert.Single(notices));

            // 횟수 1을 썼다. 다시 붙으면 정상이다.
            using var again = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
            Assert.Equal(2, (await again.ReadWordsAsync(McTestClient.D, 2000, 2)).Length);
        }

        /// <summary>4E 프레임: 시리얼 번호를 떼어 3E로 시뮬레이터에 넘기고, 응답(정상·오류·깨진 것)에 같은 시리얼 번호를 붙여 4E로 돌려준다.</summary>
        [Fact]
        public async Task Four_e_frames_get_four_e_responses_with_the_same_serial_number()
        {
            await using var device = await StartAsync();
            device.WriteItem("EQ01_LOT_START_REQ", "REQ", "1");
            var notices = new List<string>();
            device.FaultInjected += (s, e) => { lock (notices) notices.Add(e.Message); };
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, device.LocalEndPoint!.Port);
            var stream = tcp.GetStream();

            async Task<byte[]> ReadAsync(int count)
            {
                var buffer = new byte[count];
                var done = 0;
                while (done < count)
                {
                    var read = await stream.ReadAsync(buffer, done, count - done);
                    if (read == 0) throw new EndOfStreamException();
                    done += read;
                }

                return buffer;
            }

            async Task<byte[]> BinaryAsync(params byte[] request)
            {
                await stream.WriteAsync(request, 0, request.Length);
                var header = await ReadAsync(13); // D4 00, 시리얼(2), 고정(2), 경로(5), 길이(2)
                return header.Concat(await ReadAsync(header[11] | (header[12] << 8))).ToArray();
            }

            async Task<string> AsciiAsync(string request)
            {
                var bytes = Encoding.ASCII.GetBytes(request);
                await stream.WriteAsync(bytes, 0, bytes.Length);
                var header = Encoding.ASCII.GetString(await ReadAsync(26)); // "D400", 시리얼(4), 고정(4), 경로(10), 길이(4)
                return header + Encoding.ASCII.GetString(await ReadAsync(Convert.ToInt32(header.Substring(22, 4), 16)));
            }

            // 바이너리 D2000 1점 읽기(시리얼 0x1234): 54 00 | 34 12 | 00 00 | 경로 | 길이 12 | 감시 타이머 | 0401 0000 | D2000 | 1점
            var read = new byte[] { 0x54, 0x00, 0x34, 0x12, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0x03, 0x00, 0x0C, 0x00, 0x10, 0x00, 0x01, 0x04, 0x00, 0x00, 0xD0, 0x07, 0x00, 0xA8, 0x01, 0x00 };
            Assert.Equal(new byte[] { 0xD4, 0x00, 0x34, 0x12, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0x03, 0x00, 0x04, 0x00, 0x00, 0x00, 0x01, 0x00 }, await BinaryAsync(read));

            // 쓰기(시리얼 0x1235, D2001 = 7)는 메모리에 들어간다.
            var write = new byte[] { 0x54, 0x00, 0x35, 0x12, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0x03, 0x00, 0x0E, 0x00, 0x10, 0x00, 0x01, 0x14, 0x00, 0x00, 0xD1, 0x07, 0x00, 0xA8, 0x01, 0x00, 0x07, 0x00 };
            Assert.Equal(new byte[] { 0xD4, 0x00, 0x35, 0x12, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0x03, 0x00, 0x02, 0x00, 0x00, 0x00 }, await BinaryAsync(write));
            Assert.Equal(7, device.Memory.ReadWords(McDevice.D, 2001, 1)[0]);

            // 이상 종료 응답도 4E다(오류 정보는 3E와 같다).
            device.SetFaults(new CommFaults { Scope = FaultScope.Reads, Response = FaultResponse.ErrorEndCode, EndCode = 0xC05B });
            Assert.Equal(new byte[] { 0xD4, 0x00, 0x34, 0x12, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0x03, 0x00, 0x0B, 0x00, 0x5B, 0xC0, 0x00, 0xFF, 0xFF, 0x03, 0x00, 0x01, 0x04, 0x00, 0x00 },
                await BinaryAsync(read));

            // 깨진 응답은 4E의 데이터를 뒤집는다(시리얼 번호는 그대로). 데이터가 없는 쓰기 응답은 서브헤더를 뒤집는다(D4 00 → 2B FF).
            device.SetFaults(new CommFaults { Response = FaultResponse.Corrupt });
            Assert.Equal(new byte[] { 0xD4, 0x00, 0x34, 0x12, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0x03, 0x00, 0x04, 0x00, 0x00, 0x00, 0xFE, 0xFF }, await BinaryAsync(read));
            await stream.WriteAsync(write, 0, write.Length);
            Assert.Equal(new byte[] { 0x2B, 0xFF, 0x35, 0x12 }, (await ReadAsync(15)).Take(4).ToArray());

            // ASCII 4E(시리얼 "00A1"): 정상 응답과 오류 응답.
            device.SetFaults(new CommFaults());
            const string asciiRead = "5400" + "00A1" + "0000" + "00FF03FF00" + "0018" + "0010" + "0401" + "0000" + "D*" + "002000" + "0001";
            Assert.Equal("D400" + "00A1" + "0000" + "00FF03FF00" + "0008" + "0000" + "0001", await AsciiAsync(asciiRead));
            device.SetFaults(new CommFaults { Scope = FaultScope.Reads, Response = FaultResponse.ErrorEndCode, EndCode = 0xC056 });
            Assert.Equal("D400" + "00A1" + "0000" + "00FF03FF00" + "0016" + "C056" + "00FF03FF00" + "0401" + "0000", await AsciiAsync(asciiRead));

            // 3E와 섞어 보내도 된다(같은 연결).
            device.SetFaults(new CommFaults());
            const string asciiRead3E = "500000FF03FF00" + "0018" + "0010" + "0401" + "0000" + "D*" + "002000" + "0001";
            var bytes3E = Encoding.ASCII.GetBytes(asciiRead3E);
            await stream.WriteAsync(bytes3E, 0, bytes3E.Length);
            Assert.Equal("D00000FF03FF00" + "0008" + "0000" + "0001", Encoding.ASCII.GetString(await ReadAsync(26)));

            lock (notices)
            {
                Assert.Equal("오류 C05B 응답: 4E 0401 0000 D2000×1", notices[0]);
                Assert.Equal("깨진 응답: 4E 0401 0000 D2000×1", notices[1]);
                Assert.Equal("오류 C056 응답: 4E ASCII 0401 0000 D2000×1", notices.Last());
            }
        }

        [Fact]
        public void New_fault_settings_are_validated()
        {
            Assert.Contains("확률은 1~100%", Assert.Throws<ArgumentException>(() => new CommFaults { Probability = 0 }.Validate()).Message);
            Assert.Contains("시작은 0~", Assert.Throws<ArgumentException>(() => new CommFaults { StartAfterSeconds = -1 }.Validate()).Message);
            Assert.Contains("동안은 0~", Assert.Throws<ArgumentException>(() => new CommFaults { DurationSeconds = CommFaults.MaxWindowSeconds + 1 }.Validate()).Message);
            Assert.Contains("없는 값", Assert.Throws<ArgumentException>(() => new CommFaults { Response = (FaultResponse)9 }.Validate()).Message);
            Assert.Equal("쓰기: 깨진 응답 · 5초마다 끊기 · 10초 뒤부터 끌 때까지",
                new CommFaults { Scope = FaultScope.Writes, Response = FaultResponse.Corrupt, DisconnectEverySeconds = 5, StartAfterSeconds = 10 }.Describe());
            Assert.Equal("모든 요청: 응답 절반 뒤 끊기 · 30초 동안", new CommFaults { Response = FaultResponse.Partial, DurationSeconds = 30 }.Describe());
        }
    }
}
