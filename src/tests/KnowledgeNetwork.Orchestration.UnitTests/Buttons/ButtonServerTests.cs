using System.Text.Json;
using System.Text.Json.Nodes;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Buttons;

public sealed class ButtonServerTests
{
    private static ButtonServer Server() =>
        new(NullLogger<ButtonServer>.Instance) { EngineAddress = "http://127.0.0.1:9" };

    private static string TokenOf(StepButtons buttons) => buttons.Address.Split('/')[^2];

    private static string TokenOf(JudgeSessionButtons buttons) => buttons.Address.Split('/')[^2];

    private static string PressJudge(string name, object arguments, int id = 1) =>
        Message("tools/call", id, JsonSerializer.Serialize(new { name, arguments }));

    private static IReadOnlyList<string> ToolsOf(ButtonReply reply) =>
        [.. JsonNode.Parse(reply.Body!)!["result"]!["tools"]!.AsArray()
            .Select(tool => tool!["name"]!.GetValue<string>())];

    private static string Message(string method, int id = 1, string? @params = null) =>
        @params is null
            ? $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"{method}\"}}"
            : $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"{method}\",\"params\":{@params}}}";

    private static string Press(string verdict, int id = 1) =>
        Message("tools/call", id, JsonSerializer.Serialize(
            new { name = VerdictButton.Name, arguments = new { verdict } }));

    private static string PressTool(string name, int id = 1) =>
        Message("tools/call", id, JsonSerializer.Serialize(
            new { name, arguments = new { } }));

    private static string PressCheck(string verdict, string? because = null, int id = 1) =>
        Message("tools/call", id, JsonSerializer.Serialize(
            new { name = CheckButton.Name, arguments = new { verdict, because } }));

    private static string PressFailure(string failure, int id = 1) =>
        Message("tools/call", id, JsonSerializer.Serialize(
            new { name = ReportFindingButton.Name, arguments = new { bucket = "MUST_FIX", what = failure, failure } }));

    [Fact]
    public void EngineAddressFrom_LocalhostAddress_KeepsIt() =>
        ButtonServer.EngineAddressFrom(["http://localhost:5000"]).ShouldBe("http://localhost:5000");

    [Theory]
    [InlineData("http://+:5000")]
    [InlineData("http://*:5000")]
    [InlineData("http://0.0.0.0:5000/")]
    [InlineData("http://[::]:5000")]
    public void EngineAddressFrom_WildcardHost_UsesLoopback(string reported) =>
        ButtonServer.EngineAddressFrom([reported]).ShouldBe("http://127.0.0.1:5000");

    [Fact]
    public void EngineAddressFrom_HttpsFirst_TakesTheFirstHttp() =>
        ButtonServer.EngineAddressFrom(["https://example.test:5000", "http://localhost:5001"])
            .ShouldBe("http://localhost:5001");

    [Fact]
    public void EngineAddressFrom_NoHttpAddress_ReturnsNull() =>
        ButtonServer.EngineAddressFrom(["https://example.test:5000"]).ShouldBeNull();

    [Fact]
    public void Open_NoEngineAddress_Throws()
    {
        var server = new ButtonServer(NullLogger<ButtonServer>.Instance);

        Should.Throw<InvalidOperationException>(() => server.Open("run", 1));
    }

    [Fact]
    public void Open_Always_MakesADifferentAddressForEachStep()
    {
        var server = Server();

        server.Open("run", 1).Address.ShouldNotBe(server.Open("run", 2).Address);
    }

    [Fact]
    public void Answer_Initialize_EchoesTheClientsProtocolVersion()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(
            TokenOf(buttons), Message("initialize", @params: """{"protocolVersion":"2024-11-05"}"""));

        reply.Status.ShouldBe(200);

        var result = JsonNode.Parse(reply.Body!)!["result"]!;

