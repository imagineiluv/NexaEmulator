using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using NexaSimulator.Configuration;
using NexaSimulator.Runtime;
using NexaSimulator.Scenarios;
using NexaSimulator.Secs;
using NexaSimulator.Testing;
using NexaGEM.Abstractions;
using Xunit;

namespace NexaSimulator.Tests
{
    /// <summary>시나리오 파일(*.scenario.yaml)과 그것을 연결에서 돌리는 일.</summary>
    public class ScenarioTests
    {
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

        // ── 파일 ────────────────────────────────────────────────

        [Theory]
        [InlineData("name: 빈 것\n", "steps에 단계가 하나도 없다")]
        [InlineData("start: later\nsteps:\n  - delay: 1s\n", "start 'later'는 manual, connected, received, every 10s 가운데 하나여야 한다")]
        [InlineData("start: every\nsteps:\n  - delay: 1s\n", "start 'every'는")]
        [InlineData("start: every 10ms\nsteps:\n  - delay: 1s\n", "100ms보다 짧을 수 없다")]
        [InlineData("start: received\nsteps:\n  - send: A\n", "첫 단계를 delay 없는 receive로 적는다")]
        [InlineData("start: received\nsteps:\n  - receive: S1F1\n    delay: 1s\n", "첫 단계를 delay 없는 receive로 적는다")]
        [InlineData("steps:\n  - send: A\n    link: EQ01\n", "시나리오의 단계에는 link를 적지 않는다")]
        [InlineData("steps:\n  - send: A\n    answer: B\n", "1번째 단계: answer는 receive와 함께 쓴다")]
        [InlineData("steps:\n  - receive: A\n    set: { X: 1 }\n", "1번째 단계: set은 send나 answer와 함께 쓴다")]
        [InlineData("steps:\n  - repeat: 2\n", "1번째 단계: repeat에는 되풀이할 steps를 적는다")]
        [InlineData("steps:\n  - steps:\n      - delay: 1s\n", "1번째 단계: steps는 repeat(횟수)와 함께 쓴다")]
        [InlineData("steps:\n  - repeat: -1\n    steps:\n      - delay: 1s\n", "repeat는 0~1000000 사이다")]
        [InlineData("steps:\n  - repeat: 0\n    steps:\n      - wait: connected\n", "send, receive, delay 중 하나가 있어야 한다")]
        [InlineData("steps:\n  - delay: 1s\n  - repeat: 2\n    steps:\n      - delay: 1s\n      - wait: 1\n", "2-2번째 단계: wait에는 connected만 적는다")]
        [InlineData("steps:\n  - sned: A\n", "시험.yaml 2행")]
        public void A_wrong_scenario_is_refused(string yaml, string expected)
        {
            var ex = Assert.Throws<InvalidDataException>(() => Scenario.Parse(yaml, "시험.yaml"));
            Assert.Contains(expected, ex.Message);
        }

