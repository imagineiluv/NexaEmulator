using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using NexaEmulator.Configuration;
using NexaEmulator.Secs;
using NexaEmulator.Tags;
using NexaEmulator.Workflows;

namespace NexaEmulator.Runtime
{
    /// <summary>설정의 SECS 연결 하나와, 띄운 결과.</summary>
    public sealed class SecsRuntime
    {
        internal SecsRuntime(SecsLinkSettings settings, SecsLink? link, string? error, IReadOnlyList<string>? warnings = null)
        {
            Settings = settings;
            Link = link;
            Error = error;
            Warnings = warnings ?? new string[0];
        }

        public SecsLinkSettings Settings { get; }

        /// <summary>띄우지 못했으면 null(<see cref="Error"/>에 이유).</summary>
        public SecsLink? Link { get; }

        public string? Error { get; }

        /// <summary>띄웠지만 알릴 것(SMD에 고칠 곳이 있다, 기록 파일을 쓰지 못한다).</summary>
        public IReadOnlyList<string> Warnings { get; }

        public string Name => Settings.Name.Trim();

        public override string ToString() => Name;
    }

    /// <summary>설정의 장치 하나와, 그 장치를 띄운 결과.</summary>
    public sealed class DeviceRuntime
    {
        internal DeviceRuntime(DeviceSettings settings, PlcDevice? device, WorkflowEngine? engine, string? error, WriteReport? initValues = null, WriteReport? snapshot = null)
        {
            Settings = settings;
            Device = device;
            Engine = engine;
            Error = error;
            InitValues = initValues ?? WriteReport.None;
            Snapshot = snapshot ?? WriteReport.None;
        }

        public DeviceSettings Settings { get; }

        /// <summary>띄우지 못했으면 null(<see cref="Error"/>에 이유).</summary>
        public PlcDevice? Device { get; }

        public WorkflowEngine? Engine { get; }

        public string? Error { get; }

        /// <summary>띄울 때 쓴 IOConfig 초기값(<see cref="DeviceSettings.WriteInitValues"/>가 꺼져 있으면 비어 있다).</summary>
        public WriteReport InitValues { get; }

        /// <summary>띄울 때 불러온 메모리 상태 파일(<see cref="DeviceSettings.SnapshotFile"/>가 없으면 비어 있다).</summary>
        public WriteReport Snapshot { get; }

        public string Name => Settings.Name;

        public override string ToString() => Name;
    }

    /// <summary>설정 파일의 모든 장치를 띄우고 워크플로우 엔진을 시작한다. 한 장치가 실패해도 나머지는 띄운다.</summary>
    public sealed class EmulatorHost : IAsyncDisposable
    {
        /// <summary>끝낼 때 돌고 있는 워크플로우 실행이 멈추기를 기다리는 시간(장치마다).</summary>
        public static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(3);

        private int _disposed;

        private EmulatorHost(EmulatorSettings settings, IReadOnlyList<DeviceRuntime> devices)
        {
            Settings = settings;
            Devices = devices;
        }

        public EmulatorSettings Settings { get; }

        public IReadOnlyList<DeviceRuntime> Devices { get; }

        /// <summary>설정의 <c>secs:</c> 연결. 띄우지 않기로 했으면(화면) 비어 있다.</summary>
        public IReadOnlyList<SecsRuntime> Secs { get; private set; } = new SecsRuntime[0];

        /// <summary>원격 제어 서버(설정의 remote가 켜져 있고 포트를 열었으면). 못 열었으면 null이고 <see cref="RemoteError"/>에 이유.</summary>
        public RemoteControlServer? Remote { get; private set; }

        /// <summary>원격 제어를 켜려 했는데 못 켰을 때 이유.</summary>
        public string? RemoteError { get; private set; }

