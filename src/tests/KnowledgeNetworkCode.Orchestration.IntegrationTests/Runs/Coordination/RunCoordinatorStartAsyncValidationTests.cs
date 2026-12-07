using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Power;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorStartAsyncValidationTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task StartAsync_FirstGateRightAfterPrepare_RefusedBeforeStoring()
    {
        // A refused list never becomes a run: the store stays empty.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkflows(new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare, RunStepKind.Approve, RunStepKind.Land)))
                .Build();

            await Should.ThrowAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }));

            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_AgentThatCannotRun_RefusedBeforeAnyAgentIsAsked()
    {
        // The names the coordinator checks itself, not the choice tables: an unknown one anywhere,
        // and an unavailable one the run or a step names. The listing is asked only once every name
        // is known, because asking starts each agent's own program.
        await WithFreshStore(async store =>
        {
            var unknownListing = BothListed();

            var unknown = new[]
            {
                Request() with { Agent = "codex" },
                Request() with { Reviewer = "codex" },
                Request() with { SecondReviewer = "codex" },
            };

            foreach (var request in unknown)
            {
                using var coordinator = new RunCoordinatorBuilder(store)
                    .WithAgents(BothAgents())
                    .WithAgentModels(unknownListing)
                    .Build();

                var refused = await Should.ThrowAsync<ArgumentException>(() => coordinator.StartAsync(request));

                refused.Message.ShouldBe(
                    "Unknown agent 'codex'. Known agents: claude, opencode. (chosen for this run)");
            }

            unknownListing.Asked.ShouldBe(0);

            using (var namedStep = new RunCoordinatorBuilder(store)
                .WithWorkflows(new ListSource(NamingAgent("codex")))
                .WithAgents(BothAgents())
                .WithAgentModels(unknownListing)
                .Build())
            {
                var refused = await Should.ThrowAsync<ArgumentException>(() => namedStep.StartAsync(Request()));

                refused.Message.ShouldBe("Unknown agent 'codex'. Known agents: claude, opencode.");
            }

            unknownListing.Asked.ShouldBe(0);

            var unavailableListing = new PretendAgentModels(
                PretendAgentModels.Claude,
                PretendAgentModels.Unavailable(PretendAgentModels.Opencode, "'opencode models' printed no models."));

            using (var chosen = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(unavailableListing)
                .Build())
            {
                var refused = await Should.ThrowAsync<ArgumentException>(
                    () => chosen.StartAsync(Request() with { Agent = "opencode" }));

                refused.Message.ShouldBe(
                    "Agent 'opencode' is not available. 'opencode models' printed no models. (chosen for this run)");
            }

            using (var namedStep = new RunCoordinatorBuilder(store)
                .WithWorkflows(new ListSource(NamingAgent("opencode")))
                .WithAgents(BothAgents())
                .WithAgentModels(unavailableListing)
                .Build())
            {
                var refused = await Should.ThrowAsync<ArgumentException>(() => namedStep.StartAsync(Request()));

                refused.Message.ShouldBe("Agent 'opencode' is not available. 'opencode models' printed no models.");
            }

            store.All().ShouldBeEmpty();
        });
    }

    private static List<WorkflowStep> NamingAgent(string agent) =>
    [
        new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
        new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent, Agent = agent },
        new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
    ];

    [Fact]
    public async Task StartAsync_ListWithAReviewBeforeTheCheck_RunsTheBlockCheckFirst()
    {
        // The block rule reaches the walk: tests come first, whatever order the list was written in.
        var steps = new PretendSteps(PretendSteps.Fine);

        var run = await RunToCompletion(
            steps,
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Review, RunStepKind.Check, RunStepKind.Land)));

        steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Check", "Review"]);
        run.Steps.Select(step => step.BlockPart).ShouldBe(
            [null, null, null, RunStepBlockPart.Tests, RunStepBlockPart.Reviews, null]);
        run.State.ShouldBe(RunState.Finished);
    }

    [Fact]
    public async Task StartAsync_StartRefusedOnALiveRun_LogsAnErrorAndClosesTheTranscript()
    {
        // A refusal on a run that has not ended is a bug. The run is left as it stands, and a tab
        // watching it is told nothing more is coming.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var factory = new RecordingLoggerFactory();

            using var coordinator = new RunCoordinatorBuilder(new RefusingStore(store, position: 2, StepEvent.Start))
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoReviewList())
                .WithEvents(events)
                .WithLoggerFactory(factory)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var stuck = await WaitForClose(store, started.Id, events);

            State(stuck, "Edit").ShouldBe(RunStepState.Waiting);
            store.Moves(started.Id).ShouldNotContain(move => move.PositionWhenWritten >= 2);
            factory.EntriesOf<StepMoveRecording>().ShouldContain(entry => entry.Level == LogLevel.Error && entry.Message.Contains("could not move step 2"));

            await Cleared(coordinator, started.Id);
        });
    }
}
