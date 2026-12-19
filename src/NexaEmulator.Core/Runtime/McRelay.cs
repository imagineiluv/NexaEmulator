using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Tags;
using NexaLogic.Plc.Simulator;

namespace NexaEmulator.Runtime
{
    /// <summary>
    /// 클라이언트와 시뮬레이터 사이에서 MC 3E 요청·응답 프레임을 하나씩 넘겨 주는 중계.
    /// 시뮬레이터에는 통신 이상을 넣을 곳이 없어 여기서 넣는다: 응답 지연, 이상 종료 코드 응답, 응답 안 함, 주기 끊기.
    /// 시뮬레이터는 127.0.0.1의 빈 포트에서 받고, 클라이언트는 설정한 주소·포트의 이 중계에 붙는다.
    /// 3E 바이너리(50 00)와 ASCII("5000")가 아닌 프레임이 오면 그 연결은 바이트를 그대로 넘긴다.
    /// </summary>
    internal sealed class McRelay : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly Func<IPEndPoint> _target;
        private readonly object _gate = new object();
        private readonly List<Session> _sessions = new List<Session>();
        private readonly CancellationTokenSource _stopping = new CancellationTokenSource();
        private Task _acceptLoop = Task.CompletedTask;
        private int _lastConnectionId;
        private bool _suspended;
        private FaultPlan _plan = FaultPlan.None;
        private int _remaining;
        private int _delayNoticed;
        private Timer? _disconnectTimer;
        private int _disposed;

        public McRelay(IPAddress address, int port, Func<IPEndPoint> target)
        {
            _listener = new TcpListener(address, port);
            _target = target;
        }

        public IPEndPoint LocalEndPoint => (IPEndPoint)_listener.LocalEndpoint;

        public int ConnectedClientCount
        {
            get { lock (_gate) return _sessions.Count; }
        }

        public event EventHandler<ClientConnectionEventArgs>? ClientConnected;

        public event EventHandler<ClientConnectionEventArgs>? ClientDisconnected;

        public event EventHandler<FaultInjectedEventArgs>? FaultInjected;

        /// <summary>포트를 연다. 이미 쓰고 있으면 <see cref="SocketException"/>.</summary>
        public void Start()
        {
            _listener.Start();
            _acceptLoop = Task.Run(AcceptLoopAsync);
        }

        /// <summary>연결을 모두 끊고 새 접속을 받자마자 닫는다.</summary>
        public void Suspend()
        {
            lock (_gate) _suspended = true;
            CloseAll(null);
        }

        public void Resume()
        {
            lock (_gate) _suspended = false;
        }

        /// <summary>통신 이상을 바꾼다. 횟수와 주기 끊기 타이머는 처음부터 다시 센다.</summary>
        public void Apply(FaultPlan plan)
        {
            lock (_gate)
            {
                if (_disposed != 0) return;
                _plan = plan;
                Interlocked.Exchange(ref _remaining, plan.Faults.Count);
                Interlocked.Exchange(ref _delayNoticed, 0);
                _disconnectTimer?.Dispose();
                _disconnectTimer = null;
                var seconds = plan.Faults.DisconnectEverySeconds;
                if (seconds > 0)
                {
                    var period = TimeSpan.FromSeconds(seconds);
                    _disconnectTimer = new Timer(_ => CloseAll(seconds + "초마다 끊기: 연결을 끊었다."), null, period, period);
                }
            }
        }

        /// <summary>클라이언트 연결을 지금 모두 끊는다(새 접속은 받는다).</summary>
        public void DisconnectAll(string reason) => CloseAll(reason);

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _stopping.Cancel();
            lock (_gate)
            {
                _disconnectTimer?.Dispose();
                _disconnectTimer = null;
            }

            _listener.Stop();
            var sessions = CloseAll(null);
            try
            {
                await _acceptLoop.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                EmulatorLog.HandlerFailed("중계 접속 받기", ex);
            }

