using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using NexaOps.Common;
using NexaSimulator.Scenarios;
using NexaSimulator.Secs;

namespace NexaSimulator.Desktop.ViewModels
{
    /// <summary>고를 수 있는 값 하나(메시지, 답). 값이 null이면 "정하지 않음"이다.</summary>
    public sealed class ScenarioChoice
    {
        public ScenarioChoice(string? value, string label)
        {
            Value = value;
            Label = label;
        }

        public string? Value { get; }

        public string Label { get; }

        public override string ToString() => Label;
    }

    /// <summary>그림과 색이 붙은 상태 글. 시나리오 목록과 단계 표가 같이 쓴다.</summary>
    public abstract class ScenarioStateRow : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public string StateText { get; private set; } = string.Empty;

        public string? StateTip { get; private set; }

        /// <summary>색: success, danger, warning, accent. 없으면 빈 글.</summary>
        public string Tone { get; private set; } = string.Empty;

        /// <summary>상태 그림(Segoe MDL2). 색만으로 가르지 않게 한다.</summary>
        public string Glyph => Tone == "success" ? "\uE73E" : Tone == "danger" ? "\uE711" : Tone == "warning" ? "\uE7BA" : Tone == "accent" ? "\uE768" : string.Empty;

        public void ShowState(string text, string tone, string? tip = null)
        {
            (StateText, Tone, StateTip) = (text, tone, tip);
            Changed(nameof(StateText), nameof(Tone), nameof(Glyph), nameof(StateTip));
        }

