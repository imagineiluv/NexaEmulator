using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Mcp;
using NexaEmulator.Runtime;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>
    /// <c>--mcp</c>: stdio MCP 서버. 한 줄에 JSON-RPC 하나를 주고받고, 작성 도구는 설정 파일을 새로 읽으며,
    /// 실행 도구는 원격 제어 API로 띄운(붙은) 장치를 다룬다.
    /// </summary>
    public sealed class McpServerTests
    {
        [Fact]
        public void Options_take_mcp_only_with_a_settings_file()
        {
            Assert.True(HeadlessOptions.Parse(new[] { "emulator.yaml", "--mcp" }).Mcp);
            Assert.Contains("설정 파일", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "--mcp" })).Message);
            Assert.Contains("--check는 --mcp", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "emulator.yaml", "--mcp", "--check" })).Message);
            Assert.Contains("--mcp는 --replay", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "--replay", "a.log", "--target", "127.0.0.1:5000", "--mcp" })).Message);
            Assert.Contains("--mcp", HeadlessOptions.Usage);
        }

        [Fact]
        public async Task Initialize_agrees_on_a_protocol_version_and_lists_the_tools()
        {
            using var folder = new SampleFolder();
            await using var mcp = new Harness(folder.Settings);

            var init = await mcp.RequestAsync("initialize", new JsonObject { ["protocolVersion"] = "2025-03-26", ["capabilities"] = new JsonObject(), ["clientInfo"] = new JsonObject { ["name"] = "t", ["version"] = "1" } });
            Assert.Equal("2025-03-26", (string?)init["result"]!["protocolVersion"]);
            Assert.Equal("NexaEmulator", (string?)init["result"]!["serverInfo"]!["name"]);
            Assert.Contains("일하는 순서", (string?)init["result"]!["instructions"]);
            var newer = await mcp.RequestAsync("initialize", new JsonObject { ["protocolVersion"] = "2099-01-01" });
            Assert.Equal(McpServer.LatestProtocolVersion, (string?)newer["result"]!["protocolVersion"]);
            mcp.Send("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");

            var tools = ((JsonArray)(await mcp.RequestAsync("tools/list"))["result"]!["tools"]!).Cast<JsonObject>().ToList();
            Assert.Equal(new[] { "emu_devices", "emu_tags", "emu_nodes", "emu_check", "emu_expect", "emu_start", "emu_stop", "emu_read", "emu_write", "emu_run", "emu_log", "emu_api" },
                tools.Select(t => (string?)t["name"]));
            Assert.All(tools, t => Assert.Equal("object", (string?)t["inputSchema"]!["type"]));
            Assert.All(tools, t => Assert.True(((string?)t["description"])!.Length < 2000, (string?)t["name"] + " 설명이 길다"));
            bool ReadOnly(string name) => (bool)tools.Single(t => (string?)t["name"] == name)["annotations"]!["readOnlyHint"]!;
            Assert.True(ReadOnly("emu_check"));
            Assert.True(ReadOnly("emu_read"));
            Assert.False(ReadOnly("emu_write"));
            Assert.False(ReadOnly("emu_expect"));
            var write = tools.Single(t => (string?)t["name"] == "emu_write");
            Assert.Equal(new[] { "client", "emulator" }, ((JsonArray)write["inputSchema"]!["properties"]!["as"]!["enum"]!).Select(v => (string?)v));
            Assert.Equal(new[] { "writes" }, ((JsonArray)write["inputSchema"]!["required"]!).Select(v => (string?)v));
        }

        [Fact]
        public async Task Bad_messages_get_json_rpc_errors_and_notifications_get_no_answer()
        {
            using var folder = new SampleFolder();
            await using var mcp = new Harness(folder.Settings);

            mcp.Send("not json");
            mcp.Send("[1, 2]");
            mcp.Send("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
            Assert.Empty((JsonObject)(await mcp.RequestAsync("ping"))["result"]!);
            var withoutId = await mcp.UnmatchedAsync(2);
            Assert.Equal(new[] { McpServer.ParseError, McpServer.InvalidRequest }, withoutId.Select(e => (int)e["error"]!["code"]!));
            Assert.All(withoutId, e => Assert.Null(e["id"]));

            Assert.Equal(McpServer.MethodNotFound, (int)(await mcp.RequestAsync("resources/list"))["error"]!["code"]!);
            var unknown = await mcp.RequestAsync("tools/call", new JsonObject { ["name"] = "emu_nope" });
            Assert.Equal(McpServer.InvalidParams, (int)unknown["error"]!["code"]!);
            Assert.Contains("emu_devices", (string?)unknown["error"]!["message"]);

            // 인자가 틀리면 프로토콜 오류가 아니라 도구 오류(isError)로 돌려준다. 모델이 고쳐서 다시 부른다.
            var (text, isError) = await mcp.CallAsync("emu_tags", new JsonObject { ["max"] = "많이" });
            Assert.True(isError);
            Assert.Equal("max는 정수다.", text);
        }

        [Fact]
        public async Task Tags_found_by_a_map_note_show_the_note()
        {
            // 읽기만 한다(장치를 띄우지 않는다). 예제 MAP은 블록마다 주석으로 뜻을 적어 두었다.
            await using var mcp = new Harness(TestSupport.Sample("scenario", "emulator.yaml"));

            var (korean, isError) = await mcp.CallAsync("emu_tags", new JsonObject { ["device"] = "UNLOADER", ["query"] = "포트 상태 요청" });
            Assert.False(isError);
            Assert.Contains("REQUEST_PORT_STATE_BLOCK  D1021  항목 1개  설명: 포트 상태 요청 / 클라이언트 3(요청)", korean);

            var (english, _) = await mcp.CallAsync("emu_tags", new JsonObject { ["device"] = "UNLOADER", ["query"] = "port status req" });
            Assert.Contains("REQUEST_PORT_STATE_BLOCK  D1021  항목 1개  설명: 포트 상태 요청 / 클라이언트 3(요청)", english);

            // 이름으로 찾아도 블록 줄에는 설명이 있다(항목 줄에는 없다). 8B 모델은 'port'로 찾은 목록에서 요청에 적힌 신호를 못 알아봤다.
            var (port, _) = await mcp.CallAsync("emu_tags", new JsonObject { ["device"] = "UNLOADER", ["query"] = "port" });
            Assert.Contains("REQUEST_PORT_STATE_BLOCK  D1021  항목 1개  설명: 포트 상태 요청", port);
            Assert.Contains("REQUEST_PORT_STATE_BLOCK.REQUEST_PORT_STATE  D1021  I\n", port);
            var (whole, _) = await mcp.CallAsync("emu_tags", new JsonObject { ["device"] = "UNLOADER" });
            Assert.DoesNotContain("설명:", whole);
        }

        /// <summary>
        /// 어느 장치의 신호인지 모르고 찾을 수 있다. "device를 적는다"는 오류를 받은 8B 모델은 다시 부르지 않고 사용자에게 장치를 물었다.
        /// </summary>
        [Fact]
        public async Task Tags_are_looked_for_in_every_device_when_none_is_named()
        {
            await using var mcp = new Harness(TestSupport.Sample("scenario", "emulator.yaml"));

            var (one, isError) = await mcp.CallAsync("emu_tags", new JsonObject { ["query"] = "port status req" });
            Assert.False(isError);
            Assert.Contains("UNLOADER MAP에서 'port status req': 2개(이름, 주소, 형식):\nREQUEST_PORT_STATE", one);
            Assert.Contains("REQUEST_PORT_STATE_BLOCK  D1021  항목 1개", one);
            Assert.Contains("맞는 것이 없는 장치: LOADER, MAIN.", one);
            Assert.DoesNotContain("LOADER MAP에서", one.Replace("UNLOADER MAP", string.Empty));

            // 세 장치에 다 있으면 장치마다 보인다. 기본은 장치마다 10개까지다.
            var (all, _) = await mcp.CallAsync("emu_tags", new JsonObject { ["query"] = "operator call event" });
            foreach (var device in new[] { "\nMAIN", "\nUNLOADER" }) Assert.Contains(device + " MAP에서 'operator call event': 2개", all);
            Assert.StartsWith("LOADER MAP에서 'operator call event': 2개", all);
            Assert.DoesNotContain("맞는 것이 없는 장치", all);
            var (many, _) = await mcp.CallAsync("emu_tags", new JsonObject { ["query"] = "BLOCK" });
            Assert.Contains("MAIN MAP에서 'BLOCK': 10개 넘게", many);

            var (none, noneIsError) = await mcp.CallAsync("emu_tags", new JsonObject { ["query"] = "zzzz" });
            Assert.False(noneIsError);
            Assert.StartsWith("어느 장치(LOADER, MAIN, UNLOADER)의 MAP에도 'zzzz'에 맞는 것이 없다.", none);

            // 찾을 낱말이 없으면 목록이 너무 길다. 전처럼 장치를 적게 한다.
            var (list, listIsError) = await mcp.CallAsync("emu_tags");
            Assert.True(listIsError);
            Assert.Contains("장치가 여럿이다. device를 적는다: LOADER, MAIN, UNLOADER.", list);
        }

        [Fact]
        public async Task Authoring_tools_read_the_settings_without_starting_devices()
        {
            using var folder = new SampleFolder();
            await using var mcp = new Harness(folder.Settings);

            var (devices, _) = await mcp.CallAsync("emu_devices");
            Assert.Contains("실행: 띄우지 않았다", devices);
            Assert.Contains("장치 EQ01_PLC: 127.0.0.1:0", devices);
            Assert.Contains("(블록 5개)", devices);
            Assert.Contains("설정 " + folder.Settings + " (아래 경로는 이 폴더 기준)", devices);
            Assert.Contains("  MAP EQ01_PLC_MAP.xml (블록 5개)", devices);
            Assert.Contains("워크플로우 폴더 " + Path.Combine("workflows", "EQ01_PLC") + " (워크플로우 6개)", devices);
            // 파일 이름이 id.workflow면 id만 적는다.
            Assert.Contains("    lot-start-reply · LOT 시작 요청 응답 · 트리거 LOT_START_REQ.REQ = 1 (클라이언트 쓰기)", devices);
            Assert.DoesNotContain("\r", devices);

            var (tags, _) = await mcp.CallAsync("emu_tags", new JsonObject { ["query"] = "lot start req" });
            Assert.Contains("LOT_START_REQ.QTY  D2011  I", tags);
            Assert.Contains("LOT_START_REQ  D2000  항목 3개", tags);
            var (blocks, _) = await mcp.CallAsync("emu_tags");
            Assert.StartsWith("EQ01_PLC MAP 블록 5개", blocks);
            var (none, _) = await mcp.CallAsync("emu_tags", new JsonObject { ["query"] = "zzzz" });
            Assert.Contains("맞는 것이 없다", none);
            var (wrongDevice, wrong) = await mcp.CallAsync("emu_tags", new JsonObject { ["device"] = "EQ09" });
            Assert.True(wrong);
            Assert.Contains("있는 장치: EQ01_PLC", wrongDevice);

            // 기본은 워크플로우 쓰는 법·노드 한 줄씩. 일하는 순서, 기대 파일, 속성 설명은 뺀다(작은 모델의 컨텍스트를 아낀다).
            var (guide, _) = await mcp.CallAsync("emu_nodes");
            Assert.StartsWith("워크플로우(축약형 JSON", guide);
            Assert.DoesNotContain("일하는 순서", guide);
            Assert.True(guide.Length < 2800, "emu_nodes가 길어졌다: " + guide.Length + "자");
            Assert.Equal(guide, (await mcp.CallAsync("emu_nodes", new JsonObject { ["part"] = "workflow" })).Text);
            // 먼저 나오는 예는 그대로 읽히는 가장 단순한 모양이다. 작은 모델은 예에 있는 확인·기다리기 노드까지 따라 쓴다.
            var example = NexaEmulator.Workflows.WorkflowModel.Parse(System.Text.Encoding.UTF8.GetBytes(guide.Substring(guide.IndexOf('{'), guide.IndexOf("\n}\n", StringComparison.Ordinal) + 2 - guide.IndexOf('{'))), "x.workflow");
            Assert.Equal(new[] { "answer", "clear" }, example.Nodes.Select(n => n.Id));
            Assert.Empty(NexaEmulator.Workflows.WorkflowChecker.ShapeWarnings(example, new System.Collections.Generic.HashSet<string>()));
            Assert.Contains("plc.wait (값 기다리기) → matched, timeout: tag*, item, op, value*, timeoutMs, also, match", guide);
            Assert.DoesNotContain("client:", guide);
            Assert.DoesNotContain("  - timeoutMs", guide);
            var (expectGuide, _) = await mcp.CallAsync("emu_nodes", new JsonObject { ["part"] = "expect" });
            Assert.StartsWith("기대 파일(YAML", expectGuide);
            Assert.Contains("client:", expectGuide);
            Assert.DoesNotContain("plc.wait", expectGuide);
            Assert.EndsWith("워크플로우(.workflow)를 쓰려면 먼저 {\"part\": \"workflow\"}로 부른다(모양이 다르다).", expectGuide.TrimEnd());
            Assert.DoesNotContain("\ndevice: ", expectGuide); // 장치가 하나면 적지 않는다
            await using (var several = new Harness(TestSupport.Sample("scenario", "emulator.yaml")))
                Assert.Contains("name: LOT 시작 주고받기\ndevice: LOADER               # 시험할 장치: LOADER, MAIN, UNLOADER 가운데 하나\ntimeout: 30s",
                    (await several.CallAsync("emu_nodes", new JsonObject { ["part"] = "expect" })).Text.Replace("\r\n", "\n"));
            var (all, _) = await mcp.CallAsync("emu_nodes", new JsonObject { ["part"] = "all" });
            Assert.Contains("일하는 순서", all);
            Assert.Contains("client:", all);
            Assert.Contains("  - timeoutMs [정수, 필수, 기본 5000] 제한 시간(ms)", all);
            Assert.True((await mcp.CallAsync("emu_nodes", new JsonObject { ["part"] = "nope" })).IsError);
            var (wait, _) = await mcp.CallAsync("emu_nodes", new JsonObject { ["type"] = "plc.wait" });
            Assert.StartsWith("plc.wait (값 기다리기)", wait);
            Assert.DoesNotContain("plc.write", wait);
            Assert.True((await mcp.CallAsync("emu_nodes", new JsonObject { ["type"] = "plc.nope" })).IsError);

            var (check, checkFailed) = await mcp.CallAsync("emu_check");
            Assert.False(checkFailed);
            Assert.Contains("[EQ01_PLC] 경고: 포트 0이면", check); // 시험 설정은 빈 포트를 쓴다
            Assert.Contains("오류 0개, 경고 1개.", check);
            Assert.EndsWith("종료 코드 0: 정상", check);
            Assert.DoesNotMatch(new Regex(@"^\d\d:\d\d", RegexOptions.Multiline), check);

            // 작성 도구는 장치를 띄우지 않는다.
            Assert.Contains("실행: 띄우지 않았다", (await mcp.CallAsync("emu_devices")).Text);
        }

        /// <summary>워크플로우가 많으면(시나리오 샘플은 51개) 장치마다 id만 보이고, device를 주면 그 장치만 자세히 보인다.</summary>
        [Fact]
        public async Task Devices_show_only_ids_when_there_are_many_workflows()
        {
            await using var mcp = new Harness(TestSupport.Sample("scenario", "emulator.yaml"));
            var (brief, _) = await mcp.CallAsync("emu_devices");
            Assert.Contains("  워크플로우 폴더 " + Path.Combine("workflows", "LOADER") + " (워크플로우 19개): carrier-load, carrier-unload, carrier-validation,", brief);
            Assert.Contains("워크플로우가 많아 id만 보였다. 파일·이름·트리거는 device를 주고 본다(예: device: LOADER).", brief);
            Assert.DoesNotContain(" · 트리거 ", brief);
            Assert.True(brief.Length < 2000, "id만 보이면 짧다: " + brief.Length);

            var (main, _) = await mcp.CallAsync("emu_devices", new JsonObject { ["device"] = "main" });
            Assert.DoesNotContain("장치 LOADER", main);
            Assert.Contains("장치 MAIN: 127.0.0.1:5002", main);
            Assert.Contains("    heartbeat (heartbeat-reply.workflow) · 응답: 연결 확인", main);
            Assert.True((await mcp.CallAsync("emu_devices", new JsonObject { ["device"] = "NOPE" })).IsError);
        }

        /// <summary>에이전트가 쓴 파일을 부를 때마다 새로 읽는다(쓰고 → 검사 → 고치고 → 검사).</summary>
        [Fact]
        public async Task Check_sees_workflow_files_written_after_the_server_started()
        {
            using var folder = new SampleFolder();
            await using var mcp = new Harness(folder.Settings);
            var file = Path.Combine(folder.Path, "workflows", "EQ01_PLC", "agent.workflow");
            File.WriteAllText(file,
                "{ \"id\": \"agent\", \"trigger\": { \"on\": \"manual\" },\n" +
                "  \"nodes\": [ { \"id\": \"check\", \"type\": \"plc.check\", \"properties\": { \"tag\": \"LOT_START_REQ\", \"item\": \"QTY\", \"value\": \"0\" } },\n" +
                "             { \"id\": \"ok\", \"type\": \"plc.write\", \"properties\": { \"writes\": \"LOT_START_REPLY.RESULT = 1\" } } ],\n" +
                "  \"edges\": [ \"check.yes -> ok\" ] }");

            var (bad, _) = await mcp.CallAsync("emu_check");
            Assert.Contains("agent.workflow", bad);
            Assert.Contains("나가는 포트 'yes'가 없다(있는 포트: true, false)", bad);
            Assert.EndsWith("종료 코드 2: 설정·워크플로우·기대 파일 오류", bad);
            var listed = (await mcp.CallAsync("emu_devices")).Text;
            Assert.Contains("    agent · ", listed);
            Assert.Contains("(오류 1개", listed);

            File.WriteAllText(file, File.ReadAllText(file).Replace("check.yes", "check.true"));
            var (fixedText, _) = await mcp.CallAsync("emu_check");
            Assert.Contains("오류 0개, 경고 1개.", fixedText);
        }

        [Fact]
        public async Task Expect_runs_the_expectation_file_on_fresh_devices()
        {
            using var folder = new SampleFolder();
            await using var mcp = new Harness(folder.Settings);

            var (passed, passFailed) = await mcp.CallAsync("emu_expect", new JsonObject { ["file"] = folder.Expect });
            Assert.False(passFailed, passed);
            Assert.StartsWith("종료 코드 0: 정상 · 기대 파일 " + folder.Expect, passed);
            Assert.Contains("클라이언트 단계", passed);
            Assert.Contains("개 통과, 0개 실패(모두 정해졌다", passed);
            // 모두 통과하면 결과만 돌려준다.
            Assert.Contains("모두 통과해 진행 기록은 뺐다(보려면 verbose: true).", passed);
            Assert.DoesNotContain("클라이언트 쓰기:", passed);
            Assert.DoesNotMatch(new Regex(@"^\d\d:\d\d", RegexOptions.Multiline), passed);

            // 실패한 기대는 도구 오류가 아니라 결과다. 상대 경로는 설정 파일 폴더에서도 찾는다.
            File.WriteAllText(Path.Combine(folder.Path, "wrong.expect.yaml"),
                "timeout: 10s\nclient:\n  - write: LOT_START_REQ.LOT_ID = A1; LOT_START_REQ.QTY = 25; LOT_START_REQ.REQ = 1\n    delay: 500ms\n" +
                "expectations:\n  - name: 틀린 응답\n    when: LOT_START_REQ.REQ = 1\n    then: LOT_START_REPLY.RESULT = 9\n    within: 1s\n");
            var (failed, failedIsError) = await mcp.CallAsync("emu_expect", new JsonObject { ["file"] = "wrong.expect.yaml", ["verbose"] = true });
            Assert.False(failedIsError, failed);
            Assert.StartsWith("종료 코드 4: 실패한 기대가 있다", failed);
            Assert.Contains("틀린 응답", failed);
            Assert.Contains("받은 쓰기", failed); // verbose면 받은 클라이언트 쓰기와 노드 진행까지

            // * ?면 설정 파일 폴더에서 맞는 파일을 모두 이름 순으로 돌린다.
            var (both, bothIsError) = await mcp.CallAsync("emu_expect", new JsonObject { ["file"] = "*.expect.yaml" });
            Assert.False(bothIsError, both);
            Assert.StartsWith("종료 코드 4: 실패한 기대가 있다 · 기대 파일 " + System.IO.Path.Combine(folder.Path, "*.expect.yaml"), both);
            Assert.Contains("기대 파일 2개를 이름 순으로 하나씩 돌린다(파일마다 장치를 새로 띄운다): emulator.expect.yaml, wrong.expect.yaml", both);
            Assert.Contains("기대 파일 2개 중 1개 통과", both);

            var (missing, missingIsError) = await mcp.CallAsync("emu_expect", new JsonObject { ["file"] = "nope.yaml" });
            Assert.True(missingIsError);
            Assert.Contains("기대 파일을 읽지 못했다", missing);
            Assert.DoesNotContain("client: ", missing);

            // 형식을 지어낸 파일에는 쓰는 법을 같이 준다.
            File.WriteAllText(Path.Combine(folder.Path, "madeup.yaml"), "steps:\n  - action: write\n");
            var (madeUp, madeUpIsError) = await mcp.CallAsync("emu_expect", new JsonObject { ["file"] = "madeup.yaml" });
            Assert.True(madeUpIsError);
            Assert.Contains("모르는 키 'steps'", madeUp);
            Assert.EndsWith(EmulatorTools.ExpectGuide, madeUp);
        }

        [Fact]
        public async Task Calls_run_side_by_side_so_ping_answers_during_a_long_call()
        {
            using var folder = new SampleFolder();
            await using var mcp = new Harness(folder.Settings);
            var expect = mcp.CallAsync("emu_expect", new JsonObject { ["file"] = folder.Expect });
            await mcp.RequestAsync("ping");
            Assert.False(expect.IsCompleted, "클라이언트 단계가 1초 쉬므로 기대 시험은 아직 돈다");
            Assert.False((await expect).IsError);
        }

        [Fact]
        public async Task Started_devices_take_client_writes_reads_runs_and_logs()
        {
            using var folder = new SampleFolder();
            await using var mcp = new Harness(folder.Settings);
            Assert.Contains("emu_start를 먼저", (await mcp.CallAsync("emu_read", new JsonObject { ["tags"] = "LOT_START_REPLY" })).Text);

            var (started, startFailed) = await mcp.CallAsync("emu_start");
            Assert.False(startFailed, started);
            Assert.Contains("받는 중 127.0.0.1:", started);
            Assert.Contains("띄웠다.", started);
            Assert.Contains("멈추라고 할 때까지 돈다.", started);
            Assert.DoesNotContain(" 노드 시작 ", started); // 노드마다의 줄은 emu_log로 본다
            Assert.Contains("이미", (await mcp.CallAsync("emu_start")).Text);
            Assert.Contains("실행: 이 서버가 띄웠다", (await mcp.CallAsync("emu_devices")).Text);

            // 클라이언트처럼 쓰면 write 트리거(source: client)가 걸려 응답 워크플로우가 돈다.
            var (written, writeFailed) = await mcp.CallAsync("emu_write", new JsonObject { ["writes"] = "LOT_START_REQ.LOT_ID = LOT-0001; LOT_START_REQ.QTY = 25; LOT_START_REQ.REQ = 1" });
            Assert.False(writeFailed, written);
            Assert.StartsWith("클라이언트처럼 썼다", written);
            Assert.Contains("  QTY = 25", written);
            await TestSupport.EventuallyAsync(async () => (await mcp.CallAsync("emu_read", new JsonObject { ["tags"] = "LOT_START_REPLY.REPLY" })).Text,
                t => t == "LOT_START_REPLY.REPLY = 1", "응답 워크플로우가 REPLY를 켠다");
            var (both, _) = await mcp.CallAsync("emu_read", new JsonObject { ["tags"] = "LOT_START_REQ; LOT_START_REPLY.RESULT" });
            Assert.Contains("LOT_START_REQ D2000:\n  REQ = 1\n  LOT_ID = LOT-0001\n  QTY = 25", both);
            Assert.Contains("LOT_START_REPLY.RESULT = 1", both);

            var (log, _) = await mcp.CallAsync("emu_log", new JsonObject { ["max"] = 1000 });
            Assert.Contains("받은 쓰기 D2000", log);
            Assert.Contains("LOT 시작 요청 응답", log);
            Assert.DoesNotContain("살아 있음 비트 토글", log); // 간격 트리거는 잘 돌면 적지 않는다
            const string nextLabel = "다음 since: ";
            var next = long.Parse(log.Substring(log.LastIndexOf(nextLabel, StringComparison.Ordinal) + nextLabel.Length).Split(' ')[0], CultureInfo.InvariantCulture);
            Assert.Contains(nextLabel, (await mcp.CallAsync("emu_log", new JsonObject { ["since"] = next })).Text);

            // 에뮬레이터 쪽 쓰기는 클라이언트 트리거를 걸지 않는다. 틀린 이름은 원격 제어의 404를 그대로 알린다.
            var (emulator, _) = await mcp.CallAsync("emu_write", new JsonObject { ["writes"] = "LOT_START_REQ.REQ = 0", ["as"] = "emulator" });
            Assert.StartsWith("에뮬레이터 쪽 값으로 썼다", emulator);
            var (badName, badNameFailed) = await mcp.CallAsync("emu_write", new JsonObject { ["writes"] = "NO_SUCH.REQ = 1" });
            Assert.True(badNameFailed);
            Assert.Contains("NO_SUCH에서 멈췄다(404)", badName);
            Assert.True((await mcp.CallAsync("emu_write", new JsonObject { ["writes"] = "REQ = 1" })).IsError);

            var (run, runFailed) = await mcp.CallAsync("emu_run", new JsonObject { ["workflow"] = "reference-flow" });
            Assert.False(runFailed, run);
            Assert.Contains("\"status\":\"Succeeded\"", run);
            Assert.Contains("그동안의 진행 기록:", run);
            Assert.Contains("참고: 변수·무작위·반복·호출", run);
            Assert.Contains("(404)", (await mcp.CallAsync("emu_run", new JsonObject { ["workflow"] = "nope" })).Text);

            var (faults, _) = await mcp.CallAsync("emu_api", new JsonObject { ["path"] = "/devices/EQ01_PLC/faults" });
            Assert.StartsWith("200 ", faults);
            var (help, _) = await mcp.CallAsync("emu_api", new JsonObject { ["path"] = "/" });
            Assert.Contains("/api/devices/{장치}/faults", help);

            var (stopped, _) = await mcp.CallAsync("emu_stop");
            Assert.Contains("닫았다. 종료 코드 0: 정상", stopped);
            Assert.Contains("emu_start를 먼저", (await mcp.CallAsync("emu_write", new JsonObject { ["writes"] = "LOT_START_REQ.REQ = 1" })).Text);
            Assert.Equal("띄운 것이 없다.", (await mcp.CallAsync("emu_stop")).Text);
        }

        /// <summary>같은 설정 파일이 서비스·화면에서 돌면 띄우지 않고 설정의 원격 제어에 붙는다.</summary>
        [Fact]
        public async Task Start_attaches_to_an_instance_already_running_the_same_settings()
        {
            using var folder = new SampleFolder(remotePort: FreePort());
            using var stopOther = new CancellationTokenSource();
            var other = HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = folder.Settings }, TextWriter.Null, stopOther.Token);
            try
            {
                await using var mcp = new Harness(folder.Settings);
                var (attached, attachFailed) = await TestSupport.EventuallyAsync(() => mcp.CallAsync("emu_start"), r => !r.IsError || other.IsCompleted, "다른 실행이 뜬다");
                Assert.False(attachFailed, attached);
                Assert.StartsWith("같은 설정 파일로 이미 돌고 있어(서비스나 화면) 원격 제어 http://127.0.0.1:", attached);

                var (written, _) = await mcp.CallAsync("emu_write", new JsonObject { ["writes"] = "LOT_START_REQ.QTY = 7" });
                Assert.Contains("QTY = 7", written);
                Assert.Equal("LOT_START_REQ.QTY = 7", (await mcp.CallAsync("emu_read", new JsonObject { ["tags"] = "LOT_START_REQ.QTY" })).Text);
                Assert.Contains("진행 기록은 여기서 볼 수 없다", (await mcp.CallAsync("emu_log")).Text);
                // 기대 시험은 그쪽을 그대로 두고 빈 포트에 따로 띄워 돈다. 붙은 것은 놓지 않는다.
                var (expect, expectFailed) = await mcp.CallAsync("emu_expect", new JsonObject { ["file"] = folder.Expect });
                Assert.False(expectFailed, expect);
                Assert.StartsWith("같은 설정 파일이 화면이나 서비스에서 돌고 있어 빈 포트에 따로 띄워 시험했다", expect);
                Assert.Contains("종료 코드 0: 정상", expect);
                Assert.Contains("에 붙었다(서비스나 화면에서 돈다)", (await mcp.CallAsync("emu_devices")).Text);

                Assert.Contains("를 놓았다(그쪽 장치는 그대로 돈다)", (await mcp.CallAsync("emu_stop")).Text);
                Assert.False(other.IsCompleted);
            }
            finally
            {
                stopOther.Cancel();
                Assert.Equal(HeadlessExitCode.Ok, await other);
            }
        }

        /// <summary>
        /// 같은 설정이 화면·서비스에서 돌고 원격 제어가 꺼져 있으면: emu_start는 붙지 못한다며 freePorts를 알려 주고,
        /// emu_expect는 저절로 빈 포트에 따로 띄워 시험하며, freePorts로 띄운 장치는 쓰기·읽기가 된다.
        /// </summary>
        [Fact]
        public async Task Free_ports_run_beside_an_instance_of_the_same_settings()
        {
            using var folder = new SampleFolder();
            using var held = InstanceGuard.TryAcquire(folder.Settings, out _); // 화면이 이 설정을 띄워 둔 것처럼
            Assert.NotNull(held);
            await using var mcp = new Harness(folder.Settings);

            var (refused, refusedIsError) = await mcp.CallAsync("emu_start");
            Assert.True(refusedIsError);
            Assert.Contains("같은 설정 파일로 이미 돌고 있다(화면이나 서비스)", refused);
            Assert.Contains("freePorts: true", refused);

            var (expect, expectFailed) = await mcp.CallAsync("emu_expect", new JsonObject { ["file"] = folder.Expect });
            Assert.False(expectFailed, expect);
            Assert.StartsWith("같은 설정 파일이 화면이나 서비스에서 돌고 있어 빈 포트에 따로 띄워 시험했다", expect);
            Assert.Contains("종료 코드 0: 정상", expect);
            Assert.Contains("모두 통과해 진행 기록은 뺐다", expect); // 빈 포트로 띄운 줄은 진행 기록이라 통과하면 빠진다

            var (started, startFailed) = await mcp.CallAsync("emu_start", new JsonObject { ["freePorts"] = true });
            Assert.False(startFailed, started);
            Assert.Contains("빈 포트에 따로 띄웠다.", started);
            var devices = (await mcp.CallAsync("emu_devices")).Text;
            Assert.Contains("실행: 이 서버가 빈 포트에 따로 띄웠다", devices);
            // 장치 줄은 설정의 포트와 함께 지금 받는 빈 포트를 보인다.
            var shown = Regex.Match(devices, @"장치 EQ01_PLC: 127\.0\.0\.1:0 \(지금은 빈 포트 127\.0\.0\.1:(\d+)에 따로 띄웠다\)");
            Assert.True(shown.Success, devices);
            Assert.NotEqual(0, int.Parse(shown.Groups[1].Value, CultureInfo.InvariantCulture));
            var (written, _) = await mcp.CallAsync("emu_write", new JsonObject { ["writes"] = "LOT_START_REQ.LOT_ID = LOT-0001; LOT_START_REQ.QTY = 25; LOT_START_REQ.REQ = 1" });
            Assert.StartsWith("클라이언트처럼 썼다", written);
            await TestSupport.EventuallyAsync(async () => (await mcp.CallAsync("emu_read", new JsonObject { ["tags"] = "LOT_START_REPLY.REPLY" })).Text,
                t => t == "LOT_START_REPLY.REPLY = 1", "응답 워크플로우가 REPLY를 켠다");
            Assert.Contains("닫았다. 종료 코드 0", (await mcp.CallAsync("emu_stop")).Text);
            Assert.DoesNotContain("지금은 빈 포트", (await mcp.CallAsync("emu_devices")).Text);

            var (both, bothIsError) = await mcp.CallAsync("emu_start", new JsonObject { ["freePorts"] = true, ["url"] = "http://127.0.0.1:1/api" });
            Assert.True(bothIsError);
            Assert.Contains("같이 쓰지 않는다", both);
        }

        /// <summary>장치 포트를 다른 프로그램이 쓰면 띄우지 못한 결과 끝에 freePorts를 알려 준다. freePorts면 돈다.</summary>
        [Fact]
        public async Task A_port_taken_by_another_program_points_to_free_ports()
        {
            var taken = new TcpListener(IPAddress.Loopback, 0);
            taken.Start();
            try
            {
                using var folder = new SampleFolder(devicePort: ((IPEndPoint)taken.LocalEndpoint).Port);
                await using var mcp = new Harness(folder.Settings);

                var (failed, failedIsError) = await mcp.CallAsync("emu_start");
                Assert.True(failedIsError);
                Assert.Matches(@"포트 \d+[을를] 열지 못했다", failed);
                Assert.EndsWith("freePorts: true로 빈 포트에 따로 띄운다.", failed);

                var (notRun, _) = await mcp.CallAsync("emu_expect", new JsonObject { ["file"] = folder.Expect });
                Assert.StartsWith("종료 코드 3", notRun);
                Assert.EndsWith("freePorts: true로 빈 포트에 따로 띄운다.", notRun);

                var (passed, passedIsError) = await mcp.CallAsync("emu_expect", new JsonObject { ["file"] = folder.Expect, ["freePorts"] = true });
                Assert.False(passedIsError, passed);
                Assert.StartsWith("종료 코드 0: 정상", passed);
            }
            finally
            {
                taken.Stop();
            }
        }

        [Fact]
        public void Line_log_keeps_recent_lines_and_pages_with_since()
        {
            var log = new LineLog(5);
            for (var i = 1; i <= 8; i++) log.WriteLine("[EQ0" + (i % 2 + 1) + "] 줄 " + i);
            log.Write("반쪽");
            Assert.Equal(8, log.Last);

            var recent = log.Read(null, 2, null);
            Assert.Equal(new[] { "[EQ02] 줄 7", "[EQ01] 줄 8" }, recent.Lines);
            Assert.True(recent.Earlier);
            Assert.Equal(8, recent.Next);

            var page = log.Read(4, 2, null);
            Assert.Equal(new[] { "[EQ02] 줄 5", "[EQ01] 줄 6" }, page.Lines);
            Assert.True(page.More);
            Assert.Equal(6, page.Next);
            Assert.False(page.Dropped);
            Assert.True(log.Read(1, 2, null).Dropped); // 2·3번 줄은 지웠다

            Assert.Equal(new[] { "[EQ02] 줄 5", "[EQ02] 줄 7" }, log.Read(4, 10, "eq02").Lines.Take(2));
            log.Write("이\r\n");
            Assert.Equal("반쪽이", log.Since(8));
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        /// <summary>샘플을 임시 폴더에 복사한다. 포트는 0(빈 포트), 기록 파일은 끈다.</summary>
        private sealed class SampleFolder : IDisposable
        {
            public SampleFolder(int? remotePort = null, int devicePort = 0)
            {
                Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nexa-mcp-" + Guid.NewGuid().ToString("N"));
                var workflows = System.IO.Path.Combine(Path, "workflows", "EQ01_PLC");
                Directory.CreateDirectory(workflows);
                File.Copy(TestSupport.Sample("EQ01_PLC_MAP.xml"), System.IO.Path.Combine(Path, "EQ01_PLC_MAP.xml"));
                foreach (var file in Directory.GetFiles(TestSupport.Sample("workflows", "EQ01_PLC"), "*.workflow"))
                    File.Copy(file, System.IO.Path.Combine(workflows, System.IO.Path.GetFileName(file)));
                Expect = System.IO.Path.Combine(Path, "emulator.expect.yaml");
                File.Copy(TestSupport.Sample("emulator.expect.yaml"), Expect);
                Settings = System.IO.Path.Combine(Path, "emulator.yaml");
                File.WriteAllText(Settings,
                    "devices:\n  - name: EQ01_PLC\n    listenAddress: 127.0.0.1\n    port: " + devicePort.ToString(CultureInfo.InvariantCulture) + "\n    mapFile: EQ01_PLC_MAP.xml\n    workflowFolder: workflows/EQ01_PLC\n" +
                    "logs:\n  enabled: false\n" +
                    (remotePort is int port ? "remote:\n  enabled: true\n  port: " + port.ToString(CultureInfo.InvariantCulture) + "\n" : string.Empty));
            }

            public string Path { get; }

            public string Settings { get; }

            public string Expect { get; }

            public void Dispose()
            {
                try
                {
                    Directory.Delete(Path, true);
                }
                catch (IOException)
                {
                    // 닫히는 중인 파일이 있으면 임시 폴더에 남긴다.
                }
            }
        }

        /// <summary>서버를 같은 프로세스에서 돌리고 한 줄씩 주고받는다.</summary>
        private sealed class Harness : IAsyncDisposable
        {
            private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);
            private readonly LineQueue _input = new LineQueue();
            private readonly Replies _output = new Replies();
            private readonly CancellationTokenSource _stop = new CancellationTokenSource();
            private readonly Task<int> _server;
            private int _nextId;

            public Harness(string settings)
            {
                _server = EmulatorMcpServer.RunAsync(settings, _input, _output, TextWriter.Null, _stop.Token);
            }

            public void Send(string line) => _input.Add(line);

            public async Task<JsonObject> RequestAsync(string method, JsonObject? parameters = null)
            {
                var id = Interlocked.Increment(ref _nextId);
                var reply = _output.For(id);
                var message = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method };
                if (parameters != null) message["params"] = parameters;
                Send(message.ToJsonString());
                if (await Task.WhenAny(reply, Task.Delay(Wait)) != reply) throw new TimeoutException(method + "에 " + Wait.TotalSeconds + "초 안에 답이 없다.");
                return await reply;
            }

            public async Task<(string Text, bool IsError)> CallAsync(string tool, JsonObject? arguments = null)
            {
                var reply = await RequestAsync("tools/call", new JsonObject { ["name"] = tool, ["arguments"] = arguments ?? new JsonObject() });
                var result = reply["result"] ?? throw new InvalidOperationException(tool + ": " + reply.ToJsonString());
                var content = (JsonArray)result["content"]!;
                Assert.Single(content);
                Assert.Equal("text", (string?)content[0]!["type"]);
                return ((string)content[0]!["text"]!, (bool)result["isError"]!);
            }

            /// <summary>id 없이 온 답(읽지 못한 메시지에 대한 오류).</summary>
            public async Task<IReadOnlyList<JsonObject>> UnmatchedAsync(int count)
            {
                await TestSupport.EventuallyAsync(() => _output.Unmatched.Count >= count, "id 없는 오류 " + count + "개");
                return _output.Unmatched.ToList();
            }

            public async ValueTask DisposeAsync()
            {
                _input.Complete();
                if (await Task.WhenAny(_server, Task.Delay(Wait)) != _server)
                {
                    _stop.Cancel();
                    throw new TimeoutException("입력을 닫았는데 서버가 끝나지 않는다.");
                }

                Assert.Equal(HeadlessExitCode.Ok, await _server);
                Assert.All(_output.Lines, l => Assert.DoesNotContain('\n', l));
                _stop.Dispose();
            }
        }

        private sealed class LineQueue : TextReader
        {
            private readonly BlockingCollection<string> _lines = new BlockingCollection<string>();

            public void Add(string line) => _lines.Add(line);

            public void Complete() => _lines.CompleteAdding();

            public override string? ReadLine() => _lines.TryTake(out var line, Timeout.Infinite) ? line : null;

            public override Task<string?> ReadLineAsync() => Task.Run(ReadLine);
        }

        private sealed class Replies : TextWriter
        {
            private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> _waiting = new ConcurrentDictionary<int, TaskCompletionSource<JsonObject>>();

            public ConcurrentQueue<string> Lines { get; } = new ConcurrentQueue<string>();

            public ConcurrentQueue<JsonObject> Unmatched { get; } = new ConcurrentQueue<JsonObject>();

            public override Encoding Encoding => Encoding.UTF8;

            public Task<JsonObject> For(int id) => _waiting.GetOrAdd(id, _ => new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

            public override void WriteLine(string? value)
            {
                Lines.Enqueue(value ?? string.Empty);
                var message = (JsonObject)JsonNode.Parse(value!)!;
                if (message["id"] is JsonValue id && id.TryGetValue<int>(out var number))
                    _waiting.GetOrAdd(number, _ => new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult(message);
                else
                    Unmatched.Enqueue(message);
            }

            public override Task WriteLineAsync(string? value)
            {
                WriteLine(value);
                return Task.CompletedTask;
            }
        }
    }
}
