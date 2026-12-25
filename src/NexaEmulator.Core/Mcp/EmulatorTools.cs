using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Configuration;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Testing;
using NexaEmulator.Workflows;
using NexaOps.Common;

namespace NexaEmulator.Mcp
{
    /// <summary>
    /// <c>NexaEmulator.Console.exe 설정.yaml --mcp</c>: 설정 파일 하나를 두고 에이전트가 부르는 도구를 stdio MCP로 내놓는다.
    /// stdout은 프로토콜만 쓰고, 사람이 볼 줄은 <paramref name="log"/>(stderr)에 쓴다.
    /// </summary>
    public static class EmulatorMcpServer
    {
        public static async Task<int> RunAsync(string settingsPath, TextReader input, TextWriter output, TextWriter log, CancellationToken stop)
        {
            if (settingsPath is null) throw new ArgumentNullException(nameof(settingsPath));
            var path = Path.GetFullPath(settingsPath);
            var lines = TextWriter.Synchronized(log ?? throw new ArgumentNullException(nameof(log)));
            Write(lines, EmulatorProduct.Line + " · MCP(stdio) · 설정 " + path);
            EventHandler<AppLogEventArgs> onLog = (s, e) => Write(lines, "오류: " + e.Source + ": " + e.Message);
            AppLog.Logged += onLog;
            try
            {
                await using var tools = new EmulatorTools(path);
                await McpServer.RunAsync(input, output, "NexaEmulator", BuildInfo.Version, EmulatorTools.Overview, tools.All, stop).ConfigureAwait(false);
            }
            finally
            {
                AppLog.Logged -= onLog;
            }

            Write(lines, "끝.");
            return HeadlessExitCode.Ok;
        }

        private static void Write(TextWriter log, string text)
        {
            try
            {
                log.WriteLine(DateTimeOffset.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + text);
                log.Flush();
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
            {
                // stderr를 받는 쪽이 없어도 돈다.
            }
        }
    }

    /// <summary>
    /// MCP 도구. 작성 도구(장치 목록, MAP 찾기, 노드 목록, 검사)는 부를 때마다 설정 파일을 새로 읽으므로 에이전트가 고친 파일을 바로 본다.
    /// 실행 도구는 원격 제어 API를 HTTP로 부른다: <c>emu_start</c>가 띄운 장치(빈 포트에 원격 제어를 켠다)와,
    /// 같은 설정 파일로 이미 도는 서비스·화면(설정의 remote)에 같은 방법으로 붙는다. 파일은 쓰지 않는다
    /// (에이전트가 제 도구로 써야 diff와 되돌리기가 남는다).
    /// </summary>
    internal sealed class EmulatorTools : IAsyncDisposable
    {
        /// <summary>띄운 장치의 진행 기록을 몇 줄까지 두는지.</summary>
        internal const int LogCapacity = 5000;

        /// <summary>emu_devices가 워크플로우를 한 줄씩 보이는 한도(장치를 고르지 않았을 때). 넘으면 id만 보인다.</summary>
        internal const int BriefWorkflowCount = 24;

        /// <summary>서버 설명(initialize의 instructions)과 emu_nodes part: all의 맨 앞: 무엇인지와 일하는 순서.</summary>
        public const string Overview =
            "NexaEmulator: 설비 쪽 PLC 에뮬레이터. 클라이언트(상위 PC)가 MC 3E로 쓰고 읽는 PLC 메모리를 흉내 내고, 워크플로우가 설비처럼 응답한다.\n" +
            "\n" +
            "일하는 순서\n" +
            "1. emu_devices: 장치와 워크플로우 폴더(새 파일을 둘 곳)를 본다.\n" +
            "2. emu_tags: 사양서의 신호를 MAP의 블록(태그)·항목으로 찾는다. 없는 이름은 쓰지 않는다.\n" +
            "3. 워크플로우(.workflow)와 기대 파일(.yaml)을 직접 쓴다. 이 서버는 파일을 쓰지 않는다.\n" +
            "4. emu_check: 형식·포트·연결·없는 태그를 고칠 때까지 검사한다.\n" +
            "5. emu_expect: 기대 시험으로 주고받기를 확인한다. 실패하면 진행 기록을 보고 고친다(verbose: true면 더 자세히).\n" +
            "필요하면 emu_start로 띄워 두고 emu_write(클라이언트처럼 쓰기)·emu_read·emu_run·emu_log로 살펴본다.\n" +
            "쓰는 법은 emu_nodes가 보인다: 워크플로우(노드 목록까지)는 {\"part\": \"workflow\"}, 기대 파일은 {\"part\": \"expect\"}로 부른다.";

        /// <summary>워크플로우 축약형 쓰는 법(emu_nodes 기본).</summary>
        public const string WorkflowGuide =
            "워크플로우(축약형 JSON, 워크플로우 폴더의 이름.workflow 하나에 하나)\n" +
            "{\n" +
            "  \"id\": \"lot-start-reply\", \"name\": \"LOT 시작 요청 응답\",\n" +
            "  \"trigger\": { \"on\": \"write\", \"tag\": \"LOT_START_REQ\", \"item\": \"REQ\", \"value\": \"1\" },\n" +
            "  \"nodes\": [\n" +
            "    { \"id\": \"answer\", \"type\": \"plc.write\", \"properties\": { \"writes\": \"LOT_START_REPLY.RESULT = 1; LOT_START_REPLY.REPLY = 1\" } },\n" +
            "    { \"id\": \"clear\", \"type\": \"plc.write\", \"properties\": { \"writes\": \"LOT_START_REQ.REQ = 0\" } }\n" +
            "  ],\n" +
            "  \"edges\": [ \"answer -> clear\" ]\n" +
            "}\n" +
            "요구에 조건이나 기다리기가 있을 때만 이런 노드를 더한다. 나가는 포트가 둘이라 edges에 포트를 적는다:\n" +
            "    { \"id\": \"check\", \"type\": \"plc.check\", \"properties\": { \"tag\": \"LOT_START_REQ\", \"item\": \"QTY\", \"op\": \">\", \"value\": \"0\" } },\n" +
            "    { \"id\": \"wait_off\", \"type\": \"plc.wait\", \"properties\": { \"tag\": \"LOT_START_REQ\", \"item\": \"REQ\", \"value\": \"0\", \"timeoutMs\": \"5000\" } },\n" +
            "    { \"id\": \"late\", \"type\": \"log\", \"properties\": { \"message\": \"REQ가 5초 안에 내려가지 않았다.\" } }\n" +
            "  \"edges\": [ \"check.true -> ok -> wait_off\", \"check.false -> ng -> wait_off\", \"wait_off.matched -> clear\", \"wait_off.timeout -> late -> clear\" ]\n" +
            "- trigger.on: startup(시작할 때 한 번) | write(클라이언트가 블록에 써서 조건이 거짓→참이 될 때: tag, item, op, value, source client|any, also, match, whileRunning skip|queue) | interval(intervalMs, 50 이상) | manual(실행할 때만).\n" +
            "- 연결: \"보내는노드.포트 -> 받는노드\". 나가는 포트가 하나뿐인 노드는 포트를 빼고 \"a -> b -> c\"로 잇는다. 받는 포트는 늘 in. 되돌아가는 연결은 안 된다(반복은 flow.repeat·flow.call로 다른 워크플로우를 부른다).\n" +
            "- joinPolicy를 적지 않으면 all(들어오는 연결을 모두 기다린다)이고, 갈라진 두 갈래가 다시 만나는 노드만 any(하나만 와도 돈다)다.\n" +
            "- 생략하면 채운다: version, metadata, ports, joinPolicy all, 기본값 있는 속성(op eq, timeoutMs 5000 등), 연결 id. type은 typeId, label은 화면 이름.\n" +
            "- tag는 MAP의 블록 이름(IOConfig가 있으면 IOName도), item은 그 블록의 항목. 값 자리표시 {태그.항목}은 지금 값, {태그.항목+1}은 더한 값, {$변수}는 실행 변수.\n" +
            "- 조건(also, while, 기대 파일): \"태그.항목 = 값; 태그.항목 >= 값\". 비교 = != > >= < <=. match: all(기본)|any.\n" +
            "- 쓸 값 목록(writes): \"태그.항목 = 값\"을 ;나 줄바꿈으로 나눈다. 블록마다 한 번에, 처음 나온 블록 순서대로 쓴다. 데이터를 먼저, 요청·완료 비트는 마지막에 적는다.\n";

