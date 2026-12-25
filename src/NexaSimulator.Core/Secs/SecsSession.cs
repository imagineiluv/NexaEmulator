using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NexaGEM.Abstractions;
using NexaGEM.Abstractions.Exceptions;
using NexaGEM.SecsCore;
using NexaGEM.SecsCore.Hsms;
using NexaGEM.SecsCore.SecsII;

namespace NexaSimulator.Secs
{
    /// <summary>받은 요청에 스스로 답하는 방식.</summary>
    public enum AutoReplyMode
    {
        /// <summary>답하지 않는다. 사람이 응답 메시지를 골라 보낸다.</summary>
        Off,

        /// <summary>SMD에서 그 요청에 AutoReply가 켜져 있을 때만 답한다.</summary>
        Marked,

        /// <summary>SMD에 응답 정의가 있으면 답한다. 없으면 S1F1과 S1F13에만 기본 답을 보낸다.</summary>
        All,
    }

    /// <summary>자동 응답을 일부러 틀리게 보내는 방식(통신 이상 흉내).</summary>
    public enum ReplyFault
    {
        /// <summary>바르게 답한다.</summary>
        None,

        /// <summary>요청과 다른 SystemBytes로 답한다. 상대는 답을 못 받은 것으로 보고 T3이 지난다.</summary>
        WrongSystemBytes,

        /// <summary>답 대신 S9F1(모르는 Device ID)을 보낸다.</summary>
        S9F1,

        /// <summary>답 대신 S9F3(모르는 Stream)을 보낸다.</summary>
        S9F3,

        /// <summary>답 대신 S9F5(모르는 Function)를 보낸다.</summary>
        S9F5,

        /// <summary>답 대신 S9F7(틀린 데이터)을 보낸다.</summary>
        S9F7,

        /// <summary>답 대신 S9F11(너무 긴 데이터)을 보낸다.</summary>
        S9F11,
    }

    /// <summary>연결 설정.</summary>
    public sealed class SecsSessionSettings
    {
        /// <summary>시뮬레이터가 맡을 역할.</summary>
        public EquipmentRole Role { get; set; } = EquipmentRole.Equipment;

        /// <summary>접속하는 쪽(Active)인지 기다리는 쪽(Passive)인지.</summary>
        public ConnectionMode Mode { get; set; } = ConnectionMode.Passive;

        /// <summary>주소. Passive면 받을 주소.</summary>
        public string Address { get; set; } = "127.0.0.1";

        /// <summary>포트.</summary>
        public int Port { get; set; } = 5000;

        /// <summary>Device ID(Session ID).</summary>
        public ushort DeviceId { get; set; }

        /// <summary>응답 제한(초).</summary>
        public int T3 { get; set; } = 45;

        /// <summary>다시 접속하는 간격(초).</summary>
        public int T5 { get; set; } = 10;

        /// <summary>제어 응답 제한(초).</summary>
        public int T6 { get; set; } = 5;

        /// <summary>Select 제한(초).</summary>
        public int T7 { get; set; } = 10;

        /// <summary>글자 사이 제한(초).</summary>
        public int T8 { get; set; } = 5;

        /// <summary>링크 테스트 간격(초). 0이면 보내지 않는다.</summary>
        public int LinkTest { get; set; } = 30;

        /// <summary>연결되면 S1F13을 먼저 보낸다.</summary>
        public bool SendS1F13 { get; set; }

        /// <summary>같은 값의 사본.</summary>
        public SecsSessionSettings Copy() => (SecsSessionSettings)MemberwiseClone();

