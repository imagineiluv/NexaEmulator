using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NexaOps.Common;
using NexaSimulator.Runtime;
using NexaSimulator.Scenarios;
using NexaSimulator.Secs;

namespace NexaSimulator.Testing
{
    /// <summary>
    /// 기대 파일의 secs 단계를 띄운 연결에 차례로 한다(단계는 <see cref="StepSequence"/>가 돌린다).
    /// 한 단계가 실패하면 남은 단계는 하지 않는다. 마지막 단계가 끝나면 바로 끝난다.
    /// </summary>
    public sealed class ExpectationRunner : IDisposable
    {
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
            StepChecker.Check(_file.Secs, "secs 단계",
                (step, where) => FindLink(step.Link, where, problems) is { } link ? (link.Smd, "연결 " + link.Name + "의 SMD") : ((SmdFile, string)?)null,
                problem => problems.Add(problem.ToString()));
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

        /// <summary>secs 단계를 차례로 한다. 실패하면 이유를 남기고 멈춘다. 예외를 던지지 않는다.</summary>
        private async Task RunSecsAsync(CancellationToken stop)
        {
            var sequence = new StepSequence(_file.Secs, step => FindLink(step.Link, string.Empty, new List<string>())!, OnStep);
            // receive의 answer가 자동 응답보다 먼저 답하게 한다.
            foreach (var runtime in _host.Secs) runtime.Link?.Scenarios.Attach(sequence);
            try
            {
                await sequence.RunAsync(stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                SecsFail(sequence.Current?.Where + "을 하는 중에 끝났다(제한 시간이 지났거나 멈췄다).");
            }
            catch (Exception ex)
            {
                // 기대 시험 전체를 멈추지 않고 이 결과의 실패로 남긴다(연결을 닫는 중 등).
                SecsFail(sequence.Current?.Where + ": " + ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                lock (_gate) _secsEndedAt = DateTimeOffset.Now;
            }
        }

        private void OnStep(StepProgress progress)
        {
            if (progress.State == StepState.Running) return;
            if (progress.State == StepState.Failed)
            {
                SecsFail(progress.Where + ": " + progress.Text);
                return;
            }

            SecsLog(progress.Text);
            if (progress.Link != null) Message?.Invoke(progress.Link, progress.Text);
            if (!progress.IsOutermost) return;
            lock (_gate) _secsDone++;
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
            var links = Flat(_file.Secs).Where(s => s.UsesLink)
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

        private static IEnumerable<SecsStep> Flat(IEnumerable<SecsStep> steps) => steps.SelectMany(s => s.IsRepeat ? Flat(s.Steps!) : new[] { s });

        private static string Clock(DateTimeOffset at) => at.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
    }
}
