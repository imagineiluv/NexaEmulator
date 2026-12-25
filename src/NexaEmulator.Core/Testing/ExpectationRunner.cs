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
    /// client 단계가 있으면 단계가 모두 끝나고(실패해도) when·then 기대가 모두 정해질 때 끝난다. never만 있으면 마지막 단계에서 끝나므로,
    /// 더 보려면 마지막에 delay 단계를 둔다.
    /// </summary>
    public sealed class ExpectationRunner : IDisposable
    {
        internal static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);

        /// <summary>client 단계 결과의 이름.</summary>
        public const string ClientResultName = "클라이언트 단계";

        private readonly ExpectationFile _file;
        private readonly EmulatorHost _host;
        private readonly object _gate = new object();
        private readonly List<Tracker> _trackers = new List<Tracker>();
        private readonly List<(PlcDevice Device, EventHandler<McDeviceWrittenEventArgs> Handler)> _subscriptions = new List<(PlcDevice, EventHandler<McDeviceWrittenEventArgs>)>();
        private readonly CancellationTokenSource _stopping = new CancellationTokenSource();
        private readonly Dictionary<PlcDevice, ClientWriter> _writers = new Dictionary<PlcDevice, ClientWriter>();
        private readonly List<string> _clientFailures = new List<string>();
        private readonly List<string> _clientLog = new List<string>();
        private Task? _clientTask;
        private int _clientDone;
        private DateTimeOffset? _clientEndedAt;
        private DateTimeOffset _startedAt;
        private bool _started;
        private readonly List<(string Device, string Text)> _notes = new List<(string, string)>();

        /// <summary><see cref="Check"/>가 항목 이름만 적은 것을 블록.항목으로 읽었을 때 남긴 말(장치 이름과 함께). 콘솔이 보인다.</summary>
        public IReadOnlyList<(string Device, string Text)> Notes => _notes;

        public ExpectationRunner(ExpectationFile file, EmulatorHost host)
        {
            _file = file ?? throw new ArgumentNullException(nameof(file));
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        /// <summary>then이 when보다 먼저 참이었던 기대(<see cref="ExpectationResult.Note"/>)를 실패로 친다(<c>--expect --strict</c>, 키트의 자동 검사).</summary>
        public bool Strict { get; set; }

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
                spec.Device = DeviceOf(spec.Device, where, (spec.When, false), (spec.Then, false), (spec.Never, false));
                var device = FindDevice(spec.Device, where, problems);
                if (device is null) continue;
                spec.When = WithBlocks(spec.When, device, false);
                spec.Then = WithBlocks(spec.Then, device, false);
                spec.Never = WithBlocks(spec.Never, device, false);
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

            number = 0;
            foreach (var step in _file.Client)
            {
                number++;
                if (!UsesDevice(step)) continue;
                var where = number + "번째 client 단계(" + step.DisplayName + ")";
                step.Device = DeviceOf(step.Device, where, (step.Write, true), (step.Wait, false));
                var device = FindDevice(step.Device, where, problems);
                if (device is null) continue;
                step.Write = WithBlocks(step.Write, device, true);
                step.Wait = WithBlocks(step.Wait, device, false);
                if (!string.IsNullOrWhiteSpace(step.Write))
                    problems.AddRange(WriteList.Find(where + " write", null, null, null, step.Write, device.Catalog).Select(p => p.ToString()));
                problems.AddRange(ConditionList.Check(where + " wait", step.Wait, step.Match, device.Catalog));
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
                    _trackers.Add(new Tracker(spec, device, _startedAt, Strict, nobodyWrites: _file.Client.Count == 0 && _file.Run.Count == 0));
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

            // 기대를 보기 시작한 뒤에 클라이언트 단계를 시작한다(첫 쓰기부터 기대가 본다).
            if (_file.Client.Count > 0) _clientTask = Task.Run(() => RunClientAsync(_stopping.Token));
        }

        /// <summary>
        /// 모든 when·then 기대가 정해지거나, <paramref name="limit"/>(없으면 파일의 timeout)이 지나거나, 취소될 때까지 본다.
        /// </summary>
        public async Task<ExpectationReport> RunAsync(TimeSpan? limit, CancellationToken stop)
        {
            if (!_started) Start();
            var timeout = limit is TimeSpan given && given < _file.TimeoutValue ? given : _file.TimeoutValue;
            var deadline = _startedAt + timeout;
            var waitsForEnd = _clientTask is null && _trackers.All(t => t.Spec.Kind == ExpectationKind.Never);
            string ending;
            var stopped = false;
            while (true)
            {
                var now = DateTimeOffset.Now;
                Evaluate(now, null);
                lock (_gate)
                {
                    if (!waitsForEnd && (_clientTask is null || _clientTask.IsCompleted) && _trackers.All(t => t.Settled))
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
            if (_clientTask != null) await _clientTask.ConfigureAwait(false); // 취소를 받아 실패로 남기고 끝난다
            CloseWriters();
            lock (_gate)
            {
                var results = _trackers.Select(t => t.Finish(endedAt)).ToList();
                if (_clientTask != null) results.Insert(0, ClientResult(endedAt));
                return new ExpectationReport(_file.DisplayName, _startedAt, endedAt, ending, results, stopped);
            }
        }

        public void Dispose()
        {
            Unsubscribe();
            _stopping.Cancel();
            CloseWriters();
        }

        private static bool UsesDevice(ClientStep step) => !string.IsNullOrWhiteSpace(step.Write) || !string.IsNullOrWhiteSpace(step.Wait);

        /// <summary>client 단계를 차례로 한다. 실패하면 이유를 남기고 멈춘다. 예외를 던지지 않는다.</summary>
        private async Task RunClientAsync(CancellationToken stop)
        {
            var number = 0;
            var where = string.Empty;
            try
            {
                foreach (var step in _file.Client)
                {
                    number++;
                    where = number + "번째 단계(" + step.DisplayName + ")";
                    if (step.DelayValue > TimeSpan.Zero) await Task.Delay(step.DelayValue, stop).ConfigureAwait(false);
                    var device = UsesDevice(step) ? FindDevice(step.Device, where, new List<string>())! : null;
                    if (!string.IsNullOrWhiteSpace(step.Write))
                    {
                        string text;
                        try
                        {
                            text = await Writer(device!).WriteAsync(step.Write!, stop).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is ClientWriteException || ex is FormatException || ex is KeyNotFoundException || ex is InvalidOperationException || ex is ArgumentException)
                        {
                            ClientFail(where + ": " + ex.Message);
                            return;
                        }

                        ClientLog("쓰기: " + text);
                        Message?.Invoke(device!.Name, "클라이언트 쓰기: " + text);
                    }
                    else if (!string.IsNullOrWhiteSpace(step.Wait))
                    {
                        bool met;
                        string text;
                        TimeSpan took;
                        try
                        {
                            (met, text, took) = await WaitAsync(device!, step, stop).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is FormatException || ex is KeyNotFoundException || ex is InvalidOperationException || ex is ArgumentException)
                        {
                            ClientFail(where + ": 조건을 보지 못했다: " + ex.Message);
                            return;
                        }

                        if (!met)
                        {
                            ClientFail(where + ": " + DurationText.Format(step.WithinValue) + " 안에 참이 되지 않았다. 마지막 값: " + text);
                            return;
                        }

                        ClientLog("wait 참, " + Seconds(took) + " 뒤: " + text);
                        Message?.Invoke(device!.Name, "클라이언트 기다림 참(" + Seconds(took) + "): " + text);
                    }
                    else
                    {
                        ClientLog("쉬었다: " + DurationText.Format(step.DelayValue));
                    }

                    lock (_gate) _clientDone++;
                }
            }
            catch (OperationCanceledException)
            {
                ClientFail(where + "을 하는 중에 끝났다(제한 시간이 지났거나 멈췄다).");
            }
            catch (Exception ex)
            {
                // 기대 시험 전체를 멈추지 않고 이 결과의 실패로 남긴다(장치가 내려갔거나 러너를 닫는 중 등).
                ClientFail(where + ": " + ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                lock (_gate) _clientEndedAt = DateTimeOffset.Now;
            }
        }

        /// <summary>
        /// 조건이 참이 될 때까지 기다린다. 메모리가 바뀔 때마다(쓴 쪽 스레드에서 바로) 그리고 50ms마다 보므로 잠깐 참이 됐다 돌아가도 놓치지 않는다.
        /// 값의 자리표시는 시작할 때 바꾼다. 조건을 보지 못하면 예외.
        /// </summary>
        private static async Task<(bool Met, string Text, TimeSpan Took)> WaitAsync(PlcDevice device, ClientStep step, CancellationToken stop)
        {
            var conditions = ConditionList.Parse(step.Wait);
            if (conditions.Any(c => ValueTemplate.HasBraces(c.Value))) conditions = ConditionList.Expand(conditions, device);
            var started = DateTimeOffset.Now;
            var deadline = started + step.WithinValue;
            var met = new TaskCompletionSource<(string Text, DateTimeOffset At)>(TaskCreationOptions.RunContinuationsAsynchronously);
            var last = string.Empty;

            void Look()
            {
                if (met.Task.IsCompleted) return;
                try
                {
                    var (result, text) = ConditionList.Evaluate(conditions, step.Match, device);
                    last = text;
                    if (result) met.TrySetResult((text, DateTimeOffset.Now));
                }
                catch (Exception ex) when (ex is FormatException || ex is KeyNotFoundException || ex is InvalidOperationException || ex is ArgumentException)
                {
                    met.TrySetException(ex);
                }
            }

            EventHandler<McDeviceWrittenEventArgs> handler = (s, e) => Look();
            device.Written += handler;
            try
            {
                Look();
                while (!met.Task.IsCompleted)
                {
                    var left = deadline - DateTimeOffset.Now;
                    if (left <= TimeSpan.Zero) break;
                    await Task.WhenAny(met.Task, Task.Delay(left < PollInterval ? left : PollInterval, stop)).ConfigureAwait(false);
                    stop.ThrowIfCancellationRequested();
                    Look();
                }

                if (!met.Task.IsCompleted) return (false, last, deadline - started);
                var (metText, at) = await met.Task.ConfigureAwait(false);
                return (true, metText, at - started);
            }
            finally
            {
                device.Written -= handler;
            }
        }

        private ClientWriter Writer(PlcDevice device)
        {
            lock (_writers)
            {
                if (!_writers.TryGetValue(device, out var writer)) _writers[device] = writer = new ClientWriter(device);
                return writer;
            }
        }

        private void CloseWriters()
        {
            lock (_writers)
            {
                foreach (var writer in _writers.Values) writer.Dispose();
                _writers.Clear();
            }
        }

        private void ClientLog(string message)
        {
            lock (_gate) _clientLog.Add(Clock(DateTimeOffset.Now) + " " + message);
        }

        private void ClientFail(string message)
        {
            lock (_gate)
            {
                _clientFailures.Add(message);
                _clientLog.Add(Clock(DateTimeOffset.Now) + " 실패: " + message);
            }

            Message?.Invoke(null, "클라이언트 단계 실패: " + message);
        }

        /// <summary>client 단계 결과 하나. 일어난 수는 단계 수, 해낸 수는 끝낸 단계 수다. 잠금 안에서 부른다.</summary>
        private ExpectationResult ClientResult(DateTimeOffset endedAt)
        {
            var devices = _file.Client.Where(UsesDevice)
                .Select(s => FindDevice(s.Device, string.Empty, new List<string>())?.Name)
                .Where(n => n != null)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var device = devices.Count > 0 ? string.Join(", ", devices) : _host.Devices.FirstOrDefault(d => d.Device != null)?.Name ?? string.Empty;
            var failures = _clientFailures.ToList();
            if (failures.Count == 0 && _clientDone < _file.Client.Count) failures.Add((_clientDone + 1) + "번째 단계를 하지 못하고 끝났다.");
            return new ExpectationResult(ClientResultName, device, ExpectationKind.Client, failures.Count == 0, _file.Client.Count, _clientDone,
                (_clientEndedAt ?? endedAt) - _startedAt, failures, _clientLog.ToList());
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

        /// <summary>
        /// 블록이 아닌 이름 하나(점 없이)가 MAP의 항목 하나와 같으면 그 블록.항목으로 읽는다(OPERATOR_CALL_EVENT → OPERATOR_CALL_EVENT_BLOCK.OPERATOR_CALL_EVENT).
        /// 작은 모델은 기대 파일에 항목 이름만 적는다(8K 모델이 실제로 그랬다). 그 이름의 항목이 둘 이상이면 그대로 둔다: 검사가 없는 태그로 알린다.
        /// 값의 {이름} 자리표시도 같이 읽는다. 읽지 못하는 글은 그대로 둔다(검사가 알린다).
        /// </summary>
        private string? WithBlocks(string? text, PlcDevice device, bool writes)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;
            TagRename rename = (tag, item) =>
            {
                if (WithoutDevice(tag, item, device) is { } bare)
                {
                    Note(device.Name, "기대 파일의 " + tag + "." + item + "는 장치 " + device.Name + "의 " + item + "로 읽었다(장치 이름은 device에 적는다).");
                    (tag, item) = bare;
                }

                if (item != null || ValueTemplate.IsVariable(tag) || NameTemplate.HasVariables(tag) || device.Catalog.FindBlock(tag) != null) return (tag, item);
                var owners = device.Catalog.Blocks.Select(b => (Block: b, Item: b.FindItem(tag))).Where(p => p.Item != null).ToList();
                if (owners.Count != 1) return (tag, item);
                var (block, found) = (owners[0].Block, owners[0].Item!);
                Note(device.Name, "기대 파일의 " + tag + "는 " + block.Name + "." + found.Name + "로 읽었다(항목 이름만 적으면 그 항목이 있는 블록을 찾는다).");
                return (block.Name, found.Name);
            };
            return writes ? WriteList.Rewrite(text!, null, rename) : ConditionList.Rewrite(text!, rename);
        }

        private void Note(string device, string text)
        {
            if (!_notes.Contains((device, text))) _notes.Add((device, text));
        }

        /// <summary>"장치.블록.항목"(블록 이름이 아니라 장치 이름으로 시작하는 것)에서 장치 이름을 뺀 것. 그런 꼴이 아니면 null.</summary>
        private static (string Tag, string? Item)? WithoutDevice(string tag, string? item, PlcDevice device)
        {
            if (item is null || !string.Equals(tag, device.Name, StringComparison.OrdinalIgnoreCase) || device.Catalog.FindBlock(tag) != null) return null;
            var dot = item.IndexOf('.');
            return dot < 0 ? (item, null) : (item.Substring(0, dot), item.Substring(dot + 1));
        }

        /// <summary>
        /// 여러 장치를 띄웠는데 device를 적지 않은 기대·단계의 장치: 이름 앞에 적은 장치(<c>UNLOADER.블록.항목</c>), 아니면 적은 이름이 모두 있는 하나뿐인 장치.
        /// 정할 수 없으면 적은 그대로(없음) 둔다: <see cref="FindDevice"/>가 어디에 적는지 알린다.
        /// </summary>
        private string? DeviceOf(string? name, string where, params (string? Text, bool Writes)[] texts)
        {
            var running = _host.Devices.Where(d => d.Device != null).Select(d => d.Device!).ToList();
            if (!string.IsNullOrWhiteSpace(name) || running.Count < 2) return name;
            var names = new List<(string Tag, string? Item)>();
            TagRename collect = (tag, item) =>
            {
                if (!ValueTemplate.IsVariable(tag) && !NameTemplate.HasVariables(tag)) names.Add((tag, item));
                return (tag, item);
            };
            foreach (var (text, writes) in texts.Where(t => !string.IsNullOrWhiteSpace(t.Text)))
                _ = writes ? WriteList.Rewrite(text!, null, collect) : ConditionList.Rewrite(text!, collect);
            if (names.Count == 0) return name;

            var written = running.Where(d => names.Any(n => WithoutDevice(n.Tag, n.Item, d) != null)).ToList();
            if (written.Count > 0) return written.Count == 1 ? written[0].Name : name;

            var having = running.Where(d => names.All(n => n.Item is null
                ? d.Catalog.FindBlock(n.Tag) != null || d.Catalog.Blocks.Any(b => b.FindItem(n.Tag) != null)
                : d.Catalog.FindBlock(n.Tag)?.FindItem(n.Item) != null)).ToList();
            if (having.Count != 1) return name;
            Note(having[0].Name, where + ": device를 적지 않아 " + having[0].Name + "로 읽었다(적은 이름이 모두 있는 장치가 하나다).");
            return having[0].Name;
        }

        private PlcDevice? FindDevice(string? name, string where, List<string> problems)
        {
            var running = _host.Devices.Where(d => d.Device != null).ToList();
            var names = string.Join(", ", running.Select(d => d.Name));
            if (string.IsNullOrWhiteSpace(name))
            {
                if (running.Count == 1) return running[0].Device;

                // 어디에 어떻게 적는지까지 알린다. "device를 적어야 한다"만 보고 작은 모델은 이름마다 앞에 붙였다. 한 줄이면 다 풀리니 한 번만 알린다.
                var howTo = ": 어느 장치인지 적지 않았다. 파일 맨 위(name 아래)에 한 줄을 넣는다: device: 장치이름 (띄운 장치 " + names +
                            " 가운데 하나). 모든 기대와 client 단계에 쓰이고, 다른 장치를 보는 기대나 단계에는 그 안에 device를 따로 적는다.";
                if (!problems.Any(p => p.EndsWith(howTo, StringComparison.Ordinal))) problems.Add(where + howTo);
                return null;
            }

            var found = running.FirstOrDefault(d => string.Equals(d.Name, name!.Trim(), StringComparison.OrdinalIgnoreCase));
            if (found is null) problems.Add(where + ": 띄운 장치 중에 '" + name!.Trim() + "'가 없다. 띄운 장치: " + names + ".");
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
            private readonly bool _strict;
            private readonly bool _nobodyWrites;
            private bool _lastWhen;
            private bool _thenBefore;
            private int _held;
            private int _occurred;
            private int _passed;
            private int _neverHits;
            private DateTimeOffset? _settledAt;

            /// <param name="nobodyWrites">기대 파일에 client도 run도 없다: 붙은 클라이언트가 없으면 when이 참이 될 일이 없다.</param>
            public Tracker(Expectation spec, PlcDevice device, DateTimeOffset startedAt, bool strict, bool nobodyWrites)
            {
                _strict = strict;
                _nobodyWrites = nobodyWrites;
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
                        var pending = new Pending(now, now + Spec.WithinValue, Expand(_then));
                        _pending.Add(pending);
                        _log.Add(Clock(now) + " when 참(" + _occurred + "번째): " + whenText);
                        if (_thenBefore && Holds(pending.Then)) _held++;
                    }

                    // when이 아직 거짓일 때 then이 이미 참인지 봐 둔다(when이 참이 되는 순간과 견준다).
                    if (!whenNow) _thenBefore = Holds(Expand(_then, false));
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
                    Fail(endedAt, "when이 " + Spec.CountValue + "번 참이 돼야 하는데 " + _occurred + "번이었다." +
                                  (_nobodyWrites && _occurred == 0
                                      ? " 이 기대 파일에는 클라이언트처럼 쓰는 client 단계가 없다. 시험이 신호를 쓰게 하려면 expectations 옆에 적는다: client: [ { device: " +
                                        Device.Name + ", write: \"" + Spec.When + "\" } ]"
                                      : string.Empty));
                if (Spec.Kind == ExpectationKind.Never && _neverHits > 1) _failures[0] += " (모두 " + _neverHits + "번)";
                // 매번 then이 when보다 먼저 참이었으면 장치가 답하지 않아도 통과한다. 틀린 신호를 보는 기대가 흔히 이렇다.
                var note = _failures.Count == 0 && _occurred > 0 && _held == _occurred
                    ? "then이 when보다 먼저 참이었다(장치가 답하지 않아도 통과한다. 장치가 바꾸는 값을 보는지 확인한다)"
                    : null;
                if (note != null && _strict)
                {
                    Fail(endedAt, note);
                    note = null;
                }

                var elapsed = (_settledAt ?? endedAt) - _startedAt;
                return new ExpectationResult(Spec.DisplayName, Device.Name, Spec.Kind, _failures.Count == 0, _occurred, _passed, elapsed, _failures.ToList(), _log.ToList(), note);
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

            private IReadOnlyList<TagCondition> Expand(IReadOnlyList<TagCondition> conditions, bool log = true)
            {
                try
                {
                    return ConditionList.Expand(conditions, Device);
                }
                catch (Exception ex) when (ex is FormatException || ex is KeyNotFoundException || ex is InvalidOperationException)
                {
                    if (log) _log.Add("자리표시를 바꾸지 못했다: " + ex.Message);
                    return conditions;
                }
            }

            /// <summary>조건이 지금 참인지만 본다. 읽지 못하면 거짓(<see cref="Safe"/>와 달리 실패로 남기지 않는다).</summary>
            private bool Holds(IReadOnlyList<TagCondition> conditions)
            {
                try
                {
                    return ConditionList.Evaluate(conditions, Spec.Match, Device).Result;
                }
                catch (Exception ex) when (ex is FormatException || ex is KeyNotFoundException || ex is InvalidOperationException || ex is ArgumentException)
                {
                    return false;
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
            IReadOnlyList<string> failures, IReadOnlyList<string> log, string? note = null)
        {
            Note = note;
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

        /// <summary>when이 참이 된 횟수(Eventually는 1, Never는 0, Client는 단계 수).</summary>
        public int Occurred { get; }

        /// <summary>then이 제때 참이 된 횟수(Client는 끝낸 단계 수).</summary>
        public int Satisfied { get; }

        /// <summary>시작부터 정해질 때까지(정해지지 않았으면 끝날 때까지).</summary>
        public TimeSpan Elapsed { get; }

        public IReadOnlyList<string> Failures { get; }

        /// <summary>일어난 일(시각 순).</summary>
        public IReadOnlyList<string> Log { get; }

        /// <summary>통과했지만 살펴볼 것(then이 when보다 먼저 참이었다). 없으면 null.</summary>
        public string? Note { get; }

        /// <summary>한 줄 요약. 예: "통과: REQ 뒤 3초 안에 REPLY 1 (1/1)".</summary>
        public string Summary => (Passed ? "통과" : "실패") + ": " + Name +
                                 (Kind == ExpectationKind.Never ? string.Empty : " (" + Satisfied + "/" + Occurred + ")") +
                                 (Passed ? Note is null ? string.Empty : " — " + Note : " — " + Failures[0]);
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
