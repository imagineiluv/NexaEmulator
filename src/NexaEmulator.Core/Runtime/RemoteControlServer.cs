using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaOps.Common;

namespace NexaEmulator.Runtime
{
    /// <summary>
    /// 127.0.0.1에서만 받는 작은 HTTP 서버(JSON). 스크립트·시험 도구가 태그를 읽고 쓰고, 워크플로우를 실행·정지하고,
    /// 통신 이상과 메모리 스냅숏을 다룬다. 받기·토큰·출처 검사는 <see cref="LocalJsonServer"/>가 한다.
    /// </summary>
    public sealed class RemoteControlServer : LocalJsonServer
    {
        internal static readonly TimeSpan RunWaitLimit = TimeSpan.FromMinutes(10);

        private static readonly string[] Endpoints =
        {
            "GET    /api/health                               (켜 둔 장치가 모두 떠 있으면 200, 아니면 503: 서비스 감시용)",
            "GET    /api/status",
            "GET    /api/devices/{장치}/tags",
            "GET    /api/devices/{장치}/tags/{태그}",
            "GET    /api/devices/{장치}/tags/{태그}/{항목}",
            "PUT    /api/devices/{장치}/tags/{태그}            {\"values\": {\"항목\": \"값\"}}  ?as=client면 클라이언트처럼 MC 일괄 쓰기로 보낸다(source: client 트리거가 걸린다)",
            "PUT    /api/devices/{장치}/tags/{태그}/{항목}     {\"value\": \"값\"}  ?as=client",
            "GET    /api/devices/{장치}/workflows",
            "POST   /api/devices/{장치}/workflows/{id}/run     ?wait=true면 끝날 때까지 기다린다",
            "POST   /api/devices/{장치}/workflows/{id}/pause",
            "POST   /api/devices/{장치}/workflows/{id}/resume",
            "GET    /api/devices/{장치}/faults",
            "PUT    /api/devices/{장치}/faults                 {\"scope\": \"all|reads|writes\", \"tag\", \"commands\": \"0401,1406\", \"delayMs\", \"response\": \"normal|errorEndCode|noResponse|corrupt|partial\", \"endCode\": \"C059\", \"count\", \"probability\", \"startAfterSeconds\", \"durationSeconds\", \"disconnectEverySeconds\"}",
            "DELETE /api/devices/{장치}/faults",
            "POST   /api/devices/{장치}/disconnect",
            "POST   /api/devices/{장치}/suspend",
            "POST   /api/devices/{장치}/resume",
            "GET    /api/devices/{장치}/snapshot",
            "PUT    /api/devices/{장치}/snapshot               (GET으로 받은 스냅숏 JSON)",
        };

        private readonly EmulatorHost _host;
        private readonly ConcurrentDictionary<PlcDevice, ClientWriter> _writers = new ConcurrentDictionary<PlcDevice, ClientWriter>();
        private readonly DateTimeOffset _startedAt = DateTimeOffset.Now;
        private readonly int _processId = System.Diagnostics.Process.GetCurrentProcess().Id;

        private RemoteControlServer(EmulatorHost host, TcpListener listener, string? token)
            : base(listener, token) => _host = host;

        /// <summary>127.0.0.1의 <paramref name="port"/>(0이면 빈 포트)에서 받기 시작한다. 포트를 못 열면 <see cref="SocketException"/>.</summary>
        public static RemoteControlServer Start(EmulatorHost host, int port, string? token = null)
        {
            if (host is null) throw new ArgumentNullException(nameof(host));
            var server = new RemoteControlServer(host, Listen(port), token);
            server.Begin();
            return server;
        }

        protected override void OnDispose()
        {
            foreach (var writer in _writers.Values) writer.Dispose();
            _writers.Clear();
        }

        // ── 경로 ──

