using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Commands;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Commands;

public sealed class WhyIsThisRunWaitingTests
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

    [Theory]
    [InlineData(StandstillKind.NotStandingStill)]
    [InlineData(StandstillKind.WaitingToStart)]
    [InlineData(StandstillKind.AsksThePerson)]
    [InlineData(StandstillKind.NothingRunsTheNextStep)]
    [InlineData(StandstillKind.PausedByThePerson)]
    [InlineData(StandstillKind.Failed)]
    [InlineData(StandstillKind.Interrupted)]
    [InlineData(StandstillKind.Cancelled)]
    [InlineData(StandstillKind.Finished)]
    public async Task RunAsync_RunInEachState_NamesTheStandstillAndTheStep(StandstillKind kind)
    {
        var (run, step) = RunFor(kind);
        var coordinator = Substitute.For<IRunCoordinator>();

        var facts = await FactsOf(coordinator, run);

        facts.State.ShouldBe(run.State);
        facts.Standstill.ShouldBe(kind);

        if (step is { } at)
        {
            facts.Step.ShouldNotBeNull();
            facts.Step!.Id.ShouldBe(run.Steps[at].Id);
        }
        else
        {
            facts.Step.ShouldBeNull();
        }

        if (kind == StandstillKind.WaitingToStart)
        {
            facts.Queue.ShouldNotBeNull();
            facts.PlaceInLine.ShouldBe(1);
            facts.Pause.ShouldBeNull();
            coordinator.Received(1).Queue();
        }
        else
        {
            facts.Queue.ShouldBeNull();
            facts.PlaceInLine.ShouldBeNull();
            coordinator.DidNotReceive().Queue();

            if (kind == StandstillKind.PausedByThePerson)
            {
                facts.Pause.ShouldNotBeNull();
            }
            else
            {
                facts.Pause.ShouldBeNull();
            }
        }
    }

    [Fact]
    public async Task RunAsync_RunWaitingAtADecision_CarriesThePauseAsTheRunHoldsIt()
    {
        var concerns = new List<PauseConcern>
        {
            new()
            {
                Id = "2.1",
                Kind = PauseConcernKind.ReviewerQuestion,
                Sentence = "First reviewer's question.",
            },
            new()
            {
                Id = "2.2",
                Kind = PauseConcernKind.ReviewerQuestion,
                Sentence = "Second reviewer's question.",
            },
        };
        var run = RunBuilder
            .WithSteps(StepBuilder.Plan(), StepBuilder.Decide(RunStepOrigin.ReviewLoop, 1))
            .Build()
            .Succeeded(0, "Planned.")
            .WithStep(1, step => step with
            {
                Detail = "The reviewers have something to ask the person.",
                Concerns = concerns,
            });
        var expected = run.Pauses.Single(pause => pause.Position == 1);

        var facts = await FactsOf(run);

        facts.Standstill.ShouldBe(StandstillKind.AsksThePerson);
        ShouldCarryTheSamePause(expected, facts.Pause);
    }

    [Fact]
    public async Task RunAsync_RunPausedByThePerson_CarriesThePause()
    {
        var concern = new PauseConcern
        {
            Id = "2.1",
            Kind = PauseConcernKind.ReviewerQuestion,
            Sentence = "The reviewer's question.",
        };
        var run = RunBuilder
            .WithSteps(StepBuilder.Plan(), StepBuilder.Decide(RunStepOrigin.ReviewLoop, 1))
            .Build()
            .Succeeded(0, "Planned.")
            .WithStep(1, step => step with
            {
                Detail = "The reviewers have something to ask the person.",
                Concerns = [concern],
            })
            .Paused(1);
        var expected = run.Pauses.Single(pause => pause.Position == 1);

        var facts = await FactsOf(run);

        facts.Standstill.ShouldBe(StandstillKind.PausedByThePerson);
        ShouldCarryTheSamePause(expected, facts.Pause);
    }

    [Fact]
    public async Task RunAsync_FailedRun_CarriesTheFailedStepsDetail()
    {
        var run = RunBuilder.Usual().Build().Failed(1, "The plan went wrong.");

        var facts = await FactsOf(run);

        facts.Standstill.ShouldBe(StandstillKind.Failed);
        facts.Step.ShouldNotBeNull();
        facts.Step!.State.ShouldBe(RunStepState.Failed);
        facts.Step.Detail.ShouldBe("The plan went wrong.");
    }

    [Fact]
    public async Task RunAsync_QueuedRunSecondInAHeldQueue_SaysHeldAndItsPlace()
    {
        var run = RunBuilder.Usual().Build();
        var queue = new RunQueue
        {
            RunsAtOnce = 1,
            Working = 1,
            Held = true,
            Waiting = ["other", run.Id],
        };

        var facts = await FactsOf(run, queue);

        facts.Standstill.ShouldBe(StandstillKind.WaitingToStart);
        facts.Queue.ShouldNotBeNull();
        facts.Queue!.Held.ShouldBeTrue();
        facts.Queue.Waiting.ShouldBe(queue.Waiting);
        facts.PlaceInLine.ShouldBe(2);
    }

    private static (Run Run, int? Step) RunFor(StandstillKind kind)
    {
        switch (kind)
        {
            case StandstillKind.NotStandingStill:
                return (RunBuilder.Usual().Build().Starting(0), 0);

            case StandstillKind.WaitingToStart:
                return (RunBuilder.Usual().Build(), 0);

            case StandstillKind.AsksThePerson:
                return (RunBuilder
                    .WithSteps(StepBuilder.Plan(), StepBuilder.Approve())
                    .Build()
                    .Succeeded(0, "Planned."), 1);

            case StandstillKind.NothingRunsTheNextStep:
                return (RunBuilder
                    .WithSteps(StepBuilder.Plan(), StepBuilder.Edit())
                    .Build()
                    .Succeeded(0, "Planned."), 1);

            case StandstillKind.PausedByThePerson:
                return (RunBuilder
                    .WithSteps(StepBuilder.Plan(), StepBuilder.Decide(RunStepOrigin.ReviewLoop))
                    .Build()
                    .Succeeded(0, "Planned.")
                    .Paused(1), 1);

            case StandstillKind.Failed:
                return (RunBuilder.Usual().Build().Failed(1, "The plan went wrong."), 1);

            case StandstillKind.Interrupted:
                return (RunBuilder.Usual().Build().Interrupted(1, "The tool stopped."), 1);

            case StandstillKind.Cancelled:
                return (RunBuilder
                    .Usual()
                    .Build()
                    .WithStep(1, step => step with { State = RunStepState.Cancelled }), 1);

            case StandstillKind.Finished:
                var finished = RunBuilder.Usual().Build();

                for (var position = 0; position < finished.Steps.Count; position++)
                {
                    finished = finished.Succeeded(position, "Done.");
                }

                return (finished, null);

            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "No run is built for this standstill.");
        }
    }

    private static Task<RunStandstill> FactsOf(Run run, RunQueue? queue = null) =>
        FactsOf(Substitute.For<IRunCoordinator>(), run, queue);

    private static async Task<RunStandstill> FactsOf(
        IRunCoordinator coordinator,
        Run run,
        RunQueue? queue = null)
    {
        coordinator.Find(run.Id).Returns(run);

        if (queue is not null)
        {
            coordinator.Queue().Returns(queue);
        }
        else if (run.State == RunState.Queued)
        {
            coordinator.Queue().Returns(new RunQueue
            {
                RunsAtOnce = 1,
                Working = 0,
                Held = false,
                Waiting = [run.Id],
            });
        }

        var answer = await Ask(coordinator, run.Id);

        answer.Refusal.ShouldBeNull();
        return answer.Facts.ShouldBeOfType<RunStandstill>();
    }

    private static Task<CommandAnswer> Ask(IRunCoordinator coordinator, string id) =>
        new CommandCatalogue(
                [new WhyIsThisRunWaiting(coordinator)],
                NullLogger<CommandCatalogue>.Instance,
                new HeldResults())
            .RunAsync(
                "why_is_this_run_waiting",
                new Dictionary<string, string> { ["run"] = id },
                Caller,
                CancellationToken.None);

    private static void ShouldCarryTheSamePause(PauseFacts expected, PauseFacts? actual)
    {
        actual.ShouldNotBeNull();
        actual!.Position.ShouldBe(expected.Position);
        actual.Reason.ShouldBe(expected.Reason);
        actual.Choices.ShouldBe(expected.Choices);
        actual.IfContinuedWithoutResolution.ShouldBe(expected.IfContinuedWithoutResolution);
        actual.Concerns.Count.ShouldBe(expected.Concerns.Count);

        for (var index = 0; index < expected.Concerns.Count; index++)
        {
            actual.Concerns[index].Id.ShouldBe(expected.Concerns[index].Id);
            actual.Concerns[index].Sentence.ShouldBe(expected.Concerns[index].Sentence);
        }
    }
}
