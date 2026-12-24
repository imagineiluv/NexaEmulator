using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NexaGEM.Abstractions;
using NexaSimulator.Secs;

namespace NexaSimulator.Scenarios
{
    /// <summary>단계를 돌릴 연결. 창 없는 연결(<see cref="Runtime.SecsLink"/>)과 화면의 연결이 이것으로 보인다.</summary>
    public interface IStepLink
    {
        string Name { get; }

        /// <summary>HSMS Selected 상태인지.</summary>
        bool IsConnected { get; }

        /// <summary>마지막 상태 글.</summary>
        string StateText { get; }

        /// <summary>이 연결이 맡은 쪽.</summary>
        EquipmentRole Role { get; }

        /// <summary>메시지 정의.</summary>
        SmdFile Smd { get; }

        /// <summary>받은 메시지.</summary>
        ReceivedMessages Received { get; }

        /// <summary>보낸다. 요청(W)이면 답을 기다려 돌려주고, 아니면 null.</summary>
        Task<SecsMessage?> SendAsync(byte stream, byte function, bool wait, Item? body, string? name = null);
    }

    /// <summary>받은 메시지 한 건.</summary>
    public sealed class ReceivedMessage
    {
        internal ReceivedMessage(long number, LogEntry entry)
        {
            Number = number;
            Entry = entry;
        }

        /// <summary>몇 번째로 받은 것인지(1부터).</summary>
        public long Number { get; }

        public LogEntry Entry { get; }
    }

    /// <summary>한 연결이 받은 메시지를 최근 것부터 <see cref="Max"/>개 기억한다. "기록 안 함" 메시지도 넣는다. 여러 스레드에서 써도 된다.</summary>
    public sealed class ReceivedMessages
    {
        public const int Max = 500;

        private readonly object _gate = new object();
        private readonly Queue<ReceivedMessage> _messages = new Queue<ReceivedMessage>();
        private long _number;

        /// <summary>마지막으로 받은 것의 번호. 없으면 0.</summary>
        public long LastNumber
        {
            get
            {
                lock (_gate) return _number;
            }
        }

        public ReceivedMessage Add(LogEntry entry)
        {
            lock (_gate)
            {
                var message = new ReceivedMessage(++_number, entry);
                _messages.Enqueue(message);
                while (_messages.Count > Max) _messages.Dequeue();
                return message;
            }
        }

        /// <summary>이 요청이 몇 번째로 받은 것인지. 기억하지 않으면 0. 상대가 같은 SystemBytes를 다시 쓰면 마지막 것이다.</summary>
        public long NumberOf(SecsMessage request)
        {
            lock (_gate)
            {
                return _messages.LastOrDefault(m => m.Entry.SystemBytes == request.SystemBytes && m.Entry.Stream == request.Stream && m.Entry.Function == request.Function)?.Number ?? 0;
            }
        }

        /// <summary><paramref name="number"/>번 뒤에 받은 것(오래된 것부터).</summary>
        public IReadOnlyList<ReceivedMessage> After(long number)
        {
            lock (_gate) return _number <= number ? new ReceivedMessage[0] : _messages.Where(m => m.Number > number).ToArray();
        }
    }
}
