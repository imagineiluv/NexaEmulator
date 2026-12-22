using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaLogic.Plc.Simulator;

namespace NexaEmulator.Runtime
{
    /// <summary>클라이언트가 보낼 일괄 쓰기 하나(<see cref="PlcDevice.ClientImage"/>): 시작 주소와 워드 또는 비트.</summary>
    internal sealed class ClientFrame
    {
        public ClientFrame(McDevice device, int start, ushort[]? words, bool[]? bits)
        {
            Device = device;
            Start = start;
            Words = words;
            Bits = bits;
        }

        public McDevice Device { get; }

        public int Start { get; }

        public ushort[]? Words { get; }

        public bool[]? Bits { get; }
    }

    /// <summary>클라이언트 쓰기를 보내지 못했거나(붙지 못함, 응답 없음, 끊김) 장치가 이상 종료 코드로 거절했다.</summary>
    public sealed class ClientWriteException : Exception
    {
        public ClientWriteException(string message, Exception? inner = null)
            : base(message, inner)
        {
        }
    }

    /// <summary>
    /// 클라이언트처럼 장치에 MC 3E(바이너리) 일괄 쓰기를 보낸다. 장치가 받는 포트(통신 이상 중계)로 붙으므로 원격 제어·워크플로우의
    /// 에뮬레이터 쓰기와 달리 클라이언트 쓰기로 받아진다: 쓰기 트리거(<c>source: client</c>)가 걸리고, 통신 기록에 "쓰기"로 남고, 통신 이상도 받는다.
    /// 적은 항목이 걸친 워드(비트 장치는 점)만 쓰고, 그 안의 다른 값은 보내기 직전의 메모리 값을 담는다.
    /// 연결 하나를 이어 쓰고, 닫혔으면 다음 쓰기 때 다시 붙는다. 한 번에 쓰기 하나씩 보낸다(여러 스레드에서 불러도 된다).
    /// </summary>
    public sealed class ClientWriter : IDisposable
    {
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

        // 3E 일괄 쓰기 한 번의 한도(워드 960점, 비트 단위 7168점). 넘으면 나눠 보낸다.
        private const int MaxWords = 960;
        private const int MaxBits = 7168;

        private static readonly IReadOnlyDictionary<string, string> NoVariables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private McClient? _client;
        private int _disposed;

        public ClientWriter(PlcDevice device, TimeSpan? timeout = null)
        {
            Device = device ?? throw new ArgumentNullException(nameof(device));
            Timeout = timeout ?? DefaultTimeout;
        }

        public PlcDevice Device { get; }

        /// <summary>붙기와 응답 하나를 기다리는 시간.</summary>
        public TimeSpan Timeout { get; }

        /// <summary>
        /// <c>태그.항목 = 값</c> 줄들(줄바꿈이나 <c>;</c>로 나눔, <see cref="WriteList"/>와 같다)을 쓴다. 값의 자리표시 <c>{태그.항목}</c>은 보내기 전에 지금 값으로 바꾼다.
        /// 블록마다 일괄 쓰기 하나를, 처음 나온 블록 순서대로 보낸다. 쓴 것을 적은 글을 돌려준다.
        /// 이름·값이 틀리면 아무것도 보내지 않고 <see cref="FormatException"/>·<see cref="KeyNotFoundException"/>, 보내다 실패하면 <see cref="ClientWriteException"/>.
        /// </summary>
        public Task<string> WriteAsync(string writes, CancellationToken cancel = default)
        {
            var entries = WriteList.Parse(writes, null);
            if (entries.Count == 0) throw new FormatException("쓸 값이 없다(예: LOT_START_REQ.REQ = 1).");
            return WriteAsync(entries, cancel);
        }

        internal async Task<string> WriteAsync(IReadOnlyList<WriteEntry> entries, CancellationToken cancel)
        {
            var groups = WriteList.Resolve(Device, null, entries, NoVariables);
            foreach (var group in groups) await SendAsync(group.Block, group.Values, cancel).ConfigureAwait(false);
            return WriteList.Describe(groups);
        }

        /// <summary>한 블록의 항목 여러 개를 일괄 쓰기 하나로 보낸다. 값이 틀리면 보내지 않고 <see cref="FormatException"/>.</summary>
        public Task WriteItemsAsync(PlcBlock block, IReadOnlyList<KeyValuePair<PlcItem, string>> values, CancellationToken cancel = default)
        {
            if (block is null) throw new ArgumentNullException(nameof(block));
            if (values is null || values.Count == 0) throw new ArgumentException("쓸 값이 없다.", nameof(values));
            foreach (var pair in values) PlcDevice.NormalizeValue(block, pair.Key, pair.Value);
            return SendAsync(block, values, cancel);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _client?.Dispose();
        }

        private async Task SendAsync(PlcBlock block, IReadOnlyList<KeyValuePair<PlcItem, string>> values, CancellationToken cancel)
        {
            if (Volatile.Read(ref _disposed) != 0) throw new ObjectDisposedException(nameof(ClientWriter));
            await _gate.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                if (_client != null && _client.IsClosed) Drop();
                var client = _client ??= await ConnectAsync(cancel).ConfigureAwait(false);

                // 메모리는 붙은 뒤, 보내기 바로 전에 읽는다.
                var frame = Device.ClientImage(block, values);
                var count = frame.Words?.Length ?? frame.Bits!.Length;
                var chunk = frame.Words != null ? MaxWords : MaxBits;
                for (var offset = 0; offset < count; offset += chunk)
                {
                    var size = Math.Min(chunk, count - offset);
                    McResult result;
                    try
                    {
                        result = frame.Words != null
                            ? await client.WriteWordsAsync(frame.Device, frame.Start + offset, frame.Words.Skip(offset).Take(size).ToArray(), cancel).ConfigureAwait(false)
                            : await client.WriteBitsAsync(frame.Device, frame.Start + offset, frame.Bits!.Skip(offset).Take(size).ToArray(), cancel).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is IOException || ex is SocketException || ex is ObjectDisposedException || ex is TimeoutException || ex is InvalidDataException)
                    {
                        Drop();
                        throw new ClientWriteException(block.Name + "에 클라이언트로 쓰지 못했다: " + ex.Message, ex);
                    }

                    if (!result.Ok)
                        throw new ClientWriteException(block.Name + " 쓰기를 장치가 이상 종료 코드 " + result.EndCode.ToString("X4", CultureInfo.InvariantCulture) + "로 거절했다.");
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task<McClient> ConnectAsync(CancellationToken cancel)
        {
            var endPoint = Device.LocalEndPoint;
            if (endPoint is null || !Device.IsListening)
                throw new ClientWriteException("장치 " + Device.Name + "가 접속을 받지 않는다(멈췄거나 받지 않기 중이다).");

            var address = endPoint.Address.Equals(IPAddress.Any) ? IPAddress.Loopback
                : endPoint.Address.Equals(IPAddress.IPv6Any) ? IPAddress.IPv6Loopback
                : endPoint.Address;
            try
            {
                return await McClient.ConnectAsync(address.ToString(), endPoint.Port, false, Timeout, cancel).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is SocketException || ex is IOException || ex is TimeoutException)
            {
                throw new ClientWriteException("장치 " + Device.Name + "(" + address + ":" + endPoint.Port.ToString(CultureInfo.InvariantCulture) + ")에 붙지 못했다: " + ex.Message, ex);
            }
        }

        private void Drop()
        {
            _client?.Dispose();
            _client = null;
        }
    }
}
