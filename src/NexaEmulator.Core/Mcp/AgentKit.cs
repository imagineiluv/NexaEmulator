using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using NexaEmulator.Configuration;
using NexaEmulator.Testing;

namespace NexaEmulator.Mcp
{
    /// <summary>
    /// 설비 폴더(설정 파일이 있는 폴더)에 NexaCoder가 읽을 에이전트 키트를 쓴다(<c>--init-agent</c>).
    /// <c>AGENTS.md</c>는 폴더의 파일, 규칙, 워크플로우를 쓰는 순서(레시피)를 모델에게 알리고,
    /// <c>nexacoder.json</c>은 에뮬레이터 MCP 서버, 고친 뒤 저절로 도는 검사(<c>build.checks</c>), 묻지 않을 읽기 도구를 정한다.
    /// 설정에서 장치·MAP·워크플로우 폴더를 읽어 채우고, 있는 파일은 덮어쓰지 않는다(<c>--update</c>면 옛 파일을 .bak으로 남기고 새로 쓴다).
    /// </summary>
    public static class AgentKit
    {
        public const string InstructionsFileName = "AGENTS.md";
        public const string ConfigFileName = "nexacoder.json";

        /// <summary>nexacoder.json의 MCP 서버 이름. NexaCoder는 도구 이름 앞에 이 이름을 붙인다(plc_emu_tags).</summary>
        public const string ServerName = "plc";

        /// <summary>AGENTS.md에 하나씩 적는 장치 수. 넘으면 나머지는 emu_devices로 보게 한다.</summary>
        public const int ListedDevices = 12;

        /// <summary>기대 파일 이름(설정 파일 폴더 바로 안의 것은 화면의 기대 시험 목록에 나온다. NexaCoder 자동 검사의 files에도 이 이름으로 적는다).</summary>
        public const string ExpectPattern = "*.expect.yaml";

        /// <summary>
        /// 키트의 자동 검사가 돌리는 기대 파일: 설정 파일 폴더와 하위 폴더 모두(숨은 폴더는 빼고). 모델이 기대 파일을 워크플로우 폴더 같은
        /// 하위 폴더에 써도 시험 없이 통과로 끝나지 않게 한다(8K 모델이 실제로 그랬다).
        /// </summary>
        public const string CheckedExpectPattern = ExpectationFile.AnyDepth + "/" + ExpectPattern;

        /// <summary>기대 시험 검사의 가장 짧은 제한 시간(초).</summary>
        public const int MinimumExpectSeconds = 300;

        /// <summary>기대 파일 하나를 띄우고 닫는 데 더 주는 시간(초).</summary>
        private const int PerFileSeconds = 15;

        /// <summary>장치 메모리·실행 상태를 바꾸지 않아 묻지 않고 쓰게 하는 도구. 띄우기·쓰기·실행·기대 시험은 묻는다.</summary>
        public static IReadOnlyList<string> UnaskedTools { get; } = new[] { "emu_devices", "emu_tags", "emu_nodes", "emu_check", "emu_read", "emu_log" };

        /// <summary>
        /// 키트가 모델에게 보이는 도구(nexacoder.json의 tools): 워크플로우와 기대 파일을 쓰는 데 드는 것만. 도구 설명은 요청마다 컨텍스트를 쓴다
        /// (12개 약 5천 자, 이 다섯 개 약 2천 자). 8K 컨텍스트 모델로 재 보니 도구와 규칙이 거의 다 차서 대화에 1천 토큰쯤만 남았다.
        /// </summary>
        public static IReadOnlyList<string> KitTools { get; } = new[] { "emu_devices", "emu_tags", "emu_nodes", "emu_check", "emu_expect" };

        /// <summary>NexaCoder에서 모델이 보는 도구 이름.</summary>
        public static string ToolName(string tool) => ServerName + "_" + tool;

