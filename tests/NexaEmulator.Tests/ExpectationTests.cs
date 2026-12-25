using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using NexaEmulator.Configuration;
using NexaEmulator.Runtime;
using NexaEmulator.Tags;
using NexaEmulator.Testing;
using NexaEmulator.Workflows;
using NexaOps.Common;
using Xunit;

namespace NexaEmulator.Tests
{
    public class ExpectationTests
    {
        private const string Handshake =
            "name: LOT 시작\n" +
            "timeout: 20s\n" +
            "expectations:\n" +
            "  - name: REQ 뒤 3초 안에 REPLY 1, RESULT 1\n" +
            "    when: EQ01_LOT_START_REQ.REQ = 1\n" +
            "    then: EQ01_LOT_START_REPLY.REPLY = 1; EQ01_LOT_START_REPLY.RESULT = 1\n" +
            "    within: 3s\n" +
            "  - name: 시작하면 MODE 1\n" +
            "    then: EQ01_STATUS.MODE = 1\n" +
            "  - name: 거절하지 않는다\n" +
            "    never: EQ01_LOT_START_REPLY.RESULT = 2\n" +
            "  - name: 틀린 기대(RESULT 9)\n" +
            "    when: EQ01_LOT_START_REQ.REQ = 1\n" +
            "    then: EQ01_LOT_START_REPLY.RESULT = 9\n" +
            "    within: 300ms\n";

        [Fact]
        public void Expectation_file_reads_kinds_durations_and_defaults()
        {
            var file = ExpectationFile.Parse(Handshake);
            Assert.Equal("LOT 시작", file.DisplayName);
            Assert.Equal(TimeSpan.FromSeconds(20), file.TimeoutValue);
            Assert.Equal(new[] { ExpectationKind.Response, ExpectationKind.Eventually, ExpectationKind.Never, ExpectationKind.Response }, file.Expectations.Select(e => e.Kind));
            Assert.Equal(TimeSpan.FromSeconds(3), file.Expectations[1].WithinValue);
            Assert.Equal(TimeSpan.FromMilliseconds(300), file.Expectations[3].WithinValue);
            Assert.Equal(1, file.Expectations[0].CountValue);

            Assert.Equal(TimeSpan.FromMilliseconds(1500), DurationText.Parse("1.5s", TimeSpan.Zero, "x"));
            Assert.Equal(TimeSpan.FromMinutes(2), DurationText.Parse("2m", TimeSpan.Zero, "x"));
            Assert.Equal(TimeSpan.FromSeconds(4), DurationText.Parse("4", TimeSpan.Zero, "x"));
            Assert.Equal("300ms", DurationText.Format(TimeSpan.FromMilliseconds(300)));
            Assert.Equal("1.5s", DurationText.Format(TimeSpan.FromMilliseconds(1500)));
            Assert.Equal(new[] { "0ms", "500ms", "1.5초", "3초", "90초", "2분", "1시간", "90분" }, new[] { 0, 500, 1500, 3000, 90_000, 120_000, 3_600_000, 5_400_000 }.Select(ms => DurationText.Words(TimeSpan.FromMilliseconds(ms))));
            Assert.Equal("3s", DurationText.Format(TimeSpan.FromSeconds(3)));

            var unnamed = ExpectationFile.Parse("expectations:\n  - when: A.B = 1\n    then: C.D = 1\n  - never: E = 2\n");
            Assert.Equal("A.B = 1 → C.D = 1", unnamed.Expectations[0].DisplayName);
            Assert.Equal("never E = 2", unnamed.Expectations[1].DisplayName);
            Assert.Equal(ExpectationFile.DefaultTimeout, unnamed.TimeoutValue);

            // client 단계만 있어도 된다. 여러 줄 쓰기는 한 줄로 보인다.
            var client = ExpectationFile.Parse("client:\n  - write: |\n      A.B = 1\n      C.D = 2\n    delay: 500ms\n  - wait: A.B = 0\n  - delay: 2s\n");
            Assert.Empty(client.Expectations);
            Assert.Equal(new[] { "write A.B = 1; C.D = 2", "wait A.B = 0", "delay 2s" }, client.Client.Select(s => s.DisplayName));
            Assert.Equal((TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(3)), (client.Client[0].DelayValue, client.Client[1].WithinValue));
        }

        /// <summary>조건과 쓸 값을 YAML답게 나눠 적어도 ;로 이은 글과 같게 읽는다(8K 모델이 when: 아래에 이름: 값으로 적었다).</summary>
        [Theory]
        [InlineData("when:\n      REQ: 5\n    then:\n      REQ: 0", "REQ = 5", "REQ = 0")]
        [InlineData("when: { A.REQ: 1, A.QTY: '>= 5' }\n    then: { B: { RESULT: 1, REPLY: '{A.QTY}' } }", "A.REQ = 1; A.QTY >= 5", "B.RESULT = 1; B.REPLY = {A.QTY}")]
        [InlineData("when: [A.REQ = 1, A.QTY > 0]\n    then:\n      - B.REPLY = 1\n      - B.RESULT: 1", "A.REQ = 1; A.QTY > 0", "B.REPLY = 1; B.RESULT = 1")]
        [InlineData("when: { A.REQ = 1 }\n    then: { A.TEXT: '' }", "A.REQ = 1", "A.TEXT = ")]
        [InlineData("when: A.REQ = 1\n    then: B.REPLY = 1", "A.REQ = 1", "B.REPLY = 1")]
        [InlineData("when:\n      tag: A\n      item: REQ\n      value: 3\n    then: [{ tag: B.REPLY, value: '>= 1' }, { item: X, tag: B, value: '' }]", "A.REQ = 3", "B.REPLY >= 1; B.X = ")] // 트리거의 모양
        [InlineData("when: { tag: 1, A.REQ: 2 }\n    then: { tag: { item: 1 } }", "A.REQ = 2; tag = 1", "tag.item = 1")] // value가 없으면 이름이 tag인 블록
        public void Conditions_written_as_a_mapping_or_a_list_read_as_one_text(string condition, string when, string then)
        {
            var file = ExpectationFile.Parse("client:\n  - write: { A: { TEXT: '>5', REQ: 1 } }\n  - wait: { B.REPLY: 1 }\nexpectations:\n  - " + condition + "\n");
            Assert.Equal((when, then), (file.Expectations[0].When, file.Expectations[0].Then));
            // 쓸 값에는 비교가 없다. >로 시작하는 글도 값 그대로다.
            Assert.Equal(("A.TEXT = >5; A.REQ = 1", "B.REPLY = 1"), (file.Client[0].Write, file.Client[1].Wait));
        }

        /// <summary>YAML 모양이 틀리면 무엇이 잘못됐는지와 함께, 고쳐 쓸 예와 쓸 수 있는 키를 알린다.</summary>
        [Theory]
        [InlineData("timeout:\n  seconds: 5\nexpectations:\n  - then: A = 1\n", "2행", "값 한 줄을 적을 자리에 하위 항목(키: 값)이 있다.")]
        [InlineData("expectations:\n  then: A = 1\n", "2행", "목록(- 로 시작하는 줄들)을 적을 자리에 하위 항목(키: 값)이 있다.")]
        [InlineData("expectations:\n  - then:\n      A.REQ:\n", "3행", "'A.REQ'에 값이 없다. 'A.REQ = 값'처럼 적는다.")]
        [InlineData("expectations:\n  - then:\n      A.REQ: [1, 2]\n", "3행", "'A.REQ'에 값이 목록으로 적혀 있다.")]
        [InlineData("expectations:\n  - then:\n      A.REQ: 1; B.REQ = 2\n", "3행", "'A.REQ'의 값에 ;나 줄바꿈이 있다.")]
        [InlineData("expectations:\n  - expect: A = 1\n", "2행", "모르는 키 'expect'")]
        [InlineData("expectations:\n  - when: A.REQ = 1\n    then:\n      - action: plc.write\n        writes: \"B.REPLY = 1\"\n", "4행", "조건에 할 일(action)을 적었다.")]
        [InlineData("client:\n  - wait:\n      tag: A\n      item: REQ\n      value: 0\n      within: 5s\n", "6행", "within은 조건 안이 아니라 그 옆에 적는다")]
        [InlineData("expectations:\n  - then: { tag: A, item: REQ, value: 1; B = 2 }\n", "2행", "'A.REQ'의 값에 ;나 줄바꿈이 있다.")]
        [InlineData("expectations:\n  - then: { writes: B.REPLY = 1 }\n", "2행", "'writes: 블록.항목 = 1'이 아니라 'then: 블록.항목 = 1'로 적는다")]
        public void Wrong_shapes_come_with_an_example_and_the_keys(string yaml, string where, string what)
        {
            var message = Assert.Throws<InvalidDataException>(() => ExpectationFile.Parse(yaml, "e.yaml")).Message;
            Assert.Contains(where, message);
            Assert.Contains(what, message);
            Assert.Contains("기대는 이렇게 적는다: expectations: [{ device: 장치, when: 블록.항목 = 1, then: 블록.항목 = 0, within: 3s }].", message);
            Assert.Contains("기대 name, device, when, then, within, never, match, count / client 단계 device, write, wait, match, within, delay.", message);
        }