        /// <summary>쓸 수 없는 값이 있으면 무엇이 틀렸는지 적는다. 없으면 null.</summary>
        public string? Problem()
        {
            if (string.IsNullOrWhiteSpace(Address)) return "주소를 적어야 한다.";
            if (Port < 1 || Port > 65535) return "포트는 1~65535 사이여야 한다.";
            if (DeviceId > 0x7FFF) return "Device ID는 0~32767 사이여야 한다.";
            foreach (var timer in new[] { ("T3", T3), ("T5", T5), ("T6", T6), ("T7", T7), ("T8", T8) })
            {
                if (timer.Item2 < 1 || timer.Item2 > 3600) return timer.Item1 + "은 1~3600초 사이여야 한다.";
            }

            return LinkTest < 0 || LinkTest > 3600 ? "링크 테스트 간격은 0~3600초 사이여야 한다." : null;
        }
    }

    /// <summary>HSMS 연결 하나. 끊기면 멈출 때까지 스스로 다시 붙는다. GEM 절차는 하지 않고 메시지만 주고받는다.</summary>
    /// <remarks>이벤트는 통신 스레드에서 난다.</remarks>
    public sealed class SecsSession : IAsyncDisposable
    {
        /// <summary>답을 기다리는 요청을 이만큼만 기억한다.</summary>
        private const int MaxWaiting = 100;

        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private readonly object _gate = new object();
        private readonly List<SecsMessage> _waiting = new List<SecsMessage>();
        /// <summary>이쪽에서 보내고 아직 답을 받지 못한 요청. 보낸 차례다.</summary>
        private readonly List<LogEntry> _asked = new List<LogEntry>();
        private Task _work = Task.CompletedTask;
        private volatile SecsConnection? _open;
        private volatile CancellationTokenSource? _link;
        private volatile bool _dropped;
        private int _replyDelayMs;
        private int _replyFault;
        private volatile bool _holdSelect;

        public SecsSession(SecsSessionSettings settings)
        {
            Settings = (settings ?? throw new ArgumentNullException(nameof(settings))).Copy();
            var problem = Settings.Problem();
            if (problem is not null) throw new ArgumentException(problem, nameof(settings));
        }

        /// <summary>자동 응답을 이만큼 늦춘다(통신 이상 흉내). 도는 중에 바꿔도 된다. 0이면 바로 답한다.</summary>
        public TimeSpan ReplyDelay
        {
            get => TimeSpan.FromMilliseconds(Volatile.Read(ref _replyDelayMs));
            set => Volatile.Write(ref _replyDelayMs, (int)Math.Max(0, Math.Min(int.MaxValue, value.TotalMilliseconds)));
        }

        /// <summary>자동 응답을 틀리게 보내는 방식(통신 이상 흉내). 도는 중에 바꿔도 된다.</summary>
        public ReplyFault ReplyFault
        {
            get => (ReplyFault)Volatile.Read(ref _replyFault);
            set => Volatile.Write(ref _replyFault, (int)value);
        }

        /// <summary>
        /// 켜면 다음 연결부터 TCP만 붙이고 Select를 하지 않는다(통신 이상 흉내). Passive면 상대의 Select 요청에 답하지 않고,
        /// Active면 Select 요청을 보내지 않는다. 상대의 T7이 지나 끊기는지 볼 때 쓴다.
        /// 상대가 끊지 않으면 이쪽 T7의 두 배가 지난 뒤 이쪽에서 끊고 다시 붙는다.
        /// </summary>
        public bool HoldSelect
        {
            get => _holdSelect;
            set => _holdSelect = value;
        }

        /// <summary>지금 연결을 끊는다(통신 이상 흉내). 멈추지는 않아서 곧 다시 기다리거나 접속한다. 연결이 없으면 거짓.</summary>
        public bool Drop()
        {
            var link = _link;
            if (link is null) return false;
            _dropped = true;
            try
            {
                link.Cancel();
            }
            catch (ObjectDisposedException)
            {
                return false;
            }

            return true;
        }

        /// <summary>연결 설정.</summary>
        public SecsSessionSettings Settings { get; }

        /// <summary>연결되어 있는지.</summary>
        public bool IsConnected => _open is not null;

        /// <summary>연결 상태가 바뀜. 연결됐는지와 설명.</summary>
        public event Action<bool, string>? StateChanged;

