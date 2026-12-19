using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NexaEmulator.Configuration;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaFramework.Workflow.Runtime;
using Xunit;

namespace NexaEmulator.Tests
{
    /// <summary>samples/scenario: 로더·메인·언로더 세 장치와 클라이언트 주고받기 워크플로우.</summary>
    public class ScenarioTests
    {
        private static EmulatorSettings LoadSettings() => EmulatorSettings.Load(TestSupport.Sample("scenario", "emulator.yaml"));

        [Fact]
        public void Scenario_sample_settings_and_workflows_are_clean()
        {
            var settings = LoadSettings();
            Assert.Equal(new[] { "LOADER", "MAIN", "UNLOADER" }, settings.Devices.Select(d => d.Name));
            var findings = SettingsChecker.Check(settings);
            Assert.DoesNotContain(findings, f => f.Level == CheckLevel.Error);
            Assert.DoesNotContain(findings, f => f.Level == CheckLevel.Warning);

            var expected = new Dictionary<string, int> { ["LOADER"] = 10, ["MAIN"] = 7, ["UNLOADER"] = 5 };
            foreach (var device in settings.Devices)
            {
                var catalog = TagCatalog.Load(settings.Resolve(device.MapFile)!, null, null);
                Assert.Empty(catalog.Warnings);
                Assert.All(catalog.Blocks, b => Assert.Single(b.Items));
                var files = System.IO.Directory.GetFiles(settings.Resolve(device.WorkflowFolder)!, "*.workflow");
                Assert.Equal(expected[device.Name], files.Length);
                foreach (var file in files)
                {
                    var model = WorkflowModel.Load(file);
                    var (compiled, errors) = model.Compile();
                    Assert.True(compiled != null, file + ": " + string.Join(" / ", errors));
                    Assert.Empty(model.CheckTags(catalog));
                }
            }
        }

