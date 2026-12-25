using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using NexaEmulator.Configuration;
using NexaFramework.Design;
using NexaFramework.Design.ViewModels;

namespace NexaEmulator.Desktop.ViewModels
{
    /// <summary>설정 화면에서 고치는 장치 하나. 포트는 글자로 들고 있어서 틀리게 적은 값도 그대로 보인다.</summary>
    public sealed class DeviceEditRow : ViewModelBase
    {
        private string _name;
        private string _listenAddress;
        private string _portText;
        private string _mapFile;
        private string _ioConfigFile;
        private string _ioDriverName;
        private string _workflowFolder;
        private bool _enabled;
        private bool _writeInitValues;
        private string _snapshotFile;
        private CheckLevel _level = CheckLevel.Ok;
        private int _errors;
        private int _warnings;

        public DeviceEditRow(DeviceSettings device)
        {
            _name = device.Name ?? string.Empty;
            _listenAddress = device.ListenAddress ?? string.Empty;
            _portText = device.Port.ToString(CultureInfo.InvariantCulture);
            _mapFile = device.MapFile ?? string.Empty;
            _ioConfigFile = device.IoConfigFile ?? string.Empty;
            _ioDriverName = device.IoDriverName ?? string.Empty;
            _workflowFolder = device.WorkflowFolder ?? string.Empty;
            _enabled = device.Enabled;
            _writeInitValues = device.WriteInitValues;
            _snapshotFile = device.SnapshotFile ?? string.Empty;
            Rule(nameof(PortText), () => PortError);
        }

        /// <summary>사람이 값을 고쳤다(검사를 다시 하고 저장 안 함 표시를 켠다).</summary>
        public event EventHandler? Edited;

        public string Name
        {
            get => _name;
            set
            {
                var old = _name;
                if (!Edit(ref _name, value)) return;
                // 워크플로우 폴더가 이름을 따라 지은 기본값이면 이름과 같이 바꾼다.
                if (IsDefaultFolder(_workflowFolder, old)) WorkflowFolder = DefaultFolder(value);
                OnPropertyChanged(nameof(DisplayName));
            }
        }

        public string ListenAddress
        {
            get => _listenAddress;
            set { if (Edit(ref _listenAddress, value)) OnPropertyChanged(nameof(Endpoint)); }
        }

        public string PortText
        {
            get => _portText;
            set
            {
                if (!Edit(ref _portText, value)) return;
                OnPropertyChanged(nameof(Endpoint));
            }
        }

        /// <summary>포트 칸의 형식 오류. <see cref="PortText"/>의 규칙이라 칸 아래에 빨갛게 보인다. 괜찮으면 null.</summary>
        public string? PortError => TryGetPort(out _) ? null : "0~65535 사이 숫자만 가능.";

        public string MapFile
        {
            get => _mapFile;
            set => Edit(ref _mapFile, value);
        }

        public string IoConfigFile
        {
            get => _ioConfigFile;
            set => Edit(ref _ioConfigFile, value);
        }

        public string IoDriverName
        {
            get => _ioDriverName;
            set => Edit(ref _ioDriverName, value);
        }

        /// <summary>IOConfig 쪽 칸에 적은 것이 있는지.</summary>
        public bool UsesIoConfig => !string.IsNullOrWhiteSpace(_ioConfigFile) || !string.IsNullOrWhiteSpace(_ioDriverName) || _writeInitValues;

        public string WorkflowFolder
        {
            get => _workflowFolder;
            set => Edit(ref _workflowFolder, value);
        }

        public bool Enabled
        {
            get => _enabled;
            set { if (Edit(ref _enabled, value)) RaiseState(); }
        }

        public bool IsDisabled => !_enabled;

        public bool WriteInitValues
        {
            get => _writeInitValues;
            set => Edit(ref _writeInitValues, value);
        }

        public string SnapshotFile
        {
            get => _snapshotFile;
            set => Edit(ref _snapshotFile, value);
        }

        public string DisplayName => string.IsNullOrWhiteSpace(_name) ? "(이름 없음)" : _name.Trim();

        public string Endpoint => (_listenAddress ?? string.Empty).Trim() + ":" + (_portText ?? string.Empty).Trim();

