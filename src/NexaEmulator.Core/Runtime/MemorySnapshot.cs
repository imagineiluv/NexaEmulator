using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using NexaEmulator.Configuration;
using NexaEmulator.Tags;
using NexaOps.Common;

namespace NexaEmulator.Runtime
{
    /// <summary>스냅숏 안의 블록 하나. 원본 값(<see cref="Words"/> 또는 <see cref="Bits"/>)이 없으면 항목 값(<see cref="Items"/>)을 쓴다.</summary>
    public sealed class SnapshotBlock
    {
        public SnapshotBlock(string name, string? address, IReadOnlyList<ushort>? words, IReadOnlyList<bool>? bits, IReadOnlyList<KeyValuePair<string, string>> items)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Address = address;
            Words = words;
            Bits = bits;
            Items = items ?? throw new ArgumentNullException(nameof(items));
        }

        public string Name { get; }

        /// <summary>저장할 때의 첫 주소(읽는 사람을 위한 것이다. 불러올 때는 블록 이름으로 찾는다).</summary>
        public string? Address { get; }

        /// <summary>워드 장치 블록의 워드 전체.</summary>
        public IReadOnlyList<ushort>? Words { get; }

        /// <summary>비트 장치 블록의 점 전체(앞 점 먼저).</summary>
        public IReadOnlyList<bool>? Bits { get; }