        /// <summary>설비 폴더의 AGENTS.md.</summary>
        public static string Instructions(EmulatorSettings settings, string settingsPath)
        {
            if (settings is null) throw new ArgumentNullException(nameof(settings));
            var folder = FolderOf(settingsPath);
            var settingsName = Path.GetFileName(settingsPath);
            string T(string tool) => "`" + ToolName(tool) + "`";

            var text = new StringBuilder();
            text.Append("# 설비 PLC 에뮬레이터 설정 (NexaEmulator)\n\n");
            text.Append("이 폴더는 NexaEmulator가 흉내 내는 설비 PLC의 설정이다. 클라이언트(상위 프로그램)의 PLC 드라이버가 이 장치들에 붙어 신호를 주고받는다.\n");
            text.Append("`NexaEmulator.Console.exe ").Append(settingsName).Append(" --init-agent`가 쓴 파일이다. 고쳐 써도 된다.\n\n");

            text.Append("## 파일\n\n");
            text.Append("- `").Append(settingsName).Append("`: 장치 설정(이름, 받는 포트, MAP, 워크플로우 폴더).\n");
            foreach (var device in settings.Devices.Take(ListedDevices))
            {
                text.Append("  - ").Append(device.Name).Append(": 포트 ").Append(device.Port)
                    .Append(", MAP `").Append(Shown(folder, settings.Resolve(device.MapFile))).Append('`');
                if (settings.Resolve(device.IoConfigFile) is { } ioConfig) text.Append(", IOConfig `").Append(Shown(folder, ioConfig)).Append('`');
                text.Append(", 워크플로우 `").Append(Shown(folder, settings.Resolve(device.WorkflowFolder))).Append("/`\n");
            }

            if (settings.Devices.Count > ListedDevices)
                text.Append("  - 외 ").Append(settings.Devices.Count - ListedDevices).Append("대: ").Append(T("emu_devices")).Append("로 본다.\n");
            text.Append("- MAP(`*.xml`)과 IOConfig: 클라이언트와 맞춘 블록(태그)·항목의 주소와 형식. 클라이언트 쪽 정의라 고치지 않는다.\n");
            text.Append("- `*.workflow`: 장치가 클라이언트 신호에 답하는 순서(JSON). 한 파일에 하나다. 새 것은 그 장치의 워크플로우 폴더에 `이름.workflow`로 둔다(다른 확장자는 읽지 않는다).\n");
            text.Append("- `*.expect.yaml`: 기대 시험. 클라이언트처럼 쓰고 기다리는 단계와, 장치가 해야 할 응답을 적는다.\n\n");

            text.Append("## 규칙\n\n");
            text.Append("- 쓰는 것은 워크플로우와 기대 파일이다. 설정 파일, MAP, IOConfig는 사용자가 시킬 때만 고친다.\n");
            text.Append("- 블록·항목 이름은 MAP에 있는 것만 쓴다. 사양서의 신호 이름이 MAP과 다르면 ").Append(T("emu_tags")).Append("로 찾고, 찾지 못하면 지어내지 말고 사용자에게 묻는다.\n");
            text.Append("- 쓰기 전에 ").Append(T("emu_nodes")).Append("로 쓰는 법을 본다: 워크플로우는 `{\"part\": \"workflow\"}`(축약형과 노드의 포트·속성), 기대 파일은 `{\"part\": \"expect\"}`로 부른다. 둘은 모양이 다르다.\n");
            text.Append("- 고친 뒤 ").Append(T("emu_check")).Append("로 검사한다. 요청이 끝나면 NexaCoder가 같은 검사(`--check --strict`)를 저절로 돌리고, 실패하면 그 출력이 돌아온다. 경고도 실패다.\n");
            text.Append("- 동작은 기대 파일과 ").Append(T("emu_expect")).Append("로 확인한다. 같은 설정이 화면이나 서비스로 돌고 있으면 빈 포트에 따로 띄워 시험한다(그쪽은 닫지 않아도 되고 값이 섞이지 않는다).\n");
            text.Append("- 기대 파일은 설정 파일과 같은 폴더에 `이름.expect.yaml`로 둔다. 요청이 끝나면 NexaCoder가 이 폴더와 하위 폴더의 기대 파일을 모두 저절로 돌린다(`--expect ").Append(CheckedExpectPattern).Append(" --strict --free-ports`, 새로 만든 것도). 실패하면 기대 결과가 돌아온다.\n");
            text.Append('\n');

            text.Append("## Recipe: 워크플로우 (워크플로우, workflow, 시나리오, 시퀀스, 트리거, 기대 시험)\n");
            text.Append("1. ").Append(T("emu_devices")).Append("로 장치와 있는 워크플로우를 보고, 비슷한 워크플로우 하나를 읽는다.\n");
            text.Append("2. 사양서의 신호를 ").Append(T("emu_tags")).Append("로 MAP의 블록.항목에 맞춘다. 없는 이름은 사용자에게 묻는다.\n");
            text.Append("3. ").Append(T("emu_nodes")).Append(" `{\"part\": \"workflow\"}`로 쓰는 법을 보고, 축약형으로 그 장치의 워크플로우 폴더에 쓴다.\n");
            text.Append("4. ").Append(T("emu_check")).Append("로 검사하고 오류와 경고를 고친다.\n");
            text.Append("5. 기대 파일을 쓰고(쓰는 법은 ").Append(T("emu_nodes")).Append(" `{\"part\": \"expect\"}`) ").Append(T("emu_expect")).Append("로 돌린다. 실패하면 까닭과 진행 기록을 읽고 고친다.\n");
            return text.ToString();
        }

