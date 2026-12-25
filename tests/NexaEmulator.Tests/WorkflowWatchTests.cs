using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaFramework.Workflow.Runtime;
using NexaOps.Common;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>워크플로우 폴더 보기: 밖에서 넣고 고치고 지우면 다시 읽고, 이 프로그램이 저장한 것은 두 번 읽지 않는다.</summary>
    public class WorkflowWatchTests
    {
        private static WorkflowModel Model(string id, string name)
        {
            var model = new WorkflowModel(id, name) { Trigger = new TriggerSpec { Kind = TriggerKind.Manual } };
            model.AddNode(EmulatorNodeTypes.Find("log")!, 0, 0);
            return model;
        }

        private static async Task<PlcDevice> StartDeviceAsync()
        {
            var catalog = TagCatalog.Load(TestSupport.Sample("EQ01_PLC_MAP.xml"), TestSupport.Sample("IOConfig.json"), "EQ01_PLC");
            var device = new PlcDevice("EQ01_PLC", IPAddress.Loopback, 0, catalog);
            await device.StartAsync();
            return device;
        }

        private static string NewFolder()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-emu-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }

        [Fact]
        public async Task Files_added_changed_and_removed_outside_are_read_again()
        {
            await using var device = await StartDeviceAsync();
            var folder = NewFolder();
            try
            {
                var first = Path.Combine(folder, "a.workflow");
                Model("a", "첫째").Save(first);
                using var engine = new WorkflowEngine(device, folder) { WatchFolder = true };
                var changes = new List<WorkflowFilesChangedEventArgs>();
                var notices = new List<RunEvent>();
                engine.FilesChanged += (s, e) => { lock (changes) changes.Add(e); };
                engine.Progress += (s, e) => { if (e.Kind == RunEventKind.Notice) lock (notices) notices.Add(e); };
                engine.Reload();
                engine.Start();

                var second = Path.Combine(folder, "b.workflow");
                Model("b", "둘째").Save(second);
                await TestSupport.EventuallyAsync(() => engine.Workflows.Count == 2, "새 파일을 읽는다");
                await TestSupport.EventuallyAsync(() => { lock (changes) return changes.Any(c => c.Added.Contains(Path.GetFullPath(second), StringComparer.OrdinalIgnoreCase)); }, "생긴 파일을 알린다");

                Model("a", "첫째 고침").Save(first);
                await TestSupport.EventuallyAsync(() => engine.Workflows.Any(w => w.Name == "첫째 고침"), "바뀐 파일을 다시 읽는다");
                await TestSupport.EventuallyAsync(() => { lock (changes) return changes.Any(c => c.Touches(first) && !c.IsRemoved(first)); }, "바뀐 파일을 알린다");
                await TestSupport.EventuallyAsync(() => { lock (notices) return notices.Any(n => n.WorkflowId == "a" && n.Status == "다시 읽음"); }, "진행 기록에 남긴다");

                File.Delete(second);
                await TestSupport.EventuallyAsync(() => engine.Workflows.Count == 1, "지운 파일을 뺀다");
                await TestSupport.EventuallyAsync(() => { lock (changes) return changes.Any(c => c.IsRemoved(second.ToUpperInvariant())); }, "없어진 파일을 알린다");

                // 다른 파일(임시 파일 등)은 보지 않는다.
                var before = engine.Workflows.Count;
                lock (changes) changes.Clear();
                File.WriteAllText(Path.Combine(folder, "notes.txt"), "x");
                await Task.Delay(WorkflowEngine.WatchDelay + WorkflowEngine.WatchDelay + TimeSpan.FromMilliseconds(300));
                lock (changes) Assert.Empty(changes);
                Assert.Equal(before, engine.Workflows.Count);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task A_workflow_deleted_outside_has_its_run_canceled_like_delete()
        {
            await using var device = await StartDeviceAsync();
            var folder = NewFolder();
            try
            {
                // 실행은 지우거나 멈춰야 끝나도록 길게 둔다. CI 기계가 몇 초 멈춰도 지우기 전에 저절로 끝나지 않는다(끝내면 바로 넘어간다).
                foreach (var id in new[] { "gone", "keep" })
                {
                    var model = new WorkflowModel(id, id) { Trigger = new TriggerSpec { Kind = TriggerKind.Manual, QueueWhileRunning = true } };
                    var delay = model.AddNode(EmulatorNodeTypes.Find("delay")!, 0, 0);
                    delay.SetText(delay.Type!.Properties[0], "30000");
                    model.Save(Path.Combine(folder, id + ".workflow"));
                }

                using var engine = new WorkflowEngine(device, folder) { WatchFolder = true };
                var notices = new List<RunEvent>();
                engine.Progress += (s, e) => { if (e.Kind == RunEventKind.Notice) lock (notices) notices.Add(e); };
                engine.Reload();
                engine.Start();
                var gone = engine.Workflows.Single(w => w.Id == "gone");
                var keep = engine.Workflows.Single(w => w.Id == "keep");

                var first = engine.RunAsync(gone, "수동 실행");
                var other = engine.RunAsync(keep, "수동 실행");
                await TestSupport.EventuallyAsync(() => gone.IsRunning && keep.IsRunning, "실행 중");
                Assert.Null(await engine.RunAsync(gone, "수동 실행"));
                Assert.True(gone.HasPendingRun);

                File.Delete(Path.Combine(folder, "gone.workflow"));
                var finished = await Task.WhenAny(first, Task.Delay(20000));
                Assert.Same(first, finished);
                var summary = await first;
                Assert.Equal(WorkflowRunStatus.Canceled, summary!.Status);
                Assert.Equal("워크플로우를 지웠다.", summary.Fault);
                Assert.True(gone.IsRemoved);
                Assert.False(gone.HasPendingRun);
                // 실행은 다시 읽기 전에 취소하므로, 목록과 기록은 조금 뒤에 바뀐다.
                await TestSupport.EventuallyAsync(() => engine.Workflows.Select(w => w.Id).SequenceEqual(new[] { "keep" }), "지운 파일을 뺀다");
                await TestSupport.EventuallyAsync(() => { lock (notices) return notices.Any(n => n.WorkflowId == "gone" && n.Status == "지움" && n.Message!.Contains("돌던 실행은 취소했다")); }, "진행 기록에 남긴다");

                // 다른 워크플로우의 실행은 그대로다.
                Assert.True(keep.IsRunning);
                Assert.False(other.IsCompleted);
                engine.Stop();
                await other;
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task A_save_followed_by_reload_is_not_read_twice()
        {
            await using var device = await StartDeviceAsync();
            var folder = NewFolder();
            try
            {
                var path = Path.Combine(folder, "a.workflow");
                Model("a", "첫째").Save(path);
                using var engine = new WorkflowEngine(device, folder) { WatchFolder = true };
                var changes = 0;
                engine.FilesChanged += (s, e) => System.Threading.Interlocked.Increment(ref changes);
                engine.Reload();
                engine.Start();

                // 화면이 저장할 때처럼 쓰고 바로 다시 읽는다.
                Model("a", "고침").Save(path);
                engine.Reload();
                await Task.Delay(WorkflowEngine.WatchDelay + WorkflowEngine.WatchDelay + TimeSpan.FromMilliseconds(300));
                Assert.Equal(0, System.Threading.Volatile.Read(ref changes));
                Assert.Equal("고침", engine.Workflows.Single().Name);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Nothing_is_watched_unless_turned_on_or_after_stop()
        {
            await using var device = await StartDeviceAsync();
            var folder = NewFolder();
            try
            {
                var path = Path.Combine(folder, "a.workflow");
                Model("a", "첫째").Save(path);

                using (var off = new WorkflowEngine(device, folder))
                {
                    off.Reload();
                    off.Start();
                    Model("a", "끈 채 고침").Save(path);
                    await Task.Delay(WorkflowEngine.WatchDelay + WorkflowEngine.WatchDelay + TimeSpan.FromMilliseconds(300));
                    Assert.Equal("첫째", off.Workflows.Single().Name);
                }

                using var stopped = new WorkflowEngine(device, folder) { WatchFolder = true };
                stopped.Reload();
                stopped.Start();
                stopped.Stop();
                Model("a", "멈춘 뒤 고침").Save(path);
                await Task.Delay(WorkflowEngine.WatchDelay + WorkflowEngine.WatchDelay + TimeSpan.FromMilliseconds(300));
                Assert.Equal("끈 채 고침", stopped.Workflows.Single().Name);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
