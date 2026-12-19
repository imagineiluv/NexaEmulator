using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaLogic.Plc.Simulator;

namespace NexaEmulator.Testing
{
    /// <summary>통신 기록(comm 파일)의 클라이언트 쓰기 한 줄.</summary>
    public sealed class CommLogWrite
    {
        public int Line { get; set; }

        public DateTime At { get; set; }

        public string Device { get; set; } = string.Empty;

        /// <summary>기록에 적힌 주소(예: D2000, B1A0).</summary>
        public string Address { get; set; } = string.Empty;

        public McDevice Target { get; set; }

        public int Start { get; set; }

        /// <summary>비트 단위 쓰기(크기가 "×N점")인지.</summary>
        public bool IsBits { get; set; }

        public ushort[] Words { get; set; } = Array.Empty<ushort>();

        public bool[] Bits { get; set; } = Array.Empty<bool>();

        /// <summary>겹치는 블록(기록의 태그 칸).</summary>
        public string Tags { get; set; } = string.Empty;

        public int Count => IsBits ? Bits.Length : Words.Length;

        public string Describe() =>
            Address + "×" + Count.ToString(CultureInfo.InvariantCulture) + (IsBits ? "점" : string.Empty) + " = " +
            (IsBits ? string.Concat(Bits.Select(b => b ? '1' : '0')) : string.Join(" ", Words.Select(w => w.ToString("X4", CultureInfo.InvariantCulture)))) +
            (Tags.Length > 0 ? " (" + Tags + ")" : string.Empty);
    }

    /// <summary>
    /// 통신 기록 파일(<c>comm-날짜.log</c>, 탭으로 나눈 시각·장치·구분·주소·크기·태그·데이터)에서 클라이언트 쓰기(구분 "쓰기")만 읽는다.
    /// 내부 쓰기·읽기·연결·알림 줄은 건너뛴다.
    /// </summary>
    public sealed class CommLogFile
    {
        private CommLogFile(string name, List<CommLogWrite> writes, List<string> problems)
        {
            Name = name;
            Writes = writes;
            Problems = problems;
        }

        public string Name { get; }

        public IReadOnlyList<CommLogWrite> Writes { get; }

        /// <summary>읽지 못한 "쓰기" 줄(줄 번호와 이유).</summary>
        public IReadOnlyList<string> Problems { get; }

        /// <summary>쓰기가 있는 장치들(처음 나온 차례).</summary>
        public IReadOnlyList<string> Devices => Writes.Select(w => w.Device).Distinct(StringComparer.Ordinal).ToList();

        public static CommLogFile Load(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("통신 기록 파일 '" + path + "'이 없다.", path);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, new UTF8Encoding(false), true);
            return Parse(reader, Path.GetFileName(path));
        }

        public static CommLogFile Parse(TextReader reader, string name)
        {
            var writes = new List<CommLogWrite>();
            var problems = new List<string>();
            string? line;
            var number = 0;
            while ((line = reader.ReadLine()) != null)
            {
                number++;
                var fields = line.Split('\t');
                if (fields.Length < 7 || fields[2] != "쓰기") continue;
                try
                {
                    writes.Add(ParseWrite(number, fields));
                }
                catch (FormatException ex)
                {
                    problems.Add(number.ToString(CultureInfo.InvariantCulture) + "행: " + ex.Message);
                }
            }

            return new CommLogFile(name, writes, problems);
        }

        /// <summary>
        /// 재생할 쓰기를 고른다. 장치를 주지 않았는데 쓰기가 있는 장치가 여럿이면 <see cref="ArgumentException"/>.
        /// <paramref name="from"/>·<paramref name="to"/>는 "HH:mm[:ss]"(그날 시각) 또는 "yyyy-MM-dd HH:mm[:ss]".
        /// </summary>
        public IReadOnlyList<CommLogWrite> Select(string? device, string? from, string? to)
        {
            var devices = Devices;
            if (devices.Count == 0) throw new ArgumentException(Name + "에 클라이언트 쓰기(구분 \"쓰기\")가 없다.");
            if (device is null)
            {
                if (devices.Count > 1) throw new ArgumentException(Name + "에 쓰기가 있는 장치가 여럿이다(" + string.Join(", ", devices) + "). --device로 하나를 고른다.");
                device = devices[0];
            }
            else if (!devices.Contains(device, StringComparer.Ordinal))
            {
                throw new ArgumentException(Name + "에 장치 '" + device + "'의 쓰기가 없다. 쓰기가 있는 장치: " + string.Join(", ", devices));
            }

            var start = ParseBound(from, "--from");
            var end = ParseBound(to, "--to");
            var chosen = Writes.Where(w => w.Device == device && (start is null || start(w.At) >= 0) && (end is null || end(w.At) <= 0)).ToList();
            if (chosen.Count == 0) throw new ArgumentException(Name + "에서 고른 시간 안에 장치 '" + device + "'의 쓰기가 없다.");
            return chosen;
        }

