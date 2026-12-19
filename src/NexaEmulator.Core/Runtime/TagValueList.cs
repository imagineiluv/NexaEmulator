using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NexaEmulator.Tags;

namespace NexaEmulator.Runtime
{
    /// <summary>태그 값 목록에서 꺼낸 한 줄: 태그 탭의 한 행.</summary>
    public sealed class TagListEntry
    {
        public TagListEntry(string device, string ioNames, string block, string item, string address, string representation, string value)
        {
            Device = device ?? throw new ArgumentNullException(nameof(device));
            IoNames = ioNames ?? string.Empty;
            Block = block ?? throw new ArgumentNullException(nameof(block));
            Item = item ?? throw new ArgumentNullException(nameof(item));
            Address = address ?? string.Empty;
            Representation = representation ?? string.Empty;
            Value = value ?? string.Empty;
        }

        public string Device { get; }

        public string IoNames { get; }

        public string Block { get; }

        public string Item { get; }

        public string Address { get; }

        public string Representation { get; }

        public string Value { get; }

        /// <summary>장치의 모든 블록·항목과 지금 값(태그 탭과 같은 순서).</summary>
        public static IReadOnlyList<TagListEntry> Capture(PlcDevice device)
        {
            if (device is null) throw new ArgumentNullException(nameof(device));
            var entries = new List<TagListEntry>();
            foreach (var block in device.Catalog.Blocks)
            {
                var ioNames = string.Join(", ", device.Catalog.IoTagsOf(block).Select(t => t.IoName));
                foreach (var item in block.Items)
                    entries.Add(new TagListEntry(device.Name, ioNames, block.Name, item.Name, block.ItemAddress(item), item.RepresentationText, device.ReadItem(block, item)));
            }

            return entries;
        }
    }

    /// <summary>불러올 목록 한 줄을 어떻게 할지.</summary>
    public enum TagImportState
    {
        /// <summary>새 값이 지금 값과 달라 쓴다.</summary>
        Change,

        /// <summary>새 값이 지금 값과 같아 쓰지 않는다.</summary>
        Same,

        /// <summary>쓸 수 없어 건너뛴다(<see cref="TagImportRow.Reason"/>).</summary>
        Skip,
    }

    /// <summary>불러올 목록 한 줄과 장치의 지금 값.</summary>
    public sealed class TagImportRow
    {
        internal TagImportRow(int line, string blockText, string itemText, string newValue)
        {
            Line = line;
            BlockText = blockText;
            ItemText = itemText;
            NewValue = newValue;
        }

        /// <summary>글에서 몇째 줄인지(머리줄 포함, 1부터). 엑셀의 행 번호와 같다.</summary>
        public int Line { get; }

        /// <summary>적힌 블록(또는 IOName).</summary>
        public string BlockText { get; }

        /// <summary>적힌 항목. 비어 있으면 블록에 하나뿐인 항목이다.</summary>
        public string ItemText { get; }

        /// <summary>적힌 새 값(앞뒤 공백도 그대로).</summary>
        public string NewValue { get; }

        public PlcBlock? Block { get; internal set; }

        public PlcItem? Item { get; internal set; }

        /// <summary>장치의 지금 값. 블록·항목을 찾지 못했으면 빈칸.</summary>
        public string Current { get; internal set; } = string.Empty;

        public TagImportState State { get; internal set; } = TagImportState.Skip;

        /// <summary>건너뛰는 이유. 쓰는 줄은 빈칸.</summary>
        public string Reason { get; internal set; } = string.Empty;

        public string StateText => State switch
        {
            TagImportState.Change => "바꿈",
            TagImportState.Same => "같음",
            _ => "건너뜀",
        };

        /// <summary>찾은 블록·항목 이름(찾지 못했으면 적힌 그대로).</summary>
        public string Name => Block != null && Item != null ? Block.Name + "." + Item.Name : ItemText.Length == 0 ? BlockText : BlockText + "." + ItemText;

        /// <summary>화면 읽기 프로그램이 줄을 이 이름으로 읽는다.</summary>
        public override string ToString() => Line + "째 줄 " + Name;

        internal void Skip(string reason)
        {
            State = TagImportState.Skip;
            Reason = reason;
        }
    }

    /// <summary>목록을 장치에 쓰기 전에 줄마다 지금 값과 새 값을 맞춰 본 결과.</summary>
    public sealed class TagImportPlan
    {
        internal TagImportPlan(string device, IReadOnlyList<TagImportRow> rows, string? problem)
        {
            Device = device;
            Rows = rows;
            Problem = problem;
        }