        /// <summary>메시지가 오감.</summary>
        public event Action<LogEntry>? Message;

        /// <summary>보낸 요청의 답이 T3 안에 오지 않음. 그 요청의 SystemBytes.</summary>
        public event Action<uint>? NoReply;

        /// <summary>받은 요청에 보낼 답을 고른다. null이면 답하지 않는다.</summary>
        public Func<SecsMessage, Task<SecsMessage?>>? ReplyPicker { get; set; }

        /// <summary>연결을 시작한다. 한 번만 부른다.</summary>
        public void Start() => _work = Task.Run(() => RunAsync(_stop.Token));

        /// <summary>SMD 정의에 적힌 값으로 보낸다.</summary>
        public Task<SecsMessage?> SendAsync(SmdMessage definition) =>
            SendAsync(definition.Stream, definition.Function, definition.Wait, definition.Body?.ToItem(sending: true), definition.Name);

        /// <summary>
        /// 보낸다. 요청(홀수 Function)은 새 SystemBytes로 보내고, W 비트가 있으면 답을 기다려 돌려준다.
        /// 응답(짝수 Function)은 상대가 보내고 아직 답을 받지 못한 요청 가운데 가장 최근 것의 SystemBytes로 보낸다.
        /// </summary>
        public async Task<SecsMessage?> SendAsync(byte stream, byte function, bool wait, Item? body, string? name = null)
        {
            var connection = _open ?? throw new InvalidOperationException("연결되어 있지 않다.");
            if ((function & 1) == 1)
                return await AskAsync(connection, new SecsMessage(stream, function, wait, body, name), _stop.Token).ConfigureAwait(false);

            var request = TakeWaiting(stream, function);
            if (request is null)
            {
                throw new InvalidOperationException(function == 0
                    ? "S" + stream + "F0으로 답할 요청이 없다. 상대가 S" + stream + " 요청을 보낸 뒤에 보낸다."
                    : "S" + stream + "F" + function + "으로 답할 요청(S" + stream + "F" + (function - 1) + ")이 없다. 상대가 요청을 보낸 뒤에 보낸다.");
            }

            await connection.SendAsync(Reply(request, function, body), _stop.Token).ConfigureAwait(false);
            return null;
        }

        /// <summary>이 응답으로 답할 요청이 와 있는지.</summary>
        public bool CanReply(byte stream, byte function)
        {
            lock (_gate) return _waiting.Any(m => Answers(m, stream, function));
        }

        /// <summary>요청은 나갔고 답만 T3 안에 오지 않았는지. 보내지 못한 것과 다르다(다시 보내면 상대가 두 번 받는다).</summary>
        public static bool IsNoReply(Exception ex) => ex is SecsTimeoutException timeout && timeout.TimerName == "T3";

        /// <summary>요청을 보내고 답을 기다린다. T3이 지나면 어느 요청이었는지 알린다.</summary>
        private async Task<SecsMessage?> AskAsync(SecsConnection connection, SecsMessage message, CancellationToken stop)
        {
            try
            {
                return await connection.SendAsync(message, stop).ConfigureAwait(false);
            }
            catch (SecsTimeoutException ex) when (IsNoReply(ex))
            {
                // 예외에는 SystemBytes가 없다. T3은 모두 같으므로 같은 SxFy 가운데 먼저 보낸 것이 먼저 지난다.
                LogEntry? late;
                lock (_gate)
                {
                    late = _asked.FirstOrDefault(e => e.Stream == message.Stream && e.Function == message.Function);
                    if (late is not null) _asked.Remove(late);
                }

                if (late?.SystemBytes is uint systemBytes) NoReply?.Invoke(systemBytes);
                throw;
            }
        }

