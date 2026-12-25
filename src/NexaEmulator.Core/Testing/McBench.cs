using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaLogic.Plc.Simulator;

namespace NexaEmulator.Testing
{
    /// <summary>부하 시험의 선택.</summary>
    public sealed class BenchOptions
    {
        public string Host { get; set; } = "127.0.0.1";

        public int Port { get; set; }

        public bool Ascii { get; set; }

        public McDevice Device { get; set; } = McDevice.D;

        public int Start { get; set; }

        /// <summary>요청 하나가 읽거나 쓰는 워드 수.</summary>
        public int Count { get; set; } = 1;

        /// <summary>읽기 대신 쓰기(값은 요청 차례 번호).</summary>
        public bool Write { get; set; }

        /// <summary>동시에 여는 연결 수. 연결마다 요청 하나씩 보내고 응답을 기다린다.</summary>
        public int Connections { get; set; } = 1;

        /// <summary>모든 연결을 합친 요청 수. null이면 <see cref="Duration"/>까지.</summary>
        public int? Requests { get; set; }

        /// <summary>이만큼 돌고 멈춘다. null이면 <see cref="Requests"/>까지.</summary>
        public TimeSpan? Duration { get; set; }

        /// <summary>연결마다 요청 사이에 쉬는 시간.</summary>
        public TimeSpan Interval { get; set; }

        public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>사용자가 직접 입력해 확인한 대상 주소(호스트:포트). 쓰기인데 대상이 이 PC(루프백)가 아니면 이것이 맞아야 보낸다.</summary>
        public string? ConfirmedTarget { get; set; }

        public string Describe() =>
            Host + ":" + Port.ToString(CultureInfo.InvariantCulture) + ", " + (Write ? "쓰기 " : "읽기 ") + DeviceAddress.Format(Device, Start) + "×" + Count.ToString(CultureInfo.InvariantCulture) +
            ", 연결 " + Connections.ToString(CultureInfo.InvariantCulture) +
            (Requests.HasValue ? ", 요청 " + Requests.Value.ToString(CultureInfo.InvariantCulture) + "개" : string.Empty) +
            (Duration.HasValue ? ", " + Duration.Value.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + "초" : string.Empty) +
            (Interval > TimeSpan.Zero ? ", 간격 " + Interval.TotalMilliseconds.ToString("0.###", CultureInfo.InvariantCulture) + "ms" : string.Empty) +
            ", " + (Ascii ? "ASCII" : "바이너리");
    }

    /// <summary>부하 시험 결과: 요청 수와 응답 시간 분포.</summary>
    public sealed class BenchReport
    {
        public BenchReport(int ok, int rejected, int failed, TimeSpan elapsed, IReadOnlyList<double> latenciesMs, bool cancelled, bool halted = false)
        {
            Halted = halted;
            Ok = ok;
            Rejected = rejected;
            Failed = failed;
            Elapsed = elapsed;
            Cancelled = cancelled;
            var sorted = latenciesMs.OrderBy(x => x).ToArray();
            Latencies = sorted;
        }

        public int Ok { get; }

        public int Rejected { get; }

        public int Failed { get; }

        public int Total => Ok + Rejected + Failed;

        public TimeSpan Elapsed { get; }

        public bool Cancelled { get; }

        /// <summary>쓰기가 끊기거나 응답이 없어 모든 연결을 멈췄다.</summary>
        public bool Halted { get; }

        /// <summary>응답을 받은 요청의 응답 시간(ms, 작은 것부터).</summary>
        public IReadOnlyList<double> Latencies { get; }

        public bool Passed => !Halted && Rejected == 0 && Failed == 0 && Total > 0;

        /// <summary>초당 응답을 받은 요청 수.</summary>
        public double Throughput => Elapsed.TotalSeconds > 0 ? (Ok + Rejected) / Elapsed.TotalSeconds : 0;

