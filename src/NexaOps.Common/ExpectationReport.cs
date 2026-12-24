using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NexaOps.Common
{
    public enum ExpectationKind
    {
        /// <summary>when이 참이 될 때마다 within 안에 then이 참이 된다.</summary>
        Response,

        /// <summary>시작한 뒤 within 안에 then이 참이 된다(when 없음).</summary>
        Eventually,

        /// <summary>끝날 때까지 never가 한 번도 참이 되지 않는다.</summary>
        Never,

        /// <summary>client 단계를 모두 해냈다(쓰기가 받아지고 wait가 제때 참이 됐다).</summary>
        Client,

        /// <summary>secs 단계를 모두 해냈다(붙고, 보낸 것에 맞는 답이 오고, 받을 것을 제때 받았다).</summary>
        Secs,
    }

    /// <summary>기대 하나의 결과.</summary>
    public sealed class ExpectationResult
    {
        public ExpectationResult(string name, string device, ExpectationKind kind, bool passed, int occurred, int satisfied, TimeSpan elapsed,
            IReadOnlyList<string> failures, IReadOnlyList<string> log, string? note = null)
        {
            Note = note;
            Name = name;
            Device = device;
            Kind = kind;
            Passed = passed;
            Occurred = occurred;
            Satisfied = satisfied;
            Elapsed = elapsed;
            Failures = failures;
            Log = log;
        }

        public string Name { get; }

        public string Device { get; }

        public ExpectationKind Kind { get; }

        public bool Passed { get; }

        /// <summary>when이 참이 된 횟수(Eventually는 1, Never는 0, Client는 단계 수).</summary>
        public int Occurred { get; }

        /// <summary>then이 제때 참이 된 횟수(Client는 끝낸 단계 수).</summary>
        public int Satisfied { get; }

        /// <summary>시작부터 정해질 때까지(정해지지 않았으면 끝날 때까지).</summary>
        public TimeSpan Elapsed { get; }

        public IReadOnlyList<string> Failures { get; }

        /// <summary>일어난 일(시각 순).</summary>
        public IReadOnlyList<string> Log { get; }

        /// <summary>통과했지만 살펴볼 것(then이 when보다 먼저 참이었다). 없으면 null.</summary>
        public string? Note { get; }

        /// <summary>한 줄 요약. 예: "통과: REQ 뒤 3초 안에 REPLY 1 (1/1)".</summary>
        public string Summary => (Passed ? "통과" : "실패") + ": " + Name +
                                 (Kind == ExpectationKind.Never ? string.Empty : " (" + Satisfied + "/" + Occurred + ")") +
                                 (Passed ? Note is null ? string.Empty : " — " + Note : " — " + Failures[0]);
    }

    /// <summary>기대 파일 하나를 돌린 결과.</summary>
    public sealed class ExpectationReport
    {
        public ExpectationReport(string name, DateTimeOffset startedAt, DateTimeOffset endedAt, string ending, IReadOnlyList<ExpectationResult> results, bool stopped = false)
        {
            Name = name;
            StartedAt = startedAt;
            EndedAt = endedAt;
            Ending = ending;
            Results = results;
            Stopped = stopped;
        }

        public string Name { get; }

        public DateTimeOffset StartedAt { get; }

        public DateTimeOffset EndedAt { get; }

        /// <summary>왜 끝났는지(모두 정해졌다, 제한 시간이 지났다, 중간에 멈췄다).</summary>
        public string Ending { get; }

        public IReadOnlyList<ExpectationResult> Results { get; }

        /// <summary>끝까지 보기 전에 멈췄다(Ctrl+C). 그때까지 실패가 없어도 통과가 아니다.</summary>
        public bool Stopped { get; }

        /// <summary>결과 파일에 적는 제품 이름(JUnit의 classname 앞머리, TRX의 codeBase).</summary>
        public string Product { get; set; } = "NexaEmulator";

        public int FailedCount => Results.Count(r => !r.Passed);

        public bool Passed => FailedCount == 0 && !Stopped;

        public string Summary => "기대 " + Results.Count + "개 중 " + (Results.Count - FailedCount) + "개 통과, " + FailedCount + "개 실패(" + Ending + ", " +
                                 (EndedAt - StartedAt).TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "초).";
    }
}
