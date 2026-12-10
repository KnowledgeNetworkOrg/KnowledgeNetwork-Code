using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Commands;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Commands;

public sealed class WhatDidTheJudgeReportTests
{
    private static readonly Caller Caller = new("caller-1", "The caller");

    private static readonly DateTimeOffset Started =
        new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task RunAsync_UnknownRun_RefusesAsNoSuchThing()
    {
        var sessions = Substitute.For<IJudgeSessions>();

        var answer = await Ask(Substitute.For<IRunCoordinator>(), sessions, "missing");

        answer.Facts.ShouldBeNull();
        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldContain("missing");
    }

    [Fact]
    public async Task RunAsync_RunWithNoSessions_GivesAnEmptyList()
    {
        var facts = await FactsOf(RunBuilder.Usual().Build());

        facts.Count.ShouldBe(0);
        facts.Sessions.ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_RunJudgedByAnAgent_CarriesTheJudgesPick()
    {
        var run = RunBuilder.Usual().JudgedBy("opencode", "deepseek-v4", "high").Build();

        var facts = await FactsOf(run);

        facts.Judge.ShouldNotBeNull();
        facts.Judge!.Agent.ShouldBe("opencode");
        facts.Judge.Model.ShouldBe("deepseek-v4");
        facts.Judge.Effort.ShouldBe("high");
    }

    [Fact]
    public async Task RunAsync_SessionsStoredOutOfOrder_GivesThemOldestFirst()
    {
        var run = RunBuilder.Usual().Build();

        var facts = await FactsOf(
            run,
            Session(run, 2),
            Session(run, 3),
            Session(run, 1));

        facts.Sessions.Select(session => session.Number).ShouldBe([1, 2, 3]);
    }

    [Fact]
    public async Task RunAsync_FinishedSession_CarriesMomentRoundStepOutcomeAndSummary()
    {
        var run = RunBuilder.Usual().Build();
        var finished = Started.AddMinutes(1);
        var session = Session(run, 2) with
        {
            Moment = JudgeMoment.BeforeLand,
            Round = 1,
            StepId = 4,
            StepAttempt = 2,
            FinishedAt = finished,
            Outcome = JudgeSessionOutcome.Done,
            Summary = "The session's summary.",
        };

        var facts = await FactsOf(run, session);

        var row = facts.Sessions.ShouldHaveSingleItem();

        row.Number.ShouldBe(2);
        row.Moment.ShouldBe(JudgeMoment.BeforeLand);
        row.Round.ShouldBe(1);
        row.Step.ShouldBe(4);
        row.StepAttempt.ShouldBe(2);
        row.StartedAt.ShouldBe(Started);
        row.FinishedAt.ShouldBe(finished);
        row.Outcome.ShouldBe(JudgeSessionOutcome.Done);
        row.Summary.ShouldBe("The session's summary.");
    }

    [Fact]
    public async Task RunAsync_SessionStillRunning_HasNoOutcomeAndNoFinish()
    {
        var run = RunBuilder.Usual().Build();
        var session = Session(run, 1) with
        {
            FinishedAt = null,
            Outcome = null,
        };

        var facts = await FactsOf(run, session);

        var row = facts.Sessions.ShouldHaveSingleItem();

        row.FinishedAt.ShouldBeNull();
        row.Outcome.ShouldBeNull();
    }

    [Fact]
    public async Task RunAsync_SituationAskedAQuestion_CarriesWhatItNamedAndAsked()
    {
        var run = RunBuilder.Usual().Build();
        var session = Session(run, 1) with
        {
            Situations =
            [
                new JudgeSituation
                {
                    Criterion = "The card's naming rule.",
                    ProposedName = "the-name",
                    Seen = "Two names for one thing.",
                    Evidence = "src/Foo.cs:12.",
                    WrittenBy = "judge",
                    Asked = true,
                    Question = "Which name should stand?",
                },
            ],
        };

        var facts = await FactsOf(run, session);

        var situation = facts.Sessions.Single().Situations.ShouldHaveSingleItem();

        situation.Criterion.ShouldBe("The card's naming rule.");
        situation.ProposedName.ShouldBe("the-name");
        situation.Seen.ShouldBe("Two names for one thing.");
        situation.Evidence.ShouldBe("src/Foo.cs:12.");
        situation.WrittenBy.ShouldBe("judge");
        situation.Asked.ShouldBeTrue();
        situation.Question.ShouldBe("Which name should stand?");
    }

    [Fact]
    public async Task RunAsync_SituationOnlyRecorded_HasNoQuestion()
    {
        var run = RunBuilder.Usual().Build();
        var session = Session(run, 1) with
        {
            Situations =
            [
                new JudgeSituation
                {
                    Criterion = "A style point.",
                    Seen = "The lines are long.",
                    Evidence = "src/Foo.cs:20.",
                    WrittenBy = "judge",
                    Asked = false,
                    Question = null,
                },
            ],
        };

        var facts = await FactsOf(run, session);

        var situation = facts.Sessions.Single().Situations.ShouldHaveSingleItem();

        situation.Asked.ShouldBeFalse();
        situation.Question.ShouldBeNull();
    }

    [Fact]
    public async Task RunAsync_StillOpenPress_IsListedApartFromTheSituations()
    {
        var run = RunBuilder.Usual().Build();
        var session = Session(run, 1) with
        {
            Situations =
            [
                new JudgeSituation
                {
                    Criterion = "A situation it recorded.",
                    Seen = "What it saw.",
                    Evidence = "src/Foo.cs:7.",
                    WrittenBy = "judge",
                },
                new JudgeSituation
                {
                    Criterion = "still_open",
                    Seen = "The answer did not say why.",
                    Evidence = "src/Foo.cs:9.",
                    WrittenBy = "judge",
                    StillOpen = "Why does this stand?",
                },
            ],
        };

        var facts = await FactsOf(run, session);

        var row = facts.Sessions.ShouldHaveSingleItem();

        row.Situations.ShouldHaveSingleItem().Criterion.ShouldBe("A situation it recorded.");
        var open = row.StillOpen.ShouldHaveSingleItem();

        open.Concern.ShouldBe("Why does this stand?");
        open.Missing.ShouldBe("The answer did not say why.");
    }

    [Fact]
    public async Task RunAsync_SessionWithFiles_CarriesFilesLeftAndPutBack()
    {
        var run = RunBuilder.Usual().Build();
        var session = Session(run, 1) with
        {
            FilesLeft = ["src/Left.cs"],
            FilesPutBack = ["src/PutBack.cs"],
        };

        var facts = await FactsOf(run, session);

        var row = facts.Sessions.ShouldHaveSingleItem();

        row.FilesLeft.ShouldBe(["src/Left.cs"]);
        row.FilesPutBack.ShouldBe(["src/PutBack.cs"]);
    }

    [Fact]
    public async Task RunAsync_Always_LeavesOutWhatTheSessionCost()
    {
        var run = RunBuilder.Usual().Build();
        var session = Session(run, 1) with
        {
            Turns = 17,
            DurationMs = 123456,
            SizeInDollars = 987654.32m,
            Usage = new AgentUsage(
                987654321,
                987654322,
                null,
                null,
                null,
                TimeSpan.FromSeconds(3)),
        };
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);
        var sessions = Substitute.For<IJudgeSessions>();
        sessions.Of(run.Id).Returns([session]);

        var answer = await Ask(coordinator, sessions, run.Id);

        answer.Refusal.ShouldBeNull();
        answer.Json().ShouldNotContain("987654");
        answer.Json().ShouldNotContain("123456");
        answer.Json().ShouldNotContain("turns");
    }