        /// <summary>
        /// 설비 폴더의 nexacoder.json(주석 있는 JSON). <paramref name="consolePath"/>는 MCP 서버와 검사로 띄울 콘솔 exe다.
        /// 설정 파일은 폴더 기준 이름으로 적는다(NexaCoder는 저장소 루트에서 띄운다).
        /// </summary>
        public static string Config(EmulatorSettings settings, string settingsPath, string consolePath)
        {
            if (settings is null) throw new ArgumentNullException(nameof(settings));
            if (string.IsNullOrWhiteSpace(consolePath)) throw new ArgumentException("콘솔 exe 경로가 비었다.", nameof(consolePath));
            var settingsName = Path.GetFileName(settingsPath);
            var command = Quote(consolePath) + " " + Quote(settingsName) + " --check --strict";
            var checkedFiles = CheckedFiles(settings, settingsPath);
            var checks = new List<string> { Check("emulator", checkedFiles, command, null) };
            // 기대 파일이 바뀌어도, 워크플로우·설정·MAP이 바뀌어도 폴더와 하위 폴더의 기대 파일을 모두 돌린다. 기대 파일이 없으면 띄우지 않고 통과로 끝난다.
            var expectCommand = Quote(consolePath) + " " + Quote(settingsName) + " --expect " + CheckedExpectPattern + " --strict --free-ports";
            checks.Add(Check("expect", checkedFiles.Concat(new[] { ExpectPattern }), expectCommand, CheckSeconds(settingsPath)));

            var text = new StringBuilder();
            text.Append("{\n");
            text.Append("  // NexaEmulator.Console.exe ").Append(settingsName).Append(" --init-agent가 썼다. AGENTS.md와 같이 쓴다. NexaCoder는 이 폴더에서 연다.\n");
            text.Append("  // NexaEmulator를 옮기면 아래의 exe 경로(MCP 서버와 검사마다)를 모두 고친다.\n");
            text.Append("  \"mcpServers\": {\n");
            text.Append("    // 에뮬레이터 도구(").Append(ToolName("emu_tags")).Append(" 등). 저장소 설정의 서버라 처음 시작할 때 묻는다.\n");
            text.Append("    ").Append(J(ServerName)).Append(": {\n");
            text.Append("      \"command\": ").Append(J(consolePath)).Append(",\n");
            text.Append("      \"args\": [").Append(J(settingsName)).Append(", \"--mcp\"],\n");
            text.Append("      // 모델에게 보일 도구. 도구 설명은 요청마다 컨텍스트를 써서 워크플로우·기대 파일에 드는 것만 둔다.\n");
            text.Append("      // 띄우기·쓰기·읽기·실행(emu_start, emu_write, emu_read, emu_run, emu_log, emu_api)도 쓰려면 이 줄을 지운다(컨텍스트가 넉넉한 모델).\n");
            text.Append("      \"tools\": [").Append(string.Join(", ", KitTools.Select(J))).Append("],\n");
            text.Append("      // 기대 시험은 기대 파일의 timeout만큼 걸린다.\n");
            text.Append("      \"timeoutSeconds\": 600\n");
            text.Append("    }\n");
            text.Append("  },\n");
            text.Append("  \"build\": {\n");
            text.Append("    // 이 파일들을 고친 요청이 끝나면 검사를 돌리고, 실패하면 출력을 모델에게 돌려 고치게 한다.\n");
            text.Append("    // 기대 시험(expect)은 빈 포트에 따로 띄워 돈다(--free-ports): 화면·서비스가 같은 설정을 띄워 둬도 된다.\n");
            text.Append("    // expect 검사는 이 폴더와 하위 폴더의 기대 파일(").Append(CheckedExpectPattern).Append(", .으로 시작하는 폴더와 다른 설정 파일이 있는 폴더는 빼고)을 모두 돌린다(파일마다 새로 띄운다). 기대 파일을 더 만들어도 고칠 것이 없다.\n");
            text.Append("    // 하위 폴더에 돌리지 않을 기대 파일을 두려면 아래 --expect의 ").Append(ExpectationFile.AnyDepth).Append("/를 지운다(그러면 이 폴더 바로 안의 것만 돈다).\n");
            text.Append("    // --strict: 장치가 답하지 않아도 통과하는 기대(then이 when보다 먼저 참)를 실패로 친다. 엉뚱한 신호를 본 기대 파일을 걸러 낸다.\n");
            text.Append("    \"checks\": [\n");
            text.Append(string.Join(",\n", checks)).Append('\n');
            text.Append("    ]\n");
            text.Append("  },\n");
            text.Append("  // 읽기만 하는 도구는 묻지 않는다. 띄우기, 쓰기, 실행, 기대 시험, 원격 제어 API는 묻는다.\n");
            text.Append("  \"permissions\": [\n");
            text.Append(string.Join(",\n", UnaskedTools.Select(tool =>
                "    { \"action\": \"mcp\", \"path\": " + J(ServerName + "/" + tool) + ", \"effect\": \"allow\" }")));
            text.Append("\n  ]\n");
            text.Append("}\n");
            return text.ToString();
        }

