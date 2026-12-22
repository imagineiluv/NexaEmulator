using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace NexaEmulator.Mcp
{
    /// <summary>원격 제어 API의 응답 하나.</summary>
    internal sealed class RemoteReply
    {
        public RemoteReply(int status, string body)
        {
            Status = status;
            Body = body;
        }

        public int Status { get; }

        public string Body { get; }

        public bool Ok => Status >= 200 && Status < 300;

        /// <summary>본문 JSON. 읽지 못하면 null.</summary>
        public JsonNode? Json
        {
            get
            {
                try
                {
                    return Body.Length == 0 ? null : JsonNode.Parse(Body);
                }
                catch (JsonException)
                {
                    return null;
                }
            }
        }

        /// <summary>오류 응답의 error 글(없으면 본문).</summary>
        public string Error => Json is JsonObject o && o["error"] is JsonValue v && v.TryGetValue<string>(out var text) ? text : Body;

        /// <summary>본문을 한 줄 JSON으로(한글은 그대로). JSON이 아니면 그대로.</summary>
        public string Compact => Json is JsonNode node ? McpServer.Serialize(node) : Body;
    }

    /// <summary>
    /// 원격 제어 API(<see cref="Runtime.RemoteControlServer"/>)를 HTTP로 부른다. MCP 서버가 직접 띄운 장치와
    /// 이미 도는 서비스·화면에 같은 방법으로 붙는다.
    /// </summary>
    internal sealed class RemoteApi
    {
        /// <summary>요청 하나를 기다리는 시간. 워크플로우를 끝까지 기다리는 실행(원격 제어는 10분)보다 조금 길다.</summary>
        internal static readonly TimeSpan Timeout = TimeSpan.FromMinutes(11);

        private readonly string? _token;

        public RemoteApi(string baseUrl, string? token)
        {
            BaseUrl = baseUrl.TrimEnd('/');
            _token = string.IsNullOrEmpty(token) ? null : token;
        }

        /// <summary>예: http://127.0.0.1:8790/api</summary>
        public string BaseUrl { get; }

        /// <summary>경로 조각을 URL에 넣을 모양으로(장치·태그 이름에 / 등이 있어도 된다).</summary>
        public static string Segment(string text) => Uri.EscapeDataString(text);

        /// <param name="path">/api 뒤의 경로(예: /devices/EQ01/tags/REQ). 앞의 /api는 있어도 된다.</param>
        public async Task<RemoteReply> SendAsync(string method, string path, string? body, CancellationToken cancel)
        {
            if (path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase) || path.Equals("/api", StringComparison.OrdinalIgnoreCase)) path = path.Substring(4);
            else if (path.StartsWith("api/", StringComparison.OrdinalIgnoreCase)) path = path.Substring(3);
            if (path.Length > 0 && path[0] != '/') path = "/" + path;

            var request = (HttpWebRequest)WebRequest.Create(BaseUrl + path);
            request.Method = method;
            // 127.0.0.1이라도 시스템 프록시를 타면 사내 프록시가 받는다.
            request.Proxy = null;
            request.KeepAlive = false;
            request.ServicePoint.Expect100Continue = false;
            if (_token != null) request.Headers[HttpRequestHeader.Authorization] = "Bearer " + _token;

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(Timeout);
            using var abort = limit.Token.Register(request.Abort);
            try
            {
                if (body != null)
                {
                    var bytes = new UTF8Encoding(false).GetBytes(body);
                    request.ContentType = "application/json";
                    request.ContentLength = bytes.Length;
                    using var stream = await request.GetRequestStreamAsync().ConfigureAwait(false);
                    await stream.WriteAsync(bytes, 0, bytes.Length, limit.Token).ConfigureAwait(false);
                }
                else if (method != "GET" && method != "DELETE")
                {
                    request.ContentLength = 0;
                }

                using var response = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false);
                return new RemoteReply((int)response.StatusCode, await ReadAsync(response).ConfigureAwait(false));
            }
            catch (WebException ex) when (ex.Response is HttpWebResponse response)
            {
                using (response) return new RemoteReply((int)response.StatusCode, await ReadAsync(response).ConfigureAwait(false));
            }
            catch (Exception ex) when ((ex is WebException || ex is IOException || ex is ObjectDisposedException) && limit.IsCancellationRequested)
            {
                cancel.ThrowIfCancellationRequested();
                throw new IOException("원격 제어 " + BaseUrl + "가 " + Timeout.TotalMinutes + "분 안에 답하지 않았다.", ex);
            }
            catch (WebException ex)
            {
                throw new IOException("원격 제어 " + BaseUrl + "에 붙지 못했다: " + ex.Message, ex);
            }
        }

        private static async Task<string> ReadAsync(HttpWebResponse response)
        {
            using var stream = response.GetResponseStream();
            if (stream is null) return string.Empty;
            using var reader = new StreamReader(stream, new UTF8Encoding(false));
            return await reader.ReadToEndAsync().ConfigureAwait(false);
        }
    }
}
