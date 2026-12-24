using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using NexaLogic.Plc.Simulator;

namespace NexaEmulator.Tags
{
    /// <summary>MAP 파일을 읽은 결과. 읽지 못한 블록·항목은 <see cref="Warnings"/>에 남기고 건너뛴다.</summary>
    public sealed class MapReadResult
    {
        public MapReadResult(IReadOnlyList<PlcBlock> blocks, IReadOnlyList<string> warnings)
        {
            Blocks = blocks;
            Warnings = warnings;
        }

        public IReadOnlyList<PlcBlock> Blocks { get; }

        public IReadOnlyList<string> Warnings { get; }
    }

    /// <summary>
    /// PLC 드라이버 설정(MAP) XML에서 블록과 항목을 읽는다.
    /// </summary>
    /// <remarks>
    /// <code>
    /// &lt;PLCDriver&gt;
    ///   &lt;ItemGroupCollection&gt;
    ///     &lt;ItemGroup Name="IG_STATUS"&gt;
    ///       &lt;Item Name="RUN" Offset="0:1" Points="0:1" Representation="BIT" /&gt;
    ///     &lt;/ItemGroup&gt;
    ///   &lt;/ItemGroupCollection&gt;
    ///   &lt;BlockMap&gt;
    ///     &lt;Block Name="EQ_STATUS" DeviceCode="W" HeadDevice="1A0" Points="16"&gt;
    ///       &lt;ItemGroup Name="IG_STATUS" /&gt;
    ///     &lt;/Block&gt;
    ///   &lt;/BlockMap&gt;
    /// &lt;/PLCDriver&gt;
    /// </code>
    /// <list type="bullet">
    /// <item>Block은 ItemGroup을 이름으로 가리킨다(여러 개 가능). Block 안에 Item을 바로 적어도 된다. 항목 순서는 적힌 순서다.</item>
    /// <item>HeadDevice는 장치 진법으로 읽는다: W·B·X·Y·SB·SW는 16진, D·M·L·R·ZR 등은 10진.</item>
    /// <item>Offset·Points는 10진이다. 워드 장치의 비트 항목은 "워드:비트"로 적는다(예: 0:10 = 첫 워드의 비트 10, 0:16 = 둘째 워드의 비트 0).</item>
    /// <item>값은 속성이든 자식 요소든 받는다(이름의 대소문자는 가리지 않는다).</item>
    /// <item>클라이언트에서 다르게 읽힐 곳은 경고로 남긴다(예: Points="0:1"인 비트 항목은 클라이언트에서 빈 값으로 읽힌다).</item>
    /// </list>
    /// </remarks>
    public static class PlcMapReader
    {
        public static MapReadResult Load(string path) => Read(XDocument.Load(path, LoadOptions.SetLineInfo));

        public static MapReadResult Parse(string xml) => Read(XDocument.Parse(xml, LoadOptions.SetLineInfo));

