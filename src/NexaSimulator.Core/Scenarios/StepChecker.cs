using System;
using System.Collections.Generic;
using System.Globalization;
using NexaSimulator.Secs;

namespace NexaSimulator.Scenarios
{
    /// <summary>단계에서 고칠 곳 하나.</summary>
    public sealed class StepProblem
    {
        internal StepProblem(SecsStep step, string where, string text, string shortText)
        {
            Step = step;
            Where = where;
            Text = text;
            ShortText = shortText;
        }

        public SecsStep Step { get; }

        /// <summary>어느 단계인지. 예: "3-2번째 단계(send S6F11_LotStarted)".</summary>
        public string Where { get; }

        /// <summary>고칠 곳(단계 번호 없이).</summary>
        public string Text { get; }

        /// <summary>화면에 보일 짧은 글.</summary>
        public string ShortText { get; }

        public override string ToString() => Where + ": " + Text;
    }

    /// <summary>단계가 SMD에 맞는지 돌리기 전에 본다: 메시지 이름, 답의 번호, 바꿀 항목과 값.</summary>
    public static class StepChecker
    {
        /// <param name="steps">단계.</param>
        /// <param name="what">글에 쓸 말(예: "secs 단계").</param>
        /// <param name="smd">단계가 쓸 SMD와 그 이름(글에 쓴다). 연결을 찾지 못하면 까닭을 넣고 null.</param>
        /// <param name="report">고칠 곳마다 부른다.</param>
        public static void Check(IReadOnlyList<SecsStep> steps, string what, Func<SecsStep, string, (SmdFile Smd, string Owner)?> smd, Action<StepProblem> report) =>
            Check(steps, what, smd, report, string.Empty, new Dictionary<string, SmdMessage>(StringComparer.OrdinalIgnoreCase));

        /// <summary>
        /// 이 단계가 보낼 값에 옮겨 적을 수 있는 메시지: 앞 단계가 이름으로 받는 것과, 이 단계가 받기면 지금 받는 것. 가까운 것부터.
        /// </summary>
        public static IReadOnlyList<SmdMessage> ReceivedBefore(IReadOnlyList<SecsStep> steps, SecsStep step, SmdFile smd)
        {
            var found = new List<SmdMessage>();
            foreach (var (at, _, _) in ScenarioEdit.Flatten(steps))
            {
                var last = ReferenceEquals(at, step);
                var name = at.IsReceive ? at.Receive : last ? null : at.Reply;
                if (!string.IsNullOrWhiteSpace(name) && !SecsStep.TrySxFy(name, out _, out _) && Find(smd, name!) is { } message)
                {
                    found.Remove(message);
                    found.Insert(0, message);
                }

                if (last) break;
            }

            return found;
        }

        private static void Check(IReadOnlyList<SecsStep> steps, string what, Func<SecsStep, string, (SmdFile Smd, string Owner)?> smd, Action<StepProblem> report, string prefix, Dictionary<string, SmdMessage> known)
        {
            for (var i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                var number = prefix + (i + 1).ToString(CultureInfo.InvariantCulture);
                if (step.IsRepeat)
                {
                    Check(step.Steps!, what, smd, report, number + "-", known);
                    continue;
                }

                if (!step.UsesLink) continue;
                var where = number + "번째 " + what + "(" + step.DisplayName + ")";
                if (!(smd(step, where) is { } found)) continue;
                void Tell(string text, string shortText) => report(new StepProblem(step, where, text, shortText));
                SmdMessage? Need(string? name)
                {
                    if (string.IsNullOrWhiteSpace(name)) return null;
                    var message = Find(found.Smd, name!);
                    if (message is null) Tell(found.Owner + "에 메시지 '" + name!.Trim() + "'가 없다.", "SMD에 메시지 없음: " + name!.Trim());
                    return message;
                }

                var sending = Need(step.Send);
                var reply = SecsStep.TrySxFy(step.Reply, out _, out _) ? null : Need(step.Reply);
                SmdMessage? request = null;
                if (!SecsStep.TrySxFy(step.Receive, out var stream, out var function)) request = Need(step.Receive);
                if (request != null)
                {
                    (stream, function) = (request.Stream, request.Function);
                    known[request.Name] = request; // 이 요청에 보낼 답에도 쓸 수 있다.
                }

                var answer = Need(step.Answer);
                if (answer != null && stream + function > 0 && (answer.Stream != stream || (answer.Function != 0 && answer.Function != function + 1) || (function & 1) == 0))
                    Tell("answer(" + answer.SxFy + " " + answer.Name + ")는 S" + stream + "F" + function + "의 답이 아니다.", "보낼 답의 번호가 요청과 다름: " + answer.SxFy);

                if ((sending ?? answer) is { } target && step.Set != null) CheckSet(step.Set, target, known, Tell);
                if (reply != null) known[reply.Name] = reply;
            }
        }

        private static void CheckSet(Dictionary<string, string> set, SmdMessage target, IReadOnlyDictionary<string, SmdMessage> known, Action<string, string> tell)
        {
            foreach (var pair in set)
            {
                if (StepValues.Find(target, pair.Key, out var problem) is null)
                {
                    tell("set: " + problem, "보낼 값의 항목을 찾지 못함: " + pair.Key);
                    continue;
                }

                var value = pair.Value ?? string.Empty;
                if (ReceivedValues.Check(value, known) is { } wrong)
                {
                    tell("set: " + wrong.Text, wrong.ShortText);
                    continue;
                }

                try
                {
                    // 받을 값은 아직 모른다. 어느 형식에나 맞는 0으로 보고 나머지 글자만 확인한다.
                    var sample = ReceivedValues.Fill(value, (_, _) => "0");
                    _ = StepValues.Apply(target, new Dictionary<string, string> { [pair.Key] = sample }, 1).Body?.ToItem();
                }
                catch (SmdException ex)
                {
                    tell("set: " + ex.Message, "보낼 값의 형식이 다름: " + pair.Key);
                }
            }
        }

        /// <summary>이름으로 정의를 찾는다(대소문자 구분 없이). 없으면 null.</summary>
        internal static SmdMessage? Find(SmdFile smd, string name)
        {
            foreach (var message in smd.Messages)
                if (string.Equals(message.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)) return message;
            return null;
        }
    }
}
