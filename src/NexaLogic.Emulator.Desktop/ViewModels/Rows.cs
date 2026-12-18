using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using NexaLogic.Emulator.Runtime;
using NexaLogic.Emulator.Tags;
using NexaLogic.Emulator.Workflows;

namespace NexaLogic.Emulator.Desktop.ViewModels
{
    public abstract class ObservableObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    /// <summary>콤보 상자 항목: 값과 보일 글.</summary>
    public sealed class Choice<T>
    {
        public Choice(T value, string text)
        {
            Value = value;
            Text = text;
        }

        public T Value { get; }

        public string Text { get; }

        public override string ToString() => Text;
    }

    public sealed class DeviceRow : ObservableObject
    {
        private string _status = string.Empty;

        public DeviceRow(DeviceRuntime runtime)
        {
            Runtime = runtime;
            Refresh();
        }

        public DeviceRuntime Runtime { get; }

        public string Name => Runtime.Name;

        public string Status
        {
            get => _status;
            private set => Set(ref _status, value);
        }

        public void Refresh()
        {
            var device = Runtime.Device;
            if (device is null)
            {
                Status = "시작 못 함: " + Runtime.Error;
                return;
            }

            var endpoint = device.LocalEndPoint;
            Status = (device.IsListening ? "받는 중 " : "끊음 ") + (endpoint is null ? string.Empty : endpoint.Address + ":" + endpoint.Port) +
                     " · 클라이언트 연결 " + device.ConnectedClientCount + "개";
        }
    }

    public sealed class WorkflowRow : ObservableObject
    {
        private string _state;
        private Brush _stateBrush;

        public WorkflowRow(WorkflowEntry entry)
        {
            Entry = entry;
            if (!entry.IsRunnable)
            {
                _state = "오류: " + string.Join(" / ", entry.Errors);
                _stateBrush = Brushes.DarkRed;
            }
            else if (entry.Warnings.Count > 0)
            {
                _state = "경고: " + string.Join(" / ", entry.Warnings);
                _stateBrush = Brushes.DarkOrange;
            }
            else
            {
                _state = "대기";
                _stateBrush = Brushes.DimGray;
            }
        }

        public WorkflowEntry Entry { get; }

        public string Name => Entry.Name;

        public string Trigger => Entry.Trigger.Describe();

        public string State
        {
            get => _state;
            set => Set(ref _state, value);
        }

        public Brush StateBrush
        {
            get => _stateBrush;
            set => Set(ref _stateBrush, value);
        }
    }

    public sealed class PropertyRow : ObservableObject
    {
        private string _value;

        public PropertyRow(NodePropertyInfo info, string value)
        {
            Info = info;
            _value = value;
        }

        public NodePropertyInfo Info { get; }

        public string DisplayName => Info.DisplayName + (Info.Required ? " *" : string.Empty);

        public string Value
        {
            get => _value;
            set => Set(ref _value, value);
        }
    }

    public sealed class TagRow : ObservableObject
    {
        private string _value = string.Empty;

        public TagRow(PlcBlock block, PlcItem item, IEnumerable<IoTag> ioTags)
        {
            Block = block;
            Item = item;
            IoNames = string.Join(", ", ioTags.Select(t => t.IoName));
            // 워드 장치의 비트는 MELSEC 표기(W1A0.A)로 보인다. MAP의 Offset은 10진 "워드:비트"다.
            Address = item.IsWordBit
                ? DeviceAddress.Format(block.Device, block.HeadDevice + item.FirstBit / 16) + "." + (item.FirstBit % 16).ToString("X")
                : DeviceAddress.Format(block.Device, block.HeadDevice + item.Offset);
        }

        public PlcBlock Block { get; }

        public PlcItem Item { get; }

        public string IoNames { get; }

        public string BlockName => Block.Name;

        public string ItemName => Item.Name;

        public string Address { get; }

        public string Representation =>
            Item.Representation + (Item.Points > 1 ? "×" + Item.Points : string.Empty) +
            (Item.Multiplier != 1 ? " (×" + Item.Multiplier.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")" : string.Empty);

        public string Value
        {
            get => _value;
            set => Set(ref _value, value);
        }
    }

    public sealed class RunRow
    {
        public RunRow(RunEvent e)
        {
            Time = e.Timestamp.ToString("HH:mm:ss.fff");
            Device = e.DeviceName;
            Workflow = e.WorkflowName;
            RunId = e.RunId;
            Kind = e.Kind switch
            {
                RunEventKind.RunStarted => "실행 시작",
                RunEventKind.NodeStarted => "노드 시작",
                RunEventKind.NodeFinished => "노드 끝",
                RunEventKind.RunFinished => "실행 끝",
                _ => "알림",
            };
            Node = e.NodeId ?? string.Empty;
            Status = e.Status ?? string.Empty;
            Message = e.Message;
        }

        public string Time { get; }

        public string Device { get; }

        public string Workflow { get; }

        public int RunId { get; }

        public string Kind { get; }

        public string Node { get; }

        public string Status { get; }

        public string Message { get; }
    }
}