        public static MapReadResult Read(XDocument document)
        {
            if (document is null) throw new ArgumentNullException(nameof(document));
            var blocks = new List<PlcBlock>();
            var warnings = new List<string>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var groups = ReadGroups(document, warnings);

            foreach (var element in document.Descendants().Where(e => Is(e, "Block")))
            {
                var deviceText = Value(element, "DeviceCode");
                if (deviceText is null) continue; // 트랜잭션 등에서 블록을 이름으로 가리키는 요소.

                var where = Where(element);
                var name = Value(element, "Name") ?? Value(element, "Key");
                if (string.IsNullOrWhiteSpace(name))
                {
                    warnings.Add(where + "블록 이름(Name)이 없다.");
                    continue;
                }

                if (!McDeviceInfo.TryParse(deviceText.Trim().TrimEnd('*'), out var device))
                {
                    warnings.Add(where + "블록 " + name + ": 장치 코드 '" + deviceText + "'를 모른다.");
                    continue;
                }

                if (!DeviceAddress.TryParseNumber(device, Value(element, "HeadDevice"), out var head))
                {
                    warnings.Add(where + "블록 " + name + ": HeadDevice '" + Value(element, "HeadDevice") + "'를 " +
                                 (DeviceAddress.UsesHexNumber(device) ? "16진" : "10진") + " 장치 번호로 읽지 못했다.");
                    continue;
                }

                var isBitDevice = McDeviceInfo.IsBitDevice(device);
                var items = new List<PlcItem>();
                foreach (var itemElement in ItemsOf(element, name!, groups, warnings))
                {
                    var item = ReadItem(itemElement, name!, isBitDevice, warnings);
                    if (item is null) continue;
                    if (items.Any(i => string.Equals(i.Name, item.Name, StringComparison.OrdinalIgnoreCase)))
                    {
                        warnings.Add(Where(itemElement) + "블록 " + name + ": 항목 " + item.Name + "이 두 번 있다. 뒤의 것은 버린다.");
                        continue;
                    }

                    items.Add(item);
                }

                if (items.Count == 0) warnings.Add(where + "블록 " + name + ": 항목이 없다.");

                var used = items.Count == 0 ? 1 : items.Max(i => i.End);
                var points = used;
                var pointsText = Value(element, "Points");
                if (pointsText != null)
                {
                    if (!int.TryParse(pointsText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out points) || points < 1)
                    {
                        warnings.Add(where + "블록 " + name + ": Points '" + pointsText + "'가 1 이상의 10진 정수가 아니다.");
                        continue;
                    }

                    foreach (var item in items.Where(i => i.End > points))
                        warnings.Add(where + "블록 " + name + ": 항목 " + item.Name + "이 블록 크기(" + points + ")를 넘는다(" + item.End + "까지).");
                }

                if (!names.Add(name!))
                {
                    warnings.Add(where + "블록 " + name + "이 두 번 정의됐다. 뒤의 것은 버린다.");
                    continue;
                }

                blocks.Add(new PlcBlock(name!, device, head, points, items, NoteOf(element)));
            }

            return new MapReadResult(blocks, warnings);
        }

        /// <summary>블록 설명에 넣는 글의 한도(글자).</summary>
        private const int NoteLimit = 200;

        /// <summary>
        /// 블록의 설명: 블록 위에 따로 한 줄로 적은 제목 주석(같은 묶음의 블록들이 함께 받는다), Description·Comment 속성,
        /// 블록 안의 주석, 블록 끝과 같은 줄에 붙인 주석. 클라이언트는 읽지 않고, 태그 찾기가 뜻(한글 설명)으로도 찾게 한다.
        /// </summary>
        private static string NoteOf(XElement block)
        {
            var parts = new List<string>();
            var heading = HeadingOf(block);
            if (heading != null) parts.Add(heading);
            parts.Add(Value(block, "Description") ?? string.Empty);
            parts.Add(Value(block, "Comment") ?? string.Empty);
            parts.AddRange(block.Nodes().OfType<XComment>().Select(c => c.Value));
            if (block.NextNode is XComment after && IsTrailing(after)) parts.Add(after.Value);
            var note = string.Join(" / ", parts.Select(p => p.Trim()).Where(p => p.Length > 0).Distinct());
            return note.Length > NoteLimit ? note.Substring(0, NoteLimit) : note;
        }

        /// <summary>블록 앞으로 거슬러 올라가 처음 만나는, 다른 블록 끝에 붙지 않은 주석(묶음 제목).</summary>
        private static string? HeadingOf(XElement block)
        {
            for (var node = block.PreviousNode; node != null; node = node.PreviousNode)
                if (node is XComment comment && !IsTrailing(comment)) return comment.Value;
            return null;
        }

        /// <summary>바로 앞 요소의 끝과 같은 줄에 붙은 주석인가(그 요소의 설명). 요소가 여러 줄이면 닫는 태그가 놓일 다음 줄까지 본다.</summary>
        private static bool IsTrailing(XComment comment)
        {
            if (!(comment.PreviousNode is XElement element)) return false;
            var line = LineOf(comment);
            if (line == 0) return false;
            var first = LineOf(element);
            var last = element.DescendantNodesAndSelf().Select(LineOf).DefaultIfEmpty(first).Max();
            return line == first || line == last || (last > first && line == last + 1);
        }

        private static int LineOf(XObject node) => node is System.Xml.IXmlLineInfo info && info.HasLineInfo() ? info.LineNumber : 0;