        /// <summary>
        /// 자동 검사가 볼 파일(NexaCoder build.checks의 files): 모든 워크플로우와, 폴더 안에 있는 설정·MAP·IOConfig 파일, 장치의 워크플로우 폴더에 있는 파일
        /// (이름을 <c>.workflow</c>로 끝내지 않은 워크플로우를 저장해도 검사가 돌아 그것을 말한다).
        /// '/'가 없으면 어느 폴더에서든 파일 이름과, 있으면 폴더 기준 경로와 맞춘다.
        /// </summary>
        public static IReadOnlyList<string> CheckedFiles(EmulatorSettings settings, string settingsPath)
        {
            if (settings is null) throw new ArgumentNullException(nameof(settings));
            var folder = FolderOf(settingsPath);
            var files = new List<string> { "*.workflow", Path.GetFileName(settingsPath) };
            foreach (var device in settings.Devices)
            {
                foreach (var path in new[] { settings.Resolve(device.MapFile), settings.Resolve(device.IoConfigFile) })
                {
                    if (path is null || Relative(folder, path) is not { } relative) continue;
                    if (!files.Contains(relative, StringComparer.OrdinalIgnoreCase)) files.Add(relative);
                }
            }

            foreach (var device in settings.Devices)
            {
                var workflows = settings.Resolve(string.IsNullOrWhiteSpace(device.WorkflowFolder) ? "workflows" : device.WorkflowFolder);
                if (workflows is null || Relative(folder, workflows)?.TrimEnd('/') is not { Length: > 0 } relative) continue;
                if (!files.Contains(relative + "/*", StringComparer.OrdinalIgnoreCase)) files.Add(relative + "/*");
            }

            return files;
        }