        /// <summary>
        /// 장치를 차례로 띄운다. 장치 하나의 실패는 그 장치의 <see cref="DeviceRuntime.Error"/>에 담고 나머지를 띄운다.
        /// 그래도 예외가 나가면(설정이 비었거나 하는 등) 이미 띄운 장치를 모두 닫은 뒤 던진다. 포트가 열린 채 남지 않는다.
        /// </summary>
        /// <param name="beforeSecsStart">
        /// 주면 설정의 <c>secs:</c> 연결도 띄우고, 연결마다 시작하기 전에 부른다(사건을 놓치지 않게 여기서 붙인다).
        /// 없으면 SECS 연결은 띄우지 않는다(화면에서는 SECS 창을 쓴다).
        /// </param>
        public static async Task<EmulatorHost> StartAsync(EmulatorSettings settings, Action<WorkflowEngine>? beforeStart = null, Action<SecsLink>? beforeSecsStart = null)
        {
            if (settings is null) throw new ArgumentNullException(nameof(settings));
            var devices = new List<DeviceRuntime>();
            try
            {
                foreach (var deviceSettings in settings.Devices)
                    devices.Add(await StartDeviceAsync(settings, deviceSettings, beforeStart).ConfigureAwait(false));
            }
            catch (Exception)
            {
                try
                {
                    await new EmulatorHost(settings, devices).DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception closeError)
                {
                    EmulatorLog.HandlerFailed("시작 실패 뒤 장치 닫기", closeError);
                }

                throw;
            }

            var host = new EmulatorHost(settings, devices);
            if (beforeSecsStart != null && settings.Secs is { Count: > 0 } secs)
                host.Secs = secs.Select(s => StartSecs(settings, s, beforeSecsStart)).ToList();
            if (settings.Remote is RemoteSettings remote && remote.Enabled)
            {
                try
                {
                    host.Remote = RemoteControlServer.Start(host, remote.Port, remote.Token);
                }
                catch (SocketException ex)
                {
                    // 장치는 그대로 돌린다(원격 제어만 못 쓴다).
                    host.RemoteError = "원격 제어 포트 127.0.0.1:" + KoreanText.Object(remote.Port) + " 열지 못했다: " + ex.Message;
                }
            }

            return host;
        }

        /// <summary>
        /// 장치마다 워크플로우 실행을 멈추고(<see cref="StopTimeout"/>까지 기다린다) 장치를 닫는다.
        /// 한 장치에서 예외가 나도 나머지는 닫고, 예외는 모아서 끝에 던진다. 두 번 불러도 된다.
        /// </summary>
        public async ValueTask DisposeAsync()
        {
            if (System.Threading.Interlocked.Exchange(ref _disposed, 1) != 0) return;

            // 원격 요청이 닫는 장치를 건드리지 않게 먼저 닫는다.
            Remote?.Dispose();

            var errors = new List<Exception>();
            foreach (var runtime in Secs)
            {
                try
                {
                    if (runtime.Link != null) await runtime.Link.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    errors.Add(ex);
                }
            }

            // 엔진을 먼저 모두 멈춘다. 장치끼리 기다리는 시간이 쌓이지 않게 함께 기다린다.
            var engines = Devices.Where(d => d.Engine != null).Select(d => d.Engine!).ToList();
            try
            {
                await Task.WhenAll(engines.Select(e => e.StopAsync(StopTimeout))).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }

            foreach (var runtime in Devices)
            {
                try
                {
                    runtime.Engine?.Dispose();
                }
                catch (Exception ex)
                {
                    errors.Add(ex);
                }

                try
                {
                    if (runtime.Device != null) await runtime.Device.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    errors.Add(ex);
                }
            }

            if (errors.Count == 1) throw errors[0];
            if (errors.Count > 1) throw new AggregateException("장치를 닫다가 예외가 " + errors.Count + "개 났다.", errors);
        }

