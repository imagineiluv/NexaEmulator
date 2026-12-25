using System;
using System.IO;
using System.Linq;
using NexaOps.Common;
using NexaOps.Common.Wpf;

namespace NexaSimulator.Desktop
{
    /// <summary>
    /// 프로그램을 띄울 때 하는 일: 기억한 창 배치를 읽고, 명령줄의 연결 설정을 얹고, 창을 만든다.
    /// PLC 장치를 띄우지 않으므로 같은 PC에서 여러 번 띄워 호스트와 장비를 서로 붙일 수 있다.
    /// </summary>
    public static class SimulatorStartup
    {
        /// <summary>SECS 창이 적는 이름인지. 0.4.x의 배치 파일에서 이 이름들만 가져온다.</summary>
        public static bool IsSecsName(string name) =>
            name.StartsWith("secs.", StringComparison.Ordinal) || name.StartsWith("grid.Secs", StringComparison.Ordinal);

        /// <summary>
        /// 창을 만든다(보이지는 않는다). 닫히면 배치를 <paramref name="layoutFile"/>에 적는다(프로그램은 <see cref="StartupOptions.LayoutFile"/>을 준다).
        /// <paramref name="legacyLayoutFile"/>은 SECS 창이 PLC 에뮬레이터 안에 있던 때(0.4.x)의 배치 파일이다.
        /// 이 제품의 배치 파일이 아직 없으면 거기서 SECS 쪽 줄을 가져온다(연결 설정과 칸 너비를 다시 맞추지 않게).
        /// </summary>
        /// <param name="logFolder">주고받은 메시지를 적을 폴더. 비우면 사용자 폴더의 logs.</param>
        /// <param name="scenarioFolder">기억한 폴더가 없을 때 열 시나리오 폴더. 비우면 사용자 폴더의 scenarios.</param>
        public static SecsWindow Open(StartupOptions options, string layoutFile, string? legacyLayoutFile = null, string? logFolder = null, string? scenarioFolder = null)
        {
            if (options is null) throw new ArgumentNullException(nameof(options));
            if (layoutFile is null) throw new ArgumentNullException(nameof(layoutFile));
            var layout = Read(layoutFile) ?? FromLegacy(legacyLayoutFile) ?? new LayoutStore();
            options.ApplyTo(layout);
            var window = new SecsWindow(layout, logFolder, scenarioFolder: scenarioFolder);
            if (options.Profile is not null) window.Title += " · " + options.Profile;
            if (options.SmdPath is not null) window.OpenSmd(options.SmdPath);
            window.Closed += (s, e) => Save(layoutFile, layout);
            if (options.Connect) window.Loaded += (s, e) => window.StartSession();
            return window;
        }

        /// <summary>배치를 파일에 적는다. 쓰지 못하면 알리고 넘어간다(배치를 기억하지 못할 뿐이다).</summary>
        public static void Save(string layoutFile, LayoutStore layout)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(layoutFile))!);
                File.WriteAllText(layoutFile, layout.ToString());
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                AppLog.Warning("창 배치 저장", ex.Message);
            }
        }

        /// <summary>0.4.x 배치 파일의 SECS 쪽 줄. 파일이 없거나 SECS 줄이 없으면 null.</summary>
        private static LayoutStore? FromLegacy(string? legacyLayoutFile)
        {
            if (legacyLayoutFile is null) return null;
            var legacy = Read(legacyLayoutFile);
            if (legacy is null) return null;
            var layout = new LayoutStore();
            foreach (var name in legacy.Names.Where(IsSecsName)) layout[name] = legacy[name];
            return layout.Names.Count == 0 ? null : layout;
        }

        /// <summary>배치 파일을 읽는다. 없거나 못 읽으면 null(처음 배치로 연다).</summary>
        private static LayoutStore? Read(string layoutFile)
        {
            try
            {
                if (File.Exists(layoutFile)) return LayoutStore.Parse(File.ReadAllText(layoutFile));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // 못 읽으면 처음 배치로 연다.
            }

            return null;
        }
    }
}