        /// <summary>기대 파일 쓰는 법(emu_nodes part: expect).</summary>
        public const string ExpectGuide =
            "기대 파일(YAML, emu_expect로 돌린다. 설정 파일과 같은 폴더에 이름.expect.yaml)\n" +
            "name: LOT 시작 주고받기\n" +
            "timeout: 30s                 # 이 안에 정해지지 않은 기대는 실패\n" +
            "client:                      # 클라이언트 쪽을 차례로 흉내 낸다(MC 3E 쓰기라 write 트리거가 걸린다)\n" +
            "  - write: LOT_START_REQ.LOT_ID = LOT-0001; LOT_START_REQ.QTY = 25; LOT_START_REQ.REQ = 1\n" +
            "    delay: 1s                # 이만큼 쉬었다가 쓴다(시작 워크플로우가 먼저 돌게)\n" +
            "  - wait: LOT_START_REPLY.REPLY = 1\n" +
            "    within: 3s               # 기본 3s. 지나면 실패하고 남은 단계는 하지 않는다\n" +
            "  - write: LOT_START_REQ.REQ = 0\n" +
            "  - wait: LOT_START_REPLY.REPLY = 0\n" +
            "expectations:\n" +
            "  - name: 요청에 3초 안에 승인\n" +
            "    when: LOT_START_REQ.REQ = 1        # 거짓→참이 될 때마다\n" +
            "    then: LOT_START_REPLY.REPLY = 1; LOT_START_REPLY.RESULT = 1\n" +
            "    within: 3s\n" +
            "  - name: 시작하면 원격 모드\n" +
            "    then: EQ01_STATUS.MODE = 1         # when 없이: 시작부터 within 안에\n" +
            "  - name: 거절하지 않는다\n" +
            "    never: LOT_START_REPLY.RESULT = 2\n" +
            "- count: 적어도 일어날 횟수(기본 1, 0이면 안 일어나도 된다). 장치가 여럿이면 맨 위에 device: 장치이름을 적는다(기대나 client 단계마다 따로 적어도 된다).\n" +
            "- client 단계는 write, wait(within, match), delay 중 하나. expectations 없이 client만 적어도 된다.\n" +
            "- 클라이언트가 답하지 않는 경우는 client에 그 쓰기를 적지 않는 것으로 시험한다(파일을 따로 둔다). within은 워크플로우가 기다리는 시간보다 길게 적는다(3초를 기다리면 5s). 조건에는 태그.항목의 값만 적는다.";

        /// <summary>쓰는 법 모두(예전 emu_nodes와 같다).</summary>
        public const string Guide = Overview + "\n\n" + WorkflowGuide + "\n" + ExpectGuide;

        private const string FreePortsHelp =
            "설정의 포트 대신 빈 포트에 따로 띄운다(기록 파일 없음, 실제 클라이언트는 붙지 않는다). 포트를 다른 프로그램이 쓸 때. 기본 false.";

        private const string PortHint =
            "포트를 다른 프로그램(다른 설정을 연 화면 등)이 쓰고 있으면 freePorts: true로 빈 포트에 따로 띄운다.";

        private readonly string _settingsPath;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private volatile Session? _session;

