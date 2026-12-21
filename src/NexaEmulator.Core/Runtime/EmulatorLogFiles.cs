using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using NexaEmulator.Configuration;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaLogic.Plc.Simulator;

namespace NexaEmulator.Runtime
{
    /// <summary>
    /// 진행·통신 기록을 날짜마다 파일에 남긴다(comm-yyyyMMdd.log, run-yyyyMMdd.log, remote-yyyyMMdd.log, 탭으로 나눈 UTF-8).
    /// 장치 통신 스레드를 막지 않도록 값의 복사본만 큐에 넣고, 블록 찾기·글자 만들기·쓰기는 기록 스레드 하나가 한다.
    /// 화면의 일시정지·거르기와 관계없다.
    /// 오래된 날짜 파일은 열 때와 날짜가 바뀔 때 지운다.
    /// </summary>
    public sealed class EmulatorLogFiles : IDisposable
    {
        public const string CommPrefix = "comm";

        public const string RunPrefix = "run";

        /// <summary>원격 제어로 바꾼 것과 거절한 요청.</summary>
        public const string RemotePrefix = "remote";

        /// <summary>쓰지 못하고 쌓인 줄이 이만큼이면 새 줄을 버린다(디스크가 막혔을 때 메모리를 지키려고).</summary>
        internal const int MaxQueued = 200_000;

        private static readonly UTF8Encoding Utf8WithBom = new UTF8Encoding(true);

        private static readonly Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [CommPrefix] = "시각\t장치\t구분\t주소\t크기\t태그\t데이터",
            [RunPrefix] = "시각\t장치\t워크플로우\t실행\t구분\t노드\t상태\t글",
            [RemotePrefix] = "시각\t보낸 곳\t요청\t경로\t상태\t내용",
        };

        private readonly BlockingCollection<Line> _queue = new BlockingCollection<Line>();
        private readonly Dictionary<string, (DateTime Day, StreamWriter Writer)> _writers = new Dictionary<string, (DateTime, StreamWriter)>(StringComparer.Ordinal);
        private readonly Thread _thread;
        private readonly bool _intervalRuns;
        private readonly bool _reads;
        private DateTime _cleanedDay;
        private int _dropped;
        private int _disposed;

        /// <param name="folder">기록 파일 폴더. 없으면 만든다.</param>
        /// <param name="keepDays">이보다 오래된 날짜 파일을 지운다. 0이면 지우지 않는다.</param>
        /// <param name="intervalRuns">간격 트리거 워크플로우의 진행도 모두 남긴다. false면 실패·취소와 알림만.</param>
        /// <param name="reads">클라이언트 읽기 요청도 통신 기록에 남긴다.</param>
        public EmulatorLogFiles(string folder, int keepDays = LogSettings.DefaultKeepDays, bool intervalRuns = false, bool reads = false)
        {
            if (string.IsNullOrWhiteSpace(folder)) throw new ArgumentException("기록 폴더가 비어 있다.", nameof(folder));
            if (keepDays < 0) throw new ArgumentOutOfRangeException(nameof(keepDays));
            Folder = Path.GetFullPath(folder);
            KeepDays = keepDays;
            _intervalRuns = intervalRuns;
            _reads = reads;
            Directory.CreateDirectory(Folder);
            DeleteOld(DateTime.Now.Date);
            EmulatorLog.Logged += OnEmulatorLog;
            // 어느 빌드가 남긴 기록인지 알 수 있게 연 때 한 줄 적는다.
            Enqueue(RunPrefix, DateTimeOffset.Now, "에뮬레이터", "기록 파일", null, "알림", null, null, "열었다: " + BuildInfo.ProductLine);
            _thread = new Thread(Pump) { IsBackground = true, Name = "NexaEmulator 기록 파일" };
            _thread.Start();
        }

        public string Folder { get; }

        public int KeepDays { get; }

        /// <summary>큐가 넘쳐 버린 줄 수.</summary>
        public int Dropped => Volatile.Read(ref _dropped);

        /// <summary>
        /// 설정대로 연다. 꺼져 있으면 null. 폴더를 만들지 못하면 경고를 남기고 null(장치는 그대로 띄운다).
        /// </summary>
        public static EmulatorLogFiles? Open(EmulatorSettings settings)
        {
            if (settings is null) throw new ArgumentNullException(nameof(settings));
            var options = settings.Logs ?? new LogSettings();
            if (!options.Enabled) return null;
            var folder = settings.LogFolder();
            try
            {
                return new EmulatorLogFiles(folder, options.KeepDays, options.IntervalRuns, options.Reads);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                EmulatorLog.Warning("기록 파일", "기록 폴더 '" + folder + "'를 쓰지 못해 기록 파일 없이 띄운다: " + ex.Message);
                return null;
            }
        }

