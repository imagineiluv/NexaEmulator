using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NexaGEM.Abstractions;
using NexaGEM.Abstractions.Exceptions;
using NexaOps.Common;
using NexaSimulator.Runtime;
using NexaSimulator.Secs;

namespace NexaSimulator.Testing
{
    /// <summary>
    /// 기대 파일의 secs 단계를 띄운 연결에 차례로 한다: 붙을 때까지 기다리고, 보내고 답을 보고, 받을 때까지 기다린다.
    /// 한 단계가 실패하면 남은 단계는 하지 않는다. 마지막 단계가 끝나면 바로 끝난다.
    /// </summary>
    public sealed class ExpectationRunner : IDisposable
    {
        internal static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);

        /// <summary>secs 단계 결과의 이름.</summary>
        public const string SecsResultName = "SECS 단계";

        private readonly ExpectationFile _file;
        private readonly SimulatorHost _host;
        private readonly object _gate = new object();
        private readonly CancellationTokenSource _stopping = new CancellationTokenSource();
        private readonly List<string> _secsFailures = new List<string>();
        private readonly List<string> _secsLog = new List<string>();
        private Task? _secsTask;
        private int _secsDone;
        private DateTimeOffset? _secsEndedAt;
        private DateTimeOffset _startedAt;

        public ExpectationRunner(ExpectationFile file, SimulatorHost host)
        {
            _file = file ?? throw new ArgumentNullException(nameof(file));
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        /// <summary>한 일을 한 줄씩 알린다(콘솔 출력용). 앞은 연결 이름(없으면 null).</summary>
        public event Action<string?, string>? Message;

        /// <summary>단계가 띄운 연결과 그 SMD에 맞는지 본다. 문제를 글로 돌려준다(없으면 빈 목록).</summary>
        public IReadOnlyList<string> Check()
        {
            var problems = new List<string>();
            var number = 0;
            foreach (var step in _file.Secs)
            {
                number++;
                if (!UsesLink(step)) continue;
                var where = number + "번째 secs 단계(" + step.DisplayName + ")";
                var link = FindLink(step.Link, where, problems);
                if (link is null) continue;
                foreach (var name in new[] { step.Send, SecsStep.TrySxFy(step.Reply, out _, out _) ? null : step.Reply, SecsStep.TrySxFy(step.Receive, out _, out _) ? null : step.Receive })
                {
                    if (!string.IsNullOrWhiteSpace(name) && link.Find(name!) is null)
                        problems.Add(where + ": 연결 " + link.Name + "의 SMD에 메시지 '" + name!.Trim() + "'가 없다.");
                }
            }

            return problems;
        }

        /// <summary>
        /// 단계를 모두 하거나, <paramref name="limit"/>(없으면 파일의 timeout)이 지나거나, 취소될 때까지 한다.
        /// </summary>
        public async Task<ExpectationReport> RunAsync(TimeSpan? limit, CancellationToken stop)
        {
            if (_secsTask != null) throw new InvalidOperationException("이미 돌렸다. 다시 돌리려면 새로 만든다.");
            _startedAt = DateTimeOffset.Now;
            var task = _secsTask = Task.Run(() => RunSecsAsync(_stopping.Token));
            var timeout = limit is TimeSpan given && given < _file.TimeoutValue ? given : _file.TimeoutValue;
            string ending;
            var stopped = false;
            using (var wake = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                await Task.WhenAny(task, Task.Delay(timeout, wake.Token)).ConfigureAwait(false);
                wake.Cancel();
                if (task.IsCompleted)
                {
                    ending = "모두 정해졌다";
                }
                else if (stop.IsCancellationRequested)
                {
                    ending = "중간에 멈췄다";
                    stopped = true;
                }
                else
                {
                    ending = "제한 시간 " + DurationText.Format(timeout) + "이 지났다";
                }
            }

            var endedAt = DateTimeOffset.Now;
            _stopping.Cancel();
            await task.ConfigureAwait(false); // 취소를 받아 실패로 남기고 끝난다
            lock (_gate)
            {
                return new ExpectationReport(_file.DisplayName, _startedAt, endedAt, ending, new[] { SecsResult(endedAt) }, stopped) { Product = SimulatorProduct.Name };
            }
        }

        public void Dispose() => _stopping.Cancel();

        private static bool UsesLink(SecsStep step) => step.IsWait || step.IsSend || step.IsReceive;

        /// <summary>secs 단계를 차례로 한다. 실패하면 이유를 남기고 멈춘다. 예외를 던지지 않는다.</summary>
        private async Task RunSecsAsync(CancellationToken stop)
        {
            var number = 0;
            var where = string.Empty;
            // 연결마다, 앞의 receive가 맞춘 메시지의 번호. 그 뒤에 받은 것 가운데서 다음 receive를 찾는다.
            var cursors = new Dictionary<SecsLink, long>();
            try
            {
                foreach (var step in _file.Secs)
                {
                    number++;
                    where = number + "번째 단계(" + step.DisplayName + ")";
                    if (step.DelayValue > TimeSpan.Zero) await Task.Delay(step.DelayValue, stop).ConfigureAwait(false);
                    var link = UsesLink(step) ? FindLink(step.Link, where, new List<string>())! : null;
                    var started = DateTimeOffset.Now;
                    var deadline = started + step.WithinValue;
                    if (step.IsWait)
                    {
                        while (!link!.IsConnected)
                        {
                            var left = deadline - DateTimeOffset.Now;
                            if (left <= TimeSpan.Zero)
                            {
                                SecsFail(where + ": " + DurationText.Format(step.WithinValue) + " 안에 붙지 않았다. 상태: " + link.StateText);
                                return;
                            }

                            await Task.Delay(left < PollInterval ? left : PollInterval, stop).ConfigureAwait(false);
                        }

                        var took = Seconds(DateTimeOffset.Now - started);
                        SecsLog("붙었다, " + took + " 뒤");
                        Message?.Invoke(link.Name, "붙었다(" + took + ")");
                    }
                    else if (step.IsSend)
                    {
                        var definition = link!.Find(step.Send!)!;
                        var title = definition.SxFyW + " " + definition.Name;
                        SecsMessage? reply;
                        try
                        {
                            reply = await link.SendAsync(definition).ConfigureAwait(false);
                        }
                        catch (InvalidOperationException ex)
                        {
                            SecsFail(where + ": " + ex.Message + (link.IsConnected ? string.Empty : " 앞에 wait: connected 단계를 둔다."));
                            return;
                        }
                        catch (SecsTimeoutException ex)
                        {
                            SecsFail(where + ": " + title + "의 답을 받지 못했다. " + SecsSession.Explain(ex));
                            return;
                        }
                        catch (Exception ex) when (ex is SecsException || ex is System.IO.IOException || ex is System.Net.Sockets.SocketException
                                                   || ex is SmdException || ex is FormatException || ex is OverflowException)
                        {
                            SecsFail(where + ": " + title + "를 보내지 못했다. " + SecsSession.Explain(ex));
                            return;
                        }

                        var replyText = reply is null ? string.Empty : "S" + reply.Stream + "F" + reply.Function;
                        if (!string.IsNullOrWhiteSpace(step.Reply))
                        {
                            if (reply is null)
                            {
                                SecsFail(where + ": " + definition.Name + "은 답을 기다리는 요청(W)이 아니어서 reply를 볼 수 없다.");
                                return;
                            }

                            var (same, sameSxFy, differences) = Matches(link, step.Reply!, reply.Stream, reply.Function, reply.Root, step.Values);
                            if (!same)
                            {
                                SecsFail(where + ": 답 " + replyText + "이 reply(" + step.Reply!.Trim() + ")와 다르다" + (sameSxFy ? ": " + differences : "."));
                                return;
                            }
                        }

                        SecsLog("보냄: " + title + (reply is null ? string.Empty : " → 답 " + replyText));
                        Message?.Invoke(link.Name, "보냄: " + title + (reply is null ? string.Empty : " → 답 " + replyText));
                    }
                    else if (step.IsReceive)
                    {
                        cursors.TryGetValue(link!, out var cursor);
                        SecsLinkMessage? found = null;
                        string? near = null; // SxFy는 맞지만 정의와 달랐던 것
                        while (found is null)
                        {
                            foreach (var message in link!.After(cursor, SecsLink.MaxRecent))
                            {
                                if (message.Number <= cursor || message.Entry.Direction != LogDirection.Received) continue;
                                var (same, sameSxFy, differences) = Matches(link, step.Receive!, message.Entry.Stream, message.Entry.Function, message.Entry.Body?.Item, step.Values);
                                if (same)
                                {
                                    found = message;
                                    break;
                                }

                                if (sameSxFy) near = differences;
                            }

                            if (found != null) break;
                            var left = deadline - DateTimeOffset.Now;
                            if (left <= TimeSpan.Zero)
                            {
                                SecsFail(where + ": " + DurationText.Format(step.WithinValue) + " 안에 받지 못했다." +
                                         (near is null ? string.Empty : " 받은 것은 정의와 다르다: " + near));
                                return;
                            }

                            await Task.Delay(left < PollInterval ? left : PollInterval, stop).ConfigureAwait(false);
                        }

                        cursors[link!] = found.Number;
                        var text = found.Entry.SxFy + (found.Name.Length > 0 ? " " + found.Name : string.Empty);
                        SecsLog("받음: " + text + " (" + found.Entry.Time + ")");
                        Message?.Invoke(link!.Name, "받음: " + text);
                    }
                    else
                    {
                        SecsLog("쉬었다: " + DurationText.Format(step.DelayValue));
                    }

                    lock (_gate) _secsDone++;
                }
            }
            catch (OperationCanceledException)
            {
                SecsFail(where + "을 하는 중에 끝났다(제한 시간이 지났거나 멈췄다).");
            }
            catch (Exception ex)
            {
                // 기대 시험 전체를 멈추지 않고 이 결과의 실패로 남긴다(연결을 닫는 중 등).
                SecsFail(where + ": " + ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                lock (_gate) _secsEndedAt = DateTimeOffset.Now;
            }
        }

        /// <summary>
        /// 메시지가 적어 둔 것(SxFy 또는 SMD의 이름)과 맞는지. 이름이면 그 정의와 형식이(시키면 값도) 맞아야 한다.
        /// </summary>
        private static (bool Same, bool SameSxFy, string Differences) Matches(SecsLink link, string expected, byte stream, byte function, Item? body, bool values)
        {
            if (SecsStep.TrySxFy(expected, out var s, out var f)) return (s == stream && f == function, s == stream && f == function, string.Empty);
            var definition = link.Find(expected);
            if (definition is null || definition.Stream != stream || definition.Function != function) return (false, false, string.Empty);
            var differences = SmdCheck.Compare(body, definition.Body, values);
            return (differences.Count == 0, true, string.Join(" / ", differences));
        }

        private void SecsLog(string message)
        {
            lock (_gate) _secsLog.Add(Clock(DateTimeOffset.Now) + " " + message);
        }

        private void SecsFail(string message)
        {
            lock (_gate)
            {
                _secsFailures.Add(message);
                _secsLog.Add(Clock(DateTimeOffset.Now) + " 실패: " + message);
            }

            Message?.Invoke(null, "단계 실패: " + message);
        }

        /// <summary>secs 단계 결과 하나. 일어난 수는 단계 수, 해낸 수는 끝낸 단계 수다. 잠금 안에서 부른다.</summary>
        private ExpectationResult SecsResult(DateTimeOffset endedAt)
        {
            var links = _file.Secs.Where(UsesLink)
                .Select(s => FindLink(s.Link, string.Empty, new List<string>())?.Name)
                .Where(n => n != null)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var failures = _secsFailures.ToList();
            if (failures.Count == 0 && _secsDone < _file.Secs.Count) failures.Add((_secsDone + 1) + "번째 단계를 하지 못하고 끝났다.");
            return new ExpectationResult(SecsResultName, string.Join(", ", links), ExpectationKind.Secs, failures.Count == 0, _file.Secs.Count, _secsDone,
                (_secsEndedAt ?? endedAt) - _startedAt, failures, _secsLog.ToList());
        }

        private SecsLink? FindLink(string? name, string where, List<string> problems)
        {
            var running = _host.Secs.Where(s => s.Link != null).ToList();
            if (running.Count == 0)
            {
                problems.Add(where + ": 띄운 SECS 연결이 없다. 설정 파일에 secs:를 적는다.");
                return null;
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                if (running.Count == 1) return running[0].Link;
                problems.Add(where + ": 띄운 SECS 연결이 " + running.Count + "개라 link를 적어야 한다.");
                return null;
            }

            var found = running.FirstOrDefault(s => string.Equals(s.Name, name!.Trim(), StringComparison.OrdinalIgnoreCase));
            if (found is null) problems.Add(where + ": 띄운 SECS 연결 중에 '" + name!.Trim() + "'가 없다. 있는 연결: " + string.Join(", ", running.Select(s => s.Name)));
            return found?.Link;
        }

        private static string Clock(DateTimeOffset at) => at.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);

        private static string Seconds(TimeSpan value) => value.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture) + "초";
    }
}
