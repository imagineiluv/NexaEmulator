using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Tasks;
using NexaGEM.Abstractions;
using NexaGEM.Abstractions.Exceptions;
using NexaOps.Common;
using NexaSimulator.Secs;

namespace NexaSimulator.Runtime
{
    /// <summary>
    /// 127.0.0.1에서만 받는 작은 HTTP 서버(JSON). 스크립트·시험 도구가 SECS 연결의 상태와 오간 메시지를 보고, SMD의 메시지를 보낸다.
    /// 받기·토큰·출처 검사는 <see cref="LocalJsonServer"/>가 한다.
    /// </summary>
    public sealed class RemoteControlServer : LocalJsonServer
    {
        private static readonly string[] Endpoints =
        {
            "GET    /api/health                               (켜 둔 연결이 모두 떠 있으면 200, 아니면 503: 감시용)",
            "GET    /api/status",
            "GET    /api/secs                                  (설정의 secs: 연결)",
            "GET    /api/secs/{연결}",
            "GET    /api/secs/{연결}/definitions               (SMD의 메시지 정의: 보낼 때 쓰는 이름)",
            "GET    /api/secs/{연결}/messages                  ?since=번호 뒤의 것부터, ?max=개수(기본 50, 1~500). 끝의 next를 다음 since로 쓴다",
            "POST   /api/secs/{연결}/send                      {\"message\": \"SMD의 이름\"} 또는 {\"stream\": 6, \"function\": 11, \"wait\": true}. \"body\": \"<L [2] <A 'LOT'> <U4 1>>\"를 주면 본문을 그것으로 보낸다",
        };

        private readonly SimulatorHost _host;

        private RemoteControlServer(SimulatorHost host, TcpListener listener, string? token)
            : base(listener, token) => _host = host;

        /// <summary>127.0.0.1의 <paramref name="port"/>(0이면 빈 포트)에서 받기 시작한다. 포트를 못 열면 <see cref="SocketException"/>.</summary>
        public static RemoteControlServer Start(SimulatorHost host, int port, string? token = null)
        {
            if (host is null) throw new ArgumentNullException(nameof(host));
            var server = new RemoteControlServer(host, Listen(port), token);
            server.Begin();
            return server;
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
            if (segments[1] == "secs") return await SecsAsync(method, request, segments.Skip(2).ToArray()).ConfigureAwait(false);
            throw NotFound(request);
        }

        private Response Help() => Json(w =>
        {
            w.WriteString("product", SimulatorProduct.Line);
            w.WriteString("note", "127.0.0.1에서만 받는다. " + (RequiresToken ? "모든 요청에 토큰이 있어야 한다(Authorization: Bearer 토큰)" : "인증은 없다") + ". 본문은 JSON(Content-Type: application/json)이다.");
            w.WriteStartArray("endpoints");
            foreach (var endpoint in Endpoints) w.WriteStringValue(endpoint);
            w.WriteEndArray();
        });

        private Response Status() => Json(w =>
        {
            w.WriteString("version", BuildInfo.Display);
            WriteLinks(w);
        });

        /// <summary>감시용 상태: 켜 둔 연결이 모두 떠 있으면 200 "ok", 띄우지 못한 연결이 있으면 503 "degraded".</summary>
        private Response Health()
        {
            var enabled = _host.Secs.Where(s => s.Settings.Enabled).ToList();
            var failed = enabled.Where(s => s.Link is null).ToList();
            var body = JsonBytes(w =>
            {
                w.WriteString("status", failed.Count == 0 ? "ok" : "degraded");
                w.WriteString("version", BuildInfo.Display);
                w.WriteNumber("links", enabled.Count);
                w.WriteNumber("running", enabled.Count - failed.Count);
                w.WriteNumber("connected", enabled.Count(s => s.Link?.IsConnected == true));
                if (failed.Count == 0) return;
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

        private void WriteLinks(Utf8JsonWriter w)
        {
            w.WriteStartArray("secs");
            foreach (var runtime in _host.Secs)
            {
                w.WriteStartObject();
                WriteSecsFields(w, runtime);
                w.WriteEndObject();
            }

            w.WriteEndArray();
        }

        private static void WriteSecsFields(Utf8JsonWriter w, SecsRuntime runtime)
        {
            var settings = runtime.Settings;
            var link = runtime.Link;
            w.WriteString("name", runtime.Name);
            w.WriteBoolean("running", link != null);
            if (runtime.Error != null) w.WriteString("error", runtime.Error);
            w.WriteString("role", settings.IsHost ? "host" : "equipment");
            var session = settings.ToSession();
            w.WriteString("mode", session.Mode == ConnectionMode.Active ? "active" : "passive");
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
            if (rest.Length == 0) return Only(method, "GET", () => Json(WriteLinks));

            var runtime = _host.Secs.FirstOrDefault(s => string.Equals(s.Name, rest[0], StringComparison.OrdinalIgnoreCase))
                          ?? throw new RemoteException(404, _host.Secs.Count == 0
                              ? "띄운 SECS 연결이 없다. 설정 파일에 secs:를 적는다."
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
                    w.WriteString("direction", entry.Direction == LogDirection.Sent ? "sent" : "received");
                    w.WriteString("sxfy", entry.SxFy);
                    if (message.Name.Length > 0) w.WriteString("name", message.Name);
                    w.WriteString("systemBytes", entry.SystemBytesText);
                    if (entry.Body != null) w.WriteString("body", SmlText.Write(entry.Body.Item, message.Differences.Count == 0 ? message.Definition?.Body : null));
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
            Item? body = null;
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
                        body = text.Trim().Length == 0 ? null : SmlText.Read(text).Item;
                    }
                    catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is ArgumentException)
                    {
                        throw new RemoteException(400, "body를 읽지 못했다: " + ex.Message);
                    }
                }
            }

            var title = "S" + stream + "F" + function + (wait ? " W" : string.Empty) + (name is null ? string.Empty : " " + name);
            SecsMessage? reply;
            try
            {
                reply = await link.SendAsync(stream, function, wait, body, name).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                throw new RemoteException(409, link.Name + ": " + ex.Message);
            }
            catch (SecsTimeoutException ex)
            {
                throw new RemoteException(504, link.Name + ": " + title + "의 답을 받지 못했다. " + SecsSession.Explain(ex));
            }
            catch (Exception ex) when (ex is SecsException || ex is IOException || ex is SocketException || ex is OperationCanceledException || ex is ObjectDisposedException)
            {
                throw new RemoteException(502, link.Name + ": " + title + "를 보내지 못했다. " + SecsSession.Explain(ex));
            }

            Act(link.Name, "보냄 " + title);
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
                if (reply.Root != null) w.WriteString("body", SmlText.Write(reply.Root));
                w.WriteEndObject();
            });
        }

    }
}
