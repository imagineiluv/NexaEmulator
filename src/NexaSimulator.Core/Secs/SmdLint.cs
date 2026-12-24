using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NexaSimulator.Secs
{
    /// <summary>SMD 검사에서 찾은 것 하나.</summary>
    public sealed class SmdProblem
    {
        internal SmdProblem(SmdMessage message, bool isNote, string text)
        {
            Message = message;
            IsNote = isNote;
            Text = text;
        }

        /// <summary>어느 메시지 정의인지.</summary>
        public SmdMessage Message { get; }

        /// <summary>고칠 곳이 아니라 알아 둘 것이면 참.</summary>
        public bool IsNote { get; }

        /// <summary>무엇이 틀렸는지.</summary>
        public string Text { get; }

        /// <inheritdoc />
        public override string ToString() => Message.SxFy + " " + Message.Name + " · " + Text;
    }

    /// <summary>
    /// SMD 정의 자체가 앞뒤가 맞는지 본다. 적힌 개수와 항목 수, 값의 길이와 개수, W와 응답 정의처럼
    /// 사양서를 옮겨 적다가 틀리기 쉬운 곳을 찾는다.
    /// </summary>
    public static class SmdLint
    {
        private static readonly string[] KnownDirections = { "H->E", "E<-H", "H<-E", "E->H", "H<->E", "E<->H" };

        /// <summary>파일의 모든 정의를 본다. 파일에 적힌 차례로 돌려준다.</summary>
        public static IReadOnlyList<SmdProblem> Check(SmdFile file)
        {
            if (file is null) throw new ArgumentNullException(nameof(file));
            var found = new List<SmdProblem>();
            var names = file.Messages.GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            foreach (var message in file.Messages)
            {
                void Problem(string text) => found.Add(new SmdProblem(message, false, text));
                void Note(string text) => found.Add(new SmdProblem(message, true, text));

                if (names[message.Name] > 1) Problem("같은 이름의 메시지가 " + names[message.Name] + "개 있다.");
                var direction = message.Direction.Replace(" ", string.Empty);
                // 빈 방향은 양쪽이 보낸다는 뜻으로 쓴다. 적었는데 모르는 글이면 잘못 적은 것이다.
                if (direction.Length > 0 && !KnownDirections.Contains(direction))
                    Problem("방향 '" + message.Direction + "'을 모른다(H->E, H<-E, H<->E 가운데 하나). 양쪽이 보내는 것으로 본다.");
                if (!message.IsPrimary && message.Wait) Problem("응답 메시지(짝수 Function)에 W가 켜져 있다.");

                if (message.IsPrimary)
                {
                    var reply = "S" + message.Stream + "F" + (message.Function + 1);
                    var hasReply = file.Messages.Any(m => m.Stream == message.Stream && m.Function == message.Function + 1);
                    if (message.Wait && !hasReply) Note("W가 켜져 있는데 응답 정의(" + reply + ")가 없다.");
                    if (!message.Wait && hasReply) Note("응답 정의(" + reply + ")가 있는데 W가 꺼져 있다.");
                }

                if (message.Body is not null) Check(message.Body, Problem, Note);
            }

            return found;
        }

        private static void Check(SmdItem item, Action<string> problem, Action<string> note)
        {
            if (item.IsList)
            {
                var repeats = !item.Fixed && item.Children.Count <= 1;
                if (!repeats && item.Count is int declared && declared != item.Children.Count)
                    problem(item.Path + ": 개수는 " + declared + "로 적혀 있는데 항목이 " + item.Children.Count + "개다.");
                if (!item.Fixed && item.Children.Count >= 2)
                    note(item.Path + ": 가변 리스트인데 항목이 " + item.Children.Count + "개다. 항목 수가 꼭 같아야 하는 것으로 본다.");
                foreach (var child in item.Children) Check(child, problem, note);
                return;
            }

            if (item.SecsFormat is null) return; // 형식이 정해지지 않은 항목(X)은 무엇이 와도 맞다.
            int actual;
            try
            {
                actual = item.ToItem().Count;
            }
            catch (SmdException ex)
            {
                problem(ex.Message);
                return;
            }

            // 받은 메시지를 이 정의와 비교할 때와 같은 규칙이다. 빈 값은 아직 적지 않은 것으로 보고 넘어간다.
            var count = item.Count ?? 0;
            if (item.Value.Length == 0 || count <= 0) return;
            if (item.Fixed ? actual != count : actual > count)
            {
                var text = item.Format == "A" || item.Format == "J";
                problem(item.Path + ": 값은 " + (text ? "글자가 " : "수가 ") + actual.ToString(CultureInfo.InvariantCulture) + "개인데 개수는 " +
                        (item.Fixed ? "고정 " : "최대 ") + count + "이다. 이대로 보내면 이 정의와 다르다고 나온다.");
            }
        }
    }
}
