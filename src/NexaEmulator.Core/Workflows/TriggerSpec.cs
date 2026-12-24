using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NexaEmulator.Workflows
{
    public enum TriggerKind
    {
        /// <summary>화면에서 실행할 때만.</summary>
        Manual,
        /// <summary>장치가 시작할 때 한 번(초기값 쓰기 등).</summary>
        Startup,
        /// <summary>블록에 값이 쓰여 조건이 거짓에서 참으로 바뀔 때(클라이언트 요청 처리).</summary>
        Write,
        /// <summary>정해진 간격마다(살아 있음 비트 토글 등). 앞 실행이 끝나지 않았으면 건너뛴다.</summary>
        Interval,
    }

    /// <summary>
    /// 워크플로우를 언제 실행할지. 워크플로우 파일의 metadata.extensions["nexa.plcemu"].trigger에 둔다.
    /// 예: { "on": "write", "tag": "LOT_START_REQ", "item": "REQ", "op": "eq", "value": "1", "whileRunning": "queue" }
    /// 여러 태그를 묶으려면 "also": "EQ_STATUS.MODE = 1; EQ_SIGNAL.READY = 1", "match": "all"(또는 "any")을 더한다(<see cref="ConditionList"/>).
    /// </summary>
    public sealed class TriggerSpec
    {
        public const string ExtensionKey = "nexa.plcemu";

        public TriggerKind Kind { get; set; } = TriggerKind.Manual;

        /// <summary>
        /// 파일에 trigger가 적혀 있었는지. 없으면 손으로 돌릴 때만 돈다: 검사(<see cref="WorkflowChecker"/>)가 경고한다(작은 모델이 트리거를 빠뜨린다).
        /// 화면이 저장한 파일에는 늘 적힌다.
        /// </summary>
        public bool Written { get; set; }

        /// <summary>
        /// Write: 지켜볼 IOName 또는 블록 이름. <c>PORT_MOVE_REQUEST_{$port}_BLOCK</c>처럼 변수를 넣으면 맞는 블록을 모두 지켜보고,
        /// 쓰인 블록의 그 자리 글을 변수에 넣어 실행한다. 항목·값·함께 볼 조건에서도 그 변수를 쓴다.
        /// </summary>
        public string? Tag { get; set; }

        /// <summary>Write: 지켜볼 항목. 블록에 항목이 하나뿐이면 비워도 된다.</summary>
        public string? Item { get; set; }

        public string Op { get; set; } = "eq";

        public string? Value { get; set; }

        /// <summary>Write: 함께 볼 조건(;로 나눈 "태그.항목 비교 값"). 비우면 첫 조건만 본다.</summary>
        public string? Also { get; set; }

        /// <summary>Write: 첫 조건과 함께 볼 조건을 묶는 방법. all(모두, 기본) 또는 any(하나라도).</summary>
        public string Match { get; set; } = ConditionList.All;

        /// <summary>읽은 함께 볼 조건(글이 같으면 다시 읽지 않는다). 글이 틀리면 <see cref="FormatException"/>.</summary>
        internal IReadOnlyList<TagCondition> AlsoConditions
        {
            get
            {
                var cached = _also;
                if (cached != null && string.Equals(cached.Value.Text, Also, StringComparison.Ordinal)) return cached.Value.Conditions;
                var conditions = ConditionList.Parse(Also);
                _also = (Also, conditions);
                return conditions;
            }
        }

        private (string? Text, IReadOnlyList<TagCondition> Conditions)? _also;

        /// <summary>Write: true면 에뮬레이터 자신의 쓰기(화면에서 바꾼 값 포함)에도 반응한다. 기본은 클라이언트 쓰기만.</summary>
        public bool AnySource { get; set; }

        /// <summary>Interval: 간격(밀리초).</summary>
        public int IntervalMs { get; set; } = 1000;

        /// <summary>
        /// Write·Manual: 실행 중에 트리거가 오면 기억했다가 앞 실행이 끝난 뒤 한 번 더 실행한다(여러 번 와도 한 번).
        /// false(기본)면 건너뛴다. 파일에는 "whileRunning": "queue"로 적는다.
        /// </summary>
        public bool QueueWhileRunning { get; set; }

        /// <summary>엔진이 실제로 기억해 두는지. 간격·시작 트리거는 늘 건너뛴다.</summary>
        public bool QueuesWhileRunning => QueueWhileRunning && (Kind == TriggerKind.Write || Kind == TriggerKind.Manual);

        public string Describe()
        {
            var queue = QueuesWhileRunning ? ", 실행 중이면 이어서" : string.Empty;
            switch (Kind)
            {
                case TriggerKind.Startup: return "시작할 때";
                case TriggerKind.Interval: return IntervalMs.ToString(CultureInfo.InvariantCulture) + "ms마다";
                case TriggerKind.Write:
                    return (Tag ?? "?") + (string.IsNullOrWhiteSpace(Item) ? string.Empty : "." + Item) + " " + Condition.Describe(Op) + " " + (Value ?? "?") + DescribeAlso() +
                           (AnySource ? " (모든 쓰기" : " (클라이언트 쓰기") + queue + ")";
                default: return QueuesWhileRunning ? "수동(실행 중이면 이어서)" : "수동";
            }
        }

        private string DescribeAlso()
        {
            if (string.IsNullOrWhiteSpace(Also)) return string.Empty;
            try
            {
                var joiner = ConditionList.Joiner(Match);
                return joiner + string.Join(joiner, AlsoConditions.Select(c => c.ToString()));
            }
            catch (FormatException)
            {
                return " + " + Also!.Trim();
            }
        }

        private static readonly Regex UsedVariable = new Regex(@"\{\s*\$(?<name>[\p{L}_][\p{L}\p{N}_]*)", RegexOptions.CultureInvariant);

        /// <summary>항목·값·함께 볼 조건이 쓰는 변수 가운데 트리거를 볼 때 값이 없는 것. 그런 조건은 늘 거짓이라 트리거가 걸리지 않는다.</summary>
        internal IEnumerable<TagProblem> FindUnknownVariables()
        {
            var known = new HashSet<string>(NameTemplate.VariablesOf(Tag), StringComparer.OrdinalIgnoreCase) { TriggerTarget.BlockVariable };
            IEnumerable<string> Used(string? text) => UsedVariable.Matches(text ?? string.Empty).Cast<Match>().Select(m => m.Groups["name"].Value);
            var also = Used(Also);
            try
            {
                also = also.Concat(AlsoConditions.Where(c => ValueTemplate.IsVariable(c.Tag)).Select(c => c.Tag.Substring(1)));
            }
            catch (FormatException)
            {
                // 읽지 못하는 조건은 따로 알린다.
            }

            foreach (var (where, property, names) in new[] { ("트리거 항목", "item", Used(Item)), ("트리거 값", "value", Used(Value)), ("트리거 함께 볼 조건", "also", also) })
                foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase).Where(n => !known.Contains(n)))
                    yield return new TagProblem(where, "변수 $" + name + "의 값을 알 수 없어 트리거가 걸리지 않는다. 트리거에는 태그에 넣은 변수와 $" + TriggerTarget.BlockVariable + "만 쓴다.", null, null, property);
        }

        /// <summary>실행할 수 없는 설정이면 그 이유. 괜찮으면 null.</summary>
        public string? Problem()
        {
            switch (Kind)
            {
                case TriggerKind.Write:
                    if (string.IsNullOrWhiteSpace(Tag)) return "트리거에 tag가 필요하다(item은 블록에 항목이 하나뿐이면 비워도 된다).";
                    if (Value is null) return "트리거에 value가 필요하다.";
                    try
                    {
                        Condition.Normalize(Op);
                        ConditionList.NormalizeMatch(Match);
                        _ = AlsoConditions;
                    }
                    catch (FormatException ex)
                    {
                        return ex.Message;
                    }

                    return null;
                case TriggerKind.Interval:
                    return IntervalMs < 50 ? "트리거 간격(intervalMs)은 50 이상이어야 한다." : null;
                default:
                    return null;
            }
        }

        public static TriggerSpec FromExtensions(IReadOnlyDictionary<string, JsonElement>? extensions)
        {
            var spec = new TriggerSpec();
            if (extensions is null || !extensions.TryGetValue(ExtensionKey, out var root) || root.ValueKind != JsonValueKind.Object) return spec;
            if (!root.TryGetProperty("trigger", out var trigger) || trigger.ValueKind != JsonValueKind.Object) return spec;
            spec.Written = true;

            var on = Text(trigger, "on");
            // 앞선 형식 { tag, item, equals }도 받는다.
            if (on is null && Text(trigger, "tag") != null) on = "write";
            spec.Kind = (on ?? "manual").Trim().ToLowerInvariant() switch
            {
                "startup" => TriggerKind.Startup,
                "write" => TriggerKind.Write,
                "interval" => TriggerKind.Interval,
                _ => TriggerKind.Manual,
            };
            spec.Tag = Text(trigger, "tag");
            spec.Item = Text(trigger, "item");
            spec.Op = Text(trigger, "op") ?? "eq";
            spec.Value = Text(trigger, "value") ?? Text(trigger, "equals");
            spec.AnySource = string.Equals(Text(trigger, "source"), "any", StringComparison.OrdinalIgnoreCase);
            spec.Also = Text(trigger, "also");
            spec.Match = Text(trigger, "match") ?? ConditionList.All;
            if (int.TryParse(Text(trigger, "intervalMs"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var interval))
                spec.IntervalMs = interval;
            spec.QueueWhileRunning = string.Equals(Text(trigger, "whileRunning")?.Trim(), "queue", StringComparison.OrdinalIgnoreCase);
            return spec;
        }

        /// <summary><paramref name="existing"/>의 다른 확장은 두고 nexa.plcemu.trigger만 이 값으로 바꾼다.</summary>
        public IReadOnlyDictionary<string, JsonElement> ToExtensions(IReadOnlyDictionary<string, JsonElement>? existing)
        {
            var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            if (existing != null)
                foreach (var pair in existing) result[pair.Key] = pair.Value;

            result[ExtensionKey] = JsonValues.Build(writer =>
            {
                writer.WriteStartObject();
                if (existing != null && existing.TryGetValue(ExtensionKey, out var old) && old.ValueKind == JsonValueKind.Object)
                {
                    foreach (var property in old.EnumerateObject())
                        if (property.Name != "trigger") property.WriteTo(writer);
                }

                writer.WritePropertyName("trigger");
                writer.WriteStartObject();
                writer.WriteString("on", Kind.ToString().ToLowerInvariant());
                switch (Kind)
                {
                    case TriggerKind.Write:
                        writer.WriteString("tag", Tag ?? string.Empty);
                        writer.WriteString("item", Item ?? string.Empty);
                        writer.WriteString("op", Op);
                        writer.WriteString("value", Value ?? string.Empty);
                        writer.WriteString("source", AnySource ? "any" : "client");
                        // 함께 볼 조건이 없으면 적지 않는다(전에 만든 파일이 그대로 남게).
                        if (!string.IsNullOrWhiteSpace(Also))
                        {
                            writer.WriteString("also", Also!.Trim());
                            writer.WriteString("match", Matches(Match));
                        }

                        break;
                    case TriggerKind.Interval:
                        writer.WriteNumber("intervalMs", IntervalMs);
                        break;
                }

                // 기본(skip)은 적지 않는다.
                if (QueuesWhileRunning) writer.WriteString("whileRunning", "queue");

                writer.WriteEndObject();
                writer.WriteEndObject();
            });
            return result;
        }

        public TriggerSpec Clone() => (TriggerSpec)MemberwiseClone();

        private static string Matches(string match)
        {
            try
            {
                return ConditionList.NormalizeMatch(match);
            }
            catch (FormatException)
            {
                return match;
            }
        }

        private static string? Text(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) ? Condition.ToText(value) : null;
    }

    /// <summary>JsonElement를 만든다.</summary>
    public static class JsonValues
    {
        public static JsonElement Build(Action<Utf8JsonWriter> write)
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                write(writer);
            }

            using var document = JsonDocument.Parse(stream.ToArray());
            return document.RootElement.Clone();
        }

        public static JsonElement String(string value) => Build(w => w.WriteStringValue(value));

        public static JsonElement Number(long value) => Build(w => w.WriteNumberValue(value));

        public static JsonElement Parse(string json)
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }

        public static IReadOnlyDictionary<string, JsonElement> Empty { get; } = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
    }
}