        /// <summary>포트 칸이 0~65535의 숫자인지.</summary>
        public bool TryGetPort(out int port) =>
            int.TryParse((_portText ?? string.Empty).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) && port <= 65535;

        /// <summary>장치 목록의 상태. 꺼 둔 장치는 오류가 있어도 띄울 때 걸리지 않으므로 색은 회색으로 두고 글로만 알린다.</summary>
        public string StateText
        {
            get
            {
                var found = _errors > 0 ? "오류 " + _errors : _warnings > 0 ? "경고 " + _warnings : null;
                return IsDisabled ? (found is null ? "꺼짐" : "꺼짐, " + found) : found ?? "정상";
            }
        }

        public VisualTone Tone => IsDisabled ? VisualTone.Neutral : FindingRow.ToneOf(_level);

        public ObservableCollection<FindingRow> Findings { get; } = new ObservableCollection<FindingRow>();

        /// <summary>IOConfig에서 읽은 드라이버 이름(고르는 목록).</summary>
        public ObservableCollection<string> DriverNames { get; } = new ObservableCollection<string>();

        public void SetFindings(IEnumerable<FindingRow> findings)
        {
            Findings.Clear();
            foreach (var finding in findings.OrderByDescending(f => f.Level)) Findings.Add(finding);
            _errors = Findings.Count(f => f.Level == CheckLevel.Error);
            _warnings = Findings.Count(f => f.Level == CheckLevel.Warning);
            _level = Findings.Count == 0 ? CheckLevel.Ok : Findings.Max(f => f.Level);
            RaiseState();
        }

        public void SetDriverNames(IEnumerable<string> names)
        {
            var list = names.ToList();
            if (list.SequenceEqual(DriverNames)) return;
            DriverNames.Clear();
            foreach (var name in list) DriverNames.Add(name);
        }

        /// <summary>저장·검사에 쓸 설정. 포트가 숫자가 아니면 0으로 둔다(검사는 따로 알린다).</summary>
        public DeviceSettings ToSettings() => new DeviceSettings
        {
            Name = (_name ?? string.Empty).Trim(),
            ListenAddress = (_listenAddress ?? string.Empty).Trim(),
            Port = TryGetPort(out var port) ? port : 0,
            MapFile = (_mapFile ?? string.Empty).Trim(),
            IoConfigFile = Blank(_ioConfigFile),
            IoDriverName = Blank(_ioDriverName),
            WorkflowFolder = string.IsNullOrWhiteSpace(_workflowFolder) ? "workflows" : _workflowFolder.Trim(),
            Enabled = _enabled,
            WriteInitValues = _writeInitValues,
            SnapshotFile = Blank(_snapshotFile),
        };

        public static string DefaultFolder(string name) => "workflows/" + (string.IsNullOrWhiteSpace(name) ? "PLC" : name.Trim());

        private static bool IsDefaultFolder(string folder, string name) =>
            string.IsNullOrWhiteSpace(folder) ||
            string.Equals(folder.Trim().Replace('\\', '/'), DefaultFolder(name), StringComparison.OrdinalIgnoreCase);

        private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text!.Trim();

        /// <summary>사람이 고친 값을 넣고 <see cref="Edited"/>를 알린다.</summary>
        private bool Edit<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (!Set(ref field, value, name)) return false;
            Edited?.Invoke(this, EventArgs.Empty);
            return true;
        }

        private void RaiseState()
        {
            OnPropertyChanged(nameof(StateText));
            OnPropertyChanged(nameof(Tone));
        }
    }

    /// <summary>검사 결과 한 줄(설정 화면 아래 목록).</summary>
    public sealed class FindingRow
    {
        public FindingRow(CheckLevel level, string message)
        {
            Level = level;
            Message = message;
        }

        public CheckLevel Level { get; }

        public string Message { get; }

        public VisualTone Tone => ToneOf(Level);

        internal static VisualTone ToneOf(CheckLevel level) => level switch
        {
            CheckLevel.Error => VisualTone.Danger,
            CheckLevel.Warning => VisualTone.Warning,
            CheckLevel.Info => VisualTone.Info,
            _ => VisualTone.Success,
        };
    }
}
