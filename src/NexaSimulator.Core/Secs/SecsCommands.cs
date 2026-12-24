using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NexaSimulator.Runtime;
using NexaGEM.Abstractions;

namespace NexaSimulator.Secs
{
    /// <summary>창 없이 쓰는 SECS 도구(콘솔 모드). 지금은 로그로 SMD를 만드는 것 하나다.</summary>
    public static class SecsCommands
    {
        /// <summary>
        /// 사용자 형식 폴더(%LOCALAPPDATA%\NexaSimulator\log-formats), 0.4.x에서 쓰던 사용자 형식 폴더(%LOCALAPPDATA%\NexaEmulator\secs\log-formats),
        /// 프로그램 옆 예제 폴더. 앞의 것이 먼저다.
        /// </summary>
        public static string[] DefaultFormatFolders() => new[]
        {
            Path.Combine(SimulatorProduct.DataFolder, "log-formats"),
            Path.Combine(SimulatorProduct.LegacyDataFolder, "secs", "log-formats"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "samples", "secs", "log-formats"),
        };

        /// <summary>
        /// 폴더들의 형식 파일을 읽는다. 맨 앞은 자동 형식이다. 이름이 같으면 앞 폴더의 것을 쓴다.
        /// 읽지 못한 형식 파일은 건너뛰고 까닭을 <paramref name="problems"/>에 적는다.
        /// </summary>
        public static IReadOnlyList<LogFormat> LoadFormats(IEnumerable<string> folders, ICollection<string> problems)
        {
            var formats = new List<LogFormat> { LogFormat.Auto };
            foreach (var folder in folders)
            {
                foreach (var format in LogFormat.LoadFolder(folder, problems))
                {
                    if (!formats.Any(f => string.Equals(f.Name, format.Name, StringComparison.OrdinalIgnoreCase))) formats.Add(format);
                }
            }

            return formats;
        }

        /// <summary>
        /// <c>--smd-from-log</c>: 로그 파일의 메시지에서 SMD 정의를 만들어 파일로 쓴다. 화면의 로그 뷰어 "SMD 만들기"와 같은 일을 한다.
        /// 있는 파일은 덮어쓰지 않는다.
        /// </summary>
        public static int SmdFromLog(HeadlessOptions options, TextWriter output)
        {
            if (options is null) throw new ArgumentNullException(nameof(options));
            if (output is null) throw new ArgumentNullException(nameof(output));
            int Fail(string text)
            {
                output.WriteLine("오류: " + text);
                return HeadlessExitCode.Settings;
            }

            var logPath = Path.GetFullPath(options.SmdFromLogPath!);
            if (!File.Exists(logPath)) return Fail("로그 파일이 없다(" + logPath + ").");
            var outPath = Path.GetFullPath(options.SmdOutPath ?? Path.ChangeExtension(logPath, ".smd"));
            if (File.Exists(outPath)) return Fail("만들 파일이 이미 있다(" + outPath + "). 덮어쓰지 않는다: --out으로 다른 이름을 주거나 그 파일을 치운 뒤 다시 한다.");

            var problems = new List<string>();
            var folders = options.LogFormatFolder is null ? DefaultFormatFolders() : new[] { Path.GetFullPath(options.LogFormatFolder) }.Concat(DefaultFormatFolders()).ToArray();
            var formats = LoadFormats(folders, problems);
            foreach (var problem in problems) output.WriteLine("경고: 로그 형식 파일을 읽지 못했다: " + problem);

            SmdFile? names = null;
            if (options.SmdNamesPath is not null)
            {
                try
                {
                    names = SmdFile.Load(Path.GetFullPath(options.SmdNamesPath));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SmdException || ex is System.Xml.XmlException)
                {
                    return Fail("이름을 가져올 SMD를 읽지 못했다(" + options.SmdNamesPath + "): " + ex.Message);
                }
            }

            LogFile log;
            try
            {
                var text = SecsLog.ReadText(logPath);
                if (options.LogFormatName is null)
                {
                    log = SecsLog.Detect(text, formats.Where(f => !ReferenceEquals(f, LogFormat.Auto)));
                }
                else
                {
                    var format = formats.FirstOrDefault(f => string.Equals(f.Name, options.LogFormatName, StringComparison.OrdinalIgnoreCase));
                    if (format is null)
                        return Fail("로그 형식 '" + options.LogFormatName + "'이 없다. 있는 형식: " + string.Join(", ", formats.Select(f => f.Name)) + ".");
                    log = new LogFile(format, SecsLog.Read(text, format));
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return Fail("로그 파일을 읽지 못했다(" + logPath + "): " + ex.Message);
            }

            var unreadable = log.Entries.Count(e => e.Problem is not null);
            output.WriteLine("로그 " + Path.GetFileName(logPath) + ": 형식 " + log.Format.Name + ", 메시지 " + log.Entries.Count + "개" +
                             (unreadable > 0 ? "(본문을 읽지 못한 것 " + unreadable + "개)" : string.Empty));
            if (log.Entries.Count == 0)
                return Fail("로그에서 메시지를 찾지 못했다. 형식이 다르면 형식 파일(*.json)을 만들어 --formats 폴더에 두거나 --log-format으로 고른다.");

            var result = Secs.SmdFromLog.Build(log.Entries, options.LogWriterIsHost ? EquipmentRole.Host : EquipmentRole.Equipment, names);
            foreach (var note in result.Notes) output.WriteLine("알림: " + note);
            if (result.File.Messages.Count == 0) return Fail("SMD로 만들 메시지가 없다.");

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
                result.File.Save(outPath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                return Fail("SMD를 쓰지 못했다(" + outPath + "): " + ex.Message);
            }

            output.WriteLine("로그의 메시지 " + result.Used + "개에서 정의 " + result.File.Messages.Count + "개를 만들었다: " + outPath);
            var found = SmdLint.Check(result.File);
            var toFix = found.Count(p => !p.IsNote);
            if (toFix > 0)
            {
                output.WriteLine("만든 SMD에 고칠 곳이 " + toFix + "군데 있다:");
                foreach (var problem in found.Where(p => !p.IsNote)) output.WriteLine("  " + problem);
            }

            output.WriteLine("이름과 값을 확인한 뒤 쓴다(SECS 창에서 열어 고친다).");
            return HeadlessExitCode.Ok;
        }
    }
}
