using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NexaGEM.Abstractions;
using NexaOps.Common;

namespace NexaSimulator.Scenarios
{
    public enum ScenarioRunState
    {
        Running,
        Done,
        Failed,
        Stopped,
    }

    /// <summary>시나리오를 한 번 돌리는 것.</summary>
    public sealed class ScenarioRun
    {
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private string? _stopText;

        internal ScenarioRun(Scenario scenario, string reason, bool automatic)
        {
            Scenario = scenario;
            Reason = reason;
            IsAutomatic = automatic;
            StartedAt = DateTimeOffset.Now;
        }

        public Scenario Scenario { get; }

        /// <summary>왜 시작했는지. 예: "연결됨", "S2F41 받음".</summary>
        public string Reason { get; }

        /// <summary>저절로 시작했는지. 그런 것은 연결이 끊기면 멈춘다.</summary>
        public bool IsAutomatic { get; }

        public DateTimeOffset StartedAt { get; }

        public TimeSpan Elapsed { get; private set; }

        public ScenarioRunState State { get; private set; }

        /// <summary>실패하거나 멈춘 까닭. 끝까지 했으면 null.</summary>
        public string? Problem { get; private set; }

        /// <summary>끝나면 완료된다. 예외를 내지 않는다.</summary>
        public Task Completion { get; internal set; } = Task.CompletedTask;

        internal StepSequence Sequence { get; set; } = null!;

        internal CancellationToken Token => _stop.Token;

        public void Stop(string? why = null)
        {
            _stopText ??= why;
            _stop.Cancel();
        }

        internal void End(ScenarioRunState state, string? problem)
        {
            Elapsed = DateTimeOffset.Now - StartedAt;
            Problem = state == ScenarioRunState.Stopped ? _stopText ?? "멈췄다." : problem;
            State = state;
        }
    }

    /// <summary>
    /// 연결 하나에서 시나리오를 돌린다. 연결되거나, 메시지를 받거나, 시간이 되면 스스로 시작하고, 여럿이 같이 돌 수 있다.
    /// 같은 시나리오는 한 번에 하나만 돈다. 도는 중에 다시 시작할 때가 되면 건너뛴다.
    /// </summary>
    /// <remarks>사건은 부른 곳의 실행 맥락에서 난다. 화면 스레드에서만 부르면 화면 스레드에서 난다.</remarks>
    public sealed class ScenarioEngine
    {
        /// <summary>끝난 뒤에도 답을 고를 때 볼 실행의 수.</summary>
        private const int MaxEnded = 20;

        private readonly object _gate = new object();
        private readonly IStepLink _link;
        private readonly List<ScenarioRun> _running = new List<ScenarioRun>();
        private readonly List<StepSequence> _answering = new List<StepSequence>();
        private readonly Dictionary<Scenario, (TimeSpan Every, CancellationTokenSource Stop)> _timers = new Dictionary<Scenario, (TimeSpan, CancellationTokenSource)>();
        private IReadOnlyList<Scenario> _scenarios = new Scenario[0];

        // 저절로 시작할 수 있는지: 연결되면 켜지고, 끊기거나 모두 멈추면 꺼진다.
        private bool _armed;

        public ScenarioEngine(IStepLink link) => _link = link ?? throw new ArgumentNullException(nameof(link));

        /// <summary>거짓이면 저절로 시작하지 않는다. 연결하기 전에 정한다.</summary>
        public bool AutoStart { get; set; } = true;

        public IReadOnlyList<Scenario> Scenarios
        {
            get
            {
                lock (_gate) return _scenarios;
            }
        }

        public IReadOnlyList<ScenarioRun> Running
        {
            get
            {
                lock (_gate) return _running.ToArray();
            }
        }

        public event Action<ScenarioRun>? Started;

        /// <summary>단계가 시작하거나 끝났다.</summary>
        public event Action<ScenarioRun, StepProgress>? Stepped;

