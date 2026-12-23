using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>콘솔 모드를 서비스로: 중복 실행 막기, 서비스 시작·멈춤, sc.exe 설치·제거 명령, 옵션.</summary>
    public class ServiceTests
    {
        private static string NewFolder()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-service-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }

        private static string WriteSettings(string folder)
        {
            File.Copy(TestSupport.Sample("EQ01_PLC_MAP.xml"), Path.Combine(folder, "EQ01_PLC_MAP.xml"));
            var yaml = Path.Combine(folder, "emulator.yaml");
            File.WriteAllText(yaml,
                "devices:\n  - name: EQ01_PLC\n    listenAddress: 127.0.0.1\n    port: 0\n    mapFile: EQ01_PLC_MAP.xml\n    workflowFolder: workflows\n" +
                "logs:\n  folder: logs\n");
            return yaml;
        }

        [Fact]
        public void Guard_allows_one_holder_per_settings_file()
        {
            var folder = NewFolder();
            try
            {
                var a = Path.Combine(folder, "a.yaml");
                var b = Path.Combine(folder, "b.yaml");
                Assert.Equal(InstanceGuard.NameFor(a), InstanceGuard.NameFor(a.ToUpperInvariant()));
                Assert.NotEqual(InstanceGuard.NameFor(a), InstanceGuard.NameFor(b));

                using (var first = InstanceGuard.TryAcquire(a, out var busy))
                {
                    Assert.NotNull(first);
                    Assert.Null(busy);
                    Assert.EndsWith(InstanceGuard.NameFor(a), first!.Name);
                    Assert.Null(InstanceGuard.TryAcquire(a, out busy));
                    Assert.Equal("같은 설정 파일로 이미 돌고 있다.", busy);
                    using var other = InstanceGuard.TryAcquire(b, out _);
                    Assert.NotNull(other);
                }

                using var again = InstanceGuard.TryAcquire(a, out _);
                Assert.NotNull(again);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Console_refuses_a_second_run_with_the_same_settings()
        {
            var folder = NewFolder();
            try
            {
                var yaml = WriteSettings(folder);
                using (InstanceGuard.TryAcquire(yaml, out _))
                {
                    var output = new StringWriter();
                    var code = await HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = yaml, Duration = TimeSpan.FromSeconds(1) }, output, CancellationToken.None);
                    Assert.Equal(HeadlessExitCode.AlreadyRunning, code);
                    Assert.Contains("같은 설정 파일로 이미 돌고 있다. 하나만 띄운다(" + yaml + ")", output.ToString());

                    // 검사만 하는 것은 막지 않는다.
                    Assert.Equal(HeadlessExitCode.Ok, await HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = yaml, CheckOnly = true }, new StringWriter(), CancellationToken.None));
                }

                var after = new StringWriter();
                Assert.Equal(HeadlessExitCode.Ok, await HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = yaml, Duration = TimeSpan.FromMilliseconds(300) }, after, CancellationToken.None));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// --free-ports 기대 시험: 같은 설정이 돌고(하나만 도는 표시를 잡았고) 설정의 장치·원격 제어 포트를 다른 프로그램이 써도
        /// 빈 포트에 따로 띄워 돈다. client 단계는 연 포트로 가고, 기록 파일은 남기지 않는다.
        /// </summary>
        [Fact]
        public async Task Free_ports_expectations_run_beside_the_same_settings()
        {
            var folder = NewFolder();
            var taken = new TcpListener(IPAddress.Loopback, 0);
            taken.Start();
            try
            {
                var port = ((IPEndPoint)taken.LocalEndpoint).Port;
                File.Copy(TestSupport.Sample("EQ01_PLC_MAP.xml"), Path.Combine(folder, "EQ01_PLC_MAP.xml"));
                var workflows = Path.Combine(folder, "workflows");
                Directory.CreateDirectory(workflows);
                foreach (var file in Directory.GetFiles(TestSupport.Sample("workflows", "EQ01_PLC"), "*.workflow"))
                    File.Copy(file, Path.Combine(workflows, Path.GetFileName(file)));
                var yaml = Path.Combine(folder, "emulator.yaml");
                File.WriteAllText(yaml,
                    "devices:\n  - name: EQ01_PLC\n    listenAddress: 127.0.0.1\n    port: " + port + "\n    mapFile: EQ01_PLC_MAP.xml\n    workflowFolder: workflows\n" +
                    "logs:\n  folder: logs\nremote:\n  enabled: true\n  port: " + port + "\n");
                var expect = TestSupport.Sample("emulator.expect.yaml");
                using (InstanceGuard.TryAcquire(yaml, out _))
                {
                    Assert.Equal(HeadlessExitCode.AlreadyRunning,
                        await HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = yaml, ExpectPath = expect }, new StringWriter(), CancellationToken.None));

                    var output = new StringWriter();
                    var code = await HeadlessRunner.RunAsync(new HeadlessOptions { SettingsPath = yaml, ExpectPath = expect, FreePorts = true }, output, CancellationToken.None);
                    var text = output.ToString();
                    Assert.True(code == HeadlessExitCode.Ok, text);
                    Assert.Contains("빈 포트로 따로 띄운다: 설정의 포트·원격 제어·기록 파일은 쓰지 않는다.", text);
                    Assert.Matches("받는 중 127\\.0\\.0\\.1:[0-9]+", text);
                    Assert.DoesNotContain("받는 중 127.0.0.1:" + port + " ", text);
                    Assert.DoesNotContain("원격 제어 http", text);
                    Assert.DoesNotContain("원격 제어 포트", text);
                    Assert.Contains("통과: 클라이언트 단계", text);
                    Assert.Contains("개 중 6개 통과, 0개 실패", text);
                }

                Assert.False(Directory.Exists(Path.Combine(folder, "logs")), "빈 포트로 따로 띄운 시험은 기록 파일을 남기지 않는다");
            }
            finally
            {
                taken.Stop();
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Service_runs_the_console_mode_and_writes_its_lines_to_the_log_folder()
        {
            var folder = NewFolder();
            try
            {
                var yaml = WriteSettings(folder);
                using var service = new HeadlessService(new HeadlessOptions { SettingsPath = yaml, ServiceMode = true, ServiceName = "NexaEmulator-Test" });
                var stopped = 0;
                service.StopSelf = s => Interlocked.Increment(ref stopped);
                service.Begin();
                Assert.Equal(Path.Combine(folder, "logs", "service-" + DateTime.Now.ToString("yyyyMMdd") + ".log"), service.LogPath);
                await TestSupport.EventuallyAsync(() => Read(service.LogPath!).Contains("[EQ01_PLC]"), "장치를 띄운 줄");
                Assert.Null(InstanceGuard.TryAcquire(yaml, out _));

                service.End();
                service.End(); // 두 번 불러도 된다
                var text = Read(service.LogPath!);
                Assert.Contains("서비스 NexaEmulator-Test 시작: NexaEmulator ", text);
                Assert.Contains("서비스 NexaEmulator-Test 멈춤.", text);
                Assert.Equal(0, stopped);
                Assert.True(service.Running!.IsCompleted);
                using var free = InstanceGuard.TryAcquire(yaml, out _);
                Assert.NotNull(free);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Service_stops_itself_with_the_runner_exit_code()
        {
            var folder = NewFolder();
            try
            {
                var yaml = Path.Combine(folder, "broken.yaml");
                File.WriteAllText(yaml, "devices: [oops\n");
                using var service = new HeadlessService(new HeadlessOptions { SettingsPath = yaml, ServiceMode = true });
                var stopped = new TaskCompletionSource<int>();
                service.StopSelf = s => stopped.TrySetResult(s.ExitCode);
                service.Begin();
                Assert.Equal(HeadlessExitCode.Settings, await stopped.Task.TimeoutAfter(5000));
                service.End();
                var text = Read(service.LogPath!);
                Assert.Equal(Path.Combine(folder, "logs"), Path.GetDirectoryName(service.LogPath));
                Assert.Contains("설정을 읽지 못했다", text);
                Assert.Contains("실행기가 스스로 끝났다(종료 코드 2). 서비스를 멈춘다.", text);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void Install_and_uninstall_build_sc_commands()
        {
            var options = HeadlessOptions.Parse(new[] { @"C:\emu\emulator.yaml", "--install-service", "--service-name", "NexaEmulator-EQ01", "--remote", "8790", "-v" });
            var commands = ServiceCommands.Install(@"C:\Program Files\Nexa\NexaEmulator.Console.exe", options);
            Assert.Equal(new[]
            {
                "create NexaEmulator-EQ01 binPath= \"\\\"C:\\Program Files\\Nexa\\NexaEmulator.Console.exe\\\" --service \\\"C:\\emu\\emulator.yaml\\\" --service-name NexaEmulator-EQ01 --remote 8790 --verbose\" obj= \"NT AUTHORITY\\LocalService\" start= delayed-auto DisplayName= \"NexaEmulator (NexaEmulator-EQ01)\"",
                "description NexaEmulator-EQ01 \"설비 쪽 PLC 에뮬레이터 콘솔 모드: C:\\emu\\emulator.yaml\"",
                "failure NexaEmulator-EQ01 reset= 86400 actions= restart/5000/restart/5000/restart/60000",
            }, commands);
            Assert.Equal(new[] { "stop NexaEmulator", "delete NexaEmulator" }, ServiceCommands.Uninstall("NexaEmulator"));

            var calls = new List<string>();
            var output = new StringWriter();
            Assert.Equal(HeadlessExitCode.Settings, ServiceCommands.Run(options, @"C:\x.exe", output, args => { calls.Add(args); return (0, "x"); }));
            Assert.Contains("설정을 읽지 못해 설치하지 않았다", output.ToString());
            Assert.Empty(calls);

            // 지우기: 돌고 있지 않아 멈추지 못해도(1062) 지운다.
            var uninstall = HeadlessOptions.Parse(new[] { "--uninstall-service" });
            calls.Clear();
            output = new StringWriter();
            Assert.Equal(HeadlessExitCode.Ok, ServiceCommands.Run(uninstall, @"C:\x.exe", output, args => { calls.Add(args); return (args.StartsWith("stop") ? 1062 : 0, "x"); }));
            Assert.Equal(new[] { "stop NexaEmulator", "delete NexaEmulator" }, calls);
            Assert.Equal("서비스 NexaEmulator를 지웠다." + Environment.NewLine, output.ToString());
            output = new StringWriter();
            Assert.Equal(HeadlessExitCode.Service, ServiceCommands.Run(uninstall, @"C:\x.exe", output, args => (args.StartsWith("stop") ? 1060 : 1060, "[SC] 지정된 서비스가 없다")));
            Assert.Contains("sc.exe stop 실패(1060)", output.ToString());
            Assert.Contains("sc.exe delete 실패(1060)", output.ToString());
        }

        /// <summary>LocalService가 읽지 못할 파일이 있으면 설치하지 않고, 설치하면 기록 폴더에만 쓰기 권한을 준다.</summary>
        [Fact]
        public void Install_checks_that_the_service_account_can_read_and_write()
        {
            var folder = NewFolder();
            try
            {
                // 사용자 임시 폴더라도 PC마다 권한이 다를 수 있어, 물려받은 권한을 끊고 나에게만 준다.
                var info = new DirectoryInfo(folder);
                var security = new DirectorySecurity();
                security.SetAccessRuleProtection(true, false);
                security.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                info.SetAccessControl(security);
                var yaml = WriteSettings(folder);
                var exe = Path.Combine(folder, "x.exe");
                File.WriteAllText(exe, string.Empty);
                var options = HeadlessOptions.Parse(new[] { yaml, "--install-service" });

                var calls = new List<string>();
                var output = new StringWriter();
                Assert.Equal(HeadlessExitCode.Service, ServiceCommands.Run(options, exe, output, args => { calls.Add(args); return (0, "x"); }));
                Assert.Empty(calls);
                Assert.Contains("이 계정이 읽지 못하는 파일이 3개 있어 설치하지 않았다", output.ToString());
                Assert.Contains("EQ01_PLC_MAP.xml", output.ToString());
                Assert.Contains("icacls \"" + folder + "\" /grant \"*S-1-5-19:(OI)(CI)RX\"", output.ToString());

                security = info.GetAccessControl();
                security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier("S-1-5-19"), FileSystemRights.ReadAndExecute,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                info.SetAccessControl(security);
                output = new StringWriter();
                Assert.Equal(HeadlessExitCode.Ok, ServiceCommands.Run(options, exe, output, args => { calls.Add(args); return (0, "[SC] 성공"); }));
                Assert.Equal(3, calls.Count);
                Assert.Contains("서비스 NexaEmulator를 설치했다(LocalService 계정, 자동 시작, 지연). 지금 시작: sc.exe start NexaEmulator", output.ToString());
                Assert.True(LocalServiceRights(Path.Combine(folder, "logs")).HasFlag(FileSystemRights.Modify));
                Assert.False(LocalServiceRights(folder).HasFlag(FileSystemRights.WriteData));

                output = new StringWriter();
                Assert.Equal(HeadlessExitCode.Service, ServiceCommands.Run(options, exe, output, args => (5, "[SC] OpenSCManager 실패 5:\r\n\r\n액세스가 거부되었습니다.\r\n")));
                Assert.Contains("sc.exe create 실패(5): [SC] OpenSCManager 실패 5:", output.ToString());
                Assert.Contains("관리자 권한이 필요하다.", output.ToString());
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static FileSystemRights LocalServiceRights(string folder) =>
            new DirectoryInfo(folder).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .Where(r => r.IdentityReference.Value == "S-1-5-19").Aggregate((FileSystemRights)0, (all, r) => all | r.FileSystemRights);

        [Fact]
        public void Service_options_are_parsed()
        {
            var service = HeadlessOptions.Parse(new[] { "emu.yaml", "--service", "--service-name", "EQ.01-a_b" });
            Assert.Equal((true, "EQ.01-a_b", "emu.yaml"), (service.ServiceMode, service.ServiceName, service.SettingsPath));
            Assert.Equal("NexaEmulator", HeadlessOptions.Parse(new[] { "emu.yaml", "--install-service" }).ServiceName);
            Assert.True(HeadlessOptions.Parse(new[] { "--uninstall-service", "--service-name", "X" }).UninstallService);
            Assert.Contains("--install-service", HeadlessOptions.Usage);
            Assert.Contains("6 같은 설정 파일로 이미 돌고 있다", HeadlessOptions.Usage);
        }

        [Theory]
        [InlineData("emu.yaml|--service|--install-service", "--service·--install-service는 하나만 쓴다.")]
        [InlineData("emu.yaml|--service-name|X", "--service-name은 --install-service·--uninstall-service·--service와 같이 쓴다.")]
        [InlineData("emu.yaml|--install-service|--service-name|a b", "--service-name 'a b'는 영문·숫자")]
        [InlineData("emu.yaml|--install-service|--seconds|3", "--seconds는 --install-service와 같이 쓰지 않는다.")]
        [InlineData("emu.yaml|--service|--expect|e.yaml", "--expect는 --service와 같이 쓰지 않는다.")]
        [InlineData("--install-service", "--install-service는 설정 파일과 같이 쓴다.")]
        [InlineData("emu.yaml|--uninstall-service", "--uninstall-service는 설정 파일 없이 쓴다")]
        [InlineData("--uninstall-service|--remote|1", "--remote는 --uninstall-service와 같이 쓰지 않는다.")]
        [InlineData("--bench|h:1|--service", "--service는 --replay·--bench와 같이 쓰지 않는다.")]
        public void Bad_service_options_are_refused(string args, string message)
        {
            var ex = Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(args.Split('|')));
            Assert.Contains(message, ex.Message);
        }

        private static string Read(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }

    internal static class TaskTimeout
    {
        public static async Task<T> TimeoutAfter<T>(this Task<T> task, int milliseconds)
        {
            if (await Task.WhenAny(task, Task.Delay(milliseconds)) != task) throw new TimeoutException("기다린 일이 " + milliseconds + "ms 안에 끝나지 않았다.");
            return await task;
        }
    }
}