        public string Device { get; }

        public IReadOnlyList<TagImportRow> Rows { get; }

        /// <summary>글 전체를 읽지 못한 이유(빈 글, 열을 모르는 표). 있으면 <see cref="Rows"/>는 비어 있다.</summary>
        public string? Problem { get; }

        public int Changes => Rows.Count(r => r.State == TagImportState.Change);

        public int Same => Rows.Count(r => r.State == TagImportState.Same);

        public int Skipped => Rows.Count(r => r.State == TagImportState.Skip);

        /// <summary>
        /// 바꿀 줄을 블록마다 쓰기 한 번으로 쓴다(<see cref="PlcDevice.WriteItems"/>). 클라이언트는 반쯤 바뀐 블록을 읽지 않는다.
        /// 미리 본 뒤 클라이언트가 값을 바꿨어도 새 값을 쓴다. 쓴 것은 <c>블록.항목 = 값</c>, 못 쓴 것은 이유와 함께 돌려준다.
        /// </summary>
        public WriteReport Apply(PlcDevice device)
        {
            if (device is null) throw new ArgumentNullException(nameof(device));
            if (!string.Equals(device.Name, Device, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("장치 " + Device + "에 맞춰 본 목록이라 " + device.Name + "에 쓸 수 없다.");

            var written = new List<string>();
            var problems = new List<string>();
            foreach (var group in Rows.Where(r => r.State == TagImportState.Change).GroupBy(r => r.Block!))
            {
                var rows = group.ToList();
                try
                {
                    device.WriteItems(group.Key, rows.Select(r => new KeyValuePair<PlcItem, string>(r.Item!, r.NewValue)).ToList());
                    written.AddRange(rows.Select(r => r.Name + " = " + r.NewValue));
                }
                catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is ArgumentException || ex is InvalidOperationException)
                {
                    problems.AddRange(rows.Select(r => r.Line + "째 줄 " + r.Name + ": " + ex.Message));
                }
            }

            return new WriteReport(written, problems);
        }
    }

    /// <summary>
    /// 태그 값을 표(탭 구분·CSV)로 꺼내고, 고친 표를 다시 장치에 넣는다. 엑셀에서 값을 한꺼번에 고칠 때 쓴다.
    /// <para>
    /// 꺼낼 때는 머리줄(장치, IOName, 블록, 항목, 주소, 표현, 값) 뒤에 한 행씩 적는다. 넣을 때는 블록(없으면 IOName)과 항목 이름으로
    /// 찾고 값만 쓴다. 머리줄이 있으면 열 순서는 상관없고, 없으면 열 7개(꺼낸 모양), 3개(블록, 항목, 값), 2개(블록, 값)로 본다.
    /// 장치 칸이 다른 장치면 건너뛴다. 기계가 읽는 전체 상태는 메모리 상태 파일(<see cref="MemorySnapshot"/>)이 맡는다.
    /// </para>
    /// </summary>
    public static class TagValueList
    {
        public static IReadOnlyList<string> Header { get; } = new[] { "장치", "IOName", "블록", "항목", "주소", "표현", "값" };

        /// <summary>머리줄과 행을 <paramref name="separator"/>(탭 또는 쉼표)로 이은 글. 줄 끝은 CRLF다.</summary>
        public static string Format(IEnumerable<TagListEntry> entries, char separator)
        {
            if (entries is null) throw new ArgumentNullException(nameof(entries));
            var text = new StringBuilder();
            AppendLine(text, Header, separator);
            foreach (var e in entries) AppendLine(text, new[] { e.Device, e.IoNames, e.Block, e.Item, e.Address, e.Representation, e.Value }, separator);
            return text.ToString();
        }

        private static void AppendLine(StringBuilder text, IEnumerable<string> fields, char separator)
        {
            text.Append(string.Join(separator.ToString(), fields.Select(f => Quote(f, separator)))).Append("\r\n");
        }

        /// <summary>구분 문자, 따옴표, 줄바꿈이 든 칸만 따옴표로 감싼다(엑셀이 읽는 모양).</summary>
        private static string Quote(string field, char separator) =>
            field.IndexOf(separator) >= 0 || field.IndexOf('"') >= 0 || field.IndexOf('\r') >= 0 || field.IndexOf('\n') >= 0
                ? "\"" + field.Replace("\"", "\"\"") + "\""
                : field;