        protected void Changed(params string[] names)
        {
            foreach (var name in names) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    /// <summary>시나리오에서 고칠 곳 하나. 단계의 문제가 아니면 <see cref="Step"/>이 null이다.</summary>
    public sealed class ScenarioProblem
    {
        public ScenarioProblem(SecsStep? step, string text)
        {
            Step = step;
            Text = text;
        }

        public SecsStep? Step { get; }

        public string Text { get; }
    }

    /// <summary>시나리오 목록의 한 줄.</summary>
    public sealed class ScenarioRow : ScenarioStateRow
    {
        /// <param name="scenario">시나리오. 파일을 읽지 못했으면 null.</param>
        /// <param name="path">파일. 아직 저장하지 않았으면 null.</param>
        /// <param name="error">읽지 못한 까닭.</param>
        public ScenarioRow(Scenario? scenario, string? path, string? error = null)
        {
            Scenario = scenario;
            Path = path;
            Error = error;
            Stamp = StampOf(path);
            if (error != null) ShowState("읽지 못함", "danger", error);
        }

        public Scenario? Scenario { get; }

        public string? Path { get; private set; }

        public string? Error { get; }

        /// <summary>읽거나 쓴 때의 파일 시각. 밖에서 고친 파일을 모르고 덮어쓰지 않게 한다.</summary>
        public DateTime? Stamp { get; private set; }

        /// <summary>고칠 곳. 있으면 실행하지 못하고 저절로 시작하지도 않는다.</summary>
        public IReadOnlyList<ScenarioProblem> Problems { get; set; } = new ScenarioProblem[0];

        /// <summary>저장하지 않은 변경이 있는지.</summary>
        public bool IsDirty { get; private set; }

        /// <summary>단계를 고칠 때마다 는다. 도는 중에 바뀌었으면 그 실행의 결과는 단계 표에 보이지 않는다.</summary>
        public int Version { get; private set; }

        /// <summary>마지막 실행의 단계별 결과. 열쇠는 단계 번호.</summary>
        public Dictionary<string, StepProgress> Results { get; } = new Dictionary<string, StepProgress>();

        /// <summary>마지막으로 실패한 까닭. 같은 실패를 되풀이해 알리지 않는다.</summary>
        public string? LastProblem { get; set; }

        /// <summary>마지막에 시작한 실행과, 그때의 <see cref="Version"/>.</summary>
        public ScenarioRun? Run { get; private set; }

        public int RunVersion { get; private set; }

        /// <summary>지금 하는(끝났으면 마지막에 한) 단계.</summary>
        public StepProgress? At { get; set; }

        public bool IsRunning => Run?.State == ScenarioRunState.Running;

        public string Name => Scenario?.DisplayName ?? Scenarios.Scenario.NameOf(Path ?? string.Empty);

        public string Title => Name + (IsDirty ? " *" : string.Empty);

        public string StartText
        {
            get
            {
                if (Scenario is null) return string.Empty;
                string text;
                switch (Scenario.StartKind)
                {
                    case ScenarioStart.Connected:
                        text = "연결될 때마다";
                        break;
                    case ScenarioStart.Received:
                        text = (Scenario.Steps.FirstOrDefault()?.Receive ?? "첫 단계의 메시지") + " 받을 때마다";
                        break;
                    case ScenarioStart.Every:
                        text = DurationText.Words(Scenario.EveryValue) + "마다";
                        break;
                    default:
                        return "직접 실행";
                }

                return Scenario.Enabled ? text : text + " (자동 시작 꺼짐)";
            }
        }

        public void MarkRun(ScenarioRun run)
        {
            Run = run;
            RunVersion = Version;
            At = null;
            Results.Clear();
        }

        /// <param name="steps">단계를 고쳤는지. 그러면 앞 실행의 결과를 지운다.</param>
        public void MarkChanged(bool steps)
        {
            IsDirty = true;
            if (steps)
            {
                Version++;
                Results.Clear();
                if (!IsRunning) (Run, At) = (null, null);
            }

            Refresh();
        }

        public void MarkSaved(string path)
        {
            Path = path;
            Stamp = StampOf(path);
            IsDirty = false;
            Refresh();
        }

        /// <summary>변경을 버리기로 했다.</summary>
        public void ForgetChanges() => IsDirty = false;

        /// <summary>파일의 고친 시각. 없거나 읽지 못하면 null.</summary>
        public static DateTime? StampOf(string? path)
        {
            try
            {
                return path != null && File.Exists(path) ? File.GetLastWriteTimeUtc(path) : (DateTime?)null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>상태 칸을 지금 모습(실행, 고칠 곳, 마지막 결과)에 맞춘다.</summary>
        public void ShowStatus()
        {
            if (Error != null) return;
            var at = At is null ? string.Empty : At.Number + "번 " + ScenarioStepRow.KindOf(At.Step);
            if (IsRunning) ShowState(at.Length == 0 ? "실행 중" : "실행 중: " + at, "accent", "시작: " + Run!.Reason);
            else if (Problems.Count > 0) ShowState("확인 필요: " + Problems[0].Text, "warning", string.Join("\n", Problems.Select(p => p.Text)));
            else if (Run is null) ShowState(string.Empty, string.Empty);
            else if (Run.State == ScenarioRunState.Done) ShowState("완료 " + Clock(Run), "success", "시작: " + Run.Reason);
            else if (Run.State == ScenarioRunState.Stopped) ShowState("중지 " + Clock(Run), string.Empty, Run.Problem);
            else ShowState("실패: " + (at.Length == 0 ? string.Empty : at + ", ") + (At?.ShortText ?? string.Empty), "danger", Run.Problem);
        }

        private static string Clock(ScenarioRun run) =>
            (run.StartedAt + run.Elapsed).ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " (" + run.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "초)";

        public void Refresh() => Changed(nameof(Title), nameof(StartText));
    }

    /// <summary>단계 표의 한 줄.</summary>
    public sealed class ScenarioStepRow : ScenarioStateRow
    {
        public ScenarioStepRow(SecsStep step, string number, int depth)
        {
            Step = step;
            Number = number;
            Indent = new Thickness(depth * 18, 0, 0, 0);
        }

        public SecsStep Step { get; }

        public string Number { get; }

        public Thickness Indent { get; }

        public string KindText => KindOf(Step);

        public string KindGlyph => Step.IsSend ? "\uE74A" : Step.IsReceive ? "\uE74B" : Step.IsRepeat ? "\uE8EE" : Step.IsWait ? "\uE71B" : "\uE823";

        /// <summary>내용 칸의 앞: 메시지, 시간, 횟수.</summary>
        public string What => Step.IsSend ? Step.Send!
            : Step.IsReceive ? Step.Receive!
            : Step.IsRepeat ? Step.Repeat == 0 ? "중지할 때까지" : (Step.Repeat ?? 0).ToString(CultureInfo.InvariantCulture) + "번"
            : Step.IsWait ? "상대가 연결할 때까지"
            : DurationText.Words(Step.DelayValue);

        /// <summary>내용 칸의 뒤(흐리게): 답, 바꾼 값, 시간.</summary>
        public string More
        {
            get
            {
                var parts = new List<string>();
                if (Step.IsSend && !string.IsNullOrWhiteSpace(Step.Reply)) parts.Add("답 " + Step.Reply);
                if (Step.IsReceive && !string.IsNullOrWhiteSpace(Step.Answer)) parts.Add("답 " + Step.Answer);
                if (Step.Set is { Count: > 0 } set) parts.Add(set.Count == 1 ? set.Keys.First() + "=" + ReceivedValues.Brief(set.Values.First() ?? string.Empty) : "값 " + set.Count + "개 변경");
                if (Step.IsReceive || Step.IsWait) parts.Add(Step.WithinValue == TimeSpan.Zero ? "제한 없이 대기" : DurationText.Words(Step.WithinValue) + "까지 대기");
                if (Step.UsesLink && Step.DelayValue > TimeSpan.Zero) parts.Add(DurationText.Words(Step.DelayValue) + " 쉬고 시작");
                return parts.Count == 0 ? string.Empty : "   " + string.Join(" · ", parts);
            }
        }

        /// <summary>칸이 좁아 잘린 글을 모두 보인다.</summary>
        public string Tip => (What + "\n" + More.Trim().Replace(" · ", "\n")).Trim();

        public static string KindOf(SecsStep step) => step.IsSend ? "보내기" : step.IsReceive ? "받기" : step.IsRepeat ? "되풀이" : step.IsWait ? "연결 대기" : "쉬기";

        public void Refresh() => Changed(nameof(What), nameof(More), nameof(Tip));

        /// <summary>실행 결과를 보인다. 돌지 않았으면 null.</summary>
        /// <param name="running">그 실행이 아직 도는지. 끝났는데 도는 단계로 남은 것은 거기서 멈춘 것이다.</param>
        public void ShowResult(StepProgress? result, bool running)
        {
            if (result is null)
            {
                ShowState(string.Empty, string.Empty);
                return;
            }

            if (result.State != StepState.Running)
            {
                ShowState(result.ShortText, result.State == StepState.Done ? "success" : "danger", result.Text);
                return;
            }

            // 되풀이는 몇 번째인지 보인다.
            var round = Step.IsRepeat && result.Round > 0 ? result.Round.ToString(CultureInfo.InvariantCulture) + (Step.Repeat > 0 ? "/" + Step.Repeat : string.Empty) + "번째" : null;
            if (running) ShowState(round ?? "실행 중", "accent");
            else ShowState(round is null ? "중지" : round + "에서 중지", "warning");
        }

        /// <summary>실행 전에 고칠 곳을 보인다.</summary>
        public void ShowProblem(string text) => ShowState(text, "warning", text);
    }

    /// <summary>보낼 값 한 줄: SMD의 항목과, 이 단계에서 바꿔 보낼 값.</summary>
    public sealed class ScenarioValueRow : INotifyPropertyChanged
    {
        private readonly Action<string, string> _changed;
        private string _value;

        /// <param name="key">set에 적힌 이름. 아직 없으면 새로 적을 이름.</param>
        public ScenarioValueRow(string key, SmdItem item, string value, Action<string, string> changed)
        {
            Key = key;
            Label = item.Name.Length > 0 ? item.Name : item.Path.Split('/').Last();
            Path = item.Path + " (" + item.Format + ")";
            Default = item.Value.Length == 0 ? "(빈 값)" : item.Value;
            _value = value;
            _changed = changed;
        }

        /// <summary>단계에는 적혀 있지만 메시지에 없는 항목. 값을 지우면 단계에서도 지워진다.</summary>
        public ScenarioValueRow(string key, string value, Action<string, string> changed)
        {
            Key = key;
            Label = key;
            Path = key + ": 메시지에 없는 항목";
            Default = "(메시지에 없음)";
            _value = value;
            _changed = changed;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>set에 적는 이름.</summary>
        public string Key { get; }

        public string Label { get; }

        public string Path { get; }

        public string Default { get; }

        /// <summary>좁은 칸에서 잘린 값을 모두 보인다. 비었으면 null.</summary>
        public string? ValueTip => _value.Length == 0 ? null : _value;

        /// <summary>바꿔 보낼 값. 비우면 SMD의 값을 보낸다.</summary>
        public string Value
        {
            get => _value;
            set
            {
                if (_value == value) return;
                _value = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ValueTip)));
                _changed(Key, value);
            }
        }
    }
}
