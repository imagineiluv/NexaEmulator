using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using NexaEmulator.Tags;
using NexaLogic.Plc.Simulator;
using NexaOps.Common;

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
    /// 클라이언트의 PLC 드라이버는 설정한 포트의 중계(<see cref="McRelay"/>)에 붙고, 중계가 프레임을 시뮬레이터(127.0.0.1의 빈 포트)로 넘긴다.
    /// 중계에서 통신 이상(<see cref="CommFaults"/>)을 넣는다.
    /// </summary>
    public sealed class PlcDevice : IAsyncDisposable
    {
        private readonly MitsubishiMcSimulatorServer _server;
        private readonly McRelay _relay;
        private CommFaults _faults = new CommFaults();
        private readonly object _faultsGate = new object();
        private readonly object _readGate = new object();
        private EventHandler<McDeviceReadEventArgs>? _read;
        private bool _started;
        private bool _suspended;

        public PlcDevice(string name, IPAddress address, int port, TagCatalog catalog)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("장치 이름이 비어 있다.", nameof(name));
            Name = name;
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            ListenAddress = address ?? throw new ArgumentNullException(nameof(address));
            RequestedPort = port;
            _server = new MitsubishiMcSimulatorServer(IPAddress.Loopback, 0);
            _relay = new McRelay(address, port, () => _server.LocalEndPoint);
            Memory = _server.Stations.Single();
            Memory.Name = name;
            Memory.Written += OnMemoryWritten;
            _relay.ClientConnected += (s, e) => Raise(ClientConnected, e, "접속 알림");
            _relay.ClientDisconnected += (s, e) => Raise(ClientDisconnected, e, "끊김 알림");
            _relay.FaultInjected += (s, e) => Raise(FaultInjected, e, "통신 이상 알림");
        }

        public string Name { get; }

        public TagCatalog Catalog { get; }

        public IPAddress ListenAddress { get; }

        public int RequestedPort { get; }

        /// <summary>장치 메모리. 단일 국번 서버라 클라이언트가 어떤 네트워크·국번으로 보내도 여기로 온다.</summary>
        public McStationMemory Memory { get; }

        public bool IsListening => _started && !_suspended;

        /// <summary>받고 있는 주소와 포트. 시작 전에는 null.</summary>
        public IPEndPoint? LocalEndPoint => _started ? _relay.LocalEndPoint : null;

        public int ConnectedClientCount => _relay.ConnectedClientCount;

        /// <summary>클라이언트가 붙는 중계(시험이 확률 뽑기 등을 바꾼다).</summary>
        internal McRelay Relay => _relay;

        /// <summary>지금 넣고 있는 통신 이상(복사본). 모두 꺼져 있으면 <see cref="CommFaults.IsActive"/>가 거짓.</summary>
        public CommFaults Faults
        {
            get { lock (_faultsGate) return _faults.Clone(); }
        }

        /// <summary>블록에 값이 쓰였다. 처리기는 쓴 쪽 스레드에서 불리며, 예외는 무시된다.</summary>
        public event EventHandler<BlockWrittenEventArgs>? BlockWritten;

        /// <summary>장치 메모리에 값이 쓰였다(블록에 들지 않은 주소 포함).</summary>
        public event EventHandler<McDeviceWrittenEventArgs>? Written;

        /// <summary>
        /// 클라이언트 읽기 요청 하나를 처리했다(요청마다 한 번, 돌려준 값 포함). 처리기가 하나라도 있을 때만 시뮬레이터에 알림을 청한다.
        /// 처리기는 통신 스레드에서 응답을 보내기 전에 불리므로 빨리 끝내야 한다. 예외는 무시된다.
        /// </summary>
        public event EventHandler<McDeviceReadEventArgs>? Read
        {
            add
            {
                lock (_readGate)
                {
                    var had = _read != null;
                    _read += value;
                    if (!had && _read != null) Memory.Read += OnMemoryRead;
                }
            }
            remove
            {
                lock (_readGate)
                {
                    _read -= value;
                    if (_read == null) Memory.Read -= OnMemoryRead;
                }
            }
        }

        public event EventHandler<ClientConnectionEventArgs>? ClientConnected;

        public event EventHandler<ClientConnectionEventArgs>? ClientDisconnected;

        /// <summary>통신 이상을 넣었다(오류 응답, 응답 안 함, 끊기, 지연 시작). 처리기는 중계 스레드에서 불린다.</summary>
        public event EventHandler<FaultInjectedEventArgs>? FaultInjected;

        /// <summary>포트를 열고 받기 시작한다. 한 번만 부를 수 있다(멈추고 다시 받으려면 <see cref="Suspend"/>/<see cref="Resume"/>).</summary>
        public async Task StartAsync()
        {
            if (_started) return;
            await _server.StartAsync().ConfigureAwait(false);
            _relay.Start(); // 설정한 포트. 쓰고 있으면 SocketException(닫기는 DisposeAsync)
            _started = true;
        }

        /// <summary>연결을 끊고 새 접속을 받지 않는다. 메모리 값은 남는다.</summary>
        public void Suspend()
        {
            _relay.Suspend();
            _suspended = true;
        }

        public void Resume()
        {
            _relay.Resume();
            _suspended = false;
        }

        /// <summary>통신 이상을 바꾼다. 모두 끄려면 새 <see cref="CommFaults"/>를 준다. 횟수와 주기 끊기는 처음부터 다시 센다.</summary>
        public void SetFaults(CommFaults faults)
        {
            if (faults is null) throw new ArgumentNullException(nameof(faults));
            faults.Validate();
            var copy = faults.Clone();
            copy.Tag = string.IsNullOrWhiteSpace(copy.Tag) ? null : copy.Tag!.Trim();
            var block = copy.Tag is null ? null : RequireBlock(copy.Tag);
            lock (_faultsGate) _faults = copy;
            _relay.Apply(new FaultPlan(copy, block));
        }

        /// <summary>클라이언트 연결을 지금 모두 끊는다. 새 접속은 받는다(클라이언트가 다시 붙는지 본다).</summary>
        public void DisconnectClients() => _relay.DisconnectAll("화면에서 연결을 끊었다.");

        public PlcBlock RequireBlock(string tagOrBlock) =>
            Catalog.FindBlock(tagOrBlock) ?? throw new KeyNotFoundException("장치 " + Name + "에 태그(블록) '" + tagOrBlock + "'가 없다." + Catalog.MissingBlock(tagOrBlock).Hint);

        /// <summary>항목을 이름으로 찾는다. 이름을 비우면 블록에 하나뿐인 항목이다(항목이 여럿이면 오류).</summary>
        public static PlcItem RequireItem(PlcBlock block, string? item)
        {
            if (string.IsNullOrWhiteSpace(item))
            {
                if (block.Items.Count == 1) return block.Items[0];
                throw new KeyNotFoundException("블록 " + block.Name + "에는 항목이 " + block.Items.Count + "개라 항목 이름을 비울 수 없다.");
            }

            return block.FindItem(item!) ?? throw new KeyNotFoundException("블록 " + block.Name + "에 항목 '" + item + "'가 없다." + TagCatalog.HintOf(NameSuggest.Find(item, block.Items.Select(i => i.Name))));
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

        /// <summary>한 블록의 항목 여러 개를 메모리 읽기 한 번으로 읽는다. 모두 한 순간의 값이다.</summary>
        public IReadOnlyList<string> ReadItems(PlcBlock block, IReadOnlyList<PlcItem> items)
        {
            if (block is null) throw new ArgumentNullException(nameof(block));
            if (items is null) throw new ArgumentNullException(nameof(items));
            if (items.Count == 0) return Array.Empty<string>();

            if (block.IsBitDevice)
            {
                var firstPoint = items.Min(i => i.Offset);
                var points = Memory.ReadBits(block.Device, block.HeadDevice + firstPoint, items.Max(i => i.Offset + i.Points) - firstPoint);
                return items.Select(i => DecodeBits(i, Enumerable.Range(i.Offset - firstPoint, i.Points).Select(n => points[n]).ToArray())).ToList();
            }

            int First(PlcItem item) => item.IsWordBit ? item.FirstBit / 16 : item.Offset;
            var firstWord = items.Min(First);
            var words = Memory.ReadWords(block.Device, block.HeadDevice + firstWord, items.Max(i => i.IsWordBit ? i.End : i.Offset + i.Points) - firstWord);
            return items.Select(i => i.IsWordBit
                ? DecodeBits(i, Enumerable.Range(i.FirstBit - firstWord * 16, i.Points).Select(n => ((words[n / 16] >> (n % 16)) & 1) != 0).ToArray())
                : ItemCodec.Decode(i.Representation, Enumerable.Range(i.Offset - firstWord, i.Points).Select(n => words[n]).ToArray(), i.Multiplier)).ToList();
        }

        private static string DecodeBits(PlcItem item, bool[] bits) =>
            item.Representation == ItemRepresentation.BIT ? ItemCodec.DecodeBits(bits) : ItemCodec.Decode(item.Representation, PackBits(bits), item.Multiplier);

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
            WriteItems(block, new[] { new KeyValuePair<PlcItem, string>(item, value) });
        }

        /// <summary>
        /// 한 블록의 항목 여러 개를 메모리 쓰기 한 번으로 쓴다. 클라이언트는 반쯤 바뀐 블록을 읽지 않고,
        /// 쓰기 알림·통신 기록도 한 줄만 생긴다. 값은 모두 먼저 바꿔 보고, 하나라도 틀리면 아무것도 쓰지 않는다.
        /// 항목 사이의 쓰지 않는 자리는 지금 값을 그대로 둔다. 워드를 읽어 고친 뒤 다시 쓰지 않고 마스크 쓰기
        /// (<see cref="McStationMemory.WriteWordsMasked"/>)를 써서, 같은 워드에 클라이언트가 쓴 값을 덮지 않는다.
        /// </summary>
        public void WriteItems(PlcBlock block, IReadOnlyList<KeyValuePair<PlcItem, string>> values)
        {
            if (block is null) throw new ArgumentNullException(nameof(block));
            if (values is null) throw new ArgumentNullException(nameof(values));
            if (values.Count == 0) return;

            if (block.IsBitDevice)
            {
                var points = values.Select(v => (v.Key.Offset, Bits: EncodeBits(v.Key, v.Value))).ToList();
                var first = points.Min(p => p.Offset);
                var end = points.Max(p => p.Offset + p.Bits.Length);
                var bits = new bool[end - first];
                var written = new bool[end - first];
                foreach (var (offset, itemBits) in points)
                {
                    Array.Copy(itemBits, 0, bits, offset - first, itemBits.Length);
                    for (var i = 0; i < itemBits.Length; i++) written[offset - first + i] = true;
                }

                // 빈자리가 없으면 비트 쓰기 한 번, 있으면 16점을 한 워드로 묶어 마스크 쓰기 한 번.
                if (written.All(w => w)) Memory.WriteBits(block.Device, block.HeadDevice + first, bits);
                else WriteMaskedBits(block.Device, block.HeadDevice + first, bits, written);
                return;
            }

            // 워드 장치: 워드 항목은 워드째, 비트 항목("워드:비트")은 비트만 바꾼다.
            var parts = values.Select(v => v.Key.IsWordBit
                ? new WordPart(v.Key.FirstBit / 16, v.Key.End, null, v.Key.FirstBit, EncodeBits(v.Key, v.Value))
                : new WordPart(v.Key.Offset, v.Key.Offset + v.Key.Points, ItemCodec.Encode(v.Key.Representation, v.Value, v.Key.Points, v.Key.Multiplier), 0, null)).ToList();
            var firstWord = parts.Min(p => p.FirstWord);
            var endWord = parts.Max(p => p.EndWord);
            var words = new ushort[endWord - firstWord];
            var masks = new ushort[endWord - firstWord];
            foreach (var part in parts)
            {
                if (part.Words != null)
                {
                    Array.Copy(part.Words, 0, words, part.FirstWord - firstWord, part.Words.Length);
                    for (var i = 0; i < part.Words.Length; i++) masks[part.FirstWord - firstWord + i] = 0xFFFF;
                    continue;
                }

                SetBits(words, masks, part.FirstBit - firstWord * 16, part.Bits!);
            }

            Memory.WriteWordsMasked(block.Device, block.HeadDevice + firstWord, words, masks);
        }

        /// <summary>
        /// 클라이언트가 보낼 일괄 쓰기 하나: 적은 항목이 걸친 워드(비트 장치는 점)를 지금 메모리 값으로 채우고 새 값을 얹는다.
        /// 워드 비트 항목은 그 워드의 다른 비트를 지금 값 그대로 담는다. 값은 <see cref="WriteItems"/>와 같은 규칙으로 바꾼다(틀리면 <see cref="FormatException"/>).
        /// </summary>
        internal ClientFrame ClientImage(PlcBlock block, IReadOnlyList<KeyValuePair<PlcItem, string>> values)
        {
            if (block is null) throw new ArgumentNullException(nameof(block));
            if (values is null || values.Count == 0) throw new ArgumentException("쓸 값이 없다.", nameof(values));

            if (block.IsBitDevice)
            {
                var points = values.Select(v => (v.Key.Offset, Bits: EncodeBits(v.Key, v.Value))).ToList();
                var first = points.Min(p => p.Offset);
                var end = points.Max(p => p.Offset + p.Bits.Length);
                var bits = Memory.ReadBits(block.Device, block.HeadDevice + first, end - first).ToArray();
                foreach (var (offset, itemBits) in points) Array.Copy(itemBits, 0, bits, offset - first, itemBits.Length);
                return new ClientFrame(block.Device, block.HeadDevice + first, null, bits);
            }

            var parts = values.Select(v => v.Key.IsWordBit
                ? new WordPart(v.Key.FirstBit / 16, v.Key.End, null, v.Key.FirstBit, EncodeBits(v.Key, v.Value))
                : new WordPart(v.Key.Offset, v.Key.Offset + v.Key.Points, ItemCodec.Encode(v.Key.Representation, v.Value, v.Key.Points, v.Key.Multiplier), 0, null)).ToList();
            var firstWord = parts.Min(p => p.FirstWord);
            var endWord = parts.Max(p => p.EndWord);
            var words = Memory.ReadWords(block.Device, block.HeadDevice + firstWord, endWord - firstWord).ToArray();
            foreach (var part in parts)
            {
                if (part.Words != null)
                {
                    Array.Copy(part.Words, 0, words, part.FirstWord - firstWord, part.Words.Length);
                    continue;
                }

                for (var i = 0; i < part.Bits!.Length; i++)
                {
                    var bit = part.FirstBit - firstWord * 16 + i;
                    var mask = (ushort)(1 << (bit % 16));
                    words[bit / 16] = part.Bits[i] ? (ushort)(words[bit / 16] | mask) : (ushort)(words[bit / 16] & ~mask);
                }
            }

            return new ClientFrame(block.Device, block.HeadDevice + firstWord, words, null);
        }

        /// <summary>
        /// 읽을 항목의 값을 쓸 항목에 쓰고, 쓴 값을 글자로 돌려준다. 두 항목의 표현·크기·배율이 같으면 워드(비트)를 그대로 옮긴다.
        /// 글자로 바꿨다 되돌리면 값이 바뀌는 경우가 있어서다(DBL "4464.10"은 소수 워드 10이지만 다시 쓰면 1이 된다).
        /// </summary>
        public string CopyItem(PlcBlock fromBlock, PlcItem fromItem, PlcBlock toBlock, PlcItem toItem)
        {
            if (fromBlock is null) throw new ArgumentNullException(nameof(fromBlock));
            if (fromItem is null) throw new ArgumentNullException(nameof(fromItem));
            if (toBlock is null) throw new ArgumentNullException(nameof(toBlock));
            if (toItem is null) throw new ArgumentNullException(nameof(toItem));

            var fromWords = !fromBlock.IsBitDevice && !fromItem.IsWordBit;
            var toWords = !toBlock.IsBitDevice && !toItem.IsWordBit;
            var sameShape = fromItem.Representation == toItem.Representation && fromItem.Points == toItem.Points &&
                            fromItem.Multiplier.Equals(toItem.Multiplier);
            if (sameShape && fromWords && toWords)
            {
                var words = Memory.ReadWords(fromBlock.Device, fromBlock.HeadDevice + fromItem.Offset, fromItem.Points);
                Memory.WriteWords(toBlock.Device, toBlock.HeadDevice + toItem.Offset, words);
                return ItemCodec.Decode(toItem.Representation, words, toItem.Multiplier);
            }

            if (sameShape && !fromWords && !toWords)
            {
                var bits = ReadItemBits(fromBlock, fromItem);
                WriteItemBits(toBlock, toItem, bits);
                return ReadItem(toBlock, toItem);
            }

            var value = ReadItem(fromBlock, fromItem);
            WriteItem(toBlock, toItem, value);
            return value;
        }

        private sealed class WordPart
        {
            public WordPart(int firstWord, int endWord, ushort[]? words, int firstBit, bool[]? bits)
            {
                FirstWord = firstWord;
                EndWord = endWord;
                Words = words;
                FirstBit = firstBit;
                Bits = bits;
            }

            public int FirstWord { get; }

            public int EndWord { get; }

            public ushort[]? Words { get; }

            public int FirstBit { get; }

            public bool[]? Bits { get; }
        }

        /// <summary>비트 장치 항목, 또는 워드 장치 비트 항목에 쓸 비트들.</summary>
        /// <summary>값을 메모리에 쓰지 않고 항목 형식으로 바꿔 본다. 틀리면 <see cref="FormatException"/> 등을 던진다.</summary>
        internal static void CheckValue(PlcBlock block, PlcItem item, string value)
        {
            if (block.IsBitDevice || item.IsWordBit) EncodeBits(item, value);
            else ItemCodec.Encode(item.Representation, value, item.Points, item.Multiplier);
        }

        /// <summary>
        /// 값을 메모리에 쓰지 않고 항목 형식으로 바꿨다 되돌린 글자(쓴 뒤 <see cref="ReadItem(PlcBlock, PlcItem)"/>가 돌려줄 모양)다.
        /// <c>01</c>과 <c>1</c>처럼 적은 모양만 다른 값을 같다고 보려고 쓴다. 틀리면 <see cref="FormatException"/> 등을 던진다.
        /// </summary>
        public static string NormalizeValue(PlcBlock block, PlcItem item, string value)
        {
            if (block is null) throw new ArgumentNullException(nameof(block));
            if (item is null) throw new ArgumentNullException(nameof(item));
            if (block.IsBitDevice || item.IsWordBit)
            {
                var bits = EncodeBits(item, value);
                return item.Representation == ItemRepresentation.BIT ? ItemCodec.DecodeBits(bits) : ItemCodec.Decode(item.Representation, PackBits(bits), item.Multiplier);
            }

            return ItemCodec.Decode(item.Representation, ItemCodec.Encode(item.Representation, value, item.Points, item.Multiplier), item.Multiplier);
        }

        private static bool[] EncodeBits(PlcItem item, string value)
        {
            if (value is null) throw new ArgumentNullException(nameof(value));
            return item.Representation == ItemRepresentation.BIT
                ? ItemCodec.ParseBits(value, item.Points)
                : UnpackBits(ItemCodec.Encode(item.Representation, value, (item.Points + 15) / 16, item.Multiplier), item.Points);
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

            var firstWord = item.FirstBit / 16;
            var words = new ushort[item.End - firstWord];
            var masks = new ushort[item.End - firstWord];
            SetBits(words, masks, item.FirstBit % 16, bits.ToArray());
            Memory.WriteWordsMasked(block.Device, block.HeadDevice + firstWord, words, masks);
        }

        /// <summary>비트들을 워드 배열의 firstBit번째 비트부터 넣고, 마스크에 그 자리를 켠다(앞 비트가 하위 비트).</summary>
        private static void SetBits(ushort[] words, ushort[] masks, int firstBit, bool[] bits)
        {
            for (var i = 0; i < bits.Length; i++)
            {
                var bit = firstBit + i;
                var mask = (ushort)(1 << (bit % 16));
                masks[bit / 16] |= mask;
                if (bits[i]) words[bit / 16] |= mask;
            }
        }

        /// <summary>비트 장치에서 written이 참인 점만 쓴다. 16점을 한 워드로 묶어 마스크 쓰기 한 번으로 한다.</summary>
        private void WriteMaskedBits(McDevice device, int start, bool[] bits, bool[] written)
        {
            var words = new ushort[(bits.Length + 15) / 16];
            var masks = new ushort[words.Length];
            for (var i = 0; i < bits.Length; i++)
            {
                if (!written[i]) continue;
                var mask = (ushort)(1 << (i % 16));
                masks[i / 16] |= mask;
                if (bits[i]) words[i / 16] |= mask;
            }

            Memory.WriteWordsMasked(device, start, words, masks);
        }

        /// <summary>
        /// 클라이언트처럼 쉼표로 이은 값을 항목 순서대로 쓴다. 값이 항목보다 적으면 남은 항목은 그대로 둔다.
        /// 메모리 쓰기 한 번으로 쓴다(<see cref="WriteItems"/>).
        /// </summary>
        public void WriteBlock(PlcBlock block, string commaSeparatedValues)
        {
            if (block is null) throw new ArgumentNullException(nameof(block));
            var values = (commaSeparatedValues ?? string.Empty).Split(',');
            if (values.Length > block.Items.Count)
                throw new FormatException("블록 " + block.Name + "의 항목은 " + block.Items.Count + "개인데 값이 " + values.Length + "개다.");
            WriteItems(block, values.Select((v, i) => new KeyValuePair<PlcItem, string>(block.Items[i], v)).ToList());
        }

        public async ValueTask DisposeAsync()
        {
            Memory.Written -= OnMemoryWritten;
            Memory.Read -= OnMemoryRead;
            try
            {
                await _relay.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                await _server.DisposeAsync().ConfigureAwait(false);
            }
        }

        public override string ToString() => Name;

        private void OnMemoryWritten(object? sender, McDeviceWrittenEventArgs e)
        {
            Raise(Written, e, "쓰기 알림");
            if (BlockWritten is null) return;

            foreach (var block in Catalog.Blocks)
            {
                if (block.Overlaps(e)) Raise(BlockWritten, new BlockWrittenEventArgs(block, e), "블록 쓰기 알림");
            }
        }

        private void OnMemoryRead(object? sender, McDeviceReadEventArgs e) => Raise(_read, e, "읽기 알림");

        private void Raise<T>(EventHandler<T>? handler, T args, string what)
        {
            if (handler is null) return;
            foreach (var single in handler.GetInvocationList())
            {
                try
                {
                    ((EventHandler<T>)single)(this, args);
                }
                catch (Exception ex)
                {
                    // 처리기 하나의 예외가 통신이나 다른 처리기를 멈추지 않게 한다. 흔적은 남긴다.
                    AppLog.HandlerFailed("장치 " + Name + " " + what + " 처리기", ex);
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