        /// <summary>
        /// 파일 바이트를 글로 바꾼다. BOM(UTF-8, UTF-16)을 따르고, BOM이 없으면 UTF-8로 읽어 보고 틀리면 CP949(엑셀의 한국어 CSV)로 읽는다.
        /// </summary>
        public static string Decode(byte[] bytes)
        {
            if (bytes is null) throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return Encoding.GetEncoding(949).GetString(bytes);
            }
        }

        /// <summary>
        /// 글을 줄과 칸으로 나눈다. 첫 줄에 탭이 있으면 탭 구분, 아니면 쉼표 구분이다. 따옴표로 감싼 칸은 구분 문자와 줄바꿈을 품는다.
        /// 줄마다 글에서 몇째 줄인지(1부터)를 함께 돌려주고, 모든 칸이 빈 줄은 뺀다.
        /// </summary>
        public static IReadOnlyList<KeyValuePair<int, IReadOnlyList<string>>> ParseTable(string text)
        {
            if (text is null) throw new ArgumentNullException(nameof(text));
            if (text.Length > 0 && text[0] == '﻿') text = text.Substring(1);
            var firstBreak = text.IndexOfAny(new[] { '\r', '\n' });
            var firstLine = firstBreak < 0 ? text : text.Substring(0, firstBreak);
            var separator = firstLine.IndexOf('\t') >= 0 ? '\t' : ',';

            var rows = new List<KeyValuePair<int, IReadOnlyList<string>>>();
            var fields = new List<string>();
            var field = new StringBuilder();
            var line = 1;
            var rowLine = 1;
            var i = 0;

            void EndRow()
            {
                fields.Add(field.ToString());
                field.Clear();
                if (fields.Any(f => f.Length > 0)) rows.Add(new KeyValuePair<int, IReadOnlyList<string>>(rowLine, fields.ToArray()));
                fields.Clear();
            }

            while (i < text.Length)
            {
                var c = text[i];
                if (c == '"' && field.Length == 0)
                {
                    // 따옴표 칸: 닫는 따옴표까지. "" 는 따옴표 하나다.
                    i++;
                    while (i < text.Length)
                    {
                        if (text[i] == '"')
                        {
                            if (i + 1 < text.Length && text[i + 1] == '"')
                            {
                                field.Append('"');
                                i += 2;
                                continue;
                            }

                            i++;
                            break;
                        }

                        if (text[i] == '\n' || (text[i] == '\r' && (i + 1 >= text.Length || text[i + 1] != '\n'))) line++;
                        field.Append(text[i]);
                        i++;
                    }

                    continue;
                }

                if (c == separator)
                {
                    fields.Add(field.ToString());
                    field.Clear();
                    i++;
                    continue;
                }

                if (c == '\r' || c == '\n')
                {
                    EndRow();
                    i += c == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1;
                    line++;
                    rowLine = line;
                    continue;
                }

                field.Append(c);
                i++;
            }

            EndRow();
            return rows;
        }

        /// <summary>목록 글을 장치와 맞춰 본다. 장치에는 아무것도 쓰지 않는다.</summary>
        public static TagImportPlan Plan(PlcDevice device, string text)
        {
            if (device is null) throw new ArgumentNullException(nameof(device));
            if (text is null) throw new ArgumentNullException(nameof(text));
            var table = ParseTable(text);
            if (table.Count == 0) return new TagImportPlan(device.Name, Array.Empty<TagImportRow>(), "목록이 비어 있다.");

            var columns = Columns.Find(table[0].Value);
            var data = table.Skip(columns.HasHeader ? 1 : 0).ToList();
            if (!columns.IsValid)
            {
                return new TagImportPlan(device.Name, Array.Empty<TagImportRow>(),
                    "블록·항목·값 열을 알 수 없다. 첫 줄에 머리줄(블록, 항목, 값)을 넣거나, 꺼낸 모양(열 7개) 그대로 넣는다.");
            }

            if (data.Count == 0) return new TagImportPlan(device.Name, Array.Empty<TagImportRow>(), "머리줄만 있고 값 줄이 없다.");

            var rows = new List<TagImportRow>();
            var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in data)
            {
                var cells = pair.Value;
                string Cell(int index) => index >= 0 && index < cells.Count ? cells[index] : string.Empty;
                var row = new TagImportRow(pair.Key, Cell(columns.Block).Trim(), Cell(columns.Item).Trim(), Cell(columns.Value));
                rows.Add(row);

                var deviceText = Cell(columns.Device).Trim();
                if (deviceText.Length > 0 && !string.Equals(deviceText, device.Name, StringComparison.OrdinalIgnoreCase))
                {
                    row.Skip("다른 장치(" + deviceText + ")의 줄이다.");
                    continue;
                }

                if (columns.Value >= cells.Count)
                {
                    row.Skip("값 칸이 없다.");
                    continue;
                }

                if (!Resolve(device, row)) continue;

                var key = row.Block!.Name + "." + row.Item!.Name;
                if (seen.TryGetValue(key, out var firstLine))
                {
                    row.Skip("같은 항목이 " + firstLine + "째 줄에 있다(앞의 것을 쓴다).");
                    continue;
                }

                seen[key] = row.Line;
                try
                {
                    row.Current = device.ReadItem(row.Block, row.Item);
                }
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is FormatException)
                {
                    row.Current = "! " + ex.Message;
                }

