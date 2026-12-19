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
    /// 시뮬레이터 연결과 응답 읽기는 <see cref="UpstreamTimeout"/> 안에 끝나야 한다. 넘으면 그 클라이언트 연결을 닫고 기록에 남긴다.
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
        private long _appliedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        private readonly Random _random = new Random();
        private Timer? _disconnectTimer;
        private int _disposed;

        public McRelay(IPAddress address, int port, Func<IPEndPoint> target)
        {
            _listener = new TcpListener(address, port);
            _target = target;
        }

        public IPEndPoint LocalEndPoint => (IPEndPoint)_listener.LocalEndpoint;

        /// <summary>시뮬레이터에 붙거나 응답 하나를 받기까지 기다리는 시간. 통신 이상의 응답 지연은 받은 뒤에 넣으므로 여기에 들지 않는다.</summary>
        internal TimeSpan UpstreamTimeout { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>확률을 정한 통신 이상에서 요청마다 0~99를 뽑는다(시험이 바꾼다). 뽑은 값이 확률보다 작으면 넣는다.</summary>
        internal Func<int>? Roll { get; set; }

        /// <summary>통신 이상을 적용하고 지난 시간(시간 창).</summary>
        private TimeSpan SinceApplied =>
            TimeSpan.FromSeconds((System.Diagnostics.Stopwatch.GetTimestamp() - Interlocked.Read(ref _appliedAt)) / (double)System.Diagnostics.Stopwatch.Frequency);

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
                Interlocked.Exchange(ref _appliedAt, System.Diagnostics.Stopwatch.GetTimestamp());
                Interlocked.Exchange(ref _remaining, plan.Faults.Count);
                Interlocked.Exchange(ref _delayNoticed, 0);
                _disconnectTimer?.Dispose();
                _disconnectTimer = null;
                var seconds = plan.Faults.DisconnectEverySeconds;
                if (seconds > 0)
                {
                    var period = TimeSpan.FromSeconds(seconds);
                    _disconnectTimer = new Timer(_ =>
                    {
                        if (plan.Faults.InWindow(SinceApplied)) CloseAll(seconds + "초마다 끊기: 연결을 끊었다.");
                    }, null, period, period);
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
            if (!plan.Faults.InWindow(SinceApplied)) return null;
            if (plan.Faults.Probability < 100 && NextRoll() >= plan.Faults.Probability) return null;
            if (plan.Faults.Count > 0 && Interlocked.Decrement(ref _remaining) < 0) return null;
            return plan.Faults;
        }

        private int NextRoll()
        {
            var roll = Roll;
            if (roll != null) return roll();
            lock (_random) return _random.Next(100);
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
                    await WithinAsync(_upstream.ConnectAsync(target.Address, target.Port), "시뮬레이터(" + target + ")에 붙지 못했다").ConfigureAwait(false);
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
                            var reading = McRequest.ReadResponseAsync(upstream, request.IsAscii);
                            await WithinAsync(reading, "시뮬레이터 응답이 오지 않았다: " + request.Describe()).ConfigureAwait(false);
                            var read = await reading.ConfigureAwait(false);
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
                        if (fault?.Response == FaultResponse.Corrupt)
                        {
                            response = McRequest.Corrupt(response, request.IsAscii);
                            _relay.Notify(this, "깨진 응답: " + request.Describe());
                        }

                        if (fault?.Response == FaultResponse.Partial)
                        {
                            var half = Math.Max(1, response.Length / 2);
                            await client.WriteAsync(response, 0, half).ConfigureAwait(false);
                            await client.FlushAsync().ConfigureAwait(false);
                            _relay.Notify(this, "응답 " + half.ToString(CultureInfo.InvariantCulture) + "/" + response.Length.ToString(CultureInfo.InvariantCulture) +
                                                "바이트만 보내고 끊었다: " + request.Describe());
                            break;
                        }

                        await client.WriteAsync(response, 0, response.Length).ConfigureAwait(false);
                    }
                }
                catch (UpstreamTimeoutException)
                {
                    // 닫고 기록에 남겼다.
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

            /// <summary>
            /// 시뮬레이터 쪽 작업을 <see cref="UpstreamTimeout"/>만큼 기다린다. 넘으면 이 연결을 닫고(작업도 함께 끝난다) 기록에 남긴 뒤
            /// <see cref="UpstreamTimeoutException"/>을 던진다. 끝난 작업의 결과·예외는 부르는 쪽이 그 작업을 기다려 받는다.
            /// </summary>
            private async Task WithinAsync(Task work, string what)
            {
                var timeout = _relay.UpstreamTimeout;
                using (var wait = new CancellationTokenSource())
                {
                    if (await Task.WhenAny(work, Task.Delay(timeout, wait.Token)).ConfigureAwait(false) == work)
                    {
                        wait.Cancel();
                        await work.ConfigureAwait(false);
                        return;
                    }
                }

                EmulatorLog.Warning("중계 연결 #" + ConnectionId.ToString(CultureInfo.InvariantCulture),
                    ((int)timeout.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + "ms 안에 " + what + ". 클라이언트 연결(" + (RemoteEndPoint?.ToString() ?? "주소 모름") + ")을 닫는다.");
                _ = work.ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                Close();
                throw new UpstreamTimeoutException();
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

    /// <summary>시뮬레이터가 제한 시간 안에 붙거나 답하지 않아 연결을 닫았다(기록은 이미 남겼다).</summary>
    internal sealed class UpstreamTimeoutException : Exception
    {
    }

    /// <summary>요청이 읽거나 쓰는 장치 구간 하나. <see cref="Count"/>는 워드 장치면 워드, 비트 장치면 점이다(<see cref="PlcBlock.Overlaps(McDevice, int, int)"/>와 같다).</summary>
    internal readonly struct DeviceRange
    {
        public DeviceRange(McDevice device, int head, int count)
        {
            Device = device;
            Head = head;
            Count = count;
        }

        public McDevice Device { get; }

        public int Head { get; }

        public int Count { get; }

        /// <summary>워드 단위로 적은 구간. 비트 장치면 한 워드가 16점이다.</summary>
        public static DeviceRange Words(McDevice device, int head, int words) =>
            new DeviceRange(device, head, McDeviceInfo.IsBitDevice(device) ? words * 16 : words);

        public override string ToString() =>
            DeviceAddress.Format(Device, Head) + "×" + Count.ToString(CultureInfo.InvariantCulture) + (McDeviceInfo.IsBitDevice(Device) ? "점" : string.Empty);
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

        /// <summary>
        /// 요청이 읽거나 쓰는 장치 구간들: 일괄(0401·1401)은 하나, 랜덤(0403·1402)은 장치마다, 다중 블록(0406·1406)은 블록마다.
        /// Q/L 형식(하위 명령 0000·0001)만 읽는다. 그 밖의 명령이나 읽지 못한 프레임은 비어 있다.
        /// </summary>
        public IReadOnlyList<DeviceRange> Ranges { get; private set; } = Array.Empty<DeviceRange>();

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
            else if (Ranges.Count > 0) text += " " + Ranges[0] + (Ranges.Count > 1 ? " 외 " + (Ranges.Count - 1).ToString(CultureInfo.InvariantCulture) + "곳" : string.Empty);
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
        /// <summary>
        /// 응답을 깨뜨린 복사본: 종료 코드 뒤 데이터를 뒤집는다(바이너리는 비트 반전, ASCII는 16진 글자 x를 F-x로).
        /// 데이터가 없으면(쓰기 응답) 서브헤더를 뒤집는다(D000 → 2FFF).
        /// </summary>
        public static byte[] Corrupt(byte[] response, bool ascii)
        {
            var copy = (byte[])response.Clone();
            var dataStart = ascii ? AsciiHeaderLength + 4 : BinaryHeaderLength + 2;
            var from = copy.Length > dataStart ? dataStart : 0;
            var to = copy.Length > dataStart ? copy.Length : Math.Min(copy.Length, ascii ? 4 : 2);
            for (var i = from; i < to; i++) copy[i] = ascii ? FlipHex(copy[i]) : (byte)~copy[i];
            return copy;
        }

        private static byte FlipHex(byte c)
        {
            int value;
            if (c >= (byte)'0' && c <= (byte)'9') value = c - '0';
            else if (c >= (byte)'A' && c <= (byte)'F') value = c - 'A' + 10;
            else if (c >= (byte)'a' && c <= (byte)'f') value = c - 'a' + 10;
            else return c;
            value = 15 - value;
            return (byte)(value < 10 ? '0' + value : 'A' + value - 10);
        }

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
                request.Ranges = new[] { request.BatchRange() };
            }
            else if (length >= 6)
            {
                request.Ranges = BinaryRanges(request.Command, request.Subcommand, raw, p + 6, p + length);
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
                    request.Ranges = new[] { request.BatchRange() };
                }
            }
            else if (payload.Length >= 12)
            {
                request.Ranges = AsciiRanges(request.Command, request.Subcommand, payload);
            }

            return request;
        }

        /// <summary>일괄 읽기·쓰기의 구간. 워드 단위로 비트 장치를 읽으면 한 점이 16비트다.</summary>
        private DeviceRange BatchRange() =>
            WordUnit ? DeviceRange.Words(Device!.Value, Head, Points) : new DeviceRange(Device!.Value, Head, Points);

        /// <summary>
        /// 바이너리 랜덤·다중 블록 명령의 장치 구간. <paramref name="at"/>은 하위 명령 뒤, <paramref name="end"/>는 프레임 끝이다.
        /// 장치 하나는 머리 번호(3) + 장치 코드(1)다. 프레임이 짧거나 장치 코드를 모르면 거기까지만 돌려준다.
        /// </summary>
        private static IReadOnlyList<DeviceRange> BinaryRanges(ushort command, ushort subcommand, byte[] raw, int at, int end)
        {
            var ranges = new List<DeviceRange>();
            bool Spec(int offset, out McDevice device, out int head)
            {
                device = default;
                head = 0;
                if (offset + 4 > end) return false;
                head = raw[offset] | (raw[offset + 1] << 8) | (raw[offset + 2] << 16);
                return McDeviceInfo.TryFromBinaryCode(raw[offset + 3], out device);
            }

            int Points(int offset) => offset + 2 <= end ? raw[offset] | (raw[offset + 1] << 8) : -1;

            if (command == 0x1402 && subcommand == 0x0001)
            {
                // 비트 단위 랜덤 쓰기: 점수(1), 장치마다 장치(4) + 켜기·끄기(1).
                if (at + 1 > end) return ranges;
                var count = raw[at++];
                for (var i = 0; i < count && Spec(at, out var device, out var head); i++, at += 5) ranges.Add(new DeviceRange(device, head, 1));
                return ranges;
            }

            if (subcommand != 0x0000 || at + 2 > end) return ranges;
            int first = raw[at], second = raw[at + 1];
            at += 2;
            switch (command)
            {
                case 0x0403:
                case 0x1402:
                    // 랜덤 읽기·워드 단위 랜덤 쓰기: 워드 점수(1), 2워드 점수(1), 장치마다 장치(4) [+ 쓸 값 2·4바이트].
                    var write = command == 0x1402;
                    for (var i = 0; i < first + second; i++)
                    {
                        if (!Spec(at, out var device, out var head)) break;
                        var words = i < first ? 1 : 2;
                        ranges.Add(DeviceRange.Words(device, head, words));
                        at += 4 + (write ? words * 2 : 0);
                    }

                    break;
                case 0x0406:
                case 0x1406:
                    // 다중 블록 읽기·쓰기: 워드 블록 수(1), 비트 블록 수(1), 블록마다 장치(4) + 점수(2, 워드) [+ 쓸 값].
                    for (var i = 0; i < first + second; i++)
                    {
                        if (!Spec(at, out var device, out var head)) break;
                        var points = Points(at + 4);
                        if (points < 0) break;
                        ranges.Add(DeviceRange.Words(device, head, points));
                        at += 6 + (command == 0x1406 ? points * 2 : 0);
                    }

                    break;
            }

            return ranges;
        }

        /// <summary>ASCII 랜덤·다중 블록 명령의 장치 구간. 장치 하나는 장치 코드(2) + 머리 번호(6)이고 수는 16진이다.</summary>
        private static IReadOnlyList<DeviceRange> AsciiRanges(ushort command, ushort subcommand, string payload)
        {
            var ranges = new List<DeviceRange>();
            int Hex(int offset, int width) =>
                offset + width <= payload.Length && int.TryParse(payload.Substring(offset, width), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value) ? value : -1;
            bool Spec(int offset, out McDevice device, out int head)
            {
                device = default;
                head = 0;
                if (offset + 8 > payload.Length || !McDeviceInfo.TryFromAsciiCode(payload.Substring(offset, 2), out device)) return false;
                var style = McDeviceInfo.UsesHexNumberInAscii(device) ? NumberStyles.AllowHexSpecifier : NumberStyles.None;
                return int.TryParse(payload.Substring(offset + 2, 6), style, CultureInfo.InvariantCulture, out head);
            }

            var at = 12;
            if (command == 0x1402 && subcommand == 0x0001)
            {
                // 비트 단위 랜덤 쓰기: 점수(2), 장치마다 장치(8) + 켜기·끄기(2).
                var count = Hex(at, 2);
                at += 2;
                for (var i = 0; i < count && Spec(at, out var device, out var head); i++, at += 10) ranges.Add(new DeviceRange(device, head, 1));
                return ranges;
            }

            int first = Hex(at, 2), second = Hex(at + 2, 2);
            if (subcommand != 0x0000 || first < 0 || second < 0) return ranges;
            at += 4;
            switch (command)
            {
                case 0x0403:
                case 0x1402:
                    var write = command == 0x1402;
                    for (var i = 0; i < first + second; i++)
                    {
                        if (!Spec(at, out var device, out var head)) break;
                        var words = i < first ? 1 : 2;
                        ranges.Add(DeviceRange.Words(device, head, words));
                        at += 8 + (write ? words * 4 : 0);
                    }

                    break;
                case 0x0406:
                case 0x1406:
                    for (var i = 0; i < first + second; i++)
                    {
                        if (!Spec(at, out var device, out var head)) break;
                        var points = Hex(at + 8, 4);
                        if (points < 0) break;
                        ranges.Add(DeviceRange.Words(device, head, points));
                        at += 12 + (command == 0x1406 ? points * 4 : 0);
                    }

                    break;
            }

            return ranges;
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
