using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NexaLogic.Plc.Simulator;

namespace NexaEmulator.Tags
{
    /// <summary>쓰기 한 번에서 풀어 낸 항목 하나.</summary>
    public sealed class DecodedItem
    {
        public DecodedItem(PlcBlock block, PlcItem item, string? value, int dataStart, int dataLength)
        {
            Block = block;
            Item = item;
            Value = value;
            DataStart = dataStart;
            DataLength = dataLength;
        }

        public PlcBlock Block { get; }

        public PlcItem Item { get; }

        public string Address => Block.ItemAddress(Item);

        public string Type => Item.RepresentationText;

        /// <summary>쓴 값(클라이언트가 드라이버에서 받는 모양). 항목의 일부만 썼으면 null.</summary>
        public string? Value { get; }

        public bool IsComplete => Value != null;

        public string ValueText => Value ?? "(일부만 썼다)";

        /// <summary>
        /// 화면에 보일 값. 배율 없는 정수(I, SI)는 워드 값을 16진수로 붙인다: "25 (0x0019)", SI 1워드 "-1 (0xFFFF)".
        /// 배율이 있거나 정수가 아니면 <see cref="ValueText"/> 그대로다.
        /// </summary>
        public string DisplayText
        {
            get
            {
                if (Value is null || Item.IsWordBit || Item.Multiplier != 1) return ValueText;
                if (Item.Representation != ItemRepresentation.I && Item.Representation != ItemRepresentation.SI) return ValueText;
                if (!long.TryParse(Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)) return ValueText;
                var digits = Item.Points >= 2 ? 8 : 4;
                var mask = digits == 4 ? 0xFFFFL : 0xFFFFFFFFL;
                return Value + " (0x" + (number & mask).ToString("X" + digits, CultureInfo.InvariantCulture) + ")";
            }
        }

        /// <summary>쓴 데이터 안에서 이 항목이 차지하는 곳(워드 단위 쓰기면 워드, 비트 장치면 점). 쓴 범위 밖은 잘라 낸다.</summary>
        public int DataStart { get; }

        public int DataLength { get; }
    }

    /// <summary>MC 쓰기(장치, 시작 번호, 값)를 MAP 블록의 항목 값으로 푼다. 통신 기록에서 받은 값을 항목별로 보일 때 쓴다.</summary>
    public static class WriteDecoder
    {
        /// <summary>
        /// <paramref name="device"/>의 <paramref name="start"/>부터 쓴 값을 풀어, 쓴 범위와 겹치는 항목만 블록·항목 순서로 돌려준다.
        /// 워드 단위 쓰기는 <paramref name="words"/>, 비트 단위 쓰기는 <paramref name="bits"/>를 준다.
        /// 비트 장치에 워드 단위로 쓰면 16점이 한 워드이고 앞 점이 아래 비트다(MC 규격).
        /// </summary>
        public static IReadOnlyList<DecodedItem> Decode(TagCatalog catalog, McDevice device, int start, IReadOnlyList<ushort>? words, IReadOnlyList<bool>? bits)
        {
            if (catalog is null) throw new ArgumentNullException(nameof(catalog));
            var result = new List<DecodedItem>();
            var wordUnit = words != null && words.Count > 0;
            if (!wordUnit && (bits is null || bits.Count == 0)) return result;

            foreach (var block in catalog.Blocks.Where(b => b.Device == device))
            {
                if (block.IsBitDevice)
                {
                    // 비트 장치: 점 단위로 맞춘다. 워드 단위 쓰기면 데이터 위치도 워드로 돌려준다.
                    var points = wordUnit ? UnpackBits(words!, words!.Count * 16) : bits!.ToArray();
                    foreach (var item in block.Items)
                    {
                        var itemStart = block.HeadDevice + item.Offset;
                        if (!Overlap(start, points.Length, itemStart, item.Points, out var from, out var length)) continue;
                        string? value = null;
                        if (from == itemStart - start && length == item.Points)
                        {
                            var slice = points.Skip(from).Take(length).ToArray();
                            value = Safe(() => item.Representation == ItemRepresentation.BIT
                                ? ItemCodec.DecodeBits(slice)
                                : ItemCodec.Decode(item.Representation, PackBits(slice), item.Multiplier));
                        }

                        result.Add(wordUnit
                            ? new DecodedItem(block, item, value, from / 16, (from + length + 15) / 16 - from / 16)
                            : new DecodedItem(block, item, value, from, length));
                    }

                    continue;
                }

                if (!wordUnit) continue;
                foreach (var item in block.Items)
                {
                    if (item.IsWordBit)
                    {
                        var firstWord = block.HeadDevice + item.FirstBit / 16;
                        var wordCount = block.HeadDevice + item.End - firstWord;
                        if (!Overlap(start, words!.Count, firstWord, wordCount, out var from, out var length)) continue;
                        string? value = null;
                        if (from == firstWord - start && length == wordCount)
                        {
                            var slice = words.Skip(from).Take(length).ToArray();
                            var itemBits = new bool[item.Points];
                            for (var i = 0; i < itemBits.Length; i++)
                            {
                                var bit = item.FirstBit % 16 + i;
                                itemBits[i] = ((slice[bit / 16] >> (bit % 16)) & 1) != 0;
                            }

                            value = Safe(() => item.Representation == ItemRepresentation.BIT
                                ? ItemCodec.DecodeBits(itemBits)
                                : ItemCodec.Decode(item.Representation, PackBits(itemBits), item.Multiplier));
                        }

                        result.Add(new DecodedItem(block, item, value, from, length));
                    }
                    else
                    {
                        var itemStart = block.HeadDevice + item.Offset;
                        if (!Overlap(start, words!.Count, itemStart, item.Points, out var from, out var length)) continue;
                        string? value = null;
                        if (from == itemStart - start && length == item.Points)
                        {
                            var slice = words.Skip(from).Take(length).ToArray();
                            value = Safe(() => ItemCodec.Decode(item.Representation, slice, item.Multiplier));
                        }

                        result.Add(new DecodedItem(block, item, value, from, length));
                    }
                }
            }

            return result;
        }

        /// <summary>쓴 구간 [start, start+count)와 항목 구간이 겹치면 쓴 데이터 안의 시작과 길이.</summary>
        private static bool Overlap(int start, int count, int itemStart, int itemCount, out int from, out int length)
        {
            var begin = Math.Max(start, itemStart);
            var end = Math.Min(start + count, itemStart + itemCount);
            from = begin - start;
            length = end - begin;
            return length > 0;
        }

        private static string Safe(Func<string> decode)
        {
            try
            {
                return decode();
            }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is OverflowException)
            {
                return "! " + ex.Message;
            }
        }

        private static ushort[] PackBits(IReadOnlyList<bool> bits)
        {
            var words = new ushort[(bits.Count + 15) / 16];
            for (var i = 0; i < bits.Count; i++)
                if (bits[i]) words[i / 16] |= (ushort)(1 << (i % 16));
            return words;
        }

        private static bool[] UnpackBits(IReadOnlyList<ushort> words, int count)
        {
            var bits = new bool[count];
            for (var i = 0; i < count; i++) bits[i] = ((words[i / 16] >> (i % 16)) & 1) != 0;
            return bits;
        }
    }
}
