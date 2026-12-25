using System;
using System.Collections.Generic;
using System.Linq;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;
using NexaOps.Common.Workflows;

namespace NexaEmulator.Desktop.ViewModels
{
    /// <summary>목록 편집기(<see cref="Controls.TagListEditor"/>)의 한 줄. 종류에 따라 쓰는 칸이 다르다.</summary>
    public sealed class TagListRow : ObservableObject
    {
        private readonly ListLine _original;
        private string _variable;
        private string _tag;
        private string _item;
        private string _op;
        private string _value;
        private string? _error;

        public TagListRow(ListKind kind, ListLine line, Func<TagCatalog?> catalog, Func<string> nodeTag)
        {
            Kind = kind;
            _original = line ?? throw new ArgumentNullException(nameof(line));
            _variable = line.Variable;
            _tag = line.Tag;
            _item = line.Item;
            _op = Condition.Normalize(line.Op);
            _value = line.Value;
            CatalogSource = catalog;
            NodeTag = nodeTag;
            BlockSource = () => Tag.Length > 0 ? Tag : NodeTag();
        }

        public static IReadOnlyList<Choice<string>> Operators { get; } = Condition.Operators.Select(o => new Choice<string>(o, Condition.Describe(o))).ToList();

        public ListKind Kind { get; }

        public Func<TagCatalog?> CatalogSource { get; }

        /// <summary>항목을 고를 블록: 이 줄의 태그, 비었으면 노드의 태그.</summary>
        public Func<string> BlockSource { get; }

        private Func<string> NodeTag { get; }

        public string Variable
        {
            get => _variable;
            set => Set(ref _variable, (value ?? string.Empty).Trim().TrimStart('$'));
        }

        public string Tag
        {
            get => _tag;
            set
            {
                if (Set(ref _tag, (value ?? string.Empty).Trim())) Raise(nameof(TagTip));
            }
        }

        // 칸이 좁아 잘린 글을 풍선 도움말로 보인다. 빈 글이면 풍선이 뜨지 않게 null이다.
        public string? TagTip => Tag.Length == 0 ? null : Tag;

        public string? ItemTip => Item.Length == 0 ? null : Item;

        public string? ValueTip => Value.Length == 0 ? null : Value;

        public string Item
        {
            get => _item;
            set
            {
                if (Set(ref _item, (value ?? string.Empty).Trim())) Raise(nameof(ItemTip));
            }
        }

        public string Op
        {
            get => _op;
            set => Set(ref _op, value ?? "eq");
        }

        public string Value
        {
            get => _value;
            set
            {
                if (Set(ref _value, value ?? string.Empty)) Raise(nameof(ValueTip));
            }
        }

        /// <summary>글로 적을 수 없는 이유. 있는 동안은 목록 전체를 앞 내용 그대로 둔다.</summary>
        public string? Error
        {
            get => _error;
            set
            {
                if (Set(ref _error, value)) Raise(nameof(HasError));
            }
        }

        public bool HasError => !string.IsNullOrEmpty(_error);

        public bool IsCondition => Kind == ListKind.Conditions;

        public bool HasValue => Kind != ListKind.Reads;

        public bool IsRead => Kind == ListKind.Reads;

        /// <summary>둘째 줄에서 항목 칸의 자리: 읽을 값은 "변수 = 항목", 나머지는 "항목 = 값".</summary>
        public int ItemColumn => IsRead ? 2 : 0;

        /// <summary>빈 태그 칸에 보일 글. 쓸 값이면 노드의 태그를 쓴다.</summary>
        public string? TagHint => Kind == ListKind.Writes && NodeTag().Length > 0 ? "노드의 태그: " + NodeTag() : null;

        public string ItemHint => IsRead ? "항목(*은 모두)" : "항목";

        /// <summary>지금 칸의 내용. 고치지 않았으면 읽은 줄 그대로다(적혀 있던 글을 지킨다).</summary>
        public ListLine ToLine()
        {
            var line = new ListLine(Tag, Item, Value, Op, Variable);
            return line.Tag == _original.Tag && line.Item == _original.Item && line.Value == _original.Value && line.Variable == _original.Variable &&
                   line.Op == Condition.Normalize(_original.Op) ? _original : line;
        }

        /// <summary>태그 칸에서 골랐다. 항목 줄이면 항목도 채우고, 읽을 변수 이름이 비었으면 항목 이름으로 채운다.</summary>
        public void Pick(TagMatch match, bool ofItem)
        {
            if (match is null) throw new ArgumentNullException(nameof(match));
            if (!ofItem)
            {
                if (match.Item != null) Item = match.Item.Name;
                else if (match.Block.Items.Count == 1) Item = Kind == ListKind.Writes && NodeTag().Length > 0 ? match.Block.Items[0].Name : string.Empty;
                else if (Item != ReadEntry.AllItems && match.Block.FindItem(Item) is null) Item = string.Empty;
            }

            if (IsRead && Variable.Length == 0 && (match.Item ?? (match.Block.Items.Count == 1 ? match.Block.Items[0] : null)) is PlcItem item) Variable = ReadList.VariableOf(string.Empty, item);
        }
    }
}
