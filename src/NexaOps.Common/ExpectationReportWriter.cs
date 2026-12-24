using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace NexaOps.Common
{
    /// <summary>
    /// 기대 시험 결과를 CI가 읽는 파일로 쓴다. 확장자가 .trx면 Visual Studio/Azure DevOps의 TRX, 아니면 JUnit XML(Jenkins·GitLab·GitHub 보고 도구).
    /// </summary>
    public static class ExpectationReportWriter
    {
        private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        private const string TrxUnitTestType = "13cdc9d9-ddb5-4fa4-a97d-d965ccfc6d4b";
        private const string TrxResultsNotInList = "8c84fa94-04c1-424b-9868-57a2d4851a1d";
        private const string TrxAllLoaded = "19431567-8539-422a-85d7-44ee4e166bda";

        public static bool IsTrx(string path) => string.Equals(Path.GetExtension(path), ".trx", StringComparison.OrdinalIgnoreCase);

        /// <summary>확장자에 맞는 형식으로 쓴다. 폴더가 없으면 만든다.</summary>
        public static void Write(ExpectationReport report, string path) => Write(new[] { report ?? throw new ArgumentNullException(nameof(report)) }, path);

        /// <summary>
        /// 기대 파일 여럿의 결과를 한 파일에 쓴다(<c>--expect *.expect.yaml</c>). JUnit은 파일마다 testsuite 하나,
        /// TRX는 시험 이름 앞에 기대 파일 이름을 붙인다. 하나면 <see cref="Write(ExpectationReport, string)"/>와 같다.
        /// </summary>
        public static void Write(IReadOnlyList<ExpectationReport> reports, string path)
        {
            Need(reports);
            var full = Path.GetFullPath(path);
            var folder = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            using var writer = XmlWriter.Create(full, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) });
            if (IsTrx(full)) WriteTrx(reports, writer);
            else WriteJUnit(reports, writer);
        }

        public static string ToJUnit(ExpectationReport report) => ToJUnit(new[] { report });

        public static string ToTrx(ExpectationReport report) => ToTrx(new[] { report });

        public static string ToJUnit(IReadOnlyList<ExpectationReport> reports) => Render(Need(reports), WriteJUnit);

        public static string ToTrx(IReadOnlyList<ExpectationReport> reports) => Render(Need(reports), WriteTrx);

        private static IReadOnlyList<ExpectationReport> Need(IReadOnlyList<ExpectationReport> reports)
        {
            if (reports is null || reports.Count == 0 || reports.Any(r => r is null)) throw new ArgumentException("결과가 없다.", nameof(reports));
            return reports;
        }

        private static string Render(IReadOnlyList<ExpectationReport> reports, Action<IReadOnlyList<ExpectationReport>, XmlWriter> write)
        {
            var text = new StringBuilder();
            using (var writer = XmlWriter.Create(text, new XmlWriterSettings { Indent = true, OmitXmlDeclaration = true }))
                write(reports, writer);
            return text.ToString();
        }

        private static string RunName(IReadOnlyList<ExpectationReport> reports) => reports.Count == 1 ? reports[0].Name : "기대 파일 " + reports.Count + "개";

        // 중간에 멈췄으면 오류인 시험 하나를 더해, 보고 도구가 통과로 읽지 않게 한다.
        private static int JUnitTests(ExpectationReport report) => report.Results.Count + (report.Stopped ? 1 : 0);

        private static void WriteJUnit(IReadOnlyList<ExpectationReport> reports, XmlWriter xml)
        {
            xml.WriteStartDocument();
            xml.WriteStartElement("testsuites");
            xml.WriteAttributeString("name", RunName(reports));
            xml.WriteAttributeString("tests", reports.Sum(JUnitTests).ToString(CultureInfo.InvariantCulture));
            xml.WriteAttributeString("failures", reports.Sum(r => r.FailedCount).ToString(CultureInfo.InvariantCulture));
            xml.WriteAttributeString("errors", reports.Count(r => r.Stopped).ToString(CultureInfo.InvariantCulture));
            xml.WriteAttributeString("time", Seconds(reports[reports.Count - 1].EndedAt - reports[0].StartedAt));
            foreach (var report in reports) WriteSuite(report, xml);
            xml.WriteEndElement();
            xml.WriteEndDocument();
        }

        private static void WriteSuite(ExpectationReport report, XmlWriter xml)
        {
            var tests = JUnitTests(report).ToString(CultureInfo.InvariantCulture);
            var errors = report.Stopped ? "1" : "0";
            var failures = report.FailedCount.ToString(CultureInfo.InvariantCulture);
            var time = Seconds(report.EndedAt - report.StartedAt);

            xml.WriteStartElement("testsuite");
            xml.WriteAttributeString("name", report.Name);
            xml.WriteAttributeString("tests", tests);
            xml.WriteAttributeString("failures", failures);
            xml.WriteAttributeString("errors", errors);
            xml.WriteAttributeString("skipped", "0");
            xml.WriteAttributeString("time", time);
            xml.WriteAttributeString("timestamp", report.StartedAt.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture));
            xml.WriteAttributeString("hostname", Environment.MachineName);
            xml.WriteStartElement("properties");
            Property(xml, "ending", report.Ending);
            Property(xml, "version", BuildInfo.Informational);
            xml.WriteEndElement();

            foreach (var result in report.Results)
            {
                xml.WriteStartElement("testcase");
                xml.WriteAttributeString("name", result.Name);
                xml.WriteAttributeString("classname", report.Product + "." + result.Device);
                xml.WriteAttributeString("time", Seconds(result.Elapsed));
                if (!result.Passed)
                {
                    xml.WriteStartElement("failure");
                    xml.WriteAttributeString("message", result.Failures[0]);
                    xml.WriteAttributeString("type", result.Kind.ToString());
                    xml.WriteString(string.Join("\n", result.Failures));
                    xml.WriteEndElement();
                }

                if (result.Log.Count > 0) xml.WriteElementString("system-out", string.Join("\n", result.Log));
                xml.WriteEndElement();
            }

            if (report.Stopped)
            {
                xml.WriteStartElement("testcase");
                xml.WriteAttributeString("name", "끝까지 보기");
                xml.WriteAttributeString("classname", report.Product);
                xml.WriteAttributeString("time", time);
                xml.WriteStartElement("error");
                xml.WriteAttributeString("message", report.Ending);
                xml.WriteAttributeString("type", "Stopped");
                xml.WriteEndElement();
                xml.WriteEndElement();
            }

            xml.WriteEndElement();
        }

        /// <summary>TRX 시험 하나. 기대 파일이 여럿이면 이름 앞에 기대 파일 이름이 붙는다.</summary>
        private sealed class TrxCase
        {
            public string Name = string.Empty;
            public string ClassName = string.Empty;
            public TimeSpan Elapsed;
            public DateTimeOffset StartedAt;
            public bool Passed;
            public IReadOnlyList<string> Log = Array.Empty<string>();
            public IReadOnlyList<string> Failures = Array.Empty<string>();
            public Guid TestId;
            public Guid ExecutionId;
        }

        private static void WriteTrx(IReadOnlyList<ExpectationReport> reports, XmlWriter xml)
        {
            var first = reports[0];
            var last = reports[reports.Count - 1];
            var several = reports.Count > 1;
            var runName = RunName(reports);
            var runId = StableGuid("run:" + runName + ":" + first.StartedAt.UtcTicks.ToString(CultureInfo.InvariantCulture));
            var cases = new List<TrxCase>();
            foreach (var report in reports)
            {
                // 하나일 때의 id는 예전과 같게 둔다(실행마다 같은 시험으로 이어 보이게).
                var prefix = several ? report.Name + ": " : string.Empty;
                var key = several ? report.Name + ":" : string.Empty;
                foreach (var r in report.Results)
                {
                    cases.Add(new TrxCase
                    {
                        Name = prefix + r.Name,
                        ClassName = report.Product + "." + r.Device,
                        Elapsed = r.Elapsed,
                        StartedAt = report.StartedAt,
                        Passed = r.Passed,
                        Log = r.Log,
                        Failures = r.Failures,
                        TestId = StableGuid("test:" + key + r.Device + ":" + r.Name),
                        ExecutionId = StableGuid("exec:" + runId + ":" + key + r.Device + ":" + r.Name),
                    });
                }

                // 여럿일 때 끝까지 보지 못한(돌리지 못한) 파일은 실패한 시험 하나로 남긴다. 하나일 때는 결과 요약(Aborted)이 알린다.
                if (several && report.Stopped)
                {
                    cases.Add(new TrxCase
                    {
                        Name = prefix + "끝까지 보기",
                        ClassName = report.Product,
                        Elapsed = report.EndedAt - report.StartedAt,
                        StartedAt = report.StartedAt,
                        Failures = new[] { report.Ending },
                        TestId = StableGuid("test:" + key + "끝까지 보기"),
                        ExecutionId = StableGuid("exec:" + runId + ":" + key + "끝까지 보기"),
                    });
                }
            }

            xml.WriteStartDocument();
            xml.WriteStartElement("TestRun", TrxNamespace);
            xml.WriteAttributeString("id", runId.ToString());
            xml.WriteAttributeString("name", runName + " " + Stamp(first.StartedAt));
            xml.WriteAttributeString("runUser", Environment.UserName);

            xml.WriteStartElement("Times", TrxNamespace);
            xml.WriteAttributeString("creation", Stamp(first.StartedAt));
            xml.WriteAttributeString("queuing", Stamp(first.StartedAt));
            xml.WriteAttributeString("start", Stamp(first.StartedAt));
            xml.WriteAttributeString("finish", Stamp(last.EndedAt));
            xml.WriteEndElement();

            xml.WriteStartElement("Results", TrxNamespace);
            foreach (var test in cases)
            {
                xml.WriteStartElement("UnitTestResult", TrxNamespace);
                xml.WriteAttributeString("executionId", test.ExecutionId.ToString());
                xml.WriteAttributeString("testId", test.TestId.ToString());
                xml.WriteAttributeString("testName", test.Name);
                xml.WriteAttributeString("computerName", Environment.MachineName);
                xml.WriteAttributeString("duration", test.Elapsed.ToString(@"hh\:mm\:ss\.fffffff", CultureInfo.InvariantCulture));
                xml.WriteAttributeString("startTime", Stamp(test.StartedAt));
                xml.WriteAttributeString("endTime", Stamp(test.StartedAt + test.Elapsed));
                xml.WriteAttributeString("testType", TrxUnitTestType);
                xml.WriteAttributeString("outcome", test.Passed ? "Passed" : "Failed");
                xml.WriteAttributeString("testListId", TrxResultsNotInList);
                xml.WriteStartElement("Output", TrxNamespace);
                if (test.Log.Count > 0) xml.WriteElementString("StdOut", TrxNamespace, string.Join("\n", test.Log));
                if (!test.Passed)
                {
                    xml.WriteStartElement("ErrorInfo", TrxNamespace);
                    xml.WriteElementString("Message", TrxNamespace, string.Join("\n", test.Failures));
                    xml.WriteEndElement();
                }

                xml.WriteEndElement();
                xml.WriteEndElement();
            }

            xml.WriteEndElement();

            xml.WriteStartElement("TestDefinitions", TrxNamespace);
            foreach (var test in cases)
            {
                xml.WriteStartElement("UnitTest", TrxNamespace);
                xml.WriteAttributeString("name", test.Name);
                xml.WriteAttributeString("storage", reports[0].Product.ToLowerInvariant());
                xml.WriteAttributeString("id", test.TestId.ToString());
                xml.WriteStartElement("Execution", TrxNamespace);
                xml.WriteAttributeString("id", test.ExecutionId.ToString());
                xml.WriteEndElement();
                xml.WriteStartElement("TestMethod", TrxNamespace);
                xml.WriteAttributeString("codeBase", reports[0].Product);
                xml.WriteAttributeString("adapterTypeName", "executor://" + reports[0].Product.ToLowerInvariant() + "/expect");
                xml.WriteAttributeString("className", test.ClassName);
                xml.WriteAttributeString("name", test.Name);
                xml.WriteEndElement();
                xml.WriteEndElement();
            }

            xml.WriteEndElement();

            xml.WriteStartElement("TestEntries", TrxNamespace);
            foreach (var test in cases)
            {
                xml.WriteStartElement("TestEntry", TrxNamespace);
                xml.WriteAttributeString("testId", test.TestId.ToString());
                xml.WriteAttributeString("executionId", test.ExecutionId.ToString());
                xml.WriteAttributeString("testListId", TrxResultsNotInList);
                xml.WriteEndElement();
            }

            xml.WriteEndElement();

            xml.WriteStartElement("TestLists", TrxNamespace);
            TestList(xml, "Results Not in a List", TrxResultsNotInList);
            TestList(xml, "All Loaded Results", TrxAllLoaded);
            xml.WriteEndElement();

            xml.WriteStartElement("ResultSummary", TrxNamespace);
            xml.WriteAttributeString("outcome", reports.Any(r => r.Stopped) ? "Aborted" : cases.All(c => c.Passed) ? "Completed" : "Failed");
            xml.WriteStartElement("Counters", TrxNamespace);
            var total = cases.Count.ToString(CultureInfo.InvariantCulture);
            xml.WriteAttributeString("total", total);
            xml.WriteAttributeString("executed", total);
            xml.WriteAttributeString("passed", cases.Count(c => c.Passed).ToString(CultureInfo.InvariantCulture));
            xml.WriteAttributeString("failed", cases.Count(c => !c.Passed).ToString(CultureInfo.InvariantCulture));
            xml.WriteEndElement();
            xml.WriteStartElement("Output", TrxNamespace);
            xml.WriteElementString("StdOut", TrxNamespace, string.Join("\n", reports.Select(r => several ? r.Name + ": " + r.Summary : r.Summary)));
            xml.WriteEndElement();
            xml.WriteEndElement();

            xml.WriteEndElement();
            xml.WriteEndDocument();
        }

        private static void Property(XmlWriter xml, string name, string value)
        {
            xml.WriteStartElement("property");
            xml.WriteAttributeString("name", name);
            xml.WriteAttributeString("value", value);
            xml.WriteEndElement();
        }

        private static void TestList(XmlWriter xml, string name, string id)
        {
            xml.WriteStartElement("TestList", TrxNamespace);
            xml.WriteAttributeString("name", name);
            xml.WriteAttributeString("id", id);
            xml.WriteEndElement();
        }

        private static string Seconds(TimeSpan value) => value.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture);

        private static string Stamp(DateTimeOffset at) => at.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffffzzz", CultureInfo.InvariantCulture);

        /// <summary>같은 글이면 같은 GUID(시험 id가 실행마다 바뀌지 않게). FIPS 정책 PC에서도 돌게 암호 해시 대신 FNV-1a 두 번.</summary>
        private static Guid StableGuid(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            var bits = new byte[16];
            BitConverter.GetBytes(Fnv(bytes, 14695981039346656037UL)).CopyTo(bits, 0);
            BitConverter.GetBytes(Fnv(bytes, 1099511628211UL * 31UL)).CopyTo(bits, 8);
            return new Guid(bits);
        }

        private static ulong Fnv(byte[] bytes, ulong seed)
        {
            var hash = seed;
            foreach (var b in bytes)
            {
                hash ^= b;
                hash *= 1099511628211UL;
            }

            return hash;
        }
    }
}
