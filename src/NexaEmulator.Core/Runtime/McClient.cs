using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NexaLogic.Plc.Simulator;

namespace NexaEmulator.Runtime
{
    /// <summary>MC 요청 하나의 결과: 종료 코드, 종료 코드 뒤 데이터, 보내고 받기까지 걸린 시간.</summary>
    public sealed class McResult
    {
        public McResult(int endCode, byte[] data, TimeSpan elapsed)
        {
            EndCode = endCode;
            Data = data;
            Elapsed = elapsed;
        }

        /// <summary>종료 코드. 0이면 정상.</summary>
        public int EndCode { get; }

        /// <summary>종료 코드 뒤 데이터(바이너리 그대로, ASCII는 글자 그대로). 이상 종료면 오류 정보.</summary>
        public byte[] Data { get; }

        public TimeSpan Elapsed { get; }

        public bool Ok => EndCode == 0;
    }

    /// <summary>
    /// 클라이언트 쪽 MC 프로토콜 3E 프레임(Q/L 형식, 네트워크 00, PC FF, I/O 03FF, 국번 00). 바이너리와 ASCII.
    /// 통신 기록 재생과 부하 시험이 쓴다. 한 연결에서 요청 하나씩 보내고 응답을 기다린다(스레드 안전하지 않다).
    /// </summary>
    public sealed class McClient : IDisposable
    {
        private const int BinaryHeaderLength = 9;
        private const int AsciiHeaderLength = 18;
        private readonly TcpClient _tcp;
        private readonly NetworkStream _stream;

        private McClient(TcpClient tcp, bool ascii, TimeSpan timeout)
        {
            _tcp = tcp;
            _stream = tcp.GetStream();
            IsAscii = ascii;
            Timeout = timeout;
        }

        public bool IsAscii { get; }

        /// <summary>응답 하나를 기다리는 시간. 넘으면 <see cref="TimeoutException"/>이고 연결은 더 쓰지 않는다.</summary>
        public TimeSpan Timeout { get; }

        public static async Task<McClient> ConnectAsync(string host, int port, bool ascii, TimeSpan timeout, CancellationToken cancel)
        {
            var tcp = new TcpClient { NoDelay = true };
            try
            {
                var connect = tcp.ConnectAsync(host, port);
                var done = await Task.WhenAny(connect, Task.Delay(timeout, cancel)).ConfigureAwait(false);
                cancel.ThrowIfCancellationRequested();
                if (done != connect)
                {
                    _ = connect.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
                    throw new TimeoutException(host + ":" + port.ToString(CultureInfo.InvariantCulture) + "에 " + timeout.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture) + "초 안에 붙지 못했다.");
                }

                await connect.ConfigureAwait(false);
                return new McClient(tcp, ascii, timeout);
            }
            catch
            {
                tcp.Dispose();
                throw;
            }
        }

        /// <summary>워드 단위 일괄 쓰기(1401 0000).</summary>
        public Task<McResult> WriteWordsAsync(McDevice device, int start, IReadOnlyList<ushort> words, CancellationToken cancel)
        {
            if (words is null || words.Count == 0) throw new ArgumentException("쓸 값이 없다.", nameof(words));
            return SendAsync(0x1401, 0x0000, device, start, words.Count, WordData(words), cancel);
        }

        /// <summary>비트 단위 일괄 쓰기(1401 0001).</summary>
        public Task<McResult> WriteBitsAsync(McDevice device, int start, IReadOnlyList<bool> bits, CancellationToken cancel)
        {
            if (bits is null || bits.Count == 0) throw new ArgumentException("쓸 값이 없다.", nameof(bits));
            return SendAsync(0x1401, 0x0001, device, start, bits.Count, BitData(bits), cancel);
        }

        /// <summary>워드 단위 일괄 읽기(0401 0000).</summary>
        public Task<McResult> ReadWordsAsync(McDevice device, int start, int count, CancellationToken cancel) =>
            SendAsync(0x0401, 0x0000, device, start, count, Array.Empty<byte>(), cancel);

