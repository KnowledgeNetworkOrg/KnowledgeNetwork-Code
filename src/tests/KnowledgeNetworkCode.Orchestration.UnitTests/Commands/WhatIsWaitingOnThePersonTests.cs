using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Commands;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Commands;

public sealed class WhatIsWaitingOnThePersonTests
{
    private static readonly Caller Caller = new("caller-1", "The caller");

    [Fact]
    public async Task RunAsync_NoRunWaits_GivesAnEmptyList()
    {
        var coordinator = Substitute.For<IRunCoordinator>();

        var facts = await FactsOf(coordinator);

        facts.Count.ShouldBe(0);
        facts.Runs.ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_RunsInEveryState_ListsOnlyThoseAskingOrPausedByThePerson()
    {
        var asks = RunBuilder
            .WithSteps(StepBuilder.Plan(), StepBuilder.Approve())
            .Identified("aaaaaaaa")
            .StartedAt(At(1))
            .Build()
            .Succeeded(0, "Planned.");
        var paused = RunBuilder
            .WithSteps(StepBuilder.Plan(), StepBuilder.Decide(RunStepOrigin.ReviewLoop))
            .Identified("bbbbbbbb")
            .StartedAt(At(2))
            .Build()
            .Succeeded(0, "Planned.")
            .Paused(1);
        var working = RunBuilder.Usual().Identified("cccccccc").StartedAt(At(3)).Build().Starting(0);
        var queued = RunBuilder.Usual().Identified("dddddddd").StartedAt(At(4)).Build();
        var failed = RunBuilder.Usual().Identified("eeeeeeee").StartedAt(At(5)).Build()
            .Failed(1, "The plan went wrong.");
        var interrupted = RunBuilder.Usual().Identified("ffffffff").StartedAt(At(6)).Build()
            .Interrupted(1, "The tool stopped.");
        var cancelled = RunBuilder.Usual().Identified("11111111").StartedAt(At(7)).Build()
            .Cancelled(1, "A person cancelled it.");
        var nothingRunsNext = RunBuilder
            .WithSteps(StepBuilder.Plan(), StepBuilder.Edit())
            .Identified("22222222")
            .StartedAt(At(8))
            .Build()
            .Succeeded(0, "Planned.");
        var finished = Finished(RunBuilder.Usual().Identified("33333333").StartedAt(At(9)).Build());
        var coordinator = Substitute.For<IRunCoordinator>();

        var facts = await FactsOf(
            coordinator,
            asks,
            paused,
            working,
            queued,
            failed,
            interrupted,
            cancelled,
            nothingRunsNext,
            finished);

        facts.Count.ShouldBe(2);
        facts.Runs.Select(row => row.Run).ShouldBe([paused.Id, asks.Id]);
        facts.Runs.Select(row => row.Standstill).ShouldBe(
            [StandstillKind.PausedByThePerson, StandstillKind.AsksThePerson]);
    }

    [Fact]
    public async Task RunAsync_RunAtADecision_CarriesTheReasonTheChoicesAndTheConcerns()
    {
        var run = RunBuilder
            .WithSteps(StepBuilder.Plan(), StepBuilder.Decide(RunStepOrigin.ReviewLoop, 1))
            .Build()
            .Succeeded(0, "Planned.")
            .WithStep(1, step => step with
            {
                Detail = "The reviewers have something to ask the person.",
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "2.1",
                        Kind = PauseConcernKind.ReviewerQuestion,
                        Sentence = "Why is this done this way?",
                    },
                ],
            });

        var facts = await FactsOf(run);