        /// <summary>오늘 날짜의 파일 경로(있는지와 관계없이).</summary>
        public string PathFor(string prefix, DateTime day) =>
            Path.Combine(Folder, prefix + "-" + day.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");

        /// <summary>
        /// 장치의 쓰기·접속·끊김·통신 이상(읽기를 남기게 했으면 읽기도)과 엔진의 진행 기록을 받아 남긴다. 장치를 띄우기 전에 부른다.
        /// </summary>
        public void Watch(PlcDevice device, WorkflowEngine? engine)
        {
            if (device is null) throw new ArgumentNullException(nameof(device));
            var name = device.Name;
            var catalog = device.Catalog;

            // 쓰기·읽기 알림은 통신 스레드에서 온다. 거기서는 값만 복사해 넣고, 겹치는 블록과 HEX는 기록 스레드가 만든다.
            device.Written += (s, e) => EnqueueAccess(catalog, name, e.Source == McWriteSource.Client ? "쓰기" : "내부 쓰기",
                e.Timestamp, e.Device, e.StartNumber, e.Count, e.Unit, e.Words, e.Bits);
            device.ClientConnected += (s, e) => Comm(e.Timestamp, name, "연결", e.RemoteEndPoint?.ToString(), null, "#" + e.ConnectionId, null);
            device.ClientDisconnected += (s, e) => Comm(e.Timestamp, name, "끊김", e.RemoteEndPoint?.ToString(), null, "#" + e.ConnectionId, null);
            device.FaultInjected += (s, e) => Comm(e.Timestamp, name, "통신 이상", e.RemoteEndPoint?.ToString(), null, "#" + e.ConnectionId, e.Message);
            if (_reads)
            {
                device.Read += (s, e) =>
                {
                    foreach (var block in e.Blocks)
                        EnqueueAccess(catalog, name, "읽기", e.Timestamp, block.Device, block.StartNumber, block.Count, block.Unit, block.Words, block.Bits);
                };
            }

            if (engine is null) return;
            engine.Progress += (s, e) =>
            {
                if (!_intervalRuns && IsRoutine(e) && engine.Workflows.Any(w => w.Id == e.WorkflowId && w.Trigger.Kind == TriggerKind.Interval)) return;
                AddRun(e);
            };
        }

        /// <summary>원격 제어의 상태를 바꾸는 요청과 거절한 요청을 남긴다.</summary>
        public void Watch(RemoteControlServer remote)
        {
            if (remote is null) throw new ArgumentNullException(nameof(remote));
            remote.Handled += (s, e) =>
            {
                if (e.IsAudited) Enqueue(RemotePrefix, e.Timestamp, e.From, e.Method, e.Path, e.Status.ToString(CultureInfo.InvariantCulture), e.Detail);
            };
        }

        /// <summary>화면에서 한 일 같은 알림을 통신 기록에 남긴다.</summary>
        public void Note(string deviceName, string message) => Comm(DateTimeOffset.Now, deviceName, "알림", null, null, null, message);

        public void AddRun(RunEvent e)
        {
            if (e is null) return;
            Enqueue(RunPrefix, e.Timestamp, e.DeviceName, e.WorkflowName, "#" + e.RunId.ToString(CultureInfo.InvariantCulture),
                KindText(e.Kind), e.NodeId, e.Status, e.Message);
        }

        /// <summary>잘 끝난 진행(시작, 끝, 성공). 간격 트리거는 1초에 몇 줄씩 쌓이므로 이런 줄은 기본으로 남기지 않는다.</summary>
        internal static bool IsRoutine(RunEvent e) => e.Kind switch
        {
            RunEventKind.RunStarted => true,
            RunEventKind.NodeStarted => true,
            RunEventKind.NodeFinished => e.Status != "실패" && e.Status != "취소",
            RunEventKind.RunFinished => e.Status == "Succeeded",
            _ => false,
        };

        internal static string KindText(RunEventKind kind) => kind switch
        {
            RunEventKind.RunStarted => "실행 시작",
            RunEventKind.NodeStarted => "노드 시작",
            RunEventKind.NodeFinished => "노드 끝",
            RunEventKind.RunFinished => "실행 끝",
            _ => "알림",
        };

        private void Comm(DateTimeOffset at, string device, string kind, string? address, string? size, string? tags, string? data) =>
            Enqueue(CommPrefix, at, device, kind, address, size, tags, data);

        /// <summary>읽기·쓰기 한 번. 값 배열만 복사해 넣고, 줄은 기록 스레드에서 만든다(<see cref="AccessFields"/>).</summary>
        private void EnqueueAccess(TagCatalog catalog, string device, string kind, DateTimeOffset at, McDevice target, int start, int count,
            McAccessUnit unit, IEnumerable<ushort>? words, IEnumerable<bool>? bits)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            var wordCopy = unit == McAccessUnit.Word ? (words ?? Enumerable.Empty<ushort>()).ToArray() : null;
            var bitCopy = unit == McAccessUnit.Word ? null : (bits ?? Enumerable.Empty<bool>()).ToArray();
            Defer(CommPrefix, at, () => AccessFields(catalog, device, kind, target, start, count, unit, wordCopy, bitCopy));
        }

