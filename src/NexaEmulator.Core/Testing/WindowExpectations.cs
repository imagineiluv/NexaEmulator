using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NexaEmulator.Mcp;
using NexaEmulator.Runtime;

namespace NexaEmulator.Testing
{
    /// <summary>
    /// 화면에서 기대 시험을 돌린다(콘솔 <c>--expect F --free-ports</c>와 같다). 늘 빈 포트에 따로 띄우므로 화면이 띄운 장치, 붙은 클라이언트,
    /// 값은 그대로다. 출력에서 결과 줄만 고르는 것도 여기 있다(MCP emu_expect도 쓴다).
    /// </summary>
    public static class WindowExpectations
    {
        private static readonly Regex TimePrefix = new Regex(@"^\d\d:\d\d:\d\d\.\d\d\d ", RegexOptions.Multiline | RegexOptions.CultureInvariant);

        private static readonly Regex ResultLine = new Regex(@"(통과|실패): |^기대 시험 |^기대 파일 |^── 기대 파일 |기대 \d+개 중 ", RegexOptions.CultureInvariant);

        /// <summary>기대 파일 하나를, 또는 <c>*.expect.yaml</c>처럼 고른 파일을 이름 순으로 모두 돌린다. 장치는 빈 포트에 따로 띄운다.</summary>
        public static async Task<WindowExpectationResult> RunAsync(string settingsPath, string expectPath, CancellationToken cancel = default)
        {
            var output = new StringWriter();
            var options = new HeadlessOptions { SettingsPath = settingsPath, ExpectPath = expectPath, FreePorts = true };
            var code = await HeadlessRunner.RunAsync(options, TextWriter.Synchronized(output), cancel).ConfigureAwait(false);
            return new WindowExpectationResult(expectPath, code, output.ToString());
        }

        /// <summary>설정 파일 폴더 바로 안의 기대 파일(<c>*.expect.yaml</c>, 이름 순, 전체 경로).</summary>
        public static IReadOnlyList<string> FilesNear(string settingsPath)
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(settingsPath))!;
            return AgentKit.ExpectFiles(settingsPath).Select(name => Path.Combine(folder, name)).ToList();
        }

        /// <summary>설정 파일 폴더의 기대 파일을 모두 고르는 경로(<c>폴더\*.expect.yaml</c>).</summary>
        public static string AllNear(string settingsPath) =>
            Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, AgentKit.ExpectPattern);

        /// <summary>줄 앞의 시각(HH:mm:ss.fff)을 뗀다. 줄 끝은 \n.</summary>
        public static string WithoutTimes(string text) => TimePrefix.Replace(text.Replace("\r\n", "\n"), string.Empty).TrimEnd();

        /// <summary>출력에서 결과 줄(기대마다 통과·실패, 파일마다·모은 줄)만 시각 없이 남긴다.</summary>
        public static string ResultLines(string output) =>
            string.Join("\n", WithoutTimes(output).Split('\n').Where(line => ResultLine.IsMatch(line)).Select(WithoutConsoleHint));

        /// <summary>콘솔에서만 맞는 말("Ctrl+C로 멈춘다")을 뺀다. 화면과 에이전트는 Ctrl+C를 누르지 않는다.</summary>
        public static string WithoutConsoleHint(string text) => text.Replace("(Ctrl+C로 멈춘다)", string.Empty);
    }

    /// <summary>화면에서 돌린 기대 시험 하나의 결과.</summary>
    public sealed class WindowExpectationResult
    {
        private static readonly Regex OneFileSummary = new Regex(@"^기대 \d+개 중 ", RegexOptions.CultureInvariant);

        public WindowExpectationResult(string expectPath, int code, string output)
        {
            ExpectPath = expectPath;
            Code = code;
            Output = output;
        }

        /// <summary>돌린 기대 파일(또는 <c>*.expect.yaml</c> 같은 고르기).</summary>
        public string ExpectPath { get; }

        /// <summary>콘솔과 같은 종료 코드(<see cref="HeadlessExitCode"/>).</summary>
        public int Code { get; }

        /// <summary>콘솔에 나왔을 출력 그대로(시각 포함).</summary>
        public string Output { get; }

        public bool Passed => Code == HeadlessExitCode.Ok;

        /// <summary>
        /// 한 줄 요약: 여러 파일이면 "기대 파일 N개 중 M개 통과 (…)", 하나면 "기대 N개 중 M개 통과, K개 실패(…)".
        /// 그런 줄이 없으면(설정 오류 따위) 마지막 줄, 그것도 없으면 종료 코드의 뜻.
        /// </summary>
        public string Summary
        {
            get
            {
                var lines = WindowExpectations.WithoutTimes(Output).Split('\n').Select(WithoutLevel).Where(line => line.Length > 0).ToList();
                return lines.LastOrDefault(line => line.StartsWith("기대 파일 ", StringComparison.Ordinal) && line.Contains("개 중 "))
                       ?? lines.LastOrDefault(line => OneFileSummary.IsMatch(line))
                       ?? lines.LastOrDefault(line => line != "끝.")
                       ?? HeadlessExitCode.Describe(Code);
            }
        }

        /// <summary>결과 줄만(시각 없이).</summary>
        public string Results => WindowExpectations.ResultLines(Output);

        /// <summary>알림에 보일 자세한 내용: 결과 줄, 통과하지 못했으면 그 뒤에 진행 기록까지(고칠 때 본다).</summary>
        public string Detail
        {
            get
            {
                var results = Results;
                if (Passed) return results;
                var log = WindowExpectations.WithoutConsoleHint(WindowExpectations.WithoutTimes(Output));
                return (results.Length > 0 ? results + "\n\n" : string.Empty) + HeadlessExitCode.Describe(Code) + "\n진행 기록:\n" + log;
            }
        }

        private static string WithoutLevel(string line)
        {
            var trimmed = line.Trim();
            foreach (var level in new[] { "실패: ", "경고: ", "오류: " })
                if (trimmed.StartsWith(level, StringComparison.Ordinal)) return trimmed.Substring(level.Length).Trim();
            return trimmed;
        }
    }
}