        public event Action<ScenarioRun>? Ended;

        /// <summary>시작할 때가 됐지만 아직 돌고 있어 건너뛰었다. 뒤는 까닭(예: "연결됨").</summary>
        public event Action<Scenario, string>? Skipped;

        /// <summary>
        /// 쓸 시나리오를 바꾼다. 도는 것은 그대로 두고, 저절로 시작하는 것은 다음 때부터 새 목록을 따른다.
        /// 간격이 그대로인 시나리오는 재던 시간을 이어 잰다. 목록을 바꾸지 않고 간격만 고쳤을 때도 부른다.
        /// </summary>
        public void Use(IEnumerable<Scenario> scenarios)
        {
            lock (_gate) _scenarios = scenarios.ToArray();
            SetTimers();
        }

        /// <summary>시나리오를 시작한다. 이미 돌고 있으면 null.</summary>
        public ScenarioRun? Start(Scenario scenario, string reason = "직접 실행") => Start(scenario, reason, false, null);

        public ScenarioRun? RunOf(Scenario scenario)
        {
            lock (_gate) return _running.FirstOrDefault(r => ReferenceEquals(r.Scenario, scenario));
        }

        /// <summary>도는 것을 모두 멈추고, 저절로 시작하지 않게 한다. 다시 연결되면 저절로 시작한다.</summary>
        public void StopAll(string? why = null)
        {
            Disarm();
            foreach (var run in Running) run.Stop(why);
        }

        /// <summary>연결 상태가 바뀌면 연결이 부른다. 같은 상태로 여러 번 불러도 된다.</summary>
        public void OnConnected(bool connected)
        {
            if (!connected)
            {
                if (!Disarm()) return;
                foreach (var run in Running.Where(r => r.IsAutomatic)) run.Stop("연결이 끊겨 멈췄다.");
                return;
            }

            lock (_gate)
            {
                if (_armed) return;
                _armed = true;
            }

            SetTimers();
            foreach (var scenario in Automatic(ScenarioStart.Connected)) Start(scenario, "연결됨", true, null);
        }

        /// <summary>메시지를 받으면 연결이 부른다. 답을 고르기(<see cref="AnswerFor"/>) 전에 불러야 한다.</summary>
        public void OnReceived(ReceivedMessage message)
        {
            foreach (var scenario in Automatic(ScenarioStart.Received))
            {
                var entry = message.Entry;
                var first = scenario.Steps[0];
                if (StepSequence.Matches(_link.Smd, first.Receive!, entry.Stream, entry.Function, entry.Body?.Item, first.Values).Same)
                    Start(scenario, "S" + entry.Stream + "F" + entry.Function + " 받음", true, message);
            }
        }

        /// <summary>받은 요청에 시나리오가 답할 것이 있으면 그 답. 없으면 null이고, 평소처럼 자동 응답이 답한다.</summary>
        public SecsMessage? AnswerFor(SecsMessage request)
        {
            StepSequence[] all;
            lock (_gate) all = _answering.ToArray();
            return all.Select(s => s.AnswerFor(_link, request)).FirstOrDefault(m => m != null);
        }

        /// <summary>시나리오 아닌 단계(기대 시험)도 이 연결의 요청에 답할 수 있게 한다.</summary>
        internal void Attach(StepSequence sequence)
        {
            lock (_gate) _answering.Add(sequence);
        }

        private IReadOnlyList<Scenario> Automatic(ScenarioStart kind)
        {
            if (!AutoStart) return new Scenario[0];
            return Scenarios.Where(s => s.IsAutomatic && s.StartKind == kind).ToArray();
        }

