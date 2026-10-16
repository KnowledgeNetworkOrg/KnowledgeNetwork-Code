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
    [Fact]
    public async Task StartAsync_ReviewAsksForChanges_InsertedStepsCopyAgentAndModel()
    {
        // Whoever a person chose to fix and to review keeps doing so every round: each inserted
        // step takes its agent and model from the step of its kind before it.
        var steps = Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass);

        var run = await RunToCompletion(
            steps,
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent, Model = "haiku" },
                new()
                {
                    Kind = RunStepKind.Review,
                    Name = "Review",
                    Performer = RunPerformer.Agent,
                    Agent = "claude",
                    Model = "reviewer",
                    MaxFixes = 5,
                },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]));

        Assert.Equal(
            new (string?, string?)[] { ("claude", "haiku"), ("claude", "reviewer") },
            run.Steps.Skip(3).Take(2).Select(step => (step.Agent, step.Model)));
    }

    [Fact]
    public async Task StartAsync_NoChoiceBothAvailable_ReviewsUnderOpencodeAndTheRestUnderClaudeSonnet()
    {
        // The review is independent of the writing by default: the other agent reviews, each with
        // its own configured model, and the board's preselection is the same rule.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine), agents: BothAgents(), agentModels: BothListed());

        Assert.Equal("claude", run.Agent);
        Assert.Equal(("opencode", "opencode/big-pickle"), AskedFor(run, "Review"));

        foreach (var name in new[] { "Plan", "Edit", "Check" })
        {
            Assert.Equal(("claude", "sonnet"), AskedFor(run, name));
        }
    }

    [Fact]
    public async Task StartAsync_OpencodeUnavailable_ReviewsFallBackToClaude()
    {
        // With no other agent to ask, the reviewer is a fresh session of the same one.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            agents: BothAgents(),
            agentModels: new PretendAgentModels(
                PretendAgentModels.Claude,
                PretendAgentModels.Unavailable(PretendAgentModels.Opencode, "'opencode models' printed no models.")));

        Assert.Equal(("claude", "sonnet"), AskedFor(run, "Review"));
        Assert.Equal(("claude", "sonnet"), AskedFor(run, "Edit"));
    }

    [Fact]
    public async Task StartAsync_AgentIsOpencodeAndNoReviewer_ReviewsUnderClaude()
    {
        // "The other agent" is the other way round when opencode writes.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with { Agent = "opencode" },
            agents: BothAgents(),
            agentModels: BothListed());

        Assert.Equal("opencode", run.Agent);
        Assert.Equal(("opencode", "opencode/big-pickle"), AskedFor(run, "Edit"));
        Assert.Equal(("claude", "sonnet"), AskedFor(run, "Review"));
    }

    [Fact]
    public async Task StartAsync_ClaudeUnavailableAndAgentIsOpencode_EveryAgentStepAsksOpencode()
    {
        // The startup check says a run that uses opencode can still start without Claude Code; the
        // reviewer follows to opencode too, because there is no other available agent to ask.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with { Agent = "opencode" },
            agents: BothAgents(),
            agentModels: new PretendAgentModels(
                PretendAgentModels.Unavailable(
                    PretendAgentModels.Claude, "Could not start 'claude'. Is it installed and on PATH?"),
                PretendAgentModels.Opencode));

        Assert.Equal("opencode", run.Agent);

        foreach (var name in new[] { "Plan", "Edit", "Review", "Check" })
        {
            Assert.Equal(("opencode", "opencode/big-pickle"), AskedFor(run, name));
        }
    }

    [Fact]
    public async Task StartAsync_ClaudeUnavailableAndNoAgentNamed_RefusedNamingClaude()
    {
        // Claude Code is the default agent, so a start that names none is refused while it is missing.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(
                store,
                agents: BothAgents(),
                agentModels: new PretendAgentModels(
                    PretendAgentModels.Unavailable(
                        PretendAgentModels.Claude, "Could not start 'claude'. Is it installed and on PATH?"),
                    PretendAgentModels.Opencode));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() => coordinator.StartAsync(Request()));

            Assert.Equal(
                "Agent 'claude' is not available. Could not start 'claude'. Is it installed and on PATH?",
                refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task StartAsync_ModelInAnotherCase_StoredAsTheAgentSpellsIt()
    {
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with { Model = "Opus" },
            agents: BothAgents(),
            agentModels: BothListed());

        Assert.Equal(("claude", "opus"), AskedFor(run, "Edit"));
    }

    [Fact]
    public async Task StartAsync_StepNamesItsOwnAgent_KeepsItsAgentAndModel()
    {
        // The step's own name wins over the choice made at start. A model belongs to its agent, so
        // a step that names only its agent keeps a null model, meaning that agent's own default.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with { Agent = "opencode", Reviewer = "opencode" },
            agents: BothAgents(),
            agentModels: BothListed(),
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent, Agent = "claude", Model = "haiku" },
                new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, Agent = "claude" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]));

        Assert.Equal(("opencode", "opencode/big-pickle"), AskedFor(run, "Plan"));
        Assert.Equal(("claude", "haiku"), AskedFor(run, "Edit"));
        Assert.Equal(("claude", null), AskedFor(run, "Review"));
    }

    [Fact]
    public async Task StartAsync_StepNamesOnlyItsOwnModel_KeepsItUnderTheChosenAgent()
    {
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            agents: BothAgents(),
            agentModels: BothListed(),
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent, Model = "haiku" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]));

        Assert.Equal(("claude", "haiku"), AskedFor(run, "Edit"));
    }

    [Fact]
    public async Task StartAsync_StepNamesOnlyAModelInAnotherCase_StoredAsTheAgentSpellsIt()
    {
        // Matched without case, like a model chosen at start, and stored the same way: opencode
        // does not take "OpenCode/Big-Pickle" for "opencode/big-pickle", so the step must not keep
        // the workflow's spelling.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with { Agent = "opencode" },
            agents: BothAgents(),
            agentModels: BothListed(),
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent, Model = " OpenCode/Big-Pickle " },
                new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, Model = "SONNET" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]));

        Assert.Equal(("opencode", "opencode/big-pickle"), AskedFor(run, "Edit"));
        Assert.Equal(("claude", "sonnet"), AskedFor(run, "Review"));
    }

    [Fact]
    public async Task StartAsync_StepNamesItsOwnAgentAndAModelItLacks_StillStarts()
    {
        // The workflow configured that pairing itself, so it is not second-guessed: the step goes
        // ahead as written and fails at the step if it must.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            agents: BothAgents(),
            agentModels: BothListed(),
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent, Agent = "opencode", Model = "opus" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]));

        Assert.Equal(("opencode", "opus"), AskedFor(run, "Edit"));
    }

    [Fact]
    public async Task StartAsync_CheckFails_InsertedStepsCopyAgentAndModel()
    {
        // Whoever was chosen to write fixes what the check found, and the check runs again as it
        // was chosen: each inserted step takes its agent and model from the step of its kind
        // before it.
        var steps = Checking(CheckVerdict.Fail, CheckVerdict.Pass);

        var run = await RunToCompletion(
            steps,
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent, Model = "haiku" },
                new()
                {
                    Kind = RunStepKind.Check,
                    Name = "Check",
                    Performer = RunPerformer.Agent,
                    Agent = "claude",
                    Model = "checker",
                },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]));

        Assert.Equal(
            new (string?, string?)[] { ("claude", "haiku"), ("claude", "checker") },
            run.Steps.Skip(3).Take(2).Select(step => (step.Agent, step.Model)));

        // The Check sat in Implementation, with no review before it, and its loop stays there.
        Assert.Equal(
            [RunStage.Implementation, RunStage.Implementation, RunStage.Implementation],
            run.Steps.Skip(2).Take(3).Select(step => step.Stage));

        Assert.Equal(RunState.Finished, run.State);
    }
}
