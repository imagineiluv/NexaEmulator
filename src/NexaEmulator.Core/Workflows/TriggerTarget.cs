using System;
using System.Collections.Generic;
using System.Linq;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;

namespace NexaEmulator.Workflows
{
    /// <summary>
    /// 쓰기 트리거가 지켜보는 대상 하나. 트리거 태그에 변수가 없으면 대상도 하나고, <c>PORT_MOVE_REQUEST_{$port}_BLOCK</c>처럼
    /// 변수가 있으면 맞는 블록마다 하나씩이다. 조건이 거짓이었는지 참이었는지를 대상마다 따로 기억한다.
    /// </summary>
    internal sealed class TriggerTarget
    {
        /// <summary>트리거가 걸린 블록 이름을 넣어 두는 실행 변수.</summary>
        public const string BlockVariable = "triggerBlock";

        private readonly object _gate = new object();
        private readonly TriggerSpec _trigger;
        private readonly HashSet<PlcBlock> _blocks = new HashSet<PlcBlock>();
        private bool _last;

        private TriggerTarget(TriggerSpec trigger, string tag, PlcBlock? block, IReadOnlyDictionary<string, string> values, TagCatalog catalog)
        {
            Lane = string.Join(", ", values.Select(v => v.Key + "=" + v.Value));
            var variables = RunVariables.Create();
            foreach (var value in values) variables[value.Key] = value.Value;
            variables[BlockVariable] = block?.Name ?? tag;
            Variables = variables;

            _trigger = trigger.Clone();
            _trigger.Tag = tag;
            if (string.IsNullOrWhiteSpace(_trigger.Item)) _trigger.Item = null;
            if (block != null) _blocks.Add(block);
            try
            {
                if (_trigger.Item != null) _trigger.Item = NameTemplate.Expand(_trigger.Item, variables);
                foreach (var condition in trigger.AlsoConditions)
                {
                    if (ValueTemplate.IsVariable(condition.Tag)) continue;
                    var also = catalog.FindBlock(NameTemplate.Expand(condition.Tag, variables));
                    if (also != null) _blocks.Add(also);
                }
            }
            catch (FormatException)
            {
                // 이름을 풀 수 없다(태그에 없는 변수 등). 조건도 풀리지 않아 늘 거짓이다. 편집기 경고가 까닭을 말한다.
            }
        }

        /// <summary>태그의 변수에 들어간 값(<c>port=02</c>). 같은 워크플로우라도 이 값이 다르면 동시에 돈다. 변수가 없으면 빈 글.</summary>
        public string Lane { get; }

        /// <summary>실행을 시작할 때 넣을 변수: 태그의 변수와 <see cref="BlockVariable"/>.</summary>
        public IReadOnlyDictionary<string, string> Variables { get; }

        public string Describe() => _trigger.Describe();

        /// <summary>쓰기 트리거의 대상들(MAP 순서). 쓰기 트리거가 아니거나 태그가 비었으면 빈 목록.</summary>
        public static IReadOnlyList<TriggerTarget> Of(TriggerSpec trigger, TagCatalog catalog)
        {
            if (trigger is null) throw new ArgumentNullException(nameof(trigger));
            if (catalog is null) throw new ArgumentNullException(nameof(catalog));
            if (trigger.Kind != TriggerKind.Write || string.IsNullOrWhiteSpace(trigger.Tag)) return Array.Empty<TriggerTarget>();
            var tag = trigger.Tag!.Trim();
            if (!NameTemplate.HasVariables(tag))
                return new[] { new TriggerTarget(trigger, tag, catalog.FindBlock(tag), new Dictionary<string, string>(), catalog) };
            return NameTemplate.FindMatches(tag, catalog).Select(m => new TriggerTarget(trigger, m.Name, m.Block, m.Values, catalog)).ToList();
        }

        /// <summary>이 블록이 쓰이면 조건을 다시 볼지: 트리거의 블록이나 함께 볼 조건의 블록.</summary>
        public bool Watches(PlcBlock block) => _blocks.Contains(block);

        /// <summary>
        /// 조건을 다시 보고, 거짓→참으로 바뀌었는지 돌려준다(그때만 실행한다).
        /// 평가와 상태 바꾸기를 한 잠금 안에서 해서, 쓰기 둘이 겹쳐도 한 번 오른 것을 두 번 세거나 놓치지 않는다.
        /// </summary>
        public bool Observe(PlcDevice device)
        {
            lock (_gate)
            {
                var now = Evaluate(device);
                var rose = now && !_last;
                _last = now;
                return rose;
            }
        }

        /// <summary>지금 조건 값을 기준으로 잡는다(시작·재개·다시 읽기 때). 이미 참이면 다음에 거짓→참이 될 때까지 실행하지 않는다.</summary>
        public void Reset(PlcDevice device)
        {
            lock (_gate) _last = Evaluate(device);
        }

        private bool Evaluate(PlcDevice device)
        {
            try
            {
                var conditions = new List<TagCondition> { new TagCondition(_trigger.Tag ?? string.Empty, _trigger.Item, _trigger.Op, _trigger.Value ?? string.Empty) };
                conditions.AddRange(_trigger.AlsoConditions);
                return ConditionList.Evaluate(ConditionList.Expand(conditions, device, Variables), _trigger.Match, device, Variables).Result;
            }
            catch (Exception ex) when (ex is KeyNotFoundException || ex is FormatException || ex is ArgumentException)
            {
                return false;
            }
        }
    }
}