        /// <summary>SECS 연결 하나를 띄운다. SMD를 읽지 못하면 띄우지 않고 이유를 담는다. 포트는 연결이 스스로 열고, 못 열면 상태로 알린다.</summary>
        private static SecsRuntime StartSecs(EmulatorSettings root, SecsLinkSettings settings, Action<SecsLink> beforeStart)
        {
            if (!settings.Enabled) return new SecsRuntime(settings, null, "설정에서 꺼져 있다(enabled: false).");
            var warnings = new List<string>();
            SmdFile smd;
            var smdPath = root.Resolve(settings.SmdFile);
            if (smdPath is null)
            {
                smd = SmdFile.Create();
            }
            else
            {
                try
                {
                    smd = SmdFile.Load(smdPath);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SmdException || ex is System.Xml.XmlException)
                {
                    return new SecsRuntime(settings, null, "SMD를 읽지 못했다(" + smdPath + "): " + ex.Message);
                }

                var toFix = SmdLint.Check(smd).Count(p => !p.IsNote);
                if (toFix > 0) warnings.Add("SMD 정의에 고칠 곳이 " + toFix + "군데 있다(" + smdPath + "). SECS 창의 \"SMD 검사\"로 본다.");
            }

            SecsLogWriter? log = null;
            if (root.Logs?.Enabled != false)
            {
                log = new SecsLogWriter(root.LogFolder(), root.Logs?.KeepDays ?? LogSettings.DefaultKeepDays, settings.Name);
                log.Failed += text => EmulatorLog.Warning("SECS " + settings.Name.Trim(), text);
            }

            var link = new SecsLink(settings, smd, log);
            beforeStart(link);
            link.Start();
            return new SecsRuntime(settings, link, null, warnings);
        }

        private static async Task<DeviceRuntime> StartDeviceAsync(EmulatorSettings root, DeviceSettings settings, Action<WorkflowEngine>? beforeStart)
        {
            if (!settings.Enabled) return new DeviceRuntime(settings, null, null, "설정에서 꺼져 있다(enabled: false).");

            PlcDevice? device = null;
            WorkflowEngine? engine = null;
            try
            {
                var mapPath = root.Resolve(settings.MapFile)!;
                var catalog = TagCatalog.Load(mapPath, root.Resolve(settings.IoConfigFile), settings.IoDriverName);
                if (!IPAddress.TryParse(settings.ListenAddress, out var address))
                    throw new InvalidDataException("받을 주소 '" + settings.ListenAddress + "'가 IP 주소가 아니다.");

                device = new PlcDevice(settings.Name, address, settings.Port, catalog);
                engine = new WorkflowEngine(device, root.Resolve(settings.WorkflowFolder)!) { WatchFolder = true };
                engine.Reload();
                beforeStart?.Invoke(engine);
                // 기록 파일 등이 붙은 뒤, 클라이언트를 받기 전에 쓴다.
                var initValues = settings.WriteInitValues ? Runtime.InitValues.Write(device) : WriteReport.None;
                var snapshot = LoadSnapshot(root, settings, device);
                await device.StartAsync().ConfigureAwait(false);
                engine.Start();
                return new DeviceRuntime(settings, device, engine, null, initValues, snapshot);
            }
            catch (Exception ex)
            {
                // 어떤 예외든(MAP·IOConfig 형식, 포트, beforeStart 처리기 등) 이 장치만 실패로 남기고, 만든 것은 닫는다.
                engine?.Dispose();
                if (device != null)
                {
                    try
                    {
                        await device.DisposeAsync().ConfigureAwait(false);
                    }
                    catch (Exception closeError)
                    {
                        EmulatorLog.HandlerFailed("장치 " + settings.Name + " 닫기(시작 실패 뒤)", closeError);
                    }
                }

                return new DeviceRuntime(settings, null, null, Describe(settings, ex));
            }
        }

        /// <summary>설정의 메모리 상태 파일을 쓴다. 파일을 읽지 못해도 장치는 띄운다(이유는 <see cref="WriteReport.Problems"/>에).</summary>
        private static WriteReport LoadSnapshot(EmulatorSettings root, DeviceSettings settings, PlcDevice device)
        {
            var path = root.Resolve(settings.SnapshotFile);
            if (path is null) return WriteReport.None;
            try
            {
                return MemorySnapshot.Load(path).Apply(device);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is System.Text.Json.JsonException)
            {
                return new WriteReport(Array.Empty<string>(), new[] { "메모리 상태 파일을 읽지 못했다(" + path + "): " + ex.Message });
            }
        }

        private static string Describe(DeviceSettings settings, Exception ex)
        {
            if (ex is SocketException) return "포트 " + KoreanText.Object(settings.Port) + " 열지 못했다: " + ex.Message;
            var expected = ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
                           ex is System.Xml.XmlException || ex is System.Text.Json.JsonException || ex is ArgumentException;
            return expected ? ex.Message : ex.GetType().Name + ": " + ex.Message;
        }
    }
}