                string normalized;
                try
                {
                    normalized = PlcDevice.NormalizeValue(row.Block, row.Item, row.NewValue);
                }
                catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is ArgumentException)
                {
                    row.Skip("값이 표현 " + row.Item.RepresentationText + "에 맞지 않는다: " + ex.Message);
                    continue;
                }

                row.State = string.Equals(normalized, row.Current, StringComparison.Ordinal) ? TagImportState.Same : TagImportState.Change;
            }

            return new TagImportPlan(device.Name, rows, null);
        }

        /// <summary>줄의 블록·항목을 찾는다. 열이 둘(블록, 값)인 표는 <c>블록.항목</c>도 받는다.</summary>
        private static bool Resolve(PlcDevice device, TagImportRow row)
        {
            if (row.BlockText.Length == 0)
            {
                row.Skip("블록 칸이 비어 있다.");
                return false;
            }

            var block = device.Catalog.FindBlock(row.BlockText);
            var itemText = row.ItemText;
            var dot = row.BlockText.LastIndexOf('.');
            if (block is null && itemText.Length == 0 && dot > 0)
            {
                block = device.Catalog.FindBlock(row.BlockText.Substring(0, dot));
                if (block != null) itemText = row.BlockText.Substring(dot + 1).Trim();
            }

            if (block is null)
            {
                row.Skip("블록(또는 IOName) '" + row.BlockText + "'가 없다.");
                return false;
            }

            PlcItem? item;
            if (itemText.Length == 0)
            {
                item = block.Items.Count == 1 ? block.Items[0] : null;
                if (item is null)
                {
                    row.Block = block;
                    row.Skip("블록 " + block.Name + "에는 항목이 " + block.Items.Count + "개라 항목 이름을 적어야 한다.");
                    return false;
                }
            }
            else
            {
                item = block.FindItem(itemText);
                if (item is null)
                {
                    row.Block = block;
                    row.Skip("블록 " + block.Name + "에 항목 '" + itemText + "'가 없다.");
                    return false;
                }
            }

            row.Block = block;
            row.Item = item;
            return true;
        }

        /// <summary>표의 열 자리. 없는 열은 -1이다.</summary>
        private sealed class Columns
        {
            private Columns(bool hasHeader, int device, int block, int item, int value)
            {
                HasHeader = hasHeader;
                Device = device;
                Block = block;
                Item = item;
                Value = value;
            }

            public bool HasHeader { get; }

            public int Device { get; }

            public int Block { get; }

            public int Item { get; }

            public int Value { get; }

            public bool IsValid => Block >= 0 && Value >= 0;

            public static Columns Find(IReadOnlyList<string> first)
            {
                var names = first.Select(n => n.Trim().ToLowerInvariant()).ToList();
                int Index(params string[] keys) => names.FindIndex(n => keys.Contains(n));
                var value = names.FindIndex(n => n == "값" || n == "value" || n == "새 값" || n.StartsWith("값 (", StringComparison.Ordinal));
                var block = Index("블록", "block");
                if (block < 0) block = Index("ioname", "io name", "태그", "tag");
                if (value >= 0 && block >= 0) return new Columns(true, Index("장치", "device"), block, Index("항목", "item"), value);

                // 머리줄이 없으면 열 수로 본다.
                switch (first.Count)
                {
                    case 7:
                        return new Columns(false, 0, 2, 3, 6);
                    case 3:
                        return new Columns(false, -1, 0, 1, 2);
                    case 2:
                        return new Columns(false, -1, 0, -1, 1);
                    default:
                        return new Columns(false, -1, -1, -1, -1);
                }
            }
        }
    }
}