        public EmulatorTools(string settingsPath)
        {
            _settingsPath = Path.GetFullPath(settingsPath);
            var device = P("device", "string", "장치 이름. 설정에 장치가 하나뿐이면 비운다.");
            All = new[]
            {
                new McpTool("emu_devices", "장치와 워크플로우 목록",
                    "설정 파일의 장치를 보인다: 받는 주소·포트, MAP·IOConfig 파일, 워크플로우 폴더(새 .workflow 파일을 둘 곳)와 그 안의 워크플로우(파일·id·이름·트리거·오류), 지금 띄운 상태. 장치를 띄우지 않는다.",
                    Schema(P("device", "string", "이 장치만 자세히(워크플로우가 많아 id만 보일 때).")), true, DevicesAsync),
                new McpTool("emu_tags", "MAP에서 태그 찾기",
                    "MAP에서 블록(태그)과 항목을 찾는다. 사양서의 신호가 MAP에서 어느 이름인지 찾을 때 쓴다. 띄어 쓴 낱말이 모두 맞는 것을 가까운 순서로 주소·형식과 함께 보인다. " +
                    "낱말은 이름의 일부, 밑줄 낱말의 머리글자, 주소(D2000)에 맞추고, 하나도 없으면 줄임말(status→STATE, req→REQUEST)과 MAP 주석의 설명(한글도)으로 다시 찾는다. 블록 이름을 주면 그 항목이 모두 나온다.",
                    Schema(P("device", "string", "장치 이름. 비우면 모든 장치에서 찾는다."), P("query", "string", "찾을 낱말(예: lot start req, D2000). 비우면 블록 목록."),
                        P("max", "integer", "보일 개수(1~" + TagSearch.MaxCount + "). 기본 50, 장치 여럿에서 찾으면 장치마다 10.")), true, TagsAsync),
                new McpTool("emu_nodes", "쓰는 법과 노드 목록",
                    "쓰는 법을 보인다. 워크플로우(.workflow)를 쓰기 전에는 {\"part\": \"workflow\"}(축약형 JSON과 노드 목록), 기대 파일(.expect.yaml)을 쓰기 전에는 {\"part\": \"expect\"}로 부른다. 노드 하나의 속성 뜻과 기본값은 type.",
                    Schema(P("type", "string", "노드 하나만 자세히 볼 때 그 typeId(예: plc.wait)."),
                        P("part", "string", "workflow(기본, 워크플로우 쓰는 법) | expect(기대 파일 쓰는 법) | all(모두, 일하는 순서와 노드 속성 설명까지).")), true, NodesAsync),
                new McpTool("emu_check", "설정·워크플로우 검사",
                    "띄우지 않고 설정과 모든 워크플로우를 검사한다(콘솔 --check와 같다): MAP·IOConfig·폴더, 워크플로우 형식·포트·연결, 없는 태그·항목(비슷한 이름을 알려 준다). 워크플로우 파일을 쓰거나 고친 뒤 부른다.",
                    Schema(P("strict", "boolean", "경고도 실패로 친다. 기본 false.")), true, CheckAsync),
                new McpTool("emu_expect", "기대 시험",
                    "기대 파일(YAML)로 기대 시험을 돌린다(콘솔 --expect). 장치를 새로 띄워 client 단계를 하고, 기대마다 통과·실패와 까닭을(실패하면 진행 기록도) 보인다. " +
                    "emu_start로 띄운 장치는 먼저 닫고, 같은 설정이 서비스·화면에서 돌면 빈 포트에 띄운다.",
                    Schema(P("file", "string", "기대 파일 경로(상대면 지금 폴더, 없으면 설정 폴더). * ?를 쓰면 맞는 파일 모두(예: *.expect.yaml, 파일마다 새로 띄운다).", true),
                        P("seconds", "number", "길어도 이만큼만 본다(기대 파일의 timeout보다 짧을 때)."),
                        P("verbose", "boolean", "받은 쓰기와 노드 진행까지 적는다(실패 까닭을 찾을 때). 기본 false."),
                        P("freePorts", "boolean", FreePortsHelp)), false, ExpectAsync),
                new McpTool("emu_start", "장치 띄우기",
                    "설정의 장치를 띄워 둔다(워크플로우가 돈다). 같은 설정이 서비스·화면에서 돌고 원격 제어(remote)가 켜져 있으면 띄우지 않고 거기에 붙는다. " +
                    "freePorts면 빈 포트에 따로 띄운다(값이 섞이지 않는다). 띄운 뒤 emu_write·emu_read·emu_run·emu_log·emu_api를 쓰고, 다 보면 emu_stop.",
                    Schema(P("url", "string", "띄우지 않고 붙을 원격 제어 주소(예: http://127.0.0.1:8790/api). 토큰은 설정의 remote.token을 쓴다."),
                        P("freePorts", "boolean", FreePortsHelp)), false, StartAsync),
                new McpTool("emu_stop", "장치 닫기",
                    "emu_start로 띄운 장치를 닫는다. 원격 제어로 붙은 것이면 놓기만 한다(그쪽 장치는 그대로 돈다).",
                    Schema(), false, StopAsync),
                new McpTool("emu_read", "태그 값 읽기",
                    "띄운 장치의 지금 값을 읽는다. 블록 이름이면 그 블록의 항목을 모두, 블록.항목이면 그 값 하나.",
                    Schema(device, P("tags", "string", "읽을 이름. ;나 쉼표로 여럿(예: LOT_START_REQ; LOT_START_REPLY.REPLY).", true)), true, ReadAsync),
                new McpTool("emu_write", "태그 값 쓰기",
                    "띄운 장치에 값을 쓴다. 기본은 클라이언트처럼 장치가 받는 포트로 MC 3E 일괄 쓰기를 보내므로 source: client 쓰기 트리거가 걸린다. as: emulator면 설비 쪽 값으로 바로 쓴다(트리거는 source: any만). " +
                    "writes는 워크플로우의 쓸 값 목록과 같다: 태그.항목 = 값을 ;나 줄바꿈으로 나누고, 블록마다 한 번에, 처음 나온 블록 순서대로 쓴다. 값은 적은 그대로 쓴다. 쓴 뒤 블록 값을 보인다.",
                    Schema(device, P("writes", "string", "쓸 값(예: LOT_START_REQ.LOT_ID = LOT-0001; LOT_START_REQ.REQ = 1).", true),
                        P("as", "string", "client(기본): 클라이언트처럼 MC 프레임으로. emulator: 설비 쪽 값으로 바로.", false, new[] { "client", "emulator" })), false, WriteAsync),
                new McpTool("emu_run", "워크플로우 실행",
                    "띄운 장치에서 워크플로우 하나를 지금 실행한다(id나 이름, 트리거와 관계없이). 기본은 끝날 때까지 기다려 결과(Succeeded·Failed와 까닭)와 그동안의 진행 기록을 보인다.",
                    Schema(device, P("workflow", "string", "워크플로우 id나 이름.", true), P("wait", "boolean", "끝날 때까지 기다린다. 기본 true.")), false, RunAsync),
                new McpTool("emu_log", "진행 기록",
                    "emu_start로 띄운 장치의 진행 기록: 연결·끊김, 받은 클라이언트 쓰기, 워크플로우 진행(간격 트리거는 빼고)·실패, 통신 이상, 원격 조작. since를 주면 그 뒤를 앞에서부터, 없으면 최근 것을 보인다. 끝에 다음 since를 적는다.",
                    Schema(P("since", "integer", "이 번호 뒤의 줄부터(앞의 결과 끝에 적힌 번호)."), P("max", "integer", "보일 줄 수(1~1000). 기본 100."),
                        P("device", "string", "이 장치의 줄만.")), true, LogAsync),
                new McpTool("emu_api", "원격 제어 API",
                    "띄운(붙은) 장치의 원격 제어 API를 그대로 부른다. 다른 도구에 없는 것: 통신 이상 넣기·빼기(/devices/{장치}/faults), 접속 끊기(disconnect), 받지 않기·다시 받기(suspend·resume), " +
                    "워크플로우 정지·재개(/workflows/{id}/pause·resume), 메모리 스냅숏(snapshot). path \"/\"를 GET하면 목록과 본문 모양을 보인다.",
                    Schema(P("method", "string", "HTTP 메서드. 기본 GET.", false, new[] { "GET", "PUT", "POST", "DELETE" }),
                        P("path", "string", "/api 뒤의 경로(예: /devices/EQ01_PLC/faults). 이름은 URL 인코딩한다.", true),
                        P("body", "object", "PUT·POST 본문(JSON).")), false, ApiAsync),
            };
        }

        public IReadOnlyList<McpTool> All { get; }

        public async ValueTask DisposeAsync()
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                await StopOwnedAsync().ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        // ── 작성 도구 ──

        private Task<McpToolResult> DevicesAsync(JsonObject args, CancellationToken cancel)
        {
            var settings = LoadSettings();
            var only = Str(args, "device");
            var devices = string.IsNullOrWhiteSpace(only) ? settings.Devices.ToList() : new List<DeviceSettings> { PickDevice(settings, only) };
            var text = new StringBuilder();
            text.AppendLine("설정 " + _settingsPath + " (아래 경로는 이 폴더 기준)");
            text.AppendLine(StateText());
            var session = _session;
            var free = session is { Owned: true, Free: true } && !session.Run!.IsCompleted ? session.Endpoints : null;
            var loaded = devices.Select(device =>
            {
                var catalog = new EditorCatalog().Get(settings, device);
                var folder = WorkflowFolder(settings, device);
                return (Device: device, Catalog: catalog, Folder: folder, Entries: WorkflowEngine.LoadFolder(folder, catalog));
            }).ToList();

            // 작은 모델의 컨텍스트를 아끼려고, 워크플로우가 많으면 장치마다 id만 보인다.
            var brief = string.IsNullOrWhiteSpace(only) && loaded.Sum(d => d.Entries.Count) > BriefWorkflowCount;
            foreach (var (device, catalog, folder, entries) in loaded)
            {
                var where = free != null && free.TryGetValue(device.Name, out var endpoint) ? " (지금은 빈 포트 " + endpoint + "에 따로 띄웠다)" : string.Empty;
                text.AppendLine("장치 " + device.Name + ": " + device.ListenAddress + ":" + device.Port.ToString(CultureInfo.InvariantCulture) + where + (device.Enabled ? string.Empty : " (꺼져 있다: enabled false)"));
                text.AppendLine("  MAP " + Shown(settings.Resolve(device.MapFile)) + (catalog is null ? " (읽지 못했다. emu_check가 까닭을 보인다)" : " (블록 " + catalog.Blocks.Count + "개)"));
                if (!string.IsNullOrWhiteSpace(device.IoConfigFile))
                    text.AppendLine("  IOConfig " + Shown(settings.Resolve(device.IoConfigFile)) + (string.IsNullOrWhiteSpace(device.IoDriverName) ? string.Empty : " (드라이버 " + device.IoDriverName + ")"));
                var folderLine = "  워크플로우 폴더 " + Shown(folder) + (Directory.Exists(folder) ? " (워크플로우 " + entries.Count + "개)" : " (아직 없다. 만들고 파일을 두면 된다)");
                if (brief)
                {
                    text.AppendLine(folderLine + (entries.Count > 0 ? ": " + string.Join(", ", entries.Select(e => e.Id + Problems(e, true))) : string.Empty));
                    continue;
                }

                text.AppendLine(folderLine);
                foreach (var entry in entries)
                {
                    // 파일 이름이 id.workflow면 id만 적는다.
                    var file = Path.GetFileName(entry.FilePath);
                    var fileNote = string.Equals(file, entry.Id + ".workflow", StringComparison.OrdinalIgnoreCase) ? string.Empty : " (" + file + ")";
                    text.AppendLine("    " + entry.Id + fileNote + " · " + entry.Name + " · 트리거 " + entry.Trigger.Describe() + Problems(entry, false));
                }
            }

            if (brief) text.AppendLine("워크플로우가 많아 id만 보였다. 파일·이름·트리거는 device를 주고 본다(예: device: " + loaded[0].Device.Name + ").");
            return Done(text);

            static string Problems(WorkflowEntry entry, bool shortly)
            {
                var problems = (entry.Errors.Count > 0 ? ", 오류 " + entry.Errors.Count + "개" : string.Empty) + (entry.Warnings.Count > 0 ? ", 경고 " + entry.Warnings.Count + "개" : string.Empty);
                if (problems.Length == 0) return string.Empty;
                return shortly ? "(" + problems.Substring(2) + ")" : " (" + problems.Substring(2) + ". emu_check)";
            }
        }

