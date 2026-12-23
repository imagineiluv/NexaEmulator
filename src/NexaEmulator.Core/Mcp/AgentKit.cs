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
    /// 설정에서 장치·MAP·워크플로우 폴더를 읽어 채우고, 있는 파일은 덮어쓰지 않는다.
    /// </summary>
    public static class AgentKit
    {
        public const string InstructionsFileName = "AGENTS.md";
        public const string ConfigFileName = "nexacoder.json";

        /// <summary>nexacoder.json의 MCP 서버 이름. NexaCoder는 도구 이름 앞에 이 이름을 붙인다(plc_emu_tags).</summary>
        public const string ServerName = "plc";

        /// <summary>AGENTS.md에 하나씩 적는 장치 수. 넘으면 나머지는 emu_devices로 보게 한다.</summary>
        public const int ListedDevices = 12;

        /// <summary>장치 메모리·실행 상태를 바꾸지 않아 묻지 않고 쓰게 하는 도구. 띄우기·쓰기·실행·기대 시험은 묻는다.</summary>
        public static IReadOnlyList<string> UnaskedTools { get; } = new[] { "emu_devices", "emu_tags", "emu_nodes", "emu_check", "emu_read", "emu_log" };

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
            text.Append("- `*.workflow`: 장치가 클라이언트 신호에 답하는 순서(JSON). 한 파일에 하나다. 새 것은 그 장치의 워크플로우 폴더에 둔다.\n");
            text.Append("- `*.expect.yaml`: 기대 시험. 클라이언트처럼 쓰고 기다리는 단계와, 장치가 해야 할 응답을 적는다.\n\n");

            text.Append("## 규칙\n\n");
            text.Append("- 쓰는 것은 워크플로우와 기대 파일이다. 설정 파일, MAP, IOConfig는 사용자가 시킬 때만 고친다.\n");
            text.Append("- 블록·항목 이름은 MAP에 있는 것만 쓴다. 사양서의 신호 이름이 MAP과 다르면 ").Append(T("emu_tags")).Append("로 찾고, 찾지 못하면 지어내지 말고 사용자에게 묻는다.\n");
            text.Append("- 쓰기 전에 ").Append(T("emu_nodes")).Append("로 쓰는 법(축약형)과 노드(포트, 속성)를 본다.\n");
            text.Append("- 고친 뒤 ").Append(T("emu_check")).Append("로 검사한다. 요청이 끝나면 NexaCoder가 같은 검사(`--check --strict`)를 저절로 돌리고, 실패하면 그 출력이 돌아온다. 경고도 실패다.\n");
            text.Append("- 동작은 기대 파일과 ").Append(T("emu_expect")).Append("로 확인한다. 같은 설정이 화면이나 서비스로 돌고 있으면 빈 포트에 따로 띄워 시험한다(그쪽은 닫지 않아도 되고 값이 섞이지 않는다).\n");
            var expects = ExpectFiles(settingsPath);
            if (expects.Count > 0)
                text.Append("- 기대 파일 ").Append(string.Join(", ", expects.Select(e => "`" + e + "`"))).Append("도 요청이 끝나면 NexaCoder가 저절로 돌린다(`--expect … --free-ports`). 실패하면 기대 결과가 돌아온다. 새로 만든 기대 파일은 저절로 돌지 않으니 ").Append(T("emu_expect")).Append("로 돌린다.\n");
            text.Append('\n');

            text.Append("## Recipe: 워크플로우 (워크플로우, workflow, 시나리오, 시퀀스, 트리거, 기대 시험)\n");
            text.Append("1. ").Append(T("emu_devices")).Append("로 장치와 있는 워크플로우를 보고, 비슷한 워크플로우 하나를 읽는다.\n");
            text.Append("2. 사양서의 신호를 ").Append(T("emu_tags")).Append("로 MAP의 블록.항목에 맞춘다. 없는 이름은 사용자에게 묻는다.\n");
            text.Append("3. ").Append(T("emu_nodes")).Append("를 보고, 축약형으로 그 장치의 워크플로우 폴더에 쓴다.\n");
            text.Append("4. ").Append(T("emu_check")).Append("로 검사하고 오류와 경고를 고친다.\n");
            text.Append("5. 기대 파일을 쓰고 ").Append(T("emu_expect")).Append("로 돌린다. 실패하면 까닭과 진행 기록을 읽고 고친다.\n");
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
            foreach (var expect in ExpectFiles(settingsPath))
            {
                // 기대 파일이 바뀌어도, 워크플로우·설정·MAP이 바뀌어도 돈다.
                var expectCommand = Quote(consolePath) + " " + Quote(settingsName) + " --expect " + Quote(expect) + " --free-ports";
                checks.Add(Check("expect " + expect, checkedFiles.Concat(new[] { expect }), expectCommand, CheckSeconds(Path.Combine(FolderOf(settingsPath), expect))));
            }

            var text = new StringBuilder();
            text.Append("{\n");
            text.Append("  // NexaEmulator.Console.exe ").Append(settingsName).Append(" --init-agent가 썼다. AGENTS.md와 같이 쓴다. NexaCoder는 이 폴더에서 연다.\n");
            text.Append("  // NexaEmulator를 옮기면 아래의 exe 경로(MCP 서버와 검사마다)를 모두 고친다.\n");
            text.Append("  \"mcpServers\": {\n");
            text.Append("    // 에뮬레이터 도구(").Append(ToolName("emu_tags")).Append(" 등). 저장소 설정의 서버라 처음 시작할 때 묻는다.\n");
            text.Append("    ").Append(J(ServerName)).Append(": {\n");
            text.Append("      \"command\": ").Append(J(consolePath)).Append(",\n");
            text.Append("      \"args\": [").Append(J(settingsName)).Append(", \"--mcp\"],\n");
            text.Append("      // 기대 시험은 기대 파일의 timeout만큼 걸린다.\n");
            text.Append("      \"timeoutSeconds\": 600\n");
            text.Append("    }\n");
            text.Append("  },\n");
            text.Append("  \"build\": {\n");
            text.Append("    // 이 파일들을 고친 요청이 끝나면 검사를 돌리고, 실패하면 출력을 모델에게 돌려 고치게 한다.\n");
            text.Append("    // 기대 시험(expect)은 빈 포트에 따로 띄워 돈다(--free-ports): 화면·서비스가 같은 설정을 띄워 둬도 된다.\n");
            text.Append("    // 기대 파일을 더 만들면 expect 검사를 같은 꼴로 더한다.\n");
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
        /// 자동 검사가 볼 파일(NexaCoder build.checks의 files): 모든 워크플로우와, 폴더 안에 있는 설정·MAP·IOConfig 파일.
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

            return files;
        }

        /// <summary>
        /// 자동 검사로 돌릴 기대 파일: 설정 파일 폴더 바로 안의 <c>*.expect.yaml</c>(이름 순).
        /// 하나마다 <c>--expect 파일 --free-ports</c> 검사를 둔다.
        /// </summary>
        public static IReadOnlyList<string> ExpectFiles(string settingsPath)
        {
            var folder = FolderOf(settingsPath);
            if (!Directory.Exists(folder)) return Array.Empty<string>();
            return Directory.GetFiles(folder, "*.expect.yaml")
                .Select(Path.GetFileName)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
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
                text.Append(",\n        // 기대 파일의 timeout에 띄우고 닫는 시간을 더했다.\n        \"timeoutSeconds\": ").Append(seconds);
            text.Append("\n      }");
            return text.ToString();
        }

        /// <summary>기대 시험 검사의 제한 시간: 기대 파일의 timeout + 60초. 읽지 못하면 기본 timeout으로 잡는다(검사가 그 오류를 알린다).</summary>
        private static int CheckSeconds(string expectPath)
        {
            TimeSpan timeout;
            try
            {
                timeout = ExpectationFile.Load(expectPath).TimeoutValue;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is FormatException || ex is ArgumentException)
            {
                timeout = ExpectationFile.DefaultTimeout;
            }

            return (int)Math.Ceiling(timeout.TotalSeconds) + 60;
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
        /// 두 파일을 설정 파일 폴더에 쓴다. 이미 있는 파일은 그대로 둔다. 파일마다 (전체 경로, 썼는지)를 돌려준다.
        /// 쓰지 못하면 <see cref="IOException"/>이나 <see cref="UnauthorizedAccessException"/>.
        /// </summary>
        public static IReadOnlyList<(string Path, bool Written)> Write(EmulatorSettings settings, string settingsPath, string consolePath)
        {
            var folder = FolderOf(settingsPath);
            var files = new[]
            {
                (Path.Combine(folder, InstructionsFileName), Instructions(settings, settingsPath)),
                (Path.Combine(folder, ConfigFileName), Config(settings, settingsPath, consolePath)),
            };
            var result = new List<(string, bool)>();
            foreach (var (path, text) in files)
            {
                if (File.Exists(path))
                {
                    result.Add((path, false));
                    continue;
                }

                try
                {
                    using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    var bytes = new UTF8Encoding(false).GetBytes(text.Replace("\n", "\r\n"));
                    stream.Write(bytes, 0, bytes.Length);
                }
                catch (IOException) when (File.Exists(path))
                {
                    // 그 사이에 누가 만들었다: 덮어쓰지 않는다.
                    result.Add((path, false));
                    continue;
                }

                result.Add((path, true));
            }

            return result;
        }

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
}
