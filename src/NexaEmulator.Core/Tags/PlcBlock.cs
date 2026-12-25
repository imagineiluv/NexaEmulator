using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NexaLogic.Plc.Simulator;

namespace NexaEmulator.Tags
{
    /// <summary>MAP의 Representation 값. 글자 모양은 <see cref="ItemCodec"/>에 적었다.</summary>
    public enum ItemRepresentation
    {
        /// <summary>부호 없는 정수(1~2워드, 아래 워드 먼저). Multiplier를 곱해 보인다.</summary>
        I,
        /// <summary>부호 있는 정수(1~2워드). Multiplier를 곱해 보인다.</summary>
        SI,
        /// <summary>"정수.소수": 2워드면 워드0.워드1, 1워드면 아래 바이트.위 바이트.</summary>
        DBL,
        /// <summary>DBL과 같고 정수 쪽만 부호 있음.</summary>
        SDBL,
        /// <summary>"가수E±지수"(2워드: 가수, 지수).</summary>
        EXP,
        /// <summary>16진 문자열. 워드마다 4글자, 뒤 워드부터.</summary>
        H,
        /// <summary>ASCII 문자열. 워드마다 2글자, 아래 바이트가 앞 글자.</summary>
        A,
        /// <summary>2진 문자열. 워드마다 16글자, 뒤 워드·높은 비트부터.</summary>
        B,
        /// <summary>비트. 점마다 0 또는 1 한 글자, 앞 점이 앞 글자.</summary>
        BIT,
    }