        /// <summary>설정 파일 폴더 안이면 그 폴더 기준 경로, 밖이면 전체 경로.</summary>
        private string Shown(string? path)
        {
            if (string.IsNullOrEmpty(path)) return "(없음)";
            var folder = Path.GetDirectoryName(_settingsPath)!.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(path);
            return full.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && full.Length > folder.Length ? full.Substring(folder.Length) : full;
        }


        private Task<McpToolResult> TagsAsync(JsonObject args, CancellationToken cancel)
        {
            var settings = LoadSettings();
            var query = Str(args, "query");
            // 신호가 어느 장치의 것인지 모르고 찾는 일이 많다. 장치를 적으라고 하면 작은 모델은 다시 부르지 않고 사용자에게 되묻는다.
            var everywhere = string.IsNullOrWhiteSpace(Str(args, "device")) && settings.Devices.Count > 1 && !string.IsNullOrWhiteSpace(query);
            var max = Number(args, "max", everywhere ? 10 : 50, 1, TagSearch.MaxCount);
            if (!everywhere)
            {
                var device = PickDevice(settings, Str(args, "device"));
                return Done(AppendTags(new StringBuilder(), device, Catalog(settings, device), query, max));
            }

            var text = new StringBuilder();
            var without = new List<string>();
            var unread = new List<string>();
            foreach (var device in settings.Devices)
            {
                if (new EditorCatalog().Get(settings, device) is not { } catalog) unread.Add(device.Name);
                else if (TagSearch.Find(catalog, query, 1).Count == 0) without.Add(device.Name);
                else AppendTags(text, device, catalog, query, max);
            }

            if (text.Length == 0)
                text.AppendLine("어느 장치(" + string.Join(", ", without) + ")의 MAP에도 '" + query!.Trim() + "'에 맞는 것이 없다. 낱말을 줄이거나(앞 글자만, 하나만) 주소(D2000)로 찾는다.");
            else if (without.Count > 0)
                text.AppendLine("맞는 것이 없는 장치: " + string.Join(", ", without) + ".");
            if (unread.Count > 0) text.AppendLine("MAP을 읽지 못한 장치: " + string.Join(", ", unread) + "(emu_check가 까닭을 보인다).");
            return Done(text);
        }

        private static TagCatalog Catalog(EmulatorSettings settings, DeviceSettings device) =>
            new EditorCatalog().Get(settings, device)
            ?? throw new InvalidDataException("장치 " + device.Name + "의 MAP(" + settings.Resolve(device.MapFile) + ")을 읽지 못했다. emu_check가 까닭을 보인다.");

        private static StringBuilder AppendTags(StringBuilder text, DeviceSettings device, TagCatalog catalog, string? query, int max)
        {
            var found = TagSearch.Find(catalog, query, max + 1);
            text.AppendLine(string.IsNullOrWhiteSpace(query)
                ? device.Name + " MAP 블록 " + catalog.Blocks.Count + "개(이름, 주소, 항목 수):"
                : device.Name + " MAP에서 '" + query!.Trim() + "': " + (found.Count > max ? max + "개 넘게" : found.Count + "개") + "(이름, 주소, 형식):");
            var said = string.Empty;
            foreach (var match in found.Take(max))
            {
                // 영어로 찾은 모델은 REQUEST_PORT_STATE가 요청에 적힌 "포트 상태 요청"인 줄 몰랐다. 묶음 제목은 블록마다 되풀이하지 않는다.
                var note = match.ByNote ? match.Block.Note : match.Item is null && !string.IsNullOrWhiteSpace(query) && match.Block.Note != said ? Brief(match.Block.Note) : string.Empty;
                if (match.Item is null) said = match.Block.Note;
                text.AppendLine(match.Name + "  " + match.Address + "  " + match.Detail +
                                (match.Item is null && match.IoNames.Length > 0 ? "  IOName " + match.IoNames : string.Empty) +
                                (note.Length > 0 ? "  설명: " + note : string.Empty));
            }

            if (found.Count == 0) text.AppendLine("맞는 것이 없다. 낱말을 줄이거나(앞 글자만, 하나만) 주소(D2000)로 찾는다.");
            if (found.Count > max) text.AppendLine("더 있다. 낱말을 더 적거나 max를 늘린다.");
            return text;

            static string Brief(string note) => note.Length <= 60 ? note : note.Substring(0, 60).TrimEnd() + "...";
        }

        private Task<McpToolResult> NodesAsync(JsonObject args, CancellationToken cancel)
        {
            var typeId = Str(args, "type");
            var text = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(typeId))
            {
                AppendNode(text, EmulatorNodeTypes.Find(typeId!.Trim())
                                 ?? throw new ArgumentException("노드 형식 '" + typeId + "'가 없다. 있는 것: " + string.Join(", ", EmulatorNodeTypes.All.Select(t => t.TypeId)) + "."));
                return Done(text);
            }

            switch ((Str(args, "part") ?? "workflow").Trim().ToLowerInvariant())
            {
                case "expect":
                    text.AppendLine(ExpectGuideHere());
                    // 8K 모델은 두 번 다 이것만 부르고 워크플로우 형식을 지어냈다.
                    text.AppendLine();
                    text.AppendLine("이것은 기대 파일 쓰는 법이다. 워크플로우(.workflow)를 쓰려면 먼저 {\"part\": \"workflow\"}로 부른다(모양이 다르다).");
                    break;
                case "all":
                    text.AppendLine(Guide);
                    text.AppendLine();
                    text.AppendLine("노드(typeId, 나가는 포트, 속성: 이름 [종류, 필수, 기본값] 설명)");
                    foreach (var type in EmulatorNodeTypes.All) AppendNode(text, type);
                    break;
                case "workflow":
                    // 작은 모델의 컨텍스트를 아끼려고 노드는 한 줄씩만 보이고, 속성의 뜻은 type으로 따로 본다.
                    // 일하는 순서도 뺀다: 서버 설명(initialize)과 키트의 AGENTS.md에 있고, 8K 모델은 이 글 하나로 남은 자리를 다 쓴다.
                    text.AppendLine(WorkflowGuide);
                    text.AppendLine();
                    text.AppendLine("노드(typeId (이름) → 나가는 포트: 속성. *는 꼭 적는다. 속성의 뜻·기본값은 type으로 본다)");
                    foreach (var type in EmulatorNodeTypes.All)
                        text.AppendLine(type.TypeId + " (" + type.DisplayName + ") → " + string.Join(", ", type.OutputPorts) + ": " +
                                        string.Join(", ", type.Properties.Select(p => p.Name + (p.Required && p.DefaultValue is null ? "*" : string.Empty))));
                    text.AppendLine();
                    text.AppendLine("기대 파일 쓰는 법은 {\"part\": \"expect\"}, 모두 한 번에(노드 속성 설명까지)는 {\"part\": \"all\"}로 부른다.");
                    break;
                default:
                    throw new ArgumentException("part는 workflow(기본), expect, all 가운데 하나다.");
            }

