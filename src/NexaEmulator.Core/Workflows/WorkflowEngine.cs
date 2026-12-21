using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NexaFramework.Workflow.Compilation;
using NexaFramework.Workflow.Runtime;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaLogic.Plc.Simulator;

namespace NexaEmulator.Workflows
{
    /// <summary>폴더의 워크플로우 파일 하나와 그 실행 상태.</summary>
    public sealed class WorkflowEntry
    {
        private readonly object _runGate = new object();
        private readonly CancellationTokenSource _removed = new CancellationTokenSource();
        private bool _running;
        private string? _pendingReason;
        private volatile bool _paused;

        internal WorkflowEntry(string filePath, WorkflowModel? model, CompiledWorkflow? compiled, IReadOnlyList<string> errors, IReadOnlyList<string> warnings)
        {
            FilePath = filePath;
            Model = model;
            Compiled = compiled;
            Errors = errors;
            Warnings = warnings;
        }

        public string FilePath { get; }

        /// <summary>파일을 읽지 못했으면 null.</summary>
        public WorkflowModel? Model { get; }

        /// <summary>컴파일에 실패했으면 null(실행하지 않는다).</summary>
        public CompiledWorkflow? Compiled { get; }

        public IReadOnlyList<string> Errors { get; }

        /// <summary>장치에 없는 태그·항목 등. 실행은 막지 않는다.</summary>
        public IReadOnlyList<string> Warnings { get; }

        public string Id => Model?.Id ?? Path.GetFileNameWithoutExtension(FilePath);

        public string Name => Model?.Name ?? Path.GetFileName(FilePath);

        public TriggerSpec Trigger => Model?.Trigger ?? new TriggerSpec();

        public bool IsRunnable => Compiled != null;

        public bool IsRunning
        {
            get { lock (_runGate) return _running; }
        }

        /// <summary>실행 중에 와서, 앞 실행이 끝나면 이어서 실행할 트리거가 있는지.</summary>
        public bool HasPendingRun
        {
            get { lock (_runGate) return _pendingReason != null; }
        }

        /// <summary>워크플로우를 지웠다. 돌고 있던 실행은 취소되고, 다시 실행하지 않는다.</summary>
        public bool IsRemoved => _removed.IsCancellationRequested;

        internal CancellationToken RemovedToken => _removed.Token;

        /// <summary>정지했다: 자동 실행(시작·쓰기·간격 트리거)을 하지 않는다. 화면에서 하는 실행은 된다.</summary>
        public bool IsPaused
        {
            get => _paused;
            internal set => _paused = value;
        }

        internal void MarkRemoved()
        {
            ClearPending();
            _removed.Cancel();
        }

        private readonly object _conditionGate = new object();
        private bool _lastCondition;

        /// <summary>
        /// Write 트리거 조건을 다시 보고, 거짓→참으로 바뀌었는지 돌려준다(그때만 실행한다).
        /// 평가와 상태 바꾸기를 한 잠금 안에서 해서, 쓰기 둘이 겹쳐도 한 번 오른 것을 두 번 세거나 놓치지 않는다.
        /// </summary>
        internal bool ObserveCondition(Func<bool> evaluate)
        {
            lock (_conditionGate)
            {
                var now = evaluate();
                var rose = now && !_lastCondition;
                _lastCondition = now;
                return rose;
            }
        }

        /// <summary>지금 조건 값을 기준으로 잡는다(시작·재개·다시 읽기 때). 이미 참이면 다음에 거짓→참이 될 때까지 실행하지 않는다.</summary>
        internal void ResetCondition(Func<bool> evaluate)
        {
            lock (_conditionGate) _lastCondition = evaluate();
        }

        internal Timer? IntervalTimer { get; set; }

        /// <summary>실행을 시작한다. 이미 돌고 있으면 <paramref name="queue"/>에 따라 기억해 두거나 건너뛴다.</summary>
        internal RunAdmission Admit(string reason, bool queue)
        {
            lock (_runGate)
            {
                if (!_running)
                {
                    _running = true;
                    return RunAdmission.Started;
                }

                if (!queue) return RunAdmission.Skipped;
                if (_pendingReason != null) return RunAdmission.Merged;
                _pendingReason = reason;
                return RunAdmission.Queued;
            }
        }