        /// <summary>읽기 응답 데이터를 워드로 바꾼다.</summary>
        public ushort[] Words(McResult result)
        {
            if (result is null) throw new ArgumentNullException(nameof(result));
            if (IsAscii)
            {
                var text = Encoding.ASCII.GetString(result.Data);
                var words = new ushort[text.Length / 4];
                for (var i = 0; i < words.Length; i++) words[i] = ushort.Parse(text.Substring(i * 4, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
                return words;
            }

            var values = new ushort[result.Data.Length / 2];
            for (var i = 0; i < values.Length; i++) values[i] = (ushort)(result.Data[i * 2] | (result.Data[i * 2 + 1] << 8));
            return values;
        }

        /// <summary>상대가 연결을 닫았거나 이 연결을 닫았다(이어 쓰기 전에 본다). 보내는 중에는 부르지 않는다.</summary>
        internal bool IsClosed
        {
            get
            {
                try
                {
                    var socket = _tcp.Client;
                    return socket is null || !socket.Connected || (socket.Poll(0, SelectMode.SelectRead) && socket.Available == 0);
                }
                catch (Exception ex) when (ex is SocketException || ex is ObjectDisposedException)
                {
                    return true;
                }
            }
        }

        public void Dispose() => _tcp.Dispose();

        /// <summary>
        /// 아직 나가지 못한 것을 버리고 바로 끊는다(RST). 그냥 닫으면 선이 끊긴 동안 쌓인 쓰기를 Windows가 들고 있다가,
        /// 다시 이어졌을 때(이쪽은 이미 실패로 끝낸 뒤에) 보낼 수 있다.
        /// </summary>
        private void Abort()
        {
            try
            {
                var socket = _tcp.Client;
                if (socket != null)
                {
                    socket.LingerState = new LingerOption(true, 0);
                    socket.Close(0);
                }
            }
            catch (Exception ex) when (ex is SocketException || ex is ObjectDisposedException)
            {
                // 이미 닫혔다.
            }

            _tcp.Dispose();
        }

        private byte[] WordData(IReadOnlyList<ushort> words)
        {
            if (IsAscii)
            {
                var text = new StringBuilder(words.Count * 4);
                foreach (var w in words) text.Append(w.ToString("X4", CultureInfo.InvariantCulture));
                return Encoding.ASCII.GetBytes(text.ToString());
            }

            var data = new byte[words.Count * 2];
            for (var i = 0; i < words.Count; i++)
            {
                data[i * 2] = (byte)words[i];
                data[i * 2 + 1] = (byte)(words[i] >> 8);
            }

            return data;
        }

        private byte[] BitData(IReadOnlyList<bool> bits)
        {
            if (IsAscii)
            {
                var text = new char[bits.Count];
                for (var i = 0; i < bits.Count; i++) text[i] = bits[i] ? '1' : '0';
                return Encoding.ASCII.GetBytes(text);
            }

            // 바이너리 비트 단위는 한 바이트에 두 점: 앞 점이 위 4비트다.
            var data = new byte[(bits.Count + 1) / 2];
            for (var i = 0; i < bits.Count; i++)
                if (bits[i]) data[i / 2] |= (byte)(i % 2 == 0 ? 0x10 : 0x01);
            return data;
        }

        private async Task<McResult> SendAsync(ushort command, ushort subcommand, McDevice device, int start, int count, byte[] data, CancellationToken cancel)
        {
            var frame = IsAscii ? AsciiFrame(command, subcommand, device, start, count, data) : BinaryFrame(command, subcommand, device, start, count, data);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(Timeout);

            // net48의 NetworkStream은 읽는 중에 토큰을 보지 않는다. 시간이 넘거나 멈추면 연결을 닫아 읽기를 끝낸다(이 연결은 더 쓰지 않는다).
            using var abort = timeout.Token.Register(Abort);
            var clock = Stopwatch.StartNew();
            try
            {
                await _stream.WriteAsync(frame, 0, frame.Length, timeout.Token).ConfigureAwait(false);
                var header = await ReadExactAsync(IsAscii ? AsciiHeaderLength : BinaryHeaderLength, timeout.Token).ConfigureAwait(false);
                int length;
                if (IsAscii)
                {
                    var head = Encoding.ASCII.GetString(header);
                    if (!head.StartsWith("D000", StringComparison.Ordinal) ||
                        !int.TryParse(head.Substring(14, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out length) || length < 4)
                        throw new InvalidDataException("ASCII 응답 머리가 틀렸다: " + head);
                    var body = await ReadExactAsync(length, timeout.Token).ConfigureAwait(false);
                    clock.Stop();
                    var endText = Encoding.ASCII.GetString(body, 0, 4);
                    if (!int.TryParse(endText, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var asciiEnd))
                        throw new InvalidDataException("ASCII 종료 코드가 틀렸다: " + endText);
                    return new McResult(asciiEnd, Slice(body, 4), clock.Elapsed);
                }

                if (header[0] != 0xD0 || header[1] != 0x00) throw new InvalidDataException("응답 서브헤더가 D000이 아니다: " + header[0].ToString("X2", CultureInfo.InvariantCulture) + header[1].ToString("X2", CultureInfo.InvariantCulture));
                length = header[7] | (header[8] << 8);
                if (length < 2) throw new InvalidDataException("응답 길이 " + length.ToString(CultureInfo.InvariantCulture) + "가 너무 짧다.");
                var binary = await ReadExactAsync(length, timeout.Token).ConfigureAwait(false);
                clock.Stop();
                return new McResult(binary[0] | (binary[1] << 8), Slice(binary, 2), clock.Elapsed);
            }
            catch (Exception ex) when (timeout.IsCancellationRequested &&
                                       (ex is IOException || ex is ObjectDisposedException || ex is OperationCanceledException || ex is SocketException))
            {
                cancel.ThrowIfCancellationRequested();
                throw new TimeoutException("응답이 " + Timeout.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + "초 안에 오지 않았다.");
            }
        }

        private static byte[] Slice(byte[] source, int from)
        {
            var copy = new byte[source.Length - from];
            Buffer.BlockCopy(source, from, copy, 0, copy.Length);
            return copy;
        }

        private static byte[] BinaryFrame(ushort command, ushort subcommand, McDevice device, int start, int count, byte[] data)
        {
            var length = 2 + 4 + 6 + data.Length; // 감시 타이머, 명령·하위 명령, 장치 지정, 데이터
            var frame = new byte[BinaryHeaderLength + length];
            frame[0] = 0x50;
            frame[2] = 0x00; // 네트워크
            frame[3] = 0xFF; // PC
            frame[4] = 0xFF; // I/O 03FF
            frame[5] = 0x03;
            frame[6] = 0x00; // 국번
            frame[7] = (byte)length;
            frame[8] = (byte)(length >> 8);
            frame[9] = 0x10; // 감시 타이머 0010(4초)
            frame[11] = (byte)command;
            frame[12] = (byte)(command >> 8);
            frame[13] = (byte)subcommand;
            frame[14] = (byte)(subcommand >> 8);
            frame[15] = (byte)start;
            frame[16] = (byte)(start >> 8);
            frame[17] = (byte)(start >> 16);
            frame[18] = (byte)device;
            frame[19] = (byte)count;
            frame[20] = (byte)(count >> 8);
            Buffer.BlockCopy(data, 0, frame, 21, data.Length);
            return frame;
        }

        private static byte[] AsciiFrame(ushort command, ushort subcommand, McDevice device, int start, int count, byte[] data)
        {
            var name = device.ToString();
            var code = name.Length == 1 ? name + "*" : name;
            var number = McDeviceInfo.UsesHexNumberInAscii(device)
                ? start.ToString("X6", CultureInfo.InvariantCulture)
                : start.ToString("D6", CultureInfo.InvariantCulture);
            var body = "0010" + command.ToString("X4", CultureInfo.InvariantCulture) + subcommand.ToString("X4", CultureInfo.InvariantCulture) +
                       code + number + count.ToString("X4", CultureInfo.InvariantCulture) + Encoding.ASCII.GetString(data);
            return Encoding.ASCII.GetBytes("5000" + "00FF03FF00" + body.Length.ToString("X4", CultureInfo.InvariantCulture) + body);
        }

        private async Task<byte[]> ReadExactAsync(int count, CancellationToken cancel)
        {
            var buffer = new byte[count];
            var offset = 0;
            while (offset < count)
            {
                var read = await _stream.ReadAsync(buffer, offset, count - offset, cancel).ConfigureAwait(false);
                if (read == 0) throw new IOException("상대가 연결을 닫았다.");
                offset += read;
            }

            return buffer;
        }
    }
}