        /// <summary>간격마다 시작하는 시나리오의 타이머를 지금 목록에 맞춘다.</summary>
        private void SetTimers()
        {
            var wanted = Automatic(ScenarioStart.Every);
            var added = new List<(Scenario Scenario, TimeSpan Every, CancellationToken Stop)>();
            lock (_gate)
            {
                if (!_armed) wanted = new Scenario[0];
                foreach (var old in _timers.Where(t => !wanted.Contains(t.Key) || t.Key.EveryValue != t.Value.Every).ToList())
                {
                    old.Value.Stop.Cancel();
                    _timers.Remove(old.Key);
                }

                foreach (var scenario in wanted.Where(s => !_timers.ContainsKey(s)))
                {
                    var stop = new CancellationTokenSource();
                    _timers.Add(scenario, (scenario.EveryValue, stop));
                    added.Add((scenario, scenario.EveryValue, stop.Token));
                }
            }

            foreach (var timer in added) _ = RepeatAsync(timer.Scenario, timer.Every, timer.Stop);
        }

        /// <summary>저절로 시작하지 않게 한다. 이미 그랬으면 거짓.</summary>
        private bool Disarm()
        {
            lock (_gate)
            {
                if (!_armed) return false;
                _armed = false;
            }

            SetTimers();
            return true;
        }

        private async Task RepeatAsync(Scenario scenario, TimeSpan every, CancellationToken stop)
        {
            try
            {
                while (true)
                {
                    await Task.Delay(every, stop);
                    Start(scenario, DurationText.Format(every) + "마다", true, null);
                }
            }
            catch (OperationCanceledException)
            {
                // 연결이 끊겼거나 목록이 바뀌었다.
            }
        }

        private ScenarioRun? Start(Scenario scenario, string reason, bool automatic, ReceivedMessage? trigger)
        {
            var run = new ScenarioRun(scenario, reason, automatic);
            // 도는 동안 화면에서 고쳐도 되게 시작할 때의 단계를 쓴다.
            run.Sequence = new StepSequence(scenario.Clone().Steps, step => _link, progress => Stepped?.Invoke(run, progress));
            run.Sequence.StartAfter(_link, trigger is null ? _link.Received.LastNumber : trigger.Number - 1);
            if (trigger != null) run.Sequence.ClaimFirst(_link, trigger);
            bool busy;
            lock (_gate)
            {
                busy = _running.Any(r => ReferenceEquals(r.Scenario, scenario));
                if (!busy)
                {
                    _running.Add(run);
                    _answering.Add(run.Sequence);
                }
            }

            if (busy)
            {
                if (automatic) Skipped?.Invoke(scenario, reason);
                return null;
            }

            Started?.Invoke(run);
            run.Completion = RunAsync(run);
            return run;
        }

        private async Task RunAsync(ScenarioRun run)
        {
            // 연결이 사건을 알리는 중에 시작하므로, 그 일을 먼저 끝내게 한다.
            await Task.Yield();
            try
            {
                var ok = await run.Sequence.RunAsync(run.Token);
                run.End(ok ? ScenarioRunState.Done : ScenarioRunState.Failed, ok ? null : Where(run) + run.Sequence.Current?.Text);
            }
            catch (OperationCanceledException) when (run.Token.IsCancellationRequested)
            {
                run.End(ScenarioRunState.Stopped, null);
            }
            catch (Exception ex)
            {
                run.End(ScenarioRunState.Failed, Where(run) + ex.GetType().Name + ": " + ex.Message);
            }

            lock (_gate)
            {
                _running.Remove(run);
                // 메시지를 받자마자 끝난 시나리오의 답은 그 뒤에 고를 수 있다. 끝난 것도 조금 남겨 둔다.
                var ended = _answering.Where(s => _running.All(r => !ReferenceEquals(r.Sequence, s)) && s.IsOver).ToList();
                foreach (var old in ended.Take(ended.Count - MaxEnded)) _answering.Remove(old);
            }

            Ended?.Invoke(run);
        }

        private static string Where(ScenarioRun run) => run.Sequence.Current is { } at ? at.Where + ": " : string.Empty;
    }
}