        /// <summary>칸을 기록 스레드에서 만들 줄을 넣는다. <paramref name="build"/>는 넣는 쪽이 복사해 둔 값만 써야 한다.</summary>
        internal void Defer(string prefix, DateTimeOffset at, Func<string?[]> build) => Add(new Line(prefix, at, null, build));

        /// <summary>기록 스레드에서: 주소, 크기, 겹치는 블록, HEX(또는 비트) 칸.</summary>
        private static string?[] AccessFields(TagCatalog catalog, string device, string kind, McDevice target, int start, int count,
            McAccessUnit unit, ushort[]? words, bool[]? bits)
        {
            var points = PlcBlock.PointsOf(target, unit, count);
            return new[]
            {
                device,
                kind,
                DeviceAddress.Format(target, start),
                "×" + count.ToString(CultureInfo.InvariantCulture) + (unit == McAccessUnit.Bit ? "점" : string.Empty),
                string.Join(", ", catalog.Blocks.Where(b => b.Overlaps(target, start, points)).Select(b => b.Name)),
                words != null
                    ? string.Join(" ", words.Select(w => w.ToString("X4", CultureInfo.InvariantCulture)))
                    : string.Concat(bits!.Select(b => b ? '1' : '0')),
            };
        }

        private void OnEmulatorLog(object? sender, EmulatorLogEventArgs e) =>
            Enqueue(RunPrefix, e.Timestamp, "에뮬레이터", e.Source, null, "오류", null, null, e.Message);

