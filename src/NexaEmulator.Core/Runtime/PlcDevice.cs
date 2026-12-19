using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using NexaEmulator.Tags;
using NexaLogic.Plc.Simulator;

namespace NexaEmulator.Runtime
{
    /// <summary>블록 하나에 값이 쓰였다는 알림.</summary>
    public sealed class BlockWrittenEventArgs : EventArgs
    {
        public BlockWrittenEventArgs(PlcBlock block, McDeviceWrittenEventArgs write)
        {
            Block = block;
            Write = write;
        }

        public PlcBlock Block { get; }

        /// <summary>시뮬레이터가 알린 쓰기 원본(장치, 시작 번호, 이전 값 등).</summary>
        public McDeviceWrittenEventArgs Write { get; }

        /// <summary>클라이언트가 썼는지, 에뮬레이터(호스트)가 썼는지.</summary>
        public McWriteSource Source => Write.Source;
    }

    /// <summary>
    /// 설비 PLC 하나. NexaLogic MC 3E 시뮬레이터 서버를 띄우고, MAP 블록·항목 단위로 값을 읽고 쓴다.
    /// 클라이언트의 PLC 드라이버가 이 서버에 MC 클라이언트로 붙는다.
    /// </summary>
    public sealed class PlcDevice : IAsyncDisposable
    {
        private readonly MitsubishiMcSimulatorServer _server;
        private readonly object _hostWriteGate = new object();
        private bool _started;
        private bool _suspended;

        public PlcDevice(string name, IPAddress address, int port, TagCatalog catalog)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("장치 이름이 비어 있다.", nameof(name));
            Name = name;
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            ListenAddress = address ?? throw new ArgumentNullException(nameof(address));
            RequestedPort = port;
            _server = new MitsubishiMcSimulatorServer(address, port);
            Memory = _server.Stations.Single();
            Memory.Name = name;
            Memory.Written += OnMemoryWritten;
            _server.ClientConnected += (s, e) => Raise(ClientConnected, e);
            _server.ClientDisconnected += (s, e) => Raise(ClientDisconnected, e);
        }

        public string Name { get; }

        public TagCatalog Catalog { get; }

        public IPAddress ListenAddress { get; }

        public int RequestedPort { get; }

        /// <summary>장치 메모리. 단일 국번 서버라 클라이언트가 어떤 네트워크·국번으로 보내도 여기로 온다.</summary>
        public McStationMemory Memory { get; }

        public bool IsListening => _started && !_suspended;

        /// <summary>받고 있는 주소와 포트. 시작 전에는 null.</summary>
        public IPEndPoint? LocalEndPoint => _started ? _server.LocalEndPoint : null;

        public int ConnectedClientCount => _server.ConnectedClientCount;

        /// <summary>블록에 값이 쓰였다. 처리기는 쓴 쪽 스레드에서 불리며, 예외는 무시된다.</summary>
        public event EventHandler<BlockWrittenEventArgs>? BlockWritten;

        /// <summary>장치 메모리에 값이 쓰였다(블록에 들지 않은 주소 포함).</summary>
        public event EventHandler<McDeviceWrittenEventArgs>? Written;

        public event EventHandler<McClientConnectionEventArgs>? ClientConnected;

        public event EventHandler<McClientConnectionEventArgs>? ClientDisconnected;

        /// <summary>포트를 열고 받기 시작한다. 한 번만 부를 수 있다(멈추고 다시 받으려면 <see cref="Suspend"/>/<see cref="Resume"/>).</summary>
        public async Task StartAsync()
        {
            if (_started) return;
            await _server.StartAsync().ConfigureAwait(false);
            _started = true;
        }

        /// <summary>연결을 끊고 새 접속을 받지 않는다. 메모리 값은 남는다.</summary>
        public void Suspend()
        {
            _server.Suspend();
            _suspended = true;
        }

        public void Resume()
        {
            _server.Resume();
            _suspended = false;
        }

        public PlcBlock RequireBlock(string tagOrBlock) =>
            Catalog.FindBlock(tagOrBlock) ?? throw new KeyNotFoundException("장치 " + Name + "에 태그(블록) '" + tagOrBlock + "'가 없다.");

        /// <summary>항목을 이름으로 찾는다. 이름을 비우면 블록에 하나뿐인 항목이다(항목이 여럿이면 오류).</summary>
        public static PlcItem RequireItem(PlcBlock block, string? item)
        {
            if (string.IsNullOrWhiteSpace(item))
            {
                if (block.Items.Count == 1) return block.Items[0];
                throw new KeyNotFoundException("블록 " + block.Name + "에는 항목이 " + block.Items.Count + "개라 항목 이름을 비울 수 없다.");
            }

            return block.FindItem(item!) ?? throw new KeyNotFoundException("블록 " + block.Name + "에 항목 '" + item + "'가 없다.");
        }

        public string ReadItem(string tagOrBlock, string? item)
        {
            var block = RequireBlock(tagOrBlock);
            return ReadItem(block, RequireItem(block, item));
        }

        public string ReadItem(PlcBlock block, PlcItem item)
        {
            if (block.IsBitDevice || item.IsWordBit)
            {
                var bits = ReadItemBits(block, item);
                if (item.Representation == ItemRepresentation.BIT) return ItemCodec.DecodeBits(bits);

                // 비트를 한 값으로 묶을 때는 16비트가 한 워드, 앞 비트가 아래 비트다.
                return ItemCodec.Decode(item.Representation, PackBits(bits), item.Multiplier);
            }

            var start = block.HeadDevice + item.Offset;
            return ItemCodec.Decode(item.Representation, Memory.ReadWords(block.Device, start, item.Points), item.Multiplier);
        }

