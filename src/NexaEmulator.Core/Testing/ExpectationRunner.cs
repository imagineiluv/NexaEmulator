using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using NexaEmulator.Workflows;
using NexaLogic.Plc.Simulator;

namespace NexaEmulator.Testing
{
    /// <summary>
    /// 띄운 장치에서 기대 조건을 본다. 장치 메모리가 바뀔 때(클라이언트 쓰기, 워크플로우 쓰기)마다, 그리고 50ms마다 조건을 본다.
    /// when이 거짓에서 참이 되면 그 순간부터 within 안에 then이 참이 돼야 한다(그 순간 이미 참이면 바로 통과).
    /// never는 끝날 때까지 참이 되면 안 된다. 모든 when·then 기대가 정해지면(통과하거나 실패) 일찍 끝나고, 아니면 제한 시간에 끝난다.
    /// </summary>
    public sealed class ExpectationRunner : IDisposable
    {
        internal static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);

        private readonly ExpectationFile _file;
        private readonly EmulatorHost _host;
        private readonly object _gate = new object();
        private readonly List<Tracker> _trackers = new List<Tracker>();
        private readonly List<(PlcDevice Device, EventHandler<McDeviceWrittenEventArgs> Handler)> _subscriptions = new List<(PlcDevice, EventHandler<McDeviceWrittenEventArgs>)>();
        private readonly CancellationTokenSource _stopping = new CancellationTokenSource();
        private DateTimeOffset _startedAt;
        private bool _started;