        /// <summary>읽기는 처음 모르는 키에서 멈춘다. 나머지도 같이 알려야 한 번에 고친다.</summary>
        [Theory]
        [InlineData("part: expect\nsteps:\n  - action: write\nexpectations:\n  - then: A = 1\n    timeoutMs: 5\nclient:\n  - tag: A\n", "모르는 키 'part'다(키는 대소문자까지 맞아야 한다). 모르는 키가 더 있다: 2행 steps, 6행 timeoutMs, 8행 tag. 기대는")]
        [InlineData("part: expect\nexpectations:\n  - then: A = 1\n", "모르는 키 'part'다(키는 대소문자까지 맞아야 한다). 기대는")]
        [InlineData("part: expect\n- then: A = 1\n", "")]
        [InlineData("a: 1\nb: 1\nc: 1\nd: 1\ne: 1\nf: 1\ng: 1\nh: 1\ni: 1\nj: 1\nk: 1\n", "2행 b, 3행 c, 4행 d, 5행 e, 6행 f, 7행 g, 8행 h, 9행 i 외 2개. 기대는")]
        public void All_unknown_keys_are_told_at_once(string yaml, string expected) =>
            Assert.Contains(expected, Assert.Throws<InvalidDataException>(() => ExpectationFile.Parse(yaml, "e.yaml")).Message);

        /// <summary>오류에 붙이는 예는 그대로 읽혀야 한다.</summary>
        [Fact]
        public void The_example_shown_with_errors_is_a_valid_file()
        {
            var example = System.Text.RegularExpressions.Regex.Match(ExpectationFile.Shape, @"expectations: \[\{.*?\}\]").Value;
            var spec = Assert.Single(ExpectationFile.Parse(example).Expectations);
            Assert.Equal(("장치", "블록.항목 = 1", "블록.항목 = 0", TimeSpan.FromSeconds(3)), (spec.Device, spec.When, spec.Then, spec.WithinValue));
        }

        /// <summary>나눠 적은 조건은 글 하나가 아니라 이름을 바꿔 쓰지 못한다. 바꿀 이름이 거기 있으면 조용히 넘어가지 않고 알린다.</summary>
        [Fact]
        public void Renaming_refuses_a_file_whose_split_condition_uses_the_name()
        {
            const string yaml = "expectations:\n  - then: { OLD.REQ: 1 }\n";
            TagRename rename = (tag, item) => (tag == "OLD" ? "NEW" : tag, item);
            var changes = new List<NameChange>();
            Assert.Contains("직접 고친다", Assert.Throws<InvalidDataException>(() => ExpectationText.Rewrite(yaml, "e.yaml", _ => true, rename, changes)).Message);
            Assert.Empty(changes);
            var other = yaml.Replace("OLD", "KEEP");
            Assert.Equal(other, ExpectationText.Rewrite(other, "e.yaml", _ => true, rename, changes));
        }

        /// <summary>
        /// then이 when보다 먼저 참이었던 기대는 장치가 답하지 않아도 통과한다(8K 모델이 틀린 신호를 봐서 그랬다). 통과는 그대로 두고 결과 줄에 알린다.
        /// strict면 실패다(키트의 자동 검사).
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task A_pass_whose_then_was_already_true_says_so_and_strict_fails_it(bool strict)
        {
            await using var host = await StartSampleAsync();
            var file = ExpectationFile.Parse(
                "timeout: 20s\n" +
                "client:\n  - write: LOT_START_REQ.QTY = 7\n    delay: 1s\n  - write: LOT_START_REQ.LOT_ID = L1; LOT_START_REQ.REQ = 1\n" +
                "expectations:\n" +
                "  - name: 상관없는 신호\n    when: LOT_START_REQ.QTY = 7\n    then: LOT_START_REPLY.REPLY = 0\n" +
                "  - name: 진짜 응답\n    when: LOT_START_REQ.REQ = 1\n    then: LOT_START_REPLY.REPLY = 1\n");
            using var runner = new ExpectationRunner(file, host) { Strict = strict };
            var report = await runner.RunAsync(null, CancellationToken.None);
            var idle = report.Results.Single(r => r.Name == "상관없는 신호");
            Assert.Equal(!strict, idle.Passed);
            Assert.StartsWith("then이 when보다 먼저 참이었다", strict ? Assert.Single(idle.Failures) : idle.Note);
            Assert.Contains(" — then이 when보다 먼저 참이었다", idle.Summary);
            Assert.All(report.Results.Where(r => r != idle), r => Assert.True(r.Passed && r.Note is null, r.Summary));
        }

        [Theory]
        [InlineData("expectations: []\n", "기대가 하나도 없다")]
        [InlineData("expectations:\n  - when: A = 1\n", "1번째 기대: then")]
        [InlineData("expectations:\n  - never: A = 1\n    then: B = 1\n", "never는 when·then과 함께 쓰지 않는다")]
        [InlineData("expectations:\n  - then: A = 1\n    within: soon\n", "within 'soon'")]
        [InlineData("timeout: x\nexpectations:\n  - then: A = 1\n", "timeout 'x'")]
        [InlineData("expectations:\n  - then: A ~ 1\n", "1번째 기대: 함께 볼 조건 1번째")]
        [InlineData("expectations:\n  - name: a\n    then: A = 1\n  - name: A\n    then: B = 1\n", "기대 이름 'a'가 두 번")]
        [InlineData("expectations:\n  - then: A = 1\nrun:\n  - delay: 1s\n", "run의 workflow")]
        [InlineData("expectations:\n  - then: A = 1\n    count: -1\n", "count는 0 이상")]
        [InlineData("expectations:\n  - then: A = 1\n    wrong: 1\n", "3행 5열: 모르는 키 'wrong'")]
        [InlineData("expectations:\n  - then: A = 1\n    count: many\n", "값 'many'를 읽지 못했다")]
        [InlineData("client:\n  - write: A = 1\n    wait: B = 1\n", "1번째 client 단계: write와 wait는 한 단계에 하나만")]
        [InlineData("client:\n  - within: 1s\n", "1번째 client 단계: write(쓸 값), wait(기다릴 조건), delay(쉬기) 중 하나")]
        [InlineData("client:\n  - write: A = 1\n    within: 1s\n", "1번째 client 단계: within·match는 wait와 함께")]
        [InlineData("client:\n  - delay: 1s\n  - write: A\n", "2번째 client 단계: ")]
        [InlineData("client:\n  - wait: A ~ 1\n", "1번째 client 단계: 함께 볼 조건 1번째")]
        [InlineData("client:\n  - delay: soon\n", "1번째 client 단계: delay 'soon'")]
        [InlineData("client:\n  - wait: A = 1\n    match: some\n", "1번째 client 단계: ")]
        [InlineData("client:\n  -\n", "client에 빈 항목")]
        public void Expectation_file_errors_say_where(string yaml, string expected)
        {
            var ex = Assert.Throws<InvalidDataException>(() => ExpectationFile.Parse(yaml, "e.yaml"));
            Assert.Contains(expected, ex.Message);
        }

        /// <summary>자기를 가리키는 목록을 키로 쓴 파일. YamlDotNet 18.1.2 전에는 노드로 읽으면 프로세스가 죽었다(CVE-2026-142212).</summary>
        [Theory]
        [InlineData("expectations:\n  - then: A = 1\n? &a [*a]\n: 1\n")]
        [InlineData("expectations:\n  - then:\n      ? &a [*a]\n      : 1\n")]
        [InlineData("expectations:\n  - then: A = 1\n---\n? &a [*a]\n: 1\n")]
        public void A_key_that_contains_itself_is_refused_before_renaming(string yaml)
        {
            var changes = new List<NameChange>();
            Assert.Throws<InvalidDataException>(() => ExpectationText.Rewrite(yaml, "e.yaml", d => true, (tag, item) => (tag, item), changes));
            Assert.Empty(changes);
        }

