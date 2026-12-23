using System;
using System.Globalization;

namespace NexaEmulator.Configuration
{
    /// <summary>수 뒤에 붙이는 조사. 읽는 소리의 끝에 받침이 있는지에 맞춘다(포트 5001을, 포트 5002를).</summary>
    public static class KoreanText
    {
        /// <summary>
        /// 읽을 때 받침으로 끝나는 수: 끝자리가 0(영·십·백·천·만), 1(일), 3(삼), 6(육), 7(칠), 8(팔)이다.
        /// 2(이), 4(사), 5(오), 9(구)는 받침이 없다.
        /// </summary>
        public static bool EndsWithConsonant(long number) => Math.Abs(number % 10) is 0 or 1 or 3 or 6 or 7 or 8;

        /// <summary>수와 목적격 조사(을/를).</summary>
        public static string Object(long number) => Text(number) + (EndsWithConsonant(number) ? "을" : "를");

        /// <summary>수와 보조사(은/는).</summary>
        public static string Topic(long number) => Text(number) + (EndsWithConsonant(number) ? "은" : "는");

        /// <summary>수와 주격 조사(이/가).</summary>
        public static string Subject(long number) => Text(number) + (EndsWithConsonant(number) ? "이" : "가");

        private static string Text(long number) => number.ToString(CultureInfo.InvariantCulture);
    }
}