        /// <summary>클라이언트 쪽 주고받기를 MC 프레임으로 흉내 내고, 수동 워크플로우로 포트·패널 이벤트를 낸다.</summary>
        [Fact]
        public async Task Scenario_runs_carrier_job_start_and_panel_flow()
        {
            var settings = LoadSettings();
            foreach (var d in settings.Devices) d.Port = 0;
            var events = new List<RunEvent>();
            await using var host = await EmulatorHost.StartAsync(settings, engine => engine.Progress += (s, e) => { lock (events) events.Add(e); });
            Assert.All(host.Devices, d => Assert.Null(d.Error));
            var loader = host.Devices.Single(d => d.Device!.Name == "LOADER");
            var main = host.Devices.Single(d => d.Device!.Name == "MAIN");
            var unloader = host.Devices.Single(d => d.Device!.Name == "UNLOADER");

            bool Saw(string device, string workflow, string node, string status)
            {
                lock (events)
                    return events.Any(e => e.DeviceName == device && e.WorkflowId == workflow && e.Kind == RunEventKind.NodeFinished && e.NodeId == node && e.Status == status);
            }

            // 시작 워크플로우(스레드 풀에서 돈다. 셋 다 끝나기를 기다린다)
            await TestSupport.EventuallyAsync(() => { lock (events) return events.Count(e => e.WorkflowId == "startup" && e.Kind == RunEventKind.RunFinished) == 3; }, "시작 워크플로우 셋이 끝난다");
            Assert.All(host.Devices, d => Assert.Equal("2", d.Device!.ReadItem("EES_MODE_BLOCK", null))); // 세 장치 모두 원격 모드
            Assert.Equal("NO_READ", main.Device!.ReadItem("CIM_READED_PANELID02_BLOCK", null));
            Assert.Equal("LP01", loader.Device!.ReadItem("PORT_ID_01_BLOCK", null));
            Assert.Equal("UP01", unloader.Device!.ReadItem("PORT_ID_01_BLOCK", null));

            using var l = await Driver.ConnectAsync(loader.Device);
            using var m = await Driver.ConnectAsync(main.Device!);

            // 연결 확인: 1 → 1초 뒤 0
            await l.WriteAsync("NETWORK_STATE_BLOCK", 1);
            await l.EventuallyAsync("NETWORK_STATE_BLOCK", 0, "NETWORK_STATE를 0으로 내린다", 3000);

            // 캐리어 투입, 검증 요청과 결과
            await RunAsync(loader, "carrier-load");
            Assert.Equal("CST0001", loader.Device.ReadItem("PORT_CARR_ID_01_BLOCK", null));
            Assert.Equal(new[] { "1", "2", "2" }, new[] { "PORT_AVAILABLE_STATE_01_BLOCK", "PORT_EVENT_TYPE_01_BLOCK", "PORT_MOVE_REQUEST_01_BLOCK" }.Select(b => loader.Device.ReadItem(b, null)));
            Assert.True(Saw("LOADER", "carrier-load", "req_carr", "out")); // LOAD_REQUEST 때 CARR_ID를 비운다
            await RunAsync(loader, "carrier-validation");
            Assert.True(Saw("LOADER", "carrier-validation", "request", "out"));
            Assert.Equal("0", loader.Device.ReadItem("REQUEST_CARR_VALIDATION_01_BLOCK", null));
            await l.WriteAsync("RFID_IP_01_BLOCK", 1);
            await TestSupport.EventuallyAsync(() => Saw("LOADER", "rfid-result", "ok", "true"), "검증 OK를 받는다");

            // 작업 시작: 레시피 확인 → 로트 검증 → 투입 준비 → 호스트 명령 START
            await m.WriteTextAsync("RECIPE_ID_BLOCK", "RCP-A");
            await m.WriteTextAsync("LOT_NO_BLOCK", "LOT-0001");
            await m.WriteTextAsync("PANEL_ID01_BLOCK", "PNL-0001");
            await m.WriteTextAsync("PANEL_ID02_BLOCK", "PNL-0002");
            await m.WriteAsync("CHECK_RECIPE_WRITE_BLOCK", 1);
            await m.EventuallyAsync("CHECK_RECIPE_WRITE_BLOCK", 0, "레시피를 받았다(0)");
            await m.WriteAsync("RESULT_LOT_VALIDATION_BLOCK", 3);
            await m.EventuallyAsync("RESULT_LOT_VALIDATION_BLOCK", 1, "로트 검증 OK(1)");
            await l.WriteAsync("EQUIPMENT_INPUT_READY_COMPLETE_BLOCK", 3);
            await l.EventuallyAsync("EQUIPMENT_INPUT_READY_COMPLETE_BLOCK", 1, "투입 준비 완료(1)");
            await l.WriteAsync("HOST_CMD_TYPE_BLOCK", 1);
            await l.WriteAsync("HOST_CMD_REQUEST_BLOCK", 1);
            await l.EventuallyAsync("HOST_CMD_REQUEST_BLOCK", 0, "호스트 명령을 받았다(0)");
            Assert.Equal(1, await l.ReadAsync("EQUIPMENT_STATE_BLOCK"));
            Assert.Equal(1, await l.ReadAsync("HOST_CMD_TYPE_BLOCK")); // TYPE은 그대로 둔다

            // 패널: 로더 픽, 메인 시작·끝(ID 복사), 언로더 플레이스와 예약 내리기
            await Task.WhenAll(RunAsync(unloader, "carrier-load"), RunAsync(loader, "panel-input"), RunAsync(main, "panel-process"));
            await RunAsync(unloader, "panel-output");
            Assert.Equal("CST0001", loader.Device.ReadItem("LD_CURRENT_CARR_ID_01_BLOCK", null));
            Assert.Equal("2", loader.Device.ReadItem("REPORT_L_PICK_START_01_BLOCK", null));
            Assert.Equal("PNL-0002", main.Device!.ReadItem("START_PANEL_ID_01_BLOCK", null));
            Assert.Equal("PNL-0002", main.Device.ReadItem("END_PANEL_ID_01_BLOCK", null));
            Assert.Equal("2", main.Device.ReadItem("REPORT_PANEL_END_01_BLOCK", null));
            Assert.True(Saw("MAIN", "panel-process", "start1_id", "out"));
            Assert.Equal("CST0101", unloader.Device!.ReadItem("UD_CURRENT_CARR_ID_01_BLOCK", null));
            Assert.Equal(new[] { "2", "0", "0" }, new[] { "REPORT_U_PLACE_START_01_BLOCK", "PRODUCT_OUT_REV_COUNT_01_BLOCK", "CARRIER_OUT_REV_FLAG_01_BLOCK" }.Select(b => unloader.Device.ReadItem(b, null)));

            // 배출: CARR_ID는 남긴다
            await RunAsync(loader, "carrier-unload");
            Assert.Equal(new[] { "CST0001", "0", "4", "4" },
                new[] { "PORT_CARR_ID_01_BLOCK", "PORT_AVAILABLE_STATE_01_BLOCK", "PORT_EVENT_TYPE_01_BLOCK", "PORT_MOVE_REQUEST_01_BLOCK" }.Select(b => loader.Device.ReadItem(b, null)));

            // NG 로트와 CANCEL
            await m.WriteTextAsync("LOT_NO_BLOCK", "LOT-NG");
            await m.WriteAsync("RESULT_LOT_VALIDATION_BLOCK", 3);
            await m.EventuallyAsync("RESULT_LOT_VALIDATION_BLOCK", 2, "로트 검증 NG(2)");
            await l.WriteAsync("HOST_CMD_TYPE_BLOCK", 3);
            await l.WriteAsync("HOST_CMD_REQUEST_BLOCK", 1);
            await l.EventuallyAsync("HOST_CMD_REQUEST_BLOCK", 0, "CANCEL을 받았다(0)");
            Assert.Equal(3, await l.ReadAsync("EQUIPMENT_STATE_BLOCK"));
            Assert.True(Saw("LOADER", "host-command", "is_cancel", "true"));
        }