        public ExpectationRunner(ExpectationFile file, EmulatorHost host)
        {
            _file = file ?? throw new ArgumentNullException(nameof(file));
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        /// <summary>시작한 워크플로우·알림을 한 줄씩 알린다(콘솔 출력용).</summary>
        public event Action<string?, string>? Message;

        /// <summary>장치·태그·워크플로우가 있는지 본다. 문제를 글로 돌려준다(없으면 빈 목록).</summary>
        public IReadOnlyList<string> Check()
        {
            var problems = new List<string>();
            var number = 0;
            foreach (var spec in _file.Expectations)
            {
                number++;
                var where = number + "번째 기대(" + spec.DisplayName + ")";
                var device = FindDevice(spec.Device, where, problems);
                if (device is null) continue;
                problems.AddRange(ConditionList.Check(where + " when", spec.When, spec.Match, device.Catalog));
                problems.AddRange(ConditionList.Check(where + " then", spec.Then, spec.Match, device.Catalog));
                problems.AddRange(ConditionList.Check(where + " never", spec.Never, spec.Match, device.Catalog));
            }

            foreach (var run in _file.Run)
            {
                var where = "run " + run.Workflow;
                var device = FindDevice(run.Device, where, problems);
                if (device is null) continue;
                if (FindWorkflow(device.Name, run.Workflow!) is null) problems.Add(where + ": 장치 " + device.Name + "에 그런 워크플로우가 없다(id나 이름).");
            }

            return problems;
        }

        /// <summary>조건을 보기 시작하고 run의 워크플로우를 예약한다. 먼저 <see cref="Check"/>로 문제가 없는지 본다.</summary>
        public void Start()
        {
            if (_started) throw new InvalidOperationException("이미 시작했다.");
            var problems = Check();
            if (problems.Count > 0) throw new InvalidOperationException(problems[0]);
            _started = true;
            _startedAt = DateTimeOffset.Now;
            lock (_gate)
            {
                foreach (var spec in _file.Expectations)
                {
                    var device = FindDevice(spec.Device, string.Empty, new List<string>())!;
                    _trackers.Add(new Tracker(spec, device, _startedAt));
                }

                foreach (var tracker in _trackers) tracker.Begin(_startedAt);
            }

            foreach (var device in _trackers.Select(t => t.Device).Distinct())
            {
                EventHandler<McDeviceWrittenEventArgs> handler = (s, e) => Evaluate(DateTimeOffset.Now, device);
                device.Written += handler;
                _subscriptions.Add((device, handler));
            }

            foreach (var run in _file.Run)
            {
                var device = FindDevice(run.Device, string.Empty, new List<string>())!;
                var engine = _host.Devices.First(d => d.Device == device).Engine!;
                var entry = FindWorkflow(device.Name, run.Workflow!)!;
                var delay = run.DelayValue;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        if (delay > TimeSpan.Zero) await Task.Delay(delay, _stopping.Token).ConfigureAwait(false);
                        Message?.Invoke(device.Name, "워크플로우 실행: " + entry.Name);
                        await engine.RunAsync(entry, "기대 시험 시작").ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (Exception ex)
                    {
                        Message?.Invoke(device.Name, "워크플로우 " + entry.Name + "을 실행하지 못했다: " + ex.Message);
                    }
                });
            }
        }

        /// <summary>
        /// 모든 when·then 기대가 정해지거나, <paramref name="limit"/>(없으면 파일의 timeout)이 지나거나, 취소될 때까지 본다.
        /// </summary>
        public async Task<ExpectationReport> RunAsync(TimeSpan? limit, CancellationToken stop)
        {
            if (!_started) Start();
            var timeout = limit is TimeSpan given && given < _file.TimeoutValue ? given : _file.TimeoutValue;
            var deadline = _startedAt + timeout;
            var waitsForEnd = _trackers.All(t => t.Spec.Kind == ExpectationKind.Never);
            string ending;
            var stopped = false;
            while (true)
            {
                var now = DateTimeOffset.Now;
                Evaluate(now, null);
                lock (_gate)
                {
                    if (!waitsForEnd && _trackers.All(t => t.Settled))
                    {
                        ending = "모두 정해졌다";
                        break;
                    }
                }

                if (now >= deadline)
                {
                    ending = "제한 시간 " + DurationText.Format(timeout) + "이 지났다";
                    break;
                }

                if (stop.IsCancellationRequested)
                {
                    ending = "중간에 멈췄다";
                    stopped = true;
                    break;
                }

                try
                {
                    var wait = deadline - now < PollInterval ? deadline - now : PollInterval;
                    await Task.Delay(wait < TimeSpan.Zero ? TimeSpan.Zero : wait, stop).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // 위에서 멈춤으로 끝낸다.
                }
            }

            var endedAt = DateTimeOffset.Now;
            Unsubscribe();
            _stopping.Cancel();
            lock (_gate)
            {
                var results = _trackers.Select(t => t.Finish(endedAt)).ToList();
                return new ExpectationReport(_file.DisplayName, _startedAt, endedAt, ending, results, stopped);
            }
        }

        public void Dispose()
        {
            Unsubscribe();
            _stopping.Cancel();
        }

        private void Unsubscribe()
        {
            foreach (var (device, handler) in _subscriptions) device.Written -= handler;
            _subscriptions.Clear();
        }

        private void Evaluate(DateTimeOffset now, PlcDevice? only)
        {
            lock (_gate)
            {
                foreach (var tracker in _trackers)
                {
                    if (only != null && tracker.Device != only) continue;
                    tracker.Evaluate(now);
                }
            }
        }

        private PlcDevice? FindDevice(string? name, string where, List<string> problems)
        {
            var running = _host.Devices.Where(d => d.Device != null).ToList();
            if (string.IsNullOrWhiteSpace(name))
            {
                if (running.Count == 1) return running[0].Device;
                problems.Add(where + ": 띄운 장치가 " + running.Count + "개라 device를 적어야 한다.");
                return null;
            }

            var found = running.FirstOrDefault(d => string.Equals(d.Name, name!.Trim(), StringComparison.OrdinalIgnoreCase));
            if (found is null) problems.Add(where + ": 띄운 장치 중에 '" + name!.Trim() + "'가 없다.");
            return found?.Device;
        }

        private WorkflowEntry? FindWorkflow(string deviceName, string workflow)
        {
            var engine = _host.Devices.FirstOrDefault(d => d.Name == deviceName)?.Engine;
            var key = workflow.Trim();
            return engine?.Workflows.FirstOrDefault(w => string.Equals(w.Id, key, StringComparison.OrdinalIgnoreCase))
                   ?? engine?.Workflows.FirstOrDefault(w => string.Equals(w.Name, key, StringComparison.OrdinalIgnoreCase));
        }

        private static string Clock(DateTimeOffset at) => at.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);

        private static string Seconds(TimeSpan value) => value.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture) + "초";

        /// <summary>기대 하나의 상태. 모든 메서드는 러너의 잠금 안에서 불린다.</summary>
        private sealed class Tracker
        {
            private readonly IReadOnlyList<TagCondition> _when;
            private readonly IReadOnlyList<TagCondition> _then;
            private readonly IReadOnlyList<TagCondition> _never;
            private readonly List<Pending> _pending = new List<Pending>();
            private readonly List<string> _failures = new List<string>();
            private readonly List<string> _log = new List<string>();
            private readonly DateTimeOffset _startedAt;
            private bool _lastWhen;
            private int _occurred;
            private int _passed;
            private int _neverHits;
            private DateTimeOffset? _settledAt;

            public Tracker(Expectation spec, PlcDevice device, DateTimeOffset startedAt)
            {
                Spec = spec;
                Device = device;
                _startedAt = startedAt;
                _when = ConditionList.Parse(spec.When);
                _then = ConditionList.Parse(spec.Then);
                _never = ConditionList.Parse(spec.Never);
            }

            public Expectation Spec { get; }

            public PlcDevice Device { get; }

            /// <summary>더 볼 것이 없다(when·then은 횟수를 채우고 기다리는 것이 없거나 실패했다). never는 끝까지 보므로 늘 참이다.</summary>
            public bool Settled => Spec.Kind switch
            {
                ExpectationKind.Never => true,
                ExpectationKind.Eventually => _passed > 0 || _failures.Count > 0,
                _ => _pending.Count == 0 && (_failures.Count > 0 || _occurred >= Spec.CountValue),
            };

            public void Begin(DateTimeOffset now)
            {
                switch (Spec.Kind)
                {
                    case ExpectationKind.Response:
                        // 시작할 때 이미 참이면 그것은 셈하지 않는다. 거짓이 됐다가 다시 참이 될 때부터 센다.
                        _lastWhen = Safe(_when, now, out _);
                        break;
                    case ExpectationKind.Eventually:
                        _occurred = 1;
                        _pending.Add(new Pending(now, now + Spec.WithinValue, Expand(_then)));
                        break;
                }

                Evaluate(now);
            }

            public void Evaluate(DateTimeOffset now)
            {
                if (Spec.Kind == ExpectationKind.Never)
                {
                    if (Safe(_never, now, out var text))
                    {
                        _neverHits++;
                        if (_neverHits == 1) Fail(now, Clock(now) + "에 참이 됐다: " + text);
                    }

                    return;
                }

                if (Spec.Kind == ExpectationKind.Response)
                {
                    var whenNow = Safe(_when, now, out var whenText);
                    if (whenNow && !_lastWhen)
                    {
                        _occurred++;
                        _pending.Add(new Pending(now, now + Spec.WithinValue, Expand(_then)));
                        _log.Add(Clock(now) + " when 참(" + _occurred + "번째): " + whenText);
                    }

                    _lastWhen = whenNow;
                }

                for (var i = 0; i < _pending.Count; i++)
                {
                    var pending = _pending[i];
                    if (Safe(pending.Then, now, out var thenText, expand: false))
                    {
                        _passed++;
                        _log.Add(Clock(now) + " then 참, " + Seconds(now - pending.Since) + " 뒤: " + thenText);
                        _pending.RemoveAt(i--);
                        MaybeSettled(now);
                    }
                    else if (now > pending.Deadline)
                    {
                        Fail(now, (Spec.Kind == ExpectationKind.Eventually ? "시작" : Clock(pending.Since) + "에 when이 참이 된") + " 뒤 " +
                                  DurationText.Format(Spec.WithinValue) + " 안에 then이 참이 되지 않았다. 마지막 값: " + thenText);
                        _pending.RemoveAt(i--);
                    }
                }
            }

            public ExpectationResult Finish(DateTimeOffset endedAt)
            {
                Evaluate(endedAt);
                foreach (var pending in _pending)
                    Fail(endedAt, Clock(pending.Since) + "부터 then을 기다리는 중에 끝났다(" + DurationText.Format(Spec.WithinValue) + "을 다 기다리지 못했다).");
                _pending.Clear();
                if (Spec.Kind == ExpectationKind.Response && _occurred < Spec.CountValue)
                    Fail(endedAt, "when이 " + Spec.CountValue + "번 참이 돼야 하는데 " + _occurred + "번이었다.");
                if (Spec.Kind == ExpectationKind.Never && _neverHits > 1) _failures[0] += " (모두 " + _neverHits + "번)";
                var elapsed = (_settledAt ?? endedAt) - _startedAt;
                return new ExpectationResult(Spec.DisplayName, Device.Name, Spec.Kind, _failures.Count == 0, _occurred, _passed, elapsed, _failures.ToList(), _log.ToList());
            }

            private void Fail(DateTimeOffset now, string message)
            {
                _failures.Add(message);
                _log.Add(Clock(now) + " 실패: " + message);
                MaybeSettled(now);
            }

            private void MaybeSettled(DateTimeOffset now)
            {
                if (_settledAt is null && Spec.Kind != ExpectationKind.Never && Settled) _settledAt = now;
            }

            private IReadOnlyList<TagCondition> Expand(IReadOnlyList<TagCondition> conditions)
            {
                try
                {
                    return ConditionList.Expand(conditions, Device);
                }
                catch (Exception ex) when (ex is FormatException || ex is KeyNotFoundException || ex is InvalidOperationException)
                {
                    _log.Add("자리표시를 바꾸지 못했다: " + ex.Message);
                    return conditions;
                }
            }

            /// <summary>조건을 본다(<paramref name="expand"/>면 값의 자리표시를 지금 값으로 바꾼다). 읽다가 오류가 나면 거짓으로 보고 실패로 남긴다(한 번만).</summary>
            private bool Safe(IReadOnlyList<TagCondition> conditions, DateTimeOffset now, out string text, bool expand = true)
            {
                try
                {
                    var expanded = expand && conditions.Any(c => ValueTemplate.HasBraces(c.Value))
                        ? ConditionList.Expand(conditions, Device)
                        : conditions;
                    var (result, described) = ConditionList.Evaluate(expanded, Spec.Match, Device);
                    text = described;
                    return result;
                }
                catch (Exception ex) when (ex is FormatException || ex is KeyNotFoundException || ex is InvalidOperationException || ex is ArgumentException)
                {
                    text = "조건을 보지 못했다: " + ex.Message;
                    if (!_failures.Contains(text)) Fail(now, text);
                    return false;
                }
            }

            private sealed class Pending
            {
                public Pending(DateTimeOffset since, DateTimeOffset deadline, IReadOnlyList<TagCondition> then)
                {
                    Since = since;
                    Deadline = deadline;
                    Then = then;
                }

                public DateTimeOffset Since { get; }

                public DateTimeOffset Deadline { get; }

                public IReadOnlyList<TagCondition> Then { get; }
            }
        }
    }

    /// <summary>기대 하나의 결과.</summary>
    public sealed class ExpectationResult
    {
        public ExpectationResult(string name, string device, ExpectationKind kind, bool passed, int occurred, int satisfied, TimeSpan elapsed,
            IReadOnlyList<string> failures, IReadOnlyList<string> log)
        {
            Name = name;
            Device = device;
            Kind = kind;
            Passed = passed;
            Occurred = occurred;
            Satisfied = satisfied;
            Elapsed = elapsed;
            Failures = failures;
            Log = log;
        }

        public string Name { get; }

        public string Device { get; }

        public ExpectationKind Kind { get; }

        public bool Passed { get; }

        /// <summary>when이 참이 된 횟수(Eventually는 1, Never는 0).</summary>
        public int Occurred { get; }

        /// <summary>then이 제때 참이 된 횟수.</summary>
        public int Satisfied { get; }

        /// <summary>시작부터 정해질 때까지(정해지지 않았으면 끝날 때까지).</summary>
        public TimeSpan Elapsed { get; }

        public IReadOnlyList<string> Failures { get; }

        /// <summary>일어난 일(시각 순).</summary>
        public IReadOnlyList<string> Log { get; }

        /// <summary>한 줄 요약. 예: "통과: REQ 뒤 3초 안에 REPLY 1 (1/1)".</summary>
        public string Summary => (Passed ? "통과" : "실패") + ": " + Name +
                                 (Kind == ExpectationKind.Never ? string.Empty : " (" + Satisfied + "/" + Occurred + ")") +
                                 (Passed ? string.Empty : " — " + Failures[0]);
    }

    /// <summary>기대 파일 하나를 돌린 결과.</summary>
    public sealed class ExpectationReport
    {
        public ExpectationReport(string name, DateTimeOffset startedAt, DateTimeOffset endedAt, string ending, IReadOnlyList<ExpectationResult> results, bool stopped = false)
        {
            Name = name;
            StartedAt = startedAt;
            EndedAt = endedAt;
            Ending = ending;
            Results = results;
            Stopped = stopped;
        }

        public string Name { get; }

        public DateTimeOffset StartedAt { get; }

        public DateTimeOffset EndedAt { get; }

        /// <summary>왜 끝났는지(모두 정해졌다, 제한 시간이 지났다, 중간에 멈췄다).</summary>
        public string Ending { get; }

        public IReadOnlyList<ExpectationResult> Results { get; }

        /// <summary>끝까지 보기 전에 멈췄다(Ctrl+C). 그때까지 실패가 없어도 통과가 아니다.</summary>
        public bool Stopped { get; }

        public int FailedCount => Results.Count(r => !r.Passed);

        public bool Passed => FailedCount == 0 && !Stopped;

        public string Summary => "기대 " + Results.Count + "개 중 " + (Results.Count - FailedCount) + "개 통과, " + FailedCount + "개 실패(" + Ending + ", " +
                                 (EndedAt - StartedAt).TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "초).";
    }
}
