using NexaOps.Common;

namespace NexaEmulator.Runtime
{
    /// <summary>이 제품(PLC 에뮬레이터)의 이름과 버전 줄.</summary>
    public static class EmulatorProduct
    {
        public const string Name = "NexaEmulator";

        /// <summary>"NexaEmulator 0.1.0 (abc1234)".</summary>
        public static string Line => BuildInfo.ProductLine(Name);
    }
}
