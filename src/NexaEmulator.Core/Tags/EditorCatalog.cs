using System;
using System.IO;
using NexaEmulator.Configuration;

namespace NexaEmulator.Tags
{
    /// <summary>
    /// 편집할 때 쓰는 태그 목록. 도는 장치가 아니라 설정이 가리키는 MAP(있으면 IOConfig) 파일을 직접 읽으므로
    /// 장치를 띄우지 못했거나 꺼 두어도 이름을 고르고 검사할 수 있다. 파일이 바뀌지 않았으면 읽어 둔 것을 돌려준다.
    /// </summary>
    public sealed class EditorCatalog
    {
        private string? _key;
        private TagCatalog? _catalog;

        /// <summary>마지막으로 읽을 때의 문제. 없으면 null.</summary>
        public string? Error { get; private set; }

        /// <summary>장치 설정의 태그 목록. MAP을 읽지 못하면 null이고 <see cref="Error"/>에 이유.</summary>
        public TagCatalog? Get(EmulatorSettings settings, DeviceSettings device)
        {
            if (settings is null) throw new ArgumentNullException(nameof(settings));
            if (device is null) throw new ArgumentNullException(nameof(device));
            return Get(settings.Resolve(device.MapFile), settings.Resolve(device.IoConfigFile), device.IoDriverName);
        }

        public TagCatalog? Get(string? mapPath, string? ioConfigPath, string? driverName)
        {
            var key = Stamp(mapPath) + "\n" + Stamp(ioConfigPath) + "\n" + driverName;
            if (key == _key) return _catalog;
            _key = key;
            _catalog = null;
            Error = null;
            if (string.IsNullOrWhiteSpace(mapPath))
            {
                Error = "MAP 파일을 정하지 않았다.";
                return null;
            }

            try
            {
                _catalog = TagCatalog.Load(mapPath!, ioConfigPath, driverName);
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                Error = ex.Message;
                if (ioConfigPath is null) return null;
                try
                {
                    // IOConfig만 못 읽었으면 MAP의 이름은 쓸 수 있다.
                    _catalog = TagCatalog.Load(mapPath!, null, null);
                }
                catch (Exception mapError) when (!(mapError is OutOfMemoryException))
                {
                    Error = mapError.Message;
                }
            }

            return _catalog;
        }

        private static string Stamp(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;
            try
            {
                var file = new FileInfo(path!);
                return path + "|" + (file.Exists ? file.LastWriteTimeUtc.Ticks + "|" + file.Length : "없음");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                return path + "|" + ex.GetType().Name;
            }
        }
    }
}
