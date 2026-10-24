using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorStartAsyncValidationTests : RunCoordinatorTestsBase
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
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkflows(new ListSource(WorkflowStepsBuilder.OfKinds(kinds)))
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }))).ShouldBeOfType<ArgumentException>();

            // A sentence a person can read, not a parameter name.
            refused.Message.ShouldEndWith(".", Case.Sensitive);
            refused.ParamName.ShouldBeNull();
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_FirstGateRightAfterPrepare_RefusedWithASentence()
    {
        // Nothing has been pushed for a draft pull request to point at, so the list is refused
        // before any run exists rather than failing later at a step that cannot do its job.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkflows(new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare, RunStepKind.Approve, RunStepKind.Land)))
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldContain("nothing has been pushed", Case.Sensitive);
            refused.Message.ShouldEndWith(".", Case.Sensitive);
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_UnknownAgent_ThrowsBeforeStoring()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo", Agent = "codex" }))).ShouldBeOfType<ArgumentException>();

            // A sentence a person can read, naming what they asked for and what there is.
            refused.Message.ShouldContain("codex", Case.Sensitive);
            refused.Message.ShouldContain("claude", Case.Sensitive);
            refused.ParamName.ShouldBeNull();
            store.All().ShouldBeEmpty();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkflows(new ListSource(list))
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldContain("codex", Case.Sensitive);
            refused.Message.ShouldContain("claude", Case.Sensitive);
            refused.ParamName.ShouldBeNull();
            store.All().ShouldBeEmpty();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(listed)
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Reviewer = "codex" }))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldBe("Unknown agent 'codex'. Known agents: claude, opencode.");
            listed.Asked.ShouldBe(0);
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_ChosenAgentUnavailable_RefusedBeforeAnyRunExists()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(new PretendAgentModels(
                    PretendAgentModels.Claude,
                    PretendAgentModels.Unavailable(PretendAgentModels.Opencode, "'opencode models' printed no models.")))
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Agent = "opencode" }))).ShouldBeOfType<ArgumentException>();

            // Named, with the listing's own reason, so the person knows what to fix.
            refused.Message.ShouldBe("Agent 'opencode' is not available. 'opencode models' printed no models.");
            refused.ParamName.ShouldBeNull();
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_ModelNotOffered_RefusedBeforeAnyRunExists()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(BothListed())
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Model = "gpt-5" }))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldBe("Agent 'claude' does not offer the model 'gpt-5'. Its models: fable, opus, sonnet, haiku.");
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_ReviewerModelNotOffered_RefusedBeforeAnyRunExists()
    {
        // The defaulted reviewer is judged like a named one: opencode here, which has no opus.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(BothListed())
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { ReviewerModel = "opus" }))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldStartWith("Agent 'opencode' does not offer the model 'opus'.", Case.Sensitive);
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_EffortNotOffered_RefusedBeforeAnyRunExists()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(BothListed())
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Effort = "ultra" }))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldBe(
                "Agent 'claude' does not offer the effort 'ultra'. Its efforts: low, medium, high, xhigh, max.");
            refused.ParamName.ShouldBeNull();
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_ReviewerEffortNotOffered_RefusedBeforeAnyRunExists()
    {
        // The defaulted reviewer is judged like a named one: opencode here, which offers no effort.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(BothListed())
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { ReviewerEffort = "high" }))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldBe("Agent 'opencode' does not offer an effort, so it cannot run at 'high'.");
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_EffortAskedOfAnAgentThatOffersNone_RefusedBeforeAnyRunExists()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(BothListed())
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Agent = "opencode", Effort = "high" }))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldBe("Agent 'opencode' does not offer an effort, so it cannot run at 'high'.");
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_OpencodeAtItsConfiguredVariant_Starts()
    {
        var opencode = PretendAgentModels.Opencode with { Efforts = ["high"], DefaultEffort = "high" };

        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with { Agent = "opencode", Effort = "high" },
            agents: BothAgents(),
            agentModels: new PretendAgentModels(PretendAgentModels.Claude, opencode));

        run.Agent.ShouldBe("opencode");
        Step(run, "Edit").Effort.ShouldBe("high");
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(new PretendAgentModels(PretendAgentModels.Claude, many))
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Agent = "opencode", Model = "provider/other" }))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldEndWith("provider/model-8 and 12 more.", Case.Sensitive);
            refused.Message.ShouldNotContain("provider/model-9", Case.Sensitive);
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkflows(new ListSource(list))
                .WithAgents(BothAgents())
                .WithAgentModels(new PretendAgentModels(
                    PretendAgentModels.Claude,
                    PretendAgentModels.Unavailable(PretendAgentModels.Opencode, "'opencode models' printed no models.")))
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() => coordinator.StartAsync(Request()))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldStartWith("Agent 'opencode' is not available.", Case.Sensitive);
            store.All().ShouldBeEmpty();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkflows(new ListSource(list))
                .WithAgents(BothAgents())
                .WithAgentModels(BothListed())
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Agent = "opencode" }))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldBe("Step 'Edit' names the model 'opus' but no agent, so it would run under 'opencode', "
                + "which does not offer that model. Its models: opencode/big-pickle, anthropic/claude-sonnet-4-5.");
            refused.ParamName.ShouldBeNull();
            store.All().ShouldBeEmpty();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkflows(new ListSource(list))
                .WithAgents(BothAgents())
                .WithAgentModels(BothListed())
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() => coordinator.StartAsync(Request()))).ShouldBeOfType<ArgumentException>();

            // The person never chose opencode, so the sentence says where it came from.
            refused.Message.ShouldBe("Step 'Review' names the model 'opus' but no agent, so it would run under the reviewer, "
                + "'opencode', which does not offer that model. Its models: opencode/big-pickle, "
                + "anthropic/claude-sonnet-4-5. No reviewer was chosen, so the review goes to the agent "
                + "that is not writing the change.");
            store.All().ShouldBeEmpty();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkflows(new ListSource(list))
                .WithAgents(BothAgents())
                .WithAgentModels(BothListed())
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() =>
                coordinator.StartAsync(Request() with { Reviewer = "opencode" }))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldBe("Step 'Review' names the model 'opus' but no agent, so it would run under the reviewer, "
                + "'opencode', which does not offer that model. Its models: opencode/big-pickle, "
                + "anthropic/claude-sonnet-4-5.");
            store.All().ShouldBeEmpty();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkflows(new ListSource(list))
                .WithAgents(BothAgents())
                .WithAgentModels(new PretendAgentModels(
                    PretendAgentModels.Claude,
                    PretendAgentModels.Unavailable(PretendAgentModels.Opencode, "'opencode models' printed no models.")))
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() => coordinator.StartAsync(Request()))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldBe("Step 'Review' names the model 'anthropic/claude-sonnet-4-5' but no agent, so it would run "
                + "under the reviewer, 'claude', which does not offer that model. Its models: fable, opus, "
                + "sonnet, haiku. No reviewer was chosen and no other agent is available, so the writing "
                + "agent reviews too. Agent 'opencode' is not available. 'opencode models' printed no models.");
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_StagesGoBackwards_ThrowsBeforeStoring()
    {
        await WithFreshStore(async store =>
        {
            var kinds = WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Land);

            var backwards = kinds
                .Select((step, index) => index switch
                {
                    1 => step with { Stage = RunStage.Review },
                    2 => step with { Stage = RunStage.Implementation },
                    _ => step,
                })
                .ToList();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkflows(new ListSource(backwards))
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldEndWith(".", Case.Sensitive);
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_EditGivenDeliveryBeforeTheBlock_RefusedWithASentence()
    {
        // The Edit's stage carries the block past Review, and the block is one piece in that stage.
        await WithFreshStore(async store =>
        {
            var list = Workflow.Default.Steps
                .Select(step => step.Kind == RunStepKind.Edit ? step with { Stage = RunStage.Delivery } : step)
                .ToList();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkflows(new ListSource(list))
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() => coordinator.StartAsync(Request()))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldBe(
                "This list's review block must sit in the Review stage: its Check and its Review are one piece, "
                + "after the change is made and before Land.");
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_CheckButNoEdit_RefusedWithASentence()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkflows(new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Check, RunStepKind.Land)))
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() => coordinator.StartAsync(Request()))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldBe("The review block reviews a change: put an Edit step before it.");
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_ListWithAReviewBeforeTheCheck_RunsTheBlockCheckFirst()
    {
        // A list saved before the block is read as holding it before anything checks it (#77).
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
    public async Task StartAsync_CheckBeforeAnyEdit_MovesTheCheckIntoTheBlockAndRuns()
    {
        var steps = new PretendSteps(PretendSteps.Fine);

        var run = await RunToCompletion(
            steps,
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Check, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Land)));

        run.Steps.Select(step => step.Name).ShouldBe(["Prepare", "Plan", "Edit", "Check", "Review", "Land"]);
        run.State.ShouldBe(RunState.Finished);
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkflows(new ListSource(landOutOfStage))
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldEndWith(".", Case.Sensitive);
            store.All().ShouldBeEmpty();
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
