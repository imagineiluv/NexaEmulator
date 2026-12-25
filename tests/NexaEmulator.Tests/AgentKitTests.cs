using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Configuration;
using NexaEmulator.Mcp;
using NexaEmulator.Runtime;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>
    /// <c>--init-agent</c>: 설비 폴더에 NexaCoder가 읽을 AGENTS.md와 nexacoder.json을 쓴다.
    /// 적은 도구 이름·레시피·설정 모양이 MCP 서버와 NexaCoder가 실제로 읽는 것과 맞는지 본다.
    /// </summary>
    public sealed class AgentKitTests
    {
        private const string ConsoleExe = @"C:\Program Files\NexaEmulator\NexaEmulator.Console.exe";

        /// <summary>NexaCoder(Agent/Recipes.cs)가 AGENTS.md에서 레시피를 찾는 식과 같다.</summary>
        private static readonly Regex RecipeSection = new Regex(
            @"^#{2,6}[ \t]*(?:recipe|레시피)[ \t]*:[ \t]*(?<name>[^(\r\n]+?)[ \t]*(?:\((?<words>[^)\r\n]*)\))?[ \t]*\r?\n(?<text>.*?)(?=^#|\z)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.Singleline);

        [Fact]
        public void Options_take_init_agent_only_with_a_settings_file()
        {
            Assert.True(HeadlessOptions.Parse(new[] { "emulator.yaml", "--init-agent" }).InitAgent);
            Assert.Contains("설정 파일", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "--init-agent" })).Message);
            Assert.Contains("--check는 --init-agent", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "emulator.yaml", "--init-agent", "--check" })).Message);
            Assert.Contains("--mcp는 --init-agent", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "emulator.yaml", "--init-agent", "--mcp" })).Message);
            Assert.Contains("--init-agent", HeadlessOptions.Usage);
        }

        [Fact]
        public async Task Instructions_describe_each_device_and_name_only_tools_the_server_has()
        {
            var path = TestSupport.Sample("scenario", "emulator.yaml");
            var settings = EmulatorSettings.Load(path);
            var text = AgentKit.Instructions(settings, path);

            Assert.Contains("- LOADER: 포트 5001, MAP `LOADER_MAP.xml`, 워크플로우 `workflows/LOADER/`", text);
            Assert.Contains("- UNLOADER: 포트 5003, MAP `UNLOADER_MAP.xml`, 워크플로우 `workflows/UNLOADER/`", text);
            Assert.Contains("`emulator.yaml`", text);
            Assert.Contains("- 기대 파일은 설정 파일과 같은 폴더에 `이름.expect.yaml`로 둔다. 요청이 끝나면 NexaCoder가 이 폴더와 하위 폴더의 기대 파일을 모두 저절로 돌린다(`--expect **/*.expect.yaml --strict --free-ports`, 새로 만든 것도).", text);

            await using var tools = new EmulatorTools(path);
            var names = tools.All.Select(t => AgentKit.ToolName(t.Name)).ToList();
            var named = Regex.Matches(text, AgentKit.ServerName + @"_emu_\w+").Cast<Match>().Select(m => m.Value).Distinct().ToList();
            Assert.NotEmpty(named);
            Assert.All(named, n => Assert.Contains(n, names));
            // 모델은 순서에 적힌 인수를 그대로 부른다. 워크플로우 쪽에도 part를 적어 둔다.
            Assert.Contains("3. `plc_emu_nodes` `{\"part\": \"workflow\"}`로 쓰는 법을 보고", text);
            // "part: expect"라고 적었더니 8K 모델이 그것을 기대 파일의 첫 줄로 썼다.
            Assert.DoesNotContain("part: ", text);
            foreach (var needed in new[] { "emu_devices", "emu_tags", "emu_nodes", "emu_check", "emu_expect" })
                Assert.Contains(AgentKit.ToolName(needed), named);
            // 키트는 이 도구들만 모델에게 보인다(nexacoder.json의 tools). AGENTS.md가 보이지 않는 도구를 시키면 안 된다.
            Assert.All(named, n => Assert.Contains(n, AgentKit.KitTools.Select(AgentKit.ToolName)));
            Assert.All(AgentKit.KitTools, name => Assert.Contains(tools.All, t => t.Name == name));

            // 묻지 않는 도구는 장치를 바꾸지 않는 것뿐이다.
            Assert.All(AgentKit.UnaskedTools, name => Assert.True(tools.All.Single(t => t.Name == name).ReadOnly, name));
        }

        [Fact]
        public void The_recipe_is_one_NexaCoder_finds()
        {
            var path = TestSupport.Sample("scenario", "emulator.yaml");
            var text = AgentKit.Instructions(EmulatorSettings.Load(path), path).Replace("\n", "\r\n") + "\r\n";

            var recipes = RecipeSection.Matches(text).Cast<Match>().ToList();
            var recipe = Assert.Single(recipes);
            Assert.Equal("워크플로우", recipe.Groups["name"].Value.Trim());
            var words = recipe.Groups["words"].Value.Split(',').Select(w => w.Trim()).ToList();
            Assert.Contains("워크플로우", words);
            Assert.Contains("workflow", words);
            var steps = recipe.Groups["text"].Value.Trim();
            Assert.True(steps.Length <= 1500, "레시피는 1500자까지 붙는다: " + steps.Length);
            Assert.StartsWith("1. ", steps);
            Assert.Contains("5. ", steps);
        }

        [Fact]
        public void Config_is_settings_NexaCoder_reads()
        {
            var path = TestSupport.Sample("scenario", "emulator.yaml");
            var settings = EmulatorSettings.Load(path);
            using var json = JsonDocument.Parse(AgentKit.Config(settings, path, ConsoleExe),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = json.RootElement;

            var server = root.GetProperty("mcpServers").GetProperty(AgentKit.ServerName);
            Assert.Equal(ConsoleExe, server.GetProperty("command").GetString());
            Assert.Equal(new[] { "emulator.yaml", "--mcp" }, server.GetProperty("args").EnumerateArray().Select(a => a.GetString()).ToArray());
            Assert.Equal(AgentKit.KitTools.ToArray(), server.GetProperty("tools").EnumerateArray().Select(a => a.GetString()!).ToArray());
            Assert.True(server.GetProperty("timeoutSeconds").GetInt32() >= 120);

            var checks = root.GetProperty("build").GetProperty("checks").EnumerateArray().ToList();
            Assert.Equal(2, checks.Count);
            var check = checks[0];
            Assert.Equal("emulator", check.GetProperty("name").GetString());
            Assert.Equal("\"" + ConsoleExe + "\" emulator.yaml --check --strict", check.GetProperty("command").GetString());
            var files = new[] { "*.workflow", "emulator.yaml", "LOADER_MAP.xml", "MAIN_MAP.xml", "UNLOADER_MAP.xml", "workflows/LOADER/*", "workflows/MAIN/*", "workflows/UNLOADER/*" };
            Assert.Equal(files, check.GetProperty("files").EnumerateArray().Select(f => f.GetString()).ToArray());
            Assert.False(check.TryGetProperty("timeoutSeconds", out _));

            // 검사 하나가 폴더의 기대 파일을 모두 빈 포트에 따로 띄워 돌린다. 제한 시간은 (30s + 15) + 60이 짧아 가장 짧은 300초.
            var expect = checks[1];
            Assert.Equal("expect", expect.GetProperty("name").GetString());
            Assert.Equal("\"" + ConsoleExe + "\" emulator.yaml --expect **/*.expect.yaml --strict --free-ports", expect.GetProperty("command").GetString());
            Assert.Equal(files.Concat(new[] { "*.expect.yaml" }), expect.GetProperty("files").EnumerateArray().Select(f => f.GetString()).ToArray());
            Assert.Equal(AgentKit.MinimumExpectSeconds, expect.GetProperty("timeoutSeconds").GetInt32());

            var rules = root.GetProperty("permissions").EnumerateArray().ToList();
            Assert.Equal(AgentKit.UnaskedTools.Select(t => AgentKit.ServerName + "/" + t), rules.Select(r => r.GetProperty("path").GetString()));
            Assert.All(rules, r =>
            {
                Assert.Equal("mcp", r.GetProperty("action").GetString());
                Assert.Equal("allow", r.GetProperty("effect").GetString());
            });
        }

        [Fact]
        public void Files_outside_the_folder_are_shown_whole_and_left_to_the_user()
        {
            using var folder = new TempFolder();
            var shared = Path.Combine(folder.Path, "shared");
            var equipment = Path.Combine(folder.Path, "설비 A");
            Directory.CreateDirectory(shared);
            Directory.CreateDirectory(Path.Combine(equipment, "maps"));
            var settingsPath = Path.Combine(equipment, "line.yaml");
            File.WriteAllText(settingsPath,
                "devices:\n" +
                "  - name: EQ01\n    port: 5001\n    mapFile: maps/EQ01_MAP.xml\n    workflowFolder: flows/EQ01\n" +
                "  - name: EQ02\n    port: 5002\n    mapFile: ../shared/EQ02_MAP.xml\n    ioConfigFile: maps/IOConfig.json\n    workflowFolder: flows/EQ02\n");
            var settings = EmulatorSettings.Load(settingsPath);

            Assert.Equal(new[] { "*.workflow", "line.yaml", "maps/EQ01_MAP.xml", "maps/IOConfig.json", "flows/EQ01/*", "flows/EQ02/*" }, AgentKit.CheckedFiles(settings, settingsPath));
            Assert.Equal(new[] { Path.Combine(shared, "EQ02_MAP.xml") }, AgentKit.OutsideFiles(settings, settingsPath));

            var text = AgentKit.Instructions(settings, settingsPath);
            Assert.Contains("- EQ01: 포트 5001, MAP `maps/EQ01_MAP.xml`, 워크플로우 `flows/EQ01/`", text);
            Assert.Contains("- EQ02: 포트 5002, MAP `" + Path.Combine(shared, "EQ02_MAP.xml") + "`, IOConfig `maps/IOConfig.json`, 워크플로우 `flows/EQ02/`", text);

            // 설정 파일 이름에 띄어쓰기가 있으면 검사 명령에서 따옴표로 묶는다.
            var spaced = Path.Combine(equipment, "line 2.yaml");
            File.Copy(settingsPath, spaced);
            Assert.Contains("\"command\": \"C:\\\\Tools\\\\NexaEmulator.Console.exe \\\"line 2.yaml\\\" --check --strict\"",
                AgentKit.Config(EmulatorSettings.Load(spaced), spaced, @"C:\Tools\NexaEmulator.Console.exe"));
        }

        [Fact]
        public void Many_devices_are_listed_up_to_a_limit()
        {
            using var folder = new TempFolder();
            var settingsPath = Path.Combine(folder.Path, "emulator.yaml");
            var yaml = new StringBuilder("devices:\n");
            for (var i = 1; i <= AgentKit.ListedDevices + 3; i++)
                yaml.Append("  - name: EQ").Append(i.ToString("00")).Append("\n    port: ").Append(5000 + i).Append("\n    mapFile: EQ_MAP.xml\n    workflowFolder: workflows/EQ").Append(i.ToString("00")).Append('\n');
            File.WriteAllText(settingsPath, yaml.ToString());

            var text = AgentKit.Instructions(EmulatorSettings.Load(settingsPath), settingsPath);
            Assert.Contains("- EQ12: 포트 5012", text);
            Assert.DoesNotContain("- EQ13:", text);
            Assert.Contains("외 3대: `" + AgentKit.ToolName("emu_devices") + "`로 본다.", text);
        }

        [Fact]
        public async Task Init_agent_writes_the_kit_once_and_warns_when_the_check_fails_now()
        {
            using var folder = new TempFolder();
            var workflows = Path.Combine(folder.Path, "workflows", "EQ01_PLC");
            Directory.CreateDirectory(workflows);
            foreach (var file in Directory.GetFiles(TestSupport.Sample("workflows", "EQ01_PLC"), "*.workflow"))
                File.Copy(file, Path.Combine(workflows, Path.GetFileName(file)));
            File.Copy(TestSupport.Sample("EQ01_PLC_MAP.xml"), Path.Combine(folder.Path, "EQ01_PLC_MAP.xml"));
            var settingsPath = Path.Combine(folder.Path, "emulator.yaml");
            // 포트 0은 경고다: --check --strict가 지금 실패한다.
            File.WriteAllText(settingsPath, "devices:\n  - name: EQ01_PLC\n    port: 0\n    mapFile: EQ01_PLC_MAP.xml\n    workflowFolder: workflows/EQ01_PLC\nlogs:\n  enabled: false\n");
            var options = HeadlessOptions.Parse(new[] { settingsPath, "--init-agent" });
            options.ConsolePath = ConsoleExe;

            var output = new StringWriter();
            Assert.Equal(HeadlessExitCode.Ok, await HeadlessRunner.RunAsync(options, output, CancellationToken.None));
            var instructions = Path.Combine(folder.Path, AgentKit.InstructionsFileName);
            var config = Path.Combine(folder.Path, AgentKit.ConfigFileName);
            Assert.Contains("썼다: " + instructions, output.ToString());
            Assert.Contains("썼다: " + config, output.ToString());
            Assert.Contains("자동 검사가 볼 파일: *.workflow, emulator.yaml, EQ01_PLC_MAP.xml", output.ToString());
            Assert.Contains("기대 시험도 자동 검사로 돈다(이 폴더와 하위 폴더의 *.expect.yaml 모두, 빈 포트에 따로 띄워서, 새로 만든 것도): 지금은 없다(만들면 들어간다)", output.ToString());
            Assert.Contains("경고: 지금 --check --strict가 실패한다(오류 0개, 경고 1개)", output.ToString());
            Assert.Contains("--expect **/*.expect.yaml --strict --free-ports", File.ReadAllText(config));
            Assert.Contains("\r\n", File.ReadAllText(instructions));
            Assert.DoesNotContain("\r\r", File.ReadAllText(config));
            Assert.Contains(JsonSerializer.Serialize(ConsoleExe), File.ReadAllText(config));

            // 두 번째에는 고친 파일을 그대로 둔다.
            File.WriteAllText(instructions, "# 내가 고쳤다\n");
            output = new StringWriter();
            Assert.Equal(HeadlessExitCode.Ok, await HeadlessRunner.RunAsync(options, output, CancellationToken.None));
            Assert.Contains("이미 있어 그대로 두었다: " + instructions, output.ToString());
            Assert.Contains("이미 있어 그대로 두었다: " + config, output.ToString());
            Assert.Contains("(새 내용으로 바꾸려면 --init-agent --update. 옛 파일은 .bak으로 남긴다)", output.ToString());
            Assert.Equal("# 내가 고쳤다\n", File.ReadAllText(instructions));
        }

        /// <summary>--update는 새 내용과 다른 키트 파일만 옛 것을 .bak으로 남기고 새로 쓴다. 같은 파일(줄 끝만 다른 것도)은 건드리지 않는다.</summary>
        [Fact]
        public async Task Init_agent_update_rewrites_only_files_that_differ_and_keeps_a_backup()
        {
            using var folder = new TempFolder();
            File.Copy(TestSupport.Sample("EQ01_PLC_MAP.xml"), Path.Combine(folder.Path, "EQ01_PLC_MAP.xml"));
            var settingsPath = Path.Combine(folder.Path, "emulator.yaml");
            File.WriteAllText(settingsPath, "devices:\n  - name: EQ01_PLC\n    listenAddress: 127.0.0.1\n    port: 5099\n    mapFile: EQ01_PLC_MAP.xml\n    workflowFolder: workflows/EQ01_PLC\nlogs:\n  enabled: false\n");
            var instructions = Path.Combine(folder.Path, AgentKit.InstructionsFileName);
            var config = Path.Combine(folder.Path, AgentKit.ConfigFileName);
            var settings = EmulatorSettings.Load(settingsPath);

            // 옛 버전이 쓴 키트: AGENTS.md는 사용자가 고쳤고, nexacoder.json은 같은 내용을 LF로 저장했다.
            File.WriteAllText(instructions, "# 옛 키트\n내가 더한 줄\n");
            File.WriteAllText(config, AgentKit.Config(settings, settingsPath, ConsoleExe));
            var options = HeadlessOptions.Parse(new[] { settingsPath, "--init-agent", "--update" });
            Assert.True(options.UpdateKit);
            options.ConsolePath = ConsoleExe;

            var output = new StringWriter();
            Assert.Equal(HeadlessExitCode.Ok, await HeadlessRunner.RunAsync(options, output, CancellationToken.None));
            var backup = Assert.Single(Directory.GetFiles(folder.Path, AgentKit.InstructionsFileName + ".*.bak"));
            Assert.Matches(@"^AGENTS\.md\.\d{8}-\d{6}\.bak$", Path.GetFileName(backup));
            Assert.Equal("# 옛 키트\n내가 더한 줄\n", File.ReadAllText(backup));
            Assert.Equal(AgentKit.Instructions(settings, settingsPath).Replace("\n", "\r\n"), File.ReadAllText(instructions));
            Assert.Contains("새 내용으로 바꿨다: " + instructions + " (옛 파일은 " + Path.GetFileName(backup) + ". 고쳐 썼던 것이 있으면 거기서 옮긴다)", output.ToString());
            Assert.Contains("이미 새 내용과 같다: " + config, output.ToString());
            Assert.Empty(Directory.GetFiles(folder.Path, AgentKit.ConfigFileName + ".*.bak"));

            // 한 번 더 부르면 둘 다 같다. 같은 초에 다시 바뀌어도 .bak을 덮어쓰지 않는다.
            output = new StringWriter();
            Assert.Equal(HeadlessExitCode.Ok, await HeadlessRunner.RunAsync(options, output, CancellationToken.None));
            Assert.Contains("이미 새 내용과 같다: " + instructions, output.ToString());
            File.WriteAllText(instructions, "# 또 고쳤다\n");
            Assert.Equal(KitFileStatus.Updated, AgentKit.Write(settings, settingsPath, ConsoleExe, update: true)[0].Status);
            File.WriteAllText(instructions, "# 또또 고쳤다\n");
            Assert.Equal(KitFileStatus.Updated, AgentKit.Write(settings, settingsPath, ConsoleExe, update: true)[0].Status);
            var backups = Directory.GetFiles(folder.Path, AgentKit.InstructionsFileName + ".*.bak").Select(File.ReadAllText).ToList();
            Assert.Contains("# 옛 키트\n내가 더한 줄\n", backups);
            Assert.Contains("# 또 고쳤다\n", backups);
            Assert.Contains("# 또또 고쳤다\n", backups);

            Assert.Contains("--update는 --init-agent와 같이 쓴다", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { settingsPath, "--update" })).Message);
            Assert.Contains("--expect는 --init-agent와 같이 쓰지 않는다", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { settingsPath, "--init-agent", "--update", "--expect", "a.expect.yaml" })).Message);
        }

        [Fact]
        public async Task Init_agent_says_nothing_about_a_check_that_passes()
        {
            using var folder = new TempFolder();
            var workflows = Path.Combine(folder.Path, "workflows", "EQ01_PLC");
            Directory.CreateDirectory(workflows);
            foreach (var file in Directory.GetFiles(TestSupport.Sample("workflows", "EQ01_PLC"), "*.workflow"))
                File.Copy(file, Path.Combine(workflows, Path.GetFileName(file)));
            File.Copy(TestSupport.Sample("EQ01_PLC_MAP.xml"), Path.Combine(folder.Path, "EQ01_PLC_MAP.xml"));
            var settingsPath = Path.Combine(folder.Path, "emulator.yaml");
            File.WriteAllText(settingsPath, "devices:\n  - name: EQ01_PLC\n    listenAddress: 127.0.0.1\n    port: 5099\n    mapFile: EQ01_PLC_MAP.xml\n    workflowFolder: workflows/EQ01_PLC\nlogs:\n  enabled: false\n");
            var options = HeadlessOptions.Parse(new[] { settingsPath, "--init-agent" });
            options.ConsolePath = ConsoleExe;

            var output = new StringWriter();
            Assert.Equal(HeadlessExitCode.Ok, await HeadlessRunner.RunAsync(options, output, CancellationToken.None));
            Assert.DoesNotContain("경고", output.ToString());
            Assert.DoesNotContain("오류", output.ToString());
        }

        /// <summary>
        /// 검사 하나가 폴더와 하위 폴더의 *.expect.yaml을 모두 돌린다(숨은 폴더와 다른 설정 파일이 있는 폴더는 빼고). 화면의 목록은 폴더 바로 안의 것만이다. 제한 시간은 지금 기대 파일마다 timeout + 15초에 60초를 더한 것(적어도 300초).
        /// 읽지 못하는 기대 파일은 기본 timeout(60s)으로 잡는다(검사가 그 오류를 알린다).
        /// </summary>
        [Fact]
        public async Task One_expect_check_runs_every_expect_file_in_the_folder()
        {
            using var folder = new TempFolder();
            var settingsPath = Path.Combine(folder.Path, "emulator.yaml");
            File.WriteAllText(settingsPath, "devices:\n  - name: EQ01\n    port: 5001\n    mapFile: EQ_MAP.xml\n    workflowFolder: workflows/EQ01\n");
            File.WriteAllText(Path.Combine(folder.Path, "b.expect.yaml"), "timeout: 2m\nexpectations:\n  - name: x\n    then: A.B = 1\n");
            File.WriteAllText(Path.Combine(folder.Path, "a.expect.yaml"), "timeout: [\n");
            File.WriteAllText(Path.Combine(folder.Path, "z.expect.yaml"), "timeout: 10m\nexpectations:\n  - name: x\n    then: A.B = 1\n");
            File.WriteAllText(Path.Combine(folder.Path, "notes.yaml"), "x: 1\n");
            // 모델이 기대 파일을 워크플로우 폴더에 써도 자동 검사가 돌린다(8K 모델이 실제로 그랬고, 돌리지 않아 통과로 끝났다).
            Directory.CreateDirectory(Path.Combine(folder.Path, "workflows", "EQ01"));
            File.WriteAllText(Path.Combine(folder.Path, "workflows", "EQ01", "c.expect.yaml"), "timeout: 1s\nexpectations:\n  - name: x\n    then: A.B = 1\n");
            // 다른 설정 파일이 있는 폴더(다른 설비)와 숨은 폴더는 보지 않는다.
            Directory.CreateDirectory(Path.Combine(folder.Path, "other"));
            File.WriteAllText(Path.Combine(folder.Path, "other", "emulator.yaml"), "devices: []\n");
            File.WriteAllText(Path.Combine(folder.Path, "other", "d.expect.yaml"), "timeout: 9m\n");
            Directory.CreateDirectory(Path.Combine(folder.Path, ".nexacoder"));
            File.WriteAllText(Path.Combine(folder.Path, ".nexacoder", "e.expect.yaml"), "timeout: 9m\n");
            var settings = EmulatorSettings.Load(settingsPath);

            Assert.Equal(new[] { "a.expect.yaml", "b.expect.yaml", "z.expect.yaml" }, AgentKit.ExpectFiles(settingsPath));
            Assert.Equal(new[] { "a.expect.yaml", "b.expect.yaml", "z.expect.yaml", "workflows/EQ01/c.expect.yaml" }, AgentKit.CheckedExpectFiles(settingsPath));
            using var json = JsonDocument.Parse(AgentKit.Config(settings, settingsPath, ConsoleExe),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
            var checks = json.RootElement.GetProperty("build").GetProperty("checks").EnumerateArray().ToList();
            Assert.Equal(new[] { "emulator", "expect" }, checks.Select(c => c.GetProperty("name").GetString()));
            Assert.Equal(60 + (60 + 15) + (120 + 15) + (600 + 15) + (1 + 15), checks[1].GetProperty("timeoutSeconds").GetInt32());

            // 기대 파일이 하나뿐이고 짧으면 가장 짧은 제한 시간.
            File.Delete(Path.Combine(folder.Path, "z.expect.yaml"));
            using var shorter = JsonDocument.Parse(AgentKit.Config(settings, settingsPath, ConsoleExe), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
            Assert.Equal(AgentKit.MinimumExpectSeconds, shorter.RootElement.GetProperty("build").GetProperty("checks")[1].GetProperty("timeoutSeconds").GetInt32());

            var options = HeadlessOptions.Parse(new[] { settingsPath, "--init-agent" });
            options.ConsolePath = ConsoleExe;
            var output = new StringWriter();
            Assert.Equal(HeadlessExitCode.Ok, await HeadlessRunner.RunAsync(options, output, CancellationToken.None));
            Assert.Contains("기대 시험도 자동 검사로 돈다(이 폴더와 하위 폴더의 *.expect.yaml 모두, 빈 포트에 따로 띄워서, 새로 만든 것도): 지금 3개(a.expect.yaml, b.expect.yaml, workflows/EQ01/c.expect.yaml)", output.ToString());
        }

        /// <summary>키트가 시나리오 샘플에 적는 기대 시험 검사는 그대로 돌려 통과한다(빈 포트라 화면이 같은 설정을 띄워 둬도 된다).</summary>
        [Fact]
        public async Task The_expect_check_the_kit_writes_passes_on_the_scenario_sample()
        {
            var path = TestSupport.Sample("scenario", "emulator.yaml");
            using var json = JsonDocument.Parse(AgentKit.Config(EmulatorSettings.Load(path), path, ConsoleExe),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
            var command = json.RootElement.GetProperty("build").GetProperty("checks")[1].GetProperty("command").GetString()!;
            var args = command.Substring(command.IndexOf("\" ", StringComparison.Ordinal) + 2).Split(' ')
                .Select(a => a.EndsWith(".yaml", StringComparison.Ordinal) ? TestSupport.Sample("scenario", a) : a).ToArray();
            Assert.Equal(new[] { path, "--expect", TestSupport.Sample("scenario", "**/*.expect.yaml"), "--strict", "--free-ports" }, args);

            var output = new StringWriter();
            var code = await HeadlessRunner.RunAsync(HeadlessOptions.Parse(args), output, CancellationToken.None);
            Assert.True(code == HeadlessExitCode.Ok, output.ToString());
            Assert.Contains("기대 10개 중 10개 통과, 0개 실패(모두 정해졌다", output.ToString());
        }

        private sealed class TempFolder : IDisposable
        {
            public TempFolder()
            {
                Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nexa-kit-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path);
            }

            public string Path { get; }

            public void Dispose()
            {
                try
                {
                    Directory.Delete(Path, true);
                }
                catch (IOException)
                {
                    // 남으면 임시 폴더에 둔다.
                }
            }
        }
    }
}