        /// <summary>설정 파일 폴더 바로 안의 기대 파일(<c>*.expect.yaml</c>, 이름 순, 파일 이름). 화면의 기대 시험 목록이 쓴다.</summary>
        public static IReadOnlyList<string> ExpectFiles(string settingsPath)
        {
            var folder = FolderOf(settingsPath);
            if (!Directory.Exists(folder)) return Array.Empty<string>();
            return ExpectationFile.Resolve(Path.Combine(folder, ExpectPattern)).Select(Path.GetFileName).ToList();
        }

        /// <summary>
        /// 자동 검사로 돌릴 기대 파일: 설정 파일 폴더와 하위 폴더의 <c>*.expect.yaml</c>(그 폴더 것 먼저, 설정 파일 폴더 기준 경로).
        /// 검사 하나가 <c>--expect **/*.expect.yaml --free-ports</c>로 모두 돌린다.
        /// </summary>
        public static IReadOnlyList<string> CheckedExpectFiles(string settingsPath)
        {
            var folder = FolderOf(settingsPath);
            if (!Directory.Exists(folder)) return Array.Empty<string>();
            return ExpectationFile.Resolve(Path.Combine(folder, CheckedExpectPattern)).Select(file => Relative(folder, file) ?? file).ToList();
        }

        /// <summary>build.checks 한 항목(주석 있는 JSON, 들여쓰기 6칸).</summary>
        private static string Check(string name, IEnumerable<string> files, string command, int? timeoutSeconds)
        {
            var text = new StringBuilder();
            text.Append("      {\n");
            text.Append("        \"name\": ").Append(J(name)).Append(",\n");
            text.Append("        \"files\": [").Append(string.Join(", ", files.Select(J))).Append("],\n");
            text.Append("        \"command\": ").Append(J(command));
            if (timeoutSeconds is int seconds)
                text.Append(",\n        // 지금 기대 파일들의 timeout에 띄우고 닫는 시간을 더했다(적어도 ").Append(MinimumExpectSeconds).Append("초). 기대 파일이 늘어 모자라면 늘린다.\n        \"timeoutSeconds\": ").Append(seconds);
            text.Append("\n      }");
            return text.ToString();
        }

        /// <summary>
        /// 기대 시험 검사의 제한 시간: 지금 있는 기대 파일마다 timeout과 띄우고 닫는 시간(<see cref="PerFileSeconds"/>초)을 더하고 60초를 더한다. 적어도 <see cref="MinimumExpectSeconds"/>초
        /// (기대 파일을 몇 개 더 만들어도 모자라지 않게). 읽지 못한 파일은 기본 timeout으로 잡는다(검사가 그 오류를 알린다).
        /// </summary>
        private static int CheckSeconds(string settingsPath)
        {
            var seconds = 60;
            foreach (var name in CheckedExpectFiles(settingsPath))
            {
                TimeSpan timeout;
                try
                {
                    timeout = ExpectationFile.Load(Path.Combine(FolderOf(settingsPath), name)).TimeoutValue;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is FormatException || ex is ArgumentException)
                {
                    timeout = ExpectationFile.DefaultTimeout;
                }

                seconds += (int)Math.Ceiling(timeout.TotalSeconds) + PerFileSeconds;
            }

            return Math.Max(seconds, MinimumExpectSeconds);
        }

