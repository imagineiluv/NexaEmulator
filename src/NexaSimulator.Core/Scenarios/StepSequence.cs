using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NexaGEM.Abstractions;
using NexaGEM.Abstractions.Exceptions;
using NexaOps.Common;
using NexaSimulator.Secs;

namespace NexaSimulator.Scenarios
{
    public enum StepState
    {
        Running,
        Done,
        Failed,
    }

    /// <summary>단계 하나가 시작했거나 끝났다.</summary>
    public sealed class StepProgress
    {
        internal StepProgress(SecsStep step, string number, long round, StepState state, string text, string shortText, string? link, TimeSpan elapsed)
        {
            Step = step;
            Number = number;
            Round = round;
            State = state;
            Text = text;
            ShortText = shortText;
            Link = link;
            Elapsed = elapsed;
        }

        public SecsStep Step { get; }

        /// <summary>단계 번호. 되풀이 안의 단계는 "3-2".</summary>
        public string Number { get; }

        /// <summary>맨 바깥 단계인지(되풀이 안이 아닌지).</summary>
        public bool IsOutermost => Number.IndexOf('-') < 0;

        /// <summary>몇 번째 되풀이인지. 되풀이 안이 아니면 0. 되풀이 단계 자신은 지금 도는 번호.</summary>
        public long Round { get; }

        public StepState State { get; }

        /// <summary>한 일이나 실패한 까닭. 시작할 때는 비어 있다.</summary>
        public string Text { get; }

        /// <summary>화면의 결과 칸에 보일 짧은 글. 시작할 때는 비어 있다.</summary>
        public string ShortText { get; }

        /// <summary>쓴 연결의 이름. 연결을 쓰지 않는 단계면 null.</summary>
        public string? Link { get; }

        /// <summary>이 단계를 시작한 뒤 지난 시간.</summary>
        public TimeSpan Elapsed { get; }

        /// <summary>몇 번째 단계인지. 예: "3-2번째 단계(send S6F11_LotStarted)".</summary>
        public string Where => Number + "번째 단계(" + Step.DisplayName + ")";
    }

    /// <summary>
    /// 단계 목록을 차례로 한다. 한 단계가 실패하면 거기서 끝난다. 기대 시험과 시나리오가 같이 쓴다.
    /// </summary>
    /// <remarks>
    /// 부른 곳의 실행 맥락에서 이어 돈다(ConfigureAwait(false)를 쓰지 않는다). 화면에서 부르면 SMD를 화면 스레드에서만 만진다.
    /// </remarks>
    public sealed class StepSequence
    {
        internal static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);

        /// <summary>답할 것을 기억하는 받은 메시지의 수.</summary>
        private const int MaxClaims = 100;

        private readonly object _gate = new object();
        private readonly IReadOnlyList<SecsStep> _steps;
        private readonly Func<SecsStep, IStepLink> _link;
        private readonly Action<StepProgress> _tell;

        // 연결마다, 앞의 receive가 맞춘 메시지의 번호. 그 뒤에 받은 것 가운데서 다음 receive를 찾는다.
        private readonly Dictionary<IStepLink, long> _cursors = new Dictionary<IStepLink, long>();

        // 도는 자리. 뒤로 갈수록 안쪽 되풀이다.
        private readonly List<Frame> _frames = new List<Frame>();

        // receive가 맞춘 메시지와 그 단계. 답을 고를 때(AnswerFor) 단계가 이미 지나갔어도 찾을 수 있게 둔다.
        private readonly List<Claim> _claims = new List<Claim>();

        // 이름으로 받은 메시지의 본문. 보낼 값의 {received:메시지/항목}이 여기서 온다.
        private ReceivedBodies _received = ReceivedBodies.None;
        private bool _entered;

        /// <param name="steps">검사를 마친 단계.</param>
        /// <param name="link">단계가 쓸 연결.</param>
        /// <param name="tell">단계가 시작하거나 끝날 때 부른다.</param>
        public StepSequence(IReadOnlyList<SecsStep> steps, Func<SecsStep, IStepLink> link, Action<StepProgress> tell)
        {
            _steps = steps ?? throw new ArgumentNullException(nameof(steps));
            _link = link ?? throw new ArgumentNullException(nameof(link));
            _tell = tell ?? throw new ArgumentNullException(nameof(tell));
        }