        private void Enqueue(string prefix, DateTimeOffset at, params string?[] fields)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            Add(new Line(prefix, at, fields, null));
        }

        private void Add(Line line)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            if (_queue.Count >= MaxQueued)
            {
                Interlocked.Increment(ref _dropped);
                return;
            }

            try
            {
                _queue.Add(line);
            }
            catch (InvalidOperationException)
            {
                // 닫는 중에 들어온 줄은 버린다.
            }
        }

        /// <summary>기록 스레드에서 줄 글자를 만든다: 시각, 탭, 칸들.</summary>
        private static string Render(Line line)
        {
            var text = new StringBuilder(line.At.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            foreach (var field in line.Fields ?? line.Build!()) text.Append('\t').Append(Field(field));
            return text.ToString();
        }

        private static string Field(string? field) =>
            string.IsNullOrEmpty(field) ? "-" : field!.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

        private void Pump()
        {
            try
            {
                foreach (var line in _queue.GetConsumingEnumerable())
                {
                    string text;
                    try
                    {
                        text = Render(line);
                    }
                    catch (Exception ex)
                    {
                        // 줄 하나를 만들지 못해도 기록 스레드는 이어 간다.
                        Interlocked.Increment(ref _dropped);
                        System.Diagnostics.Trace.TraceWarning("NexaEmulator 기록 줄을 만들지 못했다: {0}", ex.Message);
                        continue;
                    }

                    Write(line.Prefix, line.At.LocalDateTime.Date, text);
                    if (_queue.Count == 0) Flush();
                }
            }
            finally
            {
                Flush();
                foreach (var entry in _writers.Values) entry.Writer.Dispose();
                _writers.Clear();
            }
        }

        private void Write(string prefix, DateTime day, string text)
        {
            try
            {
                var writer = WriterFor(prefix, day);
                writer.WriteLine(text);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // 디스크 문제로 장치를 멈추지 않는다. 같은 오류가 줄마다 쌓이지 않게 파일을 닫고 다음 줄에서 다시 연다.
                if (_writers.TryGetValue(prefix, out var broken))
                {
                    broken.Writer.Dispose();
                    _writers.Remove(prefix);
                }

                Interlocked.Increment(ref _dropped);
                System.Diagnostics.Trace.TraceWarning("NexaEmulator 기록 파일 쓰기 실패: {0}", ex.Message);
            }
        }

        private StreamWriter WriterFor(string prefix, DateTime day)
        {
            if (_writers.TryGetValue(prefix, out var current) && current.Day == day) return current.Writer;
            if (current.Writer != null)
            {
                current.Writer.Dispose();
                _writers.Remove(prefix);
            }

            if (day > _cleanedDay) DeleteOld(day);
            var path = PathFor(prefix, day);
            var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            var writer = new StreamWriter(stream, Utf8WithBom);
            if (stream.Length == 0) writer.WriteLine(Headers[prefix]);
            _writers[prefix] = (day, writer);
            return writer;
        }

        private void Flush()
        {
            foreach (var entry in _writers.Values)
            {
                try
                {
                    entry.Writer.Flush();
                }
                catch (IOException)
                {
                }
            }
        }

        /// <summary>오래된 날짜의 comm-·run-·remote- 파일을 지운다. 다른 파일은 건드리지 않는다.</summary>
        private void DeleteOld(DateTime today)
        {
            _cleanedDay = today;
            if (KeepDays == 0) return;
            var oldest = today.AddDays(-KeepDays);
            foreach (var path in Directory.EnumerateFiles(Folder, "*.log"))
            {
                if (!TryParseDay(Path.GetFileName(path), out var day) || day >= oldest) continue;
                try
                {
                    File.Delete(path);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    System.Diagnostics.Trace.TraceWarning("NexaEmulator 오래된 기록 파일을 지우지 못했다 {0}: {1}", path, ex.Message);
                }
            }
        }

        internal static bool TryParseDay(string fileName, out DateTime day)
        {
            day = default;
            foreach (var prefix in new[] { CommPrefix, RunPrefix, RemotePrefix })
            {
                var head = prefix + "-";
                if (!fileName.StartsWith(head, StringComparison.OrdinalIgnoreCase) || !fileName.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) continue;
                var stamp = fileName.Substring(head.Length, fileName.Length - head.Length - 4);
                return stamp.Length == 8 && DateTime.TryParseExact(stamp, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
            }

            return false;
        }

        /// <summary>닫을 때 남은 줄을 쓰도록 기다리는 시간.</summary>
        internal TimeSpan DisposeWait { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>
        /// 남은 줄을 다 쓰고 닫는다(<see cref="DisposeWait"/>만큼 기다린다). 그 안에 못 끝내면 큐를 닫지 않고
        /// 남은 줄 수만 Trace에 남긴다. 기록 스레드는 배경 스레드라 이어 쓰다가 프로그램과 함께 끝난다.
        /// 큐를 그때 닫으면 기록 스레드가 <see cref="ObjectDisposedException"/>으로 끝나 프로그램 종료를 막을 수 있다.
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            EmulatorLog.Logged -= OnEmulatorLog;
            _queue.CompleteAdding();
            if (_thread.Join(DisposeWait))
            {
                _queue.Dispose();
                return;
            }

            int left;
            try
            {
                left = _queue.Count;
            }
            catch (ObjectDisposedException)
            {
                left = 0;
            }

            Unwritten = left;
            System.Diagnostics.Trace.TraceWarning("NexaEmulator 기록 파일을 {0}초 안에 다 쓰지 못했다. 남은 줄 {1}개는 쓰지 못할 수 있다.",
                DisposeWait.TotalSeconds.ToString(CultureInfo.InvariantCulture), left);
        }

        /// <summary>닫을 때 제한 시간 안에 쓰지 못하고 남은 줄 수(잘 닫았으면 0).</summary>
        public int Unwritten { get; private set; }

        /// <summary>큐의 한 줄: 다 만든 칸(<see cref="Fields"/>), 또는 기록 스레드에서 칸을 만들 함수(<see cref="Build"/>).</summary>
        private sealed class Line
        {
            public Line(string prefix, DateTimeOffset at, string?[]? fields, Func<string?[]>? build)
            {
                Prefix = prefix;
                At = at;
                Fields = fields;
                Build = build;
            }

            public string Prefix { get; }

            public DateTimeOffset At { get; }

            public string?[]? Fields { get; }

            public Func<string?[]>? Build { get; }
        }
    }
}