        /// <summary>설정 파일 폴더 밖이라 자동 검사가 보지 못하는 MAP·IOConfig 파일.</summary>
        public static IReadOnlyList<string> OutsideFiles(EmulatorSettings settings, string settingsPath)
        {
            if (settings is null) throw new ArgumentNullException(nameof(settings));
            var folder = FolderOf(settingsPath);
            return settings.Devices
                .SelectMany(d => new[] { settings.Resolve(d.MapFile), settings.Resolve(d.IoConfigFile) })
                .Where(p => p != null && Relative(folder, p) is null)
                .Select(p => p!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// 두 파일을 설정 파일 폴더에 쓴다. 이미 있는 파일은 그대로 둔다. <paramref name="update"/>면 내용이 다른 파일은
        /// 옛 파일을 <c>이름.날짜-시각.bak</c>으로 옮겨 두고 새로 쓴다(같으면 건드리지 않는다).
        /// 쓰지 못하면 <see cref="IOException"/>이나 <see cref="UnauthorizedAccessException"/>.
        /// </summary>
        public static IReadOnlyList<KitFile> Write(EmulatorSettings settings, string settingsPath, string consolePath, bool update = false)
        {
            var folder = FolderOf(settingsPath);
            var files = new[]
            {
                (Path.Combine(folder, InstructionsFileName), Instructions(settings, settingsPath)),
                (Path.Combine(folder, ConfigFileName), Config(settings, settingsPath, consolePath)),
            };
            var result = new List<KitFile>();
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            foreach (var (path, text) in files)
            {
                var bytes = new UTF8Encoding(false).GetBytes(text.Replace("\n", "\r\n"));
                if (File.Exists(path))
                {
                    if (!update)
                    {
                        result.Add(new KitFile(path, KitFileStatus.Kept));
                        continue;
                    }

                    // 줄 끝과 BOM은 보지 않는다(편집기가 바꿨을 수 있다).
                    if (Normalize(File.ReadAllText(path)) == Normalize(text))
                    {
                        result.Add(new KitFile(path, KitFileStatus.Unchanged));
                        continue;
                    }

                    var backup = path + "." + stamp + ".bak";
                    for (var n = 2; File.Exists(backup); n++) backup = path + "." + stamp + "-" + n + ".bak";
                    File.Copy(path, backup);
                    File.WriteAllBytes(path, bytes);
                    result.Add(new KitFile(path, KitFileStatus.Updated, backup));
                    continue;
                }

                try
                {
                    using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    stream.Write(bytes, 0, bytes.Length);
                }
                catch (IOException) when (File.Exists(path))
                {
                    // 그 사이에 누가 만들었다: 덮어쓰지 않는다.
                    result.Add(new KitFile(path, KitFileStatus.Kept));
                    continue;
                }

                result.Add(new KitFile(path, KitFileStatus.Written));
            }

            return result;
        }

        private static string Normalize(string text) => text.TrimStart('\uFEFF').Replace("\r\n", "\n");


        private static string FolderOf(string settingsPath) =>
            Path.GetDirectoryName(Path.GetFullPath(settingsPath)) ?? Environment.CurrentDirectory;

        /// <summary><paramref name="path"/>가 <paramref name="folder"/> 안이면 '/'로 나눈 상대 경로, 밖이면 null.</summary>
        private static string? Relative(string folder, string path)
        {
            var root = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(path);
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;
            return full.Substring(root.Length).Replace(Path.DirectorySeparatorChar, '/');
        }

        /// <summary>AGENTS.md에 적는 경로: 폴더 안이면 상대 경로, 밖이면 전체 경로.</summary>
        private static string Shown(string folder, string? path) =>
            path is null ? string.Empty : Relative(folder, path)?.TrimEnd('/') ?? path;

        private static string Quote(string text) => text.IndexOfAny(new[] { ' ', '\t', '&', '(', ')', '^', '%', '!', ',', ';', '=' }) >= 0 ? "\"" + text + "\"" : text;

        private static readonly JsonSerializerOptions JsonText = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        private static string J(string text) => JsonSerializer.Serialize(text, JsonText);
    }

    /// <summary>키트 파일을 어떻게 했는지.</summary>
    public enum KitFileStatus
    {
        /// <summary>없어서 새로 썼다.</summary>
        Written,

        /// <summary>이미 있어 그대로 두었다(<c>--update</c> 없이).</summary>
        Kept,

        /// <summary>새로 쓸 내용과 같아 그대로 두었다.</summary>
        Unchanged,

        /// <summary>옛 파일을 .bak으로 옮겨 두고 새로 썼다.</summary>
        Updated,
    }

    /// <summary>키트 파일 하나: 전체 경로, 한 일, 옛 파일을 옮겨 둔 곳(<see cref="KitFileStatus.Updated"/>일 때).</summary>
    public sealed class KitFile
    {
        public KitFile(string path, KitFileStatus status, string? backupPath = null)
        {
            Path = path;
            Status = status;
            BackupPath = backupPath;
        }

        public string Path { get; }

        public KitFileStatus Status { get; }

        public string? BackupPath { get; }
    }
}