        /// <summary>ItemGroupCollection 아래 항목 묶음 정의(Item을 품은 ItemGroup).</summary>
        private static Dictionary<string, XElement> ReadGroups(XDocument document, List<string> warnings)
        {
            var groups = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
            foreach (var group in document.Descendants().Where(e => Is(e, "ItemGroup") && e.Elements().Any(c => Is(c, "Item"))))
            {
                if (group.Ancestors().Any(a => Is(a, "Block"))) continue; // 블록 안에 바로 적은 묶음은 그 블록에서 읽는다.
                var name = Value(group, "Name");
                if (string.IsNullOrWhiteSpace(name))
                {
                    warnings.Add(Where(group) + "ItemGroup 이름(Name)이 없다.");
                    continue;
                }

                if (groups.ContainsKey(name!.Trim()))
                {
                    warnings.Add(Where(group) + "ItemGroup " + name + "이 두 번 정의됐다. 뒤의 것은 버린다.");
                    continue;
                }

                groups.Add(name.Trim(), group);
            }

            return groups;
        }

        /// <summary>블록이 가진 Item 요소를 적힌 순서대로. ItemGroup 참조는 그 묶음의 Item으로 바꾼다.</summary>
        private static IEnumerable<XElement> ItemsOf(XElement block, string blockName, Dictionary<string, XElement> groups, List<string> warnings)
        {
            foreach (var child in block.Elements())
            {
                if (Is(child, "Item"))
                {
                    yield return child;
                }
                else if (Is(child, "ItemGroup"))
                {
                    if (child.Elements().Any(c => Is(c, "Item")))
                    {
                        foreach (var item in child.Elements().Where(c => Is(c, "Item"))) yield return item;
                        continue;
                    }

                    var name = Value(child, "Name");
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        warnings.Add(Where(child) + "블록 " + blockName + ": ItemGroup 참조에 이름(Name)이 없다.");
                    }
                    else if (!groups.TryGetValue(name!.Trim(), out var group))
                    {
                        warnings.Add(Where(child) + "블록 " + blockName + ": ItemGroup '" + name + "'이 ItemGroupCollection에 없다.");
                    }
                    else
                    {
                        foreach (var item in group.Elements().Where(c => Is(c, "Item"))) yield return item;
                    }
                }
            }
        }

        private static PlcItem? ReadItem(XElement element, string blockName, bool isBitDevice, List<string> warnings)
        {
            var where = Where(element) + "블록 " + blockName + ": ";
            var name = Value(element, "Name") ?? Value(element, "Key");
            if (string.IsNullOrWhiteSpace(name))
            {
                warnings.Add(where + "항목 이름(Name)이 없다.");
                return null;
            }

            var label = where + "항목 " + name!.Trim() + ": ";
            var representationText = Value(element, "Representation");
            var representation = isBitDevice ? ItemRepresentation.BIT : ItemRepresentation.I;
            if (representationText != null && !Enum.TryParse(representationText.Trim(), true, out representation))
            {
                warnings.Add(label + "Representation '" + representationText + "'를 모른다.");
                return null;
            }

            var offsetText = (Value(element, "Offset") ?? "0").Trim();
            if (!TryParsePair(offsetText, out var offset, out var bitOffset))
            {
                warnings.Add(label + "Offset '" + offsetText + "'는 10진 정수나 '워드:비트'(예: 0:10)여야 한다.");
                return null;
            }

            var pointsText = (Value(element, "Points") ?? Value(element, "Size"))?.Trim();
            var points = 1;
            var wordPoints = 1;
            var bitPoints = -1;
            if (pointsText != null && !TryParsePair(pointsText, out wordPoints, out bitPoints))
            {
                warnings.Add(label + "Points '" + pointsText + "'는 10진 정수나 '워드:비트'(예: 0:1)여야 한다.");
                return null;
            }

            if (bitOffset >= 0)
            {
                if (isBitDevice)
                {
                    warnings.Add(label + "비트 장치에는 '워드:비트' Offset을 쓸 수 없다.");
                    return null;
                }

                // 비트 수는 Points의 비트 쪽, 없으면 워드 쪽×16.
                points = bitPoints >= 0 ? bitPoints : wordPoints * 16;
                if (pointsText != null && bitPoints < 0)
                    warnings.Add(label + "'워드:비트' Offset에는 Points도 '워드:비트'로 적어야 한다(MAP 검사 오류).");
                if (representation == ItemRepresentation.BIT && pointsText != null && wordPoints < points)
                {
                    warnings.Add(label + "Points '" + pointsText + "': 클라이언트 PLC 드라이버는 BINARY 통신에서 이 BIT 항목을 앞 " +
                                 wordPoints + "비트만" + (wordPoints == 0 ? "(빈 값으로)" : string.Empty) +
                                 " 읽고, 쓰기는 오류를 낸다. 에뮬레이터는 " + points + "비트를 다 보인다.");
                }
            }
            else
            {
                if (pointsText != null && bitPoints >= 0)
                {
                    warnings.Add(label + "Points '" + pointsText + "'는 '워드:비트' Offset에만 쓴다.");
                    return null;
                }

                points = wordPoints;
                if (pointsText is null && !isBitDevice &&
                    (representation == ItemRepresentation.DBL || representation == ItemRepresentation.SDBL || representation == ItemRepresentation.EXP))
                {
                    points = 2;
                }

                if (isBitDevice && representation != ItemRepresentation.BIT)
                    warnings.Add(label + "비트 장치 항목은 Representation이 BIT여야 한다(MAP 검사 오류).");
                if (!isBitDevice && representation == ItemRepresentation.BIT)
                    warnings.Add(label + "워드 단위 BIT 항목은 클라이언트 PLC 드라이버가 읽기와 쓰기를 다르게 처리한다. 비트는 Offset='워드:비트'로 적는 것이 맞다.");
                if (!isBitDevice) WarnWordPoints(label, representation, points, warnings);
            }

            if (points < 1)
            {
                warnings.Add(label + "Points '" + pointsText + "'가 1 이상이 아니다.");
                return null;
            }

            var multiplier = 1d;
            var multiplierText = Value(element, "Multiplier");
            if (!string.IsNullOrWhiteSpace(multiplierText) &&
                !double.TryParse(multiplierText!.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out multiplier))
            {
                warnings.Add(label + "Multiplier '" + multiplierText + "'는 숫자가 아니다. 1로 둔다.");
                multiplier = 1;
            }

            return new PlcItem(name!, offset, bitOffset, points, representation, multiplier, offsetText, pointsText);
        }