        /// <summary>항목 이름과 값(화면에 보이는 모양).</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Items { get; }
    }

    /// <summary>
    /// 장치 메모리 상태(블록 값 전체)를 파일로 저장하고 불러온다. 알람 중, 가동 중 같은 상태를 한 번에 되살린다.
    /// <para>
    /// 파일은 UTF-8 JSON이다. 블록마다 원본 값(워드 장치는 <c>words</c>에 4자리 16진 워드, 비트 장치는 <c>bits</c>에
    /// 점마다 0/1)과 읽기 쉬운 항목 값(<c>items</c>)을 적는다. 불러올 때는 원본 값을 그대로 쓰고(글자로 바꿨다 되돌릴 때
    /// 바뀌는 값이 없다), 원본 값이 없으면 항목 값을 쓴다. 손으로 적을 때는 <c>items</c>만 적어도 된다.
    /// </para>
    /// </summary>
    public sealed class MemorySnapshot
    {
        /// <summary>파일 이름 끝(열기·저장 창의 거르개).</summary>
        public const string Extension = ".memory.json";

        private const string FormatName = "nexa-emulator-memory/1";

        private static readonly JsonDocumentOptions ReadOptions = new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        };

        public MemorySnapshot(string? device, DateTimeOffset? saved, IReadOnlyList<SnapshotBlock> blocks)
        {
            Device = device;
            Saved = saved;
            Blocks = blocks ?? throw new ArgumentNullException(nameof(blocks));
        }

        /// <summary>저장한 장치 이름(참고용).</summary>
        public string? Device { get; }

        public DateTimeOffset? Saved { get; }

        public IReadOnlyList<SnapshotBlock> Blocks { get; }

        /// <summary>장치의 블록 값을 모두 읽는다. 블록마다 따로 읽으므로 블록 사이에 클라이언트가 쓴 값은 섞일 수 있다.</summary>
        public static MemorySnapshot Capture(PlcDevice device)
        {
            if (device is null) throw new ArgumentNullException(nameof(device));
            var blocks = new List<SnapshotBlock>();
            foreach (var block in device.Catalog.Blocks)
            {
                IReadOnlyList<ushort>? words = null;
                IReadOnlyList<bool>? bits = null;
                if (block.IsBitDevice) bits = device.Memory.ReadBits(block.Device, block.HeadDevice, block.Points).ToArray();
                else words = device.Memory.ReadWords(block.Device, block.HeadDevice, block.Points).ToArray();
                var items = block.Items.Select(i => new KeyValuePair<string, string>(i.Name, device.ReadItem(block, i))).ToList();
                blocks.Add(new SnapshotBlock(block.Name, block.Address, words, bits, items));
            }

            return new MemorySnapshot(device.Name, DateTimeOffset.Now, blocks);
        }

        public static MemorySnapshot Load(string path) => Parse(File.ReadAllText(path, Encoding.UTF8));

        /// <summary>파일 내용을 읽는다. 모양이 틀리면 <see cref="InvalidDataException"/>(JSON 문법은 <see cref="JsonException"/>).</summary>
        public static MemorySnapshot Parse(string json)
        {
            using var document = JsonDocument.Parse(json ?? throw new ArgumentNullException(nameof(json)), ReadOptions);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("메모리 상태 파일은 { }로 감싼 JSON이어야 한다.");
            if (!root.TryGetProperty("blocks", out var list) || list.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("메모리 상태 파일에 blocks 목록이 없다.");

            var blocks = new List<SnapshotBlock>();
            foreach (var entry in list.EnumerateArray())
            {
                var name = Text(entry, "name");
                if (string.IsNullOrWhiteSpace(name)) throw new InvalidDataException("blocks의 " + (blocks.Count + 1) + "번째에 name이 없다.");
                var words = Text(entry, "words") is { } wordText ? ParseWords(name!, wordText) : null;
                var bits = Text(entry, "bits") is { } bitText ? ParseBits(name!, bitText) : null;
                var items = new List<KeyValuePair<string, string>>();
                if (entry.TryGetProperty("items", out var itemObject) && itemObject.ValueKind == JsonValueKind.Object)
                {
                    foreach (var item in itemObject.EnumerateObject())
                        items.Add(new KeyValuePair<string, string>(item.Name, item.Value.ValueKind == JsonValueKind.String ? item.Value.GetString()! : item.Value.GetRawText()));
                }

                blocks.Add(new SnapshotBlock(name!.Trim(), Text(entry, "address"), words, bits, items));
            }

            DateTimeOffset? saved = null;
            if (Text(root, "saved") is { } savedText && DateTimeOffset.TryParse(savedText, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) saved = at;
            return new MemorySnapshot(Text(root, "device"), saved, blocks);
        }

        /// <summary>파일로 저장한다(임시 파일에 쓴 뒤 바꿔치기).</summary>
        public void Save(string path) => AtomicFile.WriteAllText(path, ToJson(), new UTF8Encoding(false));

        public string ToJson()
        {
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                writer.WriteStartObject();
                writer.WriteString("format", FormatName);
                if (Device != null) writer.WriteString("device", Device);
                if (Saved != null) writer.WriteString("saved", Saved.Value.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture));
                writer.WriteStartArray("blocks");
                foreach (var block in Blocks)
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", block.Name);
                    if (block.Address != null) writer.WriteString("address", block.Address);
                    if (block.Words != null) writer.WriteString("words", string.Join(" ", block.Words.Select(w => w.ToString("X4", CultureInfo.InvariantCulture))));
                    if (block.Bits != null) writer.WriteString("bits", string.Concat(block.Bits.Select(b => b ? '1' : '0')));
                    writer.WriteStartObject("items");
                    foreach (var item in block.Items) writer.WriteString(item.Key, item.Value);
                    writer.WriteEndObject();
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            return Encoding.UTF8.GetString(buffer.ToArray()) + Environment.NewLine;
        }

        /// <summary>메모리에 쓰지 않고 이 장치 MAP에 맞는지만 본다. 맞지 않는 블록마다 한 줄.</summary>
        public IReadOnlyList<string> Check(TagCatalog catalog)
        {
            if (catalog is null) throw new ArgumentNullException(nameof(catalog));
            var problems = new List<string>();
            foreach (var entry in Blocks)
            {
                var problem = Plan(catalog, entry, out var block, out var items);
                if (problem is null && items != null)
                {
                    try
                    {
                        foreach (var item in items) PlcDevice.CheckValue(block!, item.Key, item.Value);
                    }
                    catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is ArgumentException)
                    {
                        problem = ex.Message;
                    }
                }

                if (problem != null) problems.Add(entry.Name + ": " + problem);
            }

            return problems;
        }

        /// <summary>
        /// 블록마다 메모리 쓰기 한 번으로 쓴다(쓴 쪽은 에뮬레이터). 맞지 않는 블록은 건너뛰고 <see cref="WriteReport.Problems"/>에 남긴다.
        /// </summary>
        public WriteReport Apply(PlcDevice device)
        {
            if (device is null) throw new ArgumentNullException(nameof(device));
            var written = new List<string>();
            var problems = new List<string>();
            foreach (var entry in Blocks)
            {
                var problem = Plan(device.Catalog, entry, out var block, out var items);
                if (problem is null)
                {
                    try
                    {
                        if (entry.Bits != null) device.Memory.WriteBits(block!.Device, block.HeadDevice, entry.Bits.ToArray());
                        else if (entry.Words != null) device.Memory.WriteWords(block!.Device, block.HeadDevice, entry.Words.ToArray());
                        else device.WriteItems(block!, items!);
                        written.Add(block!.Name);
                        continue;
                    }
                    catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is ArgumentException)
                    {
                        problem = ex.Message;
                    }
                }

                problems.Add(entry.Name + ": " + problem);
            }

            return new WriteReport(written, problems);
        }

        /// <summary>블록을 찾고 값의 크기를 맞춰 본다. 원본 값이 없으면 쓸 항목 목록을 만든다.</summary>
        private static string? Plan(TagCatalog catalog, SnapshotBlock entry, out PlcBlock? block, out List<KeyValuePair<PlcItem, string>>? items)
        {
            items = null;
            block = catalog.Blocks.FirstOrDefault(b => string.Equals(b.Name, entry.Name, StringComparison.OrdinalIgnoreCase));
            if (block is null) return "MAP에 이 블록이 없다.";
            if (entry.Words != null)
            {
                if (block.IsBitDevice) return "비트 장치 블록(" + block.Address + ")인데 words로 적었다. bits로 적는다.";
                return entry.Words.Count == block.Points ? null : "워드가 " + entry.Words.Count + "개인데 블록은 " + block.Points + "워드다.";
            }

            if (entry.Bits != null)
            {
                if (!block.IsBitDevice) return "워드 장치 블록(" + block.Address + ")인데 bits로 적었다. words로 적는다.";
                return entry.Bits.Count == block.Points ? null : "점이 " + entry.Bits.Count + "개인데 블록은 " + block.Points + "점이다.";
            }

            if (entry.Items.Count == 0) return "words·bits·items가 모두 없다.";
            items = new List<KeyValuePair<PlcItem, string>>();
            foreach (var pair in entry.Items)
            {
                var item = block.Items.FirstOrDefault(i => string.Equals(i.Name, pair.Key, StringComparison.OrdinalIgnoreCase));
                if (item is null) return "항목 " + pair.Key + "이 블록에 없다.";
                items.Add(new KeyValuePair<PlcItem, string>(item, pair.Value));
            }

            return null;
        }

        private static ushort[] ParseWords(string block, string text)
        {
            var parts = text.Split(new[] { ' ', ',', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var words = new ushort[parts.Length];
            for (var i = 0; i < parts.Length; i++)
            {
                if (!ushort.TryParse(parts[i], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out words[i]))
                    throw new InvalidDataException("블록 " + block + "의 words에 16진 워드가 아닌 것이 있다: '" + parts[i] + "'");
            }

            return words;
        }

        private static bool[] ParseBits(string block, string text)
        {
            var value = new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray());
            if (value.Any(c => c != '0' && c != '1')) throw new InvalidDataException("블록 " + block + "의 bits는 0과 1로만 적는다: '" + text + "'");
            return value.Select(c => c == '1').ToArray();
        }

        private static string? Text(JsonElement element, string name) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }
}
