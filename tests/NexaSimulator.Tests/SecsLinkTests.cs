using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NexaSimulator.Configuration;
using NexaSimulator.Runtime;
using NexaSimulator.Secs;
using NexaSimulator.Scenarios;
using NexaSimulator.Testing;
using NexaGEM.Abstractions;
using NexaGEM.Abstractions.Exceptions;
using Xunit;

namespace NexaSimulator.Tests
{
    /// <summary>설정 파일로 창 없이 띄우는 SECS 연결(콘솔, 원격 제어, 기대 시험).</summary>
    public class SecsLinkTests
    {
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

        [Fact]
        public async Task The_console_runs_a_secs_link_from_the_settings()
        {
            var folder = NewFolder();
            try
            {
                var port = FreePort();
                File.Copy(TestSupport.Sample("secs", "example.smd"), Path.Combine(folder, "example.smd"));
                var yaml = Path.Combine(folder, "simulator.yaml");
                File.WriteAllText(yaml,
                    "secs:\n  - name: EQ01\n    role: equipment\n    mode: passive\n    address: 127.0.0.1\n    port: " + port + "\n    deviceId: 3\n    smdFile: example.smd\n" +
                    "logs:\n  folder: logs\n");
                var output = new SafeWriter();
                using var stop = new CancellationTokenSource();
                var run = HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = yaml }, output, stop.Token);
                await TestSupport.EventuallyAsync(() => output.ToString().Contains("[EQ01] 장비 · 받는 곳 127.0.0.1:" + port + " · 정의 16개"),
                    "SECS 연결을 띄워야 한다:\n" + output);
                Assert.Contains("Ctrl+C로 끝낸다.", output.ToString());

                var host = new SecsSession(new SecsSessionSettings { Role = EquipmentRole.Host, Mode = ConnectionMode.Active, Port = port, DeviceId = 3, T3 = 2, T5 = 1 });
                try
                {
                    var up = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    host.StateChanged += (connected, _) =>
                    {
                        if (connected) up.TrySetResult(true);
                    };
                    host.Start();
                    await Within(up.Task);

                    // 정의와 맞는 요청: SMD의 응답 정의로 답한다.
                    var reply = await Within(host.SendAsync(2, 41, true, Item.L(Item.A("STOP"), Item.L())));
                    Assert.Equal(42, reply!.Function);

                    // 리스트의 항목 수가 정의와 다른 요청: 답은 하고, 형식이 다르다고 알린다.
                    await Within(host.SendAsync(2, 41, true, Item.L(Item.A("STOP"))));
                    await TestSupport.EventuallyAsync(() => output.ToString().Contains("[EQ01] 경고: 받음 S2F41"), "형식이 다른 것을 알려야 한다:\n" + output);
                    Assert.Contains("형식이 SMD 정의와 다르다: ", output.ToString());

                    // 정의에 없는 요청에는 답하지 않는다.
                    await Assert.ThrowsAsync<SecsTimeoutException>(() => host.SendAsync(7, 19, true, null));
                }
                finally
                {
                    await Within(host.DisposeAsync().AsTask());
                }

                stop.Cancel();
                Assert.Equal(HeadlessExitCode.Ok, await Within(run));

                // 연결마다 따로 적는다: secs-이름-날짜.log. 맞게 읽힌다.
                var log = Directory.GetFiles(Path.Combine(folder, "logs"), "secs-EQ01-*.log").Single();
                var entries = SecsLog.Read(SecsLog.ReadText(log), LogFormat.Auto);
                Assert.Contains(entries, e => e.Stream == 2 && e.Function == 41 && e.Direction == LogDirection.Received);
                Assert.Contains(entries, e => e.Stream == 2 && e.Function == 42 && e.Direction == LogDirection.Sent);
                // 맞는 줄은 늘 적지 않고 -v일 때만 적는다.
                Assert.DoesNotContain("[EQ01] 보냄 S2F42", output.ToString());
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task A_link_without_an_smd_answers_only_the_basic_requests_and_verbose_shows_every_message()
        {
            var folder = NewFolder();
            try
            {
                var port = FreePort();
                var yaml = Path.Combine(folder, "simulator.yaml");
                File.WriteAllText(yaml, "secs:\n  - name: EQ01\n    port: " + port + "\nlogs:\n  enabled: false\n");
                var output = new SafeWriter();
                using var stop = new CancellationTokenSource();
                var run = HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = yaml, Verbose = true }, output, stop.Token);
                await TestSupport.EventuallyAsync(() => output.ToString().Contains("[EQ01] 장비 · 받는 곳 127.0.0.1:" + port + " · 정의 0개"), "띄워야 한다:\n" + output);

