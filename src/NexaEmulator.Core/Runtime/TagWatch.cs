using System;
using System.Collections.Generic;
using System.Linq;
using NexaEmulator.Tags;
using NexaLogic.Plc.Simulator;

namespace NexaEmulator.Runtime
{
    /// <summary>고정한 항목의 값이 바뀐 한 번.</summary>
    public sealed class TagChange
    {
        public TagChange(DateTimeOffset timestamp, string device, PlcBlock block, PlcItem item, string oldValue, string newValue, bool byClient)
        {
            Timestamp = timestamp;
            Device = device;
            Block = block;
            Item = item;
            OldValue = oldValue;
            NewValue = newValue;
            ByClient = byClient;
        }

        public DateTimeOffset Timestamp { get; }

        public string Device { get; }

        public PlcBlock Block { get; }

        public PlcItem Item { get; }

        public string OldValue { get; }

        public string NewValue { get; }

        /// <summary>클라이언트가 쓴 것인지(아니면 에뮬레이터 쪽 쓰기: 워크플로우, 태그 탭, 상태 불러오기).</summary>
        public bool ByClient { get; }
    }

    /// <summary>
    /// 고정한 항목(블록.항목)의 값 변화를 본다. 장치 메모리 쓰기 알림마다 그 쓰기와 겹치는 블록의 고정 항목을 다시 읽어
    /// 앞 값과 다르면 <see cref="TagChange"/>로 알린다. 같은 값을 다시 쓴 것은 알리지 않는다.
    /// 쓰기 알림은 통신 스레드에서도 오므로 잠금으로 지킨다.
    /// </summary>
    public sealed class TagWatch
    {
        private readonly object _gate = new object();
        private readonly Dictionary<PlcItem, Watched> _watched = new Dictionary<PlcItem, Watched>();

        public TagWatch(PlcDevice device)
        {
            Device = device ?? throw new ArgumentNullException(nameof(device));
        }

        public PlcDevice Device { get; }

        /// <summary>고정한 항목 수.</summary>
        public int Count
        {
            get
            {
                lock (_gate) return _watched.Count;
            }
        }

        /// <summary>고정한 항목의 "블록.항목" 이름(MAP 순서).</summary>
        public IReadOnlyList<string> Keys
        {
            get
            {
                lock (_gate) return _watched.Values.OrderBy(w => w.Order).Select(w => Key(w.Block, w.Item)).ToList();
            }
        }

        public static string Key(PlcBlock block, PlcItem item) => block.Name + "." + item.Name;

        public bool IsPinned(PlcItem item)
        {
            lock (_gate) return _watched.ContainsKey(item);
        }

        /// <summary>고정한다. 지금 값을 앞 값으로 기억한다. 이미 고정했으면 아무것도 하지 않는다.</summary>
        public void Pin(PlcBlock block, PlcItem item)
        {
            if (block is null) throw new ArgumentNullException(nameof(block));
            if (item is null) throw new ArgumentNullException(nameof(item));
            var order = Device.Catalog.Blocks.ToList().IndexOf(block) * 10000 + block.Items.ToList().IndexOf(item);
            lock (_gate)
            {
                if (_watched.ContainsKey(item)) return;
                _watched[item] = new Watched(block, item, order, Read(block, item));
            }
        }

        /// <summary>"블록.항목" 이름으로 고정한다(다시 띄운 장치에 고정을 옮길 때). 없는 이름이면 false.</summary>
        public bool Pin(string key)
        {
            foreach (var block in Device.Catalog.Blocks)
            {
                var item = block.Items.FirstOrDefault(i => string.Equals(Key(block, i), key, StringComparison.OrdinalIgnoreCase));
                if (item is null) continue;
                Pin(block, item);
                return true;
            }

            return false;
        }

        public void Unpin(PlcItem item)
        {
            lock (_gate) _watched.Remove(item);
        }

        /// <summary>쓰기 알림 하나를 보고, 고정 항목 가운데 값이 바뀐 것을 돌려준다.</summary>
        public IReadOnlyList<TagChange> OnWritten(McDeviceWrittenEventArgs write)
        {
            if (write is null) throw new ArgumentNullException(nameof(write));
            List<TagChange>? changes = null;
            lock (_gate)
            {
                if (_watched.Count == 0) return Array.Empty<TagChange>();
                foreach (var watched in _watched.Values.OrderBy(w => w.Order))
                {
                    if (!watched.Block.Overlaps(write)) continue;
                    var value = Read(watched.Block, watched.Item);
                    if (string.Equals(value, watched.Value, StringComparison.Ordinal)) continue;
                    (changes ??= new List<TagChange>()).Add(new TagChange(write.Timestamp, Device.Name, watched.Block, watched.Item, watched.Value, value,
                        write.Source == McWriteSource.Client));
                    watched.Value = value;
                }
            }

            return (IReadOnlyList<TagChange>?)changes ?? Array.Empty<TagChange>();
        }

        private string Read(PlcBlock block, PlcItem item)
        {
            try
            {
                return Device.ReadItem(block, item);
            }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is OverflowException)
            {
                return "! " + ex.Message;
            }
        }

        private sealed class Watched
        {
            public Watched(PlcBlock block, PlcItem item, int order, string value)
            {
                Block = block;
                Item = item;
                Order = order;
                Value = value;
            }

            public PlcBlock Block { get; }

            public PlcItem Item { get; }

            public int Order { get; }

            public string Value { get; set; }
        }
    }
}