        result["protocolVersion"]!.GetValue<string>().ShouldBe("2024-11-05");
        result["serverInfo"]!["name"]!.GetValue<string>().ShouldBe("knowledge-network-code");
    }

    [Fact]
    public void Answer_InitializeParamsNotAnObject_UsesTheDefaultProtocolVersion()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(
            TokenOf(buttons),
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":"not an object"}""");

        JsonNode.Parse(reply.Body!)!["result"]!["protocolVersion"]!.GetValue<string>()
            .ShouldBe("2025-06-18");
    }

    [Fact]
    public void Answer_MethodNotText_ReturnsMethodNotFound()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(
            TokenOf(buttons), """{"jsonrpc":"2.0","id":1,"method":1}""");

        reply.Status.ShouldBe(200);
        JsonNode.Parse(reply.Body!)!["error"]!["code"]!.GetValue<int>().ShouldBe(-32601);
    }

    [Fact]
    public void Answer_ToolsList_OffersTheVerdictButtonWithItsThreeValues()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(TokenOf(buttons), Message("tools/list"));
        var tool = JsonNode.Parse(reply.Body!)!["result"]!["tools"]![0]!;

        tool["name"]!.GetValue<string>().ShouldBe(VerdictButton.Name);

        var values = tool["inputSchema"]!["properties"]!["verdict"]!["enum"]!.AsArray()
            .Select(node => node!.GetValue<string>())
            .ToList();

        values.ShouldBe(["PASS", "MINOR", "REVISE"]);
    }

    [Fact]
    public void Answer_ValidPress_RecordsTheVerdict()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(TokenOf(buttons), Press("REVISE"));

        reply.Status.ShouldBe(200);
        Text(reply).ShouldContain("Recorded: REVISE");
        buttons.Verdict.ShouldBe(ReviewVerdict.Revise);
        buttons.Presses.ShouldBe(1);
    }

    [Fact]
    public void Answer_InvalidValue_RefusesAndSaysWhatIsAllowed()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(TokenOf(buttons), Press("APPROVE"));
        var result = JsonNode.Parse(reply.Body!)!["result"]!;

        result["isError"]!.GetValue<bool>().ShouldBeTrue();
        result["content"]![0]!["text"]!.GetValue<string>().ShouldContain("PASS, MINOR, REVISE");
        buttons.Verdict.ShouldBeNull();
    }

    [Theory]
    [InlineData("{\"verdict\":1}")]
    [InlineData("{\"verdict\":true}")]
    [InlineData("{\"verdict\":{}}")]
    [InlineData("\"PASS\"")]
    public void Answer_ArgumentsNotText_RefusesAndSaysWhatIsAllowed(string arguments)
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(
            TokenOf(buttons),
            Message("tools/call", @params: $"{{\"name\":\"{VerdictButton.Name}\",\"arguments\":{arguments}}}"));

        var result = JsonNode.Parse(reply.Body!)!["result"]!;

        result["isError"]!.GetValue<bool>().ShouldBeTrue();
        result["content"]![0]!["text"]!.GetValue<string>().ShouldContain("PASS, MINOR, REVISE");
        buttons.Verdict.ShouldBeNull();
        buttons.Presses.ShouldBe(1);
    }

    [Fact]
    public void Answer_UnknownTool_Refuses()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(TokenOf(buttons), PressTool("other"));

        Text(reply).ShouldContain("No such button: other.");
        JsonNode.Parse(reply.Body!)!["result"]!["isError"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public void Answer_TwoPresses_KeepsTheLast()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        server.Answer(TokenOf(buttons), Press("REVISE"));
        server.Answer(TokenOf(buttons), Press("MINOR", id: 2));

        buttons.Verdict.ShouldBe(ReviewVerdict.Minor);
        buttons.Presses.ShouldBe(2);
    }

    [Fact]
    public void Answer_Notification_Returns202WithNoBody()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(TokenOf(buttons), """{"jsonrpc":"2.0","method":"ping"}""");

        reply.Status.ShouldBe(202);
        reply.Body.ShouldBeNull();
    }

    [Fact]
    public void Answer_BatchOfTwo_AnswersBoth()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(
            TokenOf(buttons),
            $"[{Message("initialize", id: 1)}, {Message("ping", id: 2)}]");

        reply.Status.ShouldBe(200);
        JsonNode.Parse(reply.Body!)!.AsArray().Count.ShouldBe(2);
    }

    [Fact]
    public void Answer_UnknownMethod_ReturnsMethodNotFound()
    {
        var server = Server();
        var buttons = server.Open("run", 1);

        var reply = server.Answer(TokenOf(buttons), Message("something-else"));
        var error = JsonNode.Parse(reply.Body!)!["error"]!;

        error["code"]!.GetValue<int>().ShouldBe(-32601);
        error["message"]!.GetValue<string>().ShouldBe("Method not found: something-else");
    }

    [Fact]
    public void Answer_UnknownToken_Returns404() =>
        Server().Answer("nosuchtoken", "{}").Status.ShouldBe(404);

    [Fact]
    public void Answer_AfterTheStepsButtonsClosed_Returns404()
    {
        var server = Server();
        var buttons = server.Open("run", 1);
        var token = TokenOf(buttons);

        buttons.Dispose();

        server.Answer(token, Press("PASS")).Status.ShouldBe(404);
    }

    [Fact]
    public void OpenJudge_AfterSuccess_ListsOnlyItsOwnTwoButtons()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.AfterSuccess);

        ToolsOf(server.Answer(TokenOf(session), Message("tools/list")))
            .ShouldBe([JudgeButtons.ReportSituation, JudgeButtons.Done]);

        var step = server.Open("run", 1);

        ToolsOf(server.Answer(TokenOf(step), Message("tools/list"))).ShouldBe([VerdictButton.Name]);
    }

    [Fact]
    public void Answer_AnInvalidCriterion_IsRefusedAndNamesTheAllowedOnes()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.AfterRound);

        var reply = server.Answer(
            TokenOf(session),
            PressJudge(JudgeButtons.ReportSituation, new { criterion = "made-up", seen = "x", evidence = "y" }));

        reply.Body.ShouldNotBeNull();
        JsonNode.Parse(reply.Body!)!["result"]!["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain(string.Join(", ", JudgeCriteria.Ids), Case.Sensitive);
    }

    [Fact]
    public void Answer_NoCostFigure_IsRecorded()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.AfterRound);

        var reply = server.Answer(
            TokenOf(session),
            PressJudge(JudgeButtons.ReportSituation, new { criterion = "no-cost-figure", seen = "x", evidence = "y" }));

        Result(reply)["isError"].ShouldBeNull();
        Text(reply).ShouldContain("Recorded", Case.Sensitive);
        session.Situations.ShouldHaveSingleItem().Criterion.ShouldBe(JudgeCriteria.NoCostFigure);
    }

    [Theory]
    [InlineData("reworded-repeat")]
    [InlineData("stuck-open")]
    [InlineData("unmerged-duplicate")]
    [InlineData("stand-off")]
    [InlineData("slow-progress")]
    [InlineData("back-and-forth")]
    public void Answer_ANewCriterion_IsRecordedByReportSituationAndByAskPerson(string criterion)
    {
        var server = Server();

        var reported = server.OpenJudge("report-run", 1, JudgeMoment.AfterRound);
        var reportReply = server.Answer(
            TokenOf(reported),
            PressJudge(JudgeButtons.ReportSituation, new { criterion, seen = "x", evidence = "y" }));

        Result(reportReply)["isError"].ShouldBeNull();
        reported.Situations.ShouldHaveSingleItem().Criterion.ShouldBe(criterion);

        var asked = server.OpenJudge("ask-run", 1, JudgeMoment.AfterRound);
        var askReply = server.Answer(
            TokenOf(asked),
            PressJudge(
                JudgeButtons.AskPerson,
                new { criterion, seen = "x", evidence = "y", question = "Is this allowed?" }));

        Result(askReply)["isError"].ShouldBeNull();
        asked.Situations.ShouldHaveSingleItem().Criterion.ShouldBe(criterion);
    }

    [Fact]
    public void Answer_OtherWithoutAProposedName_IsRefused()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.AfterRound);

        var reply = server.Answer(
            TokenOf(session),
            PressJudge(JudgeButtons.ReportSituation, new { criterion = "other", seen = "x", evidence = "y" }));

        reply.Body.ShouldNotBeNull();
        JsonNode.Parse(reply.Body!)!["result"]!["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldBe("Not recorded: other needs a proposedName.");
    }

    [Fact]
    public void Answer_APressAfterDone_IsRefused()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.AfterRound);

        server.Answer(TokenOf(session), PressJudge(JudgeButtons.Done, new { })).Status.ShouldBe(200);

        var reply = server.Answer(
            TokenOf(session),
            PressJudge(JudgeButtons.ReportSituation, new { criterion = "rule-gap", seen = "x", evidence = "y" }));

        reply.Body.ShouldNotBeNull();
        JsonNode.Parse(reply.Body!)!["result"]!["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldBe("Not recorded: done was already pressed.");
    }

    [Fact]
    public void Answer_AfterTheJudgeSessionClosed_Returns404()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.AfterRound);
        var token = TokenOf(session);

        session.Dispose();

        server.Answer(token, PressJudge(JudgeButtons.Done, new { })).Status.ShouldBe(404);
    }

    [Fact]
    public void Answer_AskPersonAtAfterRound_ListsAndRecordsTheQuestion()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.AfterRound);

        ToolsOf(server.Answer(TokenOf(session), Message("tools/list")))
            .ShouldBe([JudgeButtons.ReportSituation, JudgeButtons.Done, JudgeButtons.AskPerson]);

        var reply = server.Answer(
            TokenOf(session),
            PressJudge(
                JudgeButtons.AskPerson,
                new { criterion = "rule-gap", seen = "x", evidence = "y", question = "Is this allowed?" }));

        Result(reply)["isError"].ShouldBeNull();

        var situation = session.Situations.ShouldHaveSingleItem();

        situation.Asked.ShouldBeTrue();
        situation.Question.ShouldBe("Is this allowed?");
    }

    [Fact]
    public void Answer_AskPersonAtAfterSuccess_IsRefused()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.AfterSuccess);

        var reply = server.Answer(
            TokenOf(session),
            PressJudge(
                JudgeButtons.AskPerson,
                new { criterion = "rule-gap", seen = "x", evidence = "y", question = "Is this allowed?" }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("No such button", Case.Sensitive);
        session.Situations.ShouldBeEmpty();
    }

    [Fact]
    public void OpenJudge_AfterAnswer_OffersOnlyStillOpenAndDone()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.AfterAnswer, ["7.1"]);

        ToolsOf(server.Answer(TokenOf(session), Message("tools/list")))
            .ShouldBe([JudgeButtons.StillOpen, JudgeButtons.Done]);
    }

    [Fact]
    public void OpenJudge_SummarizingAtBeforeLand_OffersTheParagraphPress()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.BeforeLand, summarizes: true);

        ToolsOf(server.Answer(TokenOf(session), Message("tools/list")))
            .ShouldBe([
                JudgeButtons.ReportSituation,
                JudgeButtons.Done,
                JudgeButtons.AskPerson,
                JudgeButtons.SummarizeReviews,
            ]);
    }

    [Fact]
    public void OpenJudge_SummarizingAReadingBeforeLand_OffersTheParagraphPress()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.AfterAnswer, ["7.1"], summarizes: true);

        ToolsOf(server.Answer(TokenOf(session), Message("tools/list")))
            .ShouldBe([JudgeButtons.StillOpen, JudgeButtons.SummarizeReviews, JudgeButtons.Done]);
    }

    [Fact]
    public void OpenJudge_NotSummarizing_DoesNotOfferTheParagraphPress()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.BeforeLand);

        ToolsOf(server.Answer(TokenOf(session), Message("tools/list")))
            .ShouldBe([JudgeButtons.ReportSituation, JudgeButtons.Done, JudgeButtons.AskPerson]);
    }

    [Fact]
    public void Answer_SummarizeWithAParagraph_KeepsTheLastOneAndMakesNoSituation()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.BeforeLand, summarizes: true);

        server.Answer(
            TokenOf(session),
            PressJudge(JudgeButtons.SummarizeReviews, new { paragraph = "The reviews came to one fix." })).Status
            .ShouldBe(200);
        server.Answer(
            TokenOf(session),
            PressJudge(JudgeButtons.SummarizeReviews, new { paragraph = "The reviews ended clean." })).Status
            .ShouldBe(200);

        session.Summary.ShouldBe("The reviews ended clean.");
        session.Situations.ShouldBeEmpty();
    }

    [Fact]
    public void Answer_SummarizeWithNothing_IsRefused()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.BeforeLand, summarizes: true);

        var reply = server.Answer(
            TokenOf(session),
            PressJudge(JudgeButtons.SummarizeReviews, new { paragraph = " " }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("say in paragraph", Case.Sensitive);
        session.Summary.ShouldBeNull();
    }

    [Fact]
    public void Answer_SummarizeAfterDone_IsRefused()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.BeforeLand, summarizes: true);

        server.Answer(TokenOf(session), PressJudge(JudgeButtons.Done, new { })).Status.ShouldBe(200);

        var reply = server.Answer(
            TokenOf(session),
            PressJudge(JudgeButtons.SummarizeReviews, new { paragraph = "Too late." }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldBe("Not recorded: done was already pressed.");
        session.Summary.ShouldBeNull();
    }

    [Fact]
    public void Answer_StillOpenForAQuestionOfThePause_IsRecordedWithWhatIsMissing()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.AfterAnswer, ["7.1", "7.2"]);

        var reply = server.Answer(
            TokenOf(session),
            PressJudge(JudgeButtons.StillOpen, new { concern = "7.2", missing = "Say why." }));

        Result(reply)["isError"].ShouldBeNull();

        var press = session.Situations.ShouldHaveSingleItem();

        press.StillOpen.ShouldBe("7.2");
        press.Seen.ShouldBe("Say why.");
        press.Criterion.ShouldBe(JudgeButtons.StillOpen);
        press.Asked.ShouldBeFalse();
        press.WrittenBy.ShouldBe("judge");
    }

    [Fact]
    public void Answer_StillOpenForAnIdNotInThePause_IsRefused()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.AfterAnswer, ["7.1"]);

        var reply = server.Answer(
            TokenOf(session),
            PressJudge(JudgeButtons.StillOpen, new { concern = "9.9", missing = "Say why." }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldBe("Not recorded: 9.9 is not a question in this pause.");
        session.Situations.ShouldBeEmpty();
    }

    [Fact]
    public void Answer_StillOpenWithNothingMissing_IsRefused()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.AfterAnswer, ["7.1"]);

        var reply = server.Answer(
            TokenOf(session),
            PressJudge(JudgeButtons.StillOpen, new { concern = "7.1", missing = " " }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldBe("Not recorded: say in missing what the answer did not answer.");
        session.Situations.ShouldBeEmpty();
    }

    [Fact]
    public void Answer_StillOpenTwiceForOneQuestion_IsRefusedTheSecondTime()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.AfterAnswer, ["7.1"]);

        server.Answer(TokenOf(session), PressJudge(JudgeButtons.StillOpen, new { concern = "7.1", missing = "A." }));

        var reply = server.Answer(
            TokenOf(session),
            PressJudge(JudgeButtons.StillOpen, new { concern = "7.1", missing = "B." }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldBe("Not recorded: 7.1 is already pressed.");
        session.Situations.ShouldHaveSingleItem().Seen.ShouldBe("A.");
    }

    [Fact]
    public void Answer_StillOpenAfterDone_IsRefused()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.AfterAnswer, ["7.1"]);

        server.Answer(TokenOf(session), PressJudge(JudgeButtons.Done, new { }));

        var reply = server.Answer(
            TokenOf(session),
            PressJudge(JudgeButtons.StillOpen, new { concern = "7.1", missing = "A." }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldBe("Not recorded: done was already pressed.");
    }

    [Theory]
    [InlineData(JudgeMoment.AfterRound)]
    [InlineData(JudgeMoment.BeforeLand)]
    [InlineData(JudgeMoment.AfterSuccess)]
    [InlineData(JudgeMoment.AfterFailure)]
    public void Answer_StillOpenAtAnyMomentButAfterAnswer_IsRefused(JudgeMoment moment)
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, moment, ["7.1"]);

        var reply = server.Answer(
            TokenOf(session),
            PressJudge(JudgeButtons.StillOpen, new { concern = "7.1", missing = "A." }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("No such button", Case.Sensitive);
        session.Situations.ShouldBeEmpty();
    }

    [Fact]
    public void Answer_ReportSituationAtAfterAnswer_IsRefused()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.AfterAnswer, ["7.1"]);

        var reply = server.Answer(
            TokenOf(session),
            PressJudge(JudgeButtons.ReportSituation, new { criterion = "rule-gap", seen = "x", evidence = "y" }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("No such button", Case.Sensitive);
        session.Situations.ShouldBeEmpty();
    }

    [Fact]
    public void Answer_AskPersonAtAfterAnswer_IsRefused()
    {
        var server = Server();
        var session = server.OpenJudge("run", 1, JudgeMoment.AfterAnswer, ["7.1"]);

        var reply = server.Answer(
            TokenOf(session),
            PressJudge(
                JudgeButtons.AskPerson,
                new { criterion = "rule-gap", seen = "x", evidence = "y", question = "Is this allowed?" }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("No such button", Case.Sensitive);
        session.Situations.ShouldBeEmpty();
    }

    [Fact]
    public void Answer_ListedButtonOfEachSet_IsNeverNoSuchButton()
    {
        // A button tools/list shows must be pressable at that address, whatever set it is.
        var server = Server();

        foreach (var set in Enum.GetValues<ButtonSet>())
        {
            var listed = ToolsOf(server.Answer(
                TokenOf(server.Open("run", 1, set)), Message("tools/list")));

            foreach (var name in listed)
            {
                var buttons = server.Open("run", 1, set);

                Text(server.Answer(TokenOf(buttons), PressTool(name)))
                    .ShouldNotContain("No such button", Case.Sensitive);
            }
        }
    }

    [Fact]
    public void Answer_UnlistedButtonOfEachSet_IsNoSuchButton()
    {
        // A name the set does not offer must be refused, or an agent could press a button it was never shown.
        var server = Server();
        var everyButton = EveryButtonOfEachSet(server);

        foreach (var set in Enum.GetValues<ButtonSet>())
        {
            var listed = ToolsOf(server.Answer(
                TokenOf(server.Open("run", 1, set)), Message("tools/list")));

            foreach (var name in everyButton.Where(button => !listed.Contains(button)))
            {
                var buttons = server.Open("run", 1, set);
                var reply = server.Answer(TokenOf(buttons), PressTool(name));

                Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
                Text(reply).ShouldBe($"No such button: {name}.");
            }
        }
    }

    [Fact]
    public void Answer_ListedButtonAtEachJudgeMoment_IsNeverNoSuchButton()
    {
        // The moment decides the list, so every button it shows must be pressable there.
        var server = Server();

        foreach (var moment in Enum.GetValues<JudgeMoment>())
        {
            var listed = ToolsOf(server.Answer(
                TokenOf(server.OpenJudge("run", 1, moment)), Message("tools/list")));

            foreach (var name in listed)
            {
                var session = server.OpenJudge("run", 1, moment);

                Text(server.Answer(TokenOf(session), PressTool(name)))
                    .ShouldNotContain("No such button", Case.Sensitive);
            }
        }
    }

    [Fact]
    public void Answer_UnlistedButtonAtEachJudgeMoment_IsNoSuchButton()
    {
        // A button another moment offers must be refused here, or the list and the press could disagree.
        var server = Server();
        var everyButton = EveryButtonOfEachMoment(server);

        foreach (var moment in Enum.GetValues<JudgeMoment>())
        {
            var listed = ToolsOf(server.Answer(
                TokenOf(server.OpenJudge("run", 1, moment)), Message("tools/list")));

            foreach (var name in everyButton.Where(button => !listed.Contains(button)))
            {
                var session = server.OpenJudge("run", 1, moment);
                var reply = server.Answer(TokenOf(session), PressTool(name));

                Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
                Text(reply).ShouldBe($"No such button: {name}.");
            }
        }
    }

    // Every button any set shows, so a name added to one set is still checked against the others.
    private static IReadOnlyList<string> EveryButtonOfEachSet(ButtonServer server) =>
        [.. Enum.GetValues<ButtonSet>()
            .SelectMany(set => ToolsOf(server.Answer(
                TokenOf(server.Open("run", 1, set)), Message("tools/list"))))
            .Distinct()];

    // Every button any moment shows, so a name added to one moment is still checked against the others.
    private static IReadOnlyList<string> EveryButtonOfEachMoment(ButtonServer server) =>
        [.. Enum.GetValues<JudgeMoment>()
            .SelectMany(moment => ToolsOf(server.Answer(
                TokenOf(server.OpenJudge("run", 1, moment)), Message("tools/list"))))
            .Distinct()];

    [Fact]
    public void Answer_InitializeAtAJudgeAddress_AnswersAsAStepAddressDoes()
    {
        // Both kinds of address speak the same protocol; only the buttons they offer differ.
        var server = Server();
        var step = server.Open("run", 1);
        var judge = server.OpenJudge("run", 1, JudgeMoment.AfterRound);

        foreach (var method in new[] { "initialize", "ping", "unknown" })
        {
            server.Answer(TokenOf(step), Message(method)).Body
                .ShouldBe(server.Answer(TokenOf(judge), Message(method)).Body);
        }
    }

    private static string Text(ButtonReply reply) =>
        JsonNode.Parse(reply.Body!)!["result"]!["content"]![0]!["text"]!.GetValue<string>();

    private static JsonNode Result(ButtonReply reply) =>
        JsonNode.Parse(reply.Body!)!["result"]!;

    private static string PressWith(string name, object arguments, int id = 1) =>
        Message("tools/call", id, JsonSerializer.Serialize(new { name, arguments }));

    private static LedgerFinding Finding(
        string id,
        FindingStatus status = FindingStatus.Open,
        FindingBucket bucket = FindingBucket.MustFix,
        RunStepKind raisedBy = RunStepKind.Review) =>
        new()
        {
            Id = id,
            RaisedBy = 1,
            RaisedByKind = raisedBy,
            Round = 1,
            Bucket = bucket,
            What = "something is wrong",
            Status = status,
        };

    private static FindingsHanded Handed(
        IReadOnlyList<LedgerFinding>? known = null,
        IReadOnlyList<LedgerFinding>? toAnswer = null,
        IReadOnlyList<LedgerFinding>? raisable = null)
    {
        known ??= [];
        toAnswer ??= [];
        raisable ??= [];

        return new FindingsHanded(known, toAnswer, toAnswer, raisable, known);
    }

    private static IReadOnlyList<string> ToolNames(ButtonReply reply) =>
        JsonNode.Parse(reply.Body!)!["result"]!["tools"]!.AsArray()
            .Select(tool => tool!["name"]!.GetValue<string>())
            .ToList();

    [Fact]
    public void Answer_ToolsListForAReview_OffersTheVerdictAndBothFindingButtons()
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Review);

        ToolNames(server.Answer(TokenOf(buttons), Message("tools/list")))
            .ShouldBe([VerdictButton.Name, ReportFindingButton.Name, AnswerFindingButton.Name]);
    }

    [Fact]
    public void Answer_ToolsListForAFix_OffersOnlyAnswerFinding()
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Fix);

        ToolNames(server.Answer(TokenOf(buttons), Message("tools/list")))
            .ShouldBe([AnswerFindingButton.Name]);
    }

    [Fact]
    public void Answer_ToolsListForAReviewOutsideTheLoop_OffersOnlyTheVerdict()
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Verdict);

        ToolNames(server.Answer(TokenOf(buttons), Message("tools/list"))).ShouldBe([VerdictButton.Name]);
    }

    [Fact]
    public void Answer_ToolsListForACheck_OffersSubmitCheckAndReportFinding()
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Check);

        ToolNames(server.Answer(TokenOf(buttons), Message("tools/list")))
            .ShouldBe([CheckButton.Name, ReportFindingButton.Name]);
    }

    [Theory]
    [InlineData("PASS")]
    [InlineData("FAIL")]
    [InlineData("pass")]
    [InlineData("fail")]
    public void Answer_CheckPress_RecordsItsVerdict(string verdict)
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Check);

        var reply = server.Answer(TokenOf(buttons), PressCheck(verdict));

        Result(reply)["isError"].ShouldBeNull();
        buttons.CheckVerdict.ShouldBe(CheckButton.Read(verdict));
        buttons.Presses.ShouldBe(1);
    }

    [Fact]
    public void Answer_CheckPressesBlocked_RecordsItsLine()
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Check);

        var reply = server.Answer(TokenOf(buttons), PressCheck("BLOCKED", "Windows blocked the test host."));

        Text(reply).ShouldBe("Recorded: BLOCKED. You may press again to change it; the last press counts.");
        buttons.CheckVerdict.ShouldBe(CheckVerdict.Blocked);
        buttons.CheckLine.ShouldBe("Windows blocked the test host.");
    }

    [Fact]
    public void Answer_CheckPressesBlockedWithoutALine_RefusesAndRecordsNothing()
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Check);

        var reply = server.Answer(TokenOf(buttons), PressCheck("BLOCKED"));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("say in because what stopped");
        buttons.CheckVerdict.ShouldBeNull();
        buttons.CheckLine.ShouldBeNull();
        buttons.Presses.ShouldBe(1);
    }

    [Fact]
    public void Answer_BlockedWithoutALineThenPressedAgain_KeepsTheLast()
    {
        // A refused press changes nothing, so the step goes on and its next press counts.
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Check);
        var token = TokenOf(buttons);

        server.Answer(token, PressCheck("BLOCKED"));

        var reply = server.Answer(token, PressCheck("BLOCKED", "No SDK.", id: 2));

        Result(reply)["isError"].ShouldBeNull();
        buttons.CheckVerdict.ShouldBe(CheckVerdict.Blocked);
        buttons.CheckLine.ShouldBe("No SDK.");
        buttons.Presses.ShouldBe(2);
    }

    [Fact]
    public void Answer_CheckPressesTwice_KeepsTheLast()
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Check);
        var token = TokenOf(buttons);

        server.Answer(token, PressCheck("FAIL"));
        server.Answer(token, PressCheck("PASS", id: 2));

        buttons.CheckVerdict.ShouldBe(CheckVerdict.Pass);
        buttons.CheckLine.ShouldBeNull();
        buttons.Presses.ShouldBe(2);
    }

    [Fact]
    public void Answer_CheckPressesPassAfterAFailure_RefusesAndKeepsFail()
    {
        // PASS and a pressed failure never stand together (#420).
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Check);
        var token = TokenOf(buttons);

        server.Answer(token, PressFailure("ReaderTests.Buffers"));
        server.Answer(token, PressCheck("FAIL", id: 2));
        var reply = server.Answer(token, PressCheck("PASS", id: 3));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("Press submit_check with FAIL");
        buttons.CheckVerdict.ShouldBe(CheckVerdict.Fail);
        buttons.Reports.ShouldHaveSingleItem();
    }

    [Fact]
    public void Answer_CheckPressesAFailureAfterPass_RefusesAndRecordsNoFailure()
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Check);
        var token = TokenOf(buttons);

        server.Answer(token, PressCheck("PASS"));
        var reply = server.Answer(token, PressFailure("ReaderTests.Buffers", id: 2));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("Press submit_check with FAIL");
        buttons.CheckVerdict.ShouldBe(CheckVerdict.Pass);
        buttons.Reports.ShouldBeEmpty();
    }

    [Fact]
    public void Answer_CheckPressesFailThenAFailureAfterPass_RecordsBoth()
    {
        // The way out of a PASS pressed too early: FAIL first, then the failure.
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Check);
        var token = TokenOf(buttons);

        server.Answer(token, PressCheck("PASS"));
        server.Answer(token, PressCheck("FAIL", id: 2));
        var reply = server.Answer(token, PressFailure("ReaderTests.Buffers", id: 3));

        Result(reply)["isError"]?.GetValue<bool>().ShouldNotBe(true);
        buttons.CheckVerdict.ShouldBe(CheckVerdict.Fail);
        buttons.Reports.ShouldHaveSingleItem().Failure.ShouldBe("ReaderTests.Buffers");
    }

    [Fact]
    public void Answer_CheckPressesAnUnknownVerdict_Refuses()
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Check);

        var reply = server.Answer(TokenOf(buttons), PressCheck("REVISE"));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("PASS, FAIL, BLOCKED");
        buttons.CheckVerdict.ShouldBeNull();
    }

    [Fact]
    public void Answer_ReviewReportsAFinding_RecordsItWithNoIdYet()
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Review);

        var reply = server.Answer(TokenOf(buttons), PressWith(ReportFindingButton.Name, new
        {
            bucket = "MUST_FIX",
            what = "the reader does not buffer",
            file = "src/Reader.cs",
            line = 2,
            breaks = "the card asks for buffering",
        }));

        Result(reply)["isError"].ShouldBeNull();
        Text(reply).ShouldContain("the step's finding 1");

        var report = buttons.Reports.ShouldHaveSingleItem();

        report.Id.ShouldBeNull();
        report.Bucket.ShouldBe(FindingBucket.MustFix);
        report.File.ShouldBe("src/Reader.cs");
        report.Line.ShouldBe(2);
    }

    [Theory]
    [InlineData("file")]
    [InlineData("line")]
    [InlineData("breaks")]
    public void Answer_ReviewReportWithoutFileLineOrBreaks_RefusesAndSaysWhatIsMissing(string missing)
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Review);
        var arguments = new Dictionary<string, object?>
        {
            ["bucket"] = "MUST_FIX",
            ["what"] = "the reader does not buffer",
            ["file"] = "src/Reader.cs",
            ["line"] = 2,
            ["breaks"] = "the card asks for buffering",
        };

        arguments.Remove(missing);

        var reply = server.Answer(TokenOf(buttons), PressWith(ReportFindingButton.Name, arguments));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("needs its file, its line");
        buttons.Reports.ShouldBeEmpty();
    }

    [Fact]
    public void Answer_ReviewReportNamingAFailure_Refuses()
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Review);

        var reply = server.Answer(TokenOf(buttons), PressWith(ReportFindingButton.Name, new
        {
            bucket = "MUST_FIX",
            what = "the reader does not buffer",
            file = "src/Reader.cs",
            line = 2,
            breaks = "the card asks for buffering",
            failure = "ReaderTests.Buffers",
        }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("only a check names a failure");
    }

    [Fact]
    public void Answer_ReviewRaisesAnUnknownIdAgain_Refuses()
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Review, Handed());

        var reply = server.Answer(TokenOf(buttons), PressWith(ReportFindingButton.Name, new
        {
            bucket = "MUST_FIX",
            what = "still wrong",
            file = "src/Reader.cs",
            line = 2,
            breaks = "the card asks for buffering",
            id = "R1-9",
        }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("R1-9 is not a finding a review raised");
    }

    [Fact]
    public void Answer_CheckReportsAFailingTestWithoutFileOrLine_RecordsItAsMustFix()
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Check);

        var reply = server.Answer(TokenOf(buttons), PressWith(ReportFindingButton.Name, new
        {
            bucket = "MUST_FIX",
            what = "the loop does not stop",
            failure = "KnowledgeNetwork.Orchestration.Tests.LoopRulesTests.AfterStepEnded_Fail_AddsAFix",
        }));

        Result(reply)["isError"].ShouldBeNull();
        Text(reply).ShouldContain("Recorded: KnowledgeNetwork.Orchestration.Tests.LoopRulesTests.AfterStepEnded_Fail_AddsAFix.");

        var report = buttons.Reports.ShouldHaveSingleItem();

        report.Bucket.ShouldBe(FindingBucket.MustFix);
        report.File.ShouldBeNull();
        report.Line.ShouldBeNull();
    }

    [Fact]
    public void Answer_CheckReportsABuildErrorByFileAndCode_RecordsIt()
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Check);

        var reply = server.Answer(TokenOf(buttons), PressWith(ReportFindingButton.Name, new
        {
            bucket = "MUST_FIX",
            what = "the build fails",
            failure = "src/backend/Foo.cs CS0103",
        }));

        Result(reply)["isError"].ShouldBeNull();
        buttons.Reports.ShouldHaveSingleItem().Failure.ShouldBe("src/backend/Foo.cs CS0103");
    }

    [Fact]
    public void Answer_CheckReportsAnOptionalFinding_Refuses()
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Check);

        var reply = server.Answer(TokenOf(buttons), PressWith(ReportFindingButton.Name, new
        {
            bucket = "OPTIONAL",
            what = "the loop is slow",
            failure = "ReaderTests.Buffers",
        }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("every failure a check reports is MUST_FIX");
    }

    [Fact]
    public void Answer_CheckReportWithoutAFailure_Refuses()
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Check);

        var reply = server.Answer(TokenOf(buttons), PressWith(ReportFindingButton.Name, new
        {
            bucket = "MUST_FIX",
            what = "the build fails",
        }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("name the failure");
    }

    [Fact]
    public void Answer_CheckReportsTheSameFailureTwice_KeepsTheLast()
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Check);
        var token = TokenOf(buttons);

        server.Answer(token, PressWith(ReportFindingButton.Name, new
        {
            bucket = "MUST_FIX",
            what = "first",
            failure = "ReaderTests.Buffers",
        }));
        server.Answer(token, PressWith(ReportFindingButton.Name, new
        {
            bucket = "MUST_FIX",
            what = "second",
            failure = "ReaderTests.Buffers",
        }, id: 2));

        buttons.Reports.ShouldHaveSingleItem().What.ShouldBe("second");
        buttons.Presses.ShouldBe(2);
    }

    [Fact]
    public void Answer_ReviewAnswersACheckFailure_Refuses()
    {
        var server = Server();
        var check = Finding("C1-1", raisedBy: RunStepKind.Check);
        var buttons = server.Open("run", 1, ButtonSet.Review, Handed([check], [], [check]));

        var reply = server.Answer(TokenOf(buttons), PressWith(AnswerFindingButton.Name, new
        {
            id = "C1-1",
            answer = "FIXED",
        }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("only the reviewer that raised C1-1 answers it");
    }

    [Fact]
    public void Answer_ReviewDropsWithoutAReason_Refuses()
    {
        var server = Server();
        var finding = Finding("R1-1");
        var buttons = server.Open("run", 1, ButtonSet.Review, Handed([finding], [finding], [finding]));

        var reply = server.Answer(TokenOf(buttons), PressWith(AnswerFindingButton.Name, new
        {
            id = "R1-1",
            answer = "DROPPED",
        }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("say which reason from the fix you accept");
    }

    [Fact]
    public void Answer_FixAnswersNotFixedWithoutAReason_Refuses()
    {
        var server = Server();
        var finding = Finding("R1-1");
        var buttons = server.Open("run", 1, ButtonSet.Fix, Handed([finding], [finding]));

        var reply = server.Answer(TokenOf(buttons), PressWith(AnswerFindingButton.Name, new
        {
            id = "R1-1",
            answer = "NOT_FIXED",
        }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("say what you changed, or why not");
    }

    [Fact]
    public void Answer_FixAnswersAFindingNotOpen_Refuses()
    {
        var server = Server();
        var finding = Finding("R1-1", FindingStatus.Fixed);
        var buttons = server.Open("run", 1, ButtonSet.Fix, Handed([finding], []));

        var reply = server.Answer(TokenOf(buttons), PressWith(AnswerFindingButton.Name, new
        {
            id = "R1-1",
            answer = "FIXED",
            because = "changed it",
        }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("R1-1 is not an open finding");
    }

    [Fact]
    public void Answer_FixAnswersDuplicateOfItself_Refuses()
    {
        var server = Server();
        var finding = Finding("R1-1");
        var buttons = server.Open("run", 1, ButtonSet.Fix, Handed([finding], [finding]));

        var reply = server.Answer(TokenOf(buttons), PressWith(AnswerFindingButton.Name, new
        {
            id = "R1-1",
            answer = "DUPLICATE",
            duplicate_of = "R1-1",
        }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldContain("name the id of the other finding this one repeats");
    }

    [Fact]
    public void Answer_FixAnswersDuplicateOfAnOpenFinding_Records()
    {
        var server = Server();
        var first = Finding("R1-1");
        var second = Finding("R1-2");
        var buttons = server.Open("run", 1, ButtonSet.Fix, Handed([first, second], [first, second]));

        var reply = server.Answer(TokenOf(buttons), PressWith(AnswerFindingButton.Name, new
        {
            id = "R1-2",
            answer = "DUPLICATE",
            duplicate_of = "R1-1",
        }));

        Text(reply).ShouldBe("Recorded: R1-2 DUPLICATE. The last press about R1-2 counts.");
        buttons.Answers.ShouldHaveSingleItem().DuplicateOf.ShouldBe("R1-1");
    }

    [Fact]
    public void Answer_FixAnswersDuplicateOfAFindingNotOpen_Refuses()
    {
        var server = Server();
        var open = Finding("R1-1");
        var closed = Finding("R1-2", FindingStatus.Fixed);
        var buttons = server.Open("run", 1, ButtonSet.Fix, new FindingsHanded([open], [open], [open], [], [open, closed]));

        var reply = server.Answer(TokenOf(buttons), PressWith(AnswerFindingButton.Name, new
        {
            id = "R1-1",
            answer = "DUPLICATE",
            duplicate_of = "R1-2",
        }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldBe("Not recorded: R1-2 is not open, so it cannot be the finding this one repeats.");
        buttons.Answers.ShouldBeEmpty();
    }

    [Fact]
    public void Answer_FixAnswersTwoFindingsDuplicatesOfEachOther_RefusesTheSecond()
    {
        var server = Server();
        var first = Finding("R1-1");
        var second = Finding("R1-2");
        var buttons = server.Open("run", 1, ButtonSet.Fix, Handed([first, second], [first, second]));
        var token = TokenOf(buttons);

        server.Answer(token, PressWith(AnswerFindingButton.Name, new
        {
            id = "R1-1",
            answer = "DUPLICATE",
            duplicate_of = "R1-2",
        }));
        var reply = server.Answer(token, PressWith(AnswerFindingButton.Name, new
        {
            id = "R1-2",
            answer = "DUPLICATE",
            duplicate_of = "R1-1",
        }, id: 2));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldBe("Not recorded: you answered R1-1 as a duplicate, so it cannot be the finding this one repeats.");
        buttons.Answers.ShouldHaveSingleItem().Id.ShouldBe("R1-1");
    }

    [Fact]
    public void Answer_FixAnswersTheSameIdTwice_KeepsTheLast()
    {
        var server = Server();
        var finding = Finding("R1-1");
        var buttons = server.Open("run", 1, ButtonSet.Fix, Handed([finding], [finding]));
        var token = TokenOf(buttons);

        server.Answer(token, PressWith(AnswerFindingButton.Name, new
        {
            id = "R1-1",
            answer = "FIXED",
            because = "changed it",
        }));
        server.Answer(token, PressWith(AnswerFindingButton.Name, new
        {
            id = "R1-1",
            answer = "NOT_FIXED",
            because = "src/Reader.cs:2 is fine",
        }, id: 2));

        buttons.Answers.ShouldHaveSingleItem().Answer.ShouldBe(FindingAnswerKind.NotFixed);
        buttons.Presses.ShouldBe(2);
    }

    [Fact]
    public void Answer_FixPressesReportFinding_RefusesAsNoSuchButton()
    {
        var server = Server();
        var buttons = server.Open("run", 1, ButtonSet.Fix);

        var reply = server.Answer(TokenOf(buttons), PressWith(ReportFindingButton.Name, new
        {
            bucket = "MUST_FIX",
            what = "something",
        }));

        Result(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        Text(reply).ShouldBe("No such button: report_finding.");
    }
}
