using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Commands;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Commands;

public sealed class HowIsThisRunGoingTests
{
    private static readonly Caller Caller = new("caller-1", "The caller");

    [Fact]
    public async Task RunAsync_UnknownRun_RefusesAsNoSuchThing()
    {
        var coordinator = Substitute.For<IRunCoordinator>();

        var answer = await Ask(coordinator, "missing");

        answer.Facts.ShouldBeNull();
        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldContain("missing");
    }

    [Fact]
    public async Task RunAsync_Always_CarriesTheRunsFacts()
    {
        var startedAt = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
        var run = RunBuilder
            .Usual()
            .Identified("a3f21b9c")
            .InRepository("owner/repo")
            .ForCard(31, "The card")
            .OnBranch("kn/823")
            .CutFrom("main", "abc123")
            .ByAgent("opencode")
            .OpeningPullRequest(12, "https://example.test/pull/12")
            .StartedAt(startedAt)
            .Build();

        var facts = await FactsOf(run);

        facts.Id.ShouldBe(run.Id);
        facts.Repository.ShouldBe(run.Repository);
        facts.CardNumber.ShouldBe(run.CardNumber);
        facts.CardTitle.ShouldBe(run.CardTitle);
        facts.Branch.ShouldBe(run.Branch);
        facts.BaseBranch.ShouldBe(run.BaseBranch);
        facts.Agent.ShouldBe(run.Agent);
        facts.Level.ShouldBe(run.Level);
        facts.State.ShouldBe(run.State);
        facts.PullRequestNumber.ShouldBe(run.PullRequestNumber);
        facts.PullRequestUrl.ShouldBe(run.PullRequestUrl);
        facts.StartedAt.ShouldBe(startedAt);
        facts.FinishedAt.ShouldBeNull();
    }

    [Fact]
    public async Task RunAsync_RunWithSteps_GivesEachStepInOrderWithItsStateAndDetail()
    {
        var run = RunBuilder.Usual().Build().Succeeded(0, "Prepared.");

        var facts = await FactsOf(run);

        facts.Steps.Count.ShouldBe(run.Steps.Count);
        facts.Steps.Select(step => step.Id).ShouldBe(run.Steps.Select(step => step.Id));
        facts.Steps[0].State.ShouldBe(RunStepState.Succeeded);
        facts.Steps[0].Detail.ShouldBe("Prepared.");
        facts.Steps[1].State.ShouldBe(RunStepState.Waiting);
        facts.Steps[1].Kind.ShouldBe(RunStepKind.Plan);
        facts.Steps[1].Performer.ShouldBe(RunPerformer.Agent);
    }

    [Fact]
    public async Task RunAsync_ReviewAndCheckWithVerdicts_CarryTheVerdicts()
    {
        var run = RunBuilder
            .WithSteps(StepBuilder.Plan(), StepBuilder.Check(), StepBuilder.Review())
            .Build()
            .WithStep(1, step => step with { CheckVerdict = CheckVerdict.Fail })
            .WithStep(2, step => step with
            {
                ReviewVerdict = ReviewVerdict.Revise,
                ReviewerRole = ReviewerRole.Second,
            });

        var facts = await FactsOf(run);

        facts.Steps[1].CheckVerdict.ShouldBe(CheckVerdict.Fail);
        facts.Steps[2].ReviewVerdict.ShouldBe(ReviewVerdict.Revise);
        facts.Steps[2].ReviewerRole.ShouldBe(ReviewerRole.Second);
    }

    [Fact]
    public async Task RunAsync_RunAsksThePerson_SaysSoInItsStandstill()
    {
        var run = RunBuilder
            .WithSteps(StepBuilder.Plan(), StepBuilder.Approve())
            .Build()
            .Succeeded(0, "Planned.");

        var facts = await FactsOf(run);

        facts.State.ShouldBe(RunState.Idle);
        facts.Standstill.ShouldBe(StandstillKind.AsksThePerson);
    }

    [Fact]
    public async Task RunAsync_Always_DoesNotReadTheStepsWords()
    {
        var run = RunBuilder.Usual().Build();
        var coordinator = Substitute.For<IRunCoordinator>();

        await FactsOf(coordinator, run);

        await coordinator.DidNotReceive().WordsAsync(
            Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    private static Task<RunDetail> FactsOf(Run run) => FactsOf(Substitute.For<IRunCoordinator>(), run);

    private static async Task<RunDetail> FactsOf(IRunCoordinator coordinator, Run run)
    {
        coordinator.Find(run.Id).Returns(run);

        var answer = await Ask(coordinator, run.Id);

        answer.Refusal.ShouldBeNull();
        return answer.Facts.ShouldBeOfType<RunDetail>();
    }

    private static Task<CommandAnswer> Ask(IRunCoordinator coordinator, string id) =>
        new CommandCatalogue(
                [new HowIsThisRunGoing(coordinator)],
                NullLogger<CommandCatalogue>.Instance,
                new HeldResults())
            .RunAsync(
                "how_is_this_run_going",
                new Dictionary<string, string> { ["run"] = id },
                Caller,
                CancellationToken.None);
}