        [Fact]
        public async Task Runner_checks_tags_and_workflows_against_the_running_device()
        {
            await using var host = await StartSampleAsync();
            var file = ExpectationFile.Parse(
                "expectations:\n" +
                "  - then: NO_SUCH.TAG = 1\n" +
                "  - device: OTHER\n    then: EQ01_STATUS.MODE = 1\n" +
                "  - then: EQ01_STATUS.NOPE = 1\n" +
                "run:\n  - workflow: missing\n");
            using var runner = new ExpectationRunner(file, host);
            var problems = runner.Check();
            Assert.Contains(problems, p => p.Contains("1번째 기대") && p.Contains("'NO_SUCH'가 없다"));
            Assert.Contains(problems, p => p.Contains("2번째 기대") && p.Contains("'OTHER'가 없다"));
            Assert.Contains(problems, p => p.Contains("3번째 기대") && p.Contains("항목 'NOPE'가 없다"));
            Assert.Contains(problems, p => p.StartsWith("run missing: ") && p.Contains("워크플로우가 없다"));
            Assert.Throws<InvalidOperationException>(() => runner.Start());
        }

        /// <summary>
        /// 장치가 여럿일 때 device는 맨 위에 한 번만 적어도 된다. 적지 않았으면 이름 앞의 장치 이름이나 그 이름이 있는 하나뿐인 장치로 읽고,
        /// 정할 수 없으면 어디에 무엇을 적는지 한 번만 알린다(8B 모델은 "device를 적어야 한다"만 보고 이름마다 앞에 UNLOADER.를 붙이며 시간을 다 썼다).
        /// </summary>
        [Fact]
        public async Task Device_is_written_once_or_found_from_the_names()
        {
            var settings = EmulatorSettings.Load(TestSupport.Sample("scenario", "emulator.yaml"));
            foreach (var d in settings.Devices) d.Port = 0;
            await using var host = await EmulatorHost.StartAsync(settings);

            const string Steps = "client:\n  - write: OPERATOR_CALL_EVENT_BLOCK.OPERATOR_CALL_EVENT = 5\n  - wait: OPERATOR_CALL_EVENT_BLOCK.OPERATOR_CALL_EVENT = 0\n" +
                                 "expectations:\n  - when: OPERATOR_CALL_EVENT_BLOCK.OPERATOR_CALL_EVENT = 5\n    then: OPERATOR_CALL_EVENT_BLOCK.OPERATOR_CALL_EVENT = 0\n";
            using (var runner = new ExpectationRunner(ExpectationFile.Parse(Steps), host))
                Assert.EndsWith(": 어느 장치인지 적지 않았다. 파일 맨 위(name 아래)에 한 줄을 넣는다: device: 장치이름 (띄운 장치 LOADER, MAIN, UNLOADER 가운데 하나). " +
                                "모든 기대와 client 단계에 쓰이고, 다른 장치를 보는 기대나 단계에는 그 안에 device를 따로 적는다.", Assert.Single(runner.Check()));

            var top = ExpectationFile.Parse("name: x\ndevice: UNLOADER\n" + Steps + "    device: MAIN\n");
            Assert.Equal(new[] { "UNLOADER", "UNLOADER", "MAIN" }, top.Client.Select(c => c.Device).Concat(top.Expectations.Select(e => e.Device)));
            using (var runner = new ExpectationRunner(top, host)) Assert.Empty(runner.Check());

            var before = ExpectationFile.Parse(Steps.Replace("OPERATOR_CALL_EVENT_BLOCK.", "UNLOADER.OPERATOR_CALL_EVENT_BLOCK."));
            using (var runner = new ExpectationRunner(before, host))
            {
                Assert.Empty(runner.Check());
                Assert.All(before.Client.Select(c => c.Device).Concat(before.Expectations.Select(e => e.Device)), d => Assert.Equal("UNLOADER", d));
                Assert.Equal("OPERATOR_CALL_EVENT_BLOCK.OPERATOR_CALL_EVENT = 5", before.Client[0].Write);
                Assert.Equal("OPERATOR_CALL_EVENT_BLOCK.OPERATOR_CALL_EVENT = 0", before.Expectations[0].Then);
                Assert.Equal("기대 파일의 UNLOADER.OPERATOR_CALL_EVENT_BLOCK.OPERATOR_CALL_EVENT는 장치 UNLOADER의 OPERATOR_CALL_EVENT_BLOCK.OPERATOR_CALL_EVENT로 읽었다(장치 이름은 device에 적는다).",
                    Assert.Single(runner.Notes).Text);
            }

            var only = ExpectationFile.Parse("client:\n  - write: REQUEST_PORT_STATE_BLOCK.REQUEST_PORT_STATE = 3\n  - delay: 1s\n");
            using (var runner = new ExpectationRunner(only, host))
            {
                var owners = settings.Devices.Where(d => Tags.TagCatalog.Load(settings.Resolve(d.MapFile)!, null, null).FindBlock("REQUEST_PORT_STATE_BLOCK") != null).Select(d => d.Name).ToList();
                Assert.Equal(owners.Count == 1 ? 0 : 1, runner.Check().Count);
                Assert.Equal(owners.Count == 1 ? owners[0] : null, only.Client[0].Device);
                Assert.Null(only.Client[1].Device);
            }

            using (var runner = new ExpectationRunner(ExpectationFile.Parse("device: EQ01\n" + Steps), host))
                Assert.All(runner.Check(), p => Assert.EndsWith("띄운 장치 중에 'EQ01'가 없다. 띄운 장치: LOADER, MAIN, UNLOADER.", p));
        }

