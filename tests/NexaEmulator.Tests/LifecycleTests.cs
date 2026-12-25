using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Configuration;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaFramework.Workflow.Runtime;
using NexaLogic.Plc.Simulator;
using NexaOps.Common;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>
    /// 장치·엔진의 시작과 끝: 쓰기 트리거가 통신 스레드를 붙잡지 않는지, 끝낼 때 실행을 기다리는지,
    /// 시작에 실패하거나 끝낼 때 포트가 열린 채 남지 않는지, 삼킨 처리기 예외가 기록되는지.
    /// </summary>
    public class LifecycleTests
    {
        private static TagCatalog SampleCatalog() =>
            TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");

        private static string NewFolder() => Path.Combine(Path.GetTempPath(), "nexa-emu-" + Guid.NewGuid().ToString("N"));

        private static void SaveDelayWorkflow(string folder, string id, TriggerSpec trigger, int ms)
        {
            var model = new WorkflowModel(id, id) { Trigger = trigger };
            var delay = model.AddNode(EmulatorNodeTypes.Find("delay")!, 0, 0);
            delay.SetText(delay.Type!.Properties[0], ms.ToString(System.Globalization.CultureInfo.InvariantCulture));
            model.Save(Path.Combine(folder, id + ".workflow"));
        }

        [Fact]
        public async Task Write_trigger_runs_off_the_thread_that_handles_the_client_write()
        {
            await using var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, SampleCatalog());
            await device.StartAsync();
            var folder = NewFolder();
            try
            {
                var model = new WorkflowModel("reply", "응답")
                {
                    Trigger = new TriggerSpec { Kind = TriggerKind.Write, Tag = "EQ01_LOT_START_REQ", Item = "REQ", Op = "eq", Value = "1" },
                };
                var write = model.AddNode(EmulatorNodeTypes.Find("plc.write")!, 0, 0);
                write.SetText(write.Type!.Properties[0], "EQ01_LOT_START_REPLY");
                write.SetText(write.Type.Properties[1], "REPLY");
                write.SetText(write.Type.Properties[2], "1");
                model.Save(Path.Combine(folder, "reply.workflow"));

                using var engine = new WorkflowEngine(device, folder);
                engine.Reload();

                // 엔진 처리기 앞뒤로 표시를 세우고 걷는다. 워크플로우가 그 사이(같은 스레드)에서 쓰면 통신 스레드를 붙잡은 것이다.
                var insideClientWrite = new ThreadLocal<bool>();
                var hostWritesInside = 0;
                device.BlockWritten += (s, e) => { if (e.Source == McWriteSource.Client) insideClientWrite.Value = true; };
                device.Written += (s, e) => { if (e.Source == McWriteSource.Host && insideClientWrite.Value) Interlocked.Increment(ref hostWritesInside); };
                engine.Start();
                device.BlockWritten += (s, e) => { if (e.Source == McWriteSource.Client) insideClientWrite.Value = false; };

                using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
                await client.WriteWordsAsync(McTestClient.D, 2000, 1);
                await TestSupport.EventuallyAsync(() => client.ReadWordsAsync(McTestClient.D, 2100, 1), r => r[0] == 1, "REPLY=1");
                Assert.Equal(0, hostWritesInside);
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Stop_async_waits_for_runs_and_interval_timer_stays_stopped()
        {
            await using var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, SampleCatalog());
            await device.StartAsync();
            var folder = NewFolder();
            try
            {
                SaveDelayWorkflow(folder, "slow", new TriggerSpec { Kind = TriggerKind.Startup }, 5000);
                SaveDelayWorkflow(folder, "tick", new TriggerSpec { Kind = TriggerKind.Interval, IntervalMs = 50 }, 0);

                using var engine = new WorkflowEngine(device, folder);
                var events = new List<RunEvent>();
                engine.Progress += (s, e) => { lock (events) events.Add(e); };
                engine.Reload();
                engine.Start();
                int Count(RunEventKind kind, string id) { lock (events) return events.Count(e => e.Kind == kind && e.WorkflowId == id); }
                await TestSupport.EventuallyAsync(() => Count(RunEventKind.RunStarted, "slow") == 1 && Count(RunEventKind.RunFinished, "tick") > 0, "둘 다 돈다");

                var clock = Stopwatch.StartNew();
                Assert.True(await engine.StopAsync(TimeSpan.FromSeconds(3)));
                Assert.True(clock.ElapsedMilliseconds < 3000);
                Assert.Equal(0, engine.RunningCount);
                lock (events) Assert.Contains(events, e => e.Kind == RunEventKind.RunFinished && e.WorkflowId == "slow" && e.Message == "엔진이 멈췄다.");

                // 멈춘 뒤에는 늦게 온 타이머 콜백도 실행하지 않는다.
                var ticks = Count(RunEventKind.RunStarted, "tick");
                await Task.Delay(300);
                Assert.Equal(ticks, Count(RunEventKind.RunStarted, "tick"));
                Assert.True(await engine.StopAsync(TimeSpan.FromSeconds(1))); // 두 번 불러도 된다
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        private static EmulatorSettings Settings(string workflowFolder, params (string Name, int Port)[] devices)
        {
            var settings = new EmulatorSettings { BaseDirectory = TestSupport.Sample() };
            foreach (var (name, port) in devices)
            {
                settings.Devices.Add(new DeviceSettings
                {
                    Name = name,
                    ListenAddress = "127.0.0.1",
                    Port = port,
                    MapFile = "EQ01_PLC_MAP.xml",
                    WorkflowFolder = workflowFolder,
                });
            }

            return settings;
        }

        private static bool CanListen(int port)
        {
            var listener = new TcpListener(IPAddress.Loopback, port);
            try
            {
                listener.Start();
                return true;
            }
            catch (SocketException)
            {
                return false;
            }
            finally
            {
                listener.Stop();
            }
        }

        [Fact]
        public async Task One_device_failing_to_open_its_port_leaves_the_others_running_and_dispose_closes_them()
        {
            var taken = new TcpListener(IPAddress.Loopback, 0);
            taken.Start();
            var folder = NewFolder();
            try
            {
                var busyPort = ((IPEndPoint)taken.LocalEndpoint).Port;
                var host = await EmulatorHost.StartAsync(Settings(folder, ("BUSY", busyPort), ("OK", 0)));

                Assert.Contains("포트 " + busyPort, host.Devices[0].Error);
                Assert.Null(host.Devices[0].Device);
                var ok = host.Devices[1];
                Assert.Null(ok.Error);
                var port = ok.Device!.LocalEndPoint!.Port;
                Assert.False(CanListen(port));

                await host.DisposeAsync();
                Assert.True(CanListen(port));
                await host.DisposeAsync(); // 두 번 불러도 된다
            }
            finally
            {
                taken.Stop();
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Unexpected_start_error_is_reported_on_the_device_and_closes_what_was_opened()
        {
            var folder = NewFolder();
            var free = new TcpListener(IPAddress.Loopback, 0);
            free.Start();
            var port = ((IPEndPoint)free.LocalEndpoint).Port;
            free.Stop();
            try
            {
                await using var host = await EmulatorHost.StartAsync(Settings(folder, ("BAD", port)), _ => throw new InvalidOperationException("처리기 고장"));

                var runtime = Assert.Single(host.Devices);
                Assert.Null(runtime.Device);
                Assert.Null(runtime.Engine);
                Assert.Contains("InvalidOperationException", runtime.Error);
                Assert.Contains("처리기 고장", runtime.Error);
                Assert.True(CanListen(port));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Dispose_waits_for_running_workflows_before_closing_devices()
        {
            var folder = NewFolder();
            Directory.CreateDirectory(folder);
            try
            {
                SaveDelayWorkflow(folder, "slow", new TriggerSpec { Kind = TriggerKind.Startup }, 10000);
                var events = new List<RunEvent>();
                var host = await EmulatorHost.StartAsync(Settings(folder, ("EQ", 0)), engine => engine.Progress += (s, e) => { lock (events) events.Add(e); });
                await TestSupport.EventuallyAsync(() => { lock (events) return events.Any(e => e.Kind == RunEventKind.RunStarted); }, "실행 중");

                var clock = Stopwatch.StartNew();
                await host.DisposeAsync();
                Assert.True(clock.Elapsed < EmulatorHost.StopTimeout);

                // 끝내기가 돌아왔을 때 실행은 이미 끝나 있다(닫힌 장치를 만지다 실패로 남지 않는다).
                lock (events)
                {
                    var finished = Assert.Single(events, e => e.Kind == RunEventKind.RunFinished);
                    Assert.Equal(WorkflowRunStatus.Canceled.ToString(), finished.Status);
                    Assert.DoesNotContain(events, e => e.Status == "실패");
                }
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Handler_exceptions_are_logged_instead_of_vanishing()
        {
            var name = "LOG-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            await using var device = new PlcDevice(name, IPAddress.Loopback, 0, SampleCatalog());
            var logged = new List<AppLogEventArgs>();
            EventHandler<AppLogEventArgs> collect = (s, e) => { if (e.Source.Contains(name)) lock (logged) logged.Add(e); };
            AppLog.Logged += collect;
            try
            {
                device.BlockWritten += (s, e) => throw new InvalidOperationException("화면 처리기 버그");
                var after = 0;
                device.BlockWritten += (s, e) => after++;

                device.WriteItem("EQ01_LOT_START_REPLY", "REPLY", "1");

                Assert.Equal(1, after); // 다른 처리기는 그대로 돈다
                var entry = Assert.Single(logged);
                Assert.Contains("블록 쓰기 알림", entry.Source);
                Assert.Contains("InvalidOperationException", entry.Message);
                Assert.Contains("화면 처리기 버그", entry.Message);
            }
            finally
            {
                AppLog.Logged -= collect;
            }
        }
    }
}
