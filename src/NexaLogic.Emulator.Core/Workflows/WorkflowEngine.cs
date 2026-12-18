using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NexaFramework.Workflow.Compilation;
using NexaFramework.Workflow.Runtime;
using NexaLogic.Emulator.Runtime;
using NexaLogic.Plc.Simulator;

namespace NexaLogic.Emulator.Workflows
{
    /// <summary>폴더의 워크플로우 파일 하나와 그 실행 상태.</summary>
    public sealed class WorkflowEntry
    {
        private int _running;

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

        public bool IsRunning => Volatile.Read(ref _running) != 0;

        /// <summary>Write 트리거 조건이 마지막으로 참이었는지(거짓→참일 때만 실행한다).</summary>
        internal bool LastConditionState { get; set; }

        internal Timer? IntervalTimer { get; set; }

        internal bool TryBeginRun() => Interlocked.CompareExchange(ref _running, 1, 0) == 0;

        internal void EndRun() => Volatile.Write(ref _running, 0);

        public override string ToString() => Name;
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
    /// 같은 워크플로우는 동시에 하나만 돈다(실행 중에 온 트리거는 기록만 남기고 건너뛴다).
    /// </summary>
    public sealed class WorkflowEngine : IDisposable
    {
        private static int _lastRunId;
        private readonly object _gate = new object();
        private List<WorkflowEntry> _entries = new List<WorkflowEntry>();
        private CancellationTokenSource _stopping = new CancellationTokenSource();
        private bool _started;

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
            var entries = new List<WorkflowEntry>();
            if (Directory.Exists(Folder))
            {
                foreach (var path in Directory.GetFiles(Folder, "*.workflow").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                    entries.Add(LoadEntry(path));
            }

            lock (_gate)
            {
                StopTimers(_entries);
                _entries = entries;
                if (_started)
                {
                    InitializeConditionStates(entries);
                    StartTimers(entries);
                }
            }

            WorkflowsChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>트리거를 건다. 시작 트리거 워크플로우는 바로 실행한다.</summary>
        public void Start()
        {
            List<WorkflowEntry> startup;
            lock (_gate)
            {
                if (_started) return;
                _started = true;
                if (_stopping.IsCancellationRequested) _stopping = new CancellationTokenSource();
                Device.BlockWritten += OnBlockWritten;
                InitializeConditionStates(_entries);
                StartTimers(_entries);
                startup = _entries.Where(e => e.Trigger.Kind == TriggerKind.Startup).ToList();
            }

            foreach (var entry in startup) _ = RunAsync(entry, "시작 트리거");
        }

        /// <summary>트리거를 풀고 돌고 있는 실행을 취소한다.</summary>
        public void Stop()
        {
            lock (_gate)
            {
                if (!_started) return;
                _started = false;
                Device.BlockWritten -= OnBlockWritten;
                StopTimers(_entries);
                _stopping.Cancel();
            }
        }

        /// <summary>워크플로우를 한 번 실행한다. 이미 돌고 있거나 컴파일에 실패했으면 null.</summary>
        public async Task<RunSummary?> RunAsync(WorkflowEntry entry, string reason)
        {
            if (entry is null) throw new ArgumentNullException(nameof(entry));
            var runId = Interlocked.Increment(ref _lastRunId);
            var run = new RunContext(runId, entry.Id, entry.Name, Device, Emit);
            if (entry.Compiled is null)
            {
                run.Emit(RunEventKind.Notice, null, "건너뜀", reason + ": 컴파일 오류가 있어 실행하지 않는다. " + string.Join(" / ", entry.Errors));
                return null;
            }

            if (!entry.TryBeginRun())
            {
                run.Emit(RunEventKind.Notice, null, "건너뜀", reason + ": 앞 실행이 아직 돌고 있다.");
                return null;
            }

            CancellationToken token;
            lock (_gate) token = _stopping.Token;
            try
            {
                run.Emit(RunEventKind.RunStarted, null, null, reason);
                var runner = new WorkflowRunner(new EmulatorScopeFactory(run));
                var result = await runner.RunAsync(entry.Compiled, new WorkflowRunnerOptions(), token).ConfigureAwait(false);
                var fault = result.Fault is null ? null : result.Fault.Message + (result.Fault.NodeId is null ? string.Empty : " (" + result.Fault.NodeId + ")");
                run.Emit(RunEventKind.RunFinished, null, result.Status.ToString(), fault ?? string.Empty);
                return new RunSummary(runId, result.Status, fault);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                run.Emit(RunEventKind.RunFinished, null, WorkflowRunStatus.Canceled.ToString(), "엔진이 멈췄다.");
                return new RunSummary(runId, WorkflowRunStatus.Canceled, "엔진이 멈췄다.");
            }
            catch (Exception ex)
            {
                run.Emit(RunEventKind.RunFinished, null, WorkflowRunStatus.Faulted.ToString(), ex.Message);
                return new RunSummary(runId, WorkflowRunStatus.Faulted, ex.Message);
            }
            finally
            {
                entry.EndRun();
            }
        }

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

        private void OnBlockWritten(object? sender, BlockWrittenEventArgs e)
        {
            var fire = new List<WorkflowEntry>();
            lock (_gate)
            {
                if (!_started) return;
                foreach (var entry in _entries)
                {
                    var trigger = entry.Trigger;
                    if (trigger.Kind != TriggerKind.Write || entry.Compiled is null) continue;
                    var block = Device.Catalog.FindBlock(trigger.Tag);
                    if (!ReferenceEquals(block, e.Block)) continue;

                    var now = Evaluate(entry);
                    var before = entry.LastConditionState;
                    entry.LastConditionState = now;
                    if (now && !before && (trigger.AnySource || e.Source == McWriteSource.Client)) fire.Add(entry);
                }
            }

            foreach (var entry in fire) _ = RunAsync(entry, "트리거: " + entry.Trigger.Describe());
        }

        private void InitializeConditionStates(IEnumerable<WorkflowEntry> entries)
        {
            foreach (var entry in entries.Where(e => e.Trigger.Kind == TriggerKind.Write)) entry.LastConditionState = Evaluate(entry);
        }

        private bool Evaluate(WorkflowEntry entry)
        {
            var trigger = entry.Trigger;
            try
            {
                return Condition.Evaluate(Device.ReadItem(trigger.Tag ?? string.Empty, trigger.Item ?? string.Empty), trigger.Op, trigger.Value ?? string.Empty);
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
                entry.IntervalTimer = new Timer(_ =>
                {
                    if (!target.IsRunning) _ = RunAsync(target, "간격 트리거(" + interval + "ms)");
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
                catch (Exception)
                {
                    // 기록 처리기의 예외가 실행을 멈추지 않게 한다.
                }
            }
        }
    }
}
