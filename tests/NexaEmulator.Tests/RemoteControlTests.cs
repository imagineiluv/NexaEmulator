using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using NexaEmulator.Configuration;
using NexaEmulator.Runtime;
using NexaLogic.Plc.Simulator;
using NexaOps.Common;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>127.0.0.1 원격 제어(HTTP, JSON). 요청은 HTTP/1.1을 그대로 써서 보낸다(머리를 마음대로 넣어 보려고).</summary>
    public class RemoteControlTests
    {
        [Fact]
        public async Task Status_tags_read_and_write_over_http()
        {
            await using var host = await StartAsync();
            var remote = host.Remote!;
            var actions = new List<RemoteActionEventArgs>();
            remote.Acted += (s, e) => { lock (actions) actions.Add(e); };
            Assert.Equal("127.0.0.1", remote.LocalEndPoint.Address.ToString());

            var (code, help) = await SendAsync(remote, "GET", "/api");
            Assert.Equal(200, code);
            Assert.StartsWith("NexaEmulator ", help.RootElement.GetProperty("product").GetString());
            Assert.Contains(help.RootElement.GetProperty("endpoints").EnumerateArray(), e => e.GetString()!.StartsWith("PUT    /api/devices/{장치}/tags/{태그}/{항목}"));

            var (_, status) = await SendAsync(remote, "GET", "/api/status");
            var device = status.RootElement.GetProperty("devices").EnumerateArray().Single();
            Assert.Equal("EQ01_PLC", device.GetProperty("name").GetString());
            Assert.True(device.GetProperty("listening").GetBoolean());
            Assert.Equal(6, device.GetProperty("workflows").GetInt32());
            Assert.False(device.GetProperty("faults").GetProperty("active").GetBoolean());

            JsonDocument item;
            (code, item) = await SendAsync(remote, "PUT", "/api/devices/eq01_plc/tags/EQ01_LOT_START_REQ/QTY", "{\"value\": 25}");
            Assert.Equal(200, code);
            Assert.Equal("25", item.RootElement.GetProperty("value").GetString());
            Assert.Equal("LOT_START_REQ", item.RootElement.GetProperty("block").GetString());
            Assert.Equal("25", host.Devices[0].Device!.ReadItem("EQ01_LOT_START_REQ", "QTY"));

            JsonDocument block;
            (code, block) = await SendAsync(remote, "PUT", "/api/devices/EQ01_PLC/tags/EQ01_LOT_START_REQ", "{\"values\": {\"LOT_ID\": \"LOT-7\", \"QTY\": \"3\"}}");
            Assert.Equal(200, code);
            Assert.Equal("LOT-7", block.RootElement.GetProperty("values").GetProperty("LOT_ID").GetString());
            Assert.Equal("3", block.RootElement.GetProperty("values").GetProperty("QTY").GetString());

            JsonDocument list;
            (code, list) = await SendAsync(remote, "GET", "/api/devices/EQ01_PLC/tags");
            Assert.Equal(200, code);
            Assert.Contains(list.RootElement.GetProperty("tags").EnumerateArray(), t => t.GetProperty("block").GetString() == "LOT_START_REQ" && t.GetProperty("item").GetString() == "LOT_ID" && t.GetProperty("value").GetString() == "LOT-7");

            // 이름은 URL 인코딩한다.
            (code, item) = await SendAsync(remote, "GET", "/api/devices/EQ01_PLC/tags/" + Uri.EscapeDataString("EQ01_LOT_START_REQ") + "/LOT_ID");
            Assert.Equal("LOT-7", item.RootElement.GetProperty("value").GetString());

            lock (actions)
            {
                Assert.Equal(2, actions.Count);
                Assert.Equal("EQ01_PLC", actions[0].Device);
                Assert.Equal("태그 EQ01_LOT_START_REQ.QTY에 썼다: 25", actions[0].Text);
                Assert.Equal("태그 EQ01_LOT_START_REQ에 썼다: LOT_ID=LOT-7, QTY=3", actions[1].Text);
            }
        }

        /// <summary>?as=client는 장치가 받는 포트로 MC 일괄 쓰기를 보낸다. 그래서 source: client 쓰기 트리거(lot-start-reply)가 걸린다.</summary>
        [Fact]
        public async Task As_client_writes_go_through_the_mc_port_and_fire_client_triggers()
        {
            await using var host = await StartAsync();
            var remote = host.Remote!;
            var device = host.Devices[0].Device!;
            await TestSupport.EventuallyAsync(() => device.ReadItem("EQ01_STATUS", "MODE") == "1", "시작 워크플로우가 MODE를 쓴다");
            var sources = new List<McWriteSource>();
            device.BlockWritten += (s, e) => { if (e.Block.Name == "LOT_START_REQ") lock (sources) sources.Add(e.Source); };
            var actions = new List<string>();
            remote.Acted += (s, e) => { lock (actions) actions.Add(e.Text); };

            // 기본(에뮬레이터 쓰기)은 클라이언트 쓰기 트리거를 걸지 않는다.
            var (code, _) = await SendAsync(remote, "PUT", "/api/devices/EQ01_PLC/tags/EQ01_LOT_START_REQ", "{\"values\": {\"QTY\": \"25\", \"REQ\": \"1\"}}");
            Assert.Equal(200, code);
            await Task.Delay(300);
            Assert.Equal("0", device.ReadItem("EQ01_LOT_START_REPLY", "REPLY"));
            (code, _) = await SendAsync(remote, "PUT", "/api/devices/EQ01_PLC/tags/EQ01_LOT_START_REQ/REQ?as=emulator", "{\"value\": 0}");
            Assert.Equal(200, code);

            JsonDocument block;
            (code, block) = await SendAsync(remote, "PUT", "/api/devices/EQ01_PLC/tags/EQ01_LOT_START_REQ?as=client", "{\"values\": {\"REQ\": 1}}");
            Assert.Equal(200, code);
            Assert.Equal("1", block.RootElement.GetProperty("values").GetProperty("REQ").GetString());
            Assert.Equal("25", block.RootElement.GetProperty("values").GetProperty("QTY").GetString());
            await TestSupport.EventuallyAsync(() => device.ReadItem("EQ01_LOT_START_REPLY", "REPLY") == "1", "클라이언트 쓰기로 응답 워크플로우가 돈다");
            Assert.Equal("1", device.ReadItem("EQ01_LOT_START_REPLY", "RESULT"));

            JsonDocument item;
            (code, item) = await SendAsync(remote, "PUT", "/api/devices/EQ01_PLC/tags/EQ01_LOT_START_REQ/REQ?as=client", "{\"value\": 0}");
            Assert.Equal(200, code);
            Assert.Equal("0", item.RootElement.GetProperty("value").GetString());
            await TestSupport.EventuallyAsync(() => device.ReadItem("EQ01_LOT_START_REPLY", "REPLY") == "0", "요청을 내리면 응답도 내린다");

            lock (sources) Assert.Equal(new[] { McWriteSource.Host, McWriteSource.Host, McWriteSource.Client, McWriteSource.Client }, sources);
            lock (actions)
            {
                Assert.Contains("태그 EQ01_LOT_START_REQ에 클라이언트로 썼다: REQ=1", actions);
                Assert.Contains("태그 EQ01_LOT_START_REQ.REQ에 클라이언트로 썼다: 0", actions);
            }

            // 틀린 as와 값은 400, 장치가 거절하면 502, 받지 않기 중이면 409.
            JsonDocument error;
            (code, error) = await SendAsync(remote, "PUT", "/api/devices/EQ01_PLC/tags/EQ01_LOT_START_REQ/REQ?as=plc", "{\"value\": 1}");
            Assert.Equal(400, code);
            Assert.Contains("as는 client", error.RootElement.GetProperty("error").GetString());
            (code, _) = await SendAsync(remote, "PUT", "/api/devices/EQ01_PLC/tags/EQ01_LOT_START_REQ/QTY?as=client", "{\"value\": \"abc\"}");
            Assert.Equal(400, code);

            device.SetFaults(new CommFaults { Scope = FaultScope.Writes, Response = FaultResponse.ErrorEndCode, EndCode = 0xC05B, Count = 1 });
            (code, error) = await SendAsync(remote, "PUT", "/api/devices/EQ01_PLC/tags/EQ01_LOT_START_REQ/QTY?as=client", "{\"value\": 7}");
            Assert.Equal(502, code);
            Assert.Contains("C05B", error.RootElement.GetProperty("error").GetString());
            Assert.Equal("25", device.ReadItem("EQ01_LOT_START_REQ", "QTY"));

            device.Suspend();
            (code, error) = await SendAsync(remote, "PUT", "/api/devices/EQ01_PLC/tags/EQ01_LOT_START_REQ/QTY?as=client", "{\"value\": 7}");
            Assert.Equal(409, code);
            Assert.Contains("접속을 받지 않아", error.RootElement.GetProperty("error").GetString());
            device.Resume();
            (code, _) = await SendAsync(remote, "PUT", "/api/devices/EQ01_PLC/tags/EQ01_LOT_START_REQ/QTY?as=client", "{\"value\": 7}");
            Assert.Equal(200, code);
            Assert.Equal("7", device.ReadItem("EQ01_LOT_START_REQ", "QTY"));
        }

        [Fact]
        public async Task Workflows_run_pause_resume_faults_and_snapshot()
        {
            await using var host = await StartAsync();
            var remote = host.Remote!;
            var device = host.Devices[0].Device!;
            var actions = new List<RemoteActionEventArgs>();
            remote.Acted += (s, e) => { lock (actions) actions.Add(e); };

            var (code, workflows) = await SendAsync(remote, "GET", "/api/devices/EQ01_PLC/workflows");
            Assert.Equal(200, code);
            var reference = workflows.RootElement.GetProperty("workflows").EnumerateArray().Single(w => w.GetProperty("id").GetString() == "reference");
            Assert.Equal("참고: 워크플로우 기능 모음", reference.GetProperty("name").GetString());
            Assert.StartsWith("수동", reference.GetProperty("trigger").GetString());

            JsonDocument run;
            (code, run) = await SendAsync(remote, "POST", "/api/devices/EQ01_PLC/workflows/reference/run?wait=true");
            Assert.Equal(200, code);
            Assert.Equal("Succeeded", run.RootElement.GetProperty("status").GetString());
            Assert.True(run.RootElement.GetProperty("runId").GetInt32() > 0);

            (code, run) = await SendAsync(remote, "POST", "/api/devices/EQ01_PLC/workflows/" + Uri.EscapeDataString("참고: 워크플로우 기능 모음") + "/run");
            Assert.Equal(202, code);
            Assert.True(run.RootElement.GetProperty("accepted").GetBoolean());

            JsonDocument paused;
            (code, paused) = await SendAsync(remote, "POST", "/api/devices/EQ01_PLC/workflows/alive-toggle/pause");
            Assert.Equal(200, code);
            Assert.True(paused.RootElement.GetProperty("paused").GetBoolean());
            Assert.True(host.Devices[0].Engine!.Workflows.Single(w => w.Id == "alive-toggle").IsPaused);
            (code, paused) = await SendAsync(remote, "POST", "/api/devices/EQ01_PLC/workflows/alive-toggle/resume");
            Assert.False(paused.RootElement.GetProperty("paused").GetBoolean());

            JsonDocument faults;
            (code, faults) = await SendAsync(remote, "PUT", "/api/devices/EQ01_PLC/faults",
                "{\"scope\": \"writes\", \"tag\": \"EQ01_LOT_START_REPLY\", \"response\": \"errorEndCode\", \"endCode\": \"C05B\", \"count\": 2}");
            Assert.Equal(200, code);
            Assert.True(faults.RootElement.GetProperty("active").GetBoolean());
            Assert.Equal("writes", faults.RootElement.GetProperty("scope").GetString());
            Assert.Equal("errorEndCode", faults.RootElement.GetProperty("response").GetString());
            Assert.Equal("C05B", faults.RootElement.GetProperty("endCode").GetString());
            Assert.Equal(FaultResponse.ErrorEndCode, device.Faults.Response);
            Assert.Equal("EQ01_LOT_START_REPLY", device.Faults.Tag);

            // GET으로 받은 것을 그대로 다시 넣어도 된다.
            (code, faults) = await SendAsync(remote, "GET", "/api/devices/EQ01_PLC/faults");
            (code, _) = await SendAsync(remote, "PUT", "/api/devices/EQ01_PLC/faults", faults.RootElement.GetRawText());
            Assert.Equal(200, code);

            (code, faults) = await SendAsync(remote, "DELETE", "/api/devices/EQ01_PLC/faults");
            Assert.Equal(200, code);
            Assert.False(faults.RootElement.GetProperty("active").GetBoolean());
            Assert.False(device.Faults.IsActive);

            device.WriteItem("EQ01_LOT_START_REQ", "QTY", "41");
            JsonDocument snapshot;
            (code, snapshot) = await SendAsync(remote, "GET", "/api/devices/EQ01_PLC/snapshot");
            Assert.Equal(200, code);
            var saved = snapshot.RootElement.GetRawText();
            device.WriteItem("EQ01_LOT_START_REQ", "QTY", "0");
            JsonDocument applied;
            (code, applied) = await SendAsync(remote, "PUT", "/api/devices/EQ01_PLC/snapshot", saved);
            Assert.Equal(200, code);
            Assert.Contains(applied.RootElement.GetProperty("written").EnumerateArray(), b => b.GetString() == "LOT_START_REQ");
            Assert.Empty(applied.RootElement.GetProperty("problems").EnumerateArray());
            Assert.Equal("41", device.ReadItem("EQ01_LOT_START_REQ", "QTY"));

            lock (actions)
            {
                Assert.Contains(actions, a => a.Text == "워크플로우 실행: 참고: 워크플로우 기능 모음");
                Assert.Contains(actions, a => a.Text == "워크플로우 정지: 살아 있음 비트 토글");
                Assert.Contains(actions, a => a.FaultsChanged && a.Text.StartsWith("통신 이상을 켰다: 쓰기(EQ01_LOT_START_REPLY): 오류 C05B 응답 (앞 2번)"));
                Assert.Contains(actions, a => a.FaultsChanged && a.Text == "통신 이상을 모두 껐다.");
                Assert.Contains(actions, a => a.Text.StartsWith("메모리 스냅숏에서 블록 "));
            }
        }

        [Theory]
        [InlineData("GET", "/nope", null, 404, "/api로 시작한다")]
        [InlineData("GET", "/api/devices/NOPE/tags", null, 404, "장치 'NOPE'가 없다. 있는 장치: EQ01_PLC")]
        [InlineData("GET", "/api/devices/EQ01_PLC/tags/NOPE", null, 404, "태그(블록) 'NOPE'가 없다")]
        [InlineData("GET", "/api/devices/EQ01_PLC/tags/EQ01_STATUS/NOPE", null, 404, "NOPE")]
        [InlineData("POST", "/api/status", null, 405, "GET만 받는다")]
        [InlineData("PUT", "/api/devices/EQ01_PLC/tags/EQ01_STATUS/MODE", "{\"val\": 1}", 400, "본문에 value가 없다")]
        [InlineData("PUT", "/api/devices/EQ01_PLC/tags/EQ01_STATUS/MODE", "{bad", 400, "본문 JSON을 읽지 못했다")]
        [InlineData("PUT", "/api/devices/EQ01_PLC/tags/EQ01_STATUS/MODE", "{\"value\": \"abc\"}", 400, "abc")]
        [InlineData("PUT", "/api/devices/EQ01_PLC/faults", "{\"delayMs\": 999999}", 400, "응답 지연은 0~60000ms다.")]
        [InlineData("PUT", "/api/devices/EQ01_PLC/faults", "{\"scope\": \"some\"}", 400, "scope 'some'는 all, reads, writes 중 하나다.")]
        [InlineData("PUT", "/api/devices/EQ01_PLC/faults", "{\"delay\": 1}", 400, "모르는 키 'delay'")]
        [InlineData("PUT", "/api/devices/EQ01_PLC/faults", "{\"tag\": \"NOPE\"}", 404, "'NOPE'가 없다")]
        [InlineData("POST", "/api/devices/EQ01_PLC/workflows/nope/run", null, 404, "워크플로우 'nope'가 없다")]
        [InlineData("PUT", "/api/devices/EQ01_PLC/snapshot", "{\"blocks\": 3}", 400, null)]
        public async Task Bad_requests_get_a_status_and_a_reason(string method, string path, string? body, int expected, string? message)
        {
            await using var host = await StartAsync();
            var (code, json) = await SendAsync(host.Remote!, method, path, body);
            Assert.Equal(expected, code);
            var error = json.RootElement.GetProperty("error").GetString()!;
            if (message != null) Assert.Contains(message, error);
        }

        /// <summary>브라우저가 다른 사이트에서 보내는 요청(Origin, 다른 Host, JSON이 아닌 본문)은 받지 않는다.</summary>
        [Fact]
        public async Task Browser_style_requests_are_refused()
        {
            await using var host = await StartAsync();
            var remote = host.Remote!;
            var (code, json) = await SendAsync(remote, "PUT", "/api/devices/EQ01_PLC/tags/EQ01_STATUS/MODE", "{\"value\": 2}", "Origin: http://example.com\r\n");
            Assert.Equal(403, code);
            Assert.Contains("Origin", json.RootElement.GetProperty("error").GetString());

            (code, json) = await SendAsync(remote, "GET", "/api/status", null, null, "evil.example:" + remote.LocalEndPoint.Port);
            Assert.Equal(403, code);
            Assert.Contains("Host 'evil.example:", json.RootElement.GetProperty("error").GetString());

            (code, json) = await SendAsync(remote, "PUT", "/api/devices/EQ01_PLC/tags/EQ01_STATUS/MODE", "{\"value\": 2}", null, null, "text/plain");
            Assert.Equal(415, code);
            Assert.NotEqual("2", host.Devices[0].Device!.ReadItem("EQ01_STATUS", "MODE"));

            (code, _) = await SendAsync(remote, "GET", "/api/status", null, null, "localhost:" + remote.LocalEndPoint.Port);
            Assert.Equal(200, code);
        }

        [Fact]
        public async Task Remote_is_off_unless_set_and_a_busy_port_leaves_the_devices_running()
        {
            var settings = Settings();
            settings.Remote = null;
            await using (var host = await EmulatorHost.StartAsync(settings))
            {
                Assert.Null(host.Remote);
                Assert.Null(host.RemoteError);
            }

            var busy = new TcpListener(System.Net.IPAddress.Loopback, 0);
            busy.Start();
            try
            {
                settings = Settings();
                settings.Remote = new RemoteSettings { Port = ((System.Net.IPEndPoint)busy.LocalEndpoint).Port };
                await using var host = await EmulatorHost.StartAsync(settings);
                Assert.Null(host.Remote);
                Assert.StartsWith("원격 제어 포트 127.0.0.1:", host.RemoteError);
                Assert.NotNull(host.Devices[0].Device);
            }
            finally
            {
                busy.Stop();
            }

            settings = EmulatorSettings.Parse("devices:\n  - name: A\n    mapFile: a.xml\nremote:\n  port: 8791\n");
            Assert.Equal(8791, settings.Remote!.Port);
            Assert.True(settings.Remote.Enabled);
            Assert.Contains("remote.port 70000", Assert.Throws<InvalidDataException>(() => EmulatorSettings.Parse("devices: []\nremote:\n  port: 70000\n")).Message);
            Assert.Contains("remote:", settings.ToYaml());

            settings = EmulatorSettings.Parse("devices:\n  - name: A\n    listenAddress: 127.0.0.1\n    port: 8790\n    mapFile: a.xml\nremote:\n  port: 8790\n");
            Assert.Contains(SettingsChecker.Check(settings), f => f.Level == CheckLevel.Warning && f.Message == "원격 제어(remote.port 8790)와 포트가 같다. 원격 제어를 켜지 못한다.");
        }

        [Fact]
        public async Task Health_is_503_only_when_an_enabled_device_did_not_start()
        {
            await using (var host = await StartAsync())
            {
                var (code, health) = await SendAsync(host.Remote!, "GET", "/api/health");
                Assert.Equal(200, code);
                var root = health.RootElement;
                Assert.Equal("ok", root.GetProperty("status").GetString());
                Assert.Equal((1, 1, 0), (root.GetProperty("devices").GetInt32(), root.GetProperty("running").GetInt32(), root.GetProperty("suspended").GetInt32()));
                Assert.Equal(System.Diagnostics.Process.GetCurrentProcess().Id, root.GetProperty("processId").GetInt32());
                Assert.True(root.GetProperty("uptimeSeconds").GetDouble() >= 0);
                Assert.Empty(root.GetProperty("failed").EnumerateArray());

                // 사용자가 받지 않기로 멈춘 장치는 세기만 한다.
                host.Devices[0].Device!.Suspend();
                (code, health) = await SendAsync(host.Remote!, "GET", "/api/health");
                Assert.Equal(200, code);
                Assert.Equal(1, health.RootElement.GetProperty("suspended").GetInt32());
                Assert.Equal(405, (await SendAsync(host.Remote!, "POST", "/api/health", "{}")).Status);
            }

            var busy = new TcpListener(System.Net.IPAddress.Loopback, 0);
            busy.Start();
            try
            {
                var settings = Settings();
                var broken = settings.Devices[0].Clone();
                broken.Name = "EQ02_PLC";
                broken.ListenAddress = "127.0.0.1";
                broken.Port = ((System.Net.IPEndPoint)busy.LocalEndpoint).Port;
                var off = settings.Devices[0].Clone();
                off.Name = "EQ03_PLC";
                off.Enabled = false;
                settings.Devices.Add(broken);
                settings.Devices.Add(off);
                await using var host = await EmulatorHost.StartAsync(settings);
                var (code, health) = await SendAsync(host.Remote!, "GET", "/api/health");
                Assert.Equal(503, code);
                var root = health.RootElement;
                Assert.Equal("degraded", root.GetProperty("status").GetString());
                Assert.Equal((2, 1), (root.GetProperty("devices").GetInt32(), root.GetProperty("running").GetInt32()));
                var failed = Assert.Single(root.GetProperty("failed").EnumerateArray());
                Assert.Equal("EQ02_PLC", failed.GetProperty("name").GetString());
                Assert.False(string.IsNullOrEmpty(failed.GetProperty("error").GetString()));
            }
            finally
            {
                busy.Stop();
            }
        }

        /// <summary>토큰을 정하면 상태 확인까지 모든 요청에 토큰이 있어야 한다. 바꾼 것과 거절은 기록 파일에 남고 토큰은 남지 않는다.</summary>
        [Fact]
        public async Task Token_is_required_on_every_request_and_changes_are_audited()
        {
            const string token = "0123456789abcdef-Token";
            const string qty = "/api/devices/EQ01_PLC/tags/EQ01_LOT_START_REQ/QTY";
            var settings = Settings();
            settings.Remote!.Token = token;
            var folder = Path.Combine(Path.GetTempPath(), "nexa-remote-" + Guid.NewGuid().ToString("N"));
            try
            {
                string path;
                await using (var host = await EmulatorHost.StartAsync(settings))
                using (var logs = new EmulatorLogFiles(folder))
                {
                    var remote = host.Remote!;
                    logs.Watch(remote);
                    path = logs.PathFor(EmulatorLogFiles.RemotePrefix, DateTime.Now.Date);
                    Assert.True(remote.RequiresToken);
                    Assert.EndsWith("토큰 필요)", remote.Description);

                    Assert.Equal(401, (await SendAsync(remote, "GET", "/api/health")).Status);
                    Assert.Equal(401, (await SendAsync(remote, "PUT", qty, "{\"value\": 9}")).Status);
                    foreach (var wrong in new[] { token + "x", token.Substring(1), token.ToUpperInvariant(), "x" })
                        Assert.Equal(401, (await SendAsync(remote, "PUT", qty, "{\"value\": 9}", "Authorization: Bearer " + wrong + "\r\n")).Status);
                    Assert.Equal("0", host.Devices[0].Device!.ReadItem("EQ01_LOT_START_REQ", "QTY"));

                    Assert.Equal(200, (await SendAsync(remote, "GET", "/api/health", null, "Authorization: Bearer " + token + "\r\n")).Status);
                    Assert.Equal(200, (await SendAsync(remote, "PUT", qty, "{\"value\": 7}", "X-Api-Token: " + token + "\r\n")).Status);
                    Assert.Equal(404, (await SendAsync(remote, "PUT", "/api/devices/EQ01_PLC/tags/NO_SUCH/X", "{\"value\": 7}", "X-Api-Token: " + token + "\r\n")).Status);
                    Assert.Equal("7", host.Devices[0].Device!.ReadItem("EQ01_LOT_START_REQ", "QTY"));
                }

                var lines = File.ReadAllLines(path);
                Assert.Equal("시각\t보낸 곳\t요청\t경로\t상태\t내용", lines[0]);
                Assert.Equal(6, lines.Count(l => l.Contains("\t401\t토큰이 ")));
                Assert.Contains(lines, l => l.Contains("\t127.0.0.1:") && l.Contains("\tPUT\t" + qty + "\t200\tEQ01_PLC: 태그 EQ01_LOT_START_REQ.QTY에 썼다: 7"));
                Assert.Contains(lines, l => l.Contains("\tPUT\t") && l.Contains("\t404\t"));
                Assert.Equal(9, lines.Length); // 머리 줄, 401 여섯, 200·404 하나씩. 잘 된 GET은 남기지 않는다.
                Assert.DoesNotContain(lines, l => l.Contains(token));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Theory]
        [InlineData("짧다")]
        [InlineData("''")]
        [InlineData("0123456789abcde")]
        [InlineData("'0123456789 abcdef'")]
        public void Weak_or_unsendable_tokens_are_rejected_without_showing_them(string token)
        {
            var message = Assert.Throws<InvalidDataException>(() => EmulatorSettings.Parse("devices: []\nremote:\n  port: 8790\n  token: " + token + "\n")).Message;
            Assert.Contains("remote.token은 빈칸 없는", message);
            if (token.Length > 4) Assert.DoesNotContain(token.Trim('\''), message);
        }

        [Fact]
        public async Task Extra_connections_are_closed_and_free_slots_are_used_again()
        {
            await using var host = await StartAsync();
            var remote = host.Remote!;
            remote.MaxConnections = 2;
            var idle = new List<TcpClient>();
            try
            {
                for (var i = 0; i < 2; i++)
                {
                    var client = new TcpClient();
                    await client.ConnectAsync("127.0.0.1", remote.LocalEndPoint.Port);
                    idle.Add(client);
                }

                await UntilAsync(() => remote.ConnectionCount == 2);
                using (var extra = new TcpClient())
                {
                    await extra.ConnectAsync("127.0.0.1", remote.LocalEndPoint.Port);
                    var read = extra.GetStream().ReadAsync(new byte[1], 0, 1);
                    Assert.Same(read, await Task.WhenAny(read, Task.Delay(5000)));
                    Assert.Equal(0, await read);
                }

                Assert.Equal(2, remote.ConnectionCount);
            }
            finally
            {
                foreach (var client in idle) client.Close();
            }

            await UntilAsync(() => remote.ConnectionCount == 0);
            Assert.Equal(200, (await SendAsync(remote, "GET", "/api/health")).Status);
        }

        /// <summary>응답을 읽지 않는 상대가 연결을 붙들고 있지 못한다.</summary>
        [Fact]
        public async Task A_client_that_does_not_read_the_response_is_dropped()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-remote-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                // 소켓 버퍼에 다 들어가지 않는 응답이 나오게 항목이 많은 MAP을 만든다.
                var map = new StringBuilder("<PLCDriver><ItemGroupCollection><ItemGroup Name=\"G\">");
                for (var i = 0; i < 900; i++) map.Append("<Item Name=\"ITEM_" + i + "\" Offset=\"" + i + "\" Points=\"1\" Representation=\"I\" />");
                map.Append("</ItemGroup></ItemGroupCollection><BlockMap>");
                for (var b = 0; b < 40; b++)
                    map.Append("<Block Name=\"B" + b + "\" DeviceCode=\"D\" HeadDevice=\"" + b * 1000 + "\" Points=\"900\"><ItemGroup Name=\"G\" /></Block>");
                map.Append("</BlockMap></PLCDriver>");
                File.WriteAllText(Path.Combine(folder, "map.xml"), map.ToString());
                var yaml = Path.Combine(folder, "emulator.yaml");
                File.WriteAllText(yaml, "devices:\n  - name: A\n    listenAddress: 127.0.0.1\n    port: 0\n    mapFile: map.xml\nlogs:\n  enabled: false\nremote:\n  port: 0\n");
                await using var host = await EmulatorHost.StartAsync(EmulatorSettings.Load(yaml));
                var remote = host.Remote!;
                remote.WriteTimeout = TimeSpan.FromMilliseconds(500);

                using var client = new TcpClient { ReceiveBufferSize = 4096 };
                await client.ConnectAsync("127.0.0.1", remote.LocalEndPoint.Port);
                var request = Encoding.ASCII.GetBytes("GET /api/devices/A/tags HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n");
                await client.GetStream().WriteAsync(request, 0, request.Length);
                await UntilAsync(() => remote.ConnectionCount == 1);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                await UntilAsync(() => remote.ConnectionCount == 0);
                Assert.True(watch.Elapsed > TimeSpan.FromMilliseconds(300), "응답이 버퍼에 다 들어가 바로 끝났다: " + watch.Elapsed);

                // 다 읽는 상대는 그대로 받는다.
                Assert.Equal(200, (await SendAsync(remote, "GET", "/api/devices/A/tags")).Status);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static async Task UntilAsync(Func<bool> done)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!done())
            {
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), "기다렸지만 안 됨");
                await Task.Delay(10);
            }
        }

        [Fact]
        public void Console_remote_option_parses()
        {
            Assert.Equal(8790, HeadlessOptions.Parse(new[] { "a.yaml", "--remote", "8790" }).RemotePort);
            Assert.Contains("0~65535", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "--remote", "x" })).Message);
            Assert.Contains("--remote P", HeadlessOptions.Usage);
        }

        private static EmulatorSettings Settings()
        {
            var settings = EmulatorSettings.Load(TestSupport.Sample("emulator-ioconfig.yaml"));
            settings.Devices[0].Port = 0;
            settings.Logs = new LogSettings { Enabled = false };
            settings.Remote = new RemoteSettings { Port = 0 };
            return settings;
        }

        private static async Task<EmulatorHost> StartAsync()
        {
            var host = await EmulatorHost.StartAsync(Settings());
            Assert.Null(host.RemoteError);
            Assert.NotNull(host.Remote);
            return host;
        }

        private static async Task<(int Status, JsonDocument Json)> SendAsync(RemoteControlServer remote, string method, string path, string? body = null,
            string? extraHeaders = null, string? hostHeader = null, string contentType = "application/json")
        {
            using var client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", remote.LocalEndPoint.Port);
            var stream = client.GetStream();
            var bytes = body is null ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(body);
            var head = method + " " + path + " HTTP/1.1\r\n" +
                       "Host: " + (hostHeader ?? "127.0.0.1:" + remote.LocalEndPoint.Port.ToString(CultureInfo.InvariantCulture)) + "\r\n" +
                       (bytes.Length > 0 ? "Content-Type: " + contentType + "\r\nContent-Length: " + bytes.Length.ToString(CultureInfo.InvariantCulture) + "\r\n" : string.Empty) +
                       (extraHeaders ?? string.Empty) + "\r\n";
            var headBytes = Encoding.ASCII.GetBytes(head);
            await stream.WriteAsync(headBytes, 0, headBytes.Length);
            await stream.WriteAsync(bytes, 0, bytes.Length);

            var response = new MemoryStream();
            await stream.CopyToAsync(response); // 서버는 응답 뒤 닫는다(Connection: close).
            var text = Encoding.UTF8.GetString(response.ToArray());
            var split = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            Assert.True(split > 0, "응답 머리가 없다: " + text);
            var statusLine = text.Substring(0, text.IndexOf("\r\n", StringComparison.Ordinal));
            Assert.StartsWith("HTTP/1.1 ", statusLine);
            Assert.Contains("Content-Type: application/json; charset=utf-8", text.Substring(0, split));
            var status = int.Parse(statusLine.Substring(9, 3), CultureInfo.InvariantCulture);
            return (status, JsonDocument.Parse(text.Substring(split + 4)));
        }
    }
}
