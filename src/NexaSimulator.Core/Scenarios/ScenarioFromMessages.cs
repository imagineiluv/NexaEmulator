using System;
using System.Collections.Generic;
using System.Linq;
using NexaGEM.Abstractions;
using NexaOps.Common;
using NexaSimulator.Secs;

namespace NexaSimulator.Scenarios
{
    /// <summary>
    /// 주고받은 메시지로 시나리오를 만든다. 보낸 요청은 send(받은 답은 reply), 받은 요청은 receive(보낸 답은 answer)가 된다.
    /// SMD에 적힌 값과 다르게 보낸 값은 set에 적고, 보내기 전에 비었던 시간은 delay에 적는다.
    /// </summary>
    public static class ScenarioFromMessages
    {
        /// <summary>이보다 짧은 사이는 적지 않는다.</summary>
        private static readonly TimeSpan ShortestDelay = TimeSpan.FromMilliseconds(100);

        /// <summary>만든 receive가 기다리는 시간. 사람이 상대를 다루는 동안 기다릴 수 있게 기본값보다 길게 둔다.</summary>
        public const string ReceiveWithin = "30s";

        /// <param name="chosen">고른 메시지(오간 순서).</param>
        /// <param name="all">요청의 답을 찾을 메시지 전체(오간 순서).</param>
        /// <param name="role">이쪽이 맡은 쪽.</param>
        /// <param name="smd">정의.</param>
        /// <param name="define">보낼 메시지의 정의가 SMD에 없을 때 부른다. 정의를 SMD에 넣고 돌려준다. 만들지 못하면 null.</param>
        /// <returns>단계. 고른 것 가운데 요청(홀수 Function)이 없으면 빈 목록.</returns>
        public static List<SecsStep> Build(IReadOnlyList<LogEntry> chosen, IReadOnlyList<LogEntry> all, EquipmentRole role, SmdFile smd, Func<LogEntry, SmdMessage?> define)
        {
            var other = role == EquipmentRole.Host ? EquipmentRole.Equipment : EquipmentRole.Host;
            var steps = new List<SecsStep>();
            string? before = null; // 앞 단계의 일이 끝난 시각
            foreach (var entry in chosen)
            {
                if (entry.Problem != null || (entry.Function & 1) == 0 || entry.Direction == LogDirection.Unknown) continue;
                var reply = entry.Wait ? ReplyOf(entry, all) : null;
                SecsStep step;
                if (entry.Direction == LogDirection.Sent)
                {
                    if (!(DefinitionOf(entry, role, smd, define) is { } message)) continue;
                    step = new SecsStep { Send = message.Name, Set = Changes(message, entry), Reply = reply is null ? null : "S" + reply.Stream + "F" + reply.Function };
                    if (SecsPairs.Between(before, entry.Time) is { } gap && gap >= ShortestDelay)
                        step.Delay = DurationText.Format(TimeSpan.FromMilliseconds(Math.Round(gap.TotalMilliseconds / 100) * 100));
                }
                else
                {
                    var (definition, differences) = SmdCheck.Find(smd, entry.Stream, entry.Function, entry.Body?.Item, other);
                    step = new SecsStep { Receive = definition != null && differences.Count == 0 ? definition.Name : "S" + entry.Stream + "F" + entry.Function, Within = ReceiveWithin };
                    if (reply != null && DefinitionOf(reply, role, smd, define) is { } answer)
                    {
                        step.Answer = answer.Name;
                        step.Set = Changes(answer, reply);
                    }
                }

                steps.Add(step);
                before = (reply ?? entry).Time ?? entry.Time;
            }

            return steps;
        }

        /// <summary>요청 뒤에 반대 방향으로 간, SystemBytes가 같은 답.</summary>
        private static LogEntry? ReplyOf(LogEntry request, IReadOnlyList<LogEntry> all)
        {
            var back = request.Direction == LogDirection.Sent ? LogDirection.Received : LogDirection.Sent;
            return all.SkipWhile(e => !ReferenceEquals(e, request)).Skip(1).FirstOrDefault(e =>
                e.Direction == back && e.SystemBytes == request.SystemBytes && e.Stream == request.Stream && e.Problem is null
                && (e.Function == request.Function + 1 || e.Function == 0));
        }

        private static SmdMessage? DefinitionOf(LogEntry entry, EquipmentRole sender, SmdFile smd, Func<LogEntry, SmdMessage?> define)
        {
            var (definition, differences) = SmdCheck.Find(smd, entry.Stream, entry.Function, entry.Body?.Item, sender);
            return definition != null && differences.Count == 0 && Pairs(definition, entry) != null ? definition : define(entry);
        }

        /// <summary>SMD에 적힌 값과 다르게 보낸 값. 모두 같으면 null.</summary>
        private static Dictionary<string, string>? Changes(SmdMessage definition, LogEntry entry)
        {
            var changes = new Dictionary<string, string>();
            foreach (var (item, sent) in Pairs(definition, entry) ?? new List<(SmdItem, SmdItem)>())
            {
                // 자리표시({now} 등)는 보낼 때마다 바뀌는 값이다. 그대로 둔다.
                if (item.HasPlaceholder || Same(item, sent)) continue;
                changes[StepValues.KeyOf(definition, item)] = sent.Value;
            }

            return changes.Count == 0 ? null : changes;
        }

        /// <summary>정의의 값 항목과 실제로 오간 값 항목을 차례로 짝지은 것. 모양이 다르면(되풀이되는 리스트의 수 등) null.</summary>
        private static List<(SmdItem Definition, SmdItem Actual)>? Pairs(SmdMessage definition, LogEntry entry)
        {
            var actual = SmdFile.Create().Add("actual", entry.Stream, entry.Function, entry.Wait, definition.Direction);
            actual.SetBody(entry.Body?.Item);
            var pairs = new List<(SmdItem, SmdItem)>();
            bool Visit(SmdItem? a, SmdItem? b)
            {
                if (a is null || b is null) return a is null && b is null;
                if (a.Format != b.Format || a.Children.Count != b.Children.Count) return false;
                if (!a.IsList) pairs.Add((a, b));
                for (var i = 0; i < a.Children.Count; i++)
                    if (!Visit(a.Children[i], b.Children[i])) return false;
                return true;
            }

            return Visit(definition.Body, actual.Body) ? pairs : null;
        }

        private static bool Same(SmdItem definition, SmdItem sent)
        {
            try
            {
                return Equals(definition.ToItem(), sent.ToItem());
            }
            catch (SmdException)
            {
                return false; // 정의의 값이 틀렸다. 실제로 오간 값을 쓴다.
            }
        }
    }
}
