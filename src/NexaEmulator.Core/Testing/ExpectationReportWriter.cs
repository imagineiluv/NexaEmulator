using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace NexaEmulator.Testing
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
        public static void Write(ExpectationReport report, string path)
        {
            if (report is null) throw new ArgumentNullException(nameof(report));
            var full = Path.GetFullPath(path);
            var folder = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            using var writer = XmlWriter.Create(full, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) });
            if (IsTrx(full)) WriteTrx(report, writer);
            else WriteJUnit(report, writer);
        }

        public static string ToJUnit(ExpectationReport report) => Render(report, WriteJUnit);

        public static string ToTrx(ExpectationReport report) => Render(report, WriteTrx);

        private static string Render(ExpectationReport report, Action<ExpectationReport, XmlWriter> write)
        {
            var text = new StringBuilder();
            using (var writer = XmlWriter.Create(text, new XmlWriterSettings { Indent = true, OmitXmlDeclaration = true }))
                write(report, writer);
            return text.ToString();
        }

        private static void WriteJUnit(ExpectationReport report, XmlWriter xml)
        {
            // 중간에 멈췄으면 오류인 시험 하나를 더해, 보고 도구가 통과로 읽지 않게 한다.
            var tests = (report.Results.Count + (report.Stopped ? 1 : 0)).ToString(CultureInfo.InvariantCulture);
            var errors = report.Stopped ? "1" : "0";
            var failures = report.FailedCount.ToString(CultureInfo.InvariantCulture);
            var time = Seconds(report.EndedAt - report.StartedAt);
            xml.WriteStartDocument();
            xml.WriteStartElement("testsuites");
            xml.WriteAttributeString("name", report.Name);
            xml.WriteAttributeString("tests", tests);
            xml.WriteAttributeString("failures", failures);
            xml.WriteAttributeString("errors", errors);
            xml.WriteAttributeString("time", time);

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
            Property(xml, "version", Runtime.BuildInfo.Informational);
            xml.WriteEndElement();

            foreach (var result in report.Results)
            {
                xml.WriteStartElement("testcase");
                xml.WriteAttributeString("name", result.Name);
                xml.WriteAttributeString("classname", "NexaEmulator." + result.Device);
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
                xml.WriteAttributeString("classname", "NexaEmulator");
                xml.WriteAttributeString("time", time);
                xml.WriteStartElement("error");
                xml.WriteAttributeString("message", report.Ending);
                xml.WriteAttributeString("type", "Stopped");
                xml.WriteEndElement();
                xml.WriteEndElement();
            }

            xml.WriteEndElement();
            xml.WriteEndElement();
            xml.WriteEndDocument();
        }

        private static void WriteTrx(ExpectationReport report, XmlWriter xml)
        {
            var runId = StableGuid("run:" + report.Name + ":" + report.StartedAt.UtcTicks.ToString(CultureInfo.InvariantCulture));
            var cases = report.Results.Select(r => new
            {
                Result = r,
                TestId = StableGuid("test:" + r.Device + ":" + r.Name),
                ExecutionId = StableGuid("exec:" + runId + ":" + r.Device + ":" + r.Name),
            }).ToList();

            xml.WriteStartDocument();
            xml.WriteStartElement("TestRun", TrxNamespace);
            xml.WriteAttributeString("id", runId.ToString());
            xml.WriteAttributeString("name", report.Name + " " + Stamp(report.StartedAt));
            xml.WriteAttributeString("runUser", Environment.UserName);

            xml.WriteStartElement("Times", TrxNamespace);
            xml.WriteAttributeString("creation", Stamp(report.StartedAt));
            xml.WriteAttributeString("queuing", Stamp(report.StartedAt));
            xml.WriteAttributeString("start", Stamp(report.StartedAt));
            xml.WriteAttributeString("finish", Stamp(report.EndedAt));
            xml.WriteEndElement();

            xml.WriteStartElement("Results", TrxNamespace);
            foreach (var test in cases)
            {
                var r = test.Result;
                xml.WriteStartElement("UnitTestResult", TrxNamespace);
                xml.WriteAttributeString("executionId", test.ExecutionId.ToString());
                xml.WriteAttributeString("testId", test.TestId.ToString());
                xml.WriteAttributeString("testName", r.Name);
                xml.WriteAttributeString("computerName", Environment.MachineName);
                xml.WriteAttributeString("duration", r.Elapsed.ToString(@"hh\:mm\:ss\.fffffff", CultureInfo.InvariantCulture));
                xml.WriteAttributeString("startTime", Stamp(report.StartedAt));
                xml.WriteAttributeString("endTime", Stamp(report.StartedAt + r.Elapsed));
                xml.WriteAttributeString("testType", TrxUnitTestType);
                xml.WriteAttributeString("outcome", r.Passed ? "Passed" : "Failed");
                xml.WriteAttributeString("testListId", TrxResultsNotInList);
                xml.WriteStartElement("Output", TrxNamespace);
                if (r.Log.Count > 0) xml.WriteElementString("StdOut", TrxNamespace, string.Join("\n", r.Log));
                if (!r.Passed)
                {
                    xml.WriteStartElement("ErrorInfo", TrxNamespace);
                    xml.WriteElementString("Message", TrxNamespace, string.Join("\n", r.Failures));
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
                xml.WriteAttributeString("name", test.Result.Name);
                xml.WriteAttributeString("storage", "nexaemulator");
                xml.WriteAttributeString("id", test.TestId.ToString());
                xml.WriteStartElement("Execution", TrxNamespace);
                xml.WriteAttributeString("id", test.ExecutionId.ToString());
                xml.WriteEndElement();
                xml.WriteStartElement("TestMethod", TrxNamespace);
                xml.WriteAttributeString("codeBase", "NexaEmulator");
                xml.WriteAttributeString("adapterTypeName", "executor://nexaemulator/expect");
                xml.WriteAttributeString("className", "NexaEmulator." + test.Result.Device);
                xml.WriteAttributeString("name", test.Result.Name);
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
            xml.WriteAttributeString("outcome", report.Stopped ? "Aborted" : report.Passed ? "Completed" : "Failed");
            xml.WriteStartElement("Counters", TrxNamespace);
            var total = report.Results.Count.ToString(CultureInfo.InvariantCulture);
            xml.WriteAttributeString("total", total);
            xml.WriteAttributeString("executed", total);
            xml.WriteAttributeString("passed", (report.Results.Count - report.FailedCount).ToString(CultureInfo.InvariantCulture));
            xml.WriteAttributeString("failed", report.FailedCount.ToString(CultureInfo.InvariantCulture));
            xml.WriteEndElement();
            xml.WriteStartElement("Output", TrxNamespace);
            xml.WriteElementString("StdOut", TrxNamespace, report.Summary);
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
