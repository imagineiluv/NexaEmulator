using System;
using System.Collections.Generic;
using NexaEmulator.Tags;

namespace NexaEmulator.Workflows
{
    /// <summary>워크플로우의 태그·값 문제 하나(편집기 경고). <see cref="ToString"/>은 "어디: 무엇"이다.</summary>
    public sealed class TagProblem
    {
        public TagProblem(string where, string message, MissingName? missing = null, string? nodeId = null, string? property = null, TagFix? fix = null)
        {
            Fix = fix;
            Where = where ?? throw new ArgumentNullException(nameof(where));
            Message = message ?? throw new ArgumentNullException(nameof(message));
            Missing = missing;
            NodeId = nodeId;
            Property = property;
        }

        public string Where { get; }

        /// <summary>무엇이 문제인지(비슷한 이름이 있으면 그것까지).</summary>
        public string Message { get; }

        /// <summary>없는 이름이 문제면 그 이름과 비슷한 이름.</summary>
        public MissingName? Missing { get; }

        /// <summary>문제가 있는 노드. 트리거면 null.</summary>
        public string? NodeId { get; }

        /// <summary>문제가 있는 속성(노드 속성이나 트리거 칸 이름: tag, item, value, also …). 하나로 말할 수 없으면 null.</summary>
        public string? Property { get; }

        /// <summary>이름이 아니라 적는 꼴을 바꿔 고치는 방법. 없으면 null.</summary>
        public TagFix? Fix { get; }

        internal TagProblem At(string? nodeId, string? property) => new TagProblem(Where, Message, Missing, nodeId, property, Fix);

        public override string ToString() => Where + ": " + Message;
    }

    /// <summary>한 번에 고치기: 노드 속성 여러 개를 새 글로 바꾼다.</summary>
    public sealed class TagFix
    {
        public TagFix(string name, string hint, IReadOnlyDictionary<string, string> values)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Hint = hint ?? throw new ArgumentNullException(nameof(hint));
            Values = values ?? throw new ArgumentNullException(nameof(values));
        }

        /// <summary>단추에 보이는 글.</summary>
        public string Name { get; }

        public string Hint { get; }

        /// <summary>속성 이름 → 새 글.</summary>
        public IReadOnlyDictionary<string, string> Values { get; }
    }

    /// <summary>
    /// 글 안의 태그 이름을 바꾸는 함수. 적힌 그대로의 태그와 항목(없으면 null)을 받아 바꿀 이름을 돌려준다. 그대로 두려면 받은 것을 돌려준다.
    /// </summary>
    public delegate (string Tag, string? Item) TagRename(string tag, string? item);
}
