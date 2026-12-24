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

namespace NexaEmulator.Runtime
{
    /// <summary>원격 제어로 상태를 바꿨다(태그 쓰기, 워크플로우 실행·정지, 통신 이상, 스냅숏 등).</summary>
    public sealed class RemoteActionEventArgs : EventArgs
    {
        public RemoteActionEventArgs(string? device, string text, bool faultsChanged)
        {
            Device = device;
            Text = text;
            FaultsChanged = faultsChanged;
            Timestamp = DateTimeOffset.Now;
        }

        /// <summary>장치 이름(장치와 상관없는 일이면 null).</summary>
        public string? Device { get; }

        public string Text { get; }

        /// <summary>통신 이상을 바꿨다(화면이 통신 이상 카드를 다시 그린다).</summary>
        public bool FaultsChanged { get; }

        public DateTimeOffset Timestamp { get; }
    }

    /// <summary>원격 제어 요청 하나를 처리했다(또는 거절했다). 누가 무엇을 바꿨는지 남기는 데 쓴다. 본문과 토큰은 넣지 않는다.</summary>
    public sealed class RemoteRequestEventArgs : EventArgs
    {
        public RemoteRequestEventArgs(string from, string method, string path, int status, string? detail)
        {
            From = from;
            Method = method;
            Path = path;
            Status = status;
            Detail = detail;
            Timestamp = DateTimeOffset.Now;
        }

        /// <summary>보낸 곳(IP:포트).</summary>
        public string From { get; }

        public string Method { get; }

        public string Path { get; }

        /// <summary>돌려준 HTTP 상태.</summary>
        public int Status { get; }

        /// <summary>바꾼 것, 또는 실패한 이유.</summary>
        public string? Detail { get; }

        public DateTimeOffset Timestamp { get; }

        /// <summary>감사 기록에 남길 요청: 상태를 바꾸는 요청(GET이 아닌 것)과 거절한 요청(401, 403).</summary>
        public bool IsAudited => Method != "GET" || Status == 401 || Status == 403;
    }

    /// <summary>
    /// 127.0.0.1에서만 받는 작은 HTTP 서버(JSON). 토큰을 정하면 모든 요청에 토큰이 있어야 한다. 스크립트·시험 도구가 태그를 읽고 쓰고, 워크플로우를 실행·정지하고,
    /// 통신 이상과 메모리 스냅숏을 다룬다. http.sys(HttpListener)를 쓰지 않아 관리자 권한·URL 예약이 필요 없다.
    /// 브라우저가 다른 사이트에서 보낸 요청(Origin 헤더, 다른 Host, JSON이 아닌 본문)은 거절한다.
    /// </summary>
    public sealed class RemoteControlServer : IDisposable
    {
        internal const int MaxHeaderBytes = 16 * 1024;
        internal const int MaxBodyBytes = 8 * 1024 * 1024;
        internal static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);
        internal const string TokenHeader = "X-Api-Token";
        internal static readonly TimeSpan RunWaitLimit = TimeSpan.FromMinutes(10);

