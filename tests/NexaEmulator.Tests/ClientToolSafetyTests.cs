using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using NexaEmulator.Testing;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>
    /// 재생(--replay)과 쓰기 부하 시험(--bench --write)이 실제 설비를 잘못 움직이지 않는지: 대상 확인, 끊기거나 응답이 없으면 멈춤,
    /// 밀린 쓰기를 몰아 보내지 않음. 상대는 이 PC에서만 듣는 가짜 PLC다.
    /// </summary>
    public class ClientToolSafetyTests
    {
        /// <summary>문서 예제용으로 예약된 주소(RFC 5737). 아무 장비도 쓰지 않는다.</summary>
        private const string Elsewhere = "192.0.2.1:5000";

        // ── 대상 ────────────────────────────────────────────────

        [Fact]
        public async Task Replay_does_not_send_to_another_address_by_default()
        {
            using var log = new ReplayLog(0, 100);
            var (code, text) = await RunAsync("--replay", log.Path, "--target", Elsewhere, "--timeout", "0.3");
            Assert.Equal(HeadlessExitCode.Usage, code);
            Assert.Contains("이 PC가 아닌 대상이다: " + Elsewhere, text);
            Assert.DoesNotContain("실패", text); // 붙어 보지도 않는다
        }

        [Fact]
        public async Task Write_bench_does_not_send_to_another_address_by_default()
        {
            var (code, text) = await RunAsync("--bench", Elsewhere, "--write", "--requests", "3", "--timeout", "0.3");
            Assert.Equal(HeadlessExitCode.Usage, code);
            Assert.Contains("이 PC가 아닌 대상이다: " + Elsewhere, text);
            Assert.DoesNotContain("실패", text);
        }

        [Theory]
        [InlineData("192.0.2.1:5000", true)]
        [InlineData("  192.0.2.1:5000 ", true)]
        [InlineData("192.0.2.1", false)]
        [InlineData("192.0.2.10:5000", false)]
        [InlineData("y", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public async Task Another_address_is_used_only_after_typing_it(string? typed, bool sends)
        {
            using var log = new ReplayLog(0, 100);
            foreach (var args in new[]
                     {
                         new[] { "--replay", log.Path, "--target", Elsewhere, "--timeout", "0.2" },
                         new[] { "--bench", Elsewhere, "--write", "--requests", "1", "--timeout", "0.2" },
                     })
            {
                var asked = 0;
                var (code, text) = await RunAsync(() =>
                {
                    asked++;
                    return typed;
                }, args);
                Assert.Equal(1, asked);

                // 확인했으면 붙어 본다(아무도 없는 주소라 실패한다). 아니면 붙지도 않는다.
                Assert.Equal(sends ? HeadlessExitCode.ClientFailed : HeadlessExitCode.Usage, code);
                Assert.Equal(sends, text.Contains("실패"));
                Assert.Equal(!sends, text.Contains("달라 보내지 않았다"));
            }
        }

        [Fact]
        public async Task This_pc_is_not_asked_about()
        {
            using var plc = new FakePlc(_ => Answer.Ok);
            using var log = new ReplayLog(0, 10);
            var (code, text) = await RunAsync(() => throw new InvalidOperationException("묻지 않아야 한다"), "--replay", log.Path, "--target", plc.Target);
            Assert.True(code == HeadlessExitCode.Ok, text);
            Assert.Equal(2, plc.Writes.Count);
        }

        [Theory]
        [InlineData("127.0.0.1", true)]
        [InlineData("127.8.9.1", true)]
        [InlineData("::1", true)]
        [InlineData("[::1]", true)]
        [InlineData("localhost", true)]
        [InlineData("0.0.0.0", false)]
        [InlineData("192.168.0.10", false)]
        [InlineData("10.0.0.127", false)]
        [InlineData("127.0.0.1.example.com", false)]
        [InlineData("plc01", false)]
        public void Only_loopback_is_this_pc(string host, bool expected) => Assert.Equal(expected, new ClientTarget(host, 5000).IsThisPc);

        [Fact]
        public async Task The_library_refuses_too_when_the_caller_forgot_to_ask()
        {
            var write = new CommLogWrite { Address = "D0", Words = new ushort[] { 1 } };
            var replay = await Assert.ThrowsAsync<InvalidOperationException>(() => CommLogReplayer.RunAsync(new[] { write }, new ReplayOptions { Host = "192.0.2.1", Port = 5000, ConfirmedTarget = "192.0.2.2:5000" }, _ => { }, CancellationToken.None));
            Assert.Contains("이 PC가 아닌 대상이다: " + Elsewhere, replay.Message);
            await Assert.ThrowsAsync<InvalidOperationException>(() => McBench.RunAsync(new BenchOptions { Host = "192.0.2.1", Port = 5000, Write = true, Requests = 1 }, _ => { }, CancellationToken.None));
        }

        // ── 끊김과 무응답 ───────────────────────────────────────

        [Fact]
        public async Task Replay_stops_where_the_connection_broke()
        {
            using var plc = new FakePlc(number => number == 2 ? Answer.Close : Answer.Ok);
            using var log = new ReplayLog(0, 100, 200, 300, 400, 500);
            var (code, text) = await RunAsync("--replay", log.Path, "--target", plc.Target, "--timeout", "2");
            await Task.Delay(300);
            Assert.Equal(new[] { 2000, 2001 }, plc.Writes.Select(w => w.Start));
            Assert.Equal(1, plc.Connections);
            Assert.Equal(HeadlessExitCode.ClientFailed, code);
            Assert.Contains("정상 1, 거절 0, 실패 1, 보내지 않음 4", text);
        }

        [Fact]
        public async Task Replay_stops_when_the_plc_does_not_answer()
        {
            using var plc = new FakePlc(number => number == 3 ? Answer.Mute : Answer.Ok);
            using var log = new ReplayLog(0, 50, 100, 150, 200);
            var (code, text) = await RunAsync("--replay", log.Path, "--target", plc.Target, "--timeout", "0.4");
            await Task.Delay(300);
            Assert.Equal(new[] { 2000, 2001, 2002 }, plc.Writes.Select(w => w.Start));
            Assert.Equal(1, plc.Connections);
            Assert.Equal(HeadlessExitCode.ClientFailed, code);
            Assert.Contains("정상 2, 거절 0, 실패 1, 보내지 않음 2", text);
        }

        [Fact]
        public async Task A_write_given_up_on_is_dropped_not_delivered_later()
        {
            // 그냥 닫으면(FIN) 아직 못 나간 쓰기를 Windows가 나중에 보낼 수 있다. 바로 끊어야(RST) 버린다.
            using var plc = new FakePlc(_ => Answer.Mute);
            using var log = new ReplayLog(0);
            var (code, _) = await RunAsync("--replay", log.Path, "--target", plc.Target, "--timeout", "0.3");
            Assert.Equal(HeadlessExitCode.ClientFailed, code);
            Assert.True(await Task.WhenAny(plc.MutedEnd.Task, Task.Delay(5000)) == plc.MutedEnd.Task, "연결이 닫히지 않았다");
            Assert.True(await plc.MutedEnd.Task, "보낼 것을 남긴 채 닫았다");
        }

        [Fact]
        public async Task Stopping_by_hand_waits_for_the_answer_of_the_write_in_flight()
        {
            using var plc = new FakePlc(number => number == 1 ? Answer.After(600) : Answer.Ok);
            using var log = new ReplayLog(0, 100, 200);
            using var stop = new CancellationTokenSource();
            var output = new StringWriter();
            var run = HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { "--replay", log.Path, "--target", plc.Target }), output, stop.Token);
            await TestSupport.EventuallyAsync(() => plc.Writes.Count == 1, "첫 쓰기가 오지 않았다");
            stop.Cancel();
            await run;
            Assert.Single(plc.Writes);
            Assert.Contains("재생 중단: 쓰기 3개 중 정상 1, 거절 0, 실패 0, 보내지 않음 2", output.ToString());
        }

        [Fact]
        public async Task Writes_behind_schedule_are_not_sent_in_a_burst()
        {
            // 첫 답이 1초 늦는다. 기록의 간격(0.2초)대로면 뒤의 넷은 이미 보낼 때가 지났다.
            using var plc = new FakePlc(number => number == 1 ? Answer.After(1000) : Answer.Ok);
            using var log = new ReplayLog(0, 200, 400, 600, 800);
            var (code, text) = await RunAsync("--replay", log.Path, "--target", plc.Target, "--timeout", "5");
            Assert.True(code == HeadlessExitCode.Ok, text);
            var writes = plc.Writes;
            Assert.Equal(5, writes.Count);
            var gaps = writes.Skip(1).Zip(writes, (next, before) => (next.At - before.At).TotalMilliseconds).ToList();
            Assert.True(gaps[0] >= 1180, "답을 받은 뒤의 간격: " + string.Join(", ", gaps));
            Assert.All(gaps.Skip(1), gap => Assert.True(gap >= 180, "간격(ms): " + string.Join(", ", gaps)));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(4)]
        public async Task Write_bench_stops_where_a_connection_broke(int connections)
        {
            using var plc = new FakePlc(number => number == 10 ? Answer.Close : Answer.Ok);
            var (code, text) = await RunAsync("--bench", plc.Target, "--write", "--connections", connections.ToString(), "--requests", "400", "--interval", "20", "--timeout", "2");
            await Task.Delay(300);
            Assert.Equal(HeadlessExitCode.ClientFailed, code);
            Assert.True(plc.Connections <= connections, "다시 붙었다: 연결 " + plc.Connections);
            Assert.InRange(plc.Writes.Count, 10, 10 + connections * 2); // 이미 나간 것만 더 있을 수 있다
            Assert.Contains("부하 시험 멈춤", text);
        }

        [Fact]
        public async Task Write_bench_without_an_answer_is_not_a_normal_end()
        {
            // 정한 시간이 응답 제한보다 먼저 끝나도, 응답을 못 받은 쓰기가 있으면 정상이 아니다.
            using var plc = new FakePlc(number => number == 3 ? Answer.Mute : Answer.Ok);
            var (code, text) = await RunAsync("--bench", plc.Target, "--write", "--seconds", "0.5", "--timeout", "1.5");
            Assert.True(code == HeadlessExitCode.ClientFailed, text);
            Assert.Equal(3, plc.Writes.Count);
            Assert.Contains("정상 2, 거절 0, 실패 1", text);
        }

        // ── 도구 ────────────────────────────────────────────────

        private static Task<(int Code, string Text)> RunAsync(params string[] args) => RunAsync(null, args);

        private static async Task<(int Code, string Text)> RunAsync(Func<string?>? readLine, params string[] args)
        {
            var output = new StringWriter();
            var options = HeadlessOptions.Parse(args);
            options.ReadLine = readLine;
            var run = HeadlessRunner.RunAsync(options, output, CancellationToken.None);
            Assert.True(await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(30))) == run, "30초 안에 끝나지 않았다:\n" + output);
            return (await run, output.ToString());
        }

        /// <summary>정한 때(ms)에 D2000, D2001, …을 쓴 통신 기록 파일.</summary>
        private sealed class ReplayLog : IDisposable
        {
            public ReplayLog(params int[] times)
            {
                Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nexa-replay-" + Guid.NewGuid().ToString("N") + ".log");
                var first = new DateTime(2026, 12, 19, 10, 0, 0);
                File.WriteAllLines(Path, times.Select((ms, i) =>
                    first.AddMilliseconds(ms).ToString("yyyy-MM-dd HH:mm:ss.fff") + "\tEQ01_PLC\t쓰기\tD" + (2000 + i) + "\t×1\t-\t0001"), new UTF8Encoding(true));
            }

            public string Path { get; }

            public void Dispose() => File.Delete(Path);
        }

        /// <summary>가짜 PLC가 쓰기 하나에 답하는 법.</summary>
        private sealed class Answer
        {
            public static readonly Answer Ok = new Answer();
            public static readonly Answer Close = new Answer();
            public static readonly Answer Mute = new Answer();

            public int DelayMs { get; private set; }

            public static Answer After(int ms) => new Answer { DelayMs = ms };
        }

        /// <summary>MC 3E 바이너리 쓰기를 받아 적고, 정한 대로 답하거나 끊거나 답하지 않는다. 127.0.0.1에서만 듣는다.</summary>
        private sealed class FakePlc : IDisposable
        {
            private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly Func<int, Answer> _answer;
            private readonly List<(TimeSpan At, int Start)> _writes = new List<(TimeSpan, int)>();
            private readonly List<TcpClient> _clients = new List<TcpClient>();
            private readonly Stopwatch _clock = Stopwatch.StartNew();

            /// <param name="answer">몇 번째 쓰기인지(1부터)를 받아 답하는 법을 준다.</param>
            public FakePlc(Func<int, Answer> answer)
            {
                _answer = answer;
                _listener.Start();
                _ = AcceptAsync();
            }

            public string Target => "127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port;

            public int Connections
            {
                get
                {
                    lock (_writes) return _clients.Count;
                }
            }

            public IReadOnlyList<(TimeSpan At, int Start)> Writes
            {
                get
                {
                    lock (_writes) return _writes.ToList();
                }
            }

            /// <summary>답하지 않고 둔 연결을 상대가 어떻게 닫았는지: 바로 끊었으면(RST) true, 보낼 것을 다 보내고 닫았으면(FIN) false.</summary>
            public TaskCompletionSource<bool> MutedEnd { get; } = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            public void Dispose()
            {
                _listener.Stop();
                lock (_writes) _clients.ForEach(c => c.Dispose());
            }

            private async Task AcceptAsync()
            {
                try
                {
                    while (true)
                    {
                        var client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                        client.NoDelay = true;
                        lock (_writes) _clients.Add(client);
                        _ = ServeAsync(client);
                    }
                }
                catch (Exception ex) when (ex is ObjectDisposedException || ex is SocketException || ex is InvalidOperationException)
                {
                }
            }

            private async Task ServeAsync(TcpClient client)
            {
                try
                {
                    var stream = client.GetStream();
                    while (await ReadAsync(stream, 9).ConfigureAwait(false) is { } header && await ReadAsync(stream, header[7] | (header[8] << 8)).ConfigureAwait(false) is { } body)
                    {
                        int number;
                        lock (_writes)
                        {
                            _writes.Add((_clock.Elapsed, body[6] | (body[7] << 8) | (body[8] << 16)));
                            number = _writes.Count;
                        }

                        var answer = _answer(number);
                        if (ReferenceEquals(answer, Answer.Close))
                        {
                            client.Dispose();
                            return;
                        }

                        if (ReferenceEquals(answer, Answer.Mute))
                        {
                            try
                            {
                                MutedEnd.TrySetResult(await ReadAsync(stream, 1).ConfigureAwait(false) != null);
                            }
                            catch (IOException)
                            {
                                MutedEnd.TrySetResult(true);
                            }

                            return;
                        }

                        if (answer.DelayMs > 0) await Task.Delay(answer.DelayMs).ConfigureAwait(false);
                        await stream.WriteAsync(new byte[] { 0xD0, 0, 0, 0xFF, 0xFF, 3, 0, 2, 0, 0, 0 }, 0, 11).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is InvalidOperationException)
                {
                }
            }

            /// <summary>정한 만큼 읽는다. 상대가 닫았으면 null.</summary>
            private static async Task<byte[]?> ReadAsync(NetworkStream stream, int count)
            {
                var buffer = new byte[count];
                for (var offset = 0; offset < count;)
                {
                    var read = await stream.ReadAsync(buffer, offset, count - offset).ConfigureAwait(false);
                    if (read == 0) return null;
                    offset += read;
                }

                return buffer;
            }
        }
    }
}
