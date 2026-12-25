using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace NexaEmulator.Tests
{
    internal static class TestSupport
    {
        public static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "NexaOps.Simulator.sln"))) dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("NexaOps.Simulator.sln을 찾지 못했다.");
        }

        public static string Sample(params string[] parts) => Path.Combine(new[] { RepoRoot(), "samples" }.Concat(parts).ToArray());

        /// <summary>조건이 참이 될 때까지 기다린다. 시간이 지나면 실패.</summary>
        public static async Task EventuallyAsync(Func<bool> condition, string because, int timeoutMs = 5000)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                if (condition()) return;
                await Task.Delay(20).ConfigureAwait(false);
            }

            Assert.True(condition(), because);
        }

        public static async Task<T> EventuallyAsync<T>(Func<Task<T>> read, Func<T, bool> accept, string because, int timeoutMs = 5000)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            T value;
            do
            {
                value = await read().ConfigureAwait(false);
                if (accept(value)) return value;
                await Task.Delay(20).ConfigureAwait(false);
            }
            while (DateTime.UtcNow < deadline);

            Assert.True(accept(value), because + " (마지막 값: " + value + ")");
            return value;
        }
    }

    /// <summary>
    /// 클라이언트 흉내(MC 3E 바이너리 프레임). 바이너리 3E 프레임을 손으로 만든다(NexaLogic 코덱을 거치지 않는다).
    /// </summary>
    internal sealed class McTestClient : IDisposable
    {
        public const byte D = 0xA8;
        public const byte W = 0xB4;
        public const byte B = 0xA0;
        public const byte ZR = 0xB0;

        private readonly TcpClient _client;
        private readonly NetworkStream _stream;

        private McTestClient(TcpClient client)
        {
            _client = client;
            _stream = client.GetStream();
        }

        public static async Task<McTestClient> ConnectAsync(int port)
        {
            var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
            return new McTestClient(client);
        }

        public async Task<ushort[]> ReadWordsAsync(byte device, int start, int count)
        {
            var data = await SendAsync(0x0401, 0x0000, Spec(device, start, count)).ConfigureAwait(false);
            var words = new ushort[count];
            for (var i = 0; i < count; i++) words[i] = (ushort)(data[i * 2] | (data[i * 2 + 1] << 8));
            return words;
        }

        public Task WriteWordsAsync(byte device, int start, params ushort[] values)
        {
            var data = new List<byte>(Spec(device, start, values.Length));
            foreach (var v in values)
            {
                data.Add((byte)v);
                data.Add((byte)(v >> 8));
            }

            return SendAsync(0x1401, 0x0000, data.ToArray());
        }

        /// <summary>이 클라이언트 쪽 주소(서버가 보는 클라이언트 주소).</summary>
        public IPEndPoint LocalEndPoint => (IPEndPoint)_client.Client.LocalEndPoint;

        /// <summary>요청을 보내고 정상 종료인지 확인한 뒤 응답 데이터(종료 코드 뒤)를 돌려준다.</summary>
        public async Task<byte[]> SendAsync(ushort command, ushort subcommand, byte[] data)
        {
            var (endCode, body) = await ExchangeAsync(command, subcommand, data).ConfigureAwait(false);
            Assert.True(endCode == 0, "종료 코드 0x" + endCode.ToString("X4"));
            return body;
        }

        /// <summary>요청을 보내고 응답 하나를 받는다. 종료 코드와 그 뒤 데이터(이상 종료면 오류 정보)를 돌려준다.</summary>
        public async Task<(int EndCode, byte[] Body)> ExchangeAsync(ushort command, ushort subcommand, byte[] data)
        {
            await WriteRequestAsync(command, subcommand, data).ConfigureAwait(false);
            return await ReadResponseAsync().ConfigureAwait(false);
        }

        public static byte[] DeviceSpec(byte device, int start, int count) => Spec(device, start, count);

        /// <summary>요청만 보낸다(응답은 <see cref="ReadResponseAsync"/>로 따로 읽는다).</summary>
        public async Task WriteRequestAsync(ushort command, ushort subcommand, byte[] data)
        {
            using var cts = new CancellationTokenSource(5000);
            var length = 6 + data.Length;
            var frame = new List<byte>
            {
                0x50, 0x00, 0x00, 0xFF, 0xFF, 0x03, 0x00,
                (byte)length, (byte)(length >> 8),
                0x10, 0x00,
                (byte)command, (byte)(command >> 8),
                (byte)subcommand, (byte)(subcommand >> 8),
            };
            frame.AddRange(data);
            var bytes = frame.ToArray();
            await _stream.WriteAsync(bytes, 0, bytes.Length, cts.Token).ConfigureAwait(false);
        }

        /// <summary>응답 하나를 읽는다. 서버가 닫으면 <see cref="EndOfStreamException"/>.</summary>
        public async Task<(int EndCode, byte[] Body)> ReadResponseAsync()
        {
            using var cts = new CancellationTokenSource(5000);
            var header = await ReadExactAsync(9, cts.Token).ConfigureAwait(false);
            Assert.Equal(new byte[] { 0xD0, 0x00 }, header.Take(2).ToArray());
            var body = await ReadExactAsync(header[7] | (header[8] << 8), cts.Token).ConfigureAwait(false);
            return (body[0] | (body[1] << 8), body.Skip(2).ToArray());
        }

        /// <summary>바이트를 정확히 이만큼 읽는다(응답 머리를 확인하지 않는다).</summary>
        public async Task<byte[]> ReadRawAsync(int count)
        {
            using var cts = new CancellationTokenSource(5000);
            return await ReadExactAsync(count, cts.Token).ConfigureAwait(false);
        }

        /// <summary>서버가 닫을 때까지 읽는다.</summary>
        public async Task<byte[]> ReadToEndAsync()
        {
            var all = new List<byte>();
            var buffer = new byte[256];
            using var cts = new CancellationTokenSource(5000);
            int read;
            while ((read = await _stream.ReadAsync(buffer, 0, buffer.Length, cts.Token).ConfigureAwait(false)) > 0) all.AddRange(buffer.Take(read));
            return all.ToArray();
        }

        public void Dispose() => _client.Dispose();

        private static byte[] Spec(byte device, int start, int count) => new[]
        {
            (byte)start, (byte)(start >> 8), (byte)(start >> 16), device, (byte)count, (byte)(count >> 8),
        };

        private async Task<byte[]> ReadExactAsync(int count, CancellationToken ct)
        {
            var buffer = new byte[count];
            var offset = 0;
            while (offset < count)
            {
                var read = await _stream.ReadAsync(buffer, offset, count - offset, ct).ConfigureAwait(false);
                if (read == 0) throw new EndOfStreamException("서버가 연결을 닫았다.");
                offset += read;
            }

            return buffer;
        }
    }
}