        /// <summary>
        /// 실행 하나가 끝났다. 기억해 둔 트리거가 있으면 실행 중 상태를 그대로 두고 그 이유를 돌려준다(이어서 실행한다).
        /// 없으면 실행 중 상태를 풀고 null을 돌려준다.
        /// </summary>
        internal string? EndRunOrTakePending()
        {
            lock (_runGate)
            {
                var next = _pendingReason;
                _pendingReason = null;
                if (next is null) _running = false;
                return next;
            }
        }

        /// <summary>기억해 둔 트리거를 버린다(엔진이 멈추거나 워크플로우를 다시 읽을 때).</summary>
        internal void ClearPending()
        {
            lock (_runGate) _pendingReason = null;
        }

        public override string ToString() => Name;
    }

    internal enum RunAdmission
    {
        Started,
        Skipped,
        Queued,
        Merged,
    }

    /// <summary>실행 하나의 결과.</summary>
    public sealed class RunSummary
    {
        public RunSummary(int runId, WorkflowRunStatus status, string? fault)
        {
            RunId = runId;
            Status = status;
            Fault = fault;
        }

        public int RunId { get; }

        public WorkflowRunStatus Status { get; }

        public string? Fault { get; }
    }

    /// <summary>
    /// 장치 하나의 워크플로우를 읽고, 트리거(시작·클라이언트 쓰기·간격)에 따라 실행한다.
    /// NexaFramework.Workflow는 그래프를 한 번 실행하고 끝나므로, 이 엔진이 상주하며 트리거마다 실행 하나를 시작한다.
    /// 같은 워크플로우는 동시에 하나만 돈다. 실행 중에 온 트리거는 기본으로 기록만 남기고 건너뛴다.
    /// 트리거에 "실행 중이면 끝난 뒤 이어서 실행"(whileRunning: queue)을 켜면 기억했다가 앞 실행이 끝난 뒤 한 번 더 실행한다.
    /// 그동안 여러 번 와도 한 번으로 합친다. 서로 다른 워크플로우는 동시에 돈다.
    /// </summary>
    public sealed partial class WorkflowEngine : IDisposable
    {
        private static int _lastRunId;
        private readonly object _gate = new object();
        private List<WorkflowEntry> _entries = new List<WorkflowEntry>();

        // 실행 중인 항목과 그 실행을 멈추는 것. 다시 읽은 뒤에도 앞 판으로 돌고 있는 실행을 지우거나 정지할 때 찾는다.
        private readonly Dictionary<WorkflowEntry, CancellationTokenSource> _active = new Dictionary<WorkflowEntry, CancellationTokenSource>();

        // 정지한 워크플로우 파일(전체 경로). 다시 읽어도 남는다.
        private readonly HashSet<string> _paused = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private CancellationTokenSource _stopping = new CancellationTokenSource();
        private bool _started;

        // 돌고 있는 실행 수와, 0이 되면 알릴 곳(StopAsync가 기다린다). 둘 다 _gate 안에서 만진다.
        private int _runCount;
        private TaskCompletionSource<bool>? _idle;

        public WorkflowEngine(PlcDevice device, string folder)
        {
            Device = device ?? throw new ArgumentNullException(nameof(device));
            Folder = folder ?? throw new ArgumentNullException(nameof(folder));
        }

        public PlcDevice Device { get; }

        public string Folder { get; }

        public IReadOnlyList<WorkflowEntry> Workflows
        {
            get { lock (_gate) return _entries.ToList(); }
        }

        /// <summary>진행 기록. 실행 스레드에서 불린다. 처리기 예외는 무시된다.</summary>
        public event EventHandler<RunEvent>? Progress;

        /// <summary>워크플로우 목록을 다시 읽었다.</summary>
        public event EventHandler? WorkflowsChanged;

