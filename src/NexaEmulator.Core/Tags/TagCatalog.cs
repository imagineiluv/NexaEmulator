using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace NexaEmulator.Tags
{
    /// <summary>클라이언트 IOConfig.json의 IO 태그 하나. 클라이언트는 IOName으로 MAP 블록(args[0])을 읽고 쓴다.</summary>
    public sealed class IoTag
    {
        public IoTag(string ioName, string driverName, string blockName, string? dataType, string? initValue, string? comment, bool readOnly)
        {
            IoName = ioName;
            DriverName = driverName;
            BlockName = blockName;
            DataType = dataType;
            InitValue = initValue;
            Comment = comment;
            ReadOnly = readOnly;
        }

        public string IoName { get; }

        public string DriverName { get; }

        public string BlockName { get; }

        public string? DataType { get; }

        public string? InitValue { get; }

        public string? Comment { get; }

        public bool ReadOnly { get; }

        public override string ToString() => IoName + " -> " + BlockName;
    }

    /// <summary>클라이언트의 IOConfig.json을 읽는다(IOS → iodata → IOProperty 구조).</summary>
    public static class IoConfigReader
    {
        private static readonly JsonDocumentOptions Options = new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        };

        public static IReadOnlyList<IoTag> Load(string path, string? driverName) => Parse(File.ReadAllText(path), driverName);

        /// <summary>
        /// IOS[].iodata[]에서 indriver(없으면 outdriver)의 name이 <paramref name="driverName"/>인 태그를 고른다.
        /// <paramref name="driverName"/>이 비어 있으면 args가 있는 태그를 모두 고른다.
        /// 블록 이름은 클라이언트 PLC 드라이버처럼 args[0]을 쉼표로 잘라 앞부분에서 [ 와 " 를 떼어 낸 것이다.
        /// </summary>
        public static IReadOnlyList<IoTag> Parse(string json, string? driverName)
        {
            var tags = new List<IoTag>();
            using var document = JsonDocument.Parse(json, Options);
            if (!TryGet(document.RootElement, "IOS", out var groups) || groups.ValueKind != JsonValueKind.Array) return tags;

            foreach (var group in groups.EnumerateArray())
            {
                if (!TryGet(group, "iodata", out var entries) || entries.ValueKind != JsonValueKind.Array) continue;
                foreach (var entry in entries.EnumerateArray())
                {
                    var ioName = Text(entry, "IOName");
                    if (string.IsNullOrWhiteSpace(ioName) || !TryGet(entry, "IOProperty", out var property)) continue;

                    JsonElement driver = default;
                    var found = (TryGet(property, "indriver", out driver) && Matches(driver, driverName)) ||
                                (TryGet(property, "outdriver", out driver) && Matches(driver, driverName));
                    if (!found) continue;

                    var block = BlockName(driver);
                    if (block is null) continue;

                    var readOnly = TryGet(property, "readOnly", out var ro) && ro.ValueKind == JsonValueKind.True;
                    tags.Add(new IoTag(ioName!.Trim(), Text(driver, "name") ?? string.Empty, block,
                        Text(property, "dataType"), Text(property, "initValue"), Text(property, "comment"), readOnly));
                }
            }

            return tags;
        }

        /// <summary>블록을 가리키는 indriver·outdriver의 이름(name) 목록. 설정 화면에서 드라이버 이름을 고를 때 쓴다.</summary>
        public static IReadOnlyList<string> DriverNames(string json)
        {
            var names = new List<string>();
            using var document = JsonDocument.Parse(json, Options);
            if (!TryGet(document.RootElement, "IOS", out var groups) || groups.ValueKind != JsonValueKind.Array) return names;
            foreach (var group in groups.EnumerateArray())
            {
                if (!TryGet(group, "iodata", out var entries) || entries.ValueKind != JsonValueKind.Array) continue;
                foreach (var entry in entries.EnumerateArray())
                {
                    if (!TryGet(entry, "IOProperty", out var property)) continue;
                    foreach (var side in new[] { "indriver", "outdriver" })
                    {
                        if (!TryGet(property, side, out var driver) || BlockName(driver) is null) continue;
                        var name = Text(driver, "name")?.Trim();
                        if (!string.IsNullOrEmpty(name) && !names.Contains(name!, StringComparer.OrdinalIgnoreCase)) names.Add(name!);
                    }
                }
            }

            return names;
        }

        private static bool Matches(JsonElement driver, string? driverName)
        {
            if (driver.ValueKind != JsonValueKind.Object || BlockName(driver) is null) return false;
            if (string.IsNullOrWhiteSpace(driverName)) return true;
            return string.Equals(Text(driver, "name")?.Trim(), driverName!.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static string? BlockName(JsonElement driver)
        {
            if (!TryGet(driver, "args", out var args) || args.ValueKind != JsonValueKind.Array || args.GetArrayLength() == 0) return null;
            var first = args[0];
            var raw = first.ValueKind == JsonValueKind.String ? first.GetString() : first.GetRawText();
            if (raw is null) return null;
            var name = raw.Split(',')[0].Trim().Trim('[', '"', ' ');
            return name.Length == 0 ? null : name;
        }

        private static bool TryGet(JsonElement element, string name, out JsonElement value)
        {
            value = default;
            if (element.ValueKind != JsonValueKind.Object) return false;
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }

            return false;
        }

        private static string? Text(JsonElement element, string name)
        {
            if (!TryGet(element, name, out var value)) return null;
            switch (value.ValueKind)
            {
                case JsonValueKind.String: return value.GetString();
                case JsonValueKind.Null:
                case JsonValueKind.Undefined: return null;
                default: return value.GetRawText();
            }
        }
    }

    /// <summary>장치 하나의 블록(MAP)과 IO 태그(IOConfig). 워크플로우는 IOName이나 블록 이름으로 블록을 찾는다.</summary>
    public sealed class TagCatalog
    {
        private readonly Dictionary<string, PlcBlock> _blocks;
        private readonly Dictionary<string, IoTag> _ioTags;

        public TagCatalog(IEnumerable<PlcBlock> blocks, IEnumerable<IoTag> ioTags, IEnumerable<string>? warnings = null)
        {
            Blocks = (blocks ?? throw new ArgumentNullException(nameof(blocks))).ToList();
            IoTags = (ioTags ?? throw new ArgumentNullException(nameof(ioTags))).ToList();
            _blocks = new Dictionary<string, PlcBlock>(StringComparer.OrdinalIgnoreCase);
            foreach (var block in Blocks)
                if (!_blocks.ContainsKey(block.Name)) _blocks.Add(block.Name, block);

            var messages = (warnings ?? Enumerable.Empty<string>()).ToList();
            _ioTags = new Dictionary<string, IoTag>(StringComparer.OrdinalIgnoreCase);
            foreach (var tag in IoTags)
            {
                if (_ioTags.ContainsKey(tag.IoName))
                {
                    messages.Add("IOConfig: IOName " + tag.IoName + "이 두 번 있다. 앞의 것을 쓴다.");
                    continue;
                }

                _ioTags.Add(tag.IoName, tag);
                if (!_blocks.ContainsKey(tag.BlockName))
                    messages.Add("IOConfig: " + tag.IoName + "의 블록 " + tag.BlockName + "이 MAP에 없다.");
            }

            Warnings = messages;
        }

        public static TagCatalog Empty { get; } = new TagCatalog(Array.Empty<PlcBlock>(), Array.Empty<IoTag>());

        public IReadOnlyList<PlcBlock> Blocks { get; }

        public IReadOnlyList<IoTag> IoTags { get; }

        public IReadOnlyList<string> Warnings { get; }

        /// <summary>IOName으로 먼저 찾고, 없으면 블록 이름으로 찾는다.</summary>
        public PlcBlock? FindBlock(string? tagOrBlock)
        {
            if (string.IsNullOrWhiteSpace(tagOrBlock)) return null;
            var key = tagOrBlock!.Trim();
            if (_ioTags.TryGetValue(key, out var tag) && _blocks.TryGetValue(tag.BlockName, out var byTag)) return byTag;
            return _blocks.TryGetValue(key, out var block) ? block : null;
        }

        /// <summary>없는 태그(블록) 이름과 비슷한 블록 이름·IOName.</summary>
        public MissingName MissingBlock(string tag)
        {
            var similar = NameSuggest.Find(tag, Blocks.Select(b => b.Name).Concat(IoTags.Where(t => _blocks.ContainsKey(t.BlockName)).Select(t => t.IoName)));
            var meant = ItemMeant(tag);
            return new MissingName(tag, null, similar, Array.Empty<string>(), meant, similar.Count == 0 && meant is null ? Found(tag) : null);
        }

        /// <summary>
        /// 글자가 비슷한 이름이 없으면 태그 찾기로 찾은 블록과 그 설명(PORT_STATUS → REQUEST_PORT_STATE_BLOCK). 이름이 달라 자동으로 고칠 만큼 확실하지는 않다.
        /// 여럿이면 고르는 데 도움이 되지 않으므로 말하지 않는다.
        /// </summary>
        private string? Found(string tag)
        {
            var blocks = TagSearch.Find(this, tag).Select(m => m.Block).Distinct().Take(NameSuggest.MaxCount + 1).ToList();
            return blocks.Count == 0 || blocks.Count > NameSuggest.MaxCount
                ? null
                : "MAP에서 '" + tag.Trim() + "'로 찾은 블록: " + string.Join(", ", blocks.Select(b => b.Name + (b.Note.Length == 0 ? string.Empty : "(" + b.BriefNote + ")"))) + ".";
        }

        /// <summary>
        /// 블록 자리에 "블록.항목"이나 항목 이름만 적었으면 그 블록과 항목. "혹시 …_BLOCK?"이라고만 하면 작은 모델은 두 꼴 사이를 오가며 고치지 못한다.
        /// </summary>
        private (string Block, string Item)? ItemMeant(string tag)
        {
            var name = tag.Trim();
            var dot = name.LastIndexOf('.');
            if (dot > 0 && FindBlock(name.Substring(0, dot))?.FindItem(name.Substring(dot + 1).Trim()) is { } written)
                return (name.Substring(0, dot).Trim(), written.Name);
            var owners = Blocks.Where(b => b.FindItem(name) != null).Take(2).ToList();
            return owners.Count == 1 ? (owners[0].Name, owners[0].FindItem(name)!.Name) : ((string, string)?)null;
        }

        internal static string HintOf(IReadOnlyList<string> suggestions) =>
            suggestions.Count == 0 ? string.Empty : " 혹시 " + string.Join(", ", suggestions) + "?";

        /// <summary>
        /// 블록에 없는 항목 이름과 비슷한 항목, 같은 이름의 항목이 있는 다른 블록. 항목이 하나뿐이거나 맞는 항목 뒤에 무엇을 더 붙였으면
        /// ("REQ.STATE") 그 항목으로 적는 법도.
        /// </summary>
        public MissingName MissingItem(PlcBlock block, string tag, string item)
        {
            var dot = item.LastIndexOf('.');
            var only = block.Items.Count == 1 ? block.Items[0] : null;
            var meant = only ?? (dot > 0 ? block.FindItem(item.Substring(0, dot).Trim()) : null);
            return new MissingName(item, tag, NameSuggest.Find(item, block.Items.Select(i => i.Name)),
                Blocks.Where(b => !ReferenceEquals(b, block) && b.FindItem(item) != null).Select(b => b.Name).Take(NameSuggest.MaxCount).ToList(),
                meant is null ? ((string, string)?)null : (tag.Trim(), meant.Name),
                only is null ? null : "이 블록의 항목은 " + only.Name + " 하나다.");
        }

        /// <summary>블록을 가리키는 IOName들.</summary>
        public IEnumerable<IoTag> IoTagsOf(PlcBlock block) =>
            IoTags.Where(t => string.Equals(t.BlockName, block.Name, StringComparison.OrdinalIgnoreCase));

        /// <summary>MAP 파일과(있으면) IOConfig.json으로 만든다.</summary>
        public static TagCatalog Load(string mapPath, string? ioConfigPath, string? driverName)
        {
            var map = PlcMapReader.Load(mapPath);
            var warnings = map.Warnings.Select(w => Path.GetFileName(mapPath) + " " + w).ToList();
            var ioTags = string.IsNullOrWhiteSpace(ioConfigPath)
                ? (IReadOnlyList<IoTag>)Array.Empty<IoTag>()
                : IoConfigReader.Load(ioConfigPath!, driverName);
            return new TagCatalog(map.Blocks, ioTags, warnings);
        }
    }
}
