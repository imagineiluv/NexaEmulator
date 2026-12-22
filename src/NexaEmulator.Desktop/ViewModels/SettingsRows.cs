using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using NexaEmulator.Configuration;

namespace NexaEmulator.Desktop.ViewModels
{
    /// <summary>설정 화면에서 고치는 장치 하나. 포트는 글자로 들고 있어서 틀리게 적은 값도 그대로 보인다.</summary>
    public sealed class DeviceEditRow : INotifyPropertyChanged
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
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>사람이 값을 고쳤다(검사를 다시 하고 저장 안 함 표시를 켠다).</summary>
        public event EventHandler? Edited;

        public string Name
        {
            get => _name;
            set
            {
                var old = _name;
                if (!Set(ref _name, value)) return;
                // 워크플로우 폴더가 이름을 따라 지은 기본값이면 이름과 같이 바꾼다.
                if (IsDefaultFolder(_workflowFolder, old)) WorkflowFolder = DefaultFolder(value);
                Raise(nameof(DisplayName));
            }
        }

        public string ListenAddress
        {
            get => _listenAddress;
            set { if (Set(ref _listenAddress, value)) Raise(nameof(Endpoint)); }
        }

        public string PortText
        {
            get => _portText;
            set
            {
                if (!Set(ref _portText, value)) return;
                Raise(nameof(Endpoint));
                Raise(nameof(PortError));
            }
        }

        /// <summary>포트 칸의 형식 오류(칸 옆에 빨갛게 보인다). 괜찮으면 null.</summary>
        public string? PortError => TryGetPort(out _) ? null : "0~65535 사이의 숫자로 적는다.";

        public string MapFile
        {
            get => _mapFile;
            set => Set(ref _mapFile, value);
        }

        public string IoConfigFile
        {
            get => _ioConfigFile;
            set => Set(ref _ioConfigFile, value);
        }

        public string IoDriverName
        {
            get => _ioDriverName;
            set => Set(ref _ioDriverName, value);
        }

        /// <summary>IOConfig 쪽 칸에 적은 것이 있는지.</summary>
        public bool UsesIoConfig => !string.IsNullOrWhiteSpace(_ioConfigFile) || !string.IsNullOrWhiteSpace(_ioDriverName) || _writeInitValues;

        public string WorkflowFolder
        {
            get => _workflowFolder;
            set => Set(ref _workflowFolder, value);
        }

        public bool Enabled
        {
            get => _enabled;
            set { if (Set(ref _enabled, value)) Raise(nameof(IsDisabled)); }
        }

        public bool IsDisabled => !_enabled;

        public bool WriteInitValues
        {
            get => _writeInitValues;
            set => Set(ref _writeInitValues, value);
        }

        public string SnapshotFile
        {
            get => _snapshotFile;
            set => Set(ref _snapshotFile, value);
        }

        public string DisplayName => string.IsNullOrWhiteSpace(_name) ? "(이름 없음)" : _name.Trim();

        public string Endpoint => (_listenAddress ?? string.Empty).Trim() + ":" + (_portText ?? string.Empty).Trim();

        /// <summary>포트 칸이 0~65535의 숫자인지.</summary>
        public bool TryGetPort(out int port) =>
            int.TryParse((_portText ?? string.Empty).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) && port <= 65535;

        /// <summary>검사 결과 중 가장 나쁜 것.</summary>
        public CheckLevel Level => _level;

        public string StatusText =>
            _errors > 0 ? "오류 " + _errors + (_warnings > 0 ? " · 경고 " + _warnings : string.Empty) :
            _warnings > 0 ? "경고 " + _warnings : string.Empty;

        public bool HasStatus => StatusText.Length > 0;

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
            Raise(nameof(Level));
            Raise(nameof(StatusText));
            Raise(nameof(HasStatus));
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

        private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            Raise(name!);
            Edited?.Invoke(this, EventArgs.Empty);
            return true;
        }

        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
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

        public string Glyph => Level switch
        {
            CheckLevel.Error => "",
            CheckLevel.Warning => "",
            CheckLevel.Info => "",
            _ => "",
        };
    }
}
