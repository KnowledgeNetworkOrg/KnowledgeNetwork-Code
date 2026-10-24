using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.LiveUpdates;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

/// <summary>
/// A Check or a Review that finished without pressing its answer is asked once more, in the same
/// session (ADR-010, addendum of 2026-10-23).
/// </summary>
public sealed class AgentStepRunnerRunAsyncAskedAgainTests : AgentStepRunnerTestsBase
{
    private const string SecondAskSaid = "The answer came on a second ask.";

    private static (string Name, object Arguments) CheckPress(string verdict, string? because = null) =>
        (CheckButton.Name, new { verdict, because });

    private static (string Name, object Arguments) VerdictPress(string verdict) =>
        (VerdictButton.Name, new { verdict });

    private static (string Name, object Arguments) FailurePress(string failure) =>
        (ReportFindingButton.Name, new { bucket = "MUST_FIX", what = failure, failure });

    private static (string Name, object Arguments) FindingPress() =>
        (ReportFindingButton.Name, new
        {
            bucket = "MUST_FIX",
            what = "the reader does not buffer",
            file = "src/Reader.cs",
            line = 2,
            breaks = "the card asks for buffering",
        });

    /// <summary>A Review outside any loop, which is offered only the verdict button.</summary>
    private static Run PlainReviewRun(TempRepository repository) =>
        RunBuilder.WithSteps(StepBuilder.Review().InStage(RunStage.PlanReview))
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