        /// <summary>
        /// 기대 파일에 항목 이름만 적으면(8K 모델이 그랬다) 그 항목이 있는 블록 하나로 읽고, 무엇으로 읽었는지 남긴다.
        /// 그 이름의 항목이 있는 블록이 둘 이상이면 그대로 두고 검사가 없는 태그로 알린다.
        /// </summary>
        [Fact]
        public async Task Runner_reads_a_bare_item_name_as_the_one_block_that_has_it()
        {
            await using (var host = await StartSampleAsync())
            {
                var file = ExpectationFile.Parse(
                    "client:\n  - write: QTY = 7\n  - wait: QTY = 7\n" +
                    "expectations:\n  - when: QTY = 7\n    then: REPLY = {QTY}\n  - never: LOT_START_REQ.LOT_ID = X\n");
                using var runner = new ExpectationRunner(file, host);
                Assert.Empty(runner.Check());
                Assert.Equal("LOT_START_REQ.QTY = 7", file.Client[0].Write);
                Assert.Equal("LOT_START_REQ.QTY = 7", file.Client[1].Wait);
                Assert.Equal("LOT_START_REQ.QTY = 7", file.Expectations[0].When);
                Assert.Equal("LOT_START_REPLY.REPLY = {LOT_START_REQ.QTY}", file.Expectations[0].Then);
                Assert.Equal("LOT_START_REQ.LOT_ID = X", file.Expectations[1].Never);
                Assert.Equal(new[] { "기대 파일의 QTY는 LOT_START_REQ.QTY로 읽었다(항목 이름만 적으면 그 항목이 있는 블록을 찾는다).",
                                     "기대 파일의 REPLY는 LOT_START_REPLY.REPLY로 읽었다(항목 이름만 적으면 그 항목이 있는 블록을 찾는다)." },
                    runner.Notes.Select(n => n.Text));
            }

            var folder = Path.Combine(Path.GetTempPath(), "nexa-bare-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                File.WriteAllText(Path.Combine(folder, "M.xml"),
                    "<Root><Block Name='A' DeviceCode='D' HeadDevice='100'><Item Name='REQ' Offset='0' Points='1' Representation='I' /></Block>" +
                    "<Block Name='B' DeviceCode='D' HeadDevice='200'><Item Name='REQ' Offset='0' Points='1' Representation='I' /></Block></Root>");
                var yaml = Path.Combine(folder, "emulator.yaml");
                File.WriteAllText(yaml, "devices:\n  - name: EQ\n    listenAddress: 127.0.0.1\n    port: 0\n    mapFile: M.xml\nlogs:\n  enabled: false\n");
                await using var host = await EmulatorHost.StartAsync(EmulatorSettings.Load(yaml));
                var file = ExpectationFile.Parse("expectations:\n  - then: REQ = 1\n");
                using var runner = new ExpectationRunner(file, host);
                Assert.Contains(runner.Check(), p => p.Contains("'REQ'가 없다"));
                Assert.Equal("REQ = 1", file.Expectations[0].Then);
                Assert.Empty(runner.Notes);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>샘플 장치에 MC로 LOT 시작을 요청하고, 맞는 기대는 통과·틀린 기대는 실패, 끝나면 일찍 닫고 JUnit·TRX로 낸다.</summary>
        [Fact]
        public async Task Runner_passes_and_fails_expectations_from_client_writes_and_reports_junit_and_trx()
        {
            await using var host = await StartSampleAsync();
            var device = host.Devices.Single().Device!;
            await TestSupport.EventuallyAsync(() => device.ReadItem("EQ01_STATUS", "MODE") == "1", "시작 워크플로우가 MODE를 쓴다");

            using var runner = new ExpectationRunner(ExpectationFile.Parse(Handshake), host);
            Assert.Empty(runner.Check());
            runner.Start();

            using var client = await McTestClient.ConnectAsync(device.LocalEndPoint!.Port);
            var request = new List<ushort> { 1 };
            request.AddRange(ItemCodec.Encode(ItemRepresentation.A, "LOT-0001", 10));
            request.Add(25);
            await client.WriteWordsAsync(McTestClient.D, 2000, request.ToArray());

            var started = DateTimeOffset.Now;
            var report = await runner.RunAsync(null, CancellationToken.None);
            Assert.True(DateTimeOffset.Now - started < TimeSpan.FromSeconds(10), "모두 정해지면 timeout(20s)을 기다리지 않고 끝난다");
            Assert.Equal("모두 정해졌다", report.Ending);
            Assert.Equal(4, report.Results.Count);
            Assert.Equal(1, report.FailedCount);

            var handshake = report.Results[0];
            Assert.True(handshake.Passed, string.Join(" / ", handshake.Failures));
            Assert.Equal(1, handshake.Occurred);
            Assert.Equal(1, handshake.Satisfied);
            Assert.Contains(handshake.Log, l => l.Contains(" when 참(1번째): EQ01_LOT_START_REQ.REQ = 1"));
            Assert.Contains(handshake.Log, l => l.Contains(" then 참, ") && l.Contains("EQ01_LOT_START_REPLY.RESULT = 1"));
            Assert.True(report.Results[1].Passed);
            Assert.True(report.Results[2].Passed);
            var wrong = report.Results[3];
            Assert.False(wrong.Passed);
            Assert.Contains("300ms 안에 then이 참이 되지 않았다. 마지막 값: EQ01_LOT_START_REPLY.RESULT = 1", wrong.Failures[0]);
            Assert.StartsWith("실패: 틀린 기대(RESULT 9) (0/1) — ", wrong.Summary);
            Assert.Equal("기대 4개 중 3개 통과, 1개 실패(모두 정해졌다, ", report.Summary.Substring(0, report.Summary.LastIndexOf(", ", StringComparison.Ordinal) + 2));

            var junit = XDocument.Parse(ExpectationReportWriter.ToJUnit(report));
            var suite = junit.Root!.Element("testsuite")!;
            Assert.Equal("LOT 시작", (string)suite.Attribute("name")!);
            Assert.Equal("4", (string)suite.Attribute("tests")!);
            Assert.Equal("1", (string)suite.Attribute("failures")!);
            var cases = suite.Elements("testcase").ToList();
            Assert.Equal(report.Results.Select(r => r.Name), cases.Select(c => (string)c.Attribute("name")!));
            Assert.All(cases, c => Assert.Equal("NexaEmulator.EQ01_PLC", (string)c.Attribute("classname")!));
            var failure = Assert.Single(cases.Where(c => c.Element("failure") != null)).Element("failure")!;
            Assert.Contains("300ms 안에", (string)failure.Attribute("message")!);

            XNamespace t = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
            var trx = XDocument.Parse(ExpectationReportWriter.ToTrx(report));
            var results = trx.Root!.Element(t + "Results")!.Elements(t + "UnitTestResult").ToList();
            Assert.Equal(new[] { "Passed", "Passed", "Passed", "Failed" }, results.Select(r => (string)r.Attribute("outcome")!));
            var counters = trx.Root.Element(t + "ResultSummary")!.Element(t + "Counters")!;
            Assert.Equal("4", (string)counters.Attribute("total")!);
            Assert.Equal("1", (string)counters.Attribute("failed")!);
            Assert.Equal("Failed", (string)trx.Root.Element(t + "ResultSummary")!.Attribute("outcome")!);
            var ids = trx.Root.Element(t + "TestDefinitions")!.Elements(t + "UnitTest").Select(u => (string)u.Attribute("id")!).ToList();
            Assert.Equal(results.Select(r => (string)r.Attribute("testId")!), ids);
            Assert.Equal(ids, XDocument.Parse(ExpectationReportWriter.ToTrx(report)).Root!.Element(t + "TestDefinitions")!.Elements(t + "UnitTest").Select(u => (string)u.Attribute("id")!));
        }

        [Fact]
        public async Task Never_fails_when_it_happens_and_run_starts_a_workflow_and_count_must_be_reached()
        {
            await using var host = await StartSampleAsync();
            var device = host.Devices.Single().Device!;
            await TestSupport.EventuallyAsync(() => device.ReadItem("EQ01_SIGNAL", "READY") == "1", "시작 워크플로우가 READY를 쓴다");
            var file = ExpectationFile.Parse(
                "timeout: 1500ms\n" +
                "run:\n  - workflow: reference\n    delay: 100ms\n" +
                "expectations:\n" +
                "  - name: 바쁨 비트를 켜지 않는다\n    never: EQ01_SIGNAL.BUSY = 1\n" +
                "  - name: REQ가 두 번\n    when: EQ01_LOT_START_REQ.REQ = 1\n    then: EQ01_LOT_START_REPLY.REPLY = 1\n    count: 2\n" +
                "  - name: 일어나지 않아도 된다\n    when: EQ01_LOT_START_REQ.REQ = 1\n    then: EQ01_LOT_START_REPLY.REPLY = 1\n    count: 0\n");
            using var runner = new ExpectationRunner(file, host);
            var messages = new List<string>();
            runner.Message += (d, m) => { lock (messages) messages.Add(d + " " + m); };
            var report = await runner.RunAsync(null, CancellationToken.None);

            Assert.Equal("제한 시간 1.5s이 지났다", report.Ending);
            lock (messages) Assert.Contains("EQ01_PLC 워크플로우 실행: 참고: 워크플로우 기능 모음", messages);
            var never = report.Results[0];
            Assert.False(never.Passed);
            Assert.Matches(@"^\d\d:\d\d:\d\d\.\d{3}에 참이 됐다: EQ01_SIGNAL\.BUSY = 1 ", never.Failures[0]);
            Assert.Equal("실패: 바쁨 비트를 켜지 않는다 — " + never.Failures[0], never.Summary);
            Assert.False(report.Results[1].Passed);
            Assert.Equal("when이 2번 참이 돼야 하는데 0번이었다.", report.Results[1].Failures.Single());
            Assert.True(report.Results[2].Passed);
        }

        [Fact]
        public async Task Placeholders_in_then_take_the_value_at_the_moment_when_became_true()
        {
            await using var host = await StartSampleAsync();
            var device = host.Devices.Single().Device!;
            var file = ExpectationFile.Parse(
                "timeout: 60s\n" +
                "expectations:\n" +
                "  - name: 응답 수량은 요청 수량\n    when: EQ01_LOT_START_REQ.REQ = 1\n    then: EQ01_LOT_START_REPLY.RESULT = {EQ01_LOT_START_REQ.QTY}\n    within: 30s\n");
            using var runner = new ExpectationRunner(file, host);
            runner.Start();
            device.WriteItem("EQ01_LOT_START_REQ", "QTY", "7");
            device.WriteItem("EQ01_LOT_START_REQ", "REQ", "1");
            device.WriteItem("EQ01_LOT_START_REQ", "QTY", "8"); // when 뒤에 바뀐 값은 보지 않는다
            // 러너가 멈칫해도 되게 within을 넉넉히 둔다(1초일 때 CI에서 한 번 넘겼다). then이 참이 되면 바로 끝난다.
            device.WriteItem("EQ01_LOT_START_REPLY", "RESULT", "8");
            await Task.Delay(100);
            device.WriteItem("EQ01_LOT_START_REPLY", "RESULT", "7");
            var report = await runner.RunAsync(null, CancellationToken.None);
            Assert.True(report.Passed, string.Join(" / ", report.Results.SelectMany(r => r.Failures)));
            Assert.Contains(report.Results[0].Log, l => l.Contains("EQ01_LOT_START_REPLY.RESULT = 7 (= 7 → 참)"));
        }

        /// <summary>콘솔 모드 --expect: 종료 코드 4와 결과 파일, 기대 파일이 틀리면 2.</summary>
        [Fact]
        public async Task Console_expect_mode_exits_with_4_on_failure_and_writes_the_report()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-expect-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                File.Copy(TestSupport.Sample("EQ01_PLC_MAP.xml"), Path.Combine(folder, "EQ01_PLC_MAP.xml"));
                var yaml = Path.Combine(folder, "emulator.yaml");
                File.WriteAllText(yaml, "devices:\n  - name: EQ01_PLC\n    listenAddress: 127.0.0.1\n    port: 0\n    mapFile: EQ01_PLC_MAP.xml\nlogs:\n  enabled: false\n"); // 사용자의 기록 폴더에 쓰지 않는다
                var expect = Path.Combine(folder, "smoke.expect.yaml");
                File.WriteAllText(expect,
                    "name: 연기 시험\ntimeout: 10s\nexpectations:\n" +
                    "  - name: 응답은 0에서 시작\n    then: LOT_START_REPLY.REPLY = 0\n" +
                    "  - name: 아무도 쓰지 않는 응답\n    then: LOT_START_REPLY.REPLY = 1\n    within: 200ms\n");
                var reportPath = Path.Combine(folder, "out", "result.xml");

                var output = new StringWriter();
                var options = HeadlessOptions.Parse(new[] { yaml, "--expect", expect, "--report", reportPath });
                var code = await HeadlessRunner.RunAsync(options, TextWriter.Synchronized(output), CancellationToken.None);

                Assert.Equal(HeadlessExitCode.ExpectationFailed, code);
                var text = output.ToString();
                Assert.Contains("기대 시험 연기 시험: 기대 2개, 길어도 10s 본다", text);
                Assert.Contains("[EQ01_PLC] 통과: 응답은 0에서 시작 (1/1)", text);
                Assert.Contains("[EQ01_PLC] 실패: 실패: 아무도 쓰지 않는 응답 (0/1) — 시작 뒤 200ms 안에 then이 참이 되지 않았다.", text);
                Assert.Contains("실패: 기대 2개 중 1개 통과, 1개 실패(모두 정해졌다", text);
                Assert.Contains("JUnit XML 결과 " + reportPath, text);
                Assert.EndsWith("끝." + Environment.NewLine, text);
                var suite = XDocument.Load(reportPath).Root!.Element("testsuite")!;
                Assert.Equal("1", (string)suite.Attribute("failures")!);

                File.WriteAllText(expect, "expectations:\n  - then: NO_SUCH = 1\n");
                output = new StringWriter();
                code = await HeadlessRunner.RunAsync(options, TextWriter.Synchronized(output), CancellationToken.None);
                Assert.Equal(HeadlessExitCode.Settings, code);
                Assert.Contains("오류: 기대 파일: 1번째 기대(NO_SUCH = 1 (3s 안))", output.ToString());

                File.WriteAllText(expect, "expectations: [\n");
                output = new StringWriter();
                code = await HeadlessRunner.RunAsync(options, TextWriter.Synchronized(output), CancellationToken.None);
                Assert.Equal(HeadlessExitCode.Settings, code);
                Assert.Matches(new Regex("오류: 기대 파일을 읽지 못했다\\(.*smoke\\.expect\\.yaml\\): smoke\\.expect\\.yaml \\d+행"), output.ToString());
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>끝까지 보지 못했거나 결과 파일을 못 쓰면 실패가 없어도 0이 아니다.</summary>
        [Fact]
        public async Task Console_expect_mode_does_not_pass_when_stopped_or_when_the_report_is_not_written()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-expect-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                File.Copy(TestSupport.Sample("EQ01_PLC_MAP.xml"), Path.Combine(folder, "EQ01_PLC_MAP.xml"));
                var yaml = Path.Combine(folder, "emulator.yaml");
                File.WriteAllText(yaml, "devices:\n  - name: EQ01_PLC\n    listenAddress: 127.0.0.1\n    port: 0\n    mapFile: EQ01_PLC_MAP.xml\nlogs:\n  enabled: false\n"); // 사용자의 기록 폴더에 쓰지 않는다
                var expect = Path.Combine(folder, "never.expect.yaml");
                File.WriteAllText(expect, "timeout: 60s\nexpectations:\n  - never: LOT_START_REPLY.REPLY = 1\n");

                foreach (var name in new[] { "stopped.xml", "stopped.trx" })
                {
                    var path = Path.Combine(folder, name);
                    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                    var stopped = await HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { yaml, "--expect", expect, "--report", path }), new StringWriter(), stop.Token);
                    Assert.Equal(HeadlessExitCode.Stopped, stopped);
                    var root = XDocument.Load(path).Root!;
                    if (name.EndsWith(".trx", StringComparison.Ordinal))
                        Assert.Equal("Aborted", (string)root.Elements().Single(e => e.Name.LocalName == "ResultSummary").Attribute("outcome")!);
                    else
                        Assert.Equal("1", (string)root.Attribute("errors")!);
                }