        protected override async Task<Response> HandleAsync(Request request)
        {
            var segments = request.Path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
            if (segments.Length == 0 || segments[0] != "api") throw new RemoteException(404, "경로는 /api로 시작한다. GET /api가 목록을 보인다.");
            var method = request.Method;
            if (segments.Length == 1) return Only(method, "GET", Help);
            if (segments[1] == "status" && segments.Length == 2) return Only(method, "GET", Status);
            if (segments[1] == "health" && segments.Length == 2) return Only(method, "GET", Health);
            if (segments[1] != "devices") throw NotFound(request);
            if (segments.Length == 2) return Only(method, "GET", Status);

            var runtime = _host.Devices.FirstOrDefault(d => string.Equals(d.Name, segments[2], StringComparison.OrdinalIgnoreCase))
                          ?? throw new RemoteException(404, "장치 '" + segments[2] + "'가 없다. 있는 장치: " + string.Join(", ", _host.Devices.Select(d => d.Name)));
            var device = runtime.Device ?? throw new RemoteException(409, "장치 " + runtime.Name + "를 띄우지 못했다: " + runtime.Error);
            var rest = segments.Skip(3).ToArray();
            if (rest.Length == 0) return Only(method, "GET", () => Json(w => WriteDevice(w, runtime)));

            try
            {
                switch (rest[0])
                {
                    case "tags":
                        return await TagsAsync(method, request, device, rest).ConfigureAwait(false);
                    case "workflows":
                        return await WorkflowsAsync(method, request, runtime, rest).ConfigureAwait(false);
                    case "faults" when rest.Length == 1:
                        return Faults(method, request, device);
                    case "disconnect" when rest.Length == 1:
                        return Only(method, "POST", () =>
                        {
                            var count = device.ConnectedClientCount;
                            device.DisconnectClients();
                            Act(device.Name, "클라이언트 연결 " + count + "개를 끊었다.");
                            return Json(w => w.WriteNumber("disconnected", count));
                        });
                    case "suspend" when rest.Length == 1:
                        return Only(method, "POST", () =>
                        {
                            device.Suspend();
                            Act(device.Name, "연결을 끊고 새 접속을 막았다.");
                            return Json(w => WriteDeviceFields(w, runtime));
                        });
                    case "resume" when rest.Length == 1:
                        return Only(method, "POST", () =>
                        {
                            device.Resume();
                            Act(device.Name, "다시 받기 시작했다.");
                            return Json(w => WriteDeviceFields(w, runtime));
                        });
                    case "snapshot" when rest.Length == 1:
                        return Snapshot(method, request, device);
                }
            }
            catch (KeyNotFoundException ex)
            {
                throw new RemoteException(404, ex.Message);
            }
            catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is ArgumentException || ex is InvalidDataException || ex is JsonException)
            {
                throw new RemoteException(400, ex.Message);
            }

            throw NotFound(request);
        }

        private Response Help() => Json(w =>
        {
            w.WriteString("product", EmulatorProduct.Line);
            w.WriteString("note", "127.0.0.1에서만 받는다. " + (RequiresToken ? "모든 요청에 토큰이 있어야 한다(Authorization: Bearer 토큰)" : "인증은 없다") + ". 본문은 JSON(Content-Type: application/json). 경로의 이름은 URL 인코딩한다.");
            w.WriteStartArray("endpoints");
            foreach (var endpoint in Endpoints) w.WriteStringValue(endpoint);
            w.WriteEndArray();
        });

        private Response Status() => Json(w =>
        {
            w.WriteString("version", BuildInfo.Display);
            w.WriteStartArray("devices");
            foreach (var runtime in _host.Devices)
            {
                w.WriteStartObject();
                WriteDeviceFields(w, runtime);
                w.WriteEndObject();
            }

            w.WriteEndArray();
        });

        /// <summary>
        /// 감시용 상태: 켜 둔 장치가 모두 떠 있으면 200 "ok", 띄우지 못한 장치가 있으면 503 "degraded".
        /// 사용자가 받지 않기로 멈춘 장치(suspend)는 세기만 하고 503으로 보지 않는다.
        /// </summary>
        private Response Health()
        {
            var enabled = _host.Devices.Where(d => d.Settings.Enabled).ToList();
            var failed = enabled.Where(d => d.Device is null).ToList();
            var suspended = enabled.Count(d => d.Device != null && !d.Device.IsListening);
            var clients = enabled.Sum(d => d.Device?.ConnectedClientCount ?? 0);
            var body = JsonBytes(w =>
            {
                w.WriteString("status", failed.Count == 0 ? "ok" : "degraded");
                w.WriteString("version", BuildInfo.Display);
                w.WriteNumber("uptimeSeconds", Math.Round((DateTimeOffset.Now - _startedAt).TotalSeconds, 1));
                w.WriteNumber("processId", _processId);
                w.WriteNumber("devices", enabled.Count);
                w.WriteNumber("running", enabled.Count - failed.Count);
                w.WriteNumber("suspended", suspended);
                w.WriteNumber("clients", clients);
                w.WriteStartArray("failed");
                foreach (var runtime in failed)
                {
                    w.WriteStartObject();
                    w.WriteString("name", runtime.Name);
                    w.WriteString("error", runtime.Error);
                    w.WriteEndObject();
                }

                w.WriteEndArray();
            });
            return new Response(failed.Count == 0 ? 200 : 503, body);
        }