        /// <summary>지금 하는 단계. 멈췄을 때 어디서 멈췄는지 적는 데 쓴다.</summary>
        public StepProgress? Current { get; private set; }

        /// <summary>이 연결에서 <paramref name="number"/>번 뒤에 받은 것부터 본다. 정하지 않으면 기억하는 것을 모두 본다.</summary>
        public void StartAfter(IStepLink link, long number)
        {
            lock (_gate) _cursors[link] = number;
        }

        /// <summary>모든 단계를 끝내면 참, 하나가 실패하면 거짓. 멈추면 <see cref="OperationCanceledException"/>.</summary>
        public async Task<bool> RunAsync(CancellationToken stop)
        {
            try
            {
                return await RunListAsync(_steps, 0, string.Empty, stop);
            }
            finally
            {
                IsOver = true;
            }
        }

        /// <summary>다 돌았는지(실패하거나 멈춘 것도).</summary>
        internal bool IsOver { get; private set; }

        /// <summary>
        /// 받은 요청에 답할 단계가 있으면 그 답(receive의 answer). 없으면 null이고, 평소처럼 자동 응답이 답한다.
        /// 아직 그 단계에 이르지 않았어도 다음에 이 메시지를 맞출 receive의 답을 쓴다.
        /// </summary>
        public SecsMessage? AnswerFor(IStepLink link, SecsMessage request)
        {
            SecsStep? step = null;
            long round = 0;
            ReceivedBodies received;
            lock (_gate)
            {
                var number = link.Received.NumberOf(request);
                var claim = _claims.LastOrDefault(c => ReferenceEquals(c.Link, link) && c.Number == number);
                if (claim != null)
                {
                    (step, round, received) = (claim.Step, claim.Round, claim.Received);
                }
                else
                {
                    received = _received;
                    _cursors.TryGetValue(link, out var cursor);
                    foreach (var (next, at) in Upcoming())
                    {
                        if (!next.IsReceive || !ReferenceEquals(_link(next), link)) continue;
                        if (Matches(link.Smd, next.Receive!, request.Stream, request.Function, request.Root, next.Values).Same)
                        {
                            (step, round) = (next, at);
                            received = received.With(link.Smd, next.Receive!, request.Root);
                            break;
                        }

                        // 이 요청보다 먼저 왔지만 아직 그 단계에 이르지 않은 메시지의 값도 답에 쓸 수 있다.
                        var earlier = link.Received.After(cursor).FirstOrDefault(m => m.Number < number && Matches(link.Smd, next.Receive!, m.Entry.Stream, m.Entry.Function, m.Entry.Body?.Item, next.Values).Same);
                        if (earlier is null) continue;
                        cursor = earlier.Number;
                        received = received.With(link.Smd, next.Receive!, earlier.Entry.Body?.Item);
                    }
                }
            }

            return step is null ? null : Answer(link, step, round, received, request);
        }

        /// <summary>돌기 전에, 이 메시지는 첫 단계(receive)가 맞춘 것으로 적어 둔다. 메시지를 받아 시작하는 시나리오가 쓴다.</summary>
        internal void ClaimFirst(IStepLink link, ReceivedMessage message)
        {
            lock (_gate) _claims.Add(new Claim(link, message.Number, _steps[0], 0, _received.With(link.Smd, _steps[0].Receive!, message.Entry.Body?.Item)));
        }

        /// <summary>메시지가 적어 둔 것(SxFy 또는 SMD의 이름)과 맞는지. 이름이면 그 정의와 형식이(시키면 값도) 맞아야 한다.</summary>
        internal static (bool Same, bool SameSxFy, string Differences) Matches(SmdFile smd, string expected, byte stream, byte function, Item? body, bool values)
        {
            if (SecsStep.TrySxFy(expected, out var s, out var f)) return (s == stream && f == function, s == stream && f == function, string.Empty);
            var definition = StepChecker.Find(smd, expected);
            if (definition is null || definition.Stream != stream || definition.Function != function) return (false, false, string.Empty);
            var differences = SmdCheck.Compare(body, definition.Body, values);
            return (differences.Count == 0, true, string.Join(" / ", differences));
        }