        /// <summary>응답 시간의 백분위(가장 가까운 순위). 응답이 없으면 0.</summary>
        public double Percentile(double percent)
        {
            if (Latencies.Count == 0) return 0;
            var rank = (int)Math.Ceiling(percent / 100 * Latencies.Count);
            return Latencies[Math.Min(Latencies.Count, Math.Max(1, rank)) - 1];
        }

        public string Summary =>
            "부하 시험 " + (Halted ? "멈춤" : Cancelled ? "중단" : "끝") + ": 요청 " + Total.ToString(CultureInfo.InvariantCulture) + "개, 정상 " + Ok.ToString(CultureInfo.InvariantCulture) +
            ", 거절 " + Rejected.ToString(CultureInfo.InvariantCulture) + ", 실패 " + Failed.ToString(CultureInfo.InvariantCulture) + ", " +
            Elapsed.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture) + "초, 초당 " + Throughput.ToString("0.0", CultureInfo.InvariantCulture) + "개";

        public string LatencyLine =>
            Latencies.Count == 0
                ? "응답 시간: 받은 응답이 없다."
                : "응답 시간(ms): 최소 " + Ms(Latencies[0]) + ", 평균 " + Ms(Latencies.Average()) + ", 중간 " + Ms(Percentile(50)) + ", 90% " + Ms(Percentile(90)) +
                  ", 99% " + Ms(Percentile(99)) + ", 최대 " + Ms(Latencies[Latencies.Count - 1]);