        var row = facts.Runs.Single();
        row.Standstill.ShouldBe(StandstillKind.AsksThePerson);
        row.Pause.ShouldNotBeNull();
        row.Pause!.Reason.ShouldBe(run.Steps[1].Detail);
        row.Pause.Choices.ShouldBe(
            [DecideAnswer.ContinueWithFeedback, DecideAnswer.ContinueWithoutResolution, DecideAnswer.Pause]);
        row.Pause.Concerns.Single().Sentence.ShouldBe("Why is this done this way?");
    }

    [Fact]
    public async Task RunAsync_RunPausedByThePerson_ListsItAsPausedByThePerson()
    {
        var run = RunBuilder
            .WithSteps(StepBuilder.Plan(), StepBuilder.Decide(RunStepOrigin.ReviewLoop))
            .Build()
            .Succeeded(0, "Planned.")
            .Paused(1);

        var facts = await FactsOf(run);

        var row = facts.Runs.Single();
        row.State.ShouldBe(RunState.Paused);
        row.Standstill.ShouldBe(StandstillKind.PausedByThePerson);
        row.Pause.ShouldNotBeNull();
    }

    [Fact]
    public async Task RunAsync_RunAtAnApproveStep_ListsItWithItsDetailAndNoPause()
    {
        var run = RunBuilder
            .WithSteps(StepBuilder.Plan(), StepBuilder.Approve())
            .Build()
            .Succeeded(0, "Planned.")
            .WithStep(1, step => step with { Detail = "Please approve the plan." });

        var facts = await FactsOf(run);

        var row = facts.Runs.Single();
        row.Standstill.ShouldBe(StandstillKind.AsksThePerson);
        row.Step.ShouldNotBeNull();
        row.Step!.Detail.ShouldBe("Please approve the plan.");
        row.Pause.ShouldBeNull();
    }

    [Fact]
    public async Task RunAsync_OutsideCardConcern_LeavesOutTheCardText()
    {
        var concern = new PauseConcern
        {
            Id = "2.1",
            Kind = PauseConcernKind.OutsideCard,
            Sentence = "This card was written outside the repository.",
            CardText = "The whole card, which would make this list large.",
        };
        var run = RunBuilder
            .WithSteps(StepBuilder.Plan(), StepBuilder.Decide(RunStepOrigin.OutsideCard))
            .Build()
            .Succeeded(0, "Planned.")
            .WithStep(1, step => step with
            {
                Detail = "A card written outside the repository.",
                Concerns = [concern],
            });

        var facts = await FactsOf(run);

        var shown = facts.Runs.Single().Pause.ShouldNotBeNull().Concerns.Single();
        shown.CardText.ShouldBeNull();
        shown.Sentence.ShouldBe(concern.Sentence);
    }

    [Fact]
    public async Task RunAsync_Always_DoesNotAskForTheQueue()
    {
        var coordinator = Substitute.For<IRunCoordinator>();

        await FactsOf(coordinator);

        coordinator.DidNotReceive().Queue();
    }

    private static Run Finished(Run run)
    {
        for (var position = 0; position < run.Steps.Count; position++)
        {
            run = run.Succeeded(position, "Done.");
        }

        return run;
    }

    private static DateTimeOffset At(int minutes) =>
        new DateTimeOffset(2026, 12, 9, 10, minutes, 0, TimeSpan.Zero);

    private static Task<WaitingRuns> FactsOf(params Run[] runs) =>
        FactsOf(Substitute.For<IRunCoordinator>(), runs);

    private static async Task<WaitingRuns> FactsOf(IRunCoordinator coordinator, params Run[] runs)
    {
        coordinator.All().Returns(runs);

        var answer = await Ask(coordinator);

        answer.Refusal.ShouldBeNull();
        return answer.Facts.ShouldBeOfType<WaitingRuns>();
    }

    private static Task<CommandAnswer> Ask(IRunCoordinator coordinator) =>
        new CommandCatalogue(
                [new WhatIsWaitingOnThePerson(coordinator)],
                NullLogger<CommandCatalogue>.Instance,
                new HeldResults())
            .RunAsync(
                "what_is_waiting_on_the_person",
                new Dictionary<string, string>(),
                Caller,
                CancellationToken.None);
}
