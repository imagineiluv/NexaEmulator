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
using NexaOps.Common;

namespace NexaEmulator.Runtime
{
    /// <summary>
    /// 클라이언트와 시뮬레이터 사이에서 MC 3E 요청·응답 프레임을 하나씩 넘겨 주는 중계.
    /// 시뮬레이터에는 통신 이상을 넣을 곳이 없어 여기서 넣는다: 응답 지연, 이상 종료 코드 응답, 응답 안 함, 주기 끊기.
    /// 시뮬레이터는 127.0.0.1의 빈 포트에서 받고, 클라이언트는 설정한 주소·포트의 이 중계에 붙는다.
    /// 4E(54 00 / "5400")는 시리얼 번호를 떼어 3E로 시뮬레이터에 넘기고, 응답에 같은 시리얼 번호를 붙여 4E로 돌려준다.
    /// 3E·4E 바이너리(50 00·54 00)와 ASCII("5000"·"5400")가 아닌 프레임이 오면 그 연결은 바이트를 그대로 넘긴다.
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
        private int _timerGeneration;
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
                var generation = ++_timerGeneration;
                var seconds = plan.Faults.DisconnectEverySeconds;
                if (seconds > 0)
                {
                    var period = TimeSpan.FromSeconds(seconds);
                    _disconnectTimer = new Timer(_ =>
                    {
                        // 타이머를 버려도 이미 줄 선 콜백은 돈다. 고장을 바꾼 뒤 늦게 돈 옛 콜백이 새 연결을 끊지 않게 한다.
                        if (Volatile.Read(ref _timerGeneration) != generation) return;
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
                AppLog.HandlerFailed("중계 접속 받기", ex);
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
                    AppLog.HandlerFailed("중계 알림 처리기", ex);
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
                            // 시뮬레이터는 3E만 알아듣는다: 4E는 3E로 바꿔 보내고 응답을 다시 4E로 바꾼다.
                            await upstream.WriteAsync(request.Forward, 0, request.Forward.Length).ConfigureAwait(false);
                            var reading = McRequest.ReadResponseAsync(upstream, request.IsAscii);
                            await WithinAsync(reading, "시뮬레이터 응답이 오지 않았다: " + request.Describe()).ConfigureAwait(false);
                            var read = await reading.ConfigureAwait(false);
                            if (read is null) break;
                            response = request.ToClient(read);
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
                            response = request.Corrupt(response);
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
                    AppLog.HandlerFailed("중계 연결 #" + ConnectionId, ex);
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

                AppLog.Warning("중계 연결 #" + ConnectionId.ToString(CultureInfo.InvariantCulture),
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

    /// <summary>
    /// MC 3E·4E 요청 프레임 하나(바이너리 또는 ASCII). 이상 응답을 만들고 주소로 고를 만큼만 읽는다.
    /// 4E는 서브헤더(54 00 / "5400") 뒤에 시리얼 번호와 고정값(0000)이 더 붙은 것뿐이라, 그것을 떼어 3E로 다루고
    /// 응답(D4 00 / "D400")에 같은 시리얼 번호를 붙여 돌려준다.
    /// </summary>
    internal sealed class McRequest
    {
        private const int BinaryHeaderLength = 9;
        private const int AsciiHeaderLength = 18;

        /// <summary>4E가 3E보다 더 가진 바이트: 시리얼 번호(2)와 고정값(2). ASCII는 그 두 배의 글자.</summary>
        private const int Serial4ELength = 4;

        private McRequest(byte[] raw)
        {
            Raw = raw;
            Forward = raw;
        }

        /// <summary>회선에서 읽은 바이트 그대로(프레임으로 읽지 못하면 거기까지).</summary>
        public byte[] Raw { get; }

        /// <summary>시뮬레이터에 보낼 3E 프레임. 3E면 <see cref="Raw"/>와 같고, 4E면 시리얼 번호를 뗀 것이다.</summary>
        public byte[] Forward { get; private set; }

        /// <summary>4E 프레임이다.</summary>
        public bool Is4E => Serial != null;

        /// <summary>4E의 시리얼 번호(바이너리 2바이트, ASCII 4글자). 3E면 null.</summary>
        private byte[]? Serial { get; set; }

        public bool IsAscii { get; private set; }

        /// <summary>3E·4E 프레임이 아니다(그대로 넘긴다).</summary>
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
            return (Is4E ? "4E " : string.Empty) + (IsAscii ? "ASCII " : string.Empty) + text;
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
        public static byte[] Corrupt(byte[] response, bool ascii) => Corrupt(response, ascii, false);

        /// <summary>클라이언트에 보낼 응답(<see cref="ToClient"/>를 거친 것)을 깨뜨린 복사본.</summary>
        public byte[] Corrupt(byte[] response) => Corrupt(response, IsAscii, Is4E);

        private static byte[] Corrupt(byte[] response, bool ascii, bool frame4E)
        {
            var copy = (byte[])response.Clone();
            var dataStart = (ascii ? AsciiHeaderLength + 4 : BinaryHeaderLength + 2) + (frame4E ? (ascii ? 2 : 1) * Serial4ELength : 0);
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

        /// <summary>
        /// 시뮬레이터의 3E 응답을 클라이언트가 보낸 프레임에 맞춘다. 3E면 그대로, 4E면 서브헤더를 D4 00("D400")으로 바꾸고
        /// 요청의 시리얼 번호와 고정값 0000을 그 뒤에 넣는다.
        /// </summary>
        public byte[] ToClient(byte[] response)
        {
            var serial = Serial;
            if (serial is null || response.Length < (IsAscii ? 4 : 2)) return response;
            var head = IsAscii ? Encoding.ASCII.GetBytes("D400") : new byte[] { 0xD4, 0x00 };
            var fixedZero = IsAscii ? Encoding.ASCII.GetBytes("0000") : new byte[2];
            var frame = new byte[response.Length + serial.Length + fixedZero.Length];
            Buffer.BlockCopy(head, 0, frame, 0, head.Length);
            Buffer.BlockCopy(serial, 0, frame, head.Length, serial.Length);
            Buffer.BlockCopy(fixedZero, 0, frame, head.Length + serial.Length, fixedZero.Length);
            Buffer.BlockCopy(response, head.Length, frame, head.Length + serial.Length + fixedZero.Length, response.Length - head.Length);
            return frame;
        }

        /// <summary>이 요청에 대한 이상 종료 응답(오류 정보 포함). 클라이언트가 보낸 프레임(3E·4E)에 맞춘다.</summary>
        public byte[] BuildErrorResponse(ushort endCode) => ToClient(BuildErrorResponse3E(endCode));

        private byte[] BuildErrorResponse3E(ushort endCode)
        {
            if (IsAscii)
            {
                var route = Encoding.ASCII.GetString(Forward, 4, 10); // 네트워크(2) PC(2) I/O(4) 국번(2)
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
            byte[]? serial = null;
            byte[]? fixedPart = null;
            if (header[0] == 0x54 && header[1] == 0x00)
            {
                // 4E: 54 00, 시리얼 번호(2), 고정값(2), 그 뒤는 3E와 같다. 3E 머리로 바꿔 읽는다.
                var rest = new byte[Serial4ELength];
                await ReadExactAsync(stream, rest, 0, rest.Length, false).ConfigureAwait(false);
                serial = new[] { header[2], header[3] };
                fixedPart = new[] { header[4], header[5] };
                var header3E = new byte[BinaryHeaderLength];
                header3E[0] = 0x50;
                Buffer.BlockCopy(header, 2 + Serial4ELength, header3E, 2, header.Length - 2 - Serial4ELength);
                Buffer.BlockCopy(rest, 0, header3E, header.Length - Serial4ELength, rest.Length);
                header = header3E;
            }
            else if (header[0] != 0x50 || header[1] != 0x00)
            {
                return new McRequest(header) { IsUnknown = true };
            }

            var length = header[7] | (header[8] << 8);
            var raw = new byte[header.Length + length];
            Buffer.BlockCopy(header, 0, raw, 0, header.Length);
            await ReadExactAsync(stream, raw, header.Length, length, false).ConfigureAwait(false);
            var request = new McRequest(serial is null ? raw : With4E(raw, 2, new byte[] { 0x54, 0x00 }, serial, fixedPart!))
            {
                Forward = raw,
                Serial = serial,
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
            byte[]? serial = null;
            byte[]? fixedPart = null;
            if (text.StartsWith("5400", StringComparison.Ordinal))
            {
                // 4E: "5400", 시리얼 번호(4글자), 고정값(4글자), 그 뒤는 3E와 같다. 3E 머리로 바꿔 읽는다.
                var rest = new byte[2 * Serial4ELength];
                await ReadExactAsync(stream, rest, 0, rest.Length, false).ConfigureAwait(false);
                serial = Encoding.ASCII.GetBytes(text.Substring(4, 4));
                fixedPart = Encoding.ASCII.GetBytes(text.Substring(8, 4));
                text = "5000" + text.Substring(4 + 2 * Serial4ELength) + Encoding.ASCII.GetString(rest);
                header = Encoding.ASCII.GetBytes(text);
            }

            if (!text.StartsWith("5000", StringComparison.Ordinal) ||
                !int.TryParse(text.Substring(14, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var length))
            {
                // 4E로 읽기 시작했으면 읽은 바이트를 회선 그대로 되돌려 넘긴다.
                return new McRequest(serial is null ? header : With4E(header, 4, Encoding.ASCII.GetBytes("5400"), serial, fixedPart!)) { IsUnknown = true };
            }

            var raw = new byte[header.Length + length];
            Buffer.BlockCopy(header, 0, raw, 0, header.Length);
            await ReadExactAsync(stream, raw, header.Length, length, false).ConfigureAwait(false);
            var request = new McRequest(serial is null ? raw : With4E(raw, 4, Encoding.ASCII.GetBytes("5400"), serial, fixedPart!))
            {
                IsAscii = true,
                Forward = raw,
                Serial = serial,
            };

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

        /// <summary>3E 프레임의 서브헤더(앞 <paramref name="subheaderLength"/>바이트)를 4E 서브헤더·시리얼 번호·고정값으로 바꾼 것(회선의 바이트 그대로).</summary>
        private static byte[] With4E(byte[] frame3E, int subheaderLength, byte[] subheader, byte[] serial, byte[] fixedPart)
        {
            var frame = new byte[frame3E.Length + serial.Length + fixedPart.Length];
            Buffer.BlockCopy(subheader, 0, frame, 0, subheader.Length);
            Buffer.BlockCopy(serial, 0, frame, subheader.Length, serial.Length);
            Buffer.BlockCopy(fixedPart, 0, frame, subheader.Length + serial.Length, fixedPart.Length);
            Buffer.BlockCopy(frame3E, subheaderLength, frame, subheader.Length + serial.Length + fixedPart.Length, frame3E.Length - subheaderLength);
            return frame;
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
