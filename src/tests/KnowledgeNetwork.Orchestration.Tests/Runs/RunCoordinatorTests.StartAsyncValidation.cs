using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

public sealed partial class RunCoordinatorTests
{
    public static TheoryData<RunStepKind[]> Unrunnable() => new()
    {
        Array.Empty<RunStepKind>(),
        new[] { RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Land },
        new[] { RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check },

        // The first review or approve is the step right after prepare, so nothing has been pushed
        // for the draft pull request to point at (#144).
        new[] { RunStepKind.Prepare, RunStepKind.Review, RunStepKind.Land },
        new[] { RunStepKind.Prepare, RunStepKind.Approve, RunStepKind.Land },
    };

    [Theory]
    [MemberData(nameof(Unrunnable))]
    public async Task StartAsync_ListNotRunnable_ThrowsBeforeStoring(RunStepKind[] kinds)
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(
                store, workflows: new ListSource(WorkflowStepsBuilder.OfKinds(kinds)));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }));

            // A sentence a person can read, not a parameter name.
            Assert.EndsWith(".", refused.Message);
            Assert.Null(refused.ParamName);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_FirstGateRightAfterPrepare_RefusedWithASentence()
    {
        // Nothing has been pushed for a draft pull request to point at, so the list is refused
        // before any run exists rather than failing later at a step that cannot do its job.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(
                store,
                workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare, RunStepKind.Approve, RunStepKind.Land)));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }));

            Assert.Contains("nothing has been pushed", refused.Message);
            Assert.EndsWith(".", refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_UnknownAgent_ThrowsBeforeStoring()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo", Agent = "codex" }));

            // A sentence a person can read, naming what they asked for and what there is.
            Assert.Contains("codex", refused.Message);
            Assert.Contains("claude", refused.Message);
            Assert.Null(refused.ParamName);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_StepNamesUnknownAgent_RefusedBeforeAnyRunExists()
    {
        // A step may name its own agent (ADR-006). It has to be one this tool can run, checked at
        // start in the same sentence as the run's own, before any run exists.
        await WithFreshStore(async store =>
        {
            var list = new List<WorkflowStep>
            {
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent, Agent = "codex" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            };

            using var coordinator = NewCoordinator(store, workflows: new ListSource(list));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }));

            Assert.Contains("codex", refused.Message);
            Assert.Contains("claude", refused.Message);
            Assert.Null(refused.ParamName);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_UnknownReviewer_RefusedBeforeAgentsAreAsked()
    {
        // Asking the agents starts their own programs, so a name that can never be run is refused
        // before that is paid for.
        await WithFreshStore(async store =>
        {
            var listed = BothListed();

            using var coordinator = NewCoordinator(store, agents: BothAgents(), agentModels: listed);

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Reviewer = "codex" }));

            Assert.Equal("Unknown agent 'codex'. Known agents: claude, opencode.", refused.Message);
            Assert.Equal(0, listed.Asked);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_ChosenAgentUnavailable_RefusedBeforeAnyRunExists()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(
                store,
                agents: BothAgents(),
                agentModels: new PretendAgentModels(
                    PretendAgentModels.Claude,
                    PretendAgentModels.Unavailable(PretendAgentModels.Opencode, "'opencode models' printed no models.")));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Agent = "opencode" }));

            // Named, with the listing's own reason, so the person knows what to fix.
            Assert.Equal(
                "Agent 'opencode' is not available. 'opencode models' printed no models.",
                refused.Message);
            Assert.Null(refused.ParamName);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_ModelNotOffered_RefusedBeforeAnyRunExists()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store, agents: BothAgents(), agentModels: BothListed());

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Model = "gpt-5" }));

            Assert.Equal(
                "Agent 'claude' does not offer the model 'gpt-5'. Its models: fable, opus, sonnet, haiku.",
                refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_ReviewerModelNotOffered_RefusedBeforeAnyRunExists()
    {
        // The defaulted reviewer is judged like a named one: opencode here, which has no opus.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store, agents: BothAgents(), agentModels: BothListed());

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { ReviewerModel = "opus" }));

            Assert.StartsWith("Agent 'opencode' does not offer the model 'opus'.", refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_ModelNotOfferedByALongList_NamesEightAndCountsTheRest()
    {
        // opencode can offer hundreds of models, and a refusal is one sentence a person reads.
        await WithFreshStore(async store =>
        {
            var many = PretendAgentModels.Opencode with
            {
                Models = Enumerable.Range(1, 20).Select(number => $"provider/model-{number}").ToList(),
            };

            using var coordinator = NewCoordinator(
                store, agents: BothAgents(), agentModels: new PretendAgentModels(PretendAgentModels.Claude, many));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Agent = "opencode", Model = "provider/other" }));

            Assert.EndsWith("provider/model-8 and 12 more.", refused.Message);
            Assert.DoesNotContain("provider/model-9", refused.Message);
        });
    }

    [Fact]
    public async Task StartAsync_StepNamesUnavailableAgent_RefusedBeforeAnyRunExists()
    {
        // A step's own agent has to be able to run as much as the chosen one does, or the run would
        // only find out when it reached that step.
        await WithFreshStore(async store =>
        {
            var list = new List<WorkflowStep>
            {
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent, Agent = "opencode" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            };

            using var coordinator = NewCoordinator(
                store,
                workflows: new ListSource(list),
                agents: BothAgents(),
                agentModels: new PretendAgentModels(
                    PretendAgentModels.Claude,
                    PretendAgentModels.Unavailable(PretendAgentModels.Opencode, "'opencode models' printed no models.")));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() => coordinator.StartAsync(Request()));

            Assert.StartsWith("Agent 'opencode' is not available.", refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_StepNamesOnlyAModelTheChosenAgentLacks_RefusedBeforeAnyRunExists()
    {
        // The agent came from the choice made at start, so nobody configured this pairing, and the
        // run would only find out when it reached the step.
        await WithFreshStore(async store =>
        {
            var list = new List<WorkflowStep>
            {
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent, Model = "opus" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            };

            using var coordinator = NewCoordinator(
                store, workflows: new ListSource(list), agents: BothAgents(), agentModels: BothListed());

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Agent = "opencode" }));

            Assert.Equal(
                "Step 'Edit' names the model 'opus' but no agent, so it would run under 'opencode', "
                + "which does not offer that model. Its models: opencode/big-pickle, anthropic/claude-sonnet-4-5.",
                refused.Message);
            Assert.Null(refused.ParamName);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_ReviewNamesOnlyAModelTheDefaultReviewerLacks_RefusedBeforeAnyRunExists()
    {
        // A Review takes the reviewer, which is opencode here because Claude writes, so it is the
        // reviewer's list that the step's model is judged against.
        await WithFreshStore(async store =>
        {
            var list = new List<WorkflowStep>
            {
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, Model = "opus" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            };

            using var coordinator = NewCoordinator(
                store, workflows: new ListSource(list), agents: BothAgents(), agentModels: BothListed());

            var refused = await Assert.ThrowsAsync<ArgumentException>(() => coordinator.StartAsync(Request()));

            // The person never chose opencode, so the sentence says where it came from.
            Assert.Equal(
                "Step 'Review' names the model 'opus' but no agent, so it would run under the reviewer, "
                + "'opencode', which does not offer that model. Its models: opencode/big-pickle, "
                + "anthropic/claude-sonnet-4-5. No reviewer was chosen, so the review goes to the agent "
                + "that is not writing the change.",
                refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_ReviewNamesOnlyAModelTheNamedReviewerLacks_RefusedWithoutSayingWhy()
    {
        // The person named the reviewer, so the sentence has nothing to explain about where it
        // came from.
        await WithFreshStore(async store =>
        {
            var list = new List<WorkflowStep>
            {
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, Model = "opus" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            };

            using var coordinator = NewCoordinator(
                store, workflows: new ListSource(list), agents: BothAgents(), agentModels: BothListed());

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Reviewer = "opencode" }));

            Assert.Equal(
                "Step 'Review' names the model 'opus' but no agent, so it would run under the reviewer, "
                + "'opencode', which does not offer that model. Its models: opencode/big-pickle, "
                + "anthropic/claude-sonnet-4-5.",
                refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_ReviewNamesOnlyAModelAndTheReviewerFellBack_RefusalSaysTheOtherWasUnavailable()
    {
        // The model was written for opencode, which cannot run here, so the review fell back to
        // Claude. A refusal naming only Claude would leave the person wondering why.
        await WithFreshStore(async store =>
        {
            var list = new List<WorkflowStep>
            {
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, Model = "anthropic/claude-sonnet-4-5" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            };

            using var coordinator = NewCoordinator(
                store,
                workflows: new ListSource(list),
                agents: BothAgents(),
                agentModels: new PretendAgentModels(
                    PretendAgentModels.Claude,
                    PretendAgentModels.Unavailable(PretendAgentModels.Opencode, "'opencode models' printed no models.")));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() => coordinator.StartAsync(Request()));

            Assert.Equal(
                "Step 'Review' names the model 'anthropic/claude-sonnet-4-5' but no agent, so it would run "
                + "under the reviewer, 'claude', which does not offer that model. Its models: fable, opus, "
                + "sonnet, haiku. No reviewer was chosen and no other agent is available, so the writing "
                + "agent reviews too. Agent 'opencode' is not available. 'opencode models' printed no models.",
                refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_StagesGoBackwards_ThrowsBeforeStoring()
    {
        await WithFreshStore(async store =>
        {
            var kinds = WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land);

            var backwards = kinds
                .Select((step, index) => index switch
                {
                    2 => step with { Stage = RunStage.Review },
                    3 => step with { Stage = RunStage.Implementation },
                    _ => step,
                })
                .ToList();

            using var coordinator = NewCoordinator(store, workflows: new ListSource(backwards));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }));

            Assert.EndsWith(".", refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_LastStepNotInDeliveryStage_ThrowsBeforeStoring()
    {
        await WithFreshStore(async store =>
        {
            var kinds = WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land);

            var landOutOfStage = kinds
                .Select((step, index) => index == 4 ? step with { Stage = RunStage.Review } : step)
                .ToList();

            using var coordinator = NewCoordinator(store, workflows: new ListSource(landOutOfStage));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }));

            Assert.EndsWith(".", refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_StartRefusedOnALiveRun_LogsAnErrorAndClosesTheTranscript()
    {
        // No row of the table leads here: a refusal on a run that has not ended is a bug. The run is
        // left as it stands, and a tab watching it is told nothing more is coming.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var logger = new RecordingLogger<RunCoordinator>();

            using var coordinator = Coordinated(
                new RefusingStore(store, position: 2, StepEvent.Start), new PretendSteps(PretendSteps.Fine),
                new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(), NoReviewList(),
                events: events, logger: logger);

            var started = await coordinator.StartAsync(Request());
            var stuck = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunStepState.Waiting, State(stuck, "Edit"));
            Assert.DoesNotContain(store.Moves(started.Id), move => move.PositionWhenWritten >= 2);
            Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Error && entry.Message.Contains("could not move step 2"));

            await Cleared(coordinator, started.Id);
        });
    }
}
