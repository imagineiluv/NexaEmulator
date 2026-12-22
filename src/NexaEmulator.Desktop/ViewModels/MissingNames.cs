using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;

namespace NexaEmulator.Desktop.ViewModels
{
    /// <summary>없는 이름 고치기 창의 위쪽 목록. 고를 때마다 <see cref="NameFixes"/>에서 다시 읽어 줄을 맞춘다.</summary>
    public sealed class MissingNameList
    {
        private readonly NameFixes _fixes;
        private readonly TagCatalog _catalog;

        public MissingNameList(NameFixes fixes, TagCatalog catalog)
        {
            _fixes = fixes ?? throw new ArgumentNullException(nameof(fixes));
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            Refresh();
        }

        public ObservableCollection<MissingNameRow> Rows { get; } = new ObservableCollection<MissingNameRow>();

        /// <summary>고른 이름이 바뀌었다.</summary>
        public event EventHandler? Changed;

        public int ChosenCount => Rows.Count(r => r.IsChosen);

        public RenamePlan Plan() => _fixes.Plan();

        /// <summary>비어 있는 줄을 가장 비슷한 이름으로 채운다. 블록을 채워 새로 나온 항목까지 채운다.</summary>
        public void FillSuggestions()
        {
            for (var row = Next(); row != null; row = Next()) Choose(row, row.Suggestions[0]);
            Changed?.Invoke(this, EventArgs.Empty);

            MissingNameRow? Next() => Rows.FirstOrDefault(r => r.Chosen.Length == 0 && r.Suggestions.Count > 0);
        }

        internal void Set(MissingNameRow row, string name)
        {
            Choose(row, name);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void Choose(MissingNameRow row, string name)
        {
            row.Show(name.Trim(), _fixes.Choose(row.Use, name));
            Refresh();
        }

        private void Refresh()
        {
            var uses = _fixes.Find();
            for (var i = 0; i < uses.Count; i++)
            {
                var use = uses[i];
                var row = Rows.Skip(i).FirstOrDefault(r => string.Equals(r.Text, use.Text, StringComparison.OrdinalIgnoreCase) && r.Use.IsItem == use.IsItem);
                if (row is null) Rows.Insert(i, new MissingNameRow(this, use, () => _catalog));
                else
                {
                    if (Rows.IndexOf(row) != i) Rows.Move(Rows.IndexOf(row), i);
                    // 앞의 블록을 다르게 고르면 항목을 찾을 블록이 바뀐다. 적어 둔 항목을 그 블록에서 다시 본다.
                    var moved = row.Use.Block != use.Block;
                    row.Update(use);
                    if (moved && row.Chosen.Length > 0) row.Show(row.Chosen, _fixes.Choose(use, row.Chosen));
                }
            }

            while (Rows.Count > uses.Count) Rows.RemoveAt(Rows.Count - 1);
        }
    }

    /// <summary>없는 이름 하나와 대신 쓸 이름.</summary>
    public sealed class MissingNameRow : ObservableObject
    {
        private readonly MissingNameList _owner;
        private string _chosen = string.Empty;
        private string? _error;

        internal MissingNameRow(MissingNameList owner, MissingUse use, Func<TagCatalog?> catalog)
        {
            _owner = owner;
            Use = use;
            CatalogSource = catalog;
            BlockSource = use.IsItem ? () => Use.Block! : (Func<string>?)null;
        }

        public MissingUse Use { get; private set; }

        public string Text => Use.Text;

        public string FilesText => Use.Files.Count == 1 ? Use.Files[0] : Use.Files[0] + " 외 " + (Use.Files.Count - 1) + "개";

        /// <summary>파일 모두와, 항목이 다른 블록에 있으면 그 블록.</summary>
        public string Tip => string.Join(Environment.NewLine, Use.Files) +
            (Use.Elsewhere.Count == 0 ? string.Empty : Environment.NewLine + "같은 이름의 항목이 " + string.Join(", ", Use.Elsewhere) + "에 있다.");

        public IReadOnlyList<string> Suggestions => Use.Suggestions;

        public Func<TagCatalog?> CatalogSource { get; }

        public Func<string>? BlockSource { get; }

        public string Hint => Use.IsItem ? Use.Block + "의 항목" : "블록";

        public string PickerName => Text + " 대신 쓸 이름";

        /// <summary>대신 쓸 이름. 비우면 바꾸지 않는다.</summary>
        public string Chosen
        {
            get => _chosen;
            set
            {
                if ((value ?? string.Empty).Trim() != _chosen) _owner.Set(this, value ?? string.Empty);
            }
        }

        /// <summary>적은 이름을 쓸 수 없는 이유. 이때는 바꾸지 않는다.</summary>
        public string? Error => _error;

        public bool IsChosen => _chosen.Length > 0 && _error is null;

        internal void Show(string chosen, string? error)
        {
            Set(ref _chosen, chosen, nameof(Chosen));
            Set(ref _error, error, nameof(Error));
        }

        internal void Update(MissingUse use)
        {
            Use = use;
            foreach (var name in new[] { nameof(FilesText), nameof(Tip), nameof(Suggestions), nameof(Hint) }) Raise(name);
        }
    }
}