        private static async Task RunAsync(DeviceRuntime runtime, string workflowId)
        {
            var engine = runtime.Engine!;
            var summary = await engine.RunAsync(engine.Workflows.Single(w => w.Id == workflowId), "시험");
            Assert.True(summary != null && summary.Status == WorkflowRunStatus.Succeeded, runtime.Device!.Name + "/" + workflowId + ": " + summary?.Fault);
        }

        /// <summary>클라이언트 PLC 드라이버처럼 블록 이름으로 D 워드를 읽고 쓴다.</summary>
        private sealed class Driver : IDisposable
        {
            private readonly PlcDevice _device;
            private readonly McTestClient _client;

            private Driver(PlcDevice device, McTestClient client)
            {
                _device = device;
                _client = client;
            }

            public static async Task<Driver> ConnectAsync(PlcDevice device) => new Driver(device, await McTestClient.ConnectAsync(device.LocalEndPoint!.Port));

            private int Head(string block) => _device.RequireBlock(block).HeadDevice;

            public Task WriteAsync(string block, int value) => _client.WriteWordsAsync(McTestClient.D, Head(block), (ushort)value);

            public Task WriteTextAsync(string block, string text)
            {
                var b = _device.RequireBlock(block);
                return _client.WriteWordsAsync(McTestClient.D, b.HeadDevice, ItemCodec.Encode(ItemRepresentation.A, text, b.Points));
            }

            public async Task<int> ReadAsync(string block) => (await _client.ReadWordsAsync(McTestClient.D, Head(block), 1))[0];

            public Task<int> EventuallyAsync(string block, int expected, string because, int timeoutMs = 5000) =>
                TestSupport.EventuallyAsync(() => ReadAsync(block), v => v == expected, because, timeoutMs);

            public void Dispose() => _client.Dispose();
        }
    }
}