        [Fact]
        public void A_saved_scenario_reads_back_the_same()
        {
            var folder = NewFolder();
            try
            {
                var scenario = Scenario.Parse(
                    "name: '010'\nstart: every 1.5s\nenabled: false\nsteps:\n" +
                    "  - receive: S2F41\n    answer: S2F42_HostCommandAck\n    set: { HCACK: '0x04' }\n    within: 0\n" +
                    "  - repeat: 0\n    steps:\n      - send: S6F11_LotEnded\n        set: { LOTID: 'LOT{n:000}', DATAID: '{n}' }\n        reply: S6F12_EventReportAck\n        values: true\n        delay: 200ms\n");
                var path = Path.Combine(folder, "이름 다른 파일.scenario.yaml");
                scenario.Save(path);
                var again = Scenario.Load(path);

                Assert.Equal(scenario.ToYaml(), again.ToYaml());
                Assert.Equal("010", again.DisplayName);
                Assert.False(again.Enabled);
                Assert.False(again.IsAutomatic);
                Assert.Equal(ScenarioStart.Every, again.StartKind);
                Assert.Equal(TimeSpan.FromSeconds(1.5), again.EveryValue);
                Assert.Equal("LOT{n:000}", again.Steps[1].Steps![0].Set!["LOTID"]);
                Assert.Equal(TimeSpan.Zero, again.Steps[0].WithinValue);
                Assert.Equal(0, again.Steps[1].Repeat);
                // 쓰지 않은 것은 적지 않는다.
                Assert.DoesNotContain("wait:", again.ToYaml());
                Assert.DoesNotContain("link:", again.ToYaml());

                // 이름을 적지 않으면 파일 이름이다.
                scenario.Name = null;
                scenario.Save(path);
                Assert.Equal("이름 다른 파일", Scenario.Load(path).DisplayName);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void A_scenario_is_checked_against_the_smd()
        {
            var smd = Example();
            IReadOnlyList<string> Problems(string steps) => Scenario.Parse("steps:\n" + steps).Problems(smd).Select(p => p.ToString()).ToList();

            Assert.Empty(Problems("  - receive: S2F41_Start\n    answer: S2F42_HostCommandAck\n    set: { hcack: 4 }\n  - receive: S1F1\n  - send: S6F11_LotStarted\n    reply: S6F12\n"));
            Assert.Contains("1번째 단계(send NOPE): SMD에 메시지 'NOPE'가 없다.", Problems("  - send: NOPE\n"));
            Assert.Contains("1-1번째 단계(receive NOPE): SMD에 메시지 'NOPE'가 없다.", Problems("  - repeat: 2\n    steps:\n      - receive: NOPE\n"));
            Assert.Contains("answer(S6F12 S6F12_EventReportAck)는 S2F41의 답이 아니다.", Assert.Single(Problems("  - receive: S2F41_Stop\n    answer: S6F12_EventReportAck\n")));
            Assert.Contains("값이 있는 항목 'LOT'가 없다. 있는 항목: DATAID, CEID, RPTID, LOTID, WAFERCOUNT, TEMP", Assert.Single(Problems("  - send: S6F11_LotStarted\n    set: { LOT: 1 }\n")));
            Assert.Contains("set: ", Assert.Single(Problems("  - send: S6F11_LotStarted\n    set: { CEID: abc }\n")));
        }

        [Fact]
        public void A_value_is_set_on_a_copy_and_an_ambiguous_name_needs_its_place()
        {
            var smd = Example();
            var started = smd.Messages.Single(m => m.Name == "S6F11_LotStarted");
            var changed = StepValues.Apply(started, new Dictionary<string, string> { ["lotid"] = "LOT{n:000}", ["DATAID"] = "{n}" }, 7);
            string ValueOf(SmdMessage message, string name) => StepValues.Leaves(message).Single(i => i.Name == name).Value;
            Assert.Equal("LOT007", ValueOf(changed, "LOTID"));
            Assert.Equal("7", ValueOf(changed, "DATAID"));
            Assert.Equal("LOT001", ValueOf(started, "LOTID"));
            Assert.Same(started, StepValues.Apply(started, null, 1));

            // 같은 이름이 둘이면 자리를 알려 주고, 알려 준 자리로는 찾는다.
            var command = smd.Messages.Single(m => m.Name == "S2F41_Start");
            Assert.Null(StepValues.Find(command, "CPVAL", out var problem));
            Assert.Contains("S2F41_Start에 항목 'CPVAL'가 2개 있다. 자리까지 적는다: ", problem);
            foreach (var path in problem.Substring(problem.IndexOf("적는다: ", StringComparison.Ordinal) + "적는다: ".Length).Split(new[] { ", " }, StringSplitOptions.None))
                Assert.Equal(path, StepValues.Find(command, path, out _)?.Path);
        }

        [Fact]
        public void A_received_value_is_checked_before_the_run()
        {
            var smd = Example();
            IReadOnlyList<string> Problems(string steps) => Scenario.Parse("steps:\n" + steps).Problems(smd).Select(p => p.ToString()).ToList();
            const string Receive = "  - receive: S2F41_Start\n";
            string Send(string value, string item = "LOTID") => "  - send: S6F11_LotStarted\n    set: { " + item + ": '" + value + "' }\n";

            Assert.Empty(Problems(Receive + Send("{received:S2F41_Start/LOTID}")));
            Assert.Empty(Problems(Receive + Send("{received:s2f41_start/rcmd}-{n:00}")));
            Assert.Empty(Problems(Receive + Send("{received:S2F41_Start/LOTID}", "DATAID")));
            Assert.Empty(Problems("  - repeat: 2\n    steps:\n      - receive: S2F41_Start\n" + Send("{received:S2F41_Start/LOTID}")));
            // 그 단계가 받는 요청의 값은 답에 쓸 수 있고, 보내기의 답은 다음 단계부터 쓸 수 있다.
            Assert.Empty(Problems("  - receive: S2F41_Start\n    answer: S2F42_HostCommandAck\n    set: { HCACK: '{received:S2F41_Start/LOTID}' }\n"));
            Assert.Empty(Problems("  - send: S6F11_LotStarted\n    reply: S6F12_EventReportAck\n" + Send("{received:S6F12_EventReportAck/ACKC6}")));

            Assert.Contains("앞 단계에서 'S2F41_Start'을 이름으로 받지 않는다", Assert.Single(Problems(Send("{received:S2F41_Start/LOTID}") + Receive)));
            Assert.Contains("앞 단계에서 'S2F41_Start'을 이름으로 받지 않는다", Assert.Single(Problems("  - receive: S2F41\n" + Send("{received:S2F41_Start/LOTID}"))));
            Assert.Contains("항목 'LOT'가 없다", Assert.Single(Problems(Receive + Send("{received:S2F41_Start/LOT}"))));
            Assert.Contains("{received:메시지/항목}으로 적는다", Assert.Single(Problems(Receive + Send("{received:LOTID}"))));
            Assert.Contains("형식이 아니다", Assert.Single(Problems(Receive + Send("LOT{received:S2F41_Start/LOTID}", "DATAID"))));
        }

        [Fact]
        public void Every_choice_finds_its_own_value()
        {
            var smd = Example();
            foreach (var message in smd.Messages)
            {
                foreach (var (key, item) in ReceivedValues.Choices(message))
                    Assert.Equal(SmlText.ValueOf(item.ToItem()), ReceivedValues.Read(message, message.Body!.ToItem(), key, item.Format));
            }

            // 이름과 값이 짝이면 이름으로 찾는다. 차례가 바뀌어도 맞고, 빠졌으면 알린다.
            var start = smd.Messages.Single(m => m.Name == "S2F41_Start");
            Assert.Equal(new[] { "RCMD", "LOTID", "RECIPE" }, ReceivedValues.Choices(start).Select(c => c.Key));
            Item Command(params (string Name, string Value)[] pairs) => Item.L(Item.A("START"), Item.L(pairs.Select(p => Item.L(Item.A(p.Name), Item.A(p.Value))).ToArray()));
            Assert.Equal("L7", ReceivedValues.Read(start, Command(("RECIPE", "R1"), ("LOTID", "L7")), "LOTID", "A"));
            Assert.Contains("받은 S2F41_Start에 'LOTID'의 값이 없다", Assert.Throws<SmdException>(() => ReceivedValues.Read(start, Command(("RECIPE", "R1"), ("PORT", "1")), "LOTID", "A")).Message);
            var ack = smd.Messages.Single(m => m.Name == "S6F12_EventReportAck");
            Assert.Equal("0x04", ReceivedValues.Read(ack, Item.B(4), "ACKC6", "A"));
            Assert.Equal("4", ReceivedValues.Read(ack, Item.B(4), "ACKC6", "U4"));
            Assert.Equal("1", ReceivedValues.Read(ack, Item.Boolean(true), "ACKC6", "I2"));
        }

        [Fact]
        public void A_received_text_that_looks_like_a_placeholder_is_sent_as_it_is()
        {
            var smd = Example();
            var body = Item.L(Item.A("START"), Item.L(Item.L(Item.A("LOTID"), Item.A("{now}{n}")), Item.L(Item.A("RECIPE"), Item.A("R"))));
            var target = smd.Messages.Single(m => m.Name == "S6F11_LotStarted");
            var set = new Dictionary<string, string> { ["LOTID"] = "{received:S2F41_Start/LOTID}/{n:00}" };
            var sent = StepValues.Apply(target, set, 3, ReceivedBodies.None.With(smd, "S2F41_Start", body), true).Body!.ToItem(sending: true);
            Assert.Equal("{now}{n}/03", sent.Items[2].Items[0].Items[1].Items[0].GetString());
        }

        // ── 돌리기 ──────────────────────────────────────────────

        [Fact]
        public async Task Received_values_go_into_the_answer_and_the_next_messages()
        {
            await using var pair = new Pair("off", Scenario.Parse(
                "start: received\nsteps:\n" +
                "  - receive: S2F41_Start\n    answer: S2F42_HostCommandAck\n    set: { HCACK: '{received:S2F41_Start/RECIPE}' }\n" +
                "  - send: S6F11_LotStarted\n    set: { LOTID: '{received:S2F41_Start/LOTID}' }\n    reply: S6F12_EventReportAck\n" +
                "  - send: S6F11_LotEnded\n    set: { LOTID: '{received:S2F41_Start/LOTID}-{n}', DATAID: '{received:S6F12_EventReportAck/ACKC6}' }\n"));
            await pair.ConnectAsync();

            var ack = await Within(pair.Host.SendAsync(2, 41, true, Start("7", "LOT777")));
            Assert.Equal(Ack(7), ack!.Root);
            var run = await pair.EndedAsync();
            Assert.True(run.State == ScenarioRunState.Done, run.Problem);
            Assert.Equal(new[] { "LOT777", "LOT777-0" }, pair.HostReceived(6, 11).Select(LotOf));

            // 다음 실행은 새로 받은 값을 쓴다.
            await Within(pair.Host.SendAsync(2, 41, true, Start("1", "LOT778")));
            await pair.EndedAsync();
            Assert.Equal("LOT778", LotOf(pair.HostReceived(6, 11)[2]));
        }

        [Fact]
        public async Task An_answer_uses_what_came_just_before_its_request()
        {
            // 두 요청이 모두 단계보다 먼저 온다. 뒤 요청의 답은 앞 요청의 값을 쓴다.
            await using var pair = new Pair("off", Scenario.Parse(
                "steps:\n  - delay: 1s\n  - receive: S2F41_Start\n  - receive: S1F13\n    answer: S1F14_EstablishCommAck\n    set: { COMMACK: '{received:S2F41_Start/LOTID}' }\n"));
            await pair.ConnectAsync();
            var run = pair.Engine.Start(pair.Engine.Scenarios[0])!;
            await Within(pair.Host.SendAsync(2, 41, false, Start("R", "9")));
            var answer = await Within(pair.Host.SendAsync(1, 13, true, Item.L()));
            Assert.Equal(Ack(9), answer!.Root);
            await Within(run.Completion);
            Assert.True(run.State == ScenarioRunState.Done, run.Problem);
        }

        [Fact]
        public async Task A_received_value_that_does_not_fit_fails_the_step()
        {
            await using var pair = new Pair("off", Scenario.Parse(
                "start: received\nsteps:\n  - receive: S2F41_Start\n  - send: S6F11_LotStarted\n    set: { DATAID: '{received:S2F41_Start/LOTID}' }\n"));
            await pair.ConnectAsync();
            await Within(pair.Host.SendAsync(2, 41, false, Start("R", "LOT001")));
            var run = await pair.EndedAsync();
            Assert.Equal(ScenarioRunState.Failed, run.State);
            Assert.Contains("2번째 단계(send S6F11_LotStarted): ", run.Problem);
            Assert.Contains("'LOT001'", run.Problem);
            Assert.Empty(pair.HostReceived(6, 11));
        }

        [Fact]
        public async Task A_received_message_starts_a_scenario_that_answers_and_reports()
        {
            await using var pair = new Pair("off", Scenario.Parse(
                "name: LOT\nstart: received\nsteps:\n" +
                "  - receive: S2F41_Start\n    answer: S2F42_HostCommandAck\n    set: { HCACK: 4 }\n" +
                "  - repeat: 2\n    steps:\n      - send: S6F11_LotEnded\n        set: { LOTID: 'LOT{n:000}' }\n        reply: S6F12\n"));
            await pair.ConnectAsync();

            // 자동 응답을 꺼도 시나리오가 답한다. 맞지 않는 메시지로는 시작하지 않는다.
            var ack = await Within(pair.Host.SendAsync(2, 41, true, Start()));
            Assert.Equal(42, ack!.Function);
            Assert.Equal(Ack(4), ack!.Root);
            var run = await pair.EndedAsync();
            Assert.True(run.State == ScenarioRunState.Done, run.Problem);
            Assert.True(run.IsAutomatic);
            Assert.Equal("S2F41 받음", run.Reason);
            Assert.Equal(new[] { "LOT001", "LOT002" }, pair.HostReceived(6, 11).Select(LotOf));
            Assert.Contains("1. 받음: S2F41 W S2F41_Start → 답 S2F42 S2F42_HostCommandAck", pair.Steps);
            Assert.Contains("2-1. 보냄: S6F11 W S6F11_LotEnded → 답 S6F12", pair.Steps);

            // 다음에 받으면 또 돈다.
            await Within(pair.Host.SendAsync(2, 41, true, Start()));
            await pair.EndedAsync();
            Assert.Equal(4, pair.HostReceived(6, 11).Count);
        }

        [Fact]
        public async Task A_request_that_comes_before_its_step_still_gets_the_steps_answer()
        {
            await using var pair = new Pair("all", Scenario.Parse(
                "steps:\n  - delay: 700ms\n  - receive: S2F41_Start\n    answer: S2F42_HostCommandAck\n    set: { HCACK: 5 }\n"));
            await pair.ConnectAsync();
            var run = pair.Engine.Start(pair.Engine.Scenarios[0])!;
            Assert.Null(pair.Engine.Start(run.Scenario));
            var first = await Within(pair.Host.SendAsync(2, 41, true, Start()));
            Assert.Equal(Ack(5), first!.Root);
            await Within(run.Completion);
            Assert.True(run.State == ScenarioRunState.Done, run.Problem);

            // 시나리오가 끝나면 다시 자동 응답이 답한다.
            var second = await Within(pair.Host.SendAsync(2, 41, true, Start()));
            Assert.Equal(Ack(0), second!.Root);
        }

        [Fact]
        public async Task A_failed_step_ends_the_run_and_says_where()
        {
            await using var pair = new Pair("all", Scenario.Parse(
                "steps:\n  - repeat: 3\n    steps:\n      - send: S6F11_LotStarted\n        reply: S5F2\n  - send: S5F1_AlarmReport\n"));
            await pair.ConnectAsync();
            var run = pair.Engine.Start(pair.Engine.Scenarios[0])!;
            await Within(run.Completion);
            Assert.Equal(ScenarioRunState.Failed, run.State);
            Assert.Equal("1-1번째 단계(send S6F11_LotStarted): 답 S6F12이 reply(S5F2)와 다르다.", run.Problem);
            Assert.Empty(pair.HostReceived(5, 1));
            Assert.Empty(pair.Engine.Running);
        }

        [Fact]
        public async Task A_disconnect_stops_what_started_by_itself_and_a_new_connection_starts_it_again()
        {
            await using var pair = new Pair("all",
                Scenario.Parse("name: 저절로\nstart: connected\nsteps:\n  - receive: S10F3\n    within: 0\n"),
                Scenario.Parse("name: 꺼 둔 것\nstart: connected\nenabled: false\nsteps:\n  - delay: 1ms\n"),
                Scenario.Parse("name: 직접\nsteps:\n  - delay: 60s\n"));
            await pair.ConnectAsync();
            await TestSupport.EventuallyAsync(() => pair.Engine.Running.Count == 1, "붙으면 저절로 시작해야 한다.");
            var manual = pair.Engine.Start(pair.Engine.Scenarios[2])!;

            await pair.DisconnectAsync();
            var ended = await pair.EndedAsync();
            Assert.Equal("저절로", ended.Scenario.Name);
            Assert.Equal(ScenarioRunState.Stopped, ended.State);
            Assert.Equal("연결이 끊겨 멈췄다.", ended.Problem);
            Assert.Same(manual, Assert.Single(pair.Engine.Running));

            await pair.ConnectAsync();
            await TestSupport.EventuallyAsync(() => pair.Engine.Running.Count == 2, "다시 붙으면 다시 시작해야 한다.");
            manual.Stop();
            await Within(manual.Completion);
            Assert.Equal("멈췄다.", manual.Problem);
        }

        [Fact]
        public async Task A_timed_scenario_repeats_and_skips_while_it_still_runs()
        {
            await using var pair = new Pair("all",
                Scenario.Parse("name: 짧은 것\nstart: every 100ms\nsteps:\n  - send: S1F1_AreYouThere\n"),
                Scenario.Parse("name: 긴 것\nstart: every 100ms\nsteps:\n  - delay: 60s\n"));
            await pair.ConnectAsync();
            await TestSupport.EventuallyAsync(() => pair.HostReceived(1, 1).Count >= 3 && pair.Skipped.Count >= 2, "간격마다 돌고, 도는 중이면 건너뛰어야 한다.");
            Assert.All(pair.Skipped, text => Assert.Equal("긴 것: 100ms마다", text));

            // 목록에서 빼면 더 시작하지 않는다. 도는 것은 그대로다.
            pair.Engine.Use(new Scenario[0]);
            Assert.Equal("긴 것", Assert.Single(pair.Engine.Running, r => r.Scenario.Name == "긴 것").Scenario.Name);
            pair.Engine.StopAll();
            await TestSupport.EventuallyAsync(() => pair.Engine.Running.Count == 0, "모두 멈춰야 한다.");

            // 모두 멈춘 뒤에는 목록을 바꿔도 다시 연결될 때까지 저절로 시작하지 않는다.
            pair.Engine.Use(new[] { Scenario.Parse("start: every 100ms\nsteps:\n  - delay: 60s\n") });
            await Task.Delay(400);
            Assert.Empty(pair.Engine.Running);
        }

        [Fact]
        public async Task A_run_can_be_stopped_while_it_waits_for_a_reply()
        {
            await using var pair = new Pair("all", Scenario.Parse("steps:\n  - send: S6F11_LotStarted\n"));
            pair.Host.ReplyPicker = _ => Task.FromResult<SecsMessage?>(null); // 답하지 않는 상대
            await pair.ConnectAsync();
            var run = pair.Engine.Start(pair.Engine.Scenarios[0])!;
            await TestSupport.EventuallyAsync(() => pair.HostReceived(6, 11).Count == 1, "요청을 보내야 한다.");
            var started = DateTime.UtcNow;
            run.Stop();
            await Within(run.Completion);
            Assert.Equal(ScenarioRunState.Stopped, run.State);
            Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(3), "답을 기다리지 않고 멈춰야 한다.");
        }

        [Fact]
        public void A_request_right_after_the_start_gets_the_first_steps_answer()
        {
            // 시작했지만 첫 단계에 들어가기 전(다른 스레드가 아직 돌리지 않은 때)이다.
            using var gone = new HostSide(FreePort());
            var link = new SecsLink(new SecsLinkSettings { Name = "EQ01", Port = FreePort() }, Example());
            var sequence = new StepSequence(Scenario.Parse("steps:\n  - receive: S2F41\n    answer: S2F42_HostCommandAck\n    set: { HCACK: 3 }\n").Steps, _ => link, _ => { });
            Assert.Equal(Ack(3), sequence.AnswerFor(link, new SecsMessage(2, 41, true, Start()))!.Root);
        }

        // ── 콘솔 ────────────────────────────────────────────────

        [Theory]
        [InlineData("LOT 진행", HeadlessExitCode.Ok, "[EQ01] 시나리오 LOT 진행 끝(")]
        [InlineData("lot", HeadlessExitCode.Ok, "[EQ01]   2-1. 보냄: S6F11 W S6F11_LotEnded → 답 S6F12")]
        [InlineData("틀림", HeadlessExitCode.ExpectationFailed, "[EQ01] 실패: 시나리오 틀림: 1번째 단계(send S6F11_LotEnded): 답 S6F12이 reply(S5F2)와 다르다.")]
        [InlineData("없는 것", HeadlessExitCode.Settings, "시나리오 '없는 것'가 없다. 있는 시나리오: ")]
        public async Task The_console_runs_one_scenario_and_ends(string name, int expected, string text)
        {
            var folder = NewFolder();
            try
            {
                var port = FreePort();
                File.Copy(TestSupport.Sample("secs", "example.smd"), Path.Combine(folder, "example.smd"));
                Directory.CreateDirectory(Path.Combine(folder, "scenarios"));
                File.WriteAllText(Path.Combine(folder, "scenarios", "lot.scenario.yaml"),
                    "name: LOT 진행\nsteps:\n  - send: S6F11_LotStarted\n  - repeat: 2\n    steps:\n      - send: S6F11_LotEnded\n        reply: S6F12\n");
                File.WriteAllText(Path.Combine(folder, "scenarios", "틀림.scenario.yaml"), "steps:\n  - send: S6F11_LotEnded\n    reply: S5F2\n");
                // --run은 저절로 시작하는 것을 돌리지 않는다.
                File.WriteAllText(Path.Combine(folder, "scenarios", "auto.scenario.yaml"), "name: 자동\nstart: connected\nsteps:\n  - send: S5F1_AlarmReport\n");
                var yaml = Path.Combine(folder, "simulator.yaml");
                File.WriteAllText(yaml, "secs:\n  - name: EQ01\n    port: " + port + "\n    smdFile: example.smd\n    scenarioFolder: scenarios\nlogs:\n  enabled: false\n");

                using var host = new HostSide(port);
                var output = new StringWriter();
                var code = await Within(HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { yaml, "--run", name, "--seconds", "15" }), TextWriter.Synchronized(output), CancellationToken.None));
                Assert.True(code == expected, output.ToString());
                Assert.Contains(text, output.ToString());
                Assert.DoesNotContain("시나리오 자동 시작", output.ToString());
                if (expected != HeadlessExitCode.Settings) Assert.Contains("시나리오 3개(저절로 시작 1개)", output.ToString());
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task A_run_that_nobody_connects_to_fails_when_the_time_is_up()
        {
            var folder = NewFolder();
            try
            {
                var yaml = WriteSettings(folder, "  - delay: 1ms\n");
                var output = new StringWriter();
                var code = await Within(HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { yaml, "--run", "s", "--seconds", "0.5" }), TextWriter.Synchronized(output), CancellationToken.None));
                Assert.Equal(HeadlessExitCode.ExpectationFailed, code);
                Assert.Contains("실패: 0.5초 안에 끝나지 않았다.", output.ToString());
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task The_check_and_the_start_refuse_a_wrong_scenario()
        {
            var folder = NewFolder();
            try
            {
                var yaml = WriteSettings(folder, "  - send: NOPE\n");
                var output = new StringWriter();
                Assert.Equal(HeadlessExitCode.Settings, await HeadlessRunner.RunAsync(HeadlessOptions.Parse(new[] { yaml, "--check" }), output, CancellationToken.None));
                Assert.Contains("시나리오 s.scenario.yaml: 1번째 단계(send NOPE): SMD에 메시지 'NOPE'가 없다.", output.ToString());

                await using var host = SimulatorHost.Start(SimulatorSettings.Load(yaml), _ => { });
                var runtime = Assert.Single(host.Secs);
                Assert.Null(runtime.Link);
                Assert.Contains("SMD에 메시지 'NOPE'가 없다.", runtime.Error);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void The_run_option_stands_alone()
        {
            Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "--run", "x", "--check" }));
            Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "--run", "x", "--expect", "b.yaml" }));
            Assert.Throws<ArgumentException>(() => HeadlessOptions.Parse(new[] { "a.yaml", "--run" }));
        }

        [Fact]
        public void The_sample_scenarios_fit_the_sample_smd()
        {
            var scenarios = new List<Scenario>();
            Assert.Empty(ScenarioSet.Load(TestSupport.Sample("secs", "scenarios"), Example(), scenarios));
            Assert.Equal(new[] { "LOT 진행", "연결 확인" }, scenarios.Select(s => s.DisplayName).OrderBy(n => n, StringComparer.Ordinal));
        }

        [Fact]
        public void An_expectation_file_takes_the_same_words()
        {
            var file = ExpectationFile.Parse("secs:\n  - wait: connected\n  - repeat: 2\n    steps:\n      - receive: S2F41\n        answer: S2F42_HostCommandAck\n        set: { HCACK: 1 }\n");
            Assert.Equal("receive S2F41", file.Secs[1].Steps![0].DisplayName);
        }

        // ── 도우미 ──────────────────────────────────────────────

        private static SmdFile Example() => SmdFile.Load(TestSupport.Sample("secs", "example.smd"));

        private static Item Start() => Item.L(Item.A("START"), Item.L(Item.L(Item.A("LOTID"), Item.A("LOT001")), Item.L(Item.A("RECIPE"), Item.A("RCP-A"))));

        private static Item Start(string recipe, string lot) =>
            Item.L(Item.A("START"), Item.L(Item.L(Item.A("LOTID"), Item.A(lot)), Item.L(Item.A("RECIPE"), Item.A(recipe))));

        private static Item Ack(byte code) => Item.L(Item.B(code), Item.L());

        private static string LotOf(LogEntry entry) => entry.Body!.Item!.Items[2].Items[0].Items[1].Items[0].GetString();

        private static string WriteSettings(string folder, string steps)
        {
            File.Copy(TestSupport.Sample("secs", "example.smd"), Path.Combine(folder, "example.smd"));
            File.WriteAllText(Path.Combine(folder, "s.scenario.yaml"), "steps:\n" + steps);
            var yaml = Path.Combine(folder, "simulator.yaml");
            File.WriteAllText(yaml, "secs:\n  - name: EQ01\n    port: " + FreePort() + "\n    smdFile: example.smd\n    scenarioFolder: .\nlogs:\n  enabled: false\n");
            return yaml;
        }

        private static async Task Within(Task task)
        {
            if (await Task.WhenAny(task, Task.Delay(Limit)) != task) throw new TimeoutException("제한 시간 안에 끝나지 않았다.");
            await task;
        }

        private static async Task<T> Within<T>(Task<T> task)
        {
            await Within((Task)task);
            return await task;
        }

        private static string NewFolder()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nexa-scenario-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        /// <summary>example.smd로 답하는 호스트.</summary>
        [Fact]
        public async Task Changing_the_list_does_not_restart_the_countdown_of_the_others()
        {
            var alive = Scenario.Parse("name: 확인\nstart: every 400ms\nsteps:\n  - send: S1F1_AreYouThere\n");
            await using var pair = new Pair("all", alive);
            var starts = 0;
            pair.Engine.Started += _ => Interlocked.Increment(ref starts);
            await pair.ConnectAsync();

            // 화면에서 다른 시나리오를 고치는 동안에는 목록을 거듭 바꾼다.
            for (var i = 0; i < 20; i++)
            {
                await Task.Delay(100);
                pair.Engine.Use(new[] { alive, Scenario.Parse("name: 고치는 중 " + i + "\nsteps:\n  - delay: 1s\n") });
            }

            Assert.InRange(Volatile.Read(ref starts), 2, 6);

            // 간격을 고치면 새 간격으로 다시 잰다.
            alive.Start = "every 1h";
            pair.Engine.Use(new[] { alive });
            var before = Volatile.Read(ref starts);
            await Task.Delay(900);
            Assert.Equal(before, Volatile.Read(ref starts));
        }

        [Fact]
        public async Task A_run_keeps_the_steps_it_started_with()
        {
            var scenario = Scenario.Parse("name: 고침\nsteps:\n  - delay: 300ms\n  - send: S6F11_LotStarted\n");
            await using var pair = new Pair("all", scenario);
            await pair.ConnectAsync();
            Assert.NotNull(pair.Engine.Start(scenario));
            scenario.Steps[1].Send = "없는 메시지";
            scenario.Steps.RemoveAt(0);
            var run = await pair.EndedAsync();
            Assert.Equal(ScenarioRunState.Done, run.State);
            Assert.Single(pair.HostReceived(6, 11));
        }

        private sealed class HostSide : IDisposable
        {
            public HostSide(int port)
            {
                var smd = Example();
                Session = new SecsSession(new SecsSessionSettings { Role = EquipmentRole.Host, Mode = ConnectionMode.Active, Port = port, T3 = 10, T5 = 1 })
                {
                    ReplyPicker = request => Task.FromResult(ReplyFinder.Find(smd, request, EquipmentRole.Host, AutoReplyMode.All)),
                };
                Session.Message += entry =>
                {
                    if (entry.Direction == LogDirection.Received) Received.Enqueue(entry);
                };
                Session.Start();
            }

            public SecsSession Session { get; }

            public ConcurrentQueue<LogEntry> Received { get; } = new ConcurrentQueue<LogEntry>();

            public void Dispose() => Within(Session.DisposeAsync().AsTask()).GetAwaiter().GetResult();
        }

        /// <summary>시나리오를 돌리는 장비 연결과, 거기 붙는 호스트.</summary>
        private sealed class Pair : IAsyncDisposable
        {
            private readonly int _port = FreePort();
            private readonly SecsLink _link;
            private readonly BlockingCollection<ScenarioRun> _ended = new BlockingCollection<ScenarioRun>();
            private HostSide? _host;
            private Func<SecsMessage, Task<SecsMessage?>>? _picker;

            public Pair(string autoReply, params Scenario[] scenarios)
            {
                _link = new SecsLink(new SecsLinkSettings { Name = "EQ01", Port = _port, AutoReply = autoReply }, Example());
                Engine.Use(scenarios);
                Engine.Ended += run => _ended.Add(run);
                Engine.Skipped += (scenario, reason) => Skipped.Enqueue(scenario.DisplayName + ": " + reason);
                Engine.Stepped += (run, step) =>
                {
                    if (step.State != StepState.Running) Steps.Enqueue(step.Number + ". " + step.Text);
                };
                _link.Start();
            }

            public ScenarioEngine Engine => _link.Scenarios;

            public ConcurrentQueue<string> Steps { get; } = new ConcurrentQueue<string>();

            public ConcurrentQueue<string> Skipped { get; } = new ConcurrentQueue<string>();

            public HostProxy Host => new HostProxy(this);

            public async Task ConnectAsync()
            {
                _host = new HostSide(_port);
                if (_picker != null) _host.Session.ReplyPicker = _picker;
                await TestSupport.EventuallyAsync(() => _link.IsConnected && _host.Session.IsConnected, "붙어야 한다.");
            }

            public async Task DisconnectAsync()
            {
                _host!.Dispose();
                _host = null;
                await TestSupport.EventuallyAsync(() => !_link.IsConnected, "끊겨야 한다.");
            }

            public IReadOnlyList<LogEntry> HostReceived(byte stream, byte function) => _host!.Received.Where(e => e.Stream == stream && e.Function == function).ToList();

            public Task<ScenarioRun> EndedAsync() => Task.Run(() => _ended.TryTake(out var run, Limit) ? run : throw new TimeoutException("시나리오가 끝나지 않았다."));

            public async ValueTask DisposeAsync()
            {
                _host?.Dispose();
                await Within(_link.DisposeAsync().AsTask());
            }

            public sealed class HostProxy
            {
                private readonly Pair _pair;

                public HostProxy(Pair pair) => _pair = pair;

                /// <summary>붙기 전에 정하면 붙을 때 쓴다.</summary>
                public Func<SecsMessage, Task<SecsMessage?>> ReplyPicker
                {
                    set => _pair._picker = value;
                }

                public Task<SecsMessage?> SendAsync(byte stream, byte function, bool wait, Item? body) => _pair._host!.Session.SendAsync(stream, function, wait, body);
            }
        }
    }
}
