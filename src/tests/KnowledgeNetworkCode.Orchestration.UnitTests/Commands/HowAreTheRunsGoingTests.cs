using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Commands;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Commands;

public sealed class HowAreTheRunsGoingTests
{
    private static readonly Caller Caller = new("caller-1", "The caller");

    [Fact]
    public async Task RunAsync_NoInputs_ListsEveryRunNewestFirst()
    {
        var oldest = RunBuilder.Usual().Identified("aaaaaaaa").StartedAt(At(1)).Build();
        var middle = RunBuilder.Usual().Identified("bbbbbbbb").StartedAt(At(2)).Build();
        var newest = RunBuilder.Usual().Identified("cccccccc").StartedAt(At(3)).Build();
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.All().Returns([oldest, middle, newest]);

        var facts = await FactsOf(coordinator);

        facts.Runs.Select(row => row.Run).ShouldBe(["cccccccc", "bbbbbbbb", "aaaaaaaa"]);
        coordinator.Received(1).All();
    }

    [Fact]
    public async Task RunAsync_NoRuns_GivesNoRowsAndZeroCounts()
    {
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.All().Returns([]);

        var facts = await FactsOf(coordinator);

        facts.Runs.ShouldBeEmpty();
        facts.Counts.Select(count => count.State).ShouldBe(Enum.GetValues<RunState>());
        facts.Counts.ShouldAllBe(count => count.Count == 0);
    }

    [Fact]
    public async Task RunAsync_StateGiven_ListsOnlyRunsInThatStateButCountsEveryRun()
    {
        var working = RunBuilder.Usual().Identified("aaaaaaaa").Build().Starting(0);
        var finished = Finished(RunBuilder.Usual().Identified("bbbbbbbb").Build());
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.All().Returns([working, finished]);

        var facts = await FactsOf(coordinator, null, ("state", nameof(RunState.Working)));

        facts.Runs.Select(row => row.Run).ShouldBe(["aaaaaaaa"]);
        facts.Counts.Single(count => count.State == RunState.Working).Count.ShouldBe(1);
        facts.Counts.Single(count => count.State == RunState.Finished).Count.ShouldBe(1);
    }

    [Fact]
    public async Task RunAsync_StateInOtherCase_IsAccepted()
    {
        var working = RunBuilder.Usual().Build().Starting(0);
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.All().Returns([working]);

        var facts = await FactsOf(coordinator, null, ("state", "working"));

        facts.Runs.Single().Run.ShouldBe(working.Id);
    }