    private static JudgeSession Session(Run run, int number) => new()
    {
        RunId = run.Id,
        Number = number,
        Moment = JudgeMoment.AfterRound,
        StepId = 3,
        StepAttempt = 1,
        StartedAt = Started,
        Agent = "opencode",
        Model = "deepseek-v4",
        Effort = "high",
        Outcome = JudgeSessionOutcome.Done,
    };

    private static Task<JudgeReport> FactsOf(Run run, params JudgeSession[] sessions) =>
        FactsOf(Substitute.For<IRunCoordinator>(), Substitute.For<IJudgeSessions>(), run, sessions);

    private static async Task<JudgeReport> FactsOf(
        IRunCoordinator coordinator,
        IJudgeSessions sessions,
        Run run,
        params JudgeSession[] stored)
    {
        coordinator.Find(run.Id).Returns(run);
        sessions.Of(run.Id).Returns((IReadOnlyList<JudgeSession>)stored);

        var answer = await Ask(coordinator, sessions, run.Id);

        answer.Refusal.ShouldBeNull();
        return answer.Facts.ShouldBeOfType<JudgeReport>();
    }

    private static Task<CommandAnswer> Ask(
        IRunCoordinator coordinator, IJudgeSessions sessions, string id) =>
        new CommandCatalogue(
                [new WhatDidTheJudgeReport(coordinator, sessions)],
                NullLogger<CommandCatalogue>.Instance,
                new HeldResults())
            .RunAsync(
                "what_did_the_judge_report",
                new Dictionary<string, string> { ["run"] = id },
                Caller,
                CancellationToken.None);
}