        /// <summary>오간 메시지에서 답을 기다리는 요청을 적어 두고, 답이 오면 지운다.</summary>
        private void OnSeen(LogEntry entry)
        {
            lock (_gate)
            {
                if (entry.Direction == LogDirection.Sent && entry.Wait && entry.Function % 2 == 1)
                {
                    if (_asked.Count >= MaxWaiting) _asked.RemoveAt(0);
                    _asked.Add(entry);
                }
                else if (entry.Direction == LogDirection.Received && entry.Function % 2 == 0)
                {
                    _asked.RemoveAll(e => e.SystemBytes == entry.SystemBytes);
                }
            }

            Message?.Invoke(entry);
        }

        /// <summary>예외를 화면에 보일 글로 바꾼다.</summary>
        public static string Explain(Exception ex)
        {
            if (ex is SecsTimeoutException timeout && !string.IsNullOrEmpty(timeout.TimerName)) return timeout.TimerName + " 시간이 지났다.";
            if (ex is SecsException && ex.InnerException is SocketException socket) return socket.Message;
            if (ex is AggregateException many && many.InnerException is not null) return Explain(many.InnerException);
            return ex.Message;
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            _stop.Cancel();
            try
            {
                await _work.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 멈추는 중의 예외는 알릴 곳이 없다.
            }
        }

        private static bool Answers(SecsMessage request, byte stream, byte function) =>
            request.Stream == stream && (function == 0 || request.Function == function - 1);

        // SxF0(중단)은 요청의 Function과 관계없이 0으로, 본문 없이 보낸다.
        private static SecsMessage Reply(SecsMessage request, byte function, Item? body) =>
            function == 0 ? request.CreateAbort() : request.CreateReply(body);

        private SecsMessage? TakeWaiting(byte stream, byte function)
        {
            lock (_gate)
            {
                var index = _waiting.FindLastIndex(m => Answers(m, stream, function));
                if (index < 0) return null;
                var request = _waiting[index];
                _waiting.RemoveAt(index);
                return request;
            }
        }

        private bool TakeWaiting(SecsMessage request)
        {
            lock (_gate) return _waiting.Remove(request);
        }

