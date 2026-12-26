using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NexaSimulator.Secs
{
    /// <summary>로그를 남긴 쪽에서 본 방향.</summary>
    public enum LogDirection
    {
        /// <summary>로그에 방향이 없다.</summary>
        Unknown,

        /// <summary>보냄.</summary>
        Sent,

        /// <summary>받음.</summary>
        Received,
    }

    /// <summary>로그 한 건(메시지 하나). 어느 업체의 로그든 이 형식으로 바꿔서 쓴다.</summary>
    public sealed class LogEntry
    {
        private static readonly IReadOnlyList<string> NoNotes = new string[0];

        public LogEntry(
            string? time, LogDirection direction, byte stream, byte function, bool wait, uint? systemBytes,
            NamedItem? body = null, string? problem = null, IReadOnlyList<string>? notes = null)
        {
            Notes = notes ?? NoNotes;
            Time = time;
            Direction = direction;
            Stream = stream;
            Function = function;
            Wait = wait;
            SystemBytes = systemBytes;
            Body = body;
            Problem = problem;
        }

        /// <summary>시각. 로그에 없으면 null.</summary>
        public string? Time { get; }

        /// <summary>방향.</summary>
        public LogDirection Direction { get; }

        /// <summary>Stream.</summary>
        public byte Stream { get; }

        /// <summary>Function.</summary>
        public byte Function { get; }

        /// <summary>W 비트.</summary>
        public bool Wait { get; }

        /// <summary>SystemBytes. 로그에 없으면 null.</summary>
        public uint? SystemBytes { get; }

        /// <summary>본문. 없거나 읽지 못했으면 null.</summary>
        public NamedItem? Body { get; }

        /// <summary>본문을 읽지 못한 까닭, 또는 통신에서 생긴 문제.</summary>
        public string? Problem { get; }

        /// <summary>본문은 읽었지만 로그에 적힌 개수와 내용이 다른 곳(<c>&lt;L [3]</c>인데 항목이 2개). 없으면 비어 있다.</summary>
        public IReadOnlyList<string> Notes { get; }

        /// <summary>S1F13 W 같은 표기.</summary>
        public string SxFy => "S" + Stream + "F" + Function + (Wait ? " W" : string.Empty);

        /// <summary>화면에 보일 방향.</summary>
        public string DirectionText => Direction == LogDirection.Sent ? "보냄" : Direction == LogDirection.Received ? "받음" : string.Empty;

        /// <summary>화면에 보일 SystemBytes.</summary>
        public string SystemBytesText => SystemBytes?.ToString("X8", CultureInfo.InvariantCulture) ?? string.Empty;

        /// <summary>본문만 바꾼 사본.</summary>
        public LogEntry WithBody(NamedItem? body, string? problem, IReadOnlyList<string>? notes = null) =>
            new LogEntry(Time, Direction, Stream, Function, Wait, SystemBytes, body, problem, notes);

        /// <summary>파일에 남길 글. <see cref="SecsLog.Read"/>로 되돌릴 수 있다.</summary>
        public string ToText(SmdItem? names = null)
        {
            var text = new StringBuilder(Time);
            if (Time is not null) text.Append(' ');
            if (Direction != LogDirection.Unknown) text.Append(Direction == LogDirection.Sent ? "SEND " : "RECV ");
            text.Append(SxFy);
            if (SystemBytes is not null) text.Append(" SB=0x").Append(SystemBytesText);
            text.Append('\n');
            if (Body is not null) text.Append(SmlText.Write(Body.Item, names)).Append('\n');
            return text.ToString();
        }
    }

    /// <summary>업체별 로그 형식. 메시지가 시작하는 줄을 읽는 규칙이며, JSON 파일로 추가한다.</summary>
    public sealed class LogFormat
    {
        public LogFormat(string name, string header, string? sent = null, string? received = null, string? bodyPrefix = null, bool systemBytesHex = true)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Header = header ?? throw new ArgumentNullException(nameof(header));
            Sent = sent;
            Received = received;
            BodyPrefix = bodyPrefix;
            SystemBytesHex = systemBytesHex;
        }

        /// <summary>흔한 형식을 설정 없이 읽는 기본 형식.</summary>
        public static LogFormat Auto { get; } = new LogFormat(
            "자동",
            @"(?<![A-Za-z0-9_])[Ss](?<s>\d{1,3})[Ff](?<f>\d{1,3})(?:(?![0-9A-Za-z])(?<w>['""]?\s*W(?![A-Za-z0-9]))?|(?<w>W)(?![A-Za-z0-9]))",
            @"→|송신|\b(?:SEND|SENT|SND|OUT|TX)\b",
            @"←|수신|\b(?:RECV|RECEIVED?|RCV|IN|RX)\b");

        /// <summary>화면에 보일 이름.</summary>
        public string Name { get; }

        /// <summary>
        /// 메시지가 시작하는 줄의 정규식. 이름 붙은 그룹 <c>s</c>(Stream)와 <c>f</c>(Function)는 꼭 있어야 하고,
        /// <c>w</c>, <c>time</c>, <c>dir</c>, <c>sb</c>는 선택이다. 없는 것은 그 줄에서 흔한 표기를 찾는다.
        /// </summary>
        public string Header { get; }

        /// <summary>보냄을 뜻하는 글의 정규식.</summary>
        public string? Sent { get; }

        /// <summary>받음을 뜻하는 글의 정규식.</summary>
        public string? Received { get; }

        /// <summary>본문 줄마다 앞에 붙는 시각 같은 글의 정규식. 읽기 전에 지운다.</summary>
        public string? BodyPrefix { get; }

        /// <summary>SystemBytes가 10진수면 false.</summary>
        public bool SystemBytesHex { get; }

        /// <summary>폴더의 *.json을 모두 읽는다. 읽지 못한 파일은 까닭을 <paramref name="problems"/>에 적는다.</summary>
        public static IReadOnlyList<LogFormat> LoadFolder(string folder, ICollection<string> problems)
        {
            var formats = new List<LogFormat>();
            if (!Directory.Exists(folder)) return formats;
            foreach (var path in Directory.EnumerateFiles(folder, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    formats.Add(Parse(File.ReadAllText(path)));
                }
                catch (Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException)
                {
                    problems.Add(Path.GetFileName(path) + ": " + ex.Message);
                }
            }

            return formats;
        }

        /// <summary>JSON 글에서 읽고 정규식을 확인한다.</summary>
        public static LogFormat Parse(string json)
        {
            try
            {
                using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                if (document.RootElement.ValueKind != JsonValueKind.Object) throw new FormatException("{ … } 모양이 아니다.");
                var name = Text(document.RootElement, "name") ?? throw new FormatException("name이 없다.");
                var header = Text(document.RootElement, "header") ?? throw new FormatException("header가 없다.");
                var hex = Find(document.RootElement, "systemBytesHex");
                var format = new LogFormat(
                    name, header,
                    Text(document.RootElement, "sent"), Text(document.RootElement, "received"), Text(document.RootElement, "bodyPrefix"),
                    hex is null || hex.Value.ValueKind != JsonValueKind.False);

                var groups = Compile(format.Header).GetGroupNames();
                if (!groups.Contains("s") || !groups.Contains("f")) throw new FormatException("header에 (?<s>…)와 (?<f>…)가 있어야 한다.");
                foreach (var pattern in new[] { format.Sent, format.Received, format.BodyPrefix })
                {
                    if (pattern is not null) Compile(pattern);
                }

                return format;
            }
            catch (Exception ex) when (ex is JsonException || ex is ArgumentException)
            {
                throw new FormatException(ex.Message, ex);
            }
        }

        // 사용자가 적은 정규식이 한 줄에서 끝없이 돌지 않게 시간을 제한한다.
        internal static Regex Compile(string pattern) =>
            new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        private static JsonElement? Find(JsonElement root, string name)
        {
            foreach (var property in root.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) return property.Value;
            }

            return null;
        }

        private static string? Text(JsonElement root, string name)
        {
            var value = Find(root, name);
            if (value is null || value.Value.ValueKind == JsonValueKind.Null) return null;
            if (value.Value.ValueKind != JsonValueKind.String) throw new FormatException(name + "은 글이어야 한다.");
            return value.Value.GetString();
        }
    }

    /// <summary>읽은 로그와, 읽는 데 쓴 형식.</summary>
    public sealed class LogFile
    {
        public LogFile(LogFormat format, IReadOnlyList<LogEntry> entries)
        {
            Format = format;
            Entries = entries;
        }

        public LogFormat Format { get; }

        public IReadOnlyList<LogEntry> Entries { get; }
    }

    /// <summary>SECS 로그 글을 읽는다.</summary>
    /// <remarks>
    /// 본문은 첫 줄의 나머지나 다음 줄부터 이어지는 <c>&lt;…&gt;</c>다. 다음 메시지의 첫 줄을 넘어가지 않는다.
    /// 시각이나 방향을 적은 줄 바로 다음에 같은 메시지의 SML 머리(<c>'S6F11'W</c>)가 또 나오면 한 건으로 읽는다.
    /// </remarks>
    public static class SecsLog
    {
        private const string Tags = @"(?:L|A|B|J|BOOLEAN|BOOL|TF|[UI][1248]|F[48])\b";

        private static readonly Regex SystemBytesPattern =
            new Regex(@"(?:SB|\bsys|System\s?Bytes?)\s*[=:]\s*(?<sb>(?:0x)?[0-9A-F]{1,10})(?![0-9A-Z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex TimePattern =
            new Regex(@"(?:\d{4}[-/.]\d{2}[-/.]\d{2}[ T])?\d{2}:\d{2}:\d{2}(?:[.,:]\d{1,7})?", RegexOptions.CultureInvariant);

        private static readonly Regex BodyPattern =
            new Regex(@"^\s*(?:[^\s<>=]+=)?<\s*" + Tags, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex InlineBodyPattern =
            new Regex(@"(?:[^\s<>=]+=)?<\s*" + Tags, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>파일을 읽는다. 형식을 여럿 주면 가장 잘 읽히는 것을 고른다.</summary>
        public static LogFile Open(string path, IEnumerable<LogFormat>? formats = null) => Detect(ReadText(path), formats);

        /// <summary>파일의 글. UTF-8(BOM이 있으면 그 인코딩)로 읽고, UTF-8이 아니면 코드 페이지 949로 읽는다.</summary>
        public static string ReadText(string path)
        {
            // 다른 프로그램이 쓰고 있는 로그도 연다.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return Decode(memory.ToArray());
        }

        /// <summary>형식마다 읽어 보고 가장 많이 알아낸 것을 고른다. 같으면 업체 형식이 자동보다 먼저다.</summary>
        public static LogFile Detect(string text, IEnumerable<LogFormat>? formats = null)
        {
            LogFile? best = null;
            var most = int.MinValue;
            foreach (var format in (formats ?? Enumerable.Empty<LogFormat>()).Concat(new[] { LogFormat.Auto }))
            {
                IReadOnlyList<LogEntry> entries;
                try
                {
                    entries = Read(text, format);
                }
                catch (RegexMatchTimeoutException)
                {
                    continue;
                }

                var score = entries.Sum(Score);
                if (best is not null && score <= most) continue;
                best = new LogFile(format, entries);
                most = score;
            }

            return best ?? new LogFile(LogFormat.Auto, new LogEntry[0]);
        }

        /// <summary>글에서 메시지를 모두 뽑는다.</summary>
        public static IReadOnlyList<LogEntry> Read(string text, LogFormat? format = null)
        {
            format ??= LogFormat.Auto;
            var header = LogFormat.Compile(format.Header);
            var sent = LogFormat.Compile(format.Sent ?? LogFormat.Auto.Sent!);
            var received = LogFormat.Compile(format.Received ?? LogFormat.Auto.Received!);
            var prefix = format.BodyPrefix is null ? null : LogFormat.Compile(format.BodyPrefix);

            var entries = new List<LogEntry>();
            LogEntry? open = null;
            var separateBody = false;
            var body = new StringBuilder();

            void Close()
            {
                if (open is null) return;
                var entry = open;
                if (body.Length > 0)
                {
                    try
                    {
                        var position = 0;
                        var notes = new List<string>();
                        entry = entry.WithBody(SmlText.Read(body.ToString(), ref position, notes), null, notes.Count == 0 ? null : notes);
                    }
                    catch (FormatException ex)
                    {
                        entry = entry.WithBody(null, "본문을 읽지 못했다: " + ex.Message);
                    }
                }

                // NexaGEM 로거는 메시지 줄과 본문 줄을 따로 남긴다. 같은 메시지면 한 건으로 합친다.
                var last = separateBody
                    ? entries.FindLastIndex(e => e.Direction == entry.Direction && e.Stream == entry.Stream && e.Function == entry.Function)
                    : -1;
                if (last >= 0 && entries[last].Body is null && entries[last].Problem is null) entries[last] = entries[last].WithBody(entry.Body, entry.Problem, entry.Notes);
                else entries.Add(entry);
                open = null;
                body.Clear();
            }

            foreach (var raw in (text ?? string.Empty).Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                var match = header.Match(line);
                var entry = match.Success ? ReadHeader(line, match, format, sent, received) : null;
                if (entry is not null)
                {
                    if (open is not null && body.Length == 0 && IsSmlHeaderOf(open, entry))
                    {
                        open = new LogEntry(open.Time, open.Direction, open.Stream, open.Function, open.Wait || entry.Wait, open.SystemBytes);
                    }
                    else
                    {
                        Close();
                        open = entry;
                    }

                    var from = Math.Max(match.Groups["f"].Index + match.Groups["f"].Length, match.Groups["w"].Index + match.Groups["w"].Length);
                    separateBody = line.Substring(from).TrimStart().StartsWith("본문", StringComparison.Ordinal);
                    var start = InlineBody(line, from);
                    if (start >= 0) body.Append(line, start, line.Length - start).Append('\n');
                }
                else if (open is not null)
                {
                    var part = prefix is null ? line : prefix.Replace(line, string.Empty, 1);
                    if (body.Length > 0 || BodyPattern.IsMatch(part)) body.Append(part).Append('\n');
                }
            }

            Close();
            return entries;
        }

        /// <summary><paramref name="line"/>이 <paramref name="open"/>에 딸린 SML 머리인지. SxFy가 같고, 앞 줄에 적힌 시각·방향·SystemBytes가 이 줄에는 하나도 없다.</summary>
        private static bool IsSmlHeaderOf(LogEntry open, LogEntry line)
        {
            static bool HasDetails(LogEntry e) => e.Time is not null || e.Direction != LogDirection.Unknown || e.SystemBytes is not null;
            return open.Stream == line.Stream && open.Function == line.Function && HasDetails(open) && !HasDetails(line);
        }

        private static LogEntry? ReadHeader(string line, Match match, LogFormat format, Regex sent, Regex received)
        {
            // 본문 안의 글자 값에 든 SxFy는 메시지의 시작이 아니다.
            if (line.IndexOf('<', 0, match.Groups["s"].Index) >= 0) return null;
            if (!byte.TryParse(match.Groups["s"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var stream) || stream > 127 ||
                !byte.TryParse(match.Groups["f"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var function))
                return null;

            // 방향이 SxFy 앞에 없으면 본문 앞까지의 나머지에서 찾는다.
            var direction = LogDirection.Unknown;
            var end = line.IndexOf('<');
            var places = match.Groups["dir"].Success
                ? new[] { match.Groups["dir"].Value }
                : new[] { line.Substring(0, match.Groups["s"].Index), end < 0 ? line : line.Substring(0, end) };
            foreach (var place in places)
            {
                direction = sent.IsMatch(place) ? LogDirection.Sent : received.IsMatch(place) ? LogDirection.Received : LogDirection.Unknown;
                if (direction != LogDirection.Unknown) break;
            }

            string? time = null;
            if (match.Groups["time"].Success)
            {
                time = match.Groups["time"].Value;
            }
            else
            {
                var found = TimePattern.Match(line);
                if (found.Success) time = found.Value;
            }

            var systemBytes = match.Groups["sb"].Success ? match.Groups["sb"].Value : SystemBytesPattern.Match(line).Groups["sb"].Value;
            if (systemBytes.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) systemBytes = systemBytes.Substring(2);
            var known = uint.TryParse(
                systemBytes, format.SystemBytesHex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out var number);
            return new LogEntry(time, direction, stream, function, match.Groups["w"].Success, known ? number : (uint?)null);
        }

        /// <summary>첫 줄에서 본문이 시작하는 자리. <c>이름=&lt;L</c>이면 이름부터.</summary>
        private static int InlineBody(string line, int from)
        {
            var match = InlineBodyPattern.Match(line, from);
            return match.Success ? match.Index : -1;
        }

        private static int Score(LogEntry entry) =>
            entry.Problem is not null
                ? -1
                : 1 + (entry.Body is null ? 0 : 2) + (entry.Direction == LogDirection.Unknown ? 0 : 1) + (entry.Time is null ? 0 : 1) +
                  (entry.SystemBytes is null ? 0 : 1) + (entry.Wait ? 1 : 0);

        private static string Decode(byte[] bytes)
        {
            try
            {
                // BOM이 있으면 그 인코딩, 없으면 UTF-8로 읽는다. UTF-8이 아니면 한글 코드 페이지(949)로 본다.
                using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true));
                return reader.ReadToEnd();
            }
            catch (DecoderFallbackException)
            {
                return Encoding.GetEncoding(949).GetString(bytes);
            }
        }
    }
}