        private static string Ms(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// MC 3E 부하 시험: 연결 여러 개로 같은 주소를 읽거나 쓰며 응답 시간과 처리량을 잰다.
    /// 읽기는 끊기거나 시간이 넘으면 그 연결을 다시 연다. 쓰기는 대상이 실제 설비일 수 있어, 이 PC가 아니면 사용자가 확인한 주소에만 보내고,
    /// 한 연결이라도 끊기거나 응답이 없으면 모든 연결을 멈춘다.
    /// </summary>
    public static class McBench
    {
        public static async Task<BenchReport> RunAsync(BenchOptions options, Action<string> log, CancellationToken cancel)
        {
            if (options is null) throw new ArgumentNullException(nameof(options));
            if (options.Write) ClientTarget.EnsureWritable(options.Host, options.Port, options.ConfirmedTarget);
            log ??= _ => { };
            var limit = options.Requests ?? (options.Duration.HasValue ? int.MaxValue : 1000);
            var issued = 0;
            var ok = 0;
            var rejected = 0;
            var failed = 0;
            var latencies = new List<double>[options.Connections];
            using var stopAt = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            if (options.Duration.HasValue) stopAt.CancelAfter(options.Duration.Value);

            // 새 요청을 그만 보낼 때: 시간이 다 됐거나, 멈추라고 했거나, 쓰기가 실패했다.
            using var halt = CancellationTokenSource.CreateLinkedTokenSource(stopAt.Token);
            var halted = 0;

            // 보낸 쓰기는 시간이 다 돼도 응답을 보고 끝낸다. 버리면 응답 없는 쓰기를 세지 못해 정상으로 끝난 것처럼 보인다.
            var request = options.Write ? CancellationToken.None : stopAt.Token;
            var clock = Stopwatch.StartNew();

            async Task Worker(int index)
            {
                var mine = latencies[index] = new List<double>();
                McClient? client = null;
                var firstError = true;
                try
                {
                    while (!halt.IsCancellationRequested)
                    {
                        var ticket = Interlocked.Increment(ref issued);
                        if (ticket > limit) break;
                        try
                        {
                            client ??= await McClient.ConnectAsync(options.Host, options.Port, options.Ascii, options.Timeout, halt.Token).ConfigureAwait(false);
                            if (options.Write)
                            {
                                if (halt.IsCancellationRequested) break;
                                if (client.IsClosed) throw new IOException("상대가 연결을 닫았다.");
                            }

                            var result = options.Write
                                ? await client.WriteWordsAsync(options.Device, options.Start, Enumerable.Repeat((ushort)ticket, options.Count).ToArray(), request).ConfigureAwait(false)
                                : await client.ReadWordsAsync(options.Device, options.Start, options.Count, request).ConfigureAwait(false);
                            mine.Add(result.Elapsed.TotalMilliseconds);
                            if (result.Ok)
                            {
                                Interlocked.Increment(ref ok);
                            }
                            else
                            {
                                Interlocked.Increment(ref rejected);
                                if (firstError) log("연결 " + (index + 1).ToString(CultureInfo.InvariantCulture) + ": 거절 " + result.EndCode.ToString("X4", CultureInfo.InvariantCulture) + "(같은 연결의 다음 오류는 세기만 한다)");
                                firstError = false;
                            }
                        }
                        catch (OperationCanceledException) when (halt.IsCancellationRequested)
                        {
                            // 시간이 다 됐다(또는 멈췄다). 보내지 않은 쓰기와 응답을 기다리던 읽기는 세지 않는다.
                            break;
                        }
                        catch (Exception ex) when (ex is IOException || ex is TimeoutException || ex is System.Net.Sockets.SocketException || ex is ObjectDisposedException || ex is InvalidDataException)
                        {
                            Interlocked.Increment(ref failed);
                            if (options.Write)
                            {
                                Volatile.Write(ref halted, 1);
                                halt.Cancel();
                                log("연결 " + (index + 1).ToString(CultureInfo.InvariantCulture) + ": 실패 — " + ex.Message + " 쓰기를 모두 멈춘다.");
                                break;
                            }

                            if (firstError) log("연결 " + (index + 1).ToString(CultureInfo.InvariantCulture) + ": 실패 — " + ex.Message + "(같은 연결의 다음 오류는 세기만 한다)");
                            firstError = false;
                            client?.Dispose();
                            client = null;
                            await Pause(TimeSpan.FromMilliseconds(100), halt.Token).ConfigureAwait(false);
                            continue;
                        }

                        if (options.Interval > TimeSpan.Zero) await Pause(options.Interval, halt.Token).ConfigureAwait(false);
                    }
                }
                finally
                {
                    client?.Dispose();
                }
            }

            await Task.WhenAll(Enumerable.Range(0, options.Connections).Select(i => Task.Run(() => Worker(i)))).ConfigureAwait(false);
            clock.Stop();
            return new BenchReport(ok, rejected, failed, clock.Elapsed, latencies.Where(l => l != null).SelectMany(l => l).ToList(), cancel.IsCancellationRequested, halted != 0);
        }

        /// <summary>콘솔 모드의 <c>--bench</c>. 종료 코드를 돌려준다.</summary>
        public static async Task<int> RunConsoleAsync(HeadlessOptions options, TextWriter output, CancellationToken stop)
        {
            var target = options.Target!;
            var bench = new BenchOptions
            {
                Host = target.Host,
                Port = target.Port,
                Ascii = options.Ascii,
                Device = options.BenchDevice,
                Start = options.BenchStart,
                Count = options.BenchCount,
                Write = options.BenchWrite,
                Connections = options.BenchConnections,
                Requests = options.BenchRequests,
                Duration = options.Duration,
                Interval = options.BenchInterval,
                Timeout = options.ClientTimeout,
            };
            output.WriteLine("부하 시험: " + bench.Describe());
            if (bench.Write)
            {
                if (!await target.ConfirmWritesAsync("이 쓰기", options.ReadLine, output, stop).ConfigureAwait(false)) return HeadlessExitCode.Usage;
                bench.ConfirmedTarget = target.Address;
            }

            var report = await RunAsync(bench, line => output.WriteLine(line), stop).ConfigureAwait(false);
            output.WriteLine(report.Summary);
            output.WriteLine(report.LatencyLine);
            return report.Passed || report.Cancelled && report.Rejected == 0 && report.Failed == 0 ? HeadlessExitCode.Ok : HeadlessExitCode.ClientFailed;
        }

        private static async Task Pause(TimeSpan wait, CancellationToken cancel)
        {
            try
            {
                await Task.Delay(wait, cancel).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 멈춤은 바깥 고리가 본다.
            }
        }
    }
}