    /// <summary>블록 안의 항목 하나.</summary>
    /// <remarks>
    /// 워드 장치의 비트 항목은 MAP에 Offset="워드:비트", Points="워드:비트"로 적는다(둘 다 10진).
    /// 이 항목의 시작 비트는 워드×16+비트이고(비트는 16 이상도 된다), 비트 수는 Points의 비트 쪽이다.
    /// </remarks>
    public sealed class PlcItem
    {
        public PlcItem(string name, int offset, int bitOffset, int points, ItemRepresentation representation, double multiplier = 1,
            string? offsetText = null, string? pointsText = null)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("항목 이름이 비어 있다.", nameof(name));
            if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset), offset, "오프셋은 0 이상이어야 한다.");
            if (bitOffset < -1) throw new ArgumentOutOfRangeException(nameof(bitOffset), bitOffset, "비트 위치는 0 이상(없으면 -1)이다.");
            if (points < 1) throw new ArgumentOutOfRangeException(nameof(points), points, "점수는 1 이상이어야 한다.");
            Name = name.Trim();
            Offset = offset;
            BitOffset = bitOffset;
            Points = points;
            Representation = representation;
            Multiplier = multiplier;
            OffsetText = offsetText ?? (bitOffset >= 0 ? offset + ":" + bitOffset : offset.ToString(CultureInfo.InvariantCulture));
            PointsText = pointsText ?? (bitOffset >= 0 ? "0:" + points : points.ToString(CultureInfo.InvariantCulture));
        }

        public string Name { get; }

        /// <summary>워드 장치 블록에서는 블록 머리에서 떨어진 워드 수, 비트 장치 블록에서는 떨어진 점 수.</summary>
        public int Offset { get; }

        /// <summary>워드 장치의 비트 항목("워드:비트")에서 비트 쪽. 그 밖에는 -1.</summary>
        public int BitOffset { get; }

        /// <summary>워드 장치는 워드 수, 비트 장치는 점 수, 워드 장치의 비트 항목은 비트 수.</summary>
        public int Points { get; }

        public ItemRepresentation Representation { get; }

        /// <summary>MAP의 Multiplier. I·SI 값은 이것을 곱한 값으로 보이고, 받은 값은 이것으로 나눠 쓴다.</summary>
        public double Multiplier { get; }

        /// <summary>MAP에 적힌 Offset 글자.</summary>
        public string OffsetText { get; }

        /// <summary>MAP에 적힌 Points 글자.</summary>
        public string PointsText { get; }

        /// <summary>워드 장치의 비트 항목("워드:비트")인지.</summary>
        public bool IsWordBit => BitOffset >= 0;

        /// <summary>워드 장치의 비트 항목이 시작하는 비트(블록 머리 워드의 비트 0부터 센다).</summary>
        public int FirstBit => Offset * 16 + Math.Max(BitOffset, 0);

        /// <summary>블록 머리에서 이 항목이 끝나는 곳(워드 장치면 워드, 비트 장치면 점, 끝은 포함하지 않는다).</summary>
        public int End => IsWordBit ? (FirstBit + Points + 15) / 16 : Offset + Points;

        /// <summary>화면에 보일 표현. 예: I, A×10, EXP×2, I (×0.1).</summary>
        public string RepresentationText =>
            Representation + (Points > 1 ? "×" + Points.ToString(CultureInfo.InvariantCulture) : string.Empty) +
            (Multiplier != 1 ? " (×" + Multiplier.ToString(CultureInfo.InvariantCulture) + ")" : string.Empty);

        public override string ToString() => Name;
    }

    /// <summary>MAP의 블록. 장치 하나의 연속 구간에 이름을 붙인 것.</summary>
    public sealed class PlcBlock
    {
        public PlcBlock(string name, McDevice device, int headDevice, int points, IEnumerable<PlcItem> items, string? note = null)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("블록 이름이 비어 있다.", nameof(name));
            if (!McDeviceInfo.IsSupported(device)) throw new ArgumentOutOfRangeException(nameof(device), device, "지원하지 않는 장치다.");
            if (headDevice < 0) throw new ArgumentOutOfRangeException(nameof(headDevice), headDevice, "장치 번호는 0 이상이어야 한다.");
            if (points < 1) throw new ArgumentOutOfRangeException(nameof(points), points, "점수는 1 이상이어야 한다.");
            Name = name.Trim();
            Device = device;
            HeadDevice = headDevice;
            Points = points;
            Items = (items ?? throw new ArgumentNullException(nameof(items))).ToList();
            Note = note?.Trim() ?? string.Empty;
        }

        public string Name { get; }

        /// <summary>MAP에 적힌 블록 설명(주석, Description 속성). 없으면 빈 글. 태그 찾기가 뜻으로도 찾게 한다.</summary>
        public string Note { get; }

        /// <summary>한 줄에 덧붙일 만큼만 자른 <see cref="Note"/>.</summary>
        internal string BriefNote => Note.Length <= 60 ? Note : Note.Substring(0, 60).TrimEnd() + "...";

        public McDevice Device { get; }

        /// <summary>블록 머리 장치 번호.</summary>
        public int HeadDevice { get; }

        /// <summary>워드 장치에서는 워드 수, 비트 장치에서는 점 수.</summary>
        public int Points { get; }

        public IReadOnlyList<PlcItem> Items { get; }

        public bool IsBitDevice => McDeviceInfo.IsBitDevice(Device);

        /// <summary>사람이 읽는 주소. 예: D1000, B1A0, ZR100.</summary>
        public string Address => DeviceAddress.Format(Device, HeadDevice);

        public PlcItem? FindItem(string name) =>
            Items.FirstOrDefault(i => string.Equals(i.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>항목의 첫 주소. 워드 장치의 비트 항목은 MELSEC 표기(W1A0.A)다. MAP의 Offset은 10진 "워드:비트"다.</summary>
        public string ItemAddress(PlcItem item)
        {
            if (item is null) throw new ArgumentNullException(nameof(item));
            return item.IsWordBit
                ? DeviceAddress.Format(Device, HeadDevice + item.FirstBit / 16) + "." + (item.FirstBit % 16).ToString("X", CultureInfo.InvariantCulture)
                : DeviceAddress.Format(Device, HeadDevice + item.Offset);
        }

        /// <summary>
        /// [<paramref name="start"/>, <paramref name="start"/>+<paramref name="count"/>) 구간이 이 블록과 겹치는지.
        /// 구간 단위는 워드 장치면 워드, 비트 장치면 점이다.
        /// </summary>
        public bool Overlaps(McDevice device, int start, int count)
        {
            if (device != Device || count <= 0) return false;
            var end = (long)start + count;
            var blockEnd = (long)HeadDevice + Points;
            return start < blockEnd && end > HeadDevice;
        }

        /// <summary>시뮬레이터가 알린 쓰기 하나가 이 블록과 겹치는지. 겹침 계산은 모두 이것을 쓴다.</summary>
        public bool Overlaps(McDeviceWrittenEventArgs write)
        {
            if (write is null) throw new ArgumentNullException(nameof(write));
            return Overlaps(write.Device, write.StartNumber, WrittenPoints(write));
        }

        /// <summary>클라이언트 읽기 요청의 블록 하나가 이 블록과 겹치는지.</summary>
        public bool Overlaps(McReadBlock read)
        {
            if (read is null) throw new ArgumentNullException(nameof(read));
            return Overlaps(read.Device, read.StartNumber, PointsOf(read.Device, read.Unit, read.Count));
        }

        /// <summary>쓰기가 덮은 점수. 비트 장치에 워드 단위로 쓰면 워드 하나가 16점이다.</summary>
        public static int WrittenPoints(McDeviceWrittenEventArgs write)
        {
            if (write is null) throw new ArgumentNullException(nameof(write));
            return PointsOf(write.Device, write.Unit, write.Count);
        }

        /// <summary>읽거나 쓴 점수. 비트 장치를 워드 단위로 읽고 쓰면 워드 하나가 16점이다.</summary>
        public static int PointsOf(McDevice device, McAccessUnit unit, int count) =>
            unit == McAccessUnit.Word && McDeviceInfo.IsBitDevice(device) ? count * 16 : count;

        public override string ToString() => Name + " (" + Address + ")";
    }

    /// <summary>장치 주소 표기.</summary>
    public static class DeviceAddress
    {
        /// <summary>
        /// MAP 파일(HeadDevice)에 장치 번호를 16진으로 적는 장치. X, Y, B, W, SB, SW.
        /// M, L, F, D, R, ZR은 10진이다(ZR은 통신에서는 16진이지만 MAP에는 10진으로 적는다).
        /// </summary>
        public static bool UsesHexNumber(McDevice device)
        {
            switch (device)
            {
                case McDevice.X:
                case McDevice.Y:
                case McDevice.B:
                case McDevice.W:
                case McDevice.SB:
                case McDevice.SW:
                    return true;
                default:
                    return false;
            }
        }

        public static string Format(McDevice device, int number) =>
            device + (UsesHexNumber(device)
                ? number.ToString("X", CultureInfo.InvariantCulture)
                : number.ToString(CultureInfo.InvariantCulture));

        /// <summary>
        /// 장치 번호 글자를 장치의 진법으로 읽는다. 글자 전체가 그 진법의 수면 그대로 읽는다.
        /// 아니면 앞에 붙은 장치 이름(D1000의 D)을 떼고 읽는다.
        /// B는 이름 글자 B가 16진 숫자이기도 해서, "B00"·"BA0"은 이름을 떼지 않고 0xB00·0xBA0으로 읽는다.
        /// </summary>
        public static bool TryParseNumber(McDevice device, string? text, out int number)
        {
            number = 0;
            if (text is null) return false;
            var s = text.Trim().TrimStart('*');
            if (TryParseDigits(device, s, out number)) return true;

            var prefix = device.ToString();
            if (!s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || s.Length <= prefix.Length) return false;
            return TryParseDigits(device, s.Substring(prefix.Length).TrimStart('*'), out number);
        }

        /// <summary>
        /// "D2000", "W1001", "B1A0", "ZR100" 같은 주소(장치 이름 + 그 장치 진법의 번호, <see cref="Format"/>이 쓰는 꼴)를 읽는다.
        /// 두 글자 이름(SB, SW, ZR)을 먼저 본다.
        /// </summary>
        public static bool TryParse(string? text, out McDevice device, out int number)
        {
            device = default;
            number = 0;
            var s = text?.Trim() ?? string.Empty;
            foreach (var length in new[] { 2, 1 })
            {
                if (s.Length <= length || !McDeviceInfo.TryParse(s.Substring(0, length), out var candidate)) continue;
                if (!TryParseDigits(candidate, s.Substring(length), out number)) return false;
                device = candidate;
                return true;
            }

            return false;
        }

        private static bool TryParseDigits(McDevice device, string digits, out int number)
        {
            var style = UsesHexNumber(device) ? NumberStyles.AllowHexSpecifier : NumberStyles.None;
            return int.TryParse(digits, style, CultureInfo.InvariantCulture, out number) && number >= 0;
        }
    }
}