        private static readonly JsonWriterOptions WriterOptions = new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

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
            "GET    /api/secs                                  (설정의 secs: 연결. 콘솔 모드에서만 띄운다)",
            "GET    /api/secs/{연결}",
            "GET    /api/secs/{연결}/definitions               (SMD의 메시지 정의: 보낼 때 쓰는 이름)",
            "GET    /api/secs/{연결}/messages                  ?since=번호 뒤의 것부터, ?max=개수(기본 50, 1~500). 끝의 next를 다음 since로 쓴다",
            "POST   /api/secs/{연결}/send                      {\"message\": \"SMD의 이름\"} 또는 {\"stream\": 6, \"function\": 11, \"wait\": true}. \"body\": \"<L [2] <A 'LOT'> <U4 1>>\"를 주면 본문을 그것으로 바꾼다. 요청(W)이면 답을 기다려 reply로 돌려준다",
        };

        private readonly EmulatorHost _host;
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private readonly ConcurrentDictionary<TcpClient, byte> _clients = new ConcurrentDictionary<TcpClient, byte>();
        private readonly ConcurrentDictionary<PlcDevice, ClientWriter> _writers = new ConcurrentDictionary<PlcDevice, ClientWriter>();
        private readonly DateTimeOffset _startedAt = DateTimeOffset.Now;
        private readonly int _processId = System.Diagnostics.Process.GetCurrentProcess().Id;
        private readonly byte[]? _token;

        // 지금 처리하는 요청. 핸들러가 바꾼 것(Act)을 그 요청의 기록에 붙인다.
        private readonly AsyncLocal<Request?> _current = new AsyncLocal<Request?>();
        private DateTimeOffset _busyWarnedAt = DateTimeOffset.MinValue;
        private int _disposed;

        private RemoteControlServer(EmulatorHost host, TcpListener listener, string? token)
        {
            _token = token is null ? null : Encoding.UTF8.GetBytes(token);
            _host = host;
            _listener = listener;
            LocalEndPoint = (IPEndPoint)listener.LocalEndpoint;
        }

        /// <summary>상태를 바꾸는 요청을 처리했다. 요청 스레드에서 불린다.</summary>
        public event EventHandler<RemoteActionEventArgs>? Acted;

        /// <summary>요청 하나에 답할 값을 정했다. 요청 스레드에서 불린다.</summary>
        public event EventHandler<RemoteRequestEventArgs>? Handled;

        /// <summary>요청에 토큰이 있어야 한다.</summary>
        public bool RequiresToken => _token != null;

        /// <summary>한 번에 받는 연결 수. 넘으면 새 연결을 바로 닫는다.</summary>
        internal int MaxConnections { get; set; } = 64;

        /// <summary>응답을 다 보낼 때까지 기다리는 시간. 상대가 읽지 않으면 닫는다.</summary>
        internal TimeSpan WriteTimeout { get; set; } = TimeSpan.FromSeconds(10);

        internal int ConnectionCount => _clients.Count;

        /// <summary>콘솔·화면에 보이는 한 줄.</summary>
        public string Description => "원격 제어 " + BaseUrl + " (127.0.0.1만, " + (RequiresToken ? "토큰 필요)" : "인증 없음)");

        public IPEndPoint LocalEndPoint { get; }

        /// <summary>예: http://127.0.0.1:8790/api</summary>
        public string BaseUrl => "http://127.0.0.1:" + LocalEndPoint.Port.ToString(CultureInfo.InvariantCulture) + "/api";

        /// <summary>127.0.0.1의 <paramref name="port"/>(0이면 빈 포트)에서 받기 시작한다. 포트를 못 열면 <see cref="SocketException"/>.</summary>
        public static RemoteControlServer Start(EmulatorHost host, int port, string? token = null)
        {
            if (host is null) throw new ArgumentNullException(nameof(host));
            var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            var server = new RemoteControlServer(host, listener, token);
            _ = Task.Run(server.AcceptLoopAsync);
            return server;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _stop.Cancel();
            try
            {
                _listener.Stop();
            }
            catch (SocketException)
            {
            }

            foreach (var client in _clients.Keys) client.Close();
            foreach (var writer in _writers.Values) writer.Dispose();
            _writers.Clear();
        }

        private async Task AcceptLoopAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is ObjectDisposedException || ex is SocketException || ex is InvalidOperationException)
                {
                    if (_stop.IsCancellationRequested) return;
                    EmulatorLog.Warning("원격 제어", "접속을 받지 못했다: " + ex.Message);
                    // 같은 오류가 이어질 때 기록을 채우며 헛돌지 않게 쉰다.
                    await Task.Delay(200).ConfigureAwait(false);
                    continue;
                }

                if (_clients.Count >= MaxConnections)
                {
                    client.Close();
                    if (DateTimeOffset.Now - _busyWarnedAt > TimeSpan.FromMinutes(1))
                    {
                        _busyWarnedAt = DateTimeOffset.Now;
                        EmulatorLog.Warning("원격 제어", "연결이 " + MaxConnections + "개라 새 연결을 닫았다.");
                    }

                    continue;
                }

                _clients[client] = 0;
                _ = Task.Run(() => ServeAsync(client));
            }
        }

        private async Task ServeAsync(TcpClient client)
        {
            try
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                var from = client.Client.RemoteEndPoint?.ToString() ?? "-";
                Request? request;
                using (var timeout = new CancellationTokenSource(ReadTimeout))
                using (timeout.Token.Register(() => client.Close()))
                {
                    try
                    {
                        request = await ReadRequestAsync(stream).ConfigureAwait(false);
                    }
                    catch (RemoteException ex)
                    {
                        await RespondAsync(client, stream, Error(ex.Status, ex.Message)).ConfigureAwait(false);
                        return;
                    }
                }

                if (request is null) return;
                Response response;
                string? problem = null;
                _current.Value = request;
                try
                {
                    CheckRequest(request);
                    response = await HandleAsync(request).ConfigureAwait(false);
                }
                catch (RemoteException ex)
                {
                    problem = ex.Message;
                    response = Error(ex.Status, ex.Message);
                }
                catch (Exception ex)
                {
                    problem = ex.GetType().Name + ": " + ex.Message;
                    EmulatorLog.HandlerFailed("원격 제어 " + request.Method + " " + request.Path, ex);
                    response = Error(500, ex.GetType().Name + ": " + ex.Message);
                }

                Report(new RemoteRequestEventArgs(from, request.Method, request.Path, response.Status,
                    string.Join(" / ", request.Acts.Concat(problem is null ? Array.Empty<string>() : new[] { problem }))));
                await RespondAsync(client, stream, response).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is SocketException || ex is InvalidOperationException)
            {
                // 상대가 끊었거나 시간이 지나 닫았다.
            }
            finally
            {
                _clients.TryRemove(client, out _);
                client.Close();
            }
        }

        private async Task RespondAsync(TcpClient client, Stream stream, Response response)
        {
            using var timeout = new CancellationTokenSource(WriteTimeout);
            using (timeout.Token.Register(() => client.Close()))
            {
                await WriteAsync(stream, response).ConfigureAwait(false);
            }

            await CloseGracefullyAsync(client, stream).ConfigureAwait(false);
        }

        private void Report(RemoteRequestEventArgs e)
        {
            try
            {
                Handled?.Invoke(this, e);
            }
            catch (Exception ex)
            {
                EmulatorLog.HandlerFailed("원격 제어 기록", ex);
            }
        }

        // ── HTTP ──

        private sealed class Request
        {
            public string Method = string.Empty;
            public string Path = string.Empty;
            public Dictionary<string, string> Query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public byte[] Body = Array.Empty<byte>();

            /// <summary>이 요청이 바꾼 것(<see cref="Act"/>).</summary>
            public readonly List<string> Acts = new List<string>();
        }

        private sealed class Response
        {
            public Response(int status, byte[] body)
            {
                Status = status;
                Body = body;
            }

            public int Status { get; }

            public byte[] Body { get; }
        }

        private sealed class RemoteException : Exception
        {
            public RemoteException(int status, string message)
                : base(message) => Status = status;

            public int Status { get; }
        }

        /// <summary>요청 하나를 읽는다. 아무것도 보내지 않고 닫았으면 null.</summary>
        private async Task<Request?> ReadRequestAsync(Stream stream)
        {
            var buffer = new byte[4096];
            var head = new MemoryStream();
            var headerEnd = -1;
            while (headerEnd < 0)
            {
                var read = await stream.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                if (read == 0)
                {
                    if (head.Length == 0) return null;
                    throw new RemoteException(400, "요청 머리가 끝나기 전에 닫혔다.");
                }

                head.Write(buffer, 0, read);
                headerEnd = IndexOfBlankLine(head.GetBuffer(), (int)head.Length);
                if (headerEnd < 0 && head.Length > MaxHeaderBytes) throw new RemoteException(431, "요청 머리가 너무 길다.");
            }

            var all = head.ToArray();
            var lines = Encoding.ASCII.GetString(all, 0, headerEnd).Split(new[] { "\r\n" }, StringSplitOptions.None);
            var first = lines[0].Split(' ');
            if (first.Length != 3 || !first[2].StartsWith("HTTP/1.", StringComparison.Ordinal)) throw new RemoteException(400, "요청 줄을 읽지 못했다.");
            var request = new Request { Method = first[0].ToUpperInvariant() };
            var target = first[1];
            var question = target.IndexOf('?');
            request.Path = question < 0 ? target : target.Substring(0, question);
            if (question >= 0)
            {
                foreach (var pair in target.Substring(question + 1).Split(new[] { '&' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var equals = pair.IndexOf('=');
                    var key = Uri.UnescapeDataString((equals < 0 ? pair : pair.Substring(0, equals)).Replace('+', ' '));
                    request.Query[key] = equals < 0 ? "true" : Uri.UnescapeDataString(pair.Substring(equals + 1).Replace('+', ' '));
                }
            }

            foreach (var line in lines.Skip(1))
            {
                var colon = line.IndexOf(':');
                if (colon <= 0) continue;
                request.Headers[line.Substring(0, colon).Trim()] = line.Substring(colon + 1).Trim();
            }

            if (request.Headers.TryGetValue("Transfer-Encoding", out var encoding) && encoding.Length > 0)
                throw new RemoteException(411, "Transfer-Encoding은 받지 않는다. Content-Length를 준다.");
            var length = 0;
            if (request.Headers.TryGetValue("Content-Length", out var lengthText) &&
                (!int.TryParse(lengthText, NumberStyles.None, CultureInfo.InvariantCulture, out length) || length < 0))
                throw new RemoteException(400, "Content-Length '" + lengthText + "'를 읽지 못했다.");
            if (length > MaxBodyBytes) throw new RemoteException(413, "본문이 너무 크다(" + MaxBodyBytes / 1024 / 1024 + "MB까지).");

            var bodyStart = headerEnd + 4;
            var body = new byte[length];
            var have = Math.Min(length, all.Length - bodyStart);
            Array.Copy(all, bodyStart, body, 0, have);
            while (have < length)
            {
                var read = await stream.ReadAsync(body, have, length - have).ConfigureAwait(false);
                if (read == 0) throw new RemoteException(400, "본문이 끝나기 전에 닫혔다.");
                have += read;
            }

            request.Body = body;
            return request;
        }

        /// <summary>받을 요청인지 본다. 본문까지 다 읽은 뒤에 거절한다(읽지 않은 채 닫으면 상대가 응답 대신 연결 리셋을 받는다).</summary>
        private void CheckRequest(Request request)
        {
            CheckOrigin(request);
            CheckToken(request);
            if (request.Body.Length > 0 && !(request.Headers.TryGetValue("Content-Type", out var type) && type.StartsWith("application/json", StringComparison.OrdinalIgnoreCase)))
                throw new RemoteException(415, "본문은 Content-Type: application/json으로 보낸다.");
        }

        /// <summary>토큰을 정했으면 <c>Authorization: Bearer 토큰</c>이나 <c>X-Api-Token: 토큰</c>이 맞아야 한다.</summary>
        private void CheckToken(Request request)
        {
            if (_token is null) return;
            string? given = null;
            if (request.Headers.TryGetValue(TokenHeader, out var header)) given = header;
            else if (request.Headers.TryGetValue("Authorization", out var authorization) && authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                given = authorization.Substring(7).Trim();
            if (given is null) throw new RemoteException(401, "토큰이 없다. Authorization: Bearer <설정의 remote.token>을 보낸다.");
            if (!SameBytes(Encoding.UTF8.GetBytes(given), _token)) throw new RemoteException(401, "토큰이 틀리다.");
        }

        /// <summary>걸린 시간으로 어디까지 맞았는지 알 수 없게 끝까지 견준다.</summary>
        private static bool SameBytes(byte[] left, byte[] right)
        {
            var difference = left.Length ^ right.Length;
            for (var i = 0; i < left.Length; i++) difference |= left[i] ^ right[i % right.Length];
            return difference == 0;
        }

        /// <summary>
        /// 이 PC의 프로그램만 받는다: Host는 127.0.0.1·localhost·[::1](DNS 재바인딩 막기), 브라우저가 붙이는 Origin은 거절(다른 사이트의 요청 막기).
        /// </summary>
        private void CheckOrigin(Request request)
        {
            if (request.Headers.ContainsKey("Origin")) throw new RemoteException(403, "브라우저에서 온 요청(Origin 헤더)은 받지 않는다.");
            if (!request.Headers.TryGetValue("Host", out var host)) return;
            var name = host;
            if (name.StartsWith("[", StringComparison.Ordinal))
            {
                var close = name.IndexOf(']');
                name = close < 0 ? name : name.Substring(0, close + 1);
            }
            else
            {
                var colon = name.LastIndexOf(':');
                if (colon >= 0) name = name.Substring(0, colon);
            }

            if (!(name == "127.0.0.1" || name.Equals("localhost", StringComparison.OrdinalIgnoreCase) || name == "[::1]"))
                throw new RemoteException(403, "Host '" + host + "'는 받지 않는다(127.0.0.1이나 localhost로 부른다).");
        }

        /// <summary>
        /// 응답을 다 보낸 뒤 보내기 쪽만 닫고, 상대가 닫을 때까지(길어도 1초) 남은 것을 읽어 버린다.
        /// 받은 데이터가 남은 채 바로 닫으면 TCP가 리셋을 보내 상대가 응답을 못 읽을 수 있다.
        /// </summary>
        private static async Task CloseGracefullyAsync(TcpClient client, Stream stream)
        {
            client.Client.Shutdown(SocketShutdown.Send);
            var sink = new byte[4096];
            var drain = Task.Run(async () =>
            {
                try
                {
                    while (await stream.ReadAsync(sink, 0, sink.Length).ConfigureAwait(false) > 0)
                    {
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is SocketException)
                {
                    // 1초가 지나 닫았거나 상대가 리셋했다.
                }
            });
            if (await Task.WhenAny(drain, Task.Delay(1000)).ConfigureAwait(false) == drain) await drain.ConfigureAwait(false);
        }

        private static int IndexOfBlankLine(byte[] data, int length)
        {
            for (var i = 0; i + 3 < length; i++)
                if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n') return i;
            return -1;
        }

        private static async Task WriteAsync(Stream stream, Response response)
        {
            var head = "HTTP/1.1 " + response.Status.ToString(CultureInfo.InvariantCulture) + " " + Reason(response.Status) + "\r\n" +
                       "Content-Type: application/json; charset=utf-8\r\n" +
                       "Content-Length: " + response.Body.Length.ToString(CultureInfo.InvariantCulture) + "\r\n" +
                       "Cache-Control: no-store\r\n" +
                       "Connection: close\r\n\r\n";
            var bytes = Encoding.ASCII.GetBytes(head);
            await stream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
            await stream.WriteAsync(response.Body, 0, response.Body.Length).ConfigureAwait(false);
            await stream.FlushAsync().ConfigureAwait(false);
        }

        private static string Reason(int status) => status switch
        {
            200 => "OK",
            202 => "Accepted",
            400 => "Bad Request",
            401 => "Unauthorized",
            403 => "Forbidden",
            404 => "Not Found",
            405 => "Method Not Allowed",
            409 => "Conflict",
            411 => "Length Required",
            413 => "Payload Too Large",
            415 => "Unsupported Media Type",
            431 => "Request Header Fields Too Large",
            502 => "Bad Gateway",
            503 => "Service Unavailable",
            504 => "Gateway Timeout",
            _ => status >= 500 ? "Internal Server Error" : "Error",
        };

        // ── 경로 ──

        private async Task<Response> HandleAsync(Request request)
        {
            var segments = request.Path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
            if (segments.Length == 0 || segments[0] != "api") throw new RemoteException(404, "경로는 /api로 시작한다. GET /api가 목록을 보인다.");
            var method = request.Method;
            if (segments.Length == 1) return Only(method, "GET", Help);
            if (segments[1] == "status" && segments.Length == 2) return Only(method, "GET", Status);
            if (segments[1] == "health" && segments.Length == 2) return Only(method, "GET", Health);
            if (segments[1] == "secs") return await SecsAsync(method, request, segments.Skip(2).ToArray()).ConfigureAwait(false);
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

        private static RemoteException NotFound(Request request) =>
            new RemoteException(404, request.Method + " " + request.Path + "는 없다. GET /api가 목록을 보인다.");

        private static Response Only(string method, string allowed, Func<Response> handle)
        {
            if (method != allowed) throw new RemoteException(405, "이 경로는 " + allowed + "만 받는다.");
            return handle();
        }

        private Response Help() => Json(w =>
        {
            w.WriteString("product", BuildInfo.ProductLine);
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
            if (_host.Secs.Count == 0) return;
            w.WriteStartArray("secs");
            foreach (var runtime in _host.Secs)
            {
                w.WriteStartObject();
                WriteSecsFields(w, runtime);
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

        // ── SECS ──

        private static void WriteSecsFields(Utf8JsonWriter w, SecsRuntime runtime)
        {
            var settings = runtime.Settings;
            var link = runtime.Link;
            w.WriteString("name", runtime.Name);
            w.WriteBoolean("running", link != null);
            if (runtime.Error != null) w.WriteString("error", runtime.Error);
            w.WriteString("role", settings.IsHost ? "host" : "equipment");
            var session = settings.ToSession();
            w.WriteString("mode", session.Mode == NexaGEM.Abstractions.ConnectionMode.Active ? "active" : "passive");
            w.WriteString("endpoint", session.Address + ":" + session.Port.ToString(CultureInfo.InvariantCulture));
            w.WriteNumber("deviceId", session.DeviceId);
            if (link is null) return;
            w.WriteBoolean("connected", link.IsConnected);
            w.WriteString("state", link.StateText);
            w.WriteNumber("definitions", link.Smd.Messages.Count);
            w.WriteNumber("sent", link.SentCount);
            w.WriteNumber("received", link.ReceivedCount);
            w.WriteNumber("different", link.DifferentCount);
            w.WriteNumber("lastMessage", link.LastNumber);
        }

        private async Task<Response> SecsAsync(string method, Request request, string[] rest)
        {
            if (rest.Length == 0)
            {
                return Only(method, "GET", () => Json(w =>
                {
                    w.WriteStartArray("secs");
                    foreach (var each in _host.Secs)
                    {
                        w.WriteStartObject();
                        WriteSecsFields(w, each);
                        w.WriteEndObject();
                    }

                    w.WriteEndArray();
                }));
            }

            var runtime = _host.Secs.FirstOrDefault(s => string.Equals(s.Name, rest[0], StringComparison.OrdinalIgnoreCase))
                          ?? throw new RemoteException(404, _host.Secs.Count == 0
                              ? "띄운 SECS 연결이 없다. 설정 파일에 secs:를 적고 콘솔 모드로 띄운다."
                              : "SECS 연결 '" + rest[0] + "'가 없다. 있는 연결: " + string.Join(", ", _host.Secs.Select(s => s.Name)));
            if (rest.Length == 1) return Only(method, "GET", () => Json(w => WriteSecsFields(w, runtime)));
            var link = runtime.Link ?? throw new RemoteException(409, "SECS 연결 " + runtime.Name + "를 띄우지 못했다: " + runtime.Error);
            if (rest.Length != 2) throw NotFound(request);
            switch (rest[1])
            {
                case "definitions":
                    return Only(method, "GET", () => Json(w =>
                    {
                        w.WriteStartArray("definitions");
                        foreach (var definition in link.Smd.Messages)
                        {
                            w.WriteStartObject();
                            w.WriteString("name", definition.Name);
                            w.WriteString("sxfy", definition.SxFy);
                            w.WriteString("direction", definition.Direction);
                            w.WriteBoolean("wait", definition.Wait);
                            if (!string.IsNullOrEmpty(definition.Description)) w.WriteString("description", definition.Description);
                            w.WriteEndObject();
                        }

                        w.WriteEndArray();
                    }));
                case "messages":
                    return Only(method, "GET", () => SecsMessages(request, link));
                case "send":
                    if (method != "POST") throw new RemoteException(405, "이 경로는 POST만 받는다.");
                    return await SecsSendAsync(request, link).ConfigureAwait(false);
            }

            throw NotFound(request);
        }

        private static Response SecsMessages(Request request, SecsLink link)
        {
            long since = 0;
            if (request.Query.TryGetValue("since", out var sinceText) && (!long.TryParse(sinceText, NumberStyles.None, CultureInfo.InvariantCulture, out since)))
                throw new RemoteException(400, "since는 0 이상의 정수다.");
            var max = 50;
            if (request.Query.TryGetValue("max", out var maxText) && (!int.TryParse(maxText, NumberStyles.None, CultureInfo.InvariantCulture, out max) || max < 1 || max > SecsLink.MaxRecent))
                throw new RemoteException(400, "max는 1~" + SecsLink.MaxRecent + " 안의 정수다.");
            var messages = link.After(since, max);
            return Json(w =>
            {
                w.WriteStartArray("messages");
                foreach (var message in messages)
                {
                    var entry = message.Entry;
                    w.WriteStartObject();
                    w.WriteNumber("number", message.Number);
                    w.WriteString("time", entry.Time);
                    w.WriteString("direction", entry.Direction == Secs.LogDirection.Sent ? "sent" : "received");
                    w.WriteString("sxfy", entry.SxFy);
                    if (message.Name.Length > 0) w.WriteString("name", message.Name);
                    w.WriteString("systemBytes", entry.SystemBytesText);
                    if (entry.Body != null) w.WriteString("body", Secs.SmlText.Write(entry.Body.Item, message.Differences.Count == 0 ? message.Definition?.Body : null));
                    if (entry.Problem != null) w.WriteString("problem", entry.Problem);
                    if (message.Differences.Count > 0)
                    {
                        w.WriteStartArray("differences");
                        foreach (var difference in message.Differences) w.WriteStringValue(difference);
                        w.WriteEndArray();
                    }

                    w.WriteEndObject();
                }

                w.WriteEndArray();
                // 다음에 since로 줄 번호. 받은 것이 없으면 물은 번호 그대로.
                w.WriteNumber("next", messages.Count > 0 ? messages[messages.Count - 1].Number : Math.Min(since, link.LastNumber));
            });
        }

        private async Task<Response> SecsSendAsync(Request request, SecsLink link)
        {
            byte stream;
            byte function;
            bool wait;
            string? name = null;
            NexaGEM.Abstractions.Item? body = null;
            using (var document = Body(request))
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object) throw new RemoteException(400, "본문은 객체다: {\"message\": \"SMD의 이름\"} 또는 {\"stream\": 6, \"function\": 11}.");
                if (root.TryGetProperty("message", out var messageName))
                {
                    if (messageName.ValueKind != JsonValueKind.String) throw new RemoteException(400, "message는 SMD의 메시지 이름(글자)이다.");
                    var definition = link.Find(messageName.GetString()!)
                                     ?? throw new RemoteException(404, "SECS 연결 " + link.Name + "의 SMD에 메시지 '" + messageName.GetString() + "'가 없다. GET /api/secs/" + link.Name + "/definitions가 이름을 보인다.");
                    stream = definition.Stream;
                    function = definition.Function;
                    wait = definition.Wait;
                    name = definition.Name;
                    try
                    {
                        body = definition.Body?.ToItem(sending: true);
                    }
                    catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is ArgumentException || ex is InvalidOperationException)
                    {
                        throw new RemoteException(409, "메시지 " + definition.Name + "의 정의로 본문을 만들지 못했다: " + ex.Message);
                    }
                }
                else
                {
                    var s = Number(Property(root, "stream", null), "stream");
                    var f = Number(Property(root, "function", null), "function");
                    if (s < 0 || s > 127) throw new RemoteException(400, "stream은 0~127이다.");
                    if (f < 0 || f > 255) throw new RemoteException(400, "function은 0~255다.");
                    stream = (byte)s;
                    function = (byte)f;
                    // 적지 않으면 요청(홀수 Function)은 답을 기다린다.
                    wait = (function & 1) == 1;
                }

                if (root.TryGetProperty("wait", out var waitValue))
                {
                    if (waitValue.ValueKind != JsonValueKind.True && waitValue.ValueKind != JsonValueKind.False) throw new RemoteException(400, "wait는 true 또는 false다.");
                    wait = waitValue.ValueKind == JsonValueKind.True;
                }

                if (root.TryGetProperty("body", out var bodyValue) && bodyValue.ValueKind != JsonValueKind.Null)
                {
                    if (bodyValue.ValueKind != JsonValueKind.String) throw new RemoteException(400, "body는 본문 글이다(예: \"<L [2] <A 'LOT'> <U4 1>>\"). 본문이 없으면 빈 글.");
                    var text = bodyValue.GetString()!;
                    try
                    {
                        body = text.Trim().Length == 0 ? null : Secs.SmlText.Read(text).Item;
                    }
                    catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is ArgumentException)
                    {
                        throw new RemoteException(400, "body를 읽지 못했다: " + ex.Message);
                    }
                }
            }

            var title = "S" + stream + "F" + function + (wait ? " W" : string.Empty) + (name is null ? string.Empty : " " + name);
            NexaGEM.Abstractions.SecsMessage? reply;
            try
            {
                reply = await link.SendAsync(stream, function, wait, body, name).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                throw new RemoteException(409, "SECS " + link.Name + ": " + ex.Message);
            }
            catch (NexaGEM.Abstractions.Exceptions.SecsTimeoutException ex)
            {
                throw new RemoteException(504, "SECS " + link.Name + ": " + title + "의 답을 받지 못했다. " + Secs.SecsSession.Explain(ex));
            }
            catch (Exception ex) when (ex is NexaGEM.Abstractions.Exceptions.SecsException || ex is IOException || ex is SocketException || ex is OperationCanceledException || ex is ObjectDisposedException)
            {
                throw new RemoteException(502, "SECS " + link.Name + ": " + title + "를 보내지 못했다. " + Secs.SecsSession.Explain(ex));
            }

            Act(link.Name, "SECS 보냄 " + title);
            return Json(w =>
            {
                w.WriteString("sent", "S" + stream + "F" + function + (wait ? " W" : string.Empty));
                if (name != null) w.WriteString("name", name);
                if (reply is null)
                {
                    w.WriteNull("reply");
                    return;
                }

                w.WriteStartObject("reply");
                w.WriteString("sxfy", "S" + reply.Stream + "F" + reply.Function);
                if (reply.Root != null) w.WriteString("body", Secs.SmlText.Write(reply.Root));
                w.WriteEndObject();
            });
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
                await ClientWriterOf(device).WriteItemsAsync(block, items, _stop.Token).ConfigureAwait(false);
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
                        _ = run.ContinueWith(t => EmulatorLog.HandlerFailed("원격 실행 " + found.Name, t.Exception!.GetBaseException()),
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

        // ── JSON ──

        private static JsonDocument Body(Request request)
        {
            if (request.Body.Length == 0) throw new RemoteException(400, "본문(JSON)이 없다.");
            try
            {
                return JsonDocument.Parse(request.Body);
            }
            catch (JsonException ex)
            {
                throw new RemoteException(400, "본문 JSON을 읽지 못했다: " + ex.Message);
            }
        }

        private static JsonElement Property(JsonElement root, string name, JsonValueKind? kind)
        {
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var value))
                throw new RemoteException(400, "본문에 " + name + "가 없다.");
            if (kind is JsonValueKind expected && value.ValueKind != expected) throw new RemoteException(400, name + "는 " + (expected == JsonValueKind.Object ? "객체" : expected.ToString()) + "다.");
            return value;
        }

        /// <summary>글자·숫자·true/false를 값 글로. 숫자는 적힌 그대로(1.5E3도).</summary>
        private static string Text(JsonElement value, string what) => value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()!,
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "1",
            JsonValueKind.False => "0",
            _ => throw new RemoteException(400, what + "는 글자나 숫자다."),
        };

        private static int Number(JsonElement value, string what)
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
            if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number)) return number;
            throw new RemoteException(400, what + "는 정수다.");
        }

        private static Response Json(Action<Utf8JsonWriter> write) => new Response(200, JsonBytes(write));

        private static Response Error(int status, string message) => new Response(status, JsonBytes(w => w.WriteString("error", message)));

        private static byte[] JsonBytes(Action<Utf8JsonWriter> write)
        {
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
            {
                writer.WriteStartObject();
                write(writer);
                writer.WriteEndObject();
            }

            return buffer.ToArray();
        }

        private void Act(string? device, string text, bool faultsChanged = false)
        {
            _current.Value?.Acts.Add((device is null ? string.Empty : device + ": ") + text);
            var handler = Acted;
            if (handler is null) return;
            try
            {
                handler(this, new RemoteActionEventArgs(device, text, faultsChanged));
            }
            catch (Exception ex)
            {
                EmulatorLog.HandlerFailed("원격 제어 알림", ex);
            }
        }
    }
}