                // 결과 파일 자리에 폴더가 있어 쓸 수 없다.
                var output = new StringWriter();
                var code = await HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { yaml, "--expect", expect, "--report", folder, "--seconds", "1" }), output, CancellationToken.None);
                Assert.Equal(HeadlessExitCode.ReportFailed, code);
                Assert.Contains("오류: 결과 파일을 쓰지 못했다", output.ToString());
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// 읽지 못한 워크플로우를 두고 돌린 기대 시험이 그 말 없이 "when이 0번이었다"로만 실패해, 8B 모델은 워크플로우는 맞고 시험 환경이 잘못됐다고 보았다.
        /// </summary>
        [Fact]
        public async Task A_failed_run_names_the_workflow_that_does_not_run_and_says_that_nobody_wrote()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-expect-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(folder, "workflows"));
            try
            {
                File.Copy(TestSupport.Sample("EQ01_PLC_MAP.xml"), Path.Combine(folder, "EQ01_PLC_MAP.xml"));
                var yaml = Path.Combine(folder, "emulator.yaml");
                File.WriteAllText(yaml, "devices:\n  - name: EQ01_PLC\n    listenAddress: 127.0.0.1\n    port: 0\n    mapFile: EQ01_PLC_MAP.xml\n    workflowFolder: workflows\nlogs:\n  enabled: false\n");
                File.WriteAllText(Path.Combine(folder, "workflows", "reply.workflow"),
                    "{ \"id\": \"reply\", \"trigger\": { \"on\": \"write\", \"tag\": \"LOT_START_REQ\", \"item\": \"REQ\", \"value\": \"1\" }, \"nodes\": [ { \"id\": \"a\", \"type\": \"plc.none\" } ], \"edges\": [] }");
                var expect = Path.Combine(folder, "reply.expect.yaml");
                const string Reply = "expectations:\n  - when: LOT_START_REQ.REQ = 1\n    then: LOT_START_REPLY.REPLY = 1\n    within: 200ms\n";
                async Task<string> RunAsync(string text)
                {
                    File.WriteAllText(expect, "timeout: 500ms\n" + text);
                    var output = new StringWriter();
                    var code = await HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { yaml, "--expect", expect, "--free-ports" }), TextWriter.Synchronized(output), CancellationToken.None);
                    Assert.True(code == HeadlessExitCode.ExpectationFailed, output.ToString());
                    return output.ToString();
                }

                const string Hint = "client 단계가 없다. 시험이 신호를 쓰게 하려면 expectations 옆에 적는다: ";
                const string Client = "client: [ { device: EQ01_PLC, write: \"LOT_START_REQ.REQ = 1\" } ]";
                var failed = await RunAsync(Reply);
                Assert.Contains("[EQ01_PLC] 오류: 돌지 않는 워크플로우 reply.workflow: ", failed);
                Assert.Contains("'plc.none'", failed);
                Assert.Contains("0번이었다. 이 기대 파일에는 클라이언트처럼 쓰는 " + Hint + Client, failed);

                failed = await RunAsync(Reply + Client + "\n"); // 알려 준 글 그대로 읽힌다
                Assert.DoesNotContain(Hint, failed);
                Assert.Contains("안에 then이 참이 되지 않았다", failed);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// 상대 경로의 고르기가 지금 폴더에서 맞는 것이 없으면 설정 파일 폴더에서 찾는다. 저장소 맨 위에서 돌린 CI가
        /// 아무것도 시험하지 않고 통과하지 않게 한다. 두 곳 다 없으면 두 곳을 적고 경고 뒤 0이다(키트의 자동 검사).
        /// </summary>
        [Fact]
        public async Task Relative_patterns_also_look_in_the_settings_folder()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-expect-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                File.Copy(TestSupport.Sample("EQ01_PLC_MAP.xml"), Path.Combine(folder, "EQ01_PLC_MAP.xml"));
                var yaml = Path.Combine(folder, "emulator.yaml");
                File.WriteAllText(yaml, "devices:\n  - name: EQ01_PLC\n    listenAddress: 127.0.0.1\n    port: 0\n    mapFile: EQ01_PLC_MAP.xml\nlogs:\n  enabled: false\n");
                var unique = "zz" + Guid.NewGuid().ToString("N").Substring(0, 8);
                File.WriteAllText(Path.Combine(folder, unique + "-a.expect.yaml"), "timeout: 10s\nexpectations:\n  - name: 응답은 0\n    then: LOT_START_REPLY.REPLY = 0\n    within: 500ms\n");
                File.WriteAllText(Path.Combine(folder, unique + "-b.expect.yaml"), "timeout: 10s\nexpectations:\n  - name: 아무도 쓰지 않는 응답\n    then: LOT_START_REPLY.REPLY = 1\n    within: 200ms\n");
                Assert.Empty(Directory.GetFiles(Environment.CurrentDirectory, unique + "*"));

                var output = new StringWriter();
                var code = await HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { yaml, "--expect", unique + "-*.expect.yaml" }), TextWriter.Synchronized(output), CancellationToken.None);
                var text = output.ToString();
                Assert.True(code == HeadlessExitCode.ExpectationFailed, text);
                Assert.Contains("지금 폴더에 맞는 기대 파일이 없어 설정 파일 폴더에서 찾았다: " + Path.Combine(folder, unique + "-*.expect.yaml"), text);
                Assert.Contains("실패: 기대 파일 2개 중 1개 통과 (기대 2개 중 1개 통과)", text);

                output = new StringWriter();
                Assert.Equal(HeadlessExitCode.Ok,
                    await HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { yaml, "--expect", "nothing-" + unique + "-*.expect.yaml" }), TextWriter.Synchronized(output), CancellationToken.None));
                Assert.Contains("경고: 기대 파일이 없다(" + Path.Combine(Environment.CurrentDirectory, "nothing-" + unique + "-*.expect.yaml") + ", " +
                                Path.Combine(folder, "nothing-" + unique + "-*.expect.yaml") + "에 맞는 파일)", output.ToString());
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// 화면의 기대 시험: 늘 빈 포트에 따로 띄우므로 설정의 포트를 누가 쓰고 있어도 돈다. 요약 한 줄, 결과 줄,
        /// 자세한 내용(통과하지 못했으면 진행 기록까지)을 만든다.
        /// </summary>
        [Fact]
        public async Task Window_runs_expectations_on_free_ports_and_summarises_them()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-expect-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var taken = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            taken.Start();
            try
            {
                var port = ((System.Net.IPEndPoint)taken.LocalEndpoint).Port;
                File.Copy(TestSupport.Sample("EQ01_PLC_MAP.xml"), Path.Combine(folder, "EQ01_PLC_MAP.xml"));
                var yaml = Path.Combine(folder, "emulator.yaml");
                File.WriteAllText(yaml, "devices:\n  - name: EQ01_PLC\n    listenAddress: 127.0.0.1\n    port: " + port + "\n    mapFile: EQ01_PLC_MAP.xml\n");
                var a = Path.Combine(folder, "a.expect.yaml");
                File.WriteAllText(a, "name: 첫째\ntimeout: 10s\nclient:\n  - write: LOT_START_REQ.QTY = 7\n  - wait: LOT_START_REQ.QTY = 7\nexpectations:\n  - name: 응답은 0\n    then: LOT_START_REPLY.REPLY = 0\n");
                File.WriteAllText(Path.Combine(folder, "c.expect.yaml"), "timeout: 10s\nexpectations:\n  - name: 아무도 쓰지 않는 응답\n    then: LOT_START_REPLY.REPLY = 1\n    within: 200ms\n");
                Assert.Equal(new[] { a, Path.Combine(folder, "c.expect.yaml") }, WindowExpectations.FilesNear(yaml));
                Assert.Equal(Path.Combine(folder, "*.expect.yaml"), WindowExpectations.AllNear(yaml));

                var one = await WindowExpectations.RunAsync(yaml, a);
                Assert.True(one.Passed, one.Output);
                Assert.Contains("빈 포트로 따로 띄운다", one.Output);
                Assert.StartsWith("기대 2개 중 2개 통과, 0개 실패(모두 정해졌다", one.Summary);
                Assert.Contains("[EQ01_PLC] 통과: 응답은 0 (1/1)", one.Detail);
                Assert.DoesNotContain("진행 기록:", one.Detail);
                Assert.DoesNotContain("클라이언트 쓰기:", one.Detail);
                Assert.False(Directory.Exists(Path.Combine(folder, "logs")), "빈 포트로 띄우면 기록 파일을 남기지 않는다");

                var all = await WindowExpectations.RunAsync(yaml, WindowExpectations.AllNear(yaml));
                Assert.Equal(HeadlessExitCode.ExpectationFailed, all.Code);
                Assert.Equal("기대 파일 2개 중 1개 통과 (기대 3개 중 2개 통과)", all.Summary);
                Assert.Contains("종료 코드 4: 실패한 기대가 있다\n진행 기록:\n", all.Detail);
                Assert.Contains("── 기대 파일 2/2: c.expect.yaml", all.Detail);
                Assert.DoesNotContain("Ctrl+C", all.Detail);

                var missing = await WindowExpectations.RunAsync(yaml, Path.Combine(folder, "nope.expect.yaml"));
                Assert.Equal(HeadlessExitCode.Settings, missing.Code);
                Assert.Contains("nope.expect.yaml", missing.Summary);
                Assert.Contains("종료 코드 2: 설정·워크플로우·기대 파일 오류", missing.Detail);
            }
            finally
            {
                taken.Stop();
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// 맨 끝 폴더를 **로 적으면 하위 폴더의 기대 파일도 고른다(키트의 자동 검사가 쓴다: 모델이 워크플로우 폴더에 쓴 기대 파일도 돌린다).
        /// 그 폴더 것이 먼저, 하위 폴더는 이름 순. 숨은 폴더와 다른 설정 파일이 있는 폴더(다른 설비)는 보지 않는다.
        /// </summary>
        [Fact]
        public void Double_star_folder_also_picks_expect_files_in_subfolders_but_not_other_setups()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-deep-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(folder, "workflows", "EQ01", "more"));
                Directory.CreateDirectory(Path.Combine(folder, "other"));
                Directory.CreateDirectory(Path.Combine(folder, ".nexacoder"));
                foreach (var file in new[] { "b.expect.yaml", "a.expect.yaml", "notes.yaml", @"workflows\EQ01\c.expect.yaml", @"workflows\EQ01\x.workflow",
                             @"workflows\EQ01\more\d.expect.yaml", @"other\emulator.yaml", @"other\e.expect.yaml", @".nexacoder\f.expect.yaml" })
                    File.WriteAllText(Path.Combine(folder, file), "x: 1\n");

                string Relative(string path) => path.Substring(folder.Length + 1).Replace('\\', '/');
                Assert.Equal(new[] { "a.expect.yaml", "b.expect.yaml", "workflows/EQ01/c.expect.yaml", "workflows/EQ01/more/d.expect.yaml" },
                    ExpectationFile.Resolve(Path.Combine(folder, "**", "*.expect.yaml")).Select(Relative));
                // **가 없으면 전처럼 그 폴더 바로 안만 본다.
                Assert.Equal(new[] { "a.expect.yaml", "b.expect.yaml" }, ExpectationFile.Resolve(Path.Combine(folder, "*.expect.yaml")).Select(Relative));
                // 이름에 * ?가 없어도 **면 하위 폴더에서 그 이름을 모두 찾는다. 나눔표는 /도 된다.
                Assert.True(ExpectationFile.IsPattern("**/c.expect.yaml"));
                Assert.Equal(new[] { "workflows/EQ01/c.expect.yaml" }, ExpectationFile.Resolve(folder + "/**/c.expect.yaml").Select(Relative));
                Assert.Equal(Path.Combine(folder, "**", "*.expect.yaml"), ExpectationFile.FullPath(folder + "/workflows/../**/*.expect.yaml"));
                // **는 맨 끝 폴더로만 쓴다.
                var middle = Assert.Throws<ArgumentException>(() => ExpectationFile.Resolve(Path.Combine(folder, "**", "EQ01", "*.expect.yaml")));
                Assert.Contains("맨 끝 폴더를 **로", middle.Message);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// --expect에 * ?를 쓰면 그 폴더 바로 안의 맞는 파일을 이름 순으로 하나씩 돌린다. 파일마다 새로 띄워 앞 파일이 쓴 값이 남지 않고,
        /// 결과 파일에는 모두 들어간다. 맞는 파일이 없으면 띄우지 않고 경고만 하고 0으로 끝난다.
        /// </summary>
        [Fact]
        public async Task Console_expect_mode_runs_every_file_a_pattern_matches_on_a_fresh_device()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-expect-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(folder, "old"));
            try
            {
                File.Copy(TestSupport.Sample("EQ01_PLC_MAP.xml"), Path.Combine(folder, "EQ01_PLC_MAP.xml"));
                var yaml = Path.Combine(folder, "emulator.yaml");
                File.WriteAllText(yaml, "devices:\n  - name: EQ01_PLC\n    listenAddress: 127.0.0.1\n    port: 0\n    mapFile: EQ01_PLC_MAP.xml\nlogs:\n  enabled: false\n");
                File.WriteAllText(Path.Combine(folder, "b.expect.yaml"), "timeout: 10s\nexpectations:\n  - name: 앞 파일이 쓴 수량이 남지 않는다\n    then: LOT_START_REQ.QTY = 0\n    within: 500ms\n");
                File.WriteAllText(Path.Combine(folder, "a.expect.yaml"), "name: 첫째\ntimeout: 10s\nclient:\n  - write: LOT_START_REQ.QTY = 7\n  - wait: LOT_START_REQ.QTY = 7\nexpectations:\n  - name: 응답은 0\n    then: LOT_START_REPLY.REPLY = 0\n");
                File.WriteAllText(Path.Combine(folder, "c.expect.yaml"), "timeout: 10s\nexpectations:\n  - name: 아무도 쓰지 않는 응답\n    then: LOT_START_REPLY.REPLY = 1\n    within: 200ms\n");
                File.WriteAllText(Path.Combine(folder, "notes.yaml"), "x: 1\n");
                File.WriteAllText(Path.Combine(folder, "old", "d.expect.yaml"), "expectations: [\n");
                var pattern = Path.Combine(folder, "*.expect.yaml");
                var junitPath = Path.Combine(folder, "r.xml");

                var output = new StringWriter();
                var code = await HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { yaml, "--expect", pattern, "--report", junitPath }), TextWriter.Synchronized(output), CancellationToken.None);
                var text = output.ToString();
                Assert.True(code == HeadlessExitCode.ExpectationFailed, text);
                Assert.Contains("기대 파일 3개를 이름 순으로 하나씩 돌린다(파일마다 장치를 새로 띄운다): a.expect.yaml, b.expect.yaml, c.expect.yaml", text);
                Assert.Contains("── 기대 파일 2/3: b.expect.yaml", text);
                Assert.Contains("[EQ01_PLC] 통과: 앞 파일이 쓴 수량이 남지 않는다 (1/1)", text);
                Assert.Contains("실패: 기대 파일 3개 중 2개 통과 (기대 4개 중 3개 통과)", text);
                Assert.Contains("  a.expect.yaml: 기대 2개 중 2개 통과", text);
                Assert.Contains("실패:   c.expect.yaml: 기대 1개 중 0개 통과, 1개 실패", text);
                Assert.Single(Regex.Matches(text, "끝\\.").Cast<Match>());
                Assert.EndsWith("끝." + Environment.NewLine, text);

                var junit = XDocument.Load(junitPath).Root!;
                Assert.Equal("기대 파일 3개", (string)junit.Attribute("name")!);
                Assert.Equal(("4", "1", "0"), ((string)junit.Attribute("tests")!, (string)junit.Attribute("failures")!, (string)junit.Attribute("errors")!));
                Assert.Equal(new[] { "첫째", "b.expect.yaml", "c.expect.yaml" }, junit.Elements("testsuite").Select(s => (string)s.Attribute("name")!));

                // TRX는 시험 이름 앞에 기대 파일 이름을 붙여 id가 겹치지 않는다.
                var trxPath = Path.Combine(folder, "r.trx");
                Assert.Equal(HeadlessExitCode.ExpectationFailed, await HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { yaml, "--expect", pattern, "--report", trxPath }), new StringWriter(), CancellationToken.None));
                XNamespace t = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
                var trx = XDocument.Load(trxPath).Root!;
                var results = trx.Element(t + "Results")!.Elements(t + "UnitTestResult").ToList();
                Assert.Equal(new[] { "첫째: 클라이언트 단계", "첫째: 응답은 0", "b.expect.yaml: 앞 파일이 쓴 수량이 남지 않는다", "c.expect.yaml: 아무도 쓰지 않는 응답" },
                    results.Select(r => (string)r.Attribute("testName")!));
                Assert.Equal(4, results.Select(r => (string)r.Attribute("testId")!).Distinct().Count());
                var counters = trx.Element(t + "ResultSummary")!.Element(t + "Counters")!;
                Assert.Equal(("4", "3", "1"), ((string)counters.Attribute("total")!, (string)counters.Attribute("passed")!, (string)counters.Attribute("failed")!));

                // 맞는 파일이 없으면 띄우지 않는다.
                output = new StringWriter();
                Assert.Equal(HeadlessExitCode.Ok, await HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { yaml, "--expect", Path.Combine(folder, "*.nothing.yaml") }), output, CancellationToken.None));
                Assert.Contains("경고: 기대 파일이 없다(" + Path.Combine(folder, "*.nothing.yaml") + "에 맞는 파일): 시험할 것이 없어 띄우지 않고 끝낸다.", output.ToString());
                Assert.DoesNotContain("끝.", output.ToString());

                output = new StringWriter();
                Assert.Equal(HeadlessExitCode.Settings, await HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { yaml, "--expect", Path.Combine(folder, "o*", "*.expect.yaml") }), output, CancellationToken.None));
                Assert.Contains("* ?는 파일 이름에만 쓴다", output.ToString());

                // 맞는 파일 가운데 하나라도 읽지 못하면 띄우기 전에 끝낸다.
                File.WriteAllText(Path.Combine(folder, "e.expect.yaml"), "expectations: [\n");
                output = new StringWriter();
                Assert.Equal(HeadlessExitCode.Settings, await HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { yaml, "--expect", pattern }), output, CancellationToken.None));
                Assert.Contains("e.expect.yaml): e.expect.yaml", output.ToString());
                Assert.DoesNotContain("기대 시험", output.ToString());
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>samples/emulator.expect.yaml은 샘플 설정에서 통과한다(CI도 dist로 같은 것을 돌린다).</summary>
        [Fact]
        public async Task Sample_expectations_pass_against_the_sample_settings()
        {
            var file = ExpectationFile.Load(TestSupport.Sample("emulator.expect.yaml"));
            await using var host = await StartSampleAsync("emulator.yaml");
            using var runner = new ExpectationRunner(file, host);
            Assert.Empty(runner.Check());
            var report = await runner.RunAsync(null, CancellationToken.None);
            Assert.True(report.Passed, string.Join(" / ", report.Results.Where(r => !r.Passed).Select(r => r.Summary)));
            Assert.Equal("모두 정해졌다", report.Ending);

            // 클라이언트 단계(쓰기 → 응답 기다림 → 내리기 → 응답 내림 기다림)가 맨 앞에, 그 쓰기로 일어난 핸드셰이크 기대가 뒤에 나온다.
            Assert.Equal((ExpectationRunner.ClientResultName, ExpectationKind.Client, 4, 4), (report.Results[0].Name, report.Results[0].Kind, report.Results[0].Occurred, report.Results[0].Satisfied));
            Assert.Equal(2, report.Results.Single(r => r.Name == "ALIVE가 1초마다 바뀐다").Satisfied);
            Assert.Equal(1, report.Results.Single(r => r.Name == "LOT 시작 요청에 3초 안에 승인 응답").Satisfied);
            Assert.Equal(1, report.Results.Single(r => r.Name == "요청을 내리면 응답도 내린다").Satisfied);
        }

        /// <summary>client 단계는 MC 프레임으로 쓰므로 source: client 트리거가 걸린다. 기대는 그 쓰기를 when으로 본다.</summary>
        [Fact]
        public async Task Client_steps_write_like_the_client_and_wait_for_the_reply()
        {
            await using var host = await StartSampleAsync();
            var device = host.Devices.Single().Device!;
            await TestSupport.EventuallyAsync(() => device.ReadItem("EQ01_STATUS", "MODE") == "1", "시작 워크플로우가 MODE를 쓴다");
            var file = ExpectationFile.Parse(
                "timeout: 20s\n" +
                "expectations:\n" +
                "  - name: 응답\n" +
                "    when: EQ01_LOT_START_REQ.REQ = 1\n" +
                "    then: EQ01_LOT_START_REPLY.REPLY = 1; EQ01_LOT_START_REPLY.RESULT = 1\n" +
                "client:\n" +
                "  - write: EQ01_LOT_START_REQ.QTY = 25; EQ01_LOT_START_REQ.REQ = 1\n" +
                "  - wait: EQ01_LOT_START_REPLY.REPLY = 1\n" +
                "    within: 3s\n" +
                "  - delay: 100ms\n" +
                "  - write: EQ01_LOT_START_REQ.REQ = 0\n" +
                "  - wait: EQ01_LOT_START_REPLY.REPLY = 0; EQ01_LOT_START_REPLY.RESULT = 0\n");
            Assert.Equal(new[] { "write EQ01_LOT_START_REQ.QTY = 25; EQ01_LOT_START_REQ.REQ = 1", "wait EQ01_LOT_START_REPLY.REPLY = 1", "delay 100ms" },
                file.Client.Take(3).Select(s => s.DisplayName));

            using var runner = new ExpectationRunner(file, host);
            var messages = new List<string>();
            runner.Message += (d, text) => { lock (messages) messages.Add(text); };
            Assert.Empty(runner.Check());
            var started = DateTimeOffset.Now;
            var report = await runner.RunAsync(null, CancellationToken.None);
            Assert.True(DateTimeOffset.Now - started < TimeSpan.FromSeconds(10), "단계가 끝나고 기대가 정해지면 일찍 끝난다");
            Assert.True(report.Passed, string.Join(" / ", report.Results.Where(r => !r.Passed).Select(r => r.Summary)));
            Assert.Equal("모두 정해졌다", report.Ending);

            var client = report.Results[0];
            Assert.Equal("통과: 클라이언트 단계 (5/5)", client.Summary);
            Assert.Equal("EQ01_PLC", client.Device);
            Assert.Contains(client.Log, l => l.EndsWith(" 쓰기: EQ01_LOT_START_REQ.QTY ← 25, .REQ ← 1"));
            Assert.Contains(client.Log, l => l.Contains(" wait 참, ") && l.EndsWith("EQ01_LOT_START_REPLY.REPLY = 1 (= 1 → 참)"));
            Assert.Contains(client.Log, l => l.EndsWith(" 쉬었다: 100ms"));
            Assert.Equal((1, 1), (report.Results[1].Occurred, report.Results[1].Satisfied));
            lock (messages) Assert.Contains("클라이언트 쓰기: EQ01_LOT_START_REQ.REQ ← 0", messages);

            var folder = Path.Combine(Path.GetTempPath(), "nexa-expect-" + Guid.NewGuid().ToString("N"));
            try
            {
                var xml = Path.Combine(folder, "r.xml");
                ExpectationReportWriter.Write(report, xml);
                Assert.Contains("name=\"클라이언트 단계\"", File.ReadAllText(xml));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task A_failed_client_step_stops_the_rest_and_fails_the_run()
        {
            await using var host = await StartSampleAsync();
            var device = host.Devices.Single().Device!;
            await TestSupport.EventuallyAsync(() => device.ReadItem("EQ01_STATUS", "MODE") == "1", "시작 워크플로우가 MODE를 쓴다");

            // 수량 0은 거절(RESULT 2)된다. 승인을 기다리는 단계가 실패하고, 요청을 내리는 단계는 하지 않는다.
            using var runner = new ExpectationRunner(ExpectationFile.Parse(
                "client:\n" +
                "  - write: EQ01_LOT_START_REQ.QTY = 0; EQ01_LOT_START_REQ.REQ = 1\n" +
                "  - wait: EQ01_LOT_START_REPLY.RESULT = 1\n" +
                "    within: 500ms\n" +
                "  - write: EQ01_LOT_START_REQ.REQ = 0\n"), host);
            var report = await runner.RunAsync(null, CancellationToken.None);
            Assert.False(report.Passed);
            var client = Assert.Single(report.Results);
            Assert.Equal((3, 1), (client.Occurred, client.Satisfied));
            Assert.StartsWith("2번째 단계(wait EQ01_LOT_START_REPLY.RESULT = 1): 500ms 안에 참이 되지 않았다. 마지막 값: ", Assert.Single(client.Failures));
            Assert.Contains("RESULT", client.Failures[0]);
            Assert.Equal("1", device.ReadItem("EQ01_LOT_START_REQ", "REQ"));

            // 제한 시간이 단계보다 먼저 오면 그 단계를 하는 중에 끝났다고 적는다.
            using var slow = new ExpectationRunner(ExpectationFile.Parse("timeout: 300ms\nclient:\n  - wait: EQ01_LOT_START_REQ.QTY = 99\n    within: 10s\n"), host);
            var late = await slow.RunAsync(null, CancellationToken.None);
            Assert.Equal("제한 시간 300ms이 지났다", late.Ending);
            Assert.Equal("1번째 단계(wait EQ01_LOT_START_REQ.QTY = 99)을 하는 중에 끝났다(제한 시간이 지났거나 멈췄다).", Assert.Single(late.Results[0].Failures));
        }

        [Fact]
        public async Task Runner_checks_client_steps_against_the_running_device()
        {
            await using var host = await StartSampleAsync();
            using var runner = new ExpectationRunner(ExpectationFile.Parse(
                "client:\n" +
                "  - write: NO_SUCH.TAG = 1\n" +
                "  - wait: EQ01_STATUS.NOPE = 1\n" +
                "  - device: OTHER\n    write: EQ01_STATUS.MODE = 1\n" +
                "  - write: EQ01_STATUS.MODE = abc\n" +
                "  - delay: 1s\n"), host);
            var problems = runner.Check();
            Assert.Contains(problems, p => p.StartsWith("1번째 client 단계(write NO_SUCH.TAG = 1) write") && p.Contains("NO_SUCH"));
            Assert.Contains(problems, p => p.StartsWith("2번째 client 단계(wait EQ01_STATUS.NOPE = 1) wait") && p.Contains("NOPE"));
            Assert.Contains(problems, p => p.StartsWith("3번째 client 단계") && p.Contains("'OTHER'가 없다"));
            Assert.Contains(problems, p => p.StartsWith("4번째 client 단계") && p.Contains("abc"));
            Assert.DoesNotContain(problems, p => p.StartsWith("5번째"));
        }

        [Fact]
        public void Expect_options_parse_and_reject_wrong_mixes()
        {
            var options = HeadlessOptions.Parse(new[] { "a.yaml", "--expect", "b.expect.yaml", "--report", "r.trx", "--seconds", "5" });
            Assert.Equal("b.expect.yaml", options.ExpectPath);
            Assert.Equal("r.trx", options.ReportPath);
            Assert.True(ExpectationReportWriter.IsTrx(options.ReportPath!));
            Assert.Contains("--report는 --expect와", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "--report", "r.xml" })).Message);
            Assert.Contains("--check와 같이 쓰지 않는다", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "--check", "--expect", "b" })).Message);
            Assert.Contains("--expect 뒤에", Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "--expect" })).Message);
            Assert.Contains("--expect <기대 파일.yaml>", HeadlessOptions.Usage);
        }

        private static async Task<EmulatorHost> StartSampleAsync(string sample = "emulator-ioconfig.yaml")
        {
            var settings = EmulatorSettings.Load(TestSupport.Sample(sample));
            settings.Devices[0].Port = 0;
            settings.Logs = new LogSettings { Enabled = false };
            var host = await EmulatorHost.StartAsync(settings);
            Assert.Null(host.Devices.Single().Error);
            return host;
        }
    }
}
