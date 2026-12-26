using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using NexaGEM.Abstractions;
using NexaOps.Common;
using GemFormat = NexaGEM.Abstractions.SecsFormat;

namespace NexaSimulator.Secs
{
    /// <summary>SMD 파일을 읽을 수 없거나 값이 형식에 맞지 않을 때.</summary>
    public sealed class SmdException : Exception
    {
        public SmdException(string message, Exception? inner = null)
            : base(message, inner)
        {
        }
    }

    /// <summary>
    /// 편집할 수 있는 XML SMD 파일. 원본 XML을 그대로 들고 고치므로 이 프로그램이 모르는 헤더 항목과 속성, 주석이
    /// 저장해도 남는다.
    /// </summary>
    public sealed class SmdFile
    {
        private readonly XDocument _document;
        private readonly List<SmdMessage> _messages;

        private SmdFile(XDocument document)
        {
            if (document.Root is null) throw new SmdException("빈 XML이다.");
            _document = document;
            _messages = document.Root.Elements().Where(e => e.Element("Header") is not null).Select(e => new SmdMessage(e)).ToList();
        }

        /// <summary>메시지 정의(파일에 적힌 순서).</summary>
        public IReadOnlyList<SmdMessage> Messages => _messages;

        /// <summary>빈 SMD.</summary>
        public static SmdFile Create() => new SmdFile(new XDocument(new XElement("SECSMessage")));

        /// <summary>파일에서 읽는다.</summary>
        public static SmdFile Load(string path)
        {
            // 인코딩은 XML 선언과 BOM을 보고 정한다. 글로 먼저 읽으면 UTF-8이 아닌 파일의 한글이 깨진다.
            using var stream = File.OpenRead(path);
            return Read(() => XDocument.Load(stream));
        }

        /// <summary>XML 글에서 읽는다.</summary>
        public static SmdFile Parse(string xml) => Read(() => XDocument.Parse(xml));

        private static SmdFile Read(Func<XDocument> load)
        {
            try
            {
                var file = new SmdFile(load());
                foreach (var message in file.Messages) message.Validate();
                return file;
            }
            catch (XmlException ex)
            {
                throw new SmdException("XML 형식이 아니다(" + ex.LineNumber + "행 " + ex.LinePosition + "열).", ex);
            }
        }

