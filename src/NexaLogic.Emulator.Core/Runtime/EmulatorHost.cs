using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using NexaLogic.Emulator.Configuration;
using NexaLogic.Emulator.Tags;
using NexaLogic.Emulator.Workflows;

namespace NexaLogic.Emulator.Runtime
{
    /// <summary>설정의 장치 하나와, 그 장치를 띄운 결과.</summary>
    public sealed class DeviceRuntime
    {
        internal DeviceRuntime(DeviceSettings settings, PlcDevice? device, WorkflowEngine? engine, string? error)
        {
            Settings = settings;
            Device = device;
            Engine = engine;
            Error = error;
        }

        public DeviceSettings Settings { get; }

        /// <summary>띄우지 못했으면 null(<see cref="Error"/>에 이유).</summary>
        public PlcDevice? Device { get; }

        public WorkflowEngine? Engine { get; }

        public string? Error { get; }

        public string Name => Settings.Name;

        public override string ToString() => Name;
    }

    /// <summary>설정 파일의 모든 장치를 띄우고 워크플로우 엔진을 시작한다. 한 장치가 실패해도 나머지는 띄운다.</summary>
    public sealed class EmulatorHost : IAsyncDisposable
    {
        private EmulatorHost(EmulatorSettings settings, IReadOnlyList<DeviceRuntime> devices)
        {
            Settings = settings;
            Devices = devices;
        }

        public EmulatorSettings Settings { get; }

        public IReadOnlyList<DeviceRuntime> Devices { get; }

        public static async Task<EmulatorHost> StartAsync(EmulatorSettings settings, Action<WorkflowEngine>? beforeStart = null)
        {
            if (settings is null) throw new ArgumentNullException(nameof(settings));
            var devices = new List<DeviceRuntime>();
            foreach (var deviceSettings in settings.Devices)
                devices.Add(await StartDeviceAsync(settings, deviceSettings, beforeStart).ConfigureAwait(false));
            return new EmulatorHost(settings, devices);
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var runtime in Devices)
            {
                runtime.Engine?.Dispose();
                if (runtime.Device != null) await runtime.Device.DisposeAsync().ConfigureAwait(false);
            }
        }

        private static async Task<DeviceRuntime> StartDeviceAsync(EmulatorSettings root, DeviceSettings settings, Action<WorkflowEngine>? beforeStart)
        {
            if (!settings.Enabled) return new DeviceRuntime(settings, null, null, "설정에서 꺼져 있다(enabled: false).");

            PlcDevice? device = null;
            try
            {
                var mapPath = root.Resolve(settings.MapFile)!;
                var catalog = TagCatalog.Load(mapPath, root.Resolve(settings.IoConfigFile), settings.IoDriverName);
                if (!IPAddress.TryParse(settings.ListenAddress, out var address))
                    throw new InvalidDataException("받을 주소 '" + settings.ListenAddress + "'가 IP 주소가 아니다.");

                device = new PlcDevice(settings.Name, address, settings.Port, catalog);
                var engine = new WorkflowEngine(device, root.Resolve(settings.WorkflowFolder)!);
                engine.Reload();
                beforeStart?.Invoke(engine);
                await device.StartAsync().ConfigureAwait(false);
                engine.Start();
                return new DeviceRuntime(settings, device, engine, null);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
                                       ex is System.Xml.XmlException || ex is System.Text.Json.JsonException || ex is SocketException ||
                                       ex is ArgumentException)
            {
                if (device != null) await device.DisposeAsync().ConfigureAwait(false);
                var message = ex is SocketException ? "포트 " + settings.Port + "를 열지 못했다: " + ex.Message : ex.Message;
                return new DeviceRuntime(settings, null, null, message);
            }
        }
    }
}