        private async Task RunAsync(CancellationToken stop)
        {
            var passive = Settings.Mode == ConnectionMode.Passive;
            var where = Settings.Address + ":" + Settings.Port;
            while (!stop.IsCancellationRequested)
            {
                // 전송 계층이 주소 재사용을 켜서, 다른 프로그램이 쓰는 포트도 조용히 열린다. 먼저 확인한다.
                var taken = passive && IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(l => l.Port == Settings.Port);
                var wait = passive ? TimeSpan.FromSeconds(taken ? 2 : 0.5) : TimeSpan.FromSeconds(Math.Max(Settings.T5, 1));
                StateChanged?.Invoke(false, taken
                    ? "포트 " + Settings.Port + "을 다른 프로그램이 쓰고 있다. 비면 다시 연다."
                    : passive ? where + "에서 접속을 기다린다." : where + "에 접속하는 중이다.");
                if (!taken)
                {
                    string reason;
                    try
                    {
                        var hold = HoldSelect;
                        if (hold) await HoldAsync(stop).ConfigureAwait(false);
                        else await ConnectOnceAsync(stop).ConfigureAwait(false);
                        reason = hold ? "Select 없이 붙어 있던 연결이 끊겼다." : "연결이 끊겼다.";
                    }
                    catch (Exception ex)
                    {
                        reason = Explain(ex);
                    }

                    if (stop.IsCancellationRequested) return;
                    if (_dropped) reason = "연결을 끊었다.";
                    _dropped = false;
                    StateChanged?.Invoke(false, passive
                        ? reason + " 다시 기다린다."
                        : reason + " " + wait.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + "초 뒤 다시 접속한다.");
                }

                try
                {
                    await Task.Delay(wait, stop).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        private async Task ConnectOnceAsync(CancellationToken stop)
        {
            var hsms = new HsmsTransport(Options.Create(new HsmsOptions
            {
                Mode = Settings.Mode,
                Endpoint = Settings.Address + ":" + Settings.Port,
                SessionId = Settings.DeviceId,
                AutoReconnect = false,
                T3 = TimeSpan.FromSeconds(Settings.T3),
                T5 = TimeSpan.FromSeconds(Settings.T5),
                T6 = TimeSpan.FromSeconds(Settings.T6),
                T7 = TimeSpan.FromSeconds(Settings.T7),
                T8 = TimeSpan.FromSeconds(Settings.T8),
                LinktestInterval = TimeSpan.FromSeconds(Settings.LinkTest),
            }));
            var tap = new TapTransport(hsms, OnSeen);
            await using var connection = new SecsConnection(
                tap, new SecsIICodec(), SystemTimeProvider.Instance,
                new SecsConnectionOptions { SessionId = Settings.DeviceId, T3 = TimeSpan.FromSeconds(Settings.T3), ReplyS9OnDecodeError = true });
            // 끊기(Drop)는 이 연결만 그만두게 한다.
            using var link = CancellationTokenSource.CreateLinkedTokenSource(stop);
            stop = link.Token;
            await connection.ConnectAsync(stop).ConfigureAwait(false);
            _link = link;
            _open = connection;
            try
            {
                StateChanged?.Invoke(true, "연결되었다(HSMS Selected).");
                if (Settings.SendS1F13) _ = EstablishAsync(connection);
                await foreach (var message in connection.ReceiveAsync(stop).ConfigureAwait(false))
                {
                    if (!message.ReplyExpected) continue;
                    lock (_gate)
                    {
                        if (_waiting.Count >= MaxWaiting) _waiting.RemoveAt(0);
                        _waiting.Add(message);
                    }

                    _ = ReplyAsync(connection, message);
                }
            }
            finally
            {
                _open = null;
                _link = null;
                lock (_gate)
                {
                    _waiting.Clear();
                    _asked.Clear();
                }
            }
        }

        /// <summary>TCP만 붙이고 아무것도 보내지 않는다. 상대가 끊거나 멈출 때까지 기다린다.</summary>
        private async Task HoldAsync(CancellationToken stop)
        {
            TcpClient client;
            if (Settings.Mode == ConnectionMode.Passive)
            {
                var listener = new TcpListener(IPAddress.TryParse(Settings.Address, out var address) ? address : IPAddress.Any, Settings.Port);
                listener.Start();
                try
                {
                    using (stop.Register(listener.Stop)) client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is ObjectDisposedException || ex is SocketException || ex is InvalidOperationException)
                {
                    stop.ThrowIfCancellationRequested();
                    throw new IOException(ex.Message, ex);
                }
                finally
                {
                    listener.Stop();
                }
            }
            else
            {
                client = new TcpClient();
                try
                {
                    using (stop.Register(client.Close)) await client.ConnectAsync(Settings.Address, Settings.Port).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is ObjectDisposedException || ex is SocketException || ex is InvalidOperationException)
                {
                    client.Close();
                    stop.ThrowIfCancellationRequested();
                    throw new IOException(ex.Message, ex);
                }
            }

            using (client)
            {
                StateChanged?.Invoke(false, "TCP만 붙였다. Select를 하지 않고 상대가 끊기를(T7) 기다린다.");
                var buffer = new byte[1024];
                // 끊기(Drop)와 제한 시간도 이 연결만 그만두게 한다.
                using var link = CancellationTokenSource.CreateLinkedTokenSource(stop);
                link.CancelAfter(TimeSpan.FromSeconds(Settings.T7 * 2));
                _link = link;
                using (link.Token.Register(client.Close))
                {
                    try
                    {
                        // 상대가 보내는 것(Select 요청 등)은 읽어서 버린다.
                        while (await client.GetStream().ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false) > 0)
                        {
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is SocketException || ex is InvalidOperationException)
                    {
                        // 상대가 끊었거나 이쪽이 멈췄다.
                    }
                    finally
                    {
                        _link = null;
                    }
                }
            }
        }

        /// <summary>S9Fx 본문에 넣는 요청의 머리 10바이트.</summary>
        private byte[] HeaderOf(SecsMessage request)
        {
            var header = new byte[10];
            BinaryPrimitives.WriteUInt16BigEndian(header, request.DeviceId ?? Settings.DeviceId);
            header[2] = (byte)(request.Stream | (request.ReplyExpected ? 0x80 : 0));
            header[3] = request.Function;
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(6), request.SystemBytes);
            return header;
        }

        private SecsMessage Faulty(SecsMessage request, SecsMessage reply)
        {
            switch (ReplyFault)
            {
                case ReplyFault.None: return reply;
                case ReplyFault.WrongSystemBytes: return reply.WithSystemBytes(unchecked(reply.SystemBytes + 1));
                case ReplyFault.S9F1: return new SecsMessage(9, 1, false, Item.B(HeaderOf(request)));
                case ReplyFault.S9F3: return new SecsMessage(9, 3, false, Item.B(HeaderOf(request)));
                case ReplyFault.S9F5: return new SecsMessage(9, 5, false, Item.B(HeaderOf(request)));
                case ReplyFault.S9F7: return new SecsMessage(9, 7, false, Item.B(HeaderOf(request)));
                default: return new SecsMessage(9, 11, false, Item.B(HeaderOf(request)));
            }
        }

        private async Task EstablishAsync(SecsConnection connection)
        {
            try
            {
                await AskAsync(connection, new SecsMessage(1, 13, true, ReplyFinder.Identity(Settings.Role)), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (_open == connection) StateChanged?.Invoke(true, "S1F13에 답이 없다: " + Explain(ex));
            }
        }

        // 기다리는 곳이 없는 작업이라 모든 예외를 여기서 알린다.
        private async Task ReplyAsync(SecsConnection connection, SecsMessage request)
        {
            try
            {
                var pick = ReplyPicker;
                if (pick is null) return;
                var reply = await pick(request).ConfigureAwait(false);
                var delay = ReplyDelay;
                if (reply is not null && delay > TimeSpan.Zero) await Task.Delay(delay, _stop.Token).ConfigureAwait(false);
                // 그사이 사람이 먼저 답했으면 보내지 않는다.
                if (reply is null || !TakeWaiting(request)) return;
                await connection.SendAsync(Faulty(request, reply)).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (_open == connection) StateChanged?.Invoke(true, request.ToSxFy() + "에 자동으로 답하지 못했다: " + Explain(ex));
            }
        }

        /// <summary>오가는 프레임을 그대로 넘기면서 풀어서 알린다. 실제로 보낸 SystemBytes까지 기록하려고 전송 계층에서 본다.</summary>
        private sealed class TapTransport : ITransport
        {
            private const int HeaderSize = 10;

            private readonly SecsIICodec _codec = new SecsIICodec();
            private readonly ITransport _inner;
            private readonly Action<LogEntry> _seen;

            public TapTransport(ITransport inner, Action<LogEntry> seen)
            {
                _inner = inner;
                _seen = seen;
            }

            public event EventHandler<ConnectionStateChangedEventArgs>? StateChanged
            {
                add => _inner.StateChanged += value;
                remove => _inner.StateChanged -= value;
            }

            public ConnectionState State => _inner.State;

            public Task OpenAsync(CancellationToken cancellationToken = default) => _inner.OpenAsync(cancellationToken);

            public Task CloseAsync(CancellationToken cancellationToken = default) => _inner.CloseAsync(cancellationToken);

            public ValueTask DisposeAsync() => _inner.DisposeAsync();

            public Task SendFrameAsync(ReadOnlyMemory<byte> frame, CancellationToken cancellationToken = default)
            {
                // 답이 먼저 기록되지 않게 보내기 전에 알린다. 버퍼는 보낸 뒤 다시 쓰이므로 여기서 바로 푼다.
                if (_inner.State == ConnectionState.Selected) Tell(LogDirection.Sent, frame.Span);
                return _inner.SendFrameAsync(frame, cancellationToken);
            }

            public async IAsyncEnumerable<ReadOnlyMemory<byte>> ReceiveFramesAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
            {
                await foreach (var frame in _inner.ReceiveFramesAsync(cancellationToken).ConfigureAwait(false))
                {
                    Tell(LogDirection.Received, frame.Span);
                    yield return frame;
                }
            }

            private void Tell(LogDirection direction, ReadOnlySpan<byte> frame)
            {
                if (frame.Length < HeaderSize) return;
                var stream = (byte)(frame[2] & 0x7F);
                var function = frame[3];
                var wait = (frame[2] & 0x80) != 0;
                var systemBytes = BinaryPrimitives.ReadUInt32BigEndian(frame.Slice(6));
                NamedItem? body = null;
                string? problem = null;
                try
                {
                    var root = _codec.DecodeBody(stream, function, wait, systemBytes, frame.Slice(HeaderSize)).Root;
                    body = root is null ? null : NamedItem.From(root);
                }
                catch (SecsDecodeException)
                {
                    problem = "본문을 풀지 못했다: " + BitConverter.ToString(frame.Slice(HeaderSize).ToArray()).Replace("-", string.Empty);
                }

                _seen(new LogEntry(
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture), direction, stream, function, wait, systemBytes, body, problem));
            }
        }
    }

    /// <summary>받은 요청에 보낼 답을 SMD에서 찾는다.</summary>
    public static class ReplyFinder
    {
        /// <summary>S1F13과 S1F14에 넣는 이름표. 호스트는 빈 리스트를 보낸다(E5).</summary>
        public static Item Identity(EquipmentRole role) =>
            role == EquipmentRole.Host ? Item.L() : Item.L(Item.A("NEXASIM"), Item.A("1.0"));

        /// <summary>SMD에 있는 답을 쓴다. <see cref="AutoReplyMode.All"/>에서는 정의가 없어도 S1F1과 S1F13에 기본 답을 만든다.</summary>
        public static SecsMessage? Find(SmdFile file, SecsMessage request, EquipmentRole role, AutoReplyMode mode = AutoReplyMode.All)
        {
            if (mode == AutoReplyMode.Off || !request.IsPrimary) return null;
            if (mode == AutoReplyMode.Marked &&
                !file.Messages.Any(m => m.Stream == request.Stream && m.Function == request.Function && m.AutoReply && !SentOnlyBy(m, role)))
                return null;

            var definition = file.Messages.FirstOrDefault(m => m.Stream == request.Stream && m.Function == request.Function + 1 && m.IsSentBy(role));
            if (definition is not null) return request.CreateReply(definition.Body?.ToItem(sending: true));
            if (mode != AutoReplyMode.All || request.Stream != 1) return null;
            if (request.Function == 1) return request.CreateReply(Identity(role));
            return request.Function == 13 ? request.CreateReply(Item.L(Item.B(0), Identity(role))) : null;
        }

        /// <summary>이 요청의 정의에 적힌 응답 지연. 없으면 0.</summary>
        public static TimeSpan DelayFor(SmdFile file, SecsMessage request, EquipmentRole role) =>
            TimeSpan.FromMilliseconds(file.Messages
                .Where(m => m.Stream == request.Stream && m.Function == request.Function && !SentOnlyBy(m, role))
                .Select(m => m.ReplyDelayMs).FirstOrDefault(ms => ms > 0));

        /// <summary>이 역할만 보내는 메시지인지(그러면 이 역할이 받을 요청이 아니다).</summary>
        private static bool SentOnlyBy(SmdMessage message, EquipmentRole role)
        {
            var other = role == EquipmentRole.Host ? EquipmentRole.Equipment : EquipmentRole.Host;
            return message.IsSentBy(role) && !message.IsSentBy(other);
        }
    }
}