        private static SecsMessage? Answer(IStepLink link, SecsStep step, long round, ReceivedBodies received, SecsMessage request)
        {
            if (string.IsNullOrWhiteSpace(step.Answer)) return null;
            var definition = StepChecker.Find(link.Smd, step.Answer!);
            if (definition is null) return null;
            return definition.Function == 0 ? request.CreateAbort() : request.CreateReply(StepValues.Apply(definition, step.Set, round, received, true).Body?.ToItem(sending: true));
        }

        private async Task<bool> RunListAsync(IReadOnlyList<SecsStep> steps, long rounds, string prefix, CancellationToken stop)
        {
            var frame = new Frame(steps, rounds);
            lock (_gate)
            {
                _frames.Add(frame);
                _entered = true;
            }

            try
            {
                for (var i = 0; i < steps.Count; i++)
                {
                    lock (_gate) frame.Move(i);
                    var started = DateTimeOffset.Now;
                    var step = steps[i];
                    var number = prefix + (i + 1).ToString(CultureInfo.InvariantCulture);
                    var link = step.UsesLink ? _link(step) : null;
                    void Tell(StepState state, string text, string shortText, long? round = null)
                    {
                        var progress = new StepProgress(step, number, round ?? rounds, state, text, shortText, link?.Name, DateTimeOffset.Now - started);
                        Current = progress;
                        _tell(progress);
                    }

                    Tell(StepState.Running, string.Empty, string.Empty);
                    var delay = step.DelayValue;
                    if (delay > TimeSpan.Zero) await Task.Delay(delay, stop);
                    stop.ThrowIfCancellationRequested();
                    if (step.IsRepeat)
                    {
                        long total = step.Repeat ?? 0;
                        for (long round = 1; total == 0 || round <= total; round++)
                        {
                            Tell(StepState.Running, string.Empty, string.Empty, round);
                            if (!await RunListAsync(step.Steps!, round, number + "-", stop)) return false;
                            // 안의 단계가 모두 기다림 없이 끝나도 다른 일이 끼어들 수 있게 한다.
                            await Task.Yield();
                            stop.ThrowIfCancellationRequested();
                        }

                        Tell(StepState.Done, total.ToString(CultureInfo.InvariantCulture) + "번 되풀이했다", total.ToString(CultureInfo.InvariantCulture) + "번 완료", total);
                        continue;
                    }

                    var (ok, text, brief) = step.IsWait ? await ConnectedAsync(step, link!, stop)
                        : step.IsSend ? await SendAsync(step, link!, rounds, stop)
                        : step.IsReceive ? await ReceiveAsync(step, link!, frame, rounds, stop)
                        : (true, "쉬었다: " + DurationText.Format(delay), "완료");
                    Tell(ok ? StepState.Done : StepState.Failed, text, brief);
                    if (!ok) return false;
                }

                return true;
            }
            finally
            {
                lock (_gate) _frames.Remove(frame);
            }
        }

