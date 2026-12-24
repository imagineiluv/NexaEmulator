using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NexaEmulator.Runtime;
using NexaOps.Common;

namespace NexaEmulator.Workflows
{
    /// <summary>폴더의 워크플로우 파일이 밖에서 바뀌어 다시 읽었다. 경로는 모두 전체 경로다.</summary>
    public sealed class WorkflowFilesChangedEventArgs : EventArgs
    {
        public WorkflowFilesChangedEventArgs(IReadOnlyList<string> added, IReadOnlyList<string> changed, IReadOnlyList<string> removed)
        {
            Added = added ?? throw new ArgumentNullException(nameof(added));
            Changed = changed ?? throw new ArgumentNullException(nameof(changed));
            Removed = removed ?? throw new ArgumentNullException(nameof(removed));
        }

        public IReadOnlyList<string> Added { get; }

        public IReadOnlyList<string> Changed { get; }

        public IReadOnlyList<string> Removed { get; }

        public int Count => Added.Count + Changed.Count + Removed.Count;

        public bool IsRemoved(string path) => Has(Removed, path);

        /// <summary>그 파일이 생겼거나 바뀌었거나 없어졌는지.</summary>
        public bool Touches(string path) => Has(Added, path) || Has(Changed, path) || Has(Removed, path);

