using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace NexaEmulator.Mcp
{
    /// <summary><see cref="LineLog.Read"/>가 돌려준 줄들.</summary>
    internal sealed class LogPage
    {
        public LogPage(IReadOnlyList<string> lines, long next, bool more, bool earlier, bool dropped)
        {
            Lines = lines;
            Next = next;
            More = more;
            Earlier = earlier;
            Dropped = dropped;
        }

        public IReadOnlyList<string> Lines { get; }

        /// <summary>다음에 since로 줄 번호. 이 뒤의 줄부터 읽는다.</summary>
        public long Next { get; }

        /// <summary>since 뒤에 max보다 많아 뒤의 줄을 남겼다.</summary>
        public bool More { get; }

        /// <summary>since 없이 읽었는데 max보다 많아 앞의 줄을 뺐다(최근 것만 보였다).</summary>
        public bool Earlier { get; }

        /// <summary>since 바로 뒤의 줄이 이미 지워졌다(오래된 줄은 <see cref="LineLog"/>가 버린다).</summary>
        public bool Dropped { get; }
    }

    /// <summary>
    /// 콘솔 줄을 받아 최근 것만 번호를 붙여 둔다. MCP가 띄운 장치의 진행 기록을 에이전트가 이어 읽는다(<c>since</c>).
    /// 여러 스레드에서 써도 된다.
    /// </summary>
    internal sealed class LineLog : System.IO.TextWriter
    {
        private readonly object _gate = new object();
        private readonly Queue<KeyValuePair<long, string>> _lines = new Queue<KeyValuePair<long, string>>();
        private readonly StringBuilder _partial = new StringBuilder();
        private readonly int _capacity;
        private long _last;

        public LineLog(int capacity)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            _capacity = capacity;
        }

        public override Encoding Encoding => Encoding.UTF8;

        /// <summary>마지막 줄의 번호(줄이 없으면 0). 줄 번호는 1부터.</summary>
        public long Last
        {
            get
            {
                lock (_gate) return _last;
            }
        }

        public override void Write(char value)
        {
            lock (_gate)
            {
                if (value == '\n')
                {
                    Add(_partial.ToString().TrimEnd('\r'));
                    _partial.Clear();
                }
                else
                {
                    _partial.Append(value);
                }
            }
        }

        public override void Write(string? value)
        {
            if (value is null) return;
            lock (_gate)
            {
                foreach (var c in value) Write(c);
            }
        }

        public override void WriteLine(string? value)
        {
            lock (_gate)
            {
                _partial.Append(value);
                Add(_partial.ToString());
                _partial.Clear();
            }
        }

        /// <summary>
        /// since 뒤의 줄을 앞에서부터 max개. since가 없으면 최근 max개.
        /// <paramref name="device"/>를 주면 그 장치의 줄(<c>[장치]</c>)만.
        /// </summary>
        public LogPage Read(long? since, int max, string? device)
        {
            lock (_gate)
            {
                var oldest = _lines.Count == 0 ? _last + 1 : _lines.Peek().Key;
                var tag = string.IsNullOrWhiteSpace(device) ? null : "[" + device!.Trim() + "]";
                var matching = _lines.Where(l => (since is null || l.Key > since.Value) &&
                                                 (tag is null || l.Value.IndexOf(tag, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
                if (since is null)
                {
                    var earlier = matching.Count > max;
                    return new LogPage(matching.Skip(Math.Max(0, matching.Count - max)).Select(l => l.Value).ToList(), _last, false, earlier, false);
                }

                var page = matching.Take(max).ToList();
                var more = matching.Count > max;
                return new LogPage(page.Select(l => l.Value).ToList(), more ? page[page.Count - 1].Key : _last, more, false, since.Value + 1 < oldest);
            }
        }

        /// <summary>mark 뒤의 줄을 모두(남아 있는 것만) 한 글로.</summary>
        public string Since(long mark)
        {
            lock (_gate) return string.Join("\n", _lines.Where(l => l.Key > mark).Select(l => l.Value));
        }

        private void Add(string line)
        {
            _last++;
            _lines.Enqueue(new KeyValuePair<long, string>(_last, line));
            while (_lines.Count > _capacity) _lines.Dequeue();
        }
    }
}
