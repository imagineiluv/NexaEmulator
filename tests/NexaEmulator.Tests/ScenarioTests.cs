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

            var expected = new Dictionary<string, int> { ["LOADER"] = 19, ["MAIN"] = 21, ["UNLOADER"] = 11 };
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

        /// <summary>레시피·작업 시작 전 확인, 모드 바꾸기, 작업자 호출 같은 클라이언트 요청과, 설비가 먼저 내는 보고.</summary>
        [Fact]
        public async Task Scenario_answers_recipe_and_mode_requests_and_raises_equipment_reports()
        {
            var settings = LoadSettings();
            foreach (var d in settings.Devices) d.Port = 0;
            var events = new List<RunEvent>();
            await using var host = await EmulatorHost.StartAsync(settings, engine => engine.Progress += (s, e) => { lock (events) events.Add(e); });
            Assert.All(host.Devices, d => Assert.Null(d.Error));
            var loader = host.Devices.Single(d => d.Device!.Name == "LOADER");
            var main = host.Devices.Single(d => d.Device!.Name == "MAIN");
            var unloader = host.Devices.Single(d => d.Device!.Name == "UNLOADER");
            await TestSupport.EventuallyAsync(() => { lock (events) return events.Count(e => e.WorkflowId == "startup" && e.Kind == RunEventKind.RunFinished) == 3; }, "시작 워크플로우 셋이 끝난다");

            bool Saw(string device, string workflow, string node, string status)
            {
                lock (events)
                    return events.Any(e => e.DeviceName == device && e.WorkflowId == workflow && e.Kind == RunEventKind.NodeFinished && e.NodeId == node && e.Status == status);
            }

            bool Started(string device, string workflow, string node)
            {
                lock (events)
                    return events.Any(e => e.DeviceName == device && e.WorkflowId == workflow && e.Kind == RunEventKind.NodeStarted && e.NodeId == node);
            }

            string Read(DeviceRuntime runtime, string block) => runtime.Device!.ReadItem(block, null);

            using var l = await Driver.ConnectAsync(loader.Device!);
            using var m = await Driver.ConnectAsync(main.Device!);
            using var u = await Driver.ConnectAsync(unloader.Device!);

            // 시간이 걸리는 확인(작업자 호출 2초, 터미널 3초)은 먼저 걸어 두고 나중에 본다.
            await l.WriteAsync("OPERATOR_CALL_EVENT_BLOCK", 1);
            await u.WriteAsync("TERMINAL_EVENT_BLOCK", 1);

            // APC 레시피: 받기(1 → 0), 로트 검증(3 → 1)
            await m.WriteTextAsync("RECIPE_ID_BLOCK", "RCP-APC");
            await m.WriteTextAsync("LOT_NO_BLOCK", "LOT-0002");
            await m.WriteAsync("CHECK_RECIPE_WRITE_APC_BLOCK", 1);
            await m.EventuallyAsync("CHECK_RECIPE_WRITE_APC_BLOCK", 0, "APC 레시피를 받았다(0)");
            await m.WriteAsync("RESULT_LOT_VALIDATION_APC_BLOCK", 3);
            await m.EventuallyAsync("RESULT_LOT_VALIDATION_APC_BLOCK", 1, "APC 로트 검증 OK(1)");

            // 작업 시작 전 확인: 크기가 0이면 NG, 쓰면 OK. 제품 두께는 둘 다 있어야 OK.
            await m.WriteAsync("REQUEST_PANELSIZE_BLOCK", 3);
            await m.EventuallyAsync("REQUEST_PANELSIZE_BLOCK", 2, "크기가 없으면 NG(2)");
            await m.WriteAsync("PANEL_SIZE_X_BLOCK", 510);
            await m.WriteAsync("PANEL_SIZE_Y_BLOCK", 415);
            await m.WriteAsync("REQUEST_PANELSIZE_BLOCK", 3);
            await m.EventuallyAsync("REQUEST_PANELSIZE_BLOCK", 1, "크기 OK(1)");
            await l.WriteAsync("PANEL_SIZE_X_BLOCK", 510);
            await l.WriteAsync("PANEL_SIZE_Y_BLOCK", 415);
            await l.WriteAsync("REQUEST_PANELSIZE_BLOCK", 3);
            await l.EventuallyAsync("REQUEST_PANELSIZE_BLOCK", 1, "로더도 크기 OK(1)");
            await m.WriteAsync("THICKNESS_RESERVE_01_BLOCK", 12);
            await m.WriteAsync("REQUEST_THICKNESS_BLOCK", 3);
            await m.EventuallyAsync("REQUEST_THICKNESS_BLOCK", 1, "두께 OK(1)");
            await m.WriteAsync("PRODTHICK_LOADER_BLOCK", 10);
            await m.WriteAsync("REQUEST_PRODTHICK_BLOCK", 3);
            await m.EventuallyAsync("REQUEST_PRODTHICK_BLOCK", 2, "언로더 두께가 없으면 NG(2)");

            // EES 모드 바꾸기: 모드를 먼저 쓰고 0. 모르는 값은 2(거절)
            await u.WriteAsync("EES_MODE_CIM_BLOCK", 1);
            await u.WriteAsync("EES_MODE_CHG_REQUEST_BLOCK", 1);
            await u.EventuallyAsync("EES_MODE_CHG_REQUEST_BLOCK", 0, "모드를 바꿨다(0)");
            Assert.Equal(1, await u.ReadAsync("EES_MODE_BLOCK"));
            await u.WriteAsync("EES_MODE_CIM_BLOCK", 7);
            await u.WriteAsync("EES_MODE_CHG_REQUEST_BLOCK", 1);
            await u.EventuallyAsync("EES_MODE_CHG_REQUEST_BLOCK", 2, "모르는 모드는 거절(2)");
            Assert.Equal(1, await u.ReadAsync("EES_MODE_BLOCK"));

            // 언로더 호스트 명령(취소 9)과 예약 캐리어 취소
            await u.WriteAsync("HOST_CMD_TYPE_BLOCK", 9);
            await u.WriteAsync("HOST_CMD_REQUEST_BLOCK", 1);
            await u.EventuallyAsync("HOST_CMD_REQUEST_BLOCK", 0, "언로더 명령을 받았다(0)");
            Assert.True(Saw("UNLOADER", "host-command", "is_cancel", "true"));
            Assert.Equal(9, await u.ReadAsync("HOST_CMD_TYPE_BLOCK"));
            await u.WriteTextAsync("CANCEL_RESERVE_REQUEST_CARRIER_ID_BLOCK", "CST0102");
            await u.WriteAsync("CANCEL_RESERVE_CARRIER_REQUEST_BLOCK", 1);
            await u.EventuallyAsync("CANCEL_RESERVE_CARRIER_REQUEST_BLOCK", 0, "예약 취소를 받았다(0)");

            await l.EventuallyAsync("OPERATOR_CALL_EVENT_BLOCK", 0, "작업자 호출을 확인했다(0)");
            await u.EventuallyAsync("TERMINAL_EVENT_BLOCK", 0, "언로더 터미널 메시지를 확인했다(0)");

            // 설비가 먼저 내는 보고: 값을 늘리기만 한다(0으로 내리지 않는다).
            await RunAsync(main, "lot-start");
            await RunAsync(main, "lot-start");
            await RunAsync(main, "lot-end");
            Assert.Equal(new[] { "LOT-0002", "2", "LOT-0002", "1" },
                new[] { "START_LOT_ID_BLOCK", "REPORT_LOT_START_BLOCK", "END_LOT_ID_BLOCK", "REPORT_LOT_END_BLOCK" }.Select(b => Read(main, b)));
            await m.WriteTextAsync("PANEL_ID01_BLOCK", "PNL-0101");
            await Task.WhenAll(RunAsync(main, "zone-process"), RunAsync(main, "dv-report"), RunAsync(loader, "lot-call"), RunAsync(loader, "panel-place"),
                RunAsync(unloader, "carrier-complete"));
            Assert.Equal(new[] { "PNL-0101", "1", "PNL-0101", "1", "0" },
                new[] { "ZONE_START_PANEL_ID01_BLOCK", "REPORT_ZONE_START01_BLOCK", "ZONE_END_PANEL_ID01_BLOCK", "REPORT_ZONE_END01_BLOCK", "ZONE_PANEL_EXIST01_BLOCK" }.Select(b => Read(main, b)));
            Assert.Equal(new[] { "25.3,101.2,0.85", "1", "1" }, new[] { "DV_INFO_LIST_BLOCK", "REPORT_PANEL_DV_DATA_01_BLOCK", "REPORT_LOT_DV_DATA_BLOCK" }.Select(b => Read(main, b)));
            Assert.Equal("1", Read(loader, "REQUEST_LOT_CALL_SIGNAL_BLOCK"));
            Assert.Equal("2", Read(loader, "REPORT_L_PLACE_START_01_BLOCK"));
            Assert.Equal("1", Read(unloader, "UD_CARR_COMP_EVENT_01_BLOCK"));

            // 자재: 장착 → 클라이언트 결과 OK, 해제 → 결과 NG
            var kit = RunAsync(main, "material-event");
            await TestSupport.EventuallyAsync(() => Started("MAIN", "material-event", "result"), "결과를 기다리기 시작한다");
            Assert.Equal(new[] { "MAT-0001", "1", "1", "100", "1" },
                new[] { "MATERIAL_ID_01_BLOCK", "MATERIAL_TYPE_01_BLOCK", "MATERIAL_POSITION_01_BLOCK", "MATERIAL_PRODUCT_QTY_01_BLOCK", "MATERIAL_STATE_01_BLOCK" }.Select(b => Read(main, b)));
            await m.WriteAsync("MATERIAL_RESULT_CODE_01_BLOCK", 0);
            await m.WriteAsync("RESULT_MATERIAL_EVENT_01_BLOCK", 1);
            await kit;
            Assert.True(Saw("MAIN", "material-event", "passed", "out"));
            lock (events) events.Clear();
            var dekit = RunAsync(main, "material-event");
            await TestSupport.EventuallyAsync(() => Started("MAIN", "material-event", "result"), "해제 결과를 기다리기 시작한다");
            Assert.Equal("2", Read(main, "MATERIAL_STATE_01_BLOCK"));
            await m.WriteAsync("MATERIAL_RESULT_CODE_01_BLOCK", 1);
            await m.WriteAsync("RESULT_MATERIAL_EVENT_01_BLOCK", 2);
            await dekit;
            Assert.True(Saw("MAIN", "material-event", "failed", "out"));

            // 누를 때마다 바뀌는 것: 설비 상태 3 → 1 → 2 → 4 → 3, APC 버튼, 포트 고장·복구
            var states = new List<string>();
            for (var i = 0; i < 4; i++)
            {
                await RunAsync(main, "equipment-state");
                states.Add(Read(main, "EQUIPMENT_STATE_BLOCK"));
            }

            Assert.Equal(new[] { "1", "2", "4", "3" }, states);
            await RunAsync(main, "apc-button");
            Assert.Equal("1", Read(main, "APC_BUTTON_STATE_BLOCK"));
            await RunAsync(main, "apc-button");
            Assert.Equal("0", Read(main, "APC_BUTTON_STATE_BLOCK"));
            var ports = new List<string>();
            foreach (var eventType in new[] { 0, 0, 2, 2 })
            {
                await l.WriteAsync("PORT_EVENT_TYPE_01_BLOCK", eventType);
                await RunAsync(loader, "port-state");
                ports.Add(Read(loader, "PORT_AVAILABLE_STATE_01_BLOCK"));
            }

            Assert.Equal(new[] { "2", "0", "2", "1" }, ports); // 비어 있으면 0, 캐리어가 있으면(EVENT_TYPE 2) 1로 되돌린다

            // 설비 요청에 클라이언트가 0으로 답한다.
            lock (events) events.Clear();
            var resume = RunAsync(loader, "equipment-resume");
            var input = RunAsync(loader, "loader-input-resume");
            await l.EventuallyAsync("EQP_CMD_REQUEST_BLOCK", 1, "재개 요청(1)");
            await l.EventuallyAsync("LOADER_INPUT_RESUME_BLOCK", 1, "투입 재개(1)");
            await TestSupport.EventuallyAsync(() => Started("LOADER", "equipment-resume", "wait") && Started("LOADER", "loader-input-resume", "wait"), "답을 기다린다");
            Assert.Equal(6, await l.ReadAsync("EQP_CMD_TYPE_BLOCK"));
            await l.WriteAsync("EQP_CMD_REQUEST_BLOCK", 0);
            await l.WriteAsync("LOADER_INPUT_RESUME_BLOCK", 0);
            await Task.WhenAll(resume, input);
            Assert.True(Saw("LOADER", "equipment-resume", "accepted", "out"));
            Assert.True(Saw("LOADER", "loader-input-resume", "accepted", "out"));

            // 배출 예약: 클라이언트가 쓴 장수를 놓을 때마다 줄이고, 0이 되면 플래그를 내린다.
            await u.WriteAsync("PRODUCT_OUT_REV_COUNT_01_BLOCK", 2);
            await u.WriteAsync("CARRIER_OUT_REV_FLAG_01_BLOCK", 1);
            await RunAsync(unloader, "panel-output");
            Assert.Equal(new[] { "0", "0" }, new[] { "PRODUCT_OUT_REV_COUNT_01_BLOCK", "CARRIER_OUT_REV_FLAG_01_BLOCK" }.Select(b => Read(unloader, b)));
            Assert.True(Saw("UNLOADER", "panel-output", "all_out", "true"));
            await u.WriteAsync("PRODUCT_OUT_REV_COUNT_01_BLOCK", 3);
            await u.WriteAsync("CARRIER_OUT_REV_FLAG_01_BLOCK", 1);
            await RunAsync(unloader, "panel-output");
            Assert.Equal(new[] { "1", "1" }, new[] { "PRODUCT_OUT_REV_COUNT_01_BLOCK", "CARRIER_OUT_REV_FLAG_01_BLOCK" }.Select(b => Read(unloader, b)));
            Assert.True(Saw("UNLOADER", "panel-output", "still", "out"));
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