        /// <summary>UTF-8로 저장한다. 다 쓴 뒤 바꿔치기해서, 쓰다가 실패해도 원래 파일이 남는다.</summary>
        public void Save(string path)
        {
            using var buffer = new MemoryStream();
            using (var writer = XmlWriter.Create(buffer, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) }))
                _document.Save(writer);
            AtomicFile.WriteAllBytes(path, buffer.ToArray());
        }

        /// <summary>XML 글.</summary>
        public string ToXml() => _document.ToString();

        /// <summary>새 메시지를 끝에 넣는다.</summary>
        public SmdMessage Add(string name, byte stream, byte function, bool wait, string direction)
        {
            var element = new XElement("Message",
                new XElement("Header",
                    new XElement("MessageName", name),
                    new XElement("Description", string.Empty),
                    new XElement("Stream", stream),
                    new XElement("Function", function),
                    new XElement("Direction", direction),
                    new XElement("Wait", SmdMessage.Flag(wait)),
                    new XElement("AutoReply", "False"),
                    new XElement("NoLogging", "False")),
                new XElement("DataItem"));
            return Append(element, name);
        }

        /// <summary>다른 메시지를 복사해 끝에 넣는다.</summary>
        public SmdMessage AddCopy(SmdMessage source, string name) => Append(new XElement(source.Element), name);

        private SmdMessage Append(XElement element, string name)
        {
            _document.Root!.Add(element);
            var message = new SmdMessage(element) { Name = name };
            _messages.Add(message);
            return message;
        }

        /// <summary>메시지를 뺀다.</summary>
        public void Remove(SmdMessage message)
        {
            if (_messages.Remove(message)) message.Element.Remove();
        }

        /// <summary>겹치지 않는 이름. 이미 있으면 뒤에 _2, _3을 붙인다.</summary>
        public string UniqueName(string name)
        {
            var used = new HashSet<string>(_messages.Select(m => m.Name), StringComparer.OrdinalIgnoreCase);
            if (!used.Contains(name)) return name;
            for (var n = 2; ; n++)
            {
                if (!used.Contains(name + "_" + n)) return name + "_" + n;
            }
        }
    }

    /// <summary>SMD 메시지 하나. 속성은 원본 XML 헤더를 바로 읽고 쓴다.</summary>
    public sealed class SmdMessage : INotifyPropertyChanged
    {
        /// <summary>방향 값. 호스트가 보냄, 장비가 보냄, 양쪽.</summary>
        public static IReadOnlyList<string> Directions { get; } = new[] { "H->E", "H<-E", "H<->E" };

        internal SmdMessage(XElement element)
        {
            Element = element;
            var root = element.Element("DataItem")?.Elements().FirstOrDefault();
            Body = root is null ? null : new SmdItem(root, null);
        }

        /// <inheritdoc />
        public event PropertyChangedEventHandler? PropertyChanged;

        internal XElement Element { get; }

        /// <summary>메시지 이름. 메시지를 감싼 태그 이름도 같이 바꾼다.</summary>
        public string Name
        {
            get => Header("MessageName");
            set
            {
                var name = (value ?? string.Empty).Trim();
                if (name.Length == 0) throw new SmdException("메시지 이름을 비울 수 없다.");
                SetHeader("MessageName", name);
                Element.Name = XmlConvert.EncodeLocalName(name);
            }
        }

        /// <summary>설명.</summary>
        public string Description { get => Header("Description"); set => SetHeader("Description", value ?? string.Empty); }

        /// <summary>Stream(0~127).</summary>
        public byte Stream { get => Number("Stream", 127); set => SetHeader("Stream", Text(value, 127, "Stream")); }

        /// <summary>Function(0~255).</summary>
        public byte Function { get => Number("Function", 255); set => SetHeader("Function", Text(value, 255, "Function")); }

        /// <summary>방향. <c>H-&gt;E</c>, <c>H&lt;-E</c>, <c>H&lt;-&gt;E</c> 중 하나.</summary>
        public string Direction { get => Header("Direction"); set => SetHeader("Direction", value ?? string.Empty); }

        /// <summary>응답을 기다리는지(W 비트).</summary>
        public bool Wait { get => IsTrue(Header("Wait")); set => SetHeader("Wait", Flag(value)); }

        /// <summary>이 요청을 받으면 자동으로 응답한다는 표시.</summary>
        public bool AutoReply { get => IsTrue(Header("AutoReply")); set => SetHeader("AutoReply", Flag(value)); }

        /// <summary>가장 크게 적을 수 있는 응답 지연(10분).</summary>
        public const int MaxReplyDelayMs = 600000;

        /// <summary>이 요청에는 자동 응답을 이만큼(ms) 늦춘다. 적혀 있지 않으면 0. 이 프로그램이 더한 항목이다.</summary>
        public int ReplyDelayMs
        {
            get => int.TryParse(Header("ReplyDelay"), NumberStyles.None, CultureInfo.InvariantCulture, out var ms) ? Math.Min(ms, MaxReplyDelayMs) : 0;
            set
            {
                if (value < 0 || value > MaxReplyDelayMs) throw new SmdException("응답 지연은 0~" + MaxReplyDelayMs + " 사이의 수(밀리초)여야 한다.");
                // 0이면 항목을 두지 않는다(다른 도구가 만든 SMD를 건드리지 않는다).
                Element.Element("Header")!.SetElementValue("ReplyDelay", value == 0 ? null : value.ToString(CultureInfo.InvariantCulture));
                Changed(nameof(ReplyDelayMs));
            }
        }

        /// <summary>기록에 남기지 않는다는 표시.</summary>
        public bool NoLogging { get => IsTrue(Header("NoLogging")); set => SetHeader("NoLogging", Flag(value)); }

        /// <summary>S1F13 같은 표기.</summary>
        public string SxFy => "S" + Stream + "F" + Function;

        /// <summary>W 비트까지 적은 표기(S1F13 W). 응답 메시지에는 W를 붙이지 않는다.</summary>
        public string SxFyW => SxFy + (Wait && IsPrimary ? " W" : string.Empty);

        /// <summary>요청(홀수 Function)인지.</summary>
        public bool IsPrimary => (Function & 1) == 1;

        /// <summary>본문. 없으면 null.</summary>
        public SmdItem? Body { get; private set; }

        /// <summary>이 역할이 보내는 메시지인지. 방향이 비었거나 알 수 없으면 양쪽 모두로 본다.</summary>
        public bool IsSentBy(EquipmentRole role)
        {
            switch (Direction.Replace(" ", string.Empty))
            {
                case "H->E":
                case "E<-H":
                    return role == EquipmentRole.Host;
                case "H<-E":
                case "E->H":
                    return role == EquipmentRole.Equipment;
                default:
                    return true;
            }
        }

        /// <summary>본문을 새 항목으로 바꾸거나(형식을 준 경우) 없앤다.</summary>
        public SmdItem? SetBody(string? format)
        {
            var holder = Element.Element("DataItem");
            if (holder is null) Element.Add(holder = new XElement("DataItem"));
            holder.RemoveNodes();
            Body = null;
            if (format is not null)
            {
                var element = SmdItem.NewElement(format);
                holder.Add(element);
                Body = new SmdItem(element, null);
            }

            Changed(nameof(Body));
            return Body;
        }

        /// <summary>본문을 글(<c>&lt;L [2] &lt;A "x"&gt; …&gt;</c>)로 적은 것으로 바꾼다. 빈 글이면 본문을 없앤다.</summary>
        public SmdItem? SetBody(Item? body, NamedItem? names = null)
        {
            var holder = Element.Element("DataItem");
            if (holder is null) Element.Add(holder = new XElement("DataItem"));
            holder.RemoveNodes();
            Body = null;
            if (body is not null)
            {
                var element = SmdItem.ElementFor(body, names);
                holder.Add(element);
                Body = new SmdItem(element, null);
            }

            Changed(nameof(Body));
            return Body;
        }

        /// <summary>적힌 값으로 보낼 메시지를 만든다.</summary>
        public SecsMessage ToSecs() => new SecsMessage(Stream, Function, Wait && IsPrimary, Body?.ToItem(sending: true), Name);

        internal void Validate()
        {
            _ = Stream;
            _ = Function;
            Body?.Validate();
        }

        internal static string Flag(bool value) => value ? "True" : "False";

        internal static bool IsTrue(string? text) => string.Equals(text?.Trim(), "True", StringComparison.OrdinalIgnoreCase);

        private static string Text(byte value, byte max, string field)
        {
            if (value > max) throw new SmdException(field + "은 0~" + max + " 사이여야 한다.");
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private byte Number(string field, byte max)
        {
            if (byte.TryParse(Header(field), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value <= max) return value;
            throw new SmdException("메시지 '" + Name + "'의 " + field + " 값 '" + Header(field) + "'이 0~" + max + " 사이의 숫자가 아니다.");
        }

        private string Header(string field) => Element.Element("Header")!.Element(field)?.Value.Trim() ?? string.Empty;

        private void SetHeader(string field, string value)
        {
            Element.Element("Header")!.SetElementValue(field, value);
            Changed(field == "MessageName" ? nameof(Name) : field);
            if (field == "Stream" || field == "Function") Changed(nameof(SxFy));
        }

        private void Changed(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }

    /// <summary>본문 항목 하나(L, A, U4 등). <c>X</c>는 형식이 정해지지 않은 항목이다.</summary>
    public sealed class SmdItem : INotifyPropertyChanged
    {
        /// <summary>고를 수 있는 형식 태그.</summary>
        public static IReadOnlyList<string> Formats { get; } =
            new[] { "L", "A", "B", "BOOLEAN", "U1", "U2", "U4", "U8", "I1", "I2", "I4", "I8", "F4", "F8", "J", "X" };

        private const int MaxDepth = 64;

        private readonly XElement _element;

        // 값을 적힌 글자 그대로 보낼지(자리표시를 바꾸지 않을지).
        private bool _literal;

        internal SmdItem(XElement element, SmdItem? parent, int depth = 0)
        {
            if (depth > MaxDepth) throw new SmdException("항목이 " + MaxDepth + "단계보다 깊게 들어 있다.");
            _element = element;
            Parent = parent;
            if (Format == "L")
            {
                foreach (var child in element.Elements()) Children.Add(new SmdItem(child, this, depth + 1));
            }
        }

        /// <inheritdoc />
        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>이 항목이 든 리스트. 맨 위면 null.</summary>
        public SmdItem? Parent { get; }

        /// <summary>리스트의 항목들.</summary>
        public ObservableCollection<SmdItem> Children { get; } = new ObservableCollection<SmdItem>();

        /// <summary>리스트인지.</summary>
        public bool IsList => Format == "L";

        /// <summary>형식 태그.</summary>
        public string Format
        {
            get
            {
                var tag = _element.Name.LocalName.ToUpperInvariant();
                return tag == "BOOL" ? "BOOLEAN" : tag;
            }

            set
            {
                if (value == Format) return;
                if (!Formats.Contains(value)) throw new SmdException("모르는 형식 '" + value + "'이다.");
                var wasList = Format == "L";
                _element.Name = value;
                if (wasList || value == "L")
                {
                    _element.RemoveNodes();
                    Children.Clear();
                    Count = value == "L" ? 0 : 1;
                }

                Changed(nameof(Format));
                Changed(nameof(IsList));
            }
        }

        /// <summary>항목 이름.</summary>
        public string Name { get => Attribute("ItemName"); set => Set("ItemName", (value ?? string.Empty).Trim(), nameof(Name)); }

        /// <summary>개수(글자면 길이, 리스트면 항목 수). 적혀 있지 않으면 null.</summary>
        public int? Count
        {
            get => int.TryParse(Attribute("Count"), NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count : (int?)null;
            set => Set("Count", value?.ToString(CultureInfo.InvariantCulture), nameof(Count));
        }

        /// <summary>개수가 고정인지. 적혀 있지 않으면 고정이 아닌 것으로 본다.</summary>
        public bool Fixed { get => SmdMessage.IsTrue(Attribute("Fixed")); set => Set("Fixed", SmdMessage.Flag(value), nameof(Fixed)); }

        /// <summary>
        /// 항목이 되풀이되는 가변 리스트인지. 받은 항목 수를 보지 않고 첫 항목의 모양과만 견준다. 고정을 끈 리스트에 항목이 하나뿐이면 저절로 그렇고,
        /// 둘 이상이면 <c>Repeat="True"</c>가 적혀 있을 때만 그렇다(이 프로그램이 더한 속성. 다른 도구의 파일에는 없다).
        /// </summary>
        public bool Repeats
        {
            get => IsList && !Fixed && (Children.Count <= 1 || SmdMessage.IsTrue(Attribute("Repeat")));
            set => Set("Repeat", value ? "True" : null, nameof(Repeats));
        }

        /// <summary>값. 숫자가 여럿이면 빈칸으로 나눈다. 리스트는 값이 없다.</summary>
        public string Value
        {
            get => Format == "L" ? string.Empty : IsText ? _element.Value : _element.Value.Trim();
            set
            {
                if (Format == "L") return;
                _literal = false;
                _element.Value = value ?? string.Empty;
                Changed(nameof(Value));
            }
        }

        /// <summary>값을 적되, 자리표시처럼 생긴 글자가 있어도 그대로 보내게 한다. 상대에게서 받은 값에 쓴다.</summary>
        internal void SetLiteral(string value)
        {
            Value = value;
            _literal = true;
        }

        /// <summary>트리에 보일 한 줄.</summary>
        public string Label
        {
            get
            {
                var name = Name.Length == 0 ? string.Empty : "  " + Name;
                if (Format == "L") return "L [" + Children.Count + (Fixed ? string.Empty : ", 가변") + "]" + name;
                return Format + name + " = " + (IsText ? "\"" + Value + "\"" : Value);
            }
        }

        /// <summary>SECS 형식. X면 null.</summary>
        public GemFormat? SecsFormat => Format == "X" ? (GemFormat?)null : SmlText.FormatOf(Format);

        private bool IsText => Format == "A" || Format == "J";

        /// <summary>리스트 끝에 항목을 넣는다.</summary>
        public SmdItem Add(string format) => Insert(NewElement(format), Children.Count);

        /// <summary>이 항목을 바로 뒤에 하나 더 만든다.</summary>
        public SmdItem Duplicate()
        {
            if (Parent is null) throw new SmdException("맨 위 항목은 복제할 수 없다.");
            return Parent.Insert(new XElement(_element), Parent.Children.IndexOf(this) + 1);
        }

        /// <summary>리스트에서 항목을 뺀다.</summary>
        public void Remove(SmdItem child)
        {
            if (!Children.Remove(child)) return;
            child._element.Remove();
            Count = Children.Count;
        }

        /// <summary>리스트 안에서 항목을 한 칸 위(-1)나 아래(+1)로 옮긴다. 끝이면 그대로 둔다.</summary>
        public bool Move(SmdItem child, int step)
        {
            var from = Children.IndexOf(child);
            var to = from + step;
            if (from < 0 || to < 0 || to >= Children.Count || step == 0) return false;
            child._element.Remove();
            if (to == 0) _element.AddFirst(child._element);
            else Children[to > from ? to : to - 1]._element.AddAfterSelf(child._element);
            Children.Move(from, to);
            Changed(nameof(Children));
            return true;
        }

        /// <summary>값에 자리표시(<c>{now}</c>, <c>{seq}</c>)가 있는지.</summary>
        public bool HasPlaceholder => Format != "L" && !_literal && SmdValues.HasPlaceholder(_element.Value);

        /// <summary>
        /// 적힌 값으로 SECS 항목을 만든다. 자리표시는 값으로 바꾼다. <paramref name="sending"/>이 참이면 <c>{seq}</c>의 번호를 쓰고 넘기고,
        /// 거짓이면 다음에 나올 번호를 보기만 한다(미리 보기, 값 확인).
        /// </summary>
        public Item ToItem(bool sending = false)
        {
            if (Format == "L") return Item.L(Children.Select(c => c.ToItem(sending)).ToList());
            var format = SecsFormat ?? GemFormat.ASCII;
            try
            {
                var text = _literal ? Value : SmdValues.Resolve(Value, sending);
                if (text.Length == 0 && format != GemFormat.ASCII && format != GemFormat.JIS8 && Fixed)
                    text = string.Join(" ", Enumerable.Repeat("0", Math.Max(Count ?? 1, 0)));
                return SmlText.Build(format, text);
            }
            catch (Exception ex) when (ex is FormatException || ex is OverflowException)
            {
                throw new SmdException(Path + "의 값 '" + Value + "'은 " + Format + " 형식이 아니다.", ex);
            }
        }

        /// <summary>맨 위부터 이 항목까지의 자리. 이름이 없으면 차례 번호로 적는다.</summary>
        public string Path
        {
            get
            {
                var own = Name.Length > 0 ? Name : Parent is null ? Format : Format + "[" + (Parent.Children.IndexOf(this) + 1) + "]";
                return Parent is null ? own : Parent.Path + "/" + own;
            }
        }

        internal static XElement NewElement(string format) =>
            new XElement(
                format,
                new XAttribute("Count", format == "L" ? 0 : 1),
                new XAttribute("Fixed", format == "A" || format == "J" ? "False" : "True"),
                new XAttribute("ItemName", string.Empty));

        /// <summary>받은 항목과 같은 모양·값의 XML 항목. 이름은 <paramref name="names"/>에서 가져온다.</summary>
        internal static XElement ElementFor(Item item, NamedItem? names)
        {
            var tag = SmlText.TagOf(item.Format);
            var element = new XElement(tag, new XAttribute("ItemName", names?.Name ?? string.Empty));
            if (item.Format == GemFormat.List)
            {
                element.SetAttributeValue("Count", item.Items.Count);
                element.SetAttributeValue("Fixed", "True");
                for (var i = 0; i < item.Items.Count; i++)
                    element.Add(ElementFor(item.Items[i], names is null || i >= names.Children.Count ? null : names.Children[i]));
            }
            else
            {
                var value = SmlText.ValueOf(item);
                var text = item.Format == GemFormat.ASCII || item.Format == GemFormat.JIS8;
                element.SetAttributeValue("Count", text ? value.Length : SmlText.CountOf(item));
                element.SetAttributeValue("Fixed", text ? "False" : "True");
                element.Value = value;
            }

            return element;
        }

        internal void Validate()
        {
            if (!Formats.Contains(Format)) throw new SmdException("모르는 항목 태그 '" + _element.Name.LocalName + "'이 있다.");
            foreach (var child in Children) child.Validate();
        }

        private SmdItem Insert(XElement element, int index)
        {
            if (Format != "L") throw new SmdException("리스트(L)에만 항목을 넣을 수 있다.");
            if (index == 0) _element.AddFirst(element);
            else Children[index - 1]._element.AddAfterSelf(element);
            var child = new SmdItem(element, this);
            Children.Insert(index, child);
            Count = Children.Count;
            return child;
        }

        private string Attribute(string name) => (string?)_element.Attribute(name) ?? string.Empty;

        private void Set(string attribute, string? value, string property)
        {
            _element.SetAttributeValue(attribute, value);
            Changed(property);
        }

        private void Changed(string property)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Label)));
        }
    }
}