            await Task.WhenAll(sessions.Select(s => s.Completion)).ConfigureAwait(false);
            _stopping.Dispose();
        }

        private List<Session> CloseAll(string? reason)
        {
            List<Session> sessions;
            lock (_gate) sessions = _sessions.ToList();
            foreach (var session in sessions)
            {
                if (reason != null) Notify(session, reason);
                session.Close();
            }

            return sessions;
        }

        private async Task AcceptLoopAsync()
        {
            while (!_stopping.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                }
                catch (Exception) when (_stopping.IsCancellationRequested)
                {
                    break;
                }
                catch (SocketException)
                {
                    // 접속 하나가 받기 전에 끊겼다. 다음 접속을 받는다.
                    continue;
                }

                lock (_gate)
                {
                    if (_suspended || _stopping.IsCancellationRequested)
                    {
                        client.Dispose();
                        continue;
                    }

                    // 끝내기가 기다릴 수 있게 목록에 넣는 것과 시작을 한 잠금 안에서 한다.
                    var session = new Session(this, client, ++_lastConnectionId);
                    _sessions.Add(session);
                    session.Start();
                }
            }
        }

        /// <summary>요청에 넣을 이상. 없으면 null. 횟수를 정했으면 하나 쓴다.</summary>
        private CommFaults? Decide(McRequest request)
        {
            var plan = Volatile.Read(ref _plan);
            if (!plan.Faults.AffectsRequests || !plan.Matches(request)) return null;
            if (plan.Faults.Count > 0 && Interlocked.Decrement(ref _remaining) < 0) return null;
            return plan.Faults;
        }

        private void Notify(Session session, string message) =>
            Raise(FaultInjected, new FaultInjectedEventArgs(session.ConnectionId, session.RemoteEndPoint, message));

        private void Raise<T>(EventHandler<T>? handler, T args)
        {
            if (handler is null) return;
            foreach (EventHandler<T> single in handler.GetInvocationList())
            {
                try
                {
                    single(this, args);
                }
                catch (Exception ex)
                {
                    EmulatorLog.HandlerFailed("중계 알림 처리기", ex);
                }
            }
        }

        private void Remove(Session session)
        {
            lock (_gate) _sessions.Remove(session);
        }

        /// <summary>클라이언트 연결 하나와 그 짝인 시뮬레이터 연결.</summary>
        private sealed class Session
        {
            private readonly McRelay _relay;
            private readonly TcpClient _client;
            private readonly TcpClient _upstream = new TcpClient(AddressFamily.InterNetwork);
            private int _closed;

            public Session(McRelay relay, TcpClient client, int connectionId)
            {
                _relay = relay;
                _client = client;
                ConnectionId = connectionId;
                try
                {
                    RemoteEndPoint = client.Client.RemoteEndPoint;
                }
                catch (Exception ex) when (ex is ObjectDisposedException || ex is SocketException)
                {
                    RemoteEndPoint = null;
                }
            }

            public int ConnectionId { get; }

            public EndPoint? RemoteEndPoint { get; }

            public Task Completion { get; private set; } = Task.CompletedTask;

            public void Start() => Completion = Task.Run(RunAsync);

            public void Close()
            {
                if (Interlocked.Exchange(ref _closed, 1) != 0) return;
                _client.Dispose();
                _upstream.Dispose();
            }

            private async Task RunAsync()
            {
                _relay.Raise(_relay.ClientConnected, new ClientConnectionEventArgs(ConnectionId, RemoteEndPoint));
                try
                {
                    _client.NoDelay = true;
                    _upstream.NoDelay = true;
                    var target = _relay._target();
                    await _upstream.ConnectAsync(target.Address, target.Port).ConfigureAwait(false);
                    var client = _client.GetStream();
                    var upstream = _upstream.GetStream();
                    while (true)
                    {
                        var request = await McRequest.ReadAsync(client).ConfigureAwait(false);
                        if (request is null) break;
                        if (request.IsUnknown)
                        {
                            await upstream.WriteAsync(request.Raw, 0, request.Raw.Length).ConfigureAwait(false);
                            await PassThroughAsync(client, upstream).ConfigureAwait(false);
                            break;
                        }

                        var fault = _relay.Decide(request);
                        if (fault?.Response == FaultResponse.NoResponse)
                        {
                            _relay.Notify(this, "응답 안 함: " + request.Describe());
                            continue;
                        }

                        byte[] response;
                        if (fault?.Response == FaultResponse.ErrorEndCode)
                        {
                            response = request.BuildErrorResponse(fault.EndCode);
                        }
                        else
                        {
                            await upstream.WriteAsync(request.Raw, 0, request.Raw.Length).ConfigureAwait(false);
                            var read = await McRequest.ReadResponseAsync(upstream, request.IsAscii).ConfigureAwait(false);
                            if (read is null) break;
                            response = read;
                        }

                        if (fault != null && fault.DelayMs > 0)
                        {
                            if (fault.Response == FaultResponse.Normal && Interlocked.Exchange(ref _relay._delayNoticed, 1) == 0)
                                _relay.Notify(this, "응답 지연 " + fault.DelayMs + "ms를 넣기 시작했다(이후 지연은 따로 적지 않는다): " + request.Describe());
                            await Task.Delay(fault.DelayMs).ConfigureAwait(false);
                        }

                        if (fault?.Response == FaultResponse.ErrorEndCode)
                            _relay.Notify(this, "오류 " + fault.EndCode.ToString("X4", CultureInfo.InvariantCulture) + " 응답: " + request.Describe());
                        await client.WriteAsync(response, 0, response.Length).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is SocketException || ex is ObjectDisposedException || ex is InvalidOperationException)
                {
                    // 한쪽이 끊었거나 끊었다.
                }
                catch (Exception ex)
                {
                    EmulatorLog.HandlerFailed("중계 연결 #" + ConnectionId, ex);
                }
                finally
                {
                    Close();
                    _relay.Remove(this);
                    _relay.Raise(_relay.ClientDisconnected, new ClientConnectionEventArgs(ConnectionId, RemoteEndPoint));
                }
            }

            /// <summary>프레임으로 읽을 수 없는 연결: 끊길 때까지 양쪽 바이트를 그대로 넘긴다.</summary>
            private async Task PassThroughAsync(NetworkStream client, NetworkStream upstream)
            {
                var up = client.CopyToAsync(upstream);
                var down = upstream.CopyToAsync(client);
                await Task.WhenAny(up, down).ConfigureAwait(false);
                Close();
                try
                {
                    await Task.WhenAll(up, down).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException || ex is SocketException || ex is ObjectDisposedException)
                {
                    // 닫으면서 난 것.
                }
            }
        }
    }

    /// <summary>MC 3E 요청 프레임 하나(바이너리 또는 ASCII). 이상 응답을 만들고 주소로 고를 만큼만 읽는다.</summary>
    internal sealed class McRequest
    {
        private const int BinaryHeaderLength = 9;
        private const int AsciiHeaderLength = 18;

        private McRequest(byte[] raw)
        {
            Raw = raw;
        }

        /// <summary>회선에서 읽은 바이트 그대로.</summary>
        public byte[] Raw { get; }

        public bool IsAscii { get; private set; }

        /// <summary>3E 프레임이 아니다(그대로 넘긴다).</summary>
        public bool IsUnknown { get; private set; }

        public ushort Command { get; private set; }

        public ushort Subcommand { get; private set; }

        /// <summary>일괄 읽기·쓰기(0401·1401)의 장치. 그 밖의 명령은 null.</summary>
        public McDevice? Device { get; private set; }

        public int Head { get; private set; }

        public int Points { get; private set; }

        /// <summary>워드 단위 접근(하위 명령 0000). 비트 장치면 한 점이 16비트다.</summary>
        public bool WordUnit { get; private set; }

        public bool IsRead => (Command & 0xFF00) == 0x0400;

        public bool IsWrite => (Command & 0xFF00) == 0x1400;

        private byte Network { get; set; }

        private byte Pc { get; set; }

        private ushort Io { get; set; }

        private byte Station { get; set; }

        public string Describe()
        {
            var text = Command.ToString("X4", CultureInfo.InvariantCulture) + " " + Subcommand.ToString("X4", CultureInfo.InvariantCulture);
            if (Device != null) text += " " + DeviceAddress.Format(Device.Value, Head) + "×" + Points.ToString(CultureInfo.InvariantCulture) + (WordUnit ? string.Empty : "점");
            return (IsAscii ? "ASCII " : string.Empty) + text;
        }

        /// <summary>요청 하나를 읽는다. 끊겼으면 null.</summary>
        public static async Task<McRequest?> ReadAsync(Stream stream)
        {
            var first = new byte[1];
            if (!await ReadExactAsync(stream, first, 0, 1, true).ConfigureAwait(false)) return null;
            return first[0] == (byte)'5'
                ? await ReadAsciiAsync(stream, first[0]).ConfigureAwait(false)
                : await ReadBinaryAsync(stream, first[0]).ConfigureAwait(false);
        }

        /// <summary>응답 하나를 읽는다. 끊겼으면 null.</summary>
        public static async Task<byte[]?> ReadResponseAsync(Stream stream, bool ascii)
        {
            var header = new byte[ascii ? AsciiHeaderLength : BinaryHeaderLength];
            if (!await ReadExactAsync(stream, header, 0, header.Length, true).ConfigureAwait(false)) return null;
            int length;
            if (ascii)
            {
                if (!int.TryParse(Encoding.ASCII.GetString(header, 14, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out length))
                    throw new InvalidDataException("시뮬레이터 ASCII 응답 길이를 읽지 못했다.");
            }
            else
            {
                length = header[7] | (header[8] << 8);
            }

            var frame = new byte[header.Length + length];
            Buffer.BlockCopy(header, 0, frame, 0, header.Length);
            await ReadExactAsync(stream, frame, header.Length, length, false).ConfigureAwait(false);
            return frame;
        }

        /// <summary>이 요청에 대한 이상 종료 응답(오류 정보 포함).</summary>
        public byte[] BuildErrorResponse(ushort endCode)
        {
            if (IsAscii)
            {
                var route = Encoding.ASCII.GetString(Raw, 4, 10); // 네트워크(2) PC(2) I/O(4) 국번(2)
                var payload = endCode.ToString("X4", CultureInfo.InvariantCulture) + route +
                              Command.ToString("X4", CultureInfo.InvariantCulture) + Subcommand.ToString("X4", CultureInfo.InvariantCulture);
                return Encoding.ASCII.GetBytes("D000" + route + payload.Length.ToString("X4", CultureInfo.InvariantCulture) + payload);
            }

            var frame = new byte[BinaryHeaderLength + 2 + 9];
            frame[0] = 0xD0;
            frame[1] = 0x00;
            frame[2] = Network;
            frame[3] = Pc;
            frame[4] = (byte)Io;
            frame[5] = (byte)(Io >> 8);
            frame[6] = Station;
            frame[7] = 2 + 9;
            frame[8] = 0;
            frame[9] = (byte)endCode;
            frame[10] = (byte)(endCode >> 8);
            frame[11] = Network;
            frame[12] = Pc;
            frame[13] = (byte)Io;
            frame[14] = (byte)(Io >> 8);
            frame[15] = Station;
            frame[16] = (byte)Command;
            frame[17] = (byte)(Command >> 8);
            frame[18] = (byte)Subcommand;
            frame[19] = (byte)(Subcommand >> 8);
            return frame;
        }

        private static async Task<McRequest> ReadBinaryAsync(Stream stream, byte first)
        {
            var header = new byte[BinaryHeaderLength];
            header[0] = first;
            await ReadExactAsync(stream, header, 1, header.Length - 1, false).ConfigureAwait(false);
            if (header[0] != 0x50 || header[1] != 0x00) return new McRequest(header) { IsUnknown = true };

            var length = header[7] | (header[8] << 8);
            var raw = new byte[header.Length + length];
            Buffer.BlockCopy(header, 0, raw, 0, header.Length);
            await ReadExactAsync(stream, raw, header.Length, length, false).ConfigureAwait(false);
            var request = new McRequest(raw)
            {
                Network = header[2],
                Pc = header[3],
                Io = (ushort)(header[4] | (header[5] << 8)),
                Station = header[6],
            };

            // 요청 데이터: 감시 타이머(2), 명령(2), 하위 명령(2), 장치 데이터.
            var p = header.Length;
            if (length >= 6)
            {
                request.Command = (ushort)(raw[p + 2] | (raw[p + 3] << 8));
                request.Subcommand = (ushort)(raw[p + 4] | (raw[p + 5] << 8));
            }

            // 일괄 읽기·쓰기: 머리 번호(3), 장치 코드(1), 점수(2).
            if (length >= 12 && IsBatch(request.Command, request.Subcommand) &&
                McDeviceInfo.TryFromBinaryCode(raw[p + 9], out var device))
            {
                request.Device = device;
                request.Head = raw[p + 6] | (raw[p + 7] << 8) | (raw[p + 8] << 16);
                request.Points = raw[p + 10] | (raw[p + 11] << 8);
                request.WordUnit = request.Subcommand == 0x0000;
            }

            return request;
        }

        private static async Task<McRequest> ReadAsciiAsync(Stream stream, byte first)
        {
            var header = new byte[AsciiHeaderLength];
            header[0] = first;
            await ReadExactAsync(stream, header, 1, header.Length - 1, false).ConfigureAwait(false);
            var text = Encoding.ASCII.GetString(header);
            if (!text.StartsWith("5000", StringComparison.Ordinal) ||
                !int.TryParse(text.Substring(14, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var length))
            {
                return new McRequest(header) { IsUnknown = true };
            }

            var raw = new byte[header.Length + length];
            Buffer.BlockCopy(header, 0, raw, 0, header.Length);
            await ReadExactAsync(stream, raw, header.Length, length, false).ConfigureAwait(false);
            var request = new McRequest(raw) { IsAscii = true };

            // 요청 데이터: 감시 타이머(4), 명령(4), 하위 명령(4), 장치 데이터.
            var payload = Encoding.ASCII.GetString(raw, header.Length, length);
            if (payload.Length >= 12 &&
                ushort.TryParse(payload.Substring(4, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var command) &&
                ushort.TryParse(payload.Substring(8, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var subcommand))
            {
                request.Command = command;
                request.Subcommand = subcommand;
            }

            // 일괄 읽기·쓰기: 장치 코드(2), 머리 번호(6, 장치에 따라 16진·10진), 점수(4, 16진).
            if (payload.Length >= 24 && IsBatch(request.Command, request.Subcommand) &&
                McDeviceInfo.TryFromAsciiCode(payload.Substring(12, 2), out var device))
            {
                var style = McDeviceInfo.UsesHexNumberInAscii(device) ? NumberStyles.AllowHexSpecifier : NumberStyles.None;
                if (int.TryParse(payload.Substring(14, 6), style, CultureInfo.InvariantCulture, out var head) &&
                    int.TryParse(payload.Substring(20, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var points))
                {
                    request.Device = device;
                    request.Head = head;
                    request.Points = points;
                    request.WordUnit = request.Subcommand == 0x0000;
                }
            }

            return request;
        }

        private static bool IsBatch(ushort command, ushort subcommand) =>
            (command == 0x0401 || command == 0x1401) && (subcommand == 0x0000 || subcommand == 0x0001);

        /// <summary>정한 만큼 읽는다. 처음부터 끊겼고 <paramref name="allowEnd"/>면 false, 중간에 끊기면 <see cref="IOException"/>.</summary>
        private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, int offset, int count, bool allowEnd)
        {
            var done = 0;
            while (done < count)
            {
                var read = await stream.ReadAsync(buffer, offset + done, count - done).ConfigureAwait(false);
                if (read == 0)
                {
                    if (done == 0 && allowEnd) return false;
                    throw new IOException("프레임 중간에 연결이 끊겼다.");
                }

                done += read;
            }

            return true;
        }
    }
}
