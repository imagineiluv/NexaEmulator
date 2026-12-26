using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaFramework.Design;
using NexaLogic.Plc.Simulator;
using NexaOps.Common;
using NexaOps.Common.Wpf;

namespace NexaEmulator.Desktop.ViewModels
{
    public abstract class ObservableObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            Raise(name);
            return true;
        }

        protected void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>콤보 상자 항목: 값과 보일 글.</summary>
    public sealed class Choice<T>
    {
        public Choice(T value, string text)
        {
            Value = value;
            Text = text;
        }

        public T Value { get; }

        public string Text { get; }

        public override string ToString() => Text;
    }

    public enum DeviceState
    {
        Listening,
        Suspended,
        Failed,
    }

    public sealed class DeviceRow : ObservableObject
    {
        private string _endpoint = string.Empty;
        private string _connectionText = string.Empty;
        private DeviceState _state;
        private string _suspendTip = string.Empty;
        private string _suspendGlyph = IconGlyphs.Power;
        private string _suspendText = "연결 끊고 새 접속 막기";

        public DeviceRow(DeviceRuntime runtime)
        {
            Runtime = runtime;
            Refresh();
        }

        public DeviceRuntime Runtime { get; }

        public string Name => Runtime.Name;

        public string? Error => Runtime.Error;

        public bool HasError => Runtime.Device is null;

        public bool CanSuspend => !HasError;

        public string Endpoint
        {
            get => _endpoint;
            private set => Set(ref _endpoint, value);
        }

        public string ConnectionText
        {
            get => _connectionText;
            private set
            {
                if (Set(ref _connectionText, value)) Raise(nameof(ConnectionShort));
            }
        }

        /// <summary>주소 뒤에 붙는 짧은 글.</summary>
        public string ConnectionShort => " · " + ConnectionText.Replace("클라이언트 ", string.Empty);

        public DeviceState State
        {
            get => _state;
            private set => Set(ref _state, value);
        }

        public string SuspendTip
        {
            get => _suspendTip;
            private set => Set(ref _suspendTip, value);
        }

        public string SuspendGlyph
        {
            get => _suspendGlyph;
            private set => Set(ref _suspendGlyph, value);
        }

        /// <summary>오른쪽 단추 메뉴의 글. 카드의 전원 단추와 같은 일이다.</summary>
        public string SuspendText
        {
            get => _suspendText;
            private set => Set(ref _suspendText, value);
        }

        public void Refresh()
        {
            var device = Runtime.Device;
            if (device is null)
            {
                State = DeviceState.Failed;
                Endpoint = "시작 실패";
                ConnectionText = "오류";
                return;
            }

            var endpoint = device.LocalEndPoint;
            Endpoint = endpoint is null ? device.ListenAddress + ":" + device.RequestedPort : endpoint.Address + ":" + endpoint.Port;
            State = device.IsListening ? DeviceState.Listening : DeviceState.Suspended;
            var faulted = device.Faults.IsActive;
            ConnectionText = device.IsListening
                ? (faulted ? "연결 " + device.ConnectedClientCount + " · ! 통신 이상" : "클라이언트 연결 " + device.ConnectedClientCount)
                : "끊음 · 새 접속 막음";
            SuspendTip = device.IsListening ? "연결 끊기: 클라이언트 연결을 끊고 새 접속 막기(메모리 값은 유지)" : "다시 받기";
            SuspendGlyph = device.IsListening ? IconGlyphs.Power : IconGlyphs.Play;
            SuspendText = device.IsListening ? "연결 끊고 새 접속 막기" : "다시 받기";
        }
    }

    public enum WorkflowVisual
    {
        Idle,
        Running,
        Succeeded,
        Failed,
        Error,
        Warning,
    }

    public sealed class WorkflowRow : ObservableObject
    {
        private WorkflowVisual _visual;
        private readonly List<RunEvent> _running = new List<RunEvent>();
        private readonly HashSet<string> _queued = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string _last = string.Empty;
        private bool _paused;
        private readonly string _loadProblem = string.Empty;
        private IReadOnlyList<string>? _searchTexts;
        private readonly Dictionary<int, string> _nodeFailures = new Dictionary<int, string>();

        // 트리거 변수 값(RunEvent.Lane)마다 마지막 실행이 실패한 이유. 새 것이 뒤에 온다.
        private readonly List<(string Lane, string Text)> _failures = new List<(string Lane, string Text)>();

        public WorkflowRow(WorkflowEntry entry)
        {
            Entry = entry;
            _paused = entry.IsPaused;
            if (!entry.IsRunnable)
            {
                _visual = WorkflowVisual.Error;
                _loadProblem = "오류: " + string.Join(" / ", entry.Errors);
            }
            else if (entry.Warnings.Count > 0)
            {
                _visual = WorkflowVisual.Warning;
                _loadProblem = "경고: " + string.Join(" / ", entry.Warnings);
            }
        }

        public WorkflowEntry Entry { get; }

        public string Name => Entry.Name;

        public string Trigger => Entry.Trigger.Describe();

        public string Subtitle => Trigger + (_last.Length == 0 ? string.Empty : " · " + _last);

        /// <summary>카드에 보일 문제: 마지막 실행이 실패했으면 그 이유, 아니면 읽을 때 찾은 오류·경고.</summary>
        public string Problem => _failures.Count > 0 ? _failures[_failures.Count - 1].Text : _loadProblem;

        /// <summary>풍선 도움말: 실행 실패와 읽을 때 찾은 문제를 모두.</summary>
        public string ProblemDetail => string.Join("\n\n", _failures.Select(f => f.Text).Reverse().Concat(new[] { _loadProblem }).Where(t => t.Length > 0));

        public bool HasProblem => Problem.Length > 0;

        /// <summary>돌지 못하거나 실패했는지. 경고뿐이면 false(실행은 된다).</summary>
        public bool IsProblemError => _failures.Count > 0 || !Entry.IsRunnable;

        public WorkflowVisual Visual
        {
            get => _visual;
            private set => Set(ref _visual, value);
        }

        /// <summary>실행 중이면 실행 번호(여럿이면 수)와 예약, 아니면 정지했을 때 "정지됨".</summary>
        public string Badge => _running.Count + _queued.Count > 0
            ? string.Join(" · ", new[] { _running.Count == 0 ? string.Empty : _running.Count == 1 ? "실행 중 " + _running[0].RunLabel : "실행 중 " + _running.Count + "개", _queued.Count == 0 ? string.Empty : "예약 " + _queued.Count }.Where(t => t.Length > 0))
            : _paused ? "정지됨" : string.Empty;

        public bool HasBadge => Badge.Length > 0;

        /// <summary>자동 실행을 멈췄다(엔진의 <see cref="WorkflowEntry.IsPaused"/>).</summary>
        public bool IsPaused
        {
            get => _paused;
            set
            {
                if (!Set(ref _paused, value)) return;
                Raise(nameof(Badge));
                Raise(nameof(HasBadge));
                Raise(nameof(PauseMenuText));
                Raise(nameof(PauseGlyph));
            }
        }

        /// <summary>정지·재개 메뉴. 읽지 못한 워크플로우는 돌지 않으므로 끈다.</summary>
        public bool CanPause => Entry.IsRunnable;

        public string PauseMenuText => _paused ? "재개" : "정지";

        public string PauseGlyph => _paused ? IconGlyphs.Play : IconGlyphs.Stop;

        /// <summary>
        /// 목록에서 찾는 글에 맞는지. 띄어 쓴 낱말이 모두 이름, 파일 이름, 트리거, 노드가 쓰는 태그·항목·조건 가운데 어딘가에 있어야 한다(대소문자는 가리지 않는다).
        /// 빈 글에는 늘 맞는다.
        /// </summary>
        public bool Matches(string? text)
        {
            var words = (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return true;
            _searchTexts ??= SearchTexts().Where(t => t.Length > 0).ToList();
            return words.All(word => _searchTexts.Any(t => t.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0));
        }

        private IEnumerable<string> SearchTexts()
        {
            // 값과 기록 글은 태그를 넣은 것({태그.항목})만 본다. 값 "1" 같은 것까지 보면 찾는 뜻이 없다.
            static string OnlyWithTags(string? text) => text != null && text.IndexOf('{') >= 0 ? text : string.Empty;
            yield return Name;
            yield return System.IO.Path.GetFileNameWithoutExtension(Entry.FilePath);
            yield return Trigger;
            if (Entry.Trigger.Kind == TriggerKind.Write)
            {
                yield return Entry.Trigger.Item ?? string.Empty;
                yield return Entry.Trigger.Also ?? string.Empty;
                yield return OnlyWithTags(Entry.Trigger.Value);
            }

            foreach (var node in Entry.Model?.Nodes ?? Enumerable.Empty<NodeModel>())
                foreach (var property in node.Type?.Properties ?? Array.Empty<NodePropertyInfo>())
                    switch (property.Kind)
                    {
                        case NodePropertyKind.Tag:
                        case NodePropertyKind.Item:
                        case NodePropertyKind.Conditions:
                        case NodePropertyKind.Reads:
                        case NodePropertyKind.Writes:
                            yield return node.GetText(property.Name);
                            break;
                        case NodePropertyKind.Text:
                            yield return OnlyWithTags(node.GetText(property.Name));
                            break;
                    }
        }

        private void RaiseBadge()
        {
            Raise(nameof(Badge));
            Raise(nameof(HasBadge));
        }

        public void Started(RunEvent e)
        {
            if (e is null) throw new ArgumentNullException(nameof(e));
            _running.Add(e);
            _queued.Remove(e.Lane);
            RaiseBadge();
            Visual = WorkflowVisual.Running;
        }

        public void Queued(RunEvent e)
        {
            if (e is null) throw new ArgumentNullException(nameof(e));
            if (_queued.Add(e.Lane)) RaiseBadge();
        }

        /// <summary>노드가 실패했다. 그 실행이 실패로 끝나면 이 글을 이유로 보인다.</summary>
        public void NodeFailed(RunEvent e)
        {
            if (e is null) throw new ArgumentNullException(nameof(e));
            _nodeFailures[e.RunId] = e.NodeId + ": " + e.Message;
        }

        /// <summary>실행이 끝났다. 실패하면 이유를 카드에 남기고, 다음에 성공하면 지운다(트리거 변수 값마다 따로). 취소는 실패로 보이지 않는다.</summary>
        public void Finished(RunEvent e)
        {
            if (e is null) throw new ArgumentNullException(nameof(e));
            var succeeded = e.Status == "Succeeded";
            var canceled = e.Status == "Canceled";
            _running.RemoveAll(r => r.RunId == e.RunId);
            _queued.Remove(e.Lane); // 이어서 실행하면 바로 뒤에 시작 기록이 온다. 정지하면 기억한 것을 버린다.
            RaiseBadge();
            Visual = _running.Count > 0 ? WorkflowVisual.Running : succeeded ? WorkflowVisual.Succeeded : canceled ? WorkflowVisual.Idle : WorkflowVisual.Failed;
            _last = e.Timestamp.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + (succeeded ? string.Empty : canceled ? " 취소" : " 실패");
            _failures.RemoveAll(f => string.Equals(f.Lane, e.Lane, StringComparison.OrdinalIgnoreCase));
            _nodeFailures.TryGetValue(e.RunId, out var nodeFailure);
            _nodeFailures.Remove(e.RunId);
            if (!succeeded && !canceled)
                _failures.Add((e.Lane, "실패" + (e.Lane.Length == 0 ? string.Empty : "(" + e.Lane + ")") + ": " + (nodeFailure ?? (e.Message.Length > 0 ? e.Message : e.Status))));
            Raise(nameof(Subtitle));
            Raise(nameof(Problem));
            Raise(nameof(ProblemDetail));
            Raise(nameof(HasProblem));
            Raise(nameof(IsProblemError));
        }
    }

    public sealed class NodeTypeChoice
    {
        public NodeTypeChoice(NodeTypeInfo info)
        {
            Info = info;
        }

        public NodeTypeInfo Info { get; }

        public string Glyph => IconGlyphs.OfNodeType(Info.TypeId);

        public string DisplayName => Info.DisplayName;

        public string Description => Info.Description;
    }

    public sealed class PropertyRow : ObservableObject
    {
        private string _value;
        private string? _error;
        private IReadOnlyList<FieldWarning> _warnings = Array.Empty<FieldWarning>();
        private string _hint = string.Empty;
        private string _nodeTag = string.Empty;

        public PropertyRow(NodePropertyInfo info, string value)
        {
            Info = info;
            // 조건 묶기는 기본(all)을 빈 값으로 보인다(파일에 적지 않는 값).
            _value = info.Kind == NodePropertyKind.Match && value.Trim().Length > 0 && IsAll(value) ? string.Empty : value;
        }

        public static IReadOnlyList<Choice<string>> Operators { get; } =
            Condition.Operators.Select(o => new Choice<string>(o, Condition.Describe(o) + "  (" + o + ")")).ToList();

        public static IReadOnlyList<Choice<string>> Matches { get; } = new[]
        {
            new Choice<string>(string.Empty, "모두  (all, 그리고)"),
            new Choice<string>(ConditionList.Any, "하나라도  (any, 또는)"),
        };

        /// <summary>고르는 칸의 목록(비교 또는 조건 묶기).</summary>
        public IReadOnlyList<Choice<string>> Choices => Info.Kind == NodePropertyKind.Match ? Matches : Operators;

        public NodePropertyInfo Info { get; }

        public string DisplayName => Info.DisplayName + (Info.Required ? " *" : string.Empty) + Note;

        /// <summary>풍선 도움말 끝에 붙일 말(IOConfig를 쓰는 장치의 태그 칸: IOName도 된다).</summary>
        public string Note { get; set; } = string.Empty;

        /// <summary>두 칸 양식 왼쪽에 쓰는 짧은 이름. 띄어쓰기가 든 괄호 설명은 떼고(풍선 도움말에 남는다), "(ms)" 같은 단위는 둔다.</summary>
        public string Label
        {
            get
            {
                var name = Info.DisplayName;
                var open = name.IndexOf('(');
                if (open > 0 && name.IndexOf(' ', open) > 0) name = name.Substring(0, open).TrimEnd();
                return name + (Info.Required ? " *" : string.Empty);
            }
        }

        public bool IsChoice => Info.Kind == NodePropertyKind.Operator || Info.Kind == NodePropertyKind.Match;

        /// <summary>태그·항목을 고르는 칸(<see cref="Controls.TagPicker"/>).</summary>
        public bool IsTag => Info.Kind == NodePropertyKind.Tag || Info.Kind == NodePropertyKind.Item;

        /// <summary>한 줄에 하나씩 글로 적는 칸.</summary>
        public bool IsLines => Info.Kind == NodePropertyKind.Args;

        /// <summary>태그가 든 목록을 줄마다 칸으로 고치는 표(<see cref="Controls.TagListEditor"/>).</summary>
        public bool IsList => Info.Kind == NodePropertyKind.Conditions || Info.Kind == NodePropertyKind.Writes || Info.Kind == NodePropertyKind.Reads;

        /// <summary>이름을 칸 왼쪽에 보이는지. 표는 이름을 위에 보인다.</summary>
        public bool HasSideLabel => !IsList;

        public ListKind ListKind => Info.Kind == NodePropertyKind.Writes ? ListKind.Writes : Info.Kind == NodePropertyKind.Reads ? ListKind.Reads : ListKind.Conditions;

        public bool IsText => !IsChoice && !IsTag && !IsLines && !IsList;

        /// <summary>노드의 태그. 쓸 값 목록에서 항목만 적은 줄이 이 블록에 쓴다.</summary>
        public string NodeTag
        {
            get => _nodeTag;
            set => Set(ref _nodeTag, value ?? string.Empty);
        }

        /// <summary>고를 태그 목록을 주는 함수(화면이 넣는다).</summary>
        public Func<TagCatalog?>? CatalogSource { get; set; }

        /// <summary>항목 칸이면 그 블록 이름을 주는 함수. 태그 칸이면 null.</summary>
        public Func<string>? BlockSource { get; set; }

        public string Value
        {
            get => _value;
            set => Set(ref _value, value ?? string.Empty);
        }

        /// <summary>형식 오류(입력 칸 아래에 빨갛게 보인다). 없으면 null.</summary>
        public string? Error
        {
            get => _error;
            set
            {
                if (Set(ref _error, value)) Raise(nameof(HasError));
            }
        }

        public bool HasError => !string.IsNullOrEmpty(_error);

        /// <summary>없는 이름 같은 경고(칸 아래에 노랗게 보인다). 저장은 막지 않는다.</summary>
        public IReadOnlyList<FieldWarning> Warnings
        {
            get => _warnings;
            set => Set(ref _warnings, value);
        }

        /// <summary>칸 아래의 흐린 글(이름에 변수가 있으면 맞는 블록).</summary>
        public string Hint
        {
            get => _hint;
            set
            {
                if (Set(ref _hint, value)) Raise(nameof(HasHint));
            }
        }

        public bool HasHint => _hint.Length > 0;

        private static bool IsAll(string value)
        {
            try
            {
                return ConditionList.NormalizeMatch(value) == ConditionList.All;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        /// <summary>화면만 바꾼다(모델에 다시 쓰지 않는다).</summary>
        public void Reset(string value)
        {
            _value = value;
            Raise(nameof(Value));
        }
    }

    /// <summary>알림 목록 한 줄.</summary>
    public sealed class NoticeRow
    {
        public NoticeRow(Notice notice)
        {
            Notice = notice;
            Tone = DesignTheme.ToneOf(notice.Level);
            Time = notice.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        }

        public Notice Notice { get; }

        public VisualTone Tone { get; }

        public string Time { get; }

        public string Title => Notice.Title;

        public string? Detail => Notice.Detail;

        public bool HasDetail => Notice.Detail != null;

        /// <summary>화면 읽기 프로그램이 읽는 글.</summary>
        public string SpokenText =>
            (Notice.Level == NoticeLevel.Error ? "오류, " : Notice.Level == NoticeLevel.Warning ? "경고, " : string.Empty) + Time + ", " + Title +
            (Detail is null ? string.Empty : ". " + Detail);
    }

    /// <summary>고른 노드의 출력 포트와 그 포트에서 이어지는 노드.</summary>
    public sealed class PortRow
    {
        public PortRow(string port, IEnumerable<string> targets)
        {
            Port = port;
            Targets = string.Join(", ", targets);
        }

        public string Port { get; }

        public string Text => Describe(Port);

        public string Targets { get; }

        public bool HasTargets => Targets.Length > 0;

        public string TargetText => HasTargets ? "→ " + Targets : "연결 없음(여기서 끝)";

        public static string Describe(string port) => port switch
        {
            "out" => "다음",
            "true" => "참 (true)",
            "false" => "거짓 (false)",
            "matched" => "조건 맞음 (matched)",
            "timeout" => "시간 초과 (timeout)",
            "yes" => "예 (yes)",
            "no" => "아니오 (no)",
            "done" => "다 돌았음 (done)",
            "failed" => "실패 (failed)",
            _ => port,
        };
    }

    public sealed class TagRow : ObservableObject
    {
        private string _value = string.Empty;
        private bool _pinned;

        public TagRow(PlcBlock block, PlcItem item, IEnumerable<IoTag> ioTags)
        {
            Block = block;
            Item = item;
            IoNames = string.Join(", ", ioTags.Select(t => t.IoName));
            Address = block.ItemAddress(item);
        }

        public PlcBlock Block { get; }

        public PlcItem Item { get; }

        public string IoNames { get; }

        public string BlockName => Block.Name;

        public string ItemName => Item.Name;

        public string Address { get; }

        public string Representation => Item.RepresentationText;

        public string Value
        {
            get => _value;
            set => Set(ref _value, value);
        }

        /// <summary>값 기록에 남기려고 고정했는지.</summary>
        public bool Pinned
        {
            get => _pinned;
            set => Set(ref _pinned, value);
        }

        public string PinName => BlockName + "." + ItemName + " 고정";
    }

    internal static class RowText
    {
        /// <summary>칸을 탭으로 잇는다. 칸 안의 탭과 줄바꿈은 빈칸으로 바꿔 한 줄로 둔다.</summary>
        public static string Join(params string[] cells) =>
            string.Join("\t", cells.Select(c => c.Replace("\r\n", " ").Replace('\n', ' ').Replace('\t', ' ')));
    }

    /// <summary>값 기록 한 줄: 고정한 항목의 값이 바뀐 한 번.</summary>
    public sealed class WatchRow
    {
        public WatchRow(TagChange change, string ioNames)
        {
            Timestamp = change.Timestamp;
            Time = change.Timestamp.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
            Device = change.Device;
            Tag = TagWatch.Key(change.Block, change.Item);
            IoNames = ioNames;
            OldValue = change.OldValue;
            NewValue = change.NewValue;
            Source = change.ByClient ? "클라이언트" : "에뮬레이터";
        }

        public DateTimeOffset Timestamp { get; }

        public string Time { get; }

        public string Device { get; }

        public string Tag { get; }

        public string IoNames { get; }

        public string OldValue { get; }

        public string NewValue { get; }

        public string Source { get; }

        public string ToCsv() =>
            string.Join(",", new[] { Timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture), Device, Tag, IoNames, OldValue, NewValue, Source }
                .Select(v => "\"" + v.Replace("\"", "\"\"") + "\""));

        /// <summary>복사할 글. 칸을 탭으로 나눠 엑셀에 바로 붙는다.</summary>
        public string ToText() => RowText.Join(Timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture), Device, Tag, IoNames, OldValue, NewValue, Source);
    }

    /// <summary>진행 기록 한 줄. Tone은 화면 색(accent, muted, success, danger, warning).</summary>
    public sealed class RunRow
    {
        public RunRow(RunEvent e)
        {
            Time = e.Timestamp.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
            Device = e.DeviceName;
            Workflow = e.WorkflowName;
            RunId = e.RunLabel;
            Node = e.NodeId ?? string.Empty;
            Status = e.Status ?? string.Empty;
            // 노드 시작은 노드 종류의 id(plc.write)만 온다. 노드 추가 목록에서 보는 이름으로 바꾼다.
            Message = e.Kind == RunEventKind.NodeStarted ? EmulatorNodeTypes.Find(e.Message)?.DisplayName ?? e.Message : e.Message;
            Names = e.Names;
            var failed = Status == "실패" || Status == "취소" || Status == "Faulted" || Status == "Canceled";
            switch (e.Kind)
            {
                case RunEventKind.RunStarted:
                    Kind = "실행 시작";
                    Tone = "accent";
                    break;
                case RunEventKind.NodeStarted:
                    Kind = "노드 시작";
                    Tone = "muted";
                    break;
                case RunEventKind.NodeFinished:
                    Kind = "노드 끝";
                    Tone = failed ? "danger" : "success";
                    break;
                case RunEventKind.RunFinished:
                    Kind = "실행 끝";
                    Tone = Status == "Succeeded" ? "success" : "danger";
                    break;
                default:
                    Kind = Status.Length > 0 ? Status : "알림";
                    Tone = Status == "예약" ? "accent" : "warning";
                    break;
            }
        }

        public string Time { get; }

        public string Device { get; }

        public string Workflow { get; }

        public string RunId { get; }

        public string Kind { get; }

        public string Tone { get; }

        public VisualTone BadgeTone => Tone switch
        {
            "accent" => VisualTone.Info,
            "success" => VisualTone.Success,
            "danger" => VisualTone.Danger,
            "warning" => VisualTone.Warning,
            _ => VisualTone.Neutral,
        };

        public string Node { get; }

        public string Status { get; }

        /// <summary>표에 보이는 결과.</summary>
        public string StatusText => DescribeStatus(Status);

        /// <summary>실행 상태와 노드가 나간 포트의 이름을 우리말로 바꾼다. 모르는 것은 그대로 둔다.</summary>
        public static string DescribeStatus(string status) => status switch
        {
            "Succeeded" => "성공",
            "Faulted" => "실패",
            "Canceled" => "취소",
            "out" => "완료",
            "done" => "완료",
            "failed" => "실패",
            "true" => "참",
            "false" => "거짓",
            "yes" => "예",
            "no" => "아니오",
            "matched" => "조건 맞음",
            "timeout" => "시간 초과",
            _ => status,
        };

        public string Message { get; }

        /// <summary>복사할 글. 칸을 탭으로 나눠 엑셀에 바로 붙는다.</summary>
        public string ToText() => RowText.Join(Time, Device, Workflow, RunId, Kind, Node, StatusText, Message);

        /// <summary>이 줄의 노드가 이름 안의 변수를 푼 것.</summary>
        public IReadOnlyList<ResolvedName> Names { get; }

        /// <summary>고른 줄의 실행에서 풀린 이름과 주소를 한 줄에 하나씩. 없으면 빈 글.</summary>
        public static string DescribeNames(IEnumerable<RunRow> rows, RunRow? selected) =>
            selected is null ? string.Empty
                : string.Join("\n", rows.Where(r => r.RunId == selected.RunId).Reverse().SelectMany(r => r.Names).Select(n => n.ToString()).Distinct());
    }

    public enum CommKind
    {
        Write,
        HostWrite,
        Read,
        Connect,
        Disconnect,
        Notice,
    }

    /// <summary>통신 기록 한 줄.</summary>
    public sealed class CommRow
    {
        /// <summary>기록이 아직 없을 때 보이는 글: 클라이언트를 붙일 주소, 이미 붙어 있으면 무엇이 남는지.</summary>
        public static string DescribeEmpty(IEnumerable<PlcDevice> devices)
        {
            if (devices is null) throw new ArgumentNullException(nameof(devices));
            var listening = devices.Where(d => d.IsListening && d.LocalEndPoint != null).ToList();
            if (listening.Count == 0) return "접속을 받는 장치 없음. 장치 카드의 단추로 다시 받거나 설정 열기로 장치 시작.";
            if (listening.Any(d => d.ConnectedClientCount > 0))
                return "아직 기록 없음. 클라이언트가 값을 쓰면 여기에 표시. 읽은 것은 \"읽기\"를 켜면 표시.";
            var lines = listening.Take(MaxEmptyLines).Select(d =>
                d.Name + "  " + (d.LocalEndPoint!.Address.Equals(IPAddress.Any) ? "이 PC의 IP" : d.LocalEndPoint.Address.ToString()) + ":" + d.LocalEndPoint.Port).ToList();
            if (listening.Count > MaxEmptyLines) lines.Add("그 밖에 " + (listening.Count - MaxEmptyLines) + "대");
            if (listening.Any(d => IPAddress.IsLoopback(d.LocalEndPoint!.Address)))
                lines.Add("127.0.0.1은 이 PC의 클라이언트만 접속 가능. 다른 PC에서 접속하려면 설정 편집에서 받을 주소를 0.0.0.0으로 변경.");
            return "아직 통신 기록 없음. 클라이언트 PLC 드라이버의 주소와 포트를 아래에 맞추기.\n" + string.Join("\n", lines);
        }

        private const int MaxEmptyLines = 5;

        private CommRow(string deviceName, CommKind kind, DateTimeOffset timestamp)
        {
            DeviceName = deviceName;
            Kind = kind;
            Timestamp = timestamp;
        }

        public string DeviceName { get; }

        public VisualTone BadgeTone => Kind switch
        {
            CommKind.Write => VisualTone.Info,
            CommKind.Connect => VisualTone.Success,
            CommKind.Disconnect => VisualTone.Danger,
            CommKind.Notice => VisualTone.Warning,
            _ => VisualTone.Neutral,
        };

        public CommKind Kind { get; }

        public DateTimeOffset Timestamp { get; }

        public string Time => Timestamp.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);

        public string KindText => Kind switch
        {
            CommKind.Write => "쓰기",
            CommKind.HostWrite => "내부 쓰기",
            CommKind.Read => "읽기",
            CommKind.Connect => "연결",
            CommKind.Disconnect => "끊김",
            _ => "알림",
        };

        public string Address { get; private set; } = "-";

        public string Tags { get; private set; } = "-";

        public string Size { get; private set; } = "-";

        public string Preview { get; private set; } = "-";

        /// <summary>쓰기·읽기 기록이면 그 값의 첫 장치. <see cref="HasData"/>가 거짓이면 뜻이 없다.</summary>
        public McDevice DataDevice { get; private set; }

        /// <summary>쓰기·읽기 기록이면 그 값의 첫 장치 번호.</summary>
        public int DataStart { get; private set; }

        /// <summary>워드 단위로 쓰거나 읽은 값. 비트 단위면 null.</summary>
        public IReadOnlyList<ushort>? Words { get; private set; }

        /// <summary>비트 단위로 쓰거나 읽은 값. 워드 단위면 null.</summary>
        public IReadOnlyList<bool>? Bits { get; private set; }

        /// <summary>쓰거나 읽은 값이 있는 줄(쓰기, 내부 쓰기, 읽기).</summary>
        public bool HasData => Words != null || Bits != null;

        public string SearchText { get; private set; } = string.Empty;

        public static CommRow ForWrite(string deviceName, McDeviceWrittenEventArgs e, IEnumerable<string> blocks)
        {
            var row = new CommRow(deviceName, e.Source == McWriteSource.Client ? CommKind.Write : CommKind.HostWrite, e.Timestamp);
            row.SetData(e.Device, e.StartNumber, e.Unit, e.Words, e.Bits, blocks);
            return row;
        }

        /// <summary>클라이언트 읽기 요청의 블록 하나와 돌려준 값.</summary>
        public static CommRow ForRead(string deviceName, McDeviceReadEventArgs e, McReadBlock block, IEnumerable<string> blocks)
        {
            var row = new CommRow(deviceName, CommKind.Read, e.Timestamp);
            row.SetData(block.Device, block.StartNumber, block.Unit, block.Words, block.Bits, blocks);
            return row;
        }

        private void SetData(McDevice device, int start, McAccessUnit unit, IReadOnlyList<ushort> words, IReadOnlyList<bool> bits, IEnumerable<string> blocks)
        {
            DataDevice = device;
            DataStart = start;
            Words = unit == McAccessUnit.Word ? words : null;
            Bits = unit == McAccessUnit.Bit ? bits : null;
            Address = DeviceAddress.Format(device, start);
            Size = "×" + (unit == McAccessUnit.Word ? words.Count : bits.Count).ToString(CultureInfo.InvariantCulture) + (unit == McAccessUnit.Bit ? "점" : string.Empty);
            var names = blocks.ToList();
            Tags = names.Count == 0 ? "-" : string.Join(", ", names);
            Preview = unit == McAccessUnit.Word
                ? string.Join(" ", words.Take(16).Select(w => w.ToString("X4", CultureInfo.InvariantCulture))) + (words.Count > 16 ? " …" : string.Empty)
                : string.Concat(bits.Take(64).Select(b => b ? '1' : '0')) + (bits.Count > 64 ? " …" : string.Empty);
            Index();
        }

        public static CommRow ForConnection(string deviceName, bool connected, ClientConnectionEventArgs e)
        {
            var row = new CommRow(deviceName, connected ? CommKind.Connect : CommKind.Disconnect, e.Timestamp)
            {
                Address = e.RemoteEndPoint?.ToString() ?? "-",
                Tags = "#" + e.ConnectionId.ToString(CultureInfo.InvariantCulture),
            };
            row.Index();
            return row;
        }

        /// <summary>중계가 넣은 통신 이상(오류 응답, 응답 안 함, 끊기).</summary>
        public static CommRow ForFault(string deviceName, FaultInjectedEventArgs e)
        {
            var row = new CommRow(deviceName, CommKind.Notice, e.Timestamp)
            {
                Address = e.RemoteEndPoint?.ToString() ?? "-",
                Tags = "#" + e.ConnectionId.ToString(CultureInfo.InvariantCulture),
                Preview = "통신 이상 — " + e.Message,
            };
            row.Index();
            return row;
        }

        public static CommRow ForNotice(string deviceName, string message)
        {
            var row = new CommRow(deviceName, CommKind.Notice, DateTimeOffset.Now) { Preview = message };
            row.Index();
            return row;
        }

        public string ToCsv() =>
            string.Join(",", new[] { Timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture), DeviceName, KindText, Address, Tags, Size, Preview }
                .Select(v => "\"" + v.Replace("\"", "\"\"") + "\""));

        /// <summary>복사할 글. 칸을 탭으로 나눠 엑셀에 바로 붙는다.</summary>
        public string ToText() => RowText.Join(Timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture), DeviceName, KindText, Address, Tags, Size, Preview);

        /// <summary>쓰거나 읽은 값 전부. 워드는 네 자리 HEX, 비트는 0과 1.</summary>
        public string DataText() =>
            Words != null ? string.Join(" ", Words.Select(w => w.ToString("X4", CultureInfo.InvariantCulture)))
            : Bits != null ? string.Join(" ", Bits.Select(b => b ? "1" : "0")) : string.Empty;

        private void Index() => SearchText = string.Join(" ", DeviceName, KindText, Address, Tags, Preview).ToUpperInvariant();
    }

    /// <summary>패킷 상세의 항목 한 줄. Tone은 원본 HEX에 칠한 색 번호(0~3)다.</summary>
    public sealed class ParseRow
    {
        public ParseRow(DecodedItem item, int tone)
        {
            Item = item.Item.Name;
            Block = item.Block.Name;
            Address = item.Address;
            Type = item.Type;
            Value = item.DisplayText;
            Tone = tone;
        }

        public string Item { get; }

        public string Block { get; }

        public string ItemToolTip => Block + "." + Item;

        public string Address { get; }

        public string Type { get; }

        public string Value { get; }

        public int Tone { get; }
    }

    /// <summary>Segoe MDL2 Assets 아이콘 글자.</summary>
    public static class IconGlyphs
    {
        public const string Power = "";
        public const string Play = "";
        public const string Pause = "";
        public const string Stop = "";
        public const string Clock = "";
        public const string Success = "";
        public const string Error = "";
        public const string Cancel = "";
        public const string Edit = "";
        public const string Branch = "";
        public const string Stopwatch = "";
        public const string Message = "";
        public const string Node = "";
        public const string Chip = "";
        public const string Warning = "\uE7BA";
        public const string Copy = "\uE8C8";
        public const string Variable = "\uE943";
        public const string Shuffle = "\uE8B1";
        public const string Repeat = "\uE8EE";
        public const string Call = "\uE8A7";

        public static string OfNodeType(string? typeId) => typeId switch
        {
            "plc.write" => Edit,
            "plc.check" => Branch,
            "plc.wait" => Clock,
            "plc.copy" => Copy,
            "plc.read" => Variable,
            "delay" => Stopwatch,
            "log" => Message,
            "var.set" => Variable,
            "var.random" => Shuffle,
            "var.check" => Branch,
            "flow.chance" => Shuffle,
            "flow.call" => Call,
            "flow.repeat" => Repeat,
            _ => Node,
        };
    }
}