        private static void WarnWordPoints(string label, ItemRepresentation representation, int points, List<string> warnings)
        {
            switch (representation)
            {
                case ItemRepresentation.I:
                case ItemRepresentation.SI:
                    if (points > 2) warnings.Add(label + representation + "는 클라이언트 PLC 드라이버에서 1~2워드만 된다(지금 " + points + ").");
                    break;
                case ItemRepresentation.DBL:
                case ItemRepresentation.SDBL:
                    if (points > 2) warnings.Add(label + representation + "는 1~2워드다(지금 " + points + "). 앞 2워드만 쓴다.");
                    break;
                case ItemRepresentation.EXP:
                    if (points != 2) warnings.Add(label + "EXP는 2워드여야 한다(지금 " + points + ").");
                    break;
            }
        }

        /// <summary>"n" 또는 "w:b"(둘 다 10진, 0 이상). 콜론이 없으면 <paramref name="second"/>는 -1.</summary>
        private static bool TryParsePair(string text, out int first, out int second)
        {
            second = -1;
            var colon = text.IndexOf(':');
            if (colon < 0) return TryParseCount(text, out first);
            return TryParseCount(text.Substring(0, colon), out first) && TryParseCount(text.Substring(colon + 1), out second);
        }

        private static bool TryParseCount(string text, out int value) =>
            int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value) && value <= short.MaxValue;

        private static bool Is(XElement element, string localName) =>
            string.Equals(element.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase);

        /// <summary>같은 이름의 속성, 없으면 바로 아래 자식 요소의 글자. 둘 다 없으면 null.</summary>
        private static string? Value(XElement element, string name)
        {
            var attribute = element.Attributes().FirstOrDefault(a => string.Equals(a.Name.LocalName, name, StringComparison.OrdinalIgnoreCase));
            if (attribute != null) return attribute.Value;
            var child = element.Elements().FirstOrDefault(e => Is(e, name) && !e.HasElements);
            return child?.Value;
        }

        private static string Where(XElement element)
        {
            var info = (System.Xml.IXmlLineInfo)element;
            return info.HasLineInfo() ? "줄 " + info.LineNumber + ": " : string.Empty;
        }
    }
}
