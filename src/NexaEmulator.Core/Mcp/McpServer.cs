using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace NexaEmulator.Mcp
{
    /// <summary>도구 하나를 부른 결과. 글 하나로 돌려준다.</summary>
    public sealed class McpToolResult
    {
        public McpToolResult(string text, bool isError = false)
        {
            // StringBuilder.AppendLine은 \r\n을 붙인다. 모델에게는 \n 하나면 된다.
            Text = (text ?? throw new ArgumentNullException(nameof(text))).Replace("\r\n", "\n");
            IsError = isError;
        }

        public string Text { get; }

        /// <summary>도구가 할 일을 하지 못했다(인자·설정이 틀렸거나 장치를 띄우지 않았다). 모델이 고쳐서 다시 부른다.</summary>
        public bool IsError { get; }
    }

    /// <summary>모델이 부르는 도구 하나.</summary>
    public sealed class McpTool
    {
        public McpTool(string name, string title, string description, JsonObject inputSchema, bool readOnly, Func<JsonObject, CancellationToken, Task<McpToolResult>> call)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Title = title ?? throw new ArgumentNullException(nameof(title));
            Description = description ?? throw new ArgumentNullException(nameof(description));
            InputSchema = inputSchema ?? throw new ArgumentNullException(nameof(inputSchema));
            ReadOnly = readOnly;
            Call = call ?? throw new ArgumentNullException(nameof(call));
        }

        public string Name { get; }

        public string Title { get; }

        public string Description { get; }

        public JsonObject InputSchema { get; }

        /// <summary>장치 메모리·실행 상태를 바꾸지 않는다(MCP readOnlyHint).</summary>
        public bool ReadOnly { get; }

        public Func<JsonObject, CancellationToken, Task<McpToolResult>> Call { get; }
    }

    /// <summary>
    /// MCP(Model Context Protocol) 서버의 stdio 쪽. 한 줄에 JSON-RPC 메시지 하나를 읽고 쓴다.
    /// initialize, ping, tools/list, tools/call과 취소 알림만 받는다(도구만 내놓는다).
    /// 도구 호출은 따로 돌리므로 긴 호출(기대 시험 등) 중에도 ping과 취소를 받는다.
    /// </summary>
    public static class McpServer
    {
        public const string LatestProtocolVersion = "2025-06-18";

        public static IReadOnlyList<string> SupportedProtocolVersions { get; } = new[] { "2025-06-18", "2025-03-26", "2024-11-05" };

        internal const int ParseError = -32700;
        internal const int InvalidRequest = -32600;
        internal const int MethodNotFound = -32601;
        internal const int InvalidParams = -32602;

        /// <summary>끝낼 때 돌고 있는 도구 호출이 멈추기를 기다리는 시간.</summary>
        internal static readonly TimeSpan CloseWait = TimeSpan.FromSeconds(15);

        // 한글을 \uXXXX로 바꾸지 않는다(기록을 사람이 읽고, 줄도 짧다). 줄바꿈은 늘 \n으로 적히므로 한 메시지는 한 줄이다.
        private static readonly JsonSerializerOptions WriteOptions = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        /// <summary>
        /// 입력이 닫히거나 <paramref name="stop"/>이 취소될 때까지 돈다. 끝날 때 돌고 있는 도구 호출을 취소하고
        /// <see cref="CloseWait"/>까지 기다린다.
        /// </summary>
        public static async Task RunAsync(TextReader input, TextWriter output, string name, string version, string? instructions, IReadOnlyList<McpTool> tools, CancellationToken stop)
        {
            if (input is null) throw new ArgumentNullException(nameof(input));
            if (output is null) throw new ArgumentNullException(nameof(output));
            if (tools is null) throw new ArgumentNullException(nameof(tools));
            var session = new Session(output, name, version, instructions, tools);
            var stopped = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (stop.Register(() => stopped.TrySetResult(null)))
            {
                while (true)
                {
                    // ReadLineAsync는 취소를 받지 않는다. 멈추면 읽기를 버리고 나온다(프로세스가 곧 끝난다).
                    var read = input.ReadLineAsync();
                    if (await Task.WhenAny(read, stopped.Task).ConfigureAwait(false) != read) break;
                    var line = await read.ConfigureAwait(false);
                    if (line is null) break;
                    await session.HandleAsync(line).ConfigureAwait(false);
                }
            }

            await session.CloseAsync().ConfigureAwait(false);
        }

        internal static string Serialize(JsonNode node) => node.ToJsonString(WriteOptions);

        private sealed class Session
        {
            private readonly TextWriter _output;
            private readonly string _name;
            private readonly string _version;
            private readonly string? _instructions;
            private readonly IReadOnlyList<McpTool> _tools;
            private readonly SemaphoreSlim _writeGate = new SemaphoreSlim(1, 1);
            private readonly CancellationTokenSource _closing = new CancellationTokenSource();
            private readonly ConcurrentDictionary<string, CancellationTokenSource> _pending = new ConcurrentDictionary<string, CancellationTokenSource>(StringComparer.Ordinal);
            private readonly ConcurrentDictionary<Task, byte> _running = new ConcurrentDictionary<Task, byte>();

            public Session(TextWriter output, string name, string version, string? instructions, IReadOnlyList<McpTool> tools)
            {
                _output = output;
                _name = name;
                _version = version;
                _instructions = instructions;
                _tools = tools;
            }

            public async Task HandleAsync(string line)
            {
                if (string.IsNullOrWhiteSpace(line)) return;
                JsonNode? node;
                try
                {
                    node = JsonNode.Parse(line);
                }
                catch (JsonException ex)
                {
                    await SendErrorAsync(null, ParseError, "JSON을 읽지 못했다: " + ex.Message).ConfigureAwait(false);
                    return;
                }

                if (!(node is JsonObject message))
                {
                    await SendErrorAsync(null, InvalidRequest, "메시지는 JSON 객체 하나다(묶음은 받지 않는다).").ConfigureAwait(false);
                    return;
                }

                var method = Text(message["method"]);
                var id = message["id"];
                if (method is null) return; // 응답이다. 이 서버는 요청을 보내지 않으므로 기다리는 것이 없다.
                var parameters = message["params"] as JsonObject;
                if (id is null)
                {
                    Notified(method, parameters);
                    return;
                }

                switch (method)
                {
                    case "initialize":
                        await SendResultAsync(id, Initialize(parameters)).ConfigureAwait(false);
                        return;
                    case "ping":
                        await SendResultAsync(id, new JsonObject()).ConfigureAwait(false);
                        return;
                    case "tools/list":
                        await SendResultAsync(id, ListTools()).ConfigureAwait(false);
                        return;
                    case "tools/call":
                        await StartCallAsync(id, parameters).ConfigureAwait(false);
                        return;
                    default:
                        await SendErrorAsync(id, MethodNotFound, "모르는 메서드 '" + method + "'(initialize, ping, tools/list, tools/call만 받는다).").ConfigureAwait(false);
                        return;
                }
            }

            public async Task CloseAsync()
            {
                _closing.Cancel();
                var running = _running.Keys.ToArray();
                if (running.Length > 0) await Task.WhenAny(Task.WhenAll(running), Task.Delay(CloseWait)).ConfigureAwait(false);
            }

            private void Notified(string method, JsonObject? parameters)
            {
                // notifications/initialized 등 나머지는 할 일이 없다.
                if (method != "notifications/cancelled") return;
                var key = parameters?["requestId"]?.ToJsonString();
                if (key is null || !_pending.TryGetValue(key, out var cancel)) return;
                try
                {
                    cancel.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // 그사이 끝났다.
                }
            }

            private JsonObject Initialize(JsonObject? parameters)
            {
                // 클라이언트가 말한 판을 받으면 그대로, 아니면 가장 새 판으로 답한다(클라이언트가 고른다).
                var requested = Text(parameters?["protocolVersion"]);
                var result = new JsonObject
                {
                    ["protocolVersion"] = requested != null && SupportedProtocolVersions.Contains(requested) ? requested : LatestProtocolVersion,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                    ["serverInfo"] = new JsonObject { ["name"] = _name, ["version"] = _version },
                };
                if (_instructions != null) result["instructions"] = _instructions;
                return result;
            }

            private JsonObject ListTools()
            {
                var list = new JsonArray();
                foreach (var tool in _tools)
                {
                    list.Add(new JsonObject
                    {
                        ["name"] = tool.Name,
                        ["title"] = tool.Title,
                        ["description"] = tool.Description,
                        ["inputSchema"] = tool.InputSchema.DeepClone(),
                        ["annotations"] = new JsonObject
                        {
                            ["title"] = tool.Title,
                            ["readOnlyHint"] = tool.ReadOnly,
                            // 바꾸는 것은 에뮬레이터 메모리와 실행뿐이고, 밖으로 나가지 않는다.
                            ["destructiveHint"] = false,
                            ["openWorldHint"] = false,
                        },
                    });
                }

                return new JsonObject { ["tools"] = list };
            }

            private async Task StartCallAsync(JsonNode id, JsonObject? parameters)
            {
                var name = Text(parameters?["name"]);
                var tool = _tools.FirstOrDefault(t => t.Name == name);
                if (tool is null)
                {
                    await SendErrorAsync(id, InvalidParams, "모르는 도구 '" + name + "'. 있는 도구: " + string.Join(", ", _tools.Select(t => t.Name)) + ".").ConfigureAwait(false);
                    return;
                }

                if (parameters?["arguments"] != null && !(parameters["arguments"] is JsonObject))
                {
                    await SendErrorAsync(id, InvalidParams, "arguments는 JSON 객체다.").ConfigureAwait(false);
                    return;
                }

                var arguments = (JsonObject)(parameters?["arguments"]?.DeepClone() ?? new JsonObject());
                var key = id.ToJsonString();
                var cancel = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
                if (!_pending.TryAdd(key, cancel))
                {
                    cancel.Dispose();
                    await SendErrorAsync(id, InvalidRequest, "id " + key + "인 요청이 아직 돌고 있다.").ConfigureAwait(false);
                    return;
                }

                var replyId = id.DeepClone();
                var task = Task.Run(() => CallAsync(tool, arguments, replyId, key, cancel));
                _running.TryAdd(task, 0);
                _ = task.ContinueWith(t => _running.TryRemove(t, out _), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }

            private async Task CallAsync(McpTool tool, JsonObject arguments, JsonNode id, string key, CancellationTokenSource cancel)
            {
                McpToolResult result;
                try
                {
                    result = await tool.Call(arguments, cancel.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested)
                {
                    result = new McpToolResult("취소했다.", true);
                }
                catch (Exception ex)
                {
                    result = new McpToolResult(Describe(ex), true);
                }

                _pending.TryRemove(key, out _);
                var cancelled = cancel.IsCancellationRequested;
                cancel.Dispose();
                // 취소한 요청에는 답하지 않는다(MCP). 끝낼 때 취소한 것도 받을 쪽이 없다.
                if (cancelled) return;
                await SendResultAsync(id, new JsonObject
                {
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = result.Text }),
                    ["isError"] = result.IsError,
                }).ConfigureAwait(false);
            }

            private static string Describe(Exception ex)
            {
                // 인자·파일·상태가 틀린 것은 글만, 뜻밖의 것은 종류도 적는다(고칠 곳을 찾게).
                var expected = ex is ArgumentException || ex is FormatException || ex is InvalidDataException || ex is IOException ||
                               ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is KeyNotFoundException;
                return expected ? ex.Message : ex.GetType().Name + ": " + ex.Message;
            }

            private Task SendResultAsync(JsonNode id, JsonObject result) =>
                SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.Parent is null ? id : id.DeepClone(), ["result"] = result });

            private Task SendErrorAsync(JsonNode? id, int code, string message) =>
                SendAsync(new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = id is null ? null : id.DeepClone(),
                    ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
                });

            private async Task SendAsync(JsonObject message)
            {
                var text = Serialize(message);
                await _writeGate.WaitAsync().ConfigureAwait(false);
                try
                {
                    await _output.WriteLineAsync(text).ConfigureAwait(false);
                    await _output.FlushAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
                {
                    // 받는 쪽이 닫았다. 입력도 곧 닫힌다.
                }
                finally
                {
                    _writeGate.Release();
                }
            }

            private static string? Text(JsonNode? node) =>
                node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        }
    }
}