        private static bool Has(IEnumerable<string> paths, string path)
        {
            var full = Path.GetFullPath(path);
            return paths.Any(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// 워크플로우 폴더 보기. 다른 편집기로 고치거나 파일을 넣고 빼면 <see cref="WatchDelay"/>만큼 조용해지기를 기다렸다가
    /// 파일 크기·고친 시각을 마지막으로 읽었을 때와 견주어, 다르면 다시 읽는다(<see cref="Reload"/>).
    /// 이 프로그램이 저장한 뒤 바로 다시 읽은 것은 견줄 때 같으므로 두 번 읽지 않는다.
    /// 밖에서 지운 파일은 <see cref="Delete"/>처럼 트리거를 풀고 돌던 실행과 이어서 실행하려던 트리거를 취소한다.
    /// </summary>
    public sealed partial class WorkflowEngine
    {
        /// <summary>파일이 바뀐 뒤 이만큼 다른 변화가 없으면 다시 읽는다(저장 하나가 이벤트 여럿을 내므로).</summary>
        public static readonly TimeSpan WatchDelay = TimeSpan.FromMilliseconds(400);

        private readonly object _watchGate = new object();
        private readonly object _checkGate = new object();
        private FileSystemWatcher? _watcher;
        private Timer? _watchTimer;

        // 마지막으로 다시 읽을 때의 파일(전체 경로) → 크기, 고친 시각. _gate 안에서 바꾼다.
        private Dictionary<string, (long Length, DateTime Written)> _stamps = NewStamps();

        /// <summary>true면 <see cref="Start"/> 뒤 폴더의 *.workflow가 바뀌면 다시 읽는다. 장치를 띄울 때 켠다.</summary>
        public bool WatchFolder { get; set; }

        /// <summary>폴더가 밖에서 바뀌어 다시 읽은 뒤에 알린다(<see cref="WorkflowsChanged"/> 다음). 타이머 스레드에서 불린다.</summary>
        public event EventHandler<WorkflowFilesChangedEventArgs>? FilesChanged;

        private static Dictionary<string, (long Length, DateTime Written)> NewStamps() =>
            new Dictionary<string, (long, DateTime)>(StringComparer.OrdinalIgnoreCase);

        /// <summary>폴더의 *.workflow 크기와 고친 시각. 읽다가 없어진 파일은 뺀다.</summary>
        private static Dictionary<string, (long Length, DateTime Written)> Stamp(string folder)
        {
            var stamps = NewStamps();
            if (!Directory.Exists(folder)) return stamps;
            foreach (var path in Directory.GetFiles(folder, "*.workflow"))
            {
                try
                {
                    var info = new FileInfo(path);
                    if (info.Exists) stamps[Path.GetFullPath(path)] = (info.Length, info.LastWriteTimeUtc);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    // 다음 변화 때 다시 본다.
                }
            }

            return stamps;
        }

        private void StartWatching()
        {
            if (!WatchFolder) return;
            lock (_watchGate)
            {
                if (_watcher != null || !Directory.Exists(Folder)) return;
                try
                {
                    _watchTimer = new Timer(_ => CheckFolder(), null, Timeout.Infinite, Timeout.Infinite);
                    // 저장은 임시 파일을 쓰고 바꿔치기하므로 이름 거르개 없이 모두 받고, 견줄 때 *.workflow만 본다.
                    var watcher = new FileSystemWatcher(Folder)
                    {
                        IncludeSubdirectories = false,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    };
                    watcher.Created += OnFolderEvent;
                    watcher.Changed += OnFolderEvent;
                    watcher.Deleted += OnFolderEvent;
                    watcher.Renamed += OnFolderEvent;
                    watcher.Error += (s, e) => ScheduleCheck();
                    watcher.EnableRaisingEvents = true;
                    _watcher = watcher;
                }
                catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException || ex is PlatformNotSupportedException)
                {
                    _watchTimer?.Dispose();
                    _watchTimer = null;
                    AppLog.Warning("장치 " + Device.Name + " 워크플로우 폴더 보기", "바뀌는 것을 보지 못한다(다시 읽기로 읽는다): " + ex.Message);
                }
            }
        }

        private void StopWatching()
        {
            lock (_watchGate)
            {
                _watcher?.Dispose();
                _watcher = null;
                _watchTimer?.Dispose();
                _watchTimer = null;
            }
        }

        private void OnFolderEvent(object sender, FileSystemEventArgs e) => ScheduleCheck();

        private void ScheduleCheck()
        {
            lock (_watchGate) _watchTimer?.Change(WatchDelay, Timeout.InfiniteTimeSpan);
        }

        private void CheckFolder()
        {
            // 앞 검사가 아직 돌고 있으면 그 뒤로 미룬다.
            if (!Monitor.TryEnter(_checkGate))
            {
                ScheduleCheck();
                return;
            }

            try
            {
                Dictionary<string, (long Length, DateTime Written)> before;
                lock (_gate)
                {
                    if (!_started) return;
                    before = _stamps;
                }

                var now = Stamp(Folder);
                var added = now.Keys.Where(k => !before.ContainsKey(k)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
                var changed = now.Where(p => before.TryGetValue(p.Key, out var old) && !old.Equals(p.Value)).Select(p => p.Key)
                    .OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
                var removed = before.Keys.Where(k => !now.ContainsKey(k)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
                if (added.Count + changed.Count + removed.Count == 0) return;

                // 밖에서 지운 워크플로우: Delete처럼 트리거를 풀고 돌던 실행(앞 판으로 도는 것 포함)을 취소한 뒤 다시 읽는다.
                List<IGrouping<string, WorkflowEntry>> gone;
                lock (_gate)
                {
                    gone = removed.SelectMany(Matching).GroupBy(e => FullPath(e.FilePath), StringComparer.OrdinalIgnoreCase).ToList();
                    StopTimers(gone.SelectMany(g => g).ToList());
                    foreach (var path in removed) _paused.Remove(path);
                }

                var canceled = gone.Where(g => g.Any(e => e.IsRunning || e.HasPendingRun)).Select(g => g.Key).ToList();
                foreach (var entry in gone.SelectMany(g => g)) entry.MarkRemoved();

                Reload();
                foreach (var group in gone)
                {
                    var running = canceled.Contains(group.Key, StringComparer.OrdinalIgnoreCase);
                    Notice(group.First(), "지움", "폴더에서 파일이 없어져 목록에서 뺐다" + (running ? "(돌던 실행은 취소했다)" : string.Empty) + ".");
                }

                var touched = new HashSet<string>(added.Concat(changed), StringComparer.OrdinalIgnoreCase);
                foreach (var entry in Workflows.Where(e => touched.Contains(FullPath(e.FilePath))))
                {
                    var what = added.Contains(FullPath(entry.FilePath), StringComparer.OrdinalIgnoreCase) ? "폴더에 새 파일이 생겨 읽었다." : "파일이 바뀌어 다시 읽었다.";
                    Notice(entry, "다시 읽음", what + (entry.IsRunnable ? string.Empty : " 오류가 있어 실행하지 않는다."));
                }

                FilesChanged?.Invoke(this, new WorkflowFilesChangedEventArgs(added, changed, removed));
            }
            catch (Exception ex)
            {
                // 타이머 스레드라 예외가 나가면 프로그램이 죽는다.
                AppLog.HandlerFailed("장치 " + Device.Name + " 워크플로우 폴더 다시 읽기", ex);
            }
            finally
            {
                Monitor.Exit(_checkGate);
            }
        }
    }
}