        private static async Task<(bool Ok, string Text, string Brief)> ConnectedAsync(SecsStep step, IStepLink link, CancellationToken stop)
        {
            var started = DateTimeOffset.Now;
            while (!link.IsConnected)
            {
                if (!await PauseAsync(step.WithinValue, started, stop))
                    return (false, DurationText.Format(step.WithinValue) + " 안에 붙지 않았다. 상태: " + link.StateText, DurationText.Words(step.WithinValue) + " 안에 연결 안 됨");
            }

            return (true, "붙었다(" + (DateTimeOffset.Now - started).TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture) + "초)", "연결됨");
        }

        private async Task<(bool Ok, string Text, string Brief)> SendAsync(SecsStep step, IStepLink link, long round, CancellationToken stop)
        {
            var definition = StepChecker.Find(link.Smd, step.Send!);
            if (definition is null) return (false, "SMD에 메시지 '" + step.Send!.Trim() + "'가 없다.", "SMD에 메시지 없음");
            var title = definition.SxFyW + " " + definition.Name;
            SecsMessage? reply;
            try
            {
                ReceivedBodies received;
                lock (_gate) received = _received;
                var body = StepValues.Apply(definition, step.Set, round, received, true).Body?.ToItem(sending: true);
                reply = await StoppableAsync(link.SendAsync(definition.Stream, definition.Function, definition.Wait, body, definition.Name), stop);
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested)
            {
                return (false, title + "를 보내지 못했다. 연결을 멈췄다.", "연결 중지됨");
            }
            catch (InvalidOperationException ex)
            {
                return (false, ex.Message + (link.IsConnected ? string.Empty : " 앞에 wait: connected 단계를 둔다."), link.IsConnected ? "전송 실패" : "연결 안 됨");
            }
            catch (SecsTimeoutException ex)
            {
                return (false, title + "의 답을 받지 못했다. " + SecsSession.Explain(ex), "답 없음");
            }
            catch (Exception ex) when (ex is SecsException || ex is System.IO.IOException || ex is System.Net.Sockets.SocketException
                                       || ex is SmdException || ex is FormatException || ex is OverflowException)
            {
                return (false, title + "를 보내지 못했다. " + SecsSession.Explain(ex), "전송 실패");
            }

            var replyText = reply is null ? string.Empty : "S" + reply.Stream + "F" + reply.Function;
            if (!string.IsNullOrWhiteSpace(step.Reply))
            {
                if (reply is null) return (false, definition.Name + "은 답을 기다리는 요청(W)이 아니어서 reply를 볼 수 없다.", "답 없는 메시지");
                var (same, sameSxFy, differences) = Matches(link.Smd, step.Reply!, reply.Stream, reply.Function, reply.Root, step.Values);
                if (!same) return (false, "답 " + replyText + "이 reply(" + step.Reply!.Trim() + ")와 다르다" + (sameSxFy ? ": " + differences : "."), "답이 다름: " + replyText);
                lock (_gate) _received = _received.With(link.Smd, step.Reply!, reply.Root);
            }

            return (true, "보냄: " + title + (reply is null ? string.Empty : " → 답 " + replyText), reply is null ? "보냄" : "보냄, 답 " + replyText);
        }

        private async Task<(bool Ok, string Text, string Brief)> ReceiveAsync(SecsStep step, IStepLink link, Frame frame, long round, CancellationToken stop)
        {
            var started = DateTimeOffset.Now;
            string? near = null; // SxFy는 맞지만 정의와 달랐던 것
            while (true)
            {
                LogEntry? found = null;
                var received = ReceivedBodies.None;
                lock (_gate)
                {
                    _cursors.TryGetValue(link, out var cursor);
                    foreach (var message in link.Received.After(cursor))
                    {
                        var entry = message.Entry;
                        var (same, sameSxFy, differences) = Matches(link.Smd, step.Receive!, entry.Stream, entry.Function, entry.Body?.Item, step.Values);
                        if (same)
                        {
                            found = entry;
                            _cursors[link] = message.Number;
                            received = _received = _received.With(link.Smd, step.Receive!, entry.Body?.Item);
                            _claims.Add(new Claim(link, message.Number, step, round, received));
                            if (_claims.Count > MaxClaims) _claims.RemoveAt(0);
                            frame.Passed = true;
                            break;
                        }

                        if (sameSxFy) near = differences;
                    }
                }

                if (found != null)
                {
                    var other = link.Role == EquipmentRole.Host ? EquipmentRole.Equipment : EquipmentRole.Host;
                    var name = SmdCheck.Find(link.Smd, found.Stream, found.Function, found.Body?.Item, other).Definition?.Name ?? string.Empty;
                    var answer = found.Wait && !string.IsNullOrWhiteSpace(step.Answer) ? StepChecker.Find(link.Smd, step.Answer!) : null;
                    if (answer != null)
                    {
                        try
                        {
                            // 답은 연결이 따로 고른다(AnswerFor). 받은 값을 넣지 못해 답이 나가지 않았으면 여기서 알린다.
                            _ = StepValues.Apply(answer, step.Set, round, received, false).Body?.ToItem();
                        }
                        catch (SmdException ex)
                        {
                            return (false, found.SxFy + "을 받았지만 답 " + answer.Name + "을 만들지 못했다. " + ex.Message, "답을 만들지 못함");
                        }
                    }

                    return (true, "받음: " + found.SxFy + (name.Length > 0 ? " " + name : string.Empty) + (answer is null ? string.Empty : " → 답 " + answer.SxFy + " " + answer.Name), answer is null ? "받음" : "받음, 답 " + answer.SxFy);
                }

                if (!await PauseAsync(step.WithinValue, started, stop))
                    return (false, DurationText.Format(step.WithinValue) + " 안에 받지 못했다." + (near is null ? string.Empty : " 받은 것은 정의와 다르다: " + near), DurationText.Words(step.WithinValue) + (near is null ? " 안에 받지 못함" : " 안에 맞는 메시지 없음"));
            }
        }

        /// <summary>조금 쉰다. 제한 시간이 이미 지났으면 거짓. 제한이 0이면 끝없이 기다린다.</summary>
        private static async Task<bool> PauseAsync(TimeSpan within, DateTimeOffset started, CancellationToken stop)
        {
            var pause = PollInterval;
            if (within > TimeSpan.Zero)
            {
                var left = started + within - DateTimeOffset.Now;
                if (left <= TimeSpan.Zero) return false;
                if (left < pause) pause = left;
            }

            await Task.Delay(pause, stop);
            return true;
        }

        /// <summary>답을 기다리는 중에도 바로 멈출 수 있게 한다. 보낸 것은 되돌리지 않는다.</summary>
        private static async Task<SecsMessage?> StoppableAsync(Task<SecsMessage?> send, CancellationToken stop)
        {
            if (!send.IsCompleted)
            {
                using var wake = CancellationTokenSource.CreateLinkedTokenSource(stop);
                await Task.WhenAny(send, Task.Delay(Timeout.Infinite, wake.Token));
                wake.Cancel();
                if (!send.IsCompleted)
                {
                    _ = send.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                    stop.ThrowIfCancellationRequested();
                }
            }

            return await send;
        }

        /// <summary>앞으로 할 단계와 그때의 되풀이 번호. 되풀이는 한 바퀴만 더 본다(그 뒤는 같은 단계다).</summary>
        private IEnumerable<(SecsStep Step, long Round)> Upcoming()
        {
            if (!_entered)
            {
                // 시작했지만 아직 첫 단계에 들어가지 않았다.
                foreach (var next in Flat(_steps, 0)) yield return next;
            }

            for (var depth = _frames.Count - 1; depth >= 0; depth--)
            {
                var frame = _frames[depth];
                // 안쪽을 도는 되풀이 단계와, 이미 맞춘 receive는 지나간 것으로 본다.
                var from = depth < _frames.Count - 1 || frame.Passed ? frame.Index + 1 : frame.Index;
                foreach (var next in Flat(frame.Steps.Skip(from), frame.Round)) yield return next;
                if (depth == 0) yield break;

                var owner = _frames[depth - 1].Steps[_frames[depth - 1].Index];
                if (owner.Repeat == 0 || frame.Round < owner.Repeat)
                    foreach (var next in Flat(frame.Steps, frame.Round + 1)) yield return next;
            }
        }

        private static IEnumerable<(SecsStep Step, long Round)> Flat(IEnumerable<SecsStep> steps, long round)
        {
            foreach (var step in steps)
            {
                if (!step.IsRepeat)
                {
                    yield return (step, round);
                    continue;
                }

                foreach (var inner in Flat(step.Steps!, 1)) yield return inner;
            }
        }

        private sealed class Frame
        {
            public Frame(IReadOnlyList<SecsStep> steps, long round)
            {
                Steps = steps;
                Round = round;
            }

            public IReadOnlyList<SecsStep> Steps { get; }

            public long Round { get; }

            public int Index { get; private set; }

            /// <summary>지금 단계(receive)가 메시지를 맞췄는지.</summary>
            public bool Passed { get; set; }

            public void Move(int index)
            {
                Index = index;
                Passed = false;
            }
        }

        private sealed class Claim
        {
            public Claim(IStepLink link, long number, SecsStep step, long round, ReceivedBodies received)
            {
                Link = link;
                Number = number;
                Step = step;
                Round = round;
                Received = received;
            }

            public IStepLink Link { get; }

            public long Number { get; }

            public SecsStep Step { get; }

            public long Round { get; }

            /// <summary>이 메시지까지 받은 것. 답을 늦게 골라도 그 뒤에 받은 값이 섞이지 않는다.</summary>
            public ReceivedBodies Received { get; }
        }
    }
}