        /// <summary>블록의 모든 항목 값을 클라이언트처럼 쉼표로 이어 돌려준다.</summary>
        public string ReadBlock(PlcBlock block) => string.Join(",", block.Items.Select(i => ReadItem(block, i)));

        public void WriteItem(string tagOrBlock, string item, string value)
        {
            var block = RequireBlock(tagOrBlock);
            WriteItem(block, RequireItem(block, item), value);
        }

        /// <summary>에뮬레이터 쪽(호스트) 쓰기. 워드 장치의 비트 항목은 그 워드들을 읽고 해당 비트만 바꿔 쓴다.</summary>
        public void WriteItem(PlcBlock block, PlcItem item, string value)
        {
            if (value is null) throw new ArgumentNullException(nameof(value));
            if (block.IsBitDevice || item.IsWordBit)
            {
                var bits = item.Representation == ItemRepresentation.BIT
                    ? ItemCodec.ParseBits(value, item.Points)
                    : UnpackBits(ItemCodec.Encode(item.Representation, value, (item.Points + 15) / 16, item.Multiplier), item.Points);
                WriteItemBits(block, item, bits);
                return;
            }

            var start = block.HeadDevice + item.Offset;
            Memory.WriteWords(block.Device, start, ItemCodec.Encode(item.Representation, value, item.Points, item.Multiplier));
        }

        /// <summary>비트 장치 항목의 점들, 또는 워드 장치 비트 항목의 비트들(앞 점·앞 비트 먼저).</summary>
        public bool[] ReadItemBits(PlcBlock block, PlcItem item)
        {
            if (block.IsBitDevice) return Memory.ReadBits(block.Device, block.HeadDevice + item.Offset, item.Points).ToArray();
            if (!item.IsWordBit) throw new InvalidOperationException("항목 " + item.Name + "은 비트 항목이 아니다.");

            var firstWord = item.FirstBit / 16;
            var words = Memory.ReadWords(block.Device, block.HeadDevice + firstWord, item.End - firstWord);
            var bits = new bool[item.Points];
            for (var i = 0; i < bits.Length; i++)
            {
                var bit = item.FirstBit % 16 + i;
                bits[i] = ((words[bit / 16] >> (bit % 16)) & 1) != 0;
            }

            return bits;
        }

        private void WriteItemBits(PlcBlock block, PlcItem item, IReadOnlyList<bool> bits)
        {
            if (block.IsBitDevice)
            {
                Memory.WriteBits(block.Device, block.HeadDevice + item.Offset, bits.ToArray());
                return;
            }

            lock (_hostWriteGate)
            {
                var firstWord = item.FirstBit / 16;
                var start = block.HeadDevice + firstWord;
                var words = Memory.ReadWords(block.Device, start, item.End - firstWord).ToArray();
                for (var i = 0; i < bits.Count; i++)
                {
                    var bit = item.FirstBit % 16 + i;
                    var mask = (ushort)(1 << (bit % 16));
                    words[bit / 16] = bits[i] ? (ushort)(words[bit / 16] | mask) : (ushort)(words[bit / 16] & ~mask);
                }

                Memory.WriteWords(block.Device, start, words);
            }
        }

        /// <summary>클라이언트처럼 쉼표로 이은 값을 항목 순서대로 쓴다. 값이 항목보다 적으면 남은 항목은 그대로 둔다.</summary>
        public void WriteBlock(PlcBlock block, string commaSeparatedValues)
        {
            var values = (commaSeparatedValues ?? string.Empty).Split(',');
            if (values.Length > block.Items.Count)
                throw new FormatException("블록 " + block.Name + "의 항목은 " + block.Items.Count + "개인데 값이 " + values.Length + "개다.");
            for (var i = 0; i < values.Length; i++) WriteItem(block, block.Items[i], values[i]);
        }

        public ValueTask DisposeAsync()
        {
            Memory.Written -= OnMemoryWritten;
            return _server.DisposeAsync();
        }

        public override string ToString() => Name;

        private void OnMemoryWritten(object? sender, McDeviceWrittenEventArgs e)
        {
            Raise(Written, e);
            if (BlockWritten is null) return;

            var count = e.Unit == McAccessUnit.Word && McDeviceInfo.IsBitDevice(e.Device) ? e.Count * 16 : e.Count;
            foreach (var block in Catalog.Blocks)
            {
                if (block.Overlaps(e.Device, e.StartNumber, count)) Raise(BlockWritten, new BlockWrittenEventArgs(block, e));
            }
        }

        private void Raise<T>(EventHandler<T>? handler, T args)
        {
            if (handler is null) return;
            foreach (var single in handler.GetInvocationList())
            {
                try
                {
                    ((EventHandler<T>)single)(this, args);
                }
                catch (Exception)
                {
                    // 처리기 하나의 예외가 통신이나 다른 처리기를 멈추지 않게 한다.
                }
            }
        }

        private static ushort[] PackBits(IReadOnlyList<bool> bits)
        {
            var words = new ushort[(bits.Count + 15) / 16];
            for (var i = 0; i < bits.Count; i++)
                if (bits[i]) words[i / 16] |= (ushort)(1 << (i % 16));
            return words;
        }

        private static bool[] UnpackBits(IReadOnlyList<ushort> words, int count)
        {
            var bits = new bool[count];
            for (var i = 0; i < count; i++) bits[i] = ((words[i / 16] >> (i % 16)) & 1) != 0;
            return bits;
        }
    }
}