    private static Run LoopReviewRun(TempRepository repository) =>
        RunBuilder.WithSteps(StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1))
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

    private static Task<AgentStepResult> RunAt(
        TempRepository repository, IAgentHarness agent, Run run, int position, CancellationToken cancellationToken = default) =>
        new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(run, position, Brief, cancellationToken);

    private static Task<string> WordsOfAsync(TempRepository repository, Run run, int position, AgentStepResult result) =>
        repository.Commits.FileAsync(
            repository.Path,
            result.Commit!,
            StepFiles.PathOf(run, run.Steps[position].Id, run.Steps[position] with { RanWith = result.RanWith }));

    [NeedsGitFact]
    public async Task RunAsync_CheckPressesOnTheSecondAsk_EndsWithItsAnswerAndSaysSo()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.AskedAgain(AgentStepRunnerBuilder.Buttons, [CheckPress("PASS")]);
        var result = await Run(repository, agent, RunStepKind.Check);

        result.Succeeded.ShouldBeTrue(result.Detail);
        result.CheckVerdict.ShouldBe(CheckVerdict.Pass);
        result.Outcome.ShouldBe(AgentOutcome.Succeeded);
        result.Detail.ShouldContain($"The build and tests passed. {SecondAskSaid}", Case.Sensitive);

        var (first, second) = (agent.Requests[0], agent.Requests[1]);

        agent.Requests.Count.ShouldBe(2);
        first.ResumeSessionId.ShouldBeNull();
        first.Timeout.ShouldBeNull();
        second.ResumeSessionId.ShouldBe("session");
        second.ButtonsAddress.ShouldBe(first.ButtonsAddress);
        second.Timeout.ShouldBe(TimeSpan.FromMinutes(10));
        second.Prompt.ShouldBe(AgentPrompts.AnswerMissing(RunStepKind.Check, findingButtons: true));
        second.WorkingDirectory.ShouldBe(first.WorkingDirectory);
        second.Model.ShouldBe(first.Model);
        second.Effort.ShouldBe(first.Effort);

        // The session recorded is the first run's, not the one the extra ask reported.
        result.SessionId.ShouldBe("session");
        (await repository.TrailersOfHeadAsync())["Session"].ShouldBe("session");
        (await repository.MessageOfHeadAsync()).Split('\n')[0].ShouldStartWith("Check #31", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckFailsOrIsBlockedOnTheSecondAsk_KeepsThatAnswerAndSaysSo()
    {
        using var repository = await TempRepository.NewAsync();

        var failing = ScriptedAgent.AskedAgain(
            AgentStepRunnerBuilder.Buttons, [FailurePress("ReaderTests.Buffers"), CheckPress("FAIL")]);
        var failed = await Run(repository, failing, RunStepKind.Check);

        failed.Succeeded.ShouldBeFalse();
        failed.CheckVerdict.ShouldBe(CheckVerdict.Fail);
        failed.Detail.ShouldContain($"ReaderTests.Buffers. {SecondAskSaid}", Case.Sensitive);
        failing.Requests.Count.ShouldBe(2);

        var blocking = ScriptedAgent.AskedAgain(AgentStepRunnerBuilder.Buttons, [CheckPress("BLOCKED", "no SDK")]);
        var blocked = await Run(repository, blocking, RunStepKind.Check);

        blocked.CheckVerdict.ShouldBe(CheckVerdict.Blocked);
        blocked.Detail.ShouldContain($"outside the change: no SDK. {SecondAskSaid}", Case.Sensitive);
        blocking.Requests.Count.ShouldBe(2);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckAskedAgain_KeepsTheFirstRunsWordsAndDropsTheSecondsClosingWords()
    {
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build();
        var position = run.Steps.ToList().FindIndex(step => step.Kind == RunStepKind.Check);

        var agent = ScriptedAgent.AskedAgain(
            AgentStepRunnerBuilder.Buttons,
            [CheckPress("PASS")],
            firstReply: "Failures: none\nVerify: ran — passed\nFIRST-RUN-WORDS",
            secondReply: "SECOND-RUN-WORDS");
        var result = await RunAt(repository, agent, run, position);

        result.Succeeded.ShouldBeTrue(result.Detail);

        var words = await WordsOfAsync(repository, run, position, result);

        words.ShouldContain("FIRST-RUN-WORDS", Case.Sensitive);
        words.ShouldNotContain("SECOND-RUN-WORDS", Case.Sensitive);
        result.Detail.ShouldContain("Verify: ran — passed.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPressesNothingOnTheSecondAskEither_FailsAfterTwoRequests()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.AskedAgain(AgentStepRunnerBuilder.Buttons, []);
        var result = await Run(repository, agent, RunStepKind.Check);

        result.Succeeded.ShouldBeFalse();
        result.CheckVerdict.ShouldBeNull();
        result.Detail.ShouldContain("the check finished without pressing its answer", Case.Sensitive);
        result.Detail.ShouldNotContain(SecondAskSaid, Case.Sensitive);
        agent.Requests.Count.ShouldBe(2);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPressesThenEndsFailedOrTimedOutOnTheSecondAsk_StaysFailed()
    {
        using var repository = await TempRepository.NewAsync();

        foreach (var ending in new[] { AgentOutcome.Failed, AgentOutcome.TimedOut })
        {
            var agent = ScriptedAgent.AskedAgain(
                AgentStepRunnerBuilder.Buttons, [CheckPress("PASS")], secondOutcome: ending);
            var result = await Run(repository, agent, RunStepKind.Check);

            result.Succeeded.ShouldBeFalse(ending.ToString());
            result.CheckVerdict.ShouldBeNull(ending.ToString());
            result.Outcome.ShouldBe(ending);
            result.Detail.ShouldNotContain(SecondAskSaid, Case.Sensitive);
            result.Detail.ShouldNotContain("First words", Case.Sensitive);
            agent.Requests.Count.ShouldBe(2, ending.ToString());
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondAskFails_GivesTheSecondAsksOwnReason()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.AskedAgain(
            AgentStepRunnerBuilder.Buttons, [], secondReply: "The agent crashed.", secondOutcome: AgentOutcome.Failed);
        var result = await Run(repository, agent, RunStepKind.Check);

        result.Detail.ShouldStartWith("The check step failed: The agent crashed.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondAskTimesOut_SaysItWasStoppedAtTheSecondAsksLimit()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.AskedAgain(
            AgentStepRunnerBuilder.Buttons, [], secondOutcome: AgentOutcome.TimedOut);
        var result = await Run(repository, agent, RunStepKind.Check);

        result.Detail.ShouldBe(
            "The agent was asked once more for its answer and was stopped after 10 minutes without finishing.");
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPressedAFailureButNoAnswer_KeepsTheFailureWhenTheAnswerComesOnTheSecondAsk()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.AskedAgain(
            AgentStepRunnerBuilder.Buttons,
            [CheckPress("FAIL")],
            firstPresses: [FailurePress("ReaderTests.Buffers")]);
        var result = await Run(repository, agent, RunStepKind.Check);

        result.Succeeded.ShouldBeFalse();
        result.CheckVerdict.ShouldBe(CheckVerdict.Fail);

        var kept = result.Findings.ShouldNotBeNull().Reports.ShouldHaveSingleItem();

        kept.Failure.ShouldBe("ReaderTests.Buffers");
        result.Detail.ShouldContain("ReaderTests.Buffers", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckEndsWithoutItsAnswerAndCannotBeAsked_IsNotAskedAgain()
    {
        using var repository = await TempRepository.NewAsync();

        var endings = new (string Name, AgentOutcome Outcome, string? Session)[]
        {
            ("crashed", AgentOutcome.Failed, "session"),
            ("timed out", AgentOutcome.TimedOut, "session"),
            ("out of allowance", AgentOutcome.OutOfAllowance, "session"),
            ("no session id", AgentOutcome.Succeeded, null),
        };

        foreach (var (name, outcome, session) in endings)
        {
            var agent = ScriptedAgent.Saying("dotnet test", outcome, session);
            var result = await Run(repository, agent, RunStepKind.Check);

            result.Succeeded.ShouldBeFalse(name);
            agent.Requests.ShouldHaveSingleItem(name);
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckCancelledAsItFinishes_IsNotAskedAgain()
    {
        using var repository = await TempRepository.NewAsync();
        using var cancel = new CancellationTokenSource();

        var agent = new ScriptedAgent(_ =>
        {
            cancel.Cancel();

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "dotnet test", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        });

        var run = RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build();
        var position = run.Steps.ToList().FindIndex(step => step.Kind == RunStepKind.Check);
        var result = await RunAt(repository, agent, run, position, cancel.Token);

        result.Succeeded.ShouldBeFalse();
        agent.Requests.ShouldHaveSingleItem();
    }

    [NeedsGitFact]
    public async Task RunAsync_PlanEditOrFixThatPressesNothing_IsNeverAskedAgain()
    {
        using var repository = await TempRepository.NewAsync();

        var planner = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        (await Run(repository, planner, RunStepKind.Plan)).Succeeded.ShouldBeTrue();
        planner.Requests.ShouldHaveSingleItem();

        var editor = ScriptedAgent.Saying("I changed it.");
        (await Run(repository, editor, RunStepKind.Edit)).Succeeded.ShouldBeFalse();
        editor.Requests.ShouldHaveSingleItem();

        using var fixRepository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(fixRepository.Path)
            .OnBranch(RunBranch)
            .Build();

        var before = await BeforeTheFixAsync(fixRepository, run);
        var fixer = ScriptedAgent.Saying("Nothing to fix.");
        var fixedResult = await RunAt(fixRepository, fixer, before, 4);

        fixedResult.Detail.ShouldNotContain(SecondAskSaid, Case.Sensitive);
        fixer.Requests.ShouldHaveSingleItem();
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckAskedAgain_RecordsOneCostWithTheSumOfBothRuns()
    {
        using var repository = await TempRepository.NewAsync();

        var costs = new PretendStepCosts();
        var run = RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build();
        var position = run.Steps.ToList().FindIndex(step => step.Kind == RunStepKind.Check);

        var agent = ScriptedAgent.AskedAgain(AgentStepRunnerBuilder.Buttons, [CheckPress("PASS")]);
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithCosts(costs)
            .WithDiagnostics(Options.Create(new DiagnosticsOptions { RecordRunActivity = true }))
            .Build()
            .RunAsync(run, position, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);

        var cost = costs.Recorded.ShouldHaveSingleItem();

        cost.Duration.ShouldBe(TimeSpan.FromSeconds(3));
        cost.Turns.ShouldBe(5);
        cost.SizeInDollars.ShouldBe(0.15m);
        cost.Outcome.ShouldBe(AgentOutcome.Succeeded);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckAskedAgain_PublishesBothRunsUnderTheSameStep()
    {
        using var repository = await TempRepository.NewAsync();
        var hub = new RunEventHub();
        var run = RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build();
        var position = run.Steps.ToList().FindIndex(step => step.Kind == RunStepKind.Check);

        var agent = ScriptedAgent.AskedAgain(AgentStepRunnerBuilder.Buttons, [CheckPress("PASS")]);

        await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithEvents(hub)
            .Build()
            .RunAsync(run, position, Brief);

        hub.Close(run.Id);

        var published = new List<RunPublishedEvent>();

        await foreach (var next in hub.WatchAsync(run.Id))
        {
            published.Add(next);
        }

        var finished = published.Where(e => e.Event is AgentRunFinished).ToList();

        finished.Count.ShouldBe(2);
        finished.ShouldAllBe(e => e.Step == "Check" && e.Position == position);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckAskedAgain_LogsTheAskAndHowItEnded()
    {
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build();
        var position = run.Steps.ToList().FindIndex(step => step.Kind == RunStepKind.Check);

        run = run.WithStep(position, step => step with { Model = "model-x" });

        async Task<(string Asking, string Answer)> LogOfAsync(IReadOnlyList<(string Name, object Arguments)> secondPresses)
        {
            var factory = new RecordingLoggerFactory();

            await new AgentStepRunnerBuilder(
                    new TestAgentRegistry(ScriptedAgent.AskedAgain(AgentStepRunnerBuilder.Buttons, secondPresses)),
                    repository.Commits)
                .WithLogger(factory.CreateLogger<AgentStepRunner>())
                .WithLoggerFactory(factory)
                .Build()
                .RunAsync(run, position, Brief);

            var lines = factory.EntriesOf<AgentStepRunner>().Select(entry => entry.Message).ToList();

            return (
                lines.Where(line => line.Contains("asking once more", StringComparison.Ordinal)).ToList().ShouldHaveSingleItem(),
                lines.Where(line => line.Contains("the second ask", StringComparison.Ordinal)).ToList().ShouldHaveSingleItem());
        }

        var answered = await LogOfAsync([CheckPress("PASS")]);
        var unanswered = await LogOfAsync([]);

        foreach (var line in new[] { answered.Asking, answered.Answer, unanswered.Asking, unanswered.Answer })
        {
            line.ShouldContain(run.Id, Case.Sensitive);
            line.ShouldContain("model-x", Case.Sensitive);
        }

        answered.Answer.ShouldContain("was answered", Case.Sensitive);
        unanswered.Answer.ShouldContain("was not answered", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewPressesOnTheSecondAsk_EndsWithItsVerdictAndSaysSo()
    {
        using var repository = await TempRepository.NewAsync();

        foreach (var (press, verdict) in new[] { ("PASS", ReviewVerdict.Pass), ("MINOR", ReviewVerdict.Minor), ("REVISE", ReviewVerdict.Revise) })
        {
            var agent = ScriptedAgent.AskedAgain(AgentStepRunnerBuilder.Buttons, [VerdictPress(press)]);
            var result = await RunAt(repository, agent, PlainReviewRun(repository), 0);

            result.Succeeded.ShouldBeTrue(result.Detail);
            result.Verdict.ShouldBe(verdict);
            result.Detail.ShouldContain($"Reviewed the change in 3s: {press}. {SecondAskSaid}", Case.Sensitive);

            agent.Requests.Count.ShouldBe(2);
            agent.Requests[1].ResumeSessionId.ShouldBe("session");
            agent.Requests[1].ButtonsAddress.ShouldBe(agent.Requests[0].ButtonsAddress);
            agent.Requests[1].Timeout.ShouldBe(TimeSpan.FromMinutes(10));
            agent.Requests[1].Prompt.ShouldBe(AgentPrompts.AnswerMissing(RunStepKind.Review, findingButtons: false));
            result.SessionId.ShouldBe("session");
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewPressesNothingOnTheSecondAskEither_FailsAfterTwoRequests()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.AskedAgain(AgentStepRunnerBuilder.Buttons, []);
        var result = await RunAt(repository, agent, PlainReviewRun(repository), 0);

        result.Succeeded.ShouldBeFalse();
        result.Verdict.ShouldBeNull();
        result.Detail.ShouldContain("the reviewer finished without giving a verdict", Case.Sensitive);
        result.Detail.ShouldNotContain(SecondAskSaid, Case.Sensitive);
        agent.Requests.Count.ShouldBe(2);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewAskedAgain_KeepsTheFirstRunsWordsAndDropsTheSecondsClosingWords()
    {
        using var repository = await TempRepository.NewAsync();
        var run = AllKinds(repository);

        var agent = ScriptedAgent.AskedAgain(
            AgentStepRunnerBuilder.Buttons,
            [VerdictPress("PASS")],
            firstReply: "Must fix: none.\nFIRST-RUN-WORDS",
            secondReply: "SECOND-RUN-WORDS");
        var result = await RunAt(repository, agent, run, 3);

        result.Succeeded.ShouldBeTrue(result.Detail);

        var words = await WordsOfAsync(repository, run, 3, result);

        words.ShouldContain("FIRST-RUN-WORDS", Case.Sensitive);
        words.ShouldNotContain("SECOND-RUN-WORDS", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewTheLoopOwns_FindingsWithoutAVerdictAreNotTheAnswer()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.AskedAgain(
            AgentStepRunnerBuilder.Buttons,
            [VerdictPress("REVISE")],
            firstPresses: [FindingPress()]);
        var result = await RunAt(repository, agent, LoopReviewRun(repository), 0);

        result.Succeeded.ShouldBeTrue(result.Detail);
        result.Verdict.ShouldBe(ReviewVerdict.Revise);
        result.Detail.ShouldContain($"REVISE. {SecondAskSaid}", Case.Sensitive);
        result.Findings.ShouldNotBeNull().Reports.ShouldHaveSingleItem().Bucket.ShouldBe(FindingBucket.MustFix);

        agent.Requests.Count.ShouldBe(2);
        agent.Requests[1].ResumeSessionId.ShouldBe("session");
        agent.Requests[1].Prompt.ShouldBe(AgentPrompts.AnswerMissing(RunStepKind.Review, findingButtons: true));
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewTheLoopOwnsPressesNothingOnTheSecondAsk_FailsAfterTwoRequests()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.AskedAgain(AgentStepRunnerBuilder.Buttons, [], firstPresses: [FindingPress()]);
        var result = await RunAt(repository, agent, LoopReviewRun(repository), 0);

        result.Succeeded.ShouldBeFalse();
        result.Verdict.ShouldBeNull();
        result.Findings.ShouldBeNull();
        result.Detail.ShouldContain("the reviewer finished without giving a verdict", Case.Sensitive);
        agent.Requests.Count.ShouldBe(2);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewEndsWithoutItsVerdictAndCannotBeAsked_IsNotAskedAgain()
    {
        using var repository = await TempRepository.NewAsync();

        var endings = new (string Name, AgentOutcome Outcome, string? Session)[]
        {
            ("crashed", AgentOutcome.Failed, "session"),
            ("timed out", AgentOutcome.TimedOut, "session"),
            ("out of allowance", AgentOutcome.OutOfAllowance, "session"),
            ("no session id", AgentOutcome.Succeeded, null),
        };

        foreach (var (name, outcome, session) in endings)
        {
            var agent = ScriptedAgent.Saying("Must fix: none.", outcome, session);
            var result = await RunAt(repository, agent, AllKinds(repository), 3);

            result.Succeeded.ShouldBeFalse(name);
            agent.Requests.ShouldHaveSingleItem(name);
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewPressedBeforeItEnded_IsNotAskedAgain()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        var result = await RunAt(repository, agent, AllKinds(repository), 3);

        result.Succeeded.ShouldBeTrue(result.Detail);
        result.Detail.ShouldNotContain(SecondAskSaid, Case.Sensitive);
        agent.Requests.ShouldHaveSingleItem();
    }
}
