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

namespace NexaOps.Common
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
    /// 127.0.0.1에서만 받는 작은 HTTP 서버(JSON)의 뼈대. 토큰을 정하면 모든 요청에 토큰이 있어야 한다.
    /// http.sys(HttpListener)를 쓰지 않아 관리자 권한·URL 예약이 필요 없다.
    /// 브라우저가 다른 사이트에서 보낸 요청(Origin 헤더, 다른 Host, JSON이 아닌 본문)은 거절한다.
    /// 경로마다 할 일은 물려받은 쪽이 <see cref="HandleAsync"/>에 적는다.
    /// </summary>
    public abstract class LocalJsonServer : IDisposable
    {
        public const int MaxHeaderBytes = 16 * 1024;
        public const int MaxBodyBytes = 8 * 1024 * 1024;
        public static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);
        public const string TokenHeader = "X-Api-Token";

        private static readonly JsonWriterOptions WriterOptions = new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        protected static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private readonly ConcurrentDictionary<TcpClient, byte> _clients = new ConcurrentDictionary<TcpClient, byte>();
        private readonly byte[]? _token;

        // 지금 처리하는 요청. 핸들러가 바꾼 것(Act)을 그 요청의 기록에 붙인다.
        private readonly AsyncLocal<Request?> _current = new AsyncLocal<Request?>();
        private DateTimeOffset _busyWarnedAt = DateTimeOffset.MinValue;
        private int _disposed;

        /// <param name="listener">이미 받기 시작한 리스너(<see cref="Listen"/>).</param>
        protected LocalJsonServer(TcpListener listener, string? token)
        {
            _token = token is null ? null : Encoding.UTF8.GetBytes(token);
            _listener = listener ?? throw new ArgumentNullException(nameof(listener));
            LocalEndPoint = (IPEndPoint)listener.LocalEndpoint;
        }

        /// <summary>상태를 바꾸는 요청을 처리했다. 요청 스레드에서 불린다.</summary>
        public event EventHandler<RemoteActionEventArgs>? Acted;

        /// <summary>요청 하나에 답할 값을 정했다. 요청 스레드에서 불린다.</summary>
        public event EventHandler<RemoteRequestEventArgs>? Handled;

        /// <summary>요청에 토큰이 있어야 한다.</summary>
        public bool RequiresToken => _token != null;

        /// <summary>한 번에 받는 연결 수. 넘으면 새 연결을 바로 닫는다.</summary>
        public int MaxConnections { get; set; } = 64;

        /// <summary>응답을 다 보낼 때까지 기다리는 시간. 상대가 읽지 않으면 닫는다.</summary>
        public TimeSpan WriteTimeout { get; set; } = TimeSpan.FromSeconds(10);

        public int ConnectionCount => _clients.Count;

        /// <summary>콘솔·화면에 보이는 한 줄.</summary>
        public string Description => "원격 제어 " + BaseUrl + " (127.0.0.1만, " + (RequiresToken ? "토큰 필요)" : "인증 없음)");

        public IPEndPoint LocalEndPoint { get; }

        /// <summary>예: http://127.0.0.1:8790/api</summary>
        public string BaseUrl => "http://127.0.0.1:" + LocalEndPoint.Port.ToString(CultureInfo.InvariantCulture) + "/api";

        /// <summary>멈추라고 했을 때 취소되는 토큰. 오래 걸리는 처리에 넘긴다.</summary>
        protected CancellationToken Stopping => _stop.Token;

        /// <summary>127.0.0.1의 <paramref name="port"/>(0이면 빈 포트)를 연다. 못 열면 <see cref="SocketException"/>.</summary>
        protected static TcpListener Listen(int port)
        {
            var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            return listener;
        }

        /// <summary>접속을 받기 시작한다. 물려받은 쪽이 다 만들어진 뒤에 한 번 부른다.</summary>
        protected void Begin() => _ = Task.Run(AcceptLoopAsync);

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
            OnDispose();
        }

        /// <summary>닫을 때 물려받은 쪽이 제 것을 정리한다.</summary>
        protected virtual void OnDispose()
        {
        }

        /// <summary>요청 하나에 답할 값을 만든다. 틀린 요청은 <see cref="RemoteException"/>으로 알린다.</summary>
        protected abstract Task<Response> HandleAsync(Request request);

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
                    AppLog.Warning("원격 제어", "접속을 받지 못했다: " + ex.Message);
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
                        AppLog.Warning("원격 제어", "연결이 " + MaxConnections + "개라 새 연결을 닫았다.");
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
                    AppLog.HandlerFailed("원격 제어 " + request.Method + " " + request.Path, ex);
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
                AppLog.HandlerFailed("원격 제어 기록", ex);
            }
        }

        // ── HTTP ──

        protected sealed class Request
        {
            public string Method = string.Empty;
            public string Path = string.Empty;
            public Dictionary<string, string> Query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public byte[] Body = Array.Empty<byte>();

            /// <summary>이 요청이 바꾼 것(<see cref="Act"/>).</summary>
            public readonly List<string> Acts = new List<string>();
        }

        protected sealed class Response
        {
            public Response(int status, byte[] body)
            {
                Status = status;
                Body = body;
            }

            public int Status { get; }

            public byte[] Body { get; }
        }

        protected sealed class RemoteException : Exception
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

        protected static RemoteException NotFound(Request request) =>
            new RemoteException(404, request.Method + " " + request.Path + "는 없다. GET /api가 목록을 보인다.");

        protected static Response Only(string method, string allowed, Func<Response> handle)
        {
            if (method != allowed) throw new RemoteException(405, "이 경로는 " + allowed + "만 받는다.");
            return handle();
        }

        // ── JSON ──

        protected static JsonDocument Body(Request request)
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

        protected static JsonElement Property(JsonElement root, string name, JsonValueKind? kind)
        {
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var value))
                throw new RemoteException(400, "본문에 " + name + "가 없다.");
            if (kind is JsonValueKind expected && value.ValueKind != expected) throw new RemoteException(400, name + "는 " + (expected == JsonValueKind.Object ? "객체" : expected.ToString()) + "다.");
            return value;
        }

        /// <summary>글자·숫자·true/false를 값 글로. 숫자는 적힌 그대로(1.5E3도).</summary>
        protected static string Text(JsonElement value, string what) => value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()!,
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "1",
            JsonValueKind.False => "0",
            _ => throw new RemoteException(400, what + "는 글자나 숫자다."),
        };

        protected static int Number(JsonElement value, string what)
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
            if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number)) return number;
            throw new RemoteException(400, what + "는 정수다.");
        }

        protected static Response Json(Action<Utf8JsonWriter> write) => new Response(200, JsonBytes(write));

        protected static Response Error(int status, string message) => new Response(status, JsonBytes(w => w.WriteString("error", message)));

        protected static byte[] JsonBytes(Action<Utf8JsonWriter> write)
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

        protected void Act(string? device, string text, bool faultsChanged = false)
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
                AppLog.HandlerFailed("원격 제어 알림", ex);
            }
        }
    }
}
