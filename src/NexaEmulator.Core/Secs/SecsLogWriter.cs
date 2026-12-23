using System;
using System.Globalization;
using System.IO;
using System.Text;
using NexaEmulator.Configuration;

namespace NexaEmulator.Secs
{
    /// <summary>
    /// 주고받은 메시지를 날짜마다 파일(secs-yyyyMMdd.log, UTF-8)에 이어 적는다. 적는 글은 <see cref="LogEntry.ToText"/>라서
    /// <see cref="SecsLog.Open"/>이 그대로 읽는다. 쓰지 못하면 한 번만 알리고 그 뒤로는 조용히 넘어간다.
    /// </summary>
    public sealed class SecsLogWriter : IDisposable
    {
        public const string Prefix = "secs";

        private static readonly UTF8Encoding Utf8WithBom = new UTF8Encoding(true);

        private readonly object _gate = new object();
        private StreamWriter? _writer;
        private DateTime _day;
        private bool _failed;
        private bool _disposed;

        /// <param name="folder">기록 폴더. 없으면 만든다. 비우면 에뮬레이터 기록 폴더와 같은 곳.</param>
        public SecsLogWriter(string? folder = null)
        {
            Folder = Path.GetFullPath(string.IsNullOrWhiteSpace(folder) ? LogSettings.DefaultFolder : folder!);
        }

        /// <summary>기록 폴더.</summary>
        public string Folder { get; }

        /// <summary>쓰지 못했을 때 한 번 알린다(까닭).</summary>
        public event Action<string>? Failed;

        /// <summary>그 날짜의 파일 경로.</summary>
        public string PathFor(DateTime day) =>
            Path.Combine(Folder, Prefix + "-" + day.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");

        /// <summary>한 건을 적는다. 항목 이름을 같이 적으려면 <paramref name="names"/>에 정의의 본문을 준다.</summary>
        public void Write(LogEntry entry, SmdItem? names = null)
        {
            if (entry is null) throw new ArgumentNullException(nameof(entry));
            string? problem = null;
            lock (_gate)
            {
                if (_disposed || _failed) return;
                try
                {
                    var today = DateTime.Today;
                    if (_writer is null || today != _day)
                    {
                        _writer?.Dispose();
                        Directory.CreateDirectory(Folder);
                        _writer = new StreamWriter(
                            new FileStream(PathFor(today), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), Utf8WithBom);
                        _day = today;
                    }

                    _writer.Write(entry.ToText(names));
                    if (entry.Problem is not null) _writer.Write("  # " + entry.Problem.Replace('\n', ' ') + "\n");
                    _writer.Flush();
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
                {
                    _failed = true;
                    problem = Folder + "에 SECS 기록을 쓰지 못한다: " + ex.Message;
                }
            }

            if (problem is not null) Failed?.Invoke(problem);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                try
                {
                    _writer?.Dispose();
                }
                catch (IOException)
                {
                    // 닫는 중의 쓰기 실패는 알릴 곳이 없다.
                }

                _writer = null;
            }
        }
    }
}