                var host = new SecsSession(new SecsSessionSettings { Role = EquipmentRole.Host, Mode = ConnectionMode.Active, Port = port, T3 = 2, T5 = 1 });
                try
                {
                    var up = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    host.StateChanged += (connected, _) =>
                    {
                        if (connected) up.TrySetResult(true);
                    };
                    host.Start();
                    await Within(up.Task);
                    Assert.NotNull(await Within(host.SendAsync(1, 1, true, null)));
                    await TestSupport.EventuallyAsync(() => output.ToString().Contains("[EQ01] 보냄 S1F2"), "-v면 오간 메시지를 적어야 한다:\n" + output);
                    Assert.Contains("[EQ01] 받음 S1F1", output.ToString());
                }
                finally
                {
                    await Within(host.DisposeAsync().AsTask());
                }

                stop.Cancel();
                Assert.Equal(HeadlessExitCode.Ok, await Within(run));
                Assert.False(Directory.Exists(Path.Combine(folder, "logs")));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task A_link_whose_smd_cannot_be_read_is_not_started()
        {
            var folder = NewFolder();
            try
            {
                var yaml = Path.Combine(folder, "simulator.yaml");
                File.WriteAllText(yaml, "secs:\n  - name: EQ01\n    port: " + FreePort() + "\n    smdFile: none.smd\n  - name: OFF\n    enabled: false\n");
                var output = new SafeWriter();
                var code = await Within(HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = yaml }, output, CancellationToken.None));
                Assert.Equal(HeadlessExitCode.Link, code);
                Assert.Contains("[EQ01] 오류: 띄우지 못했다: SMD를 읽지 못했다(", output.ToString());
                Assert.Contains("[OFF] 띄우지 않았다: 설정에서 꺼져 있다", output.ToString());
                Assert.Contains("오류: 띄운 연결이 없어 끝낸다.", output.ToString());
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task The_check_reads_the_smd_and_finds_shared_ports()
        {
            var folder = NewFolder();
            try
            {
                File.Copy(TestSupport.Sample("secs", "example.smd"), Path.Combine(folder, "example.smd"));
                File.WriteAllText(Path.Combine(folder, "broken.smd"), "<SECSMessage><S1F1>");
                var yaml = Path.Combine(folder, "simulator.yaml");

                async Task<(int Code, string Text)> Check(string secs, string more = "", bool strict = false)
                {
                    File.WriteAllText(yaml, "secs:\n" + secs + more);
                    var output = new StringWriter();
                    var code = await HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = yaml, CheckOnly = true, Strict = strict }, output, CancellationToken.None);
                    return (code, output.ToString());
                }