        private static void WriteDevice(Utf8JsonWriter w, DeviceRuntime runtime) => WriteDeviceFields(w, runtime);

        private static void WriteDeviceFields(Utf8JsonWriter w, DeviceRuntime runtime)
        {
            var device = runtime.Device;
            w.WriteString("name", runtime.Name);
            w.WriteBoolean("running", device != null);
            if (runtime.Error != null) w.WriteString("error", runtime.Error);
            if (device is null) return;
            w.WriteBoolean("listening", device.IsListening);
            w.WriteString("endpoint", device.LocalEndPoint?.ToString());
            w.WriteNumber("clients", device.ConnectedClientCount);
            var faults = device.Faults;
            w.WriteStartObject("faults");
            w.WriteBoolean("active", faults.IsActive);
            w.WriteString("text", faults.Describe());
            w.WriteEndObject();
            w.WriteNumber("blocks", device.Catalog.Blocks.Count);
            w.WriteNumber("workflows", runtime.Engine?.Workflows.Count ?? 0);
            w.WriteNumber("runningWorkflows", runtime.Engine?.RunningCount ?? 0);
        }

        // ── 태그 ──

        private async Task<Response> TagsAsync(string method, Request request, PlcDevice device, string[] rest)
        {
            if (rest.Length == 1)
            {
                return Only(method, "GET", () => Json(w =>
                {
                    w.WriteStartArray("tags");
                    foreach (var entry in TagListEntry.Capture(device))
                    {
                        w.WriteStartObject();
                        w.WriteString("block", entry.Block);
                        w.WriteString("item", entry.Item);
                        w.WriteString("address", entry.Address);
                        w.WriteString("representation", entry.Representation);
                        w.WriteString("value", entry.Value);
                        if (entry.IoNames.Length > 0) w.WriteString("ioNames", entry.IoNames);
                        w.WriteEndObject();
                    }

                    w.WriteEndArray();
                }));
            }

            var block = device.RequireBlock(rest[1]);
            if (rest.Length == 2)
            {
                switch (method)
                {
                    case "GET":
                        return Json(w => WriteBlock(w, device, rest[1], block));
                    case "PUT":
                        var asClient = AsClient(request);
                        List<KeyValuePair<PlcItem, string>> items;
                        using (var body = Body(request))
                        {
                            var values = Property(body.RootElement, "values", JsonValueKind.Object);
                            items = values.EnumerateObject().Select(p => new KeyValuePair<PlcItem, string>(PlcDevice.RequireItem(block, p.Name), Text(p.Value, "values." + p.Name))).ToList();
                        }

                        if (items.Count == 0) throw new RemoteException(400, "values에 쓸 항목이 없다.");
                        if (asClient) await WriteAsClientAsync(device, block, items).ConfigureAwait(false);
                        else device.WriteItems(block, items);
                        Act(device.Name, "태그 " + rest[1] + "에 " + (asClient ? "클라이언트로 " : string.Empty) + "썼다: " + string.Join(", ", items.Select(i => i.Key.Name + "=" + i.Value)));
                        return Json(w => WriteBlock(w, device, rest[1], block));
                    default:
                        throw new RemoteException(405, "이 경로는 GET, PUT만 받는다.");
                }
            }

            if (rest.Length != 3) throw NotFound(request);
            var item = PlcDevice.RequireItem(block, rest[2]);
            switch (method)
            {
                case "GET":
                    break;
                case "PUT":
                    var asClient = AsClient(request);
                    string value;
                    using (var body = Body(request)) value = Text(Property(body.RootElement, "value", null), "value");
                    if (asClient) await WriteAsClientAsync(device, block, new[] { new KeyValuePair<PlcItem, string>(item, value) }).ConfigureAwait(false);
                    else device.WriteItem(block, item, value);
                    Act(device.Name, "태그 " + rest[1] + "." + item.Name + "에 " + (asClient ? "클라이언트로 " : string.Empty) + "썼다: " + value);
                    break;
                default:
                    throw new RemoteException(405, "이 경로는 GET, PUT만 받는다.");
            }

            return Json(w =>
            {
                w.WriteString("tag", rest[1]);
                w.WriteString("block", block.Name);
                w.WriteString("item", item.Name);
                w.WriteString("value", device.ReadItem(block, item));
            });
        }

