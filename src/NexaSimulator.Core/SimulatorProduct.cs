using System;
using System.IO;
using NexaOps.Common;

namespace NexaSimulator
{
    /// <summary>이 제품(SECS 시뮬레이터)의 이름, 버전 줄, 사용자 폴더.</summary>
    public static class SimulatorProduct
    {
        public const string Name = "NexaSimulator";

        /// <summary>"NexaSimulator 0.5.0 (abc1234)".</summary>
        public static string Line => BuildInfo.ProductLine(Name);

        /// <summary>사용자 폴더(%LOCALAPPDATA%\NexaSimulator). 화면 배치, 기록, 로그 형식을 둔다.</summary>
        public static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name);

        /// <summary>
        /// SECS 창이 PLC 에뮬레이터 안에 있던 때(0.4.x)에 쓰던 폴더(%LOCALAPPDATA%\NexaEmulator).
        /// 그때 만든 로그 형식과 창 배치를 읽기만 한다. 여기에 쓰지 않는다.
        /// </summary>
        public static string LegacyDataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexaEmulator");
    }
}