        /// <summary>시각 경계를 읽어, 쓰기 시각이 경계보다 앞이면 음수·같으면 0·뒤면 양수를 주는 함수로 만든다.</summary>
        private static Func<DateTime, int>? ParseBound(string? text, string option)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var s = text!.Trim();
            if (TimeSpan.TryParseExact(s, new[] { @"hh\:mm", @"hh\:mm\:ss", @"hh\:mm\:ss\.fff", @"h\:mm", @"h\:mm\:ss" }, CultureInfo.InvariantCulture, out var time) && time < TimeSpan.FromDays(1))
                return at => at.TimeOfDay.CompareTo(time);
            if (DateTime.TryParseExact(s, new[] { "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss.fff" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var moment))
                return at => at.CompareTo(moment);
            throw new ArgumentException(option + " '" + s + "'를 읽지 못했다. HH:mm[:ss] 또는 yyyy-MM-dd HH:mm[:ss]로 적는다.");
        }

        private static CommLogWrite ParseWrite(int line, string[] fields)
        {
            if (!DateTime.TryParseExact(fields[0], "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
                throw new FormatException("시각 '" + fields[0] + "'를 읽지 못했다.");
            if (!DeviceAddress.TryParse(fields[3], out var target, out var start))
                throw new FormatException("주소 '" + fields[3] + "'를 읽지 못했다.");
            var size = fields[4];
            var bits = size.EndsWith("점", StringComparison.Ordinal);
            var countText = size.TrimStart('×').TrimEnd('점');
            if (!size.StartsWith("×", StringComparison.Ordinal) || !int.TryParse(countText, NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count <= 0)
                throw new FormatException("크기 '" + size + "'를 읽지 못했다.");
            var write = new CommLogWrite
            {
                Line = line,
                At = at,
                Device = fields[1],
                Address = fields[3],
                Target = target,
                Start = start,
                IsBits = bits,
                Tags = fields[5] == "-" ? string.Empty : fields[5],
            };
            var data = fields[6].Trim();
            if (bits)
            {
                if (data.Length != count || data.Any(c => c != '0' && c != '1'))
                    throw new FormatException("비트 " + count.ToString(CultureInfo.InvariantCulture) + "점의 데이터 '" + data + "'가 0·1 " + count.ToString(CultureInfo.InvariantCulture) + "글자가 아니다.");
                write.Bits = data.Select(c => c == '1').ToArray();
                return write;
            }

            var parts = data.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var words = new ushort[parts.Length];
            for (var i = 0; i < parts.Length; i++)
                if (parts[i].Length != 4 || !ushort.TryParse(parts[i], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out words[i]))
                    throw new FormatException("워드 데이터 '" + parts[i] + "'가 16진 4자리가 아니다.");
            if (words.Length != count)
                throw new FormatException("워드 " + count.ToString(CultureInfo.InvariantCulture) + "개라고 적혔는데 데이터는 " + words.Length.ToString(CultureInfo.InvariantCulture) + "개다.");
            write.Words = words;
            return write;
        }
    }

    /// <summary>재생의 선택.</summary>
    public sealed class ReplayOptions
    {
        public string Host { get; set; } = "127.0.0.1";

        public int Port { get; set; }

        public bool Ascii { get; set; }

        /// <summary>배속. 2면 두 배 빠르게, 0이면 기다리지 않고 바로바로 보낸다.</summary>
        public double Speed { get; set; } = 1;

        /// <summary>응답 하나를 기다리는 시간.</summary>
        public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>쓰기마다 한 줄씩 보인다.</summary>
        public bool Verbose { get; set; }
    }

    /// <summary>재생 결과.</summary>
    public sealed class ReplayReport
    {
        public int Total { get; set; }

        /// <summary>정상 종료 응답을 받은 쓰기.</summary>
        public int Sent { get; set; }

        /// <summary>이상 종료 코드를 받은 쓰기.</summary>
        public int Rejected { get; set; }

        /// <summary>시간 초과·끊김·붙지 못함으로 응답을 못 받은 쓰기.</summary>
        public int Failed { get; set; }

        public bool Cancelled { get; set; }

        public TimeSpan Elapsed { get; set; }

        public bool Passed => !Cancelled && Rejected == 0 && Failed == 0;

        public string Summary =>
            "재생 " + (Cancelled ? "중단" : "끝") + ": 쓰기 " + Total.ToString(CultureInfo.InvariantCulture) + "개 중 정상 " + Sent.ToString(CultureInfo.InvariantCulture) +
            ", 거절 " + Rejected.ToString(CultureInfo.InvariantCulture) + ", 실패 " + Failed.ToString(CultureInfo.InvariantCulture) +
            " (" + Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "초)";
    }

    /// <summary>
    /// 통신 기록의 클라이언트 쓰기를 클라이언트처럼 다시 보낸다: 대상(에뮬레이터나 실제 PLC)에 붙어 같은 주소·값을 MC 3E 일괄 쓰기로,
    /// 기록의 시각 간격대로(배속을 곱해) 보낸다. 끊기면 다음 쓰기 전에 다시 붙는다.
    /// </summary>
    public static class CommLogReplayer
    {
        public static async Task<ReplayReport> RunAsync(IReadOnlyList<CommLogWrite> writes, ReplayOptions options, Action<string> log, CancellationToken cancel)
        {
            if (writes is null) throw new ArgumentNullException(nameof(writes));
            if (options is null) throw new ArgumentNullException(nameof(options));
            log ??= _ => { };
            var report = new ReplayReport { Total = writes.Count };
            var clock = Stopwatch.StartNew();
            McClient? client = null;
            try
            {
                var first = writes.Count > 0 ? writes[0].At : default;
                foreach (var write in writes)
                {
                    if (options.Speed > 0)
                    {
                        var due = TimeSpan.FromTicks((long)((write.At - first).Ticks / options.Speed));
                        var wait = due - clock.Elapsed;
                        if (wait > TimeSpan.Zero) await Task.Delay(wait, cancel).ConfigureAwait(false);
                    }

                    cancel.ThrowIfCancellationRequested();
                    try
                    {
                        client ??= await McClient.ConnectAsync(options.Host, options.Port, options.Ascii, options.Timeout, cancel).ConfigureAwait(false);
                        var result = write.IsBits
                            ? await client.WriteBitsAsync(write.Target, write.Start, write.Bits, cancel).ConfigureAwait(false)
                            : await client.WriteWordsAsync(write.Target, write.Start, write.Words, cancel).ConfigureAwait(false);
                        if (result.Ok)
                        {
                            report.Sent++;
                            if (options.Verbose) log(Stamp(write) + "보냄: " + write.Describe());
                        }
                        else
                        {
                            report.Rejected++;
                            log(Stamp(write) + "거절 " + result.EndCode.ToString("X4", CultureInfo.InvariantCulture) + ": " + write.Describe());
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is TimeoutException || ex is System.Net.Sockets.SocketException || ex is ObjectDisposedException || ex is InvalidDataException)
                    {
                        report.Failed++;
                        log(Stamp(write) + "실패: " + write.Describe() + " — " + ex.Message);
                        client?.Dispose();
                        client = null;
                    }
                }
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                report.Cancelled = true;
            }
            finally
            {
                client?.Dispose();
                report.Elapsed = clock.Elapsed;
            }

            return report;
        }

        /// <summary>콘솔 모드의 <c>--replay</c>: 파일을 읽고, 고르고, 보내고, 결과를 쓴다. 종료 코드를 돌려준다.</summary>
        public static async Task<int> RunConsoleAsync(HeadlessOptions options, TextWriter output, CancellationToken stop)
        {
            IReadOnlyList<CommLogWrite> writes;
            CommLogFile file;
            try
            {
                file = CommLogFile.Load(options.ReplayPath!);
                writes = file.Select(options.ReplayDevice, options.ReplayFrom, options.ReplayTo);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                output.WriteLine("통신 기록 오류: " + ex.Message);
                return HeadlessExitCode.Settings;
            }

            foreach (var problem in file.Problems.Take(5)) output.WriteLine("경고: 읽지 못한 쓰기 줄 " + problem);
            if (file.Problems.Count > 5) output.WriteLine("경고: 읽지 못한 쓰기 줄이 " + (file.Problems.Count - 5).ToString(CultureInfo.InvariantCulture) + "개 더 있다.");

            var target = options.Target!;
            var span = writes[writes.Count - 1].At - writes[0].At;
            output.WriteLine("재생: " + file.Name + "의 " + writes[0].Device + " 쓰기 " + writes.Count.ToString(CultureInfo.InvariantCulture) + "개(" +
                             writes[0].At.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "~" + writes[writes.Count - 1].At.ToString("HH:mm:ss", CultureInfo.InvariantCulture) +
                             ", " + span.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "초) → " + target.Host + ":" + target.Port.ToString(CultureInfo.InvariantCulture) +
                             ", " + (options.Ascii ? "ASCII" : "바이너리") + ", " +
                             (options.Speed > 0 ? options.Speed.ToString("0.###", CultureInfo.InvariantCulture) + "배속" : "기다리지 않음"));
            var report = await RunAsync(writes, new ReplayOptions
            {
                Host = target.Host,
                Port = target.Port,
                Ascii = options.Ascii,
                Speed = options.Speed,
                Timeout = options.ClientTimeout,
                Verbose = options.Verbose,
            }, line => output.WriteLine(line), stop).ConfigureAwait(false);
            output.WriteLine(report.Summary);
            return report.Passed || report.Cancelled && report.Rejected == 0 && report.Failed == 0 ? HeadlessExitCode.Ok : HeadlessExitCode.ClientFailed;
        }

        private static string Stamp(CommLogWrite write) =>
            "[" + write.At.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + write.Line.ToString(CultureInfo.InvariantCulture) + "행] ";
    }
}