        /// <summary>?as=client면 클라이언트 쓰기, 없거나 ?as=emulator면 에뮬레이터 쓰기.</summary>
        private static bool AsClient(Request request)
        {
            if (!request.Query.TryGetValue("as", out var source)) return false;
            switch (source.Trim().ToLowerInvariant())
            {
                case "client": return true;
                case "emulator":
                case "": return false;
                default: throw new RemoteException(400, "as는 client(클라이언트처럼 MC 프레임으로 쓴다)나 emulator(기본)다: '" + source + "'");
            }
        }

        /// <summary>장치가 받는 포트로 MC 일괄 쓰기를 보낸다. 받지 않기 중이면 409, 보내지 못했거나 거절되면 502.</summary>
        private async Task WriteAsClientAsync(PlcDevice device, PlcBlock block, IReadOnlyList<KeyValuePair<PlcItem, string>> items)
        {
            if (!device.IsListening) throw new RemoteException(409, "장치 " + device.Name + "가 접속을 받지 않아 클라이언트로 쓸 수 없다(POST resume으로 다시 받는다).");
            try
            {
                await ClientWriterOf(device).WriteItemsAsync(block, items, Stopping).ConfigureAwait(false);
            }
            catch (ClientWriteException ex)
            {
                throw new RemoteException(502, ex.Message);
            }
        }

        private ClientWriter ClientWriterOf(PlcDevice device)
        {
            // 다시 띄운 장치는 새 PlcDevice다. 없어진 장치의 연결은 닫는다.
            foreach (var gone in _writers.Keys.Where(d => !_host.Devices.Any(r => r.Device == d)).ToList())
                if (_writers.TryRemove(gone, out var old)) old.Dispose();
            return _writers.GetOrAdd(device, d => new ClientWriter(d));
        }

        private static void WriteBlock(Utf8JsonWriter w, PlcDevice device, string tag, PlcBlock block)
        {
            w.WriteString("tag", tag);
            w.WriteString("block", block.Name);
            w.WriteString("address", block.Address);
            w.WriteStartObject("values");
            foreach (var item in block.Items) w.WriteString(item.Name, device.ReadItem(block, item));
            w.WriteEndObject();
        }

        // ── 워크플로우 ──