        /// <summary>폴더의 *.workflow를 다시 읽고 컴파일한다. 시작한 상태면 트리거도 다시 건다.</summary>
        public void Reload()
        {
            // 읽기 전에 적어 둔다. 읽는 사이에 바뀐 파일은 다음 검사에서 다르게 보여 다시 읽힌다.
            var stamps = Stamp(Folder);
            var entries = new List<WorkflowEntry>();
            if (Directory.Exists(Folder))
            {
                foreach (var path in Directory.GetFiles(Folder, "*.workflow").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                    entries.Add(LoadEntry(path));
            }

            lock (_gate)
            {
                StopTimers(_entries);
                foreach (var old in _entries) old.ClearPending();
                foreach (var entry in entries) entry.IsPaused = _paused.Contains(FullPath(entry.FilePath));
                _entries = entries;
                _stamps = stamps;
                if (_started)
                {
                    InitializeConditionStates(entries);
                    StartTimers(entries);
                }
            }

            WorkflowsChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// 워크플로우 파일을 지운다. 지운 뒤에 그 워크플로우의 트리거를 풀고, 돌고 있는 실행(저장 전 판으로 돌고 있는 것 포함)을
        /// 취소하고, 이어서 실행하려고 기억해 둔 트리거도 버린 다음 목록을 다시 읽는다.
        /// 파일 지우기는 <paramref name="deleteFile"/>에 맡긴다(화면은 휴지통으로 옮긴다). 없으면 영구히 지운다.
        /// 파일을 지우지 못하면 예외가 그대로 나가고 아무것도 바뀌지 않는다.
        /// </summary>
        public void Delete(string filePath, Action<string>? deleteFile = null)
        {
            if (filePath is null) throw new ArgumentNullException(nameof(filePath));
            var full = Path.GetFullPath(filePath);
            (deleteFile ?? File.Delete)(full);

            List<WorkflowEntry> removed;
            lock (_gate)
            {
                removed = Matching(full).ToList();
                StopTimers(removed);
                _paused.Remove(full);
            }

            foreach (var entry in removed) entry.MarkRemoved();
            Reload();
        }

        /// <summary>
        /// 워크플로우를 정지한다. 돌고 있는 실행(저장 전 판으로 도는 것 포함)을 취소하고, 이어서 실행하려고 기억한 트리거를 버리고,
        /// 자동 실행(시작·쓰기·간격 트리거)을 멈춘다. 화면에서 하는 실행은 된다. <see cref="Resume"/>으로 다시 켠다.
        /// 정지한 것은 목록을 다시 읽어도 남고, 엔진을 새로 만들면(설정을 다시 읽으면) 풀린다.
        /// </summary>
        public void Pause(string filePath)
        {
            if (filePath is null) throw new ArgumentNullException(nameof(filePath));
            var full = FullPath(filePath);
            List<WorkflowEntry> entries;
            List<CancellationTokenSource> runs;
            lock (_gate)
            {
                _paused.Add(full);
                entries = _entries.Where(e => SamePath(e.FilePath, full)).ToList();
                foreach (var entry in entries) entry.IsPaused = true;
                foreach (var entry in Matching(full)) entry.ClearPending();
                runs = _active.Where(p => SamePath(p.Key.FilePath, full)).Select(p => p.Value).ToList();
            }

            // 취소는 잠금 밖에서 한다(취소에 걸린 콜백이 바로 돌 수 있다). 그 사이 끝난 실행은 이미 정리됐을 수 있다.
            foreach (var run in runs) TryCancel(run);
            foreach (var entry in entries)
                Notice(entry, "정지", "자동 실행을 멈췄다" + (runs.Count > 0 ? "(돌고 있던 실행은 취소했다)" : string.Empty) + ". 재개하면 다시 켠다.");
        }

        /// <summary>정지한 워크플로우의 자동 실행을 다시 켠다. 정지한 동안 들어온 트리거는 실행하지 않는다.</summary>
        public void Resume(string filePath)
        {
            if (filePath is null) throw new ArgumentNullException(nameof(filePath));
            var full = FullPath(filePath);
            List<WorkflowEntry> entries;
            lock (_gate)
            {
                if (!_paused.Remove(full)) return;
                entries = _entries.Where(e => SamePath(e.FilePath, full)).ToList();
                foreach (var entry in entries) entry.IsPaused = false;
                if (_started) InitializeConditionStates(entries);
            }

            foreach (var entry in entries) Notice(entry, "재개", "자동 실행을 다시 켰다.");
        }

        /// <summary>트리거를 건다. 시작 트리거 워크플로우는 바로 실행한다.</summary>
        public void Start()
        {
            List<WorkflowEntry> startup;
            lock (_gate)
            {
                if (_started) return;
                _started = true;
                if (_stopping.IsCancellationRequested)
                {
                    // 앞 판의 실행이 모두 끝났으면 버리는 것을 정리한다. 남아 있으면 그 실행이 아직 쓰고 있을 수 있어 둔다.
                    if (_runCount == 0) _stopping.Dispose();
                    _stopping = new CancellationTokenSource();
                }

                Device.BlockWritten += OnBlockWritten;
                InitializeConditionStates(_entries);
                StartTimers(_entries);
                startup = _entries.Where(e => e.Trigger.Kind == TriggerKind.Startup && !e.IsPaused).ToList();
            }

            StartWatching();
            foreach (var entry in startup) Dispatch(entry, "시작 트리거");
        }

        /// <summary>트리거를 풀고 돌고 있는 실행을 취소한다. 취소된 실행이 끝나기를 기다리지는 않는다(<see cref="StopAsync"/>).</summary>
        public void Stop()
        {
            CancellationTokenSource stopping;
            lock (_gate)
            {
                if (!_started) return;
                _started = false;
                Device.BlockWritten -= OnBlockWritten;
                StopTimers(_entries);
                foreach (var entry in _entries) entry.ClearPending();
                stopping = _stopping;
            }

            // 취소는 잠금 밖에서 한다(취소에 걸린 콜백이 바로 돌 수 있다).
            stopping.Cancel();
            StopWatching();
        }

        /// <summary>
        /// 트리거를 풀고 돌고 있는 실행을 취소한 뒤, 실행이 모두 끝나기를 <paramref name="timeout"/>까지 기다린다.
        /// 장치를 닫기 전에 불러, 돌던 노드가 닫힌 장치를 만지다 실패로 남지 않게 한다. 시간 안에 끝났으면 true.
        /// </summary>
        public async Task<bool> StopAsync(TimeSpan timeout)
        {
            Stop();
            Task idle;
            lock (_gate)
            {
                if (_runCount == 0) return true;
                _idle ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                idle = _idle.Task;
            }

            return await Task.WhenAny(idle, Task.Delay(timeout)).ConfigureAwait(false) == idle;
        }

        /// <summary>돌고 있는 실행 수.</summary>
        public int RunningCount
        {
            get { lock (_gate) return _runCount; }
        }

        /// <summary>
        /// 워크플로우를 한 번 실행한다. 컴파일에 실패했거나 이미 돌고 있으면 null을 돌려준다.
        /// 이미 돌고 있을 때 트리거가 "실행 중이면 이어서 실행"이면 기억해 두고, 앞 실행이 끝난 뒤 따로 실행한다.
        /// 그 결과는 진행 기록에만 남는다.
        /// </summary>
        public Task<RunSummary?> RunAsync(WorkflowEntry entry, string reason)
        {
            if (entry is null) throw new ArgumentNullException(nameof(entry));
            return RunAsync(entry, reason, automatic: false);
        }

        /// <param name="automatic">
        /// 자동 트리거(시작·쓰기·간격)로 왔다. 엔진이 멈췄거나, 정지했거나, 다시 읽어 바뀐 판이면 조용히 건너뛴다.
        /// 이 확인과 실행 등록은 한 잠금 안에서 한다: 그 사이에 정지·멈춤이 끼면 등록 전인 실행을 취소하지 못하고 놓친다.
        /// </param>
        private async Task<RunSummary?> RunAsync(WorkflowEntry entry, string reason, bool automatic)
        {
            if (entry.IsRemoved) return null;
            if (entry.Compiled is null)
            {
                Notice(entry, "건너뜀", reason + ": 컴파일 오류가 있어 실행하지 않는다. " + string.Join(" / ", entry.Errors));
                return null;
            }

            RunAdmission admission;
            RunSlot? slot = null;
            lock (_gate)
            {
                if (automatic && (!_started || entry.IsPaused || entry.IsRemoved || !_entries.Contains(entry))) return null;
                admission = entry.Admit(reason, entry.Trigger.QueuesWhileRunning);
                if (admission == RunAdmission.Started) slot = Register(entry);
            }

            switch (admission)
            {
                case RunAdmission.Started:
                    return await RunAdmittedAsync(entry, reason, slot!).ConfigureAwait(false);
                case RunAdmission.Queued:
                    Notice(entry, "예약", reason + ": 앞 실행이 끝나면 이어서 실행한다.");
                    return null;
                case RunAdmission.Merged:
                    Notice(entry, "예약", reason + ": 이어서 실행할 트리거가 이미 있어 하나로 합친다.");
                    return null;
                default:
                    Notice(entry, "건너뜀", reason + ": 앞 실행이 아직 돌고 있다.");
                    return null;
            }
        }

        /// <summary>돌고 있는 실행으로 올린다(정지·멈춤이 취소할 수 있게). 잠금 안에서 부른다.</summary>
        private RunSlot Register(WorkflowEntry entry)
        {
            var slot = new RunSlot(new CancellationTokenSource(), _stopping.Token);
            _active[entry] = slot.Cancel;
            _runCount++;
            return slot;
        }

        /// <summary>실행 중 상태를 잡고 등록한 뒤에 부른다. 끝나면 기억해 둔 트리거를 이어서 실행하거나, 실행 중 상태를 푼다.</summary>
        private async Task<RunSummary> RunAdmittedAsync(WorkflowEntry entry, string reason, RunSlot slot)
        {
            try
            {
                return await RunOnceAsync(entry, reason, slot).ConfigureAwait(false);
            }
            finally
            {
                // 기억한 트리거를 꺼내 다음 실행을 등록하는 것도 한 잠금 안에서 한다. 정지는 같은 잠금 안에서 기억한 것을 버리므로 둘이 엇갈리지 않는다.
                string? next;
                RunSlot? nextSlot = null;
                lock (_gate)
                {
                    next = entry.EndRunOrTakePending();

                    // 지운 워크플로우는 이어서 실행하지 않는다. 기억한 트리거는 지울 때 버렸으니 다시 부르면 실행 중 상태가 풀린다.
                    if (next != null && entry.IsRemoved) next = entry.EndRunOrTakePending();
                    if (next != null) nextSlot = Register(entry);
                }

                if (next != null) _ = Task.Run(() => RunAdmittedAsync(entry, next + " (앞 실행 중에 와서 이어서 실행)", nextSlot!));
            }
        }

        private async Task<RunSummary> RunOnceAsync(WorkflowEntry entry, string reason, RunSlot slot)
        {
            using var cancel = slot.Cancel;
            var stopping = slot.Stopping;
            try
            {
                var runId = Interlocked.Increment(ref _lastRunId);
                var run = new RunContext(runId, entry.Id, entry.Name, Device, Emit, call: CallAsync, steps: new RunSteps(MaxRunSteps));
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(stopping, entry.RemovedToken, cancel.Token);
                var token = linked.Token;
                try
                {
                    run.Emit(RunEventKind.RunStarted, null, null, reason);
                    var runner = new WorkflowRunner(new EmulatorScopeFactory(run));
                    var result = await runner.RunAsync(entry.Compiled!, new WorkflowRunnerOptions(), token).ConfigureAwait(false);
                    var fault = result.Fault is null ? null : result.Fault.Message + (result.Fault.NodeId is null ? string.Empty : " (" + result.Fault.NodeId + ")");

                    // 실행기는 취소를 예외 대신 Canceled 결과로 돌려주기도 한다. 그때도 왜 멈췄는지 남긴다.
                    if (fault is null && result.Status == WorkflowRunStatus.Canceled) fault = CancelReason(entry, stopping, cancel);
                    run.Emit(RunEventKind.RunFinished, null, result.Status.ToString(), fault ?? string.Empty);
                    return new RunSummary(runId, result.Status, fault);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    var why = CancelReason(entry, stopping, cancel) ?? "취소했다.";
                    run.Emit(RunEventKind.RunFinished, null, WorkflowRunStatus.Canceled.ToString(), why);
                    return new RunSummary(runId, WorkflowRunStatus.Canceled, why);
                }
                catch (Exception ex)
                {
                    run.Emit(RunEventKind.RunFinished, null, WorkflowRunStatus.Faulted.ToString(), ex.Message);
                    return new RunSummary(runId, WorkflowRunStatus.Faulted, ex.Message);
                }
            }
            finally
            {
                lock (_gate)
                {
                    _active.Remove(entry);
                    if (--_runCount == 0 && _idle != null)
                    {
                        _idle.TrySetResult(true);
                        _idle = null;
                    }
                }
            }
        }

        /// <summary>등록한 실행 하나: 정지가 취소하는 것과, 등록할 때의 엔진 멈춤 토큰.</summary>
        private sealed class RunSlot
        {
            public RunSlot(CancellationTokenSource cancel, CancellationToken stopping)
            {
                Cancel = cancel;
                Stopping = stopping;
            }

            public CancellationTokenSource Cancel { get; }

            public CancellationToken Stopping { get; }
        }

        private static void TryCancel(CancellationTokenSource source)
        {
            try
            {
                source.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // 실행이 그 사이 끝나 정리했다. 멈출 것이 없다.
            }
        }

        /// <summary>
        /// 자동 트리거(시작·쓰기·간격)로 실행 하나를 시작한다. 실행은 스레드 풀에서 돈다:
        /// 쓰기 트리거는 클라이언트 쓰기를 처리하는 스레드에서 오므로, 거기서 돌리면 클라이언트 쓰기 응답이 늦어지고
        /// 답장 쓰기가 쓰기 응답보다 먼저 메모리에 들어간다(실제 PLC와 순서가 달라진다).
        /// 출발 전에 엔진이 멈췄거나, 정지했거나, 다시 읽어 바뀐 판이면 실행하지 않는다.
        /// </summary>
        private void Dispatch(WorkflowEntry entry, string reason) => _ = Task.Run(() => RunAsync(entry, reason, automatic: true));

        /// <summary>flow.call·flow.repeat가 부를 수 있는 깊이.</summary>
        public const int MaxCallDepth = 8;

        /// <summary><see cref="MaxRunSteps"/>의 기본값.</summary>
        public const int DefaultMaxRunSteps = 500000;

        /// <summary>실행 하나가 돌릴 수 있는 노드 수(부른 워크플로우 포함). 넘으면 실행이 실패한다.</summary>
        public int MaxRunSteps { get; set; } = DefaultMaxRunSteps;

        /// <summary>
        /// 노드(flow.call·flow.repeat)가 다른 워크플로우를 부른다. 부른 쪽 실행 안에서 돌고(트리거의 실행 중·정지 상태와 관계없다),
        /// 변수를 같이 쓰고, 부른 쪽이 취소되면 같이 취소된다. 진행 기록에는 따로 실행 번호를 받아 "호출"로 남는다.
        /// </summary>
        private async Task<RunSummary> CallAsync(string workflow, RunContext caller, CancellationToken token)
        {
            var key = workflow.Trim();
            WorkflowEntry? entry;
            lock (_gate)
            {
                entry = _entries.FirstOrDefault(w => string.Equals(w.Id, key, StringComparison.OrdinalIgnoreCase))
                        ?? _entries.FirstOrDefault(w => string.Equals(w.Name, key, StringComparison.OrdinalIgnoreCase));
            }

            if (entry is null) throw new InvalidOperationException("부를 워크플로우 '" + key + "'가 없다(id나 이름).");
            if (entry.Compiled is null) throw new InvalidOperationException("부를 워크플로우 " + entry.Name + "에 컴파일 오류가 있다: " + string.Join(" / ", entry.Errors));
            if (caller.Depth + 1 > MaxCallDepth)
                throw new InvalidOperationException("호출이 " + MaxCallDepth + "단계를 넘었다(" + caller.WorkflowName + " → " + entry.Name + "). 서로 부르고 있는지 본다.");

            var run = new RunContext(Interlocked.Increment(ref _lastRunId), entry.Id, entry.Name, Device, Emit, caller.Variables, caller.Depth + 1, CallAsync, caller.Steps);
            run.Emit(RunEventKind.RunStarted, null, null, "호출: " + caller.WorkflowName + " #" + caller.RunId.ToString(CultureInfo.InvariantCulture));
            try
            {
                var runner = new WorkflowRunner(new EmulatorScopeFactory(run));
                var result = await runner.RunAsync(entry.Compiled, new WorkflowRunnerOptions(), token).ConfigureAwait(false);
                var fault = result.Fault is null ? null : result.Fault.Message + (result.Fault.NodeId is null ? string.Empty : " (" + result.Fault.NodeId + ")");
                if (fault is null && result.Status == WorkflowRunStatus.Canceled) fault = "부른 쪽 실행이 멈췄다.";
                run.Emit(RunEventKind.RunFinished, null, result.Status.ToString(), fault ?? string.Empty);

                // 단계 상한을 넘었으면 부른 쪽도 failed 포트로 이어 가지 않고 실패한다(맨 위 실행까지 멈춘다).
                run.Steps.ThrowIfExceeded();
                return new RunSummary(run.RunId, result.Status, fault);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                run.Emit(RunEventKind.RunFinished, null, WorkflowRunStatus.Canceled.ToString(), "부른 쪽 실행이 멈췄다.");
                throw;
            }
        }

        private static string? CancelReason(WorkflowEntry entry, CancellationToken stopping, CancellationTokenSource cancel) =>
            entry.IsRemoved ? "워크플로우를 지웠다." :
            cancel.IsCancellationRequested ? "정지했다." :
            stopping.IsCancellationRequested ? "엔진이 멈췄다." : null;

        private static string FullPath(string path) => Path.GetFullPath(path);

        private static bool SamePath(string path, string full) => string.Equals(FullPath(path), full, StringComparison.OrdinalIgnoreCase);

        /// <summary>그 파일의 지금 항목과, 앞 판으로 아직 돌고 있는 항목. 잠금 안에서 부른다.</summary>
        private IEnumerable<WorkflowEntry> Matching(string full) =>
            _entries.Concat(_active.Keys).Where(e => SamePath(e.FilePath, full)).Distinct();

        private void Notice(WorkflowEntry entry, string title, string message)
        {
            var run = new RunContext(Interlocked.Increment(ref _lastRunId), entry.Id, entry.Name, Device, Emit);
            run.Emit(RunEventKind.Notice, null, title, message);
        }

        /// <summary>트리거를 풀고 실행을 취소한다. 실행이 끝나기를 기다리려면 먼저 <see cref="StopAsync"/>를 부른다.</summary>
        public void Dispose()
        {
            Stop();
            lock (_gate) StopTimers(_entries);
        }

        private WorkflowEntry LoadEntry(string path)
        {
            WorkflowModel model;
            try
            {
                model = WorkflowModel.Load(path);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                return new WorkflowEntry(path, null, null, new[] { ex.Message }, Array.Empty<string>());
            }

            var (compiled, errors) = model.Compile();
            return new WorkflowEntry(path, model, compiled, errors, model.CheckTags(Device.Catalog));
        }

        /// <summary>
        /// 블록에 값이 쓰였다. 쓴 쪽 스레드(클라이언트 쓰기면 그 통신 스레드)에서 불린다.
        /// 잠금 안에서는 대상 목록만 복사하고, 조건은 잠금 밖에서 본 뒤, 실행은 스레드 풀로 넘긴다(<see cref="Dispatch"/>).
        /// 조건은 여기서 바로 본다: 이 쓰기 직후의 값으로 거짓→참을 가려야 다음 쓰기에 덮이지 않는다.
        /// </summary>
        private void OnBlockWritten(object? sender, BlockWrittenEventArgs e)
        {
            List<WorkflowEntry> targets;
            lock (_gate)
            {
                if (!_started) return;
                targets = _entries.Where(entry => entry.Trigger.Kind == TriggerKind.Write && entry.Compiled != null && Watches(entry.Trigger, e.Block)).ToList();
            }

            foreach (var entry in targets)
            {
                var trigger = entry.Trigger;
                if (!entry.ObserveCondition(() => Evaluate(entry))) continue;
                if (entry.IsPaused || !(trigger.AnySource || e.Source == McWriteSource.Client)) continue;
                Dispatch(entry, "트리거: " + trigger.Describe());
            }
        }

        private void InitializeConditionStates(IEnumerable<WorkflowEntry> entries)
        {
            foreach (var entry in entries.Where(e => e.Trigger.Kind == TriggerKind.Write)) entry.ResetCondition(() => Evaluate(entry));
        }

        /// <summary>쓰기 트리거가 이 블록을 보는지: 첫 조건의 블록이나 함께 볼 조건의 블록.</summary>
        private bool Watches(TriggerSpec trigger, PlcBlock block)
        {
            if (ReferenceEquals(Device.Catalog.FindBlock(trigger.Tag), block)) return true;
            try
            {
                return trigger.AlsoConditions.Any(c => ReferenceEquals(Device.Catalog.FindBlock(c.Tag), block));
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private bool Evaluate(WorkflowEntry entry)
        {
            var trigger = entry.Trigger;
            try
            {
                var also = trigger.AlsoConditions;
                if (also.Count == 0) return Condition.Evaluate(Device.ReadItem(trigger.Tag ?? string.Empty, trigger.Item), trigger.Op, trigger.Value ?? string.Empty);
                var conditions = new List<TagCondition> { new TagCondition(trigger.Tag ?? string.Empty, trigger.Item, trigger.Op, trigger.Value ?? string.Empty) };
                conditions.AddRange(ConditionList.Expand(also, Device));
                return ConditionList.Evaluate(conditions, trigger.Match, Device).Result;
            }
            catch (Exception ex) when (ex is KeyNotFoundException || ex is FormatException || ex is ArgumentException)
            {
                return false;
            }
        }

        private void StartTimers(IEnumerable<WorkflowEntry> entries)
        {
            foreach (var entry in entries.Where(e => e.Trigger.Kind == TriggerKind.Interval && e.Compiled != null))
            {
                var interval = Math.Max(50, entry.Trigger.IntervalMs);
                var target = entry;
                // 타이머 콜백은 이미 스레드 풀에서 돈다. Timer.Dispose는 이미 출발한 콜백을 기다리지 않으므로,
                // 멈추거나 다시 읽은 뒤 늦게 온 콜백은 RunAsync(automatic)가 걸러 낸다.
                entry.IntervalTimer = new Timer(_ =>
                {
                    if (!target.IsRunning && !target.IsPaused) _ = RunAsync(target, "간격 트리거(" + interval + "ms)", automatic: true);
                }, null, interval, interval);
            }
        }

        private static void StopTimers(IEnumerable<WorkflowEntry> entries)
        {
            foreach (var entry in entries)
            {
                entry.IntervalTimer?.Dispose();
                entry.IntervalTimer = null;
            }
        }

        private void Emit(RunEvent e)
        {
            var handler = Progress;
            if (handler is null) return;
            foreach (var single in handler.GetInvocationList())
            {
                try
                {
                    ((EventHandler<RunEvent>)single)(this, e);
                }
                catch (Exception ex)
                {
                    // 기록 처리기의 예외가 실행을 멈추지 않게 한다. 흔적은 남긴다.
                    EmulatorLog.HandlerFailed("장치 " + Device.Name + " 진행 기록 처리기", ex);
                }
            }
        }
    }
}