            return Done(text);
        }

        /// <summary>기대 파일 쓰는 법. 설정에 장치가 여럿이면 예에 device 줄을 넣는다: 작은 모델은 예를 그대로 따라 쓴다.</summary>
        private string ExpectGuideHere()
        {
            const string After = "name: LOT 시작 주고받기\n";
            List<string> devices;
            try
            {
                devices = LoadSettings().Devices.Where(d => d.Enabled).Select(d => d.Name).ToList();
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                return ExpectGuide; // 설정을 못 읽어도 쓰는 법은 보인다
            }

            return devices.Count < 2
                ? ExpectGuide
                : ExpectGuide.Replace(After, After + ("device: " + devices[0]).PadRight(29) + "# 시험할 장치: " + string.Join(", ", devices) + " 가운데 하나\n");
        }

        private static void AppendNode(StringBuilder text, NodeTypeInfo type)
        {
            text.AppendLine(type.TypeId + " (" + type.DisplayName + ") → " + string.Join(", ", type.OutputPorts));
            text.AppendLine("  " + type.Description);
            foreach (var property in type.Properties)
            {
                var notes = new List<string> { KindText(property.Kind) };
                if (property.Required) notes.Add("필수");
                if (property.DefaultValue != null) notes.Add("기본 " + property.DefaultValue);
                text.AppendLine("  - " + property.Name + " [" + string.Join(", ", notes) + "] " + property.DisplayName);
            }
        }