        private async Task<Response> WorkflowsAsync(string method, Request request, DeviceRuntime runtime, string[] rest)
        {
            var engine = runtime.Engine ?? throw new RemoteException(409, "장치 " + runtime.Name + "에 워크플로우 엔진이 없다.");
            if (rest.Length == 1)
            {
                return Only(method, "GET", () => Json(w =>
                {
                    w.WriteStartArray("workflows");
                    foreach (var entry in engine.Workflows) WriteWorkflow(w, entry);
                    w.WriteEndArray();
                }));
            }

            var key = rest[1];
            var found = engine.Workflows.FirstOrDefault(w => string.Equals(w.Id, key, StringComparison.OrdinalIgnoreCase))
                        ?? engine.Workflows.FirstOrDefault(w => string.Equals(w.Name, key, StringComparison.OrdinalIgnoreCase))
                        ?? throw new RemoteException(404, "장치 " + runtime.Name + "에 워크플로우 '" + key + "'가 없다(id나 이름).");
            if (rest.Length == 2) return Only(method, "GET", () => Json(w => WriteWorkflowFields(w, found)));
            if (rest.Length != 3) throw NotFound(request);
            if (method != "POST") throw new RemoteException(405, "이 경로는 POST만 받는다.");
            switch (rest[2])
            {
                case "run":
                    if (!found.IsRunnable) throw new RemoteException(409, "워크플로우 " + found.Name + ": 컴파일 오류가 있다. " + string.Join(" / ", found.Errors));
                    var run = engine.RunAsync(found, "원격 실행");
                    Act(runtime.Name, "워크플로우 실행: " + found.Name);
                    if (!(request.Query.TryGetValue("wait", out var wait) && (wait == "true" || wait == "1")))
                    {
                        _ = run.ContinueWith(t => AppLog.HandlerFailed("원격 실행 " + found.Name, t.Exception!.GetBaseException()),
                            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                        return new Response(202, JsonBytes(w =>
                        {
                            w.WriteString("workflow", found.Id);
                            w.WriteBoolean("accepted", true);
                        }));
                    }

                    var finished = await Task.WhenAny(run, Task.Delay(RunWaitLimit)).ConfigureAwait(false);
                    if (finished != run) throw new RemoteException(409, "워크플로우 " + found.Name + ": " + RunWaitLimit.TotalMinutes + "분 안에 끝나지 않았다(계속 돈다).");
                    var summary = await run.ConfigureAwait(false);
                    if (summary is null) throw new RemoteException(409, "워크플로우 " + found.Name + ": 이미 돌고 있어 지금 실행하지 않았다(트리거 설정에 따라 끝난 뒤 이어서 실행한다).");
                    return Json(w =>
                    {
                        w.WriteString("workflow", found.Id);
                        w.WriteNumber("runId", summary.RunId);
                        w.WriteString("status", summary.Status.ToString());
                        if (summary.Fault != null) w.WriteString("fault", summary.Fault);
                    });
                case "pause":
                    engine.Pause(found.FilePath);
                    Act(runtime.Name, "워크플로우 정지: " + found.Name);
                    return Json(w => WriteWorkflowFields(w, found));
                case "resume":
                    engine.Resume(found.FilePath);
                    Act(runtime.Name, "워크플로우 재개: " + found.Name);
                    return Json(w => WriteWorkflowFields(w, found));
                default:
                    throw NotFound(request);
            }
        }

        private static void WriteWorkflow(Utf8JsonWriter w, WorkflowEntry entry)
        {
            w.WriteStartObject();
            WriteWorkflowFields(w, entry);
            w.WriteEndObject();
        }

        private static void WriteWorkflowFields(Utf8JsonWriter w, WorkflowEntry entry)
        {
            w.WriteString("id", entry.Id);
            w.WriteString("name", entry.Name);
            w.WriteString("file", Path.GetFileName(entry.FilePath));
            w.WriteString("trigger", entry.Trigger.Describe());
            w.WriteBoolean("runnable", entry.IsRunnable);
            w.WriteBoolean("running", entry.IsRunning);
            w.WriteBoolean("paused", entry.IsPaused);
            if (entry.Errors.Count > 0)
            {
                w.WriteStartArray("errors");
                foreach (var error in entry.Errors) w.WriteStringValue(error);
                w.WriteEndArray();
            }
        }

        // ── 통신 이상 ──

        private Response Faults(string method, Request request, PlcDevice device)
        {
            switch (method)
            {
                case "GET":
                    break;
                case "PUT":
                    using (var body = Body(request))
                    {
                        var faults = ReadFaults(body.RootElement);
                        device.SetFaults(faults);
                        var applied = device.Faults;
                        Act(device.Name, applied.IsActive ? "통신 이상을 켰다: " + applied.Describe() : "통신 이상을 모두 껐다.", faultsChanged: true);
                    }

                    break;
                case "DELETE":
                    device.SetFaults(new CommFaults());
                    Act(device.Name, "통신 이상을 모두 껐다.", faultsChanged: true);
                    break;
                default:
                    throw new RemoteException(405, "이 경로는 GET, PUT, DELETE만 받는다.");
            }

            var now = device.Faults;
            return Json(w =>
            {
                w.WriteBoolean("active", now.IsActive);
                w.WriteString("text", now.Describe());
                w.WriteString("scope", Camel(now.Scope.ToString()));
                if (now.Tag != null) w.WriteString("tag", now.Tag);
                w.WriteNumber("delayMs", now.DelayMs);
                w.WriteString("response", Camel(now.Response.ToString()));
                w.WriteString("endCode", now.EndCode.ToString("X4", CultureInfo.InvariantCulture));
                w.WriteNumber("count", now.Count);
                w.WriteNumber("disconnectEverySeconds", now.DisconnectEverySeconds);
                if (now.Commands != null) w.WriteString("commands", now.Commands);
                w.WriteNumber("probability", now.Probability);
                w.WriteNumber("startAfterSeconds", now.StartAfterSeconds);
                w.WriteNumber("durationSeconds", now.DurationSeconds);
            });
        }

        private static CommFaults ReadFaults(JsonElement root)
        {
            if (root.ValueKind != JsonValueKind.Object) throw new RemoteException(400, "본문은 JSON 객체다.");
            var faults = new CommFaults();
            foreach (var property in root.EnumerateObject())
            {
                switch (property.Name)
                {
                    case "scope":
                        faults.Scope = ParseEnum<FaultScope>(Text(property.Value, "scope"), "scope", "all, reads, writes");
                        break;
                    case "tag":
                        faults.Tag = property.Value.ValueKind == JsonValueKind.Null ? null : Text(property.Value, "tag");
                        break;
                    case "delayMs":
                        faults.DelayMs = Number(property.Value, "delayMs");
                        break;
                    case "response":
                        faults.Response = ParseEnum<FaultResponse>(Text(property.Value, "response"), "response", "normal, errorEndCode, noResponse, corrupt, partial");
                        break;
                    case "endCode":
                        if (!CommFaults.TryParseEndCode(Text(property.Value, "endCode"), out var code)) throw new RemoteException(400, "endCode는 C059 같은 16진수다.");
                        faults.EndCode = code;
                        break;
                    case "count":
                        faults.Count = Number(property.Value, "count");
                        break;
                    case "disconnectEverySeconds":
                        faults.DisconnectEverySeconds = Number(property.Value, "disconnectEverySeconds");
                        break;
                    case "commands":
                        faults.Commands = property.Value.ValueKind == JsonValueKind.Null ? null : Text(property.Value, "commands");
                        break;
                    case "probability":
                        faults.Probability = Number(property.Value, "probability");
                        break;
                    case "startAfterSeconds":
                        faults.StartAfterSeconds = Number(property.Value, "startAfterSeconds");
                        break;
                    case "durationSeconds":
                        faults.DurationSeconds = Number(property.Value, "durationSeconds");
                        break;
                    case "active":
                    case "text":
                        break; // GET으로 받은 것을 그대로 다시 보내도 되게
                    default:
                        throw new RemoteException(400, "모르는 키 '" + property.Name + "'다. scope, tag, commands, delayMs, response, endCode, count, probability, startAfterSeconds, durationSeconds, disconnectEverySeconds를 쓴다.");
                }
            }

            return faults;
        }

        private static T ParseEnum<T>(string text, string what, string allowed) where T : struct =>
            Enum.TryParse<T>(text, true, out var value) && Enum.IsDefined(typeof(T), value)
                ? value
                : throw new RemoteException(400, what + " '" + text + "'는 " + allowed + " 중 하나다.");

        private static string Camel(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name.Substring(1);

        // ── 스냅숏 ──

        private Response Snapshot(string method, Request request, PlcDevice device)
        {
            switch (method)
            {
                case "GET":
                    return new Response(200, Utf8.GetBytes(MemorySnapshot.Capture(device).ToJson()));
                case "PUT":
                    var snapshot = MemorySnapshot.Parse(Utf8.GetString(request.Body));
                    var warnings = snapshot.Check(device.Catalog);
                    var report = snapshot.Apply(device);
                    Act(device.Name, "메모리 스냅숏에서 블록 " + report.Written.Count + "개를 썼다" + (report.Problems.Count > 0 ? "(건너뜀 " + report.Problems.Count + "개)." : "."));
                    return Json(w =>
                    {
                        w.WriteStartArray("written");
                        foreach (var name in report.Written) w.WriteStringValue(name);
                        w.WriteEndArray();
                        w.WriteStartArray("problems");
                        foreach (var problem in report.Problems) w.WriteStringValue(problem);
                        w.WriteEndArray();
                        w.WriteStartArray("warnings");
                        foreach (var warning in warnings) w.WriteStringValue(warning);
                        w.WriteEndArray();
                    });
                default:
                    throw new RemoteException(405, "이 경로는 GET, PUT만 받는다.");
            }
        }
    }
}