    [Theory]
    [InlineData("Nonsense")]
    [InlineData("3")]
    public async Task RunAsync_StateNotARunState_RefusesAsWrongInput(string state)
    {
        var coordinator = Substitute.For<IRunCoordinator>();

        var answer = await Ask(coordinator, ("state", state));

        answer.Facts.ShouldBeNull();
        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.WrongInput);
    }

    [Fact]
    public async Task RunAsync_CardNotANumber_RefusesAsWrongInput()
    {
        var coordinator = Substitute.For<IRunCoordinator>();

        var answer = await Ask(coordinator, ("card", "thirty-one"));

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.WrongInput);
    }

    [Fact]
    public async Task RunAsync_CardGiven_ListsOnlyThatCardsRuns()
    {
        var thirtyOne = RunBuilder.Usual().Identified("aaaaaaaa").ForCard(31, "First").Build();
        var thirtyTwo = RunBuilder.Usual().Identified("bbbbbbbb").ForCard(32, "Second").Build();
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.All().Returns([thirtyOne, thirtyTwo]);

        var facts = await FactsOf(coordinator, null, ("card", "31"));

        facts.Runs.Select(row => row.Run).ShouldBe(["aaaaaaaa"]);
        facts.Runs.Single().CardNumber.ShouldBe(31);
    }

    [Fact]
    public async Task RunAsync_RunPartWayThrough_SaysItsStepItsNumberAndTheStepCount()
    {
        var run = RunBuilder.Usual().Build().Succeeded(0, "Prepared.");
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.All().Returns([run]);

        var row = (await FactsOf(coordinator)).Runs.Single();

        row.Step.ShouldBe(run.Steps[1].Name);
        row.StepNumber.ShouldBe(2);
        row.StepCount.ShouldBe(run.Steps.Count);
    }

    [Fact]
    public async Task RunAsync_FinishedRun_HasNoStep()
    {
        var run = Finished(RunBuilder.Usual().Build());
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.All().Returns([run]);

        var row = (await FactsOf(coordinator)).Runs.Single();

        row.Step.ShouldBeNull();
        row.StepNumber.ShouldBeNull();
        row.StepCount.ShouldBeNull();
    }

    [Theory]
    [InlineData(StandstillKind.AsksThePerson, true)]
    [InlineData(StandstillKind.PausedByThePerson, true)]
    [InlineData(StandstillKind.NotStandingStill, false)]
    [InlineData(StandstillKind.WaitingToStart, false)]
    [InlineData(StandstillKind.Failed, false)]
    [InlineData(StandstillKind.Finished, false)]
    public async Task RunAsync_RunInEachStandstill_SaysWhetherItWaitsOnThePerson(
        StandstillKind kind, bool waits)
    {
        var run = RunFor(kind);
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.All().Returns([run]);

        var row = (await FactsOf(coordinator)).Runs.Single();

        row.Standstill.ShouldBe(kind);
        row.WaitsOnThePerson.ShouldBe(waits);
    }

    [Fact]
    public async Task RunAsync_Always_CarriesTheQueue()
    {
        var queue = new RunQueue
        {
            RunsAtOnce = 2,
            Working = 1,
            Held = true,
            Waiting = ["aaaaaaaa", "bbbbbbbb"],
        };
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.All().Returns([]);

        var facts = await FactsOf(coordinator, queue);

        facts.Queue.ShouldBeSameAs(queue);
        coordinator.Received(1).Queue();
    }

    [Fact]
    public async Task RunAsync_StepWithDetail_CarriesNoStepDetail()
    {
        const string detail = "The one sentence this step wrote.";
        var run = RunBuilder.Usual().Build().Succeeded(0, detail);
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.All().Returns([run]);

        var answer = await Ask(coordinator);

        answer.Refusal.ShouldBeNull();
        answer.Json().ShouldNotContain(detail);
    }

    private static Run Finished(Run run)
    {
        for (var position = 0; position < run.Steps.Count; position++)
        {
            run = run.Succeeded(position, "Done.");
        }

        return run;
    }

    private static Run RunFor(StandstillKind kind)
    {
        switch (kind)
        {
            case StandstillKind.NotStandingStill:
                return RunBuilder.Usual().Build().Starting(0);

            case StandstillKind.WaitingToStart:
                return RunBuilder.Usual().Build();

            case StandstillKind.AsksThePerson:
                return RunBuilder
                    .WithSteps(StepBuilder.Plan(), StepBuilder.Approve())
                    .Build()
                    .Succeeded(0, "Planned.");

            case StandstillKind.PausedByThePerson:
                return RunBuilder
                    .WithSteps(StepBuilder.Plan(), StepBuilder.Decide(RunStepOrigin.ReviewLoop))
                    .Build()
                    .Succeeded(0, "Planned.")
                    .Paused(1);

            case StandstillKind.Failed:
                return RunBuilder.Usual().Build().Failed(1, "The plan went wrong.");

            case StandstillKind.Finished:
                return Finished(RunBuilder.Usual().Build());

            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "No run is built for this standstill.");
        }
    }

    private static DateTimeOffset At(int minutes) =>
        new DateTimeOffset(2026, 12, 9, 10, minutes, 0, TimeSpan.Zero);

    private static async Task<RunsOverview> FactsOf(
        IRunCoordinator coordinator,
        RunQueue? queue = null,
        params (string Name, string Value)[] inputs)
    {
        coordinator.Queue().Returns(queue ?? new RunQueue
        {
            RunsAtOnce = 1,
            Working = 0,
            Held = false,
            Waiting = [],
        });

        var answer = await Ask(coordinator, inputs);

        answer.Refusal.ShouldBeNull();
        return answer.Facts.ShouldBeOfType<RunsOverview>();
    }

    private static Task<CommandAnswer> Ask(
        IRunCoordinator coordinator, params (string Name, string Value)[] inputs) =>
        new CommandCatalogue(
                [new HowAreTheRunsGoing(coordinator)],
                NullLogger<CommandCatalogue>.Instance,
                new HeldResults())
            .RunAsync(
                "how_are_the_runs_going",
                inputs.ToDictionary(input => input.Name, input => input.Value),
                Caller,
                CancellationToken.None);
}
