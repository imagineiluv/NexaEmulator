using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Configuration;
using NexaEmulator.Runtime;
using NexaEmulator.Workflows;
using NexaOps.Common;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>콘솔 모드(NexaEmulator.Console.exe): 인자, 설정 검사, 띄우고 연결을 보이고 취소되면 닫기, 종료 코드.</summary>
    public class HeadlessTests
    {
        [Fact]
        public void Arguments_are_read_and_mistakes_explained()
        {
            var options = HeadlessOptions.Parse(new[] { "emulator.yaml", "-v", "--seconds", "2.5" });
            Assert.Equal("emulator.yaml", options.SettingsPath);
            Assert.True(options.Verbose);
            Assert.False(options.CheckOnly);
            Assert.Equal(TimeSpan.FromSeconds(2.5), options.Duration);

            Assert.True(HeadlessOptions.Parse(new[] { "--CHECK", "a.yaml" }).CheckOnly);
            Assert.True(HeadlessOptions.Parse(new[] { "/?" }).Help);
            Assert.True(HeadlessOptions.Parse(new[] { "--version" }).ShowVersion);

            Assert.Contains("설정 파일을 준다", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new string[0])).Message);
            Assert.Contains("'--port'", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "--port" })).Message);
            Assert.Contains("하나만", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "b.yaml" })).Message);
            Assert.Contains("뒤에 초", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "--seconds" })).Message);
            Assert.Contains("'0'", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "--seconds", "0" })).Message);
        }

        [Fact]
        public void Free_ports_go_with_expect_only()
        {
            Assert.True(HeadlessOptions.Parse(new[] { "a.yaml", "--expect", "b.expect.yaml", "--free-ports" }).FreePorts);
            Assert.False(HeadlessOptions.Parse(new[] { "a.yaml", "--expect", "b.expect.yaml" }).FreePorts);
            Assert.Contains("--free-ports는 --expect와 같이 쓴다", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "--free-ports" })).Message);
            Assert.Contains("--free-ports는 --mcp와 같이 쓰지 않는다", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "--mcp", "--free-ports" })).Message);
            Assert.Contains("--free-ports는 --replay·--bench와 같이 쓰지 않는다", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "--bench", "127.0.0.1:5000", "--free-ports" })).Message);
            Assert.Contains("--free-ports는 --install-service와 같이 쓰지 않는다", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "--install-service", "--free-ports" })).Message);
            Assert.Contains("--free-ports", HeadlessOptions.Usage);
        }

        [Fact]
        public void Build_version_carries_the_commit_from_the_build()
        {
            Assert.Equal(("0.1.0", "abc1234", false), BuildInfo.Split("0.1.0+abc1234"));
            Assert.Equal(("0.1.0", "abc1234", true), BuildInfo.Split("0.1.0+abc1234.dirty"));
            Assert.Equal(("0.1.0", (string?)null, false), BuildInfo.Split("0.1.0"));
            Assert.Equal("0.1.0 (abc1234, 커밋 안 한 변경 포함)", BuildInfo.Format("0.1.0", "abc1234", true));
            Assert.Equal("0.1.0 (커밋 모름)", BuildInfo.Format("0.1.0", null, false));

            // 이 빌드: 버전은 Directory.Build.props의 NexaVersion이고, 저장소에서 빌드했으니 커밋이 붙는다.
            var props = File.ReadAllText(Path.Combine(TestSupport.RepoRoot(), "Directory.Build.props"));
            var version = Regex.Match(props, "<NexaVersion>([^<]+)</NexaVersion>").Groups[1].Value;
            Assert.Equal(version, BuildInfo.Version);
            Assert.Equal(new Version(version + ".0"), typeof(BuildInfo).Assembly.GetName().Version);
            Assert.Matches("^[0-9a-f]{7}$", BuildInfo.Commit);
            Assert.StartsWith("NexaEmulator " + version + " (" + BuildInfo.Commit, EmulatorProduct.Line);
        }

        [Fact]
        public async Task Check_only_reads_the_settings_and_reports_through_the_exit_code()
        {
            var output = new SafeWriter();
            var code = await HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = TestSupport.Sample("emulator-ioconfig.yaml"), CheckOnly = true }, output, CancellationToken.None);
            Assert.Equal(HeadlessExitCode.Ok, code);
            Assert.Contains("[EQ01_PLC] 참고: IOConfig 초기값이 1개 있다.", output.ToString());
            Assert.Contains(" 문제 없음.", output.ToString());

            output = new SafeWriter();
            code = await HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = Path.Combine(Path.GetTempPath(), "no-such-" + Guid.NewGuid().ToString("N") + ".yaml") }, output, CancellationToken.None);
            Assert.Equal(HeadlessExitCode.Settings, code);
            Assert.Contains("오류: 설정을 읽지 못했다(", output.ToString());
        }

        [Theory]
        [InlineData("emulator.yaml")]
        [InlineData("emulator-ioconfig.yaml")]
        [InlineData("ports/emulator.yaml")]
        [InlineData("scenario/emulator.yaml")]
        public async Task Samples_pass_the_strict_check(string file)
        {
            var output = new SafeWriter();
            var options = HeadlessOptions.Parse(new[] { TestSupport.Sample(file.Split('/')), "--check", "--strict" });
            Assert.True(await HeadlessRunner.RunAsync(options, output, CancellationToken.None) == HeadlessExitCode.Ok, output.ToString());
        }

        [Fact]
        public async Task Check_reads_the_workflows_and_strict_fails_on_warnings()
        {
            var folder = NewFolder();
            try
            {
                var workflows = Path.Combine(folder, "workflows");
                Directory.CreateDirectory(workflows);
                var yaml = Path.Combine(folder, "a.yaml");
                File.WriteAllText(yaml, "devices:\n  - name: P\n    listenAddress: 127.0.0.1\n    port: 5999\n    mapFile: '" + TestSupport.Sample("ports", "PORT_PLC_MAP.xml") + "'\n    workflowFolder: workflows\n");
                async Task<(int Code, string Text)> CheckAsync(params string[] more)
                {
                    var output = new SafeWriter();
                    var code = await HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { yaml, "--check" }.Concat(more).ToArray()), output, CancellationToken.None);
                    return (code, output.ToString());
                }

                var one = File.ReadAllText(TestSupport.Sample("ports", "workflows", "PORT_PLC", "port-init-one.workflow"));
                File.WriteAllText(Path.Combine(workflows, "typo.workflow"), one.Replace("QTY = 25", "QTYY = 25"));
                var (code, text) = await CheckAsync();
                Assert.Equal(HeadlessExitCode.Ok, code);
                Assert.Contains("[P] 경고: typo.workflow: 노드 state 쓸 값 목록: QTYY: ", text);
                Assert.Contains("오류 0개, 경고 1개.", text);
                Assert.Equal(HeadlessExitCode.Settings, (await CheckAsync("--strict")).Code);

                File.WriteAllText(Path.Combine(workflows, "broken.workflow"), "{");
                File.WriteAllText(Path.Combine(workflows, "type.workflow"), one.Replace("\"plc.write\"", "\"plc.none\""));
                (code, text) = await CheckAsync();
                Assert.Equal(HeadlessExitCode.Settings, code);
                Assert.Contains("[P] 오류: broken.workflow: ", text);
                Assert.Contains("[P] 오류: type.workflow: ", text);
                // 맞는 모양의 예는 처음 한 번만 붙인다.
                Assert.Single(Regex.Matches(text, Regex.Escape(" 맞는 모양의 예: " + CompactWorkflow.Example)).Cast<Match>());

                // 설정 편집 화면의 검사는 워크플로우 오류로 저장을 막지 않는다.
                Assert.DoesNotContain(SettingsChecker.Check(EmulatorSettings.Load(yaml)), f => f.Level == CheckLevel.Error);
                Assert.Contains("--check나 --expect와 같이", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { yaml, "--strict" })).Message);
                Assert.True(HeadlessOptions.Parse(new[] { yaml, "--expect", "a.expect.yaml", "--strict" }).Strict);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// 읽고 돌 수는 있지만 뜻대로 돌지 않는 모양은 경고다: 트리거를 적지 않은 파일(손으로만 돈다), 다른 노드와 이어지지 않은 노드.
        /// 8K 모델이 쓴 파일이 둘 다 그랬는데 검사는 "문제 없음"이었다. 다른 워크플로우가 부르는 것은 트리거가 없어도 된다.
        /// </summary>
        [Fact]
        public async Task Check_warns_on_a_missing_trigger_and_unconnected_nodes()
        {
            var folder = NewFolder();
            try
            {
                var workflows = Path.Combine(folder, "workflows");
                Directory.CreateDirectory(workflows);
                var yaml = Path.Combine(folder, "a.yaml");
                File.WriteAllText(yaml, "devices:\n  - name: P\n    listenAddress: 127.0.0.1\n    port: 5999\n    mapFile: '" + TestSupport.Sample("EQ01_PLC_MAP.xml") + "'\n    workflowFolder: workflows\n");
                File.WriteAllText(Path.Combine(workflows, "reply.workflow"),
                    "{ \"id\": \"reply\", \"nodes\": [ { \"id\": \"wait\", \"type\": \"plc.wait\", \"properties\": { \"tag\": \"LOT_START_REQ\", \"item\": \"REQ\", \"value\": \"1\" } },\n" +
                    "  { \"id\": \"ok\", \"type\": \"plc.write\", \"properties\": { \"tag\": \"LOT_START_REPLY\", \"item\": \"REPLY\", \"value\": \"1\" } },\n" +
                    "  { \"id\": \"hold\", \"type\": \"delay\", \"properties\": { \"ms\": 100 } } ],\n  \"edges\": [ \"wait.matched -> ok\" ] }");
                File.WriteAllText(Path.Combine(workflows, "called.workflow"), "{ \"id\": \"called\", \"nodes\": [ { \"id\": \"x\", \"type\": \"delay\", \"properties\": { \"ms\": 1 } } ] }");
                File.WriteAllText(Path.Combine(workflows, "caller.workflow"),
                    "{ \"id\": \"caller\", \"trigger\": { \"on\": \"manual\" }, \"nodes\": [ { \"id\": \"call\", \"type\": \"flow.call\", \"properties\": { \"workflow\": \"called\" } } ] }");

                var output = new SafeWriter();
                var code = await HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { yaml, "--check", "--strict" }), output, CancellationToken.None);
                var text = output.ToString();
                Assert.True(code == HeadlessExitCode.Settings, text);
                Assert.Contains("[P] 경고: reply.workflow: 트리거가 없어 손으로 돌릴 때만 돈다. 클라이언트가 쓸 때 돌게 하려면 trigger를 { \"on\": \"write\", \"tag\": \"블록\"", text);
                Assert.Contains("[P] 경고: reply.workflow: 노드 'hold'가 다른 노드와 이어지지 않았다(차례 없이 따로 돈다). 차례는 edges에 [\"a -> b -> c\"]처럼 적는다", text);
                Assert.DoesNotContain("called.workflow", text);
                Assert.DoesNotContain("caller.workflow", text);
                Assert.Contains("오류 0개, 경고 2개.", text);

                // 노드가 모두 떨어져 있으면 그렇게 말한다.
                var alone = WorkflowChecker.ShapeWarnings(WorkflowModel.Parse(Encoding.UTF8.GetBytes(
                    "{ \"trigger\": { \"on\": \"startup\" }, \"nodes\": [ { \"id\": \"a\", \"type\": \"delay\" }, { \"id\": \"b\", \"type\": \"delay\" } ] }"), "x.workflow"), new HashSet<string>());
                Assert.Equal("노드 'a', 'b'가 하나도 이어지지 않았다(차례 없이 따로 돈다). 차례는 edges에 [\"a -> b -> c\"]처럼 적는다(포트를 고르면 \"wait.timeout -> alarm\").", Assert.Single(alone));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>8K 모델이 워크플로우를 port-move-request.yaml로 저장했다. 엔진은 읽지 않는데 검사는 "문제 없음"이었다.</summary>
        [Fact]
        public async Task Check_warns_on_a_workflow_whose_name_does_not_end_with_workflow()
        {
            var folder = NewFolder();
            try
            {
                var workflows = Path.Combine(folder, "workflows");
                Directory.CreateDirectory(workflows);
                var yaml = Path.Combine(folder, "a.yaml");
                File.WriteAllText(yaml, "devices:\n  - name: P\n    listenAddress: 127.0.0.1\n    port: 5999\n    mapFile: '" + TestSupport.Sample("EQ01_PLC_MAP.xml") + "'\n    workflowFolder: workflows\n");
                const string workflow = "{\n  \"id\": \"reply\", \"trigger\": { \"on\": \"manual\" },\n  \"nodes\": [ { \"id\": \"x\", \"type\": \"delay\", \"properties\": { \"ms\": 1 } } ]\n}";
                File.WriteAllText(Path.Combine(workflows, "reply.yaml"), workflow);
                File.WriteAllText(Path.Combine(workflows, "other.yml"), "id: other\ntrigger:\n  on: manual\nnodes:\n  - id: x\n");
                File.WriteAllText(Path.Combine(workflows, "reply.expect.yaml"), "expectations:\n  - then: LOT_START_REPLY.REPLY = 1\n");
                File.WriteAllText(Path.Combine(workflows, "notes.txt"), "nodes는 셋이다. trigger: 요청\n");

                async Task<(int Code, string Text)> Check()
                {
                    var output = new SafeWriter();
                    var code = await HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { yaml, "--check", "--strict" }), output, CancellationToken.None);
                    return (code, output.ToString());
                }

                var (before, text) = await Check();
                Assert.True(before == HeadlessExitCode.Settings, text);
                Assert.Contains("[P] 경고: reply.yaml: 워크플로우 같은데 읽지 않는다. 이름이 .workflow로 끝나는 파일만 돈다. 같은 내용(JSON)을 reply.workflow로 저장한다.", text);
                Assert.Contains("[P] 경고: other.yml: 워크플로우 같은데", text);
                Assert.Contains("오류 0개, 경고 2개.", text);

                // 맞는 이름으로 저장하면 남은 파일은 말하지 않는다.
                File.WriteAllText(Path.Combine(workflows, "reply.workflow"), workflow);
                File.Delete(Path.Combine(workflows, "other.yml"));
                var (after, now) = await Check();
                Assert.True(after == HeadlessExitCode.Ok, now);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Runs_until_cancelled_shows_connections_and_flushes_the_log_files()
        {
            var folder = NewFolder();
            // AppLog는 프로세스에 하나라, 함께 도는 다른 시험이 일부러 낸 경고도 이 출력에 끼어든다. 줄 순서를 볼 때 뺀다.
            var logged = new ConcurrentQueue<string>();
            EventHandler<AppLogEventArgs> onLog = (s, e) => logged.Enqueue(" 오류: " + e);
            AppLog.Logged += onLog;
            try
            {
                var yaml = WriteSettings(folder, "EQ01_PLC_MAP.xml");
                var output = new SafeWriter();
                using var stop = new CancellationTokenSource();
                var run = HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = yaml }, output, stop.Token);

                var listening = await TestSupport.EventuallyAsync(() => Task.FromResult(Regex.Match(output.ToString(), @"\[EQ01_PLC\] 받는 중 127\.0\.0\.1:(\d+) · 워크플로우 0개")),
                    m => m.Success, "장치를 띄워야 한다:\n" + output);
                Assert.Contains("기록 파일 " + Path.Combine(folder, "logs"), output.ToString());
                Assert.Contains("Ctrl+C로 끝낸다.", output.ToString());

                using (await McTestClient.ConnectAsync(int.Parse(listening.Groups[1].Value, CultureInfo.InvariantCulture)))
                {
                    await TestSupport.EventuallyAsync(() => output.ToString().Contains("[EQ01_PLC] 연결 127.0.0.1:"), "연결을 보여야 한다:\n" + output);
                }

                await TestSupport.EventuallyAsync(() => output.ToString().Contains("[EQ01_PLC] 끊김 127.0.0.1:"), "끊김을 보여야 한다:\n" + output);
                stop.Cancel();
                Assert.Equal(HeadlessExitCode.Ok, await run);

                var lines = output.ToString().Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);
                var own = lines.Where(l => !logged.Any(l.EndsWith)).ToArray();
                Assert.EndsWith(" 닫는 중…", own[own.Length - 2]);
                Assert.EndsWith(" 끝.", own[own.Length - 1]);
                Assert.All(lines, l => Assert.Matches(@"^\d\d:\d\d:\d\d\.\d{3} ", l));
                var comm = File.ReadAllText(Directory.GetFiles(Path.Combine(folder, "logs"), EmulatorLogFiles.CommPrefix + "-*.log").Single());
                Assert.Contains("\t연결\t", comm);
                Assert.Contains("\t끊김\t", comm);
            }
            finally
            {
                AppLog.Logged -= onLog;
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Ends_at_once_with_code_3_when_no_device_starts()
        {
            var folder = NewFolder();
            try
            {
                var yaml = WriteSettings(folder, "missing_MAP.xml");
                var output = new SafeWriter();
                var run = HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = yaml }, output, CancellationToken.None);
                Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(10))));
                var code = await run;

                Assert.Equal(HeadlessExitCode.Device, code);
                Assert.Contains("[EQ01_PLC] 오류: 띄우지 못했다: ", output.ToString());
                Assert.Contains("오류: 띄운 장치가 없어 끝낸다.", output.ToString());
                Assert.DoesNotContain("Ctrl+C", output.ToString());
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static string NewFolder()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-headless-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }

        private static string WriteSettings(string folder, string mapFile)
        {
            File.Copy(TestSupport.Sample("EQ01_PLC_MAP.xml"), Path.Combine(folder, "EQ01_PLC_MAP.xml"));
            var yaml = Path.Combine(folder, "emulator.yaml");
            File.WriteAllText(yaml,
                "devices:\n  - name: EQ01_PLC\n    listenAddress: 127.0.0.1\n    port: 0\n    mapFile: " + mapFile + "\n    workflowFolder: workflows\n" +
                "logs:\n  folder: logs\n");
            return yaml;
        }

        /// <summary>실행기는 여러 스레드에서 쓰고 시험은 그동안 읽는다.</summary>
        private sealed class SafeWriter : StringWriter
        {
            private readonly object _gate = new object();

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
