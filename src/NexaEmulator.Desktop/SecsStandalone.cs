using System;
using System.IO;
using System.Linq;
using NexaEmulator.Runtime;

namespace NexaEmulator.Desktop
{
    /// <summary>
    /// <c>NexaEmulator.exe --secs [파일.smd]</c>: 메인 창 없이 SECS 시뮬레이터 창만 띄운다. PLC 장치를 띄우지 않으므로
    /// 같은 PC에서 여러 번 띄워 호스트와 장비를 서로 붙일 수 있다.
    /// </summary>
    public static class SecsStandalone
    {
        public const string Switch = "--secs";

        /// <summary>명령줄(프로그램 이름을 뺀 인자)에 <c>--secs</c>가 있는지.</summary>
        public static bool IsRequested(string[] args) =>
            args is not null && args.Any(a => string.Equals(a, Switch, StringComparison.OrdinalIgnoreCase));

        /// <summary><c>--secs</c>와 같이 준 SMD 파일. 없으면 null.</summary>
        public static string? SmdPath(string[] args) =>
            args?.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(a));

        /// <summary>SECS 창이 적는 이름인지. 혼자 뜬 창은 이 이름들만 파일에 적는다.</summary>
        public static bool IsSecsName(string name) =>
            name.StartsWith("secs.", StringComparison.Ordinal) || name.StartsWith("grid.Secs", StringComparison.Ordinal);

        /// <summary>창을 만든다(보이지는 않는다). 닫히면 SECS 쪽 배치만 <paramref name="layoutFile"/>에 적는다.</summary>
        public static SecsWindow Open(string[] args, string layoutFile)
        {
            var layout = Read(layoutFile);
            var window = new SecsWindow(layout);
            var smd = SmdPath(args);
            if (smd is not null) window.OpenSmd(smd);
            window.Closed += (s, e) => Save(layoutFile, layout);
            return window;
        }

        /// <summary>
        /// 파일을 다시 읽어 SECS 쪽 이름만 바꿔서 적는다. 그사이 메인 창이나 다른 SECS 창이 적은 다른 줄은 그대로 둔다.
        /// 쓰지 못하면 알리고 넘어간다(배치를 기억하지 못할 뿐이다).
        /// </summary>
        public static void Save(string layoutFile, LayoutStore window)
        {
            try
            {
                var file = Read(layoutFile);
                foreach (var name in file.Names.Where(IsSecsName)) file[name] = null;
                foreach (var name in window.Names.Where(IsSecsName)) file[name] = window[name];
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(layoutFile))!);
                File.WriteAllText(layoutFile, file.ToString());
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                EmulatorLog.Warning("SECS 창 배치 저장", ex.Message);
            }
        }

        private static LayoutStore Read(string layoutFile)
        {
            try
            {
                if (File.Exists(layoutFile)) return LayoutStore.Parse(File.ReadAllText(layoutFile));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // 못 읽으면 처음 배치로 연다.
            }

            return new LayoutStore();
        }
    }
}