        private async Task<McpToolResult> CheckAsync(JsonObject args, CancellationToken cancel)
        {
            var strict = Flag(args, "strict", false);
            var output = new StringWriter();
            var code = await HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = _settingsPath, CheckOnly = true, Strict = strict }, output, cancel).ConfigureAwait(false);
            return new McpToolResult(WithoutTimes(output.ToString()) + "\n" + ExitText(code));
        }

        // ── 실행 도구 ──

        private async Task<McpToolResult> ExpectAsync(JsonObject args, CancellationToken cancel)
        {
            var file = FindFile(Need(args, "file", "samples/emulator.expect.yaml"));
            var seconds = Seconds(args, "seconds");
            var verbose = Flag(args, "verbose", false);
            var free = Flag(args, "freePorts", false);
            await _gate.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                var closed = await StopOwnedAsync().ConfigureAwait(false) != null;
                var options = new HeadlessOptions { SettingsPath = _settingsPath, ExpectPath = file, Duration = seconds, AgentLog = verbose, FreePorts = free };
                var output = new StringWriter();
                var code = await HeadlessRunner.RunAsync(options, output, cancel).ConfigureAwait(false);
                var moved = false;
                if (code == HeadlessExitCode.AlreadyRunning)
                {
                    // 같은 설정이 화면·서비스에서 돈다. 기대 시험은 어차피 장치를 새로 띄우므로 그쪽은 그대로 두고 빈 포트에 따로 띄운다.
                    moved = true;
                    options.FreePorts = true;
                    output = new StringWriter();
                    code = await HeadlessRunner.RunAsync(options, output, cancel).ConfigureAwait(false);
                }

                var text = new StringBuilder();
                if (closed) text.AppendLine("emu_start로 띄워 둔 장치를 닫고 새로 띄워 봤다(다시 보려면 emu_start).");
                if (moved) text.AppendLine("같은 설정 파일이 화면이나 서비스에서 돌고 있어 빈 포트에 따로 띄워 시험했다(그쪽 장치·클라이언트는 그대로 두었고 값이 섞이지 않는다).");
                text.AppendLine(ExitText(code) + " · 기대 파일 " + file);
                var lines = output.ToString();
                if (code == HeadlessExitCode.Ok && !verbose)
                {
                    // 모두 통과하면 결과만 돌려준다(진행 기록은 실패를 고칠 때 쓴다). 작은 모델의 컨텍스트를 아낀다.
                    text.AppendLine(WindowExpectations.ResultLines(lines));
                    text.AppendLine("모두 통과해 진행 기록은 뺐다(보려면 verbose: true).");
                }
                else
                {
                    text.Append(lines);
                }

                // 모양이 틀린 파일이면 쓰는 법을 같이 준다. 8K 모델은 짧은 예만 보고 나머지 키를 지어내 같은 오류를 서너 번 받았다.
                if (code == HeadlessExitCode.Settings && File.Exists(file) && Unreadable(file)) text.AppendLine().AppendLine(ExpectGuideHere());
                if (!options.FreePorts && code == HeadlessExitCode.Device && PortTaken(lines)) text.AppendLine(PortHint);
                var failedToRun = code == HeadlessExitCode.Usage || code == HeadlessExitCode.Settings || code == HeadlessExitCode.AlreadyRunning;
                return new McpToolResult(text.ToString().TrimEnd(), failedToRun);
            }
            finally
            {
                _gate.Release();
            }
        }

        private static bool Unreadable(string expectFile)
        {
            try
            {
                ExpectationFile.Load(expectFile);
                return false;
            }
            catch (InvalidDataException)
            {
                return true;
            }
        }

        private async Task<McpToolResult> StartAsync(JsonObject args, CancellationToken cancel)
        {
            var url = Str(args, "url");
            var free = Flag(args, "freePorts", false);
            if (free && !string.IsNullOrWhiteSpace(url)) throw new ArgumentException("url(붙기)과 freePorts(따로 띄우기)는 같이 쓰지 않는다.");
            await _gate.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                if (_session is Session running)
                {
                    if (!running.Owned || !running.Run!.IsCompleted) return new McpToolResult("이미 띄워 두었다. " + StateText() + " 다시 띄우려면 emu_stop 뒤에 부른다.");
                    await StopOwnedAsync().ConfigureAwait(false); // 스스로 끝난 것을 치운다.
                }

                if (!string.IsNullOrWhiteSpace(url)) return await AttachAsync(url!.Trim(), LoadSettings().Remote?.Token, null, cancel).ConfigureAwait(false);

                var log = new LineLog(LogCapacity);
                var started = new TaskCompletionSource<EmulatorHost>(TaskCreationOptions.RunContinuationsAsynchronously);
                // 원격 제어는 빈 포트에 켠다(설정의 토큰은 그대로). 이 서버의 실행 도구가 그리로 부른다.
                var options = new HeadlessOptions { SettingsPath = _settingsPath, RemotePort = 0, AgentLog = true, FreePorts = free, Started = h => started.TrySetResult(h) };
                var stop = new CancellationTokenSource();
                var run = Task.Run(() => HeadlessRunner.RunAsync(options, log, stop.Token));
                Task first;
                using (cancel.Register(() => stop.Cancel()))
                    first = await Task.WhenAny(started.Task, run).ConfigureAwait(false);
                if (first == run)
                {
                    var code = await run.ConfigureAwait(false);
                    stop.Dispose();
                    if (code == HeadlessExitCode.AlreadyRunning)
                    {
                        var settings = LoadSettings();
                        if (settings.Remote is RemoteSettings remote && remote.Enabled)
                            return await AttachAsync("http://127.0.0.1:" + remote.Port.ToString(CultureInfo.InvariantCulture) + "/api", remote.Token, "같은 설정 파일로 이미 돌고 있어(서비스나 화면) ", cancel).ConfigureAwait(false);
                        return new McpToolResult(log.Since(0) + "\n같은 설정 파일로 이미 돌고 있다(화면이나 서비스). 그쪽 값을 보려면 그쪽 설정에 원격 제어(remote)를 켜면 거기에 붙는다(url로 주소를 줄 수도 있다). " +
                            "워크플로우를 시험만 하려면 freePorts: true로 빈 포트에 따로 띄운다(그쪽과 값이 섞이지 않는다). 기대 시험(emu_expect)은 그대로 된다.", true);
                    }

                    var lines = log.Since(0);
                    return new McpToolResult(lines + "\n" + ExitText(code) + (!free && PortTaken(lines) ? "\n" + PortHint : string.Empty), true);
                }

                var host = await started.Task.ConfigureAwait(false);
                if (host.Remote is null)
                {
                    stop.Cancel();
                    await run.ConfigureAwait(false);
                    stop.Dispose();
                    return new McpToolResult(log.Since(0) + "\n원격 제어를 켜지 못해 닫았다: " + host.RemoteError, true);
                }

                var endpoints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var device in host.Devices)
                    if (device.Device?.LocalEndPoint is { } endpoint) endpoints[device.Name] = endpoint.ToString();
                _session = new Session(new RemoteApi(host.Remote.BaseUrl, host.Settings.Remote?.Token), log, stop, run) { Free = free, Endpoints = endpoints };
                return new McpToolResult(WithoutNodeSteps(log.Since(0)) + "\n" + (free ? "빈 포트에 따로 " : string.Empty) +
                    "띄웠다. emu_write(클라이언트처럼 쓰기)·emu_read·emu_run·emu_log·emu_api를 쓰고 다 보면 emu_stop. 노드 진행까지 보려면 emu_log. 원격 제어 " + host.Remote.BaseUrl);
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task<McpToolResult> AttachAsync(string url, string? token, string? why, CancellationToken cancel)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                throw new ArgumentException("url '" + url + "'는 http 주소가 아니다(예: http://127.0.0.1:8790/api).");
            var baseUrl = url.TrimEnd('/');
            if (!baseUrl.EndsWith("/api", StringComparison.OrdinalIgnoreCase)) baseUrl += "/api";
            var api = new RemoteApi(baseUrl, token);
            RemoteReply reply;
            try
            {
                reply = await api.SendAsync("GET", "/status", null, cancel).ConfigureAwait(false);
            }
            catch (IOException ex)
            {
                return new McpToolResult((why ?? string.Empty) + "원격 제어 " + api.BaseUrl + "에 붙으려 했지만 못 붙었다: " + ex.Message, true);
            }

            if (!reply.Ok) return new McpToolResult((why ?? string.Empty) + "원격 제어 " + api.BaseUrl + "가 " + reply.Status + "로 답했다: " + reply.Error, true);
            _session = new Session(api, null, null, null);
            return new McpToolResult((why ?? string.Empty) + "원격 제어 " + api.BaseUrl + "에 붙었다. emu_write·emu_read·emu_run·emu_api를 쓴다(진행 기록은 그쪽 기록 파일에 있다).\n상태: " + reply.Compact);
        }

        private async Task<McpToolResult> StopAsync(JsonObject args, CancellationToken cancel)
        {
            await _gate.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                var session = _session;
                if (session is null) return new McpToolResult("띄운 것이 없다.");
                if (!session.Owned)
                {
                    _session = null;
                    return new McpToolResult("원격 제어 " + session.Api.BaseUrl + "를 놓았다(그쪽 장치는 그대로 돈다).");
                }

                var mark = session.Log!.Last;
                var code = await StopOwnedAsync().ConfigureAwait(false);
                return new McpToolResult(session.Log.Since(mark) + "\n닫았다. " + ExitText(code ?? HeadlessExitCode.Ok));
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task<McpToolResult> ReadAsync(JsonObject args, CancellationToken cancel)
        {
            var session = Require();
            var device = PickDevice(LoadSettings(), Str(args, "device")).Name;
            var names = Need(args, "tags", "LOT_START_REQ; LOT_START_REPLY.REPLY")
                .Split(new[] { ';', ',', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries).Select(n => n.Trim()).Where(n => n.Length > 0).ToList();
            var text = new StringBuilder();
            var failed = 0;
            foreach (var name in names)
            {
                var dot = name.IndexOf('.');
                var tag = dot < 0 ? name : name.Substring(0, dot);
                var item = dot < 0 ? null : name.Substring(dot + 1);
                var reply = await session.Api.SendAsync("GET", TagPath(device, tag, item), null, cancel).ConfigureAwait(false);
                if (!reply.Ok)
                {
                    failed++;
                    text.AppendLine(name + ": 읽지 못했다(" + reply.Status + "): " + reply.Error);
                    continue;
                }

                text.AppendLine(Describe(reply.Json));
            }

            return new McpToolResult(text.ToString().TrimEnd(), failed == names.Count);
        }

        private async Task<McpToolResult> WriteAsync(JsonObject args, CancellationToken cancel)
        {
            var session = Require();
            var device = PickDevice(LoadSettings(), Str(args, "device")).Name;
            var asClient = (Str(args, "as") ?? "client").Trim().ToLowerInvariant() switch
            {
                "client" => true,
                "emulator" => false,
                var other => throw new ArgumentException("as는 client나 emulator다: '" + other + "'."),
            };
            var entries = WriteList.Parse(Need(args, "writes", "LOT_START_REQ.LOT_ID = LOT-0001; LOT_START_REQ.REQ = 1"), null);
            if (entries.Count == 0) throw new ArgumentException("writes에 쓸 값이 없다(예: LOT_START_REQ.REQ = 1).");

            // 블록마다 한 번에, 처음 나온 블록 순서대로(워크플로우의 쓸 값 목록·기대 파일의 client write와 같다).
            var groups = new List<KeyValuePair<string, JsonObject>>();
            foreach (var entry in entries)
            {
                if (entry.Tag is null || entry.Item is null) throw new ArgumentException("'" + entry.Target + " = …'는 태그.항목 = 값으로 적는다.");
                var index = groups.FindIndex(g => string.Equals(g.Key, entry.Tag, StringComparison.OrdinalIgnoreCase));
                if (index < 0)
                {
                    groups.Add(new KeyValuePair<string, JsonObject>(entry.Tag, new JsonObject()));
                    index = groups.Count - 1;
                }

                groups[index].Value[entry.Item] = entry.Value;
            }

            var text = new StringBuilder(asClient ? "클라이언트처럼 썼다(MC 3E 일괄 쓰기):\n" : "에뮬레이터 쪽 값으로 썼다:\n");
            foreach (var group in groups)
            {
                var body = McpServer.Serialize(new JsonObject { ["values"] = group.Value });
                var reply = await session.Api.SendAsync("PUT", TagPath(device, group.Key, null) + "?as=" + (asClient ? "client" : "emulator"), body, cancel).ConfigureAwait(false);
                if (!reply.Ok)
                {
                    text.AppendLine(group.Key + "에서 멈췄다(" + reply.Status + "): " + reply.Error);
                    if (groups.IndexOf(group) > 0) text.AppendLine("앞의 블록은 이미 썼다.");
                    return new McpToolResult(text.ToString().TrimEnd(), true);
                }

                text.AppendLine(Describe(reply.Json));
            }

            return new McpToolResult(text.ToString().TrimEnd());
        }

        private async Task<McpToolResult> RunAsync(JsonObject args, CancellationToken cancel)
        {
            var session = Require();
            var device = PickDevice(LoadSettings(), Str(args, "device")).Name;
            var workflow = Need(args, "workflow", "lot-start-reply");
            var wait = Flag(args, "wait", true);
            var mark = session.Log?.Last ?? 0;
            var reply = await session.Api.SendAsync("POST", "/devices/" + RemoteApi.Segment(device) + "/workflows/" + RemoteApi.Segment(workflow) + "/run" + (wait ? "?wait=true" : string.Empty), null, cancel).ConfigureAwait(false);
            var text = new StringBuilder();
            text.AppendLine(reply.Ok ? (wait ? "실행 결과: " : "실행을 시작했다: ") + reply.Compact : "실행하지 못했다(" + reply.Status + "): " + reply.Error);
            if (wait && session.Log != null)
            {
                var lines = session.Log.Since(mark);
                if (lines.Length > 0) text.AppendLine("그동안의 진행 기록:").AppendLine(lines);
            }

            return new McpToolResult(text.ToString().TrimEnd(), !reply.Ok);
        }

        private Task<McpToolResult> LogAsync(JsonObject args, CancellationToken cancel)
        {
            var session = Require();
            if (session.Log is null) throw new InvalidOperationException("원격 제어로 붙은 곳의 진행 기록은 여기서 볼 수 없다. 그쪽 기록 파일(설정의 logs 폴더)을 본다.");
            long? since = args["since"] is null ? (long?)null : Number(args, "since", 0, 0, int.MaxValue);
            var page = session.Log.Read(since, Number(args, "max", 100, 1, 1000), Str(args, "device"));
            var text = new StringBuilder();
            if (page.Dropped) text.AppendLine("(since 뒤의 앞줄 몇은 이미 지웠다. 최근 " + LogCapacity + "줄만 둔다.)");
            if (page.Earlier) text.AppendLine("(앞의 줄은 뺐다. since로 처음부터 읽는다.)");
            foreach (var line in page.Lines) text.AppendLine(line);
            if (page.Lines.Count == 0) text.AppendLine(since is null ? "기록이 없다." : "since 뒤로 새 줄이 없다.");
            text.Append("다음 since: " + page.Next.ToString(CultureInfo.InvariantCulture) + (page.More ? " (더 있다)" : string.Empty));
            return Done(text);
        }

        private async Task<McpToolResult> ApiAsync(JsonObject args, CancellationToken cancel)
        {
            var session = Require();
            var method = (Str(args, "method") ?? "GET").Trim().ToUpperInvariant();
            if (method != "GET" && method != "PUT" && method != "POST" && method != "DELETE") throw new ArgumentException("method는 GET, PUT, POST, DELETE 중 하나다: '" + method + "'.");
            var path = Need(args, "path", "/devices/EQ01_PLC/faults");
            var body = args["body"] switch
            {
                null => null,
                JsonValue value when value.TryGetValue<string>(out var raw) => raw,
                JsonNode node => McpServer.Serialize(node),
            };
            var reply = await session.Api.SendAsync(method, path, body, cancel).ConfigureAwait(false);
            return new McpToolResult(reply.Status.ToString(CultureInfo.InvariantCulture) + " " + reply.Compact, !reply.Ok);
        }

        // ── 실행 상태 ──

        /// <summary>띄운(붙은) 것. emu_start가 만들고 emu_stop·emu_expect가 치운다.</summary>
        private sealed class Session
        {
            public Session(RemoteApi api, LineLog? log, CancellationTokenSource? stop, Task<int>? run)
            {
                Api = api;
                Log = log;
                Stop = stop;
                Run = run;
            }

            public RemoteApi Api { get; }

            /// <summary>이 서버가 띄웠으면 그 콘솔 줄. 붙은 것이면 null.</summary>
            public LineLog? Log { get; }

            public CancellationTokenSource? Stop { get; }

            /// <summary>띄운 실행(<see cref="HeadlessRunner.RunAsync"/>). 끝나면 종료 코드.</summary>
            public Task<int>? Run { get; }

            public bool Owned => Run != null;

            /// <summary>설정의 포트 대신 빈 포트에 따로 띄웠다(화면·서비스와 따로).</summary>
            public bool Free { get; set; }

            /// <summary>이 서버가 띄운 장치가 받는 주소(장치 이름 → 주소). 빈 포트로 띄웠으면 설정의 포트와 다르다.</summary>
            public IReadOnlyDictionary<string, string> Endpoints { get; set; } = new Dictionary<string, string>();
        }

        private Session Require()
        {
            var session = _session ?? throw new InvalidOperationException("장치를 띄우지 않았다. emu_start를 먼저 부른다(기대 시험만 할 때는 emu_expect).");
            if (session.Owned && session.Run!.IsCompleted)
                throw new InvalidOperationException("띄운 장치가 끝났다(" + ExitText(session.Run.Status == TaskStatus.RanToCompletion ? session.Run.Result : -1) + "). emu_log로 까닭을 보고 emu_start로 다시 띄운다.");
            return session;
        }

        /// <summary>이 서버가 띄운 것을 닫는다. 닫았으면 종료 코드, 띄운 것이 없었으면(붙은 것은 두고) null. <see cref="_gate"/> 안에서 부른다.</summary>
        private async Task<int?> StopOwnedAsync()
        {
            var session = _session;
            if (session?.Run is null) return null;
            _session = null;
            session.Stop!.Cancel();
            try
            {
                return await session.Run.ConfigureAwait(false);
            }
            finally
            {
                session.Stop.Dispose();
            }
        }

        private string StateText()
        {
            var session = _session;
            if (session is null) return "실행: 띄우지 않았다(emu_start로 띄워 두거나, emu_expect가 시험하는 동안만 띄운다).";
            if (!session.Owned) return "실행: 원격 제어 " + session.Api.BaseUrl + "에 붙었다(서비스나 화면에서 돈다).";
            return session.Run!.IsCompleted
                ? "실행: 띄운 장치가 끝났다(emu_log로 까닭을 본다)."
                : session.Free
                    ? "실행: 이 서버가 빈 포트에 따로 띄웠다(화면·서비스의 장치와 따로, 원격 제어 " + session.Api.BaseUrl + ")."
                    : "실행: 이 서버가 띄웠다(원격 제어 " + session.Api.BaseUrl + ").";
        }

        // ── 도움 ──

        private EmulatorSettings LoadSettings()
        {
            try
            {
                return EmulatorSettings.Load(_settingsPath);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                throw new InvalidDataException("설정을 읽지 못했다(" + _settingsPath + "): " + ex.Message, ex);
            }
        }

        private static DeviceSettings PickDevice(EmulatorSettings settings, string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                if (settings.Devices.Count == 1) return settings.Devices[0];
                throw new ArgumentException(settings.Devices.Count == 0
                    ? "설정에 장치가 없다."
                    : "장치가 여럿이다. device를 적는다: " + string.Join(", ", settings.Devices.Select(d => d.Name)) + ".");
            }

            return settings.Devices.FirstOrDefault(d => string.Equals(d.Name, name!.Trim(), StringComparison.OrdinalIgnoreCase))
                   ?? throw new ArgumentException("장치 '" + name + "'가 없다. 있는 장치: " + string.Join(", ", settings.Devices.Select(d => d.Name)) + ".");
        }

        private static string WorkflowFolder(EmulatorSettings settings, DeviceSettings device) =>
            settings.Resolve(string.IsNullOrWhiteSpace(device.WorkflowFolder) ? "workflows" : device.WorkflowFolder)!;

        /// <summary>상대 경로는 지금 폴더(에이전트의 작업 폴더)에서, 없으면 설정 파일 폴더에서 찾는다.</summary>
        private string FindFile(string path)
        {
            if (Path.IsPathRooted(path)) return ExpectationFile.FullPath(path);
            var fromCurrent = ExpectationFile.FullPath(path);
            if (Found(fromCurrent)) return fromCurrent;
            var fromSettings = ExpectationFile.FullPath(Path.Combine(Path.GetDirectoryName(_settingsPath)!, path));
            return Found(fromSettings) ? fromSettings : fromCurrent;

            // *.expect.yaml 같은 꼴이면 맞는 파일이 하나라도 있는 쪽.
            static bool Found(string full)
            {
                if (!ExpectationFile.IsPattern(full)) return File.Exists(full);
                try
                {
                    return ExpectationFile.Resolve(full).Count > 0;
                }
                catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException)
                {
                    return false;
                }
            }
        }

        private static string TagPath(string device, string tag, string? item) =>
            "/devices/" + RemoteApi.Segment(device) + "/tags/" + RemoteApi.Segment(tag) + (item is null ? string.Empty : "/" + RemoteApi.Segment(item));

        /// <summary>원격 제어가 돌려준 블록·항목 값을 한 글로.</summary>
        private static string Describe(JsonNode? json)
        {
            if (!(json is JsonObject o)) return json is null ? string.Empty : McpServer.Serialize(json);
            var tag = Text(o["tag"]);
            var block = Text(o["block"]);
            var name = tag + (block != null && !string.Equals(block, tag, StringComparison.Ordinal) ? " (" + block + ")" : string.Empty);
            if (o["values"] is JsonObject values)
            {
                var text = new StringBuilder(name + " " + Text(o["address"]) + ":");
                foreach (var pair in values) text.Append("\n  " + pair.Key + " = " + Text(pair.Value));
                return text.ToString();
            }

            return name + "." + Text(o["item"]) + " = " + Text(o["value"]);
        }

        private static string KindText(NodePropertyKind kind) => kind switch
        {
            NodePropertyKind.Integer => "정수",
            NodePropertyKind.Operator => "비교 eq ne gt ge lt le(= != > >= < <=)",
            NodePropertyKind.Match => "all|any",
            NodePropertyKind.Tag => "태그",
            NodePropertyKind.Item => "항목",
            NodePropertyKind.Conditions => "조건 목록",
            NodePropertyKind.Writes => "쓸 값 목록",
            NodePropertyKind.Reads => "읽을 값 목록",
            NodePropertyKind.Args => "변수 목록",
            _ => "글",
        };

        private static string ExitText(int code) => HeadlessExitCode.Describe(code);

        /// <summary>장치 포트를 열지 못한 줄(EmulatorHost: "포트 5001을 열지 못했다"). 원격 제어 포트(127.0.0.1:…)는 빼고 본다.</summary>
        private static readonly Regex PortTakenLine = new Regex(@"포트 \d+[을를] 열지 못했다", RegexOptions.CultureInvariant);

        private static bool PortTaken(string lines) => PortTakenLine.IsMatch(lines);

        /// <summary>콘솔 줄 앞의 시각을 뺀다(검사 결과에는 필요 없다).</summary>
        private static string WithoutTimes(string text) => WindowExpectations.WithoutTimes(text);

        private static readonly Regex NodeStep = new Regex(@" #\d+ (노드 시작|노드 끝|실행 시작:) ", RegexOptions.CultureInvariant);

        /// <summary>띄운 뒤의 진행 기록에서 노드마다의 줄을 빼고 시각 없이 남긴다(실행 끝은 남는다).</summary>
        private static string WithoutNodeSteps(string log) =>
            string.Join("\n", WithoutTimes(log).Split('\n').Where(line => !NodeStep.IsMatch(line)));

        private static Task<McpToolResult> Done(StringBuilder text) => Task.FromResult(new McpToolResult(text.ToString().TrimEnd()));

        private static string? Text(JsonNode? node) => node switch
        {
            null => null,
            JsonValue value when value.TryGetValue<string>(out var text) => text,
            _ => node.ToJsonString(),
        };

        private static string? Str(JsonObject args, string name)
        {
            var node = args[name];
            if (node is null) return null;
            if (node is JsonValue value) return value.TryGetValue<string>(out var text) ? text : value.ToJsonString();
            throw new ArgumentException(name + "는 글로 적는다.");
        }

        private static string Need(JsonObject args, string name, string example)
        {
            var text = Str(args, name);
            if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException(name + "를 적는다(예: " + example + ").");
            return text!.Trim();
        }

        private static bool Flag(JsonObject args, string name, bool fallback)
        {
            var node = args[name];
            if (node is null) return fallback;
            if (node is JsonValue value)
            {
                if (value.TryGetValue<bool>(out var flag)) return flag;
                if (value.TryGetValue<string>(out var text) && bool.TryParse(text.Trim(), out flag)) return flag;
            }

            throw new ArgumentException(name + "는 true나 false다.");
        }

        private static int Number(JsonObject args, string name, int fallback, int min, int max)
        {
            var node = args[name];
            if (node is null) return fallback;
            if (node is JsonValue value && (value.TryGetValue<int>(out var number) ||
                                            value.TryGetValue<string>(out var text) && int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number)))
            {
                if (number < min || number > max) throw new ArgumentException(name + "는 " + min.ToString(CultureInfo.InvariantCulture) + "~" + max.ToString(CultureInfo.InvariantCulture) + "다.");
                return number;
            }

            throw new ArgumentException(name + "는 정수다.");
        }

        private static TimeSpan? Seconds(JsonObject args, string name)
        {
            var node = args[name];
            if (node is null) return null;
            if (node is JsonValue value && (value.TryGetValue<double>(out var seconds) ||
                                            value.TryGetValue<string>(out var text) && double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds)))
            {
                if (!(seconds > 0 && seconds <= 3600)) throw new ArgumentException(name + "는 0보다 크고 3600 이하인 초다.");
                return TimeSpan.FromSeconds(seconds);
            }

            throw new ArgumentException(name + "는 초(수)다.");
        }

        private sealed class Property
        {
            public Property(string name, string type, string description, bool required, string[]? values)
            {
                Name = name;
                Type = type;
                Description = description;
                Required = required;
                Values = values;
            }

            public string Name { get; }

            public string Type { get; }

            public string Description { get; }

            public bool Required { get; }

            public string[]? Values { get; }
        }

        private static Property P(string name, string type, string description, bool required = false, string[]? values = null) =>
            new Property(name, type, description, required, values);

        private static JsonObject Schema(params Property[] properties)
        {
            var map = new JsonObject();
            var required = new JsonArray();
            foreach (var property in properties)
            {
                var schema = new JsonObject { ["type"] = property.Type, ["description"] = property.Description };
                if (property.Values != null) schema["enum"] = new JsonArray(property.Values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());
                map[property.Name] = schema;
                if (property.Required) required.Add((JsonNode?)JsonValue.Create(property.Name));
            }

            var result = new JsonObject { ["type"] = "object", ["properties"] = map };
            if (required.Count > 0) result["required"] = required;
            return result;
        }
    }
}