                // 레포의 예제 설정은 그대로 통과한다.
                var sample = new StringWriter();
                Assert.True(await HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = TestSupport.Sample("secs", "simulator.yaml"), CheckOnly = true }, sample, CancellationToken.None)
                            == HeadlessExitCode.Ok, sample.ToString());
                Assert.Contains("문제 없음.", sample.ToString());

                var ok = await Check("  - name: EQ01\n    port: 5000\n    smdFile: example.smd\n");
                Assert.True(ok.Code == HeadlessExitCode.Ok, ok.Text);
                Assert.Contains("문제 없음.", ok.Text);

                var none = await Check("  - name: EQ01\n    port: 5000\n");
                Assert.Equal(HeadlessExitCode.Ok, none.Code);
                Assert.Contains("[EQ01] 경고: smdFile이 없다. 정의 없이 띄우면 S1F1과 S1F13에만 답한다.", none.Text);

                var missing = await Check("  - name: EQ01\n    port: 5000\n    smdFile: none.smd\n");
                Assert.Equal(HeadlessExitCode.Settings, missing.Code);
                Assert.Contains("[EQ01] 오류: SMD 파일이 없다: ", missing.Text);

                var broken = await Check("  - name: EQ01\n    port: 5000\n    smdFile: broken.smd\n");
                Assert.Equal(HeadlessExitCode.Settings, broken.Code);
                Assert.Contains("[EQ01] 오류: SMD를 읽지 못했다(", broken.Text);

                // 포트를 여는 연결끼리. 접속하는 쪽(active)은 겹쳐도 된다.
                var shared = await Check("  - name: EQ01\n    port: 5000\n    smdFile: example.smd\n  - name: EQ02\n    address: 0.0.0.0\n    port: 5000\n    smdFile: example.smd\n" +
                                         "  - name: HOST\n    role: host\n    mode: active\n    port: 5000\n    smdFile: example.smd\n");
                Assert.Equal(HeadlessExitCode.Settings, shared.Code);
                Assert.Contains("[EQ01] 오류: 포트 5000을 EQ01와 EQ02가 같이 쓴다. 두 번째 연결은 받지 못한다.", shared.Text);
                Assert.DoesNotContain("HOST가", shared.Text);

                // 원격 제어와 포트가 같으면 경고다. --strict면 경고도 오류로 친다.
                const string Remote = "remote:\n  port: 5000\n";
                var remote = await Check("  - name: EQ01\n    port: 5000\n    smdFile: example.smd\n", Remote);
                Assert.Equal(HeadlessExitCode.Ok, remote.Code);
                Assert.Contains("[EQ01] 경고: 원격 제어(remote.port 5000)와 포트가 같다. 원격 제어를 켜지 못한다.", remote.Text);
                Assert.Contains("오류 0개, 경고 1개.", remote.Text);
                Assert.Equal(HeadlessExitCode.Settings, (await Check("  - name: EQ01\n    port: 5000\n    smdFile: example.smd\n", Remote, strict: true)).Code);

                // 꺼 둔 연결은 보지 않고, 연결이 하나도 없으면 오류다.
                var off = await Check("  - name: EQ01\n    port: 5000\n    smdFile: none.smd\n    enabled: false\n");
                Assert.True(off.Code == HeadlessExitCode.Ok, off.Text);
                Assert.Contains("[EQ01] 참고: 꺼져 있다(enabled: false). 띄우지 않는다.", off.Text);
                File.WriteAllText(yaml, "logs:\n  enabled: false\n");
                var empty = new StringWriter();
                Assert.Equal(HeadlessExitCode.Settings, await HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = yaml, CheckOnly = true }, empty, CancellationToken.None));
                Assert.Contains("오류: SECS 연결(secs:)이 하나도 없다.", empty.ToString());
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task The_remote_control_shows_a_link_and_sends_through_it()
        {
            var port = FreePort();
            var settings = SimulatorSettings.Parse("secs:\n  - name: EQ01\n    port: " + port + "\n    deviceId: 3\n    t3: 1\n    smdFile: example.smd\n");
            settings.BaseDirectory = TestSupport.Sample("secs");
            settings.Logs = new LogSettings { Enabled = false };
            settings.Remote = new RemoteSettings { Port = 0 };
            await using var simulator = SimulatorHost.Start(settings, link => { });
            Assert.Null(simulator.RemoteError);
            var remote = simulator.Remote!;
            var acts = new List<string>();
            remote.Acted += (s, e) =>
            {
                lock (acts) acts.Add(e.Device + ": " + e.Text);
            };

            // 붙기 전: 보낼 수 없다.
            var (code, json) = await SendAsync(remote, "POST", "/api/secs/EQ01/send", "{\"message\": \"S6F11_LotStarted\"}");
            Assert.Equal(409, code);
            Assert.Contains("연결되어 있지 않다", json.RootElement.GetProperty("error").GetString());

            // 상대(호스트): S6F11에는 예제 SMD의 S6F12로 답한다.
            var smd = SmdFile.Load(TestSupport.Sample("secs", "example.smd"));
            var host = new SecsSession(new SecsSessionSettings { Role = EquipmentRole.Host, Mode = ConnectionMode.Active, Port = port, DeviceId = 3, T3 = 2, T5 = 1 })
            {
                ReplyPicker = request => Task.FromResult(ReplyFinder.Find(smd, request, EquipmentRole.Host)),
            };
            try
            {
                host.Start();
                await TestSupport.EventuallyAsync(() => simulator.Secs[0].Link!.IsConnected, "붙어야 한다", 20000);

                (code, json) = await SendAsync(remote, "GET", "/api/secs");
                Assert.Equal(200, code);
                var listed = json.RootElement.GetProperty("secs")[0];
                Assert.Equal("EQ01", listed.GetProperty("name").GetString());
                Assert.Equal("equipment", listed.GetProperty("role").GetString());
                Assert.Equal("passive", listed.GetProperty("mode").GetString());
                Assert.Equal("127.0.0.1:" + port, listed.GetProperty("endpoint").GetString());
                Assert.True(listed.GetProperty("connected").GetBoolean());
                Assert.Equal(16, listed.GetProperty("definitions").GetInt32());
                (code, json) = await SendAsync(remote, "GET", "/api/status");
                Assert.Equal("EQ01", json.RootElement.GetProperty("secs")[0].GetProperty("name").GetString());
                (code, json) = await SendAsync(remote, "GET", "/api");
                Assert.Contains(json.RootElement.GetProperty("endpoints").EnumerateArray(), e => e.GetString()!.StartsWith("POST   /api/secs/{연결}/send"));

                (code, json) = await SendAsync(remote, "GET", "/api/secs/eq01/definitions");
                Assert.Equal(200, code);
                var lot = json.RootElement.GetProperty("definitions").EnumerateArray().Single(d => d.GetProperty("name").GetString() == "S6F11_LotStarted");
                Assert.Equal("S6F11", lot.GetProperty("sxfy").GetString());
                Assert.True(lot.GetProperty("wait").GetBoolean());

                // SMD의 이름으로 보낸다. 요청이면 답을 돌려준다.
                (code, json) = await SendAsync(remote, "POST", "/api/secs/EQ01/send", "{\"message\": \"S6F11_LotStarted\"}");
                Assert.True(code == 200, json.RootElement.GetRawText());
                Assert.Equal("S6F11 W", json.RootElement.GetProperty("sent").GetString());
                Assert.Equal("S6F11_LotStarted", json.RootElement.GetProperty("name").GetString());
                Assert.Equal("S6F12", json.RootElement.GetProperty("reply").GetProperty("sxfy").GetString());
                Assert.StartsWith("<B", json.RootElement.GetProperty("reply").GetProperty("body").GetString());
                lock (acts) Assert.Contains("EQ01: 보냄 S6F11 W S6F11_LotStarted", acts);

                // 정의 없이: Stream·Function과 본문 글. 답을 기다리지 않게도 보낸다.
                (code, json) = await SendAsync(remote, "POST", "/api/secs/EQ01/send", "{\"stream\": 1, \"function\": 1}");
                Assert.True(code == 200, json.RootElement.GetRawText());
                Assert.Equal("S1F2", json.RootElement.GetProperty("reply").GetProperty("sxfy").GetString());
                (code, json) = await SendAsync(remote, "POST", "/api/secs/EQ01/send", "{\"stream\": 6, \"function\": 11, \"wait\": false, \"body\": \"<L [1] <A 'X'>>\"}");
                Assert.True(code == 200, json.RootElement.GetRawText());
                Assert.Equal("S6F11", json.RootElement.GetProperty("sent").GetString());
                Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("reply").ValueKind);

                // 답이 없으면 T3 뒤에 504.
                (code, json) = await SendAsync(remote, "POST", "/api/secs/EQ01/send", "{\"stream\": 7, \"function\": 19, \"body\": \"<B 0x01>\"}");
                Assert.Equal(504, code);
                Assert.Contains("S7F19 W의 답을 받지 못했다. T3 시간이 지났다.", json.RootElement.GetProperty("error").GetString());

                // 틀린 요청.
                (code, json) = await SendAsync(remote, "POST", "/api/secs/EQ01/send", "{\"message\": \"NOPE\"}");
                Assert.Equal(404, code);
                Assert.Contains("GET /api/secs/EQ01/definitions", json.RootElement.GetProperty("error").GetString());
                (code, json) = await SendAsync(remote, "POST", "/api/secs/EQ01/send", "{\"stream\": 1, \"function\": 1, \"body\": \"<L [1\"}");
                Assert.Equal(400, code);
                Assert.Contains("body를 읽지 못했다", json.RootElement.GetProperty("error").GetString());
                (code, json) = await SendAsync(remote, "POST", "/api/secs/EQ01/send", "{\"stream\": 200, \"function\": 1}");
                Assert.Equal(400, code);
                (code, json) = await SendAsync(remote, "POST", "/api/secs/EQ01/send", "{\"message\": \"S6F12_EventReportAck\"}");
                Assert.Equal(409, code);
                Assert.Contains("답할 요청", json.RootElement.GetProperty("error").GetString());
                (code, json) = await SendAsync(remote, "GET", "/api/secs/EQ02");
                Assert.Equal(404, code);
                Assert.Contains("있는 연결: EQ01", json.RootElement.GetProperty("error").GetString());
                (code, json) = await SendAsync(remote, "GET", "/api/secs/EQ01/send");
                Assert.Equal(405, code);

                // 오간 메시지: 번호, 방향, 이름, 본문 글, 정의와 다른 점.
                (code, json) = await SendAsync(remote, "GET", "/api/secs/EQ01/messages?max=500");
                Assert.Equal(200, code);
                var messages = json.RootElement.GetProperty("messages").EnumerateArray().ToList();
                var first = messages.First(m => m.GetProperty("sxfy").GetString() == "S6F11 W");
                Assert.Equal("sent", first.GetProperty("direction").GetString());
                Assert.Equal("S6F11_LotStarted", first.GetProperty("name").GetString());
                Assert.Contains("LOT", first.GetProperty("body").GetString());
                var ack = messages.First(m => m.GetProperty("sxfy").GetString() == "S6F12");
                Assert.Equal("received", ack.GetProperty("direction").GetString());
                Assert.Equal(first.GetProperty("systemBytes").GetString(), ack.GetProperty("systemBytes").GetString());
                var wrong = messages.Single(m => m.GetProperty("sxfy").GetString() == "S6F11");
                Assert.NotEmpty(wrong.GetProperty("differences").EnumerateArray());
                var last = json.RootElement.GetProperty("next").GetInt64();
                Assert.Equal(messages.Last().GetProperty("number").GetInt64(), last);

                // since 뒤의 것만.
                (code, json) = await SendAsync(remote, "GET", "/api/secs/EQ01/messages?since=" + first.GetProperty("number").GetInt64() + "&max=1");
                Assert.Equal(ack.GetProperty("number").GetInt64(), json.RootElement.GetProperty("messages").EnumerateArray().Single().GetProperty("number").GetInt64());
                (code, json) = await SendAsync(remote, "GET", "/api/secs/EQ01/messages?since=" + last);
                Assert.Empty(json.RootElement.GetProperty("messages").EnumerateArray());
                Assert.Equal(last, json.RootElement.GetProperty("next").GetInt64());
                (code, json) = await SendAsync(remote, "GET", "/api/secs/EQ01/messages?max=0");
                Assert.Equal(400, code);

                (code, json) = await SendAsync(remote, "GET", "/api/secs/EQ01");
                Assert.True(json.RootElement.GetProperty("different").GetInt64() >= 1);
                Assert.Equal(last, json.RootElement.GetProperty("lastMessage").GetInt64());
            }
            finally
            {
                await Within(host.DisposeAsync().AsTask());
            }
        }

        [Fact]
        public async Task An_expectation_file_drives_a_link_step_by_step()
        {
            var folder = NewFolder();
            try
            {
                var port = FreePort();
                File.Copy(TestSupport.Sample("secs", "example.smd"), Path.Combine(folder, "example.smd"));
                var yaml = Path.Combine(folder, "simulator.yaml");
                File.WriteAllText(yaml, "secs:\n  - name: EQ01\n    port: " + port + "\n    deviceId: 3\n    t3: 2\n    smdFile: example.smd\nlogs:\n  enabled: false\n");
                var smd = SmdFile.Load(TestSupport.Sample("secs", "example.smd"));

                // 상대(호스트)를 붙여 요청 둘을 보내 두고, 기대 시험이 끝날 때까지 S6F11에 답한다.
                async Task<(int Code, string Text)> Run(string expect, Func<SecsSession, Task>? act = null, params string[] more)
                {
                    var file = Path.Combine(folder, "t.expect.yaml");
                    File.WriteAllText(file, expect);
                    var output = new SafeWriter();
                    var run = HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { yaml, "--expect", file }.Concat(more).ToArray()), output, CancellationToken.None);
                    var host = new SecsSession(new SecsSessionSettings { Role = EquipmentRole.Host, Mode = ConnectionMode.Active, Port = port, DeviceId = 3, T3 = 2, T5 = 1 })
                    {
                        ReplyPicker = request => Task.FromResult(ReplyFinder.Find(smd, request, EquipmentRole.Host)),
                    };
                    try
                    {
                        if (act != null)
                        {
                            var up = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                            host.StateChanged += (connected, _) =>
                            {
                                if (connected) up.TrySetResult(true);
                            };
                            host.Start();
                            await Within(up.Task);
                            await Within(act(host));
                        }

                        return (await Within(run), output.ToString());
                    }
                    finally
                    {
                        await Within(host.DisposeAsync().AsTask());
                    }
                }

                Task SendBoth(SecsSession host) => Task.WhenAll(
                    host.SendAsync(2, 41, true, Item.L(Item.A("STOP"), Item.L())),
                    host.SendAsync(1, 1, true, null));

                var passed = await Run(
                    "name: SECS 주고받기\ntimeout: 20s\nsecs:\n" +
                    "  - wait: connected\n    within: 15s\n" +
                    "  - receive: S2F41_Stop\n    within: 10s\n" +
                    "  - send: S6F11_LotStarted\n    reply: S6F12_EventReportAck\n    values: true\n" +
                    "  - delay: 100ms\n" +
                    "  - link: eq01\n    receive: S1F1\n    within: 10s\n", SendBoth);
                Assert.True(passed.Code == HeadlessExitCode.Ok, passed.Text);
                Assert.Contains("기대 시험 SECS 주고받기: SECS 단계 5개", passed.Text);
                Assert.Contains("[EQ01] 받음: S2F41 W S2F41_Stop", passed.Text);
                Assert.Contains("[EQ01] 보냄: S6F11 W S6F11_LotStarted → 답 S6F12", passed.Text);
                Assert.Contains("[EQ01] 통과: SECS 단계 (5/5)", passed.Text);
                Assert.Contains("기대 1개 중 1개 통과", passed.Text);

                // 답이 적은 것과 다르면 그 단계에서 멈춘다.
                var wrongReply = await Run("timeout: 20s\nsecs:\n  - wait: connected\n  - send: S6F11_LotStarted\n    reply: S5F2\n  - receive: S1F1\n", SendBoth);
                Assert.Equal(HeadlessExitCode.ExpectationFailed, wrongReply.Code);
                Assert.Contains("단계 실패: 2번째 단계(send S6F11_LotStarted): 답 S6F12이 reply(S5F2)와 다르다.", wrongReply.Text);
                Assert.Contains("실패: SECS 단계 (1/3)", wrongReply.Text);

                // 받았지만 정의와 형식이 다르면 다른 점을 적는다.
                var wrongShape = await Run("timeout: 20s\nsecs:\n  - wait: connected\n  - receive: S2F41_Stop\n    within: 1s\n",
                    host => host.SendAsync(2, 41, true, Item.L(Item.A("STOP"))));
                Assert.Equal(HeadlessExitCode.ExpectationFailed, wrongShape.Code);
                Assert.Contains("2번째 단계(receive S2F41_Stop): 1s 안에 받지 못했다. 받은 것은 정의와 다르다: ", wrongShape.Text);

                // 붙지 않으면 상태를 적는다. 붙기 전에 보내면 wait를 두라고 알린다.
                var alone = await Run("timeout: 20s\nsecs:\n  - wait: connected\n    within: 300ms\n");
                Assert.Equal(HeadlessExitCode.ExpectationFailed, alone.Code);
                Assert.Contains("1번째 단계(wait connected): 300ms 안에 붙지 않았다. 상태: ", alone.Text);
                var early = await Run("timeout: 20s\nsecs:\n  - send: S6F11_LotStarted\n");
                Assert.Equal(HeadlessExitCode.ExpectationFailed, early.Code);
                Assert.Contains("연결되어 있지 않다. 앞에 wait: connected 단계를 둔다.", early.Text);

                // 띄우기 전에 아는 것: 없는 이름, 없는 연결.
                var noName = await Run("secs:\n  - send: NOPE\n  - receive: ALSO_NOPE\n  - link: EQ09\n    wait: connected\n");
                Assert.NotEqual(HeadlessExitCode.Ok, noName.Code);
                Assert.Contains("기대 파일: 1번째 secs 단계(send NOPE): 연결 EQ01의 SMD에 메시지 'NOPE'가 없다.", noName.Text);
                Assert.Contains("2번째 secs 단계(receive ALSO_NOPE): 연결 EQ01의 SMD에 메시지 'ALSO_NOPE'가 없다.", noName.Text);
                Assert.Contains("3번째 secs 단계(wait connected): 띄운 SECS 연결 중에 'EQ09'가 없다. 있는 연결: EQ01", noName.Text);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task The_sample_pair_passes_its_expectation_file()
        {
            var folder = NewFolder();
            try
            {
                // 예제는 포트 5000을 쓴다. 시험에서는 빈 포트로 바꿔 돌린다.
                var port = FreePort();
                foreach (var name in new[] { "simulator.yaml", "simulator-host.yaml" })
                {
                    var text = File.ReadAllText(TestSupport.Sample("secs", name));
                    Assert.Contains("port: 5000", text);
                    File.WriteAllText(Path.Combine(folder, name), text.Replace("port: 5000", "port: " + port) + "logs:\n  enabled: false\n");
                }

                File.Copy(TestSupport.Sample("secs", "example.smd"), Path.Combine(folder, "example.smd"));
                File.Copy(TestSupport.Sample("secs", "simulator.expect.yaml"), Path.Combine(folder, "simulator.expect.yaml"));
                Directory.CreateDirectory(Path.Combine(folder, "scenarios"));
                foreach (var file in Directory.GetFiles(TestSupport.Sample("secs", "scenarios"))) File.Copy(file, Path.Combine(folder, "scenarios", Path.GetFileName(file)));

                var equipmentOutput = new SafeWriter();
                var hostOutput = new SafeWriter();
                using var stopHost = new CancellationTokenSource();
                var equipment = HeadlessRunner.RunAsync(
                    HeadlessOptions.Parse(new[] { Path.Combine(folder, "simulator.yaml"), "--expect", Path.Combine(folder, "simulator.expect.yaml") }), equipmentOutput, CancellationToken.None);
                var host = HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = Path.Combine(folder, "simulator-host.yaml") }, hostOutput, stopHost.Token);
                try
                {
                    var code = await Within(equipment);
                    Assert.True(code == HeadlessExitCode.Ok, equipmentOutput + "\n--- 호스트\n" + hostOutput);
                    Assert.Contains("[EQ01] 통과: SECS 단계 (3/3)", equipmentOutput.ToString());
                }
                finally
                {
                    stopHost.Cancel();
                    Assert.Equal(HeadlessExitCode.Ok, await Within(host));
                }
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Theory]
        [InlineData("  - wait: selected\n", "wait에는 connected만 적는다")]
        [InlineData("  - send: A\n    receive: B\n", "wait, send, receive는 한 단계에 하나만 적는다")]
        [InlineData("  - link: EQ01\n", "wait(붙을 때까지), send(보낼 메시지), receive(받을 메시지), delay(쉬기) 중 하나를 적는다")]
        [InlineData("  - receive: S1F1\n    reply: S1F2\n", "reply는 send와 함께 쓴다")]
        [InlineData("  - send: A\n    within: 3s\n", "within은 wait·receive와 함께 쓴다")]
        [InlineData("  - send: A\n    values: true\n", "values는 reply·receive와 함께 쓴다")]
        [InlineData("  - receive: S2F41\n    values: true\n", "values는 SMD의 이름으로 견줄 때만 쓴다")]
        [InlineData("  - receive: S1F1\n    within: soon\n", "1번째 secs 단계: ")]
        [InlineData("  -\n", "secs에 빈 항목")]
        public void A_wrong_secs_step_is_refused(string step, string expected)
        {
            var ex = Assert.Throws<InvalidDataException>(() => ExpectationFile.Parse("secs:\n" + step));
            Assert.Contains(expected, ex.Message);
        }

        [Fact]
        public void A_secs_step_tells_a_message_code_from_a_name()
        {
            Assert.True(SecsStep.TrySxFy(" s6f11 ", out var stream, out var function));
            Assert.Equal((6, 11), (stream, function));
            Assert.False(SecsStep.TrySxFy("S6F11_LotStarted", out _, out _));
            Assert.False(SecsStep.TrySxFy("S200F1", out _, out _));
            Assert.False(SecsStep.TrySxFy(null, out _, out _));
            var file = ExpectationFile.Parse("secs:\n  - wait: Connected\n  - receive: S1F1\n  - delay: 2s\n");
            Assert.Equal(new[] { "wait Connected", "receive S1F1", "delay 2s" }, file.Secs.Select(s => s.DisplayName));
            Assert.Equal(TimeSpan.FromSeconds(30), file.Secs[0].WithinValue);
            Assert.Equal(TimeSpan.FromSeconds(3), file.Secs[1].WithinValue);
        }

        [Fact]
        public async Task The_remote_control_says_when_there_is_no_link()
        {
            var settings = new SimulatorSettings { Logs = new LogSettings { Enabled = false }, Remote = new RemoteSettings { Port = 0 } };
            await using var simulator = SimulatorHost.Start(settings);
            var (code, json) = await SendAsync(simulator.Remote!, "GET", "/api/secs");
            Assert.Equal(200, code);
            Assert.Empty(json.RootElement.GetProperty("secs").EnumerateArray());
            (code, json) = await SendAsync(simulator.Remote!, "GET", "/api/secs/EQ01");
            Assert.Equal(404, code);
            Assert.Contains("띄운 SECS 연결이 없다", json.RootElement.GetProperty("error").GetString());
            (code, json) = await SendAsync(simulator.Remote!, "GET", "/api/health");
            Assert.Equal(200, code);
            Assert.Equal("ok", json.RootElement.GetProperty("status").GetString());
            Assert.Equal(0, json.RootElement.GetProperty("links").GetInt32());
        }

        [Theory]
        [InlineData("role: both", "role 'both'은 equipment 또는 host여야 한다")]
        [InlineData("mode: listen", "mode 'listen'는 passive 또는 active여야 한다")]
        [InlineData("autoReply: some", "autoReply 'some'는 all, marked, off 가운데 하나여야 한다")]
        [InlineData("port: 0", "포트는 1~65535 사이여야 한다")]
        [InlineData("deviceId: 40000", "deviceId 40000는 0~32767 안이어야 한다")]
        [InlineData("t3: 0", "T3은 1~3600초 사이여야 한다")]
        [InlineData("name: \"A/B\"", "파일 이름에 못 쓰는 글자가 있다")]
        [InlineData("smd: a.smd", "smd")]
        public void A_wrong_value_is_refused_with_its_name(string line, string expected)
        {
            var ex = Assert.ThrowsAny<Exception>(() => SimulatorSettings.Parse("secs:\n  - " + line + "\n"));
            Assert.Contains(expected, ex.Message);
        }

        [Fact]
        public void Names_are_told_apart_and_a_link_becomes_a_session()
        {
            Assert.Contains("SECS 연결 이름 'EQ01'이 두 번 나온다",
                Assert.Throws<InvalidDataException>(() => SimulatorSettings.Parse("secs:\n  - name: EQ01\n  - name: eq01\n    port: 5001\n")).Message);

            // PLC 에뮬레이터의 설정 파일을 주면 모르는 키(devices)라고 알린다.
            Assert.Contains("devices", Assert.Throws<InvalidDataException>(() => SimulatorSettings.Parse("devices:\n  - name: EQ01\n    port: 5000\n")).Message);

            var settings = SimulatorSettings.Parse(
                "secs:\n  - name: HOST\n    role: host\n    mode: active\n    address: 10.0.0.5\n    port: 5001\n    deviceId: 7\n    smdFile: a.smd\n    autoReply: marked\n    t3: 10\n    linkTest: 0\n    sendS1F13: true\n" +
                "remote:\n  port: 0\nlogs:\n  folder: out\n  keepDays: 3\n");
            Assert.Equal(3, settings.Logs!.KeepDays);
            Assert.True(settings.Remote!.Enabled);
            var again = settings.Secs.Single();
            Assert.False(again.Listens);
            var session = again.ToSession();
            Assert.Equal(EquipmentRole.Host, session.Role);
            Assert.Equal(ConnectionMode.Active, session.Mode);
            Assert.Equal("10.0.0.5", session.Address);
            Assert.Equal(5001, session.Port);
            Assert.Equal((ushort)7, session.DeviceId);
            Assert.Equal(10, session.T3);
            Assert.Equal(0, session.LinkTest);
            Assert.True(session.SendS1F13);
            Assert.Equal(AutoReplyMode.Marked, again.ReplyMode());
            Assert.Equal("a.smd", again.SmdFile);

            // 아무것도 적지 않은 연결: 장비, Passive, 포트를 연다.
            var plain = SimulatorSettings.Parse("secs:\n  - name: EQ01\n").Secs.Single();
            Assert.True(plain.Listens);
            Assert.False(plain.IsHost);
            Assert.Equal(AutoReplyMode.All, plain.ReplyMode());
        }

        private static async Task Within(Task task)
        {
            if (await Task.WhenAny(task, Task.Delay(Limit)) != task) throw new TimeoutException("제한 시간 안에 끝나지 않았다.");
            await task;
        }

        private static async Task<T> Within<T>(Task<T> task)
        {
            if (await Task.WhenAny(task, Task.Delay(Limit)) != task) throw new TimeoutException("제한 시간 안에 끝나지 않았다.");
            return await task;
        }

        private static async Task<(int Status, JsonDocument Json)> SendAsync(RemoteControlServer remote, string method, string path, string? body = null)
        {
            using var client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", remote.LocalEndPoint.Port);
            var stream = client.GetStream();
            var bytes = body is null ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(body);
            var head = method + " " + path + " HTTP/1.1\r\nHost: 127.0.0.1:" + remote.LocalEndPoint.Port.ToString(CultureInfo.InvariantCulture) + "\r\n" +
                       (bytes.Length > 0 ? "Content-Type: application/json\r\nContent-Length: " + bytes.Length.ToString(CultureInfo.InvariantCulture) + "\r\n" : string.Empty) + "\r\n";
            var headBytes = Encoding.ASCII.GetBytes(head);
            await stream.WriteAsync(headBytes, 0, headBytes.Length);
            await stream.WriteAsync(bytes, 0, bytes.Length);
            var response = new MemoryStream();
            await stream.CopyToAsync(response);
            var text = Encoding.UTF8.GetString(response.ToArray());
            var split = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            Assert.True(split > 0, "응답 머리가 없다: " + text);
            return (int.Parse(text.Substring(9, 3), CultureInfo.InvariantCulture), JsonDocument.Parse(text.Substring(split + 4)));
        }

        private static string NewFolder()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-secslink-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        /// <summary>실행기는 여러 스레드에서 쓰고 시험은 그동안 읽는다.</summary>
        private sealed class SafeWriter : StringWriter
        {
            private readonly object _gate = new object();

            public override void Write(char value)
            {
                lock (_gate) base.Write(value);
            }

            public override void Write(string? value)
            {
                lock (_gate) base.Write(value);
            }

            public override void WriteLine(string? value)
            {
                lock (_gate) base.WriteLine(value);
            }

            public override string ToString()
            {
                lock (_gate) return base.ToString();
            }
        }
    }
}
