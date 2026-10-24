using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Settings;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorStartAsyncAgentsTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task StartAsync_ReviewAsksForChanges_InsertedStepsCopyAgentModelAndEffort()
    {
        // Whoever a person chose to fix and to review keeps doing so every round: each inserted
        // step takes its agent, model and effort from the step of its kind before it.
        var steps = Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass);

        var run = await RunToCompletion(
            steps,
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent, Model = "haiku", Effort = "high" },
                new()
                {
                    Kind = RunStepKind.Review,
                    Name = "Review",
                    Performer = RunPerformer.Agent,
                    Agent = "claude",
                    Model = "reviewer",
                    Effort = "max",
                    MaxFixes = 5,
                },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]));

        run.Steps.Skip(4).Take(2)
            .Select(step => (step.Agent, step.Model, step.Effort))
            .ShouldBe(new (string?, string?, string?)[] { ("claude", "haiku", "high"), ("claude", "reviewer", "max") });
    }

    [Fact]
    public async Task StartAsync_ReviewAsksForChanges_InsertedStepsKeepTheEffortsChosenAtStart()
    {
        // The efforts a person chose at start reach the Fix and Review a loop inserts, not only the
        // steps the workflow began with.
        var steps = Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass);

        var run = await RunToCompletion(
            steps,
            request: Request() with { Reviewer = "claude", Effort = "high", ReviewerEffort = "max" },
            agents: BothAgents(),
            agentModels: BothListed(),
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent, MaxFixes = 5 },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]));

        run.Steps.Skip(4).Take(2)
            .Select(step => (step.Kind, step.Effort))
            .ShouldBe(new (RunStepKind, string?)[] { (RunStepKind.Edit, "high"), (RunStepKind.Review, "max") });
    }

    [Fact]
    public async Task StartAsync_NoChoiceBothAvailable_ReviewsUnderOpencodeAndTheRestUnderClaudeSonnet()
    {
        // The review is independent of the writing by default: the other agent reviews, each with
        // its own configured model, and the board's preselection is the same rule.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine), agents: BothAgents(), agentModels: BothListed());

        run.Agent.ShouldBe("claude");
        AskedFor(run, "Review").ShouldBe(("opencode", "opencode/big-pickle"));

        foreach (var name in new[] { "Plan", "Edit", "Check" })
        {
            AskedFor(run, name).ShouldBe(("claude", "sonnet"));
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

        AskedFor(run, "Review").ShouldBe(("claude", "sonnet"));
        AskedFor(run, "Edit").ShouldBe(("claude", "sonnet"));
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

        run.Agent.ShouldBe("opencode");
        AskedFor(run, "Edit").ShouldBe(("opencode", "opencode/big-pickle"));
        AskedFor(run, "Review").ShouldBe(("claude", "sonnet"));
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

        run.Agent.ShouldBe("opencode");

        foreach (var name in new[] { "Plan", "Edit", "Review", "Check" })
        {
            AskedFor(run, name).ShouldBe(("opencode", "opencode/big-pickle"));
        }
    }

    [Fact]
    public async Task StartAsync_ClaudeUnavailableAndNoAgentNamed_RefusedNamingClaude()
    {
        // Claude Code is the default agent, so a start that names none is refused while it is missing.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(new PretendAgentModels(
                    PretendAgentModels.Unavailable(
                        PretendAgentModels.Claude, "Could not start 'claude'. Is it installed and on PATH?"),
                    PretendAgentModels.Opencode))
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() => coordinator.StartAsync(Request()))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldBe("Agent 'claude' is not available. Could not start 'claude'. Is it installed and on PATH?");
            store.All().ShouldBeEmpty();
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

        AskedFor(run, "Edit").ShouldBe(("claude", "opus"));
    }

    [Fact]
    public async Task StartAsync_ChosenEfforts_StampedOnEveryWritingAndReviewingStep()
    {
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with { Reviewer = "claude", Effort = "high", ReviewerEffort = "max" },
            agents: BothAgents(),
            agentModels: BothListed());

        foreach (var name in new[] { "Plan", "Edit", "Check" })
        {
            Step(run, name).Effort.ShouldBe("high");
        }

        Step(run, "Review").Effort.ShouldBe("max");
    }

    [Fact]
    public async Task StartAsync_StepNamesItsOwnAgent_KeepsItsConfiguredEffort()
    {
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with { Agent = "claude", Reviewer = "claude", Effort = "high", ReviewerEffort = "max" },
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

        Step(run, "Edit").Effort.ShouldBeNull();
        Step(run, "Review").Effort.ShouldBeNull();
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

        AskedFor(run, "Plan").ShouldBe(("opencode", "opencode/big-pickle"));
        AskedFor(run, "Edit").ShouldBe(("claude", "haiku"));
        AskedFor(run, "Review").ShouldBe(("claude", null));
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

        AskedFor(run, "Edit").ShouldBe(("claude", "haiku"));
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

        AskedFor(run, "Edit").ShouldBe(("opencode", "opencode/big-pickle"));
        AskedFor(run, "Review").ShouldBe(("claude", "sonnet"));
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

        AskedFor(run, "Edit").ShouldBe(("opencode", "opus"));
    }

    [Fact]
    public async Task StartAsync_CheckFails_InsertedStepsCopyAgentModelAndEffort()
    {
        // Whoever was chosen to write fixes what the check found, and the check runs again as it
        // was chosen: each inserted step takes its agent, model and effort from the step of its
        // kind before it.
        var steps = Checking(CheckVerdict.Fail, CheckVerdict.Pass);

        var run = await RunToCompletion(
            steps,
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent, Model = "haiku", Effort = "high" },
                new()
                {
                    Kind = RunStepKind.Check,
                    Name = "Check",
                    Performer = RunPerformer.Agent,
                    Agent = "claude",
                    Model = "checker",
                    Effort = "max",
                },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]));

        run.Steps.Skip(3).Take(2)
            .Select(step => (step.Agent, step.Model, step.Effort))
            .ShouldBe(new (string?, string?, string?)[] { ("claude", "haiku", "high"), ("claude", "checker", "max") });

        // The Check exists only in the review block, so it and its loop sit in the Review stage.
        run.Steps.Skip(2).Take(3).Select(step => step.Stage).ShouldBe([RunStage.Review, RunStage.Review, RunStage.Review]);

        run.State.ShouldBe(RunState.Finished);
    }

    [Fact]
    public async Task StartAsync_JudgeSettingsChangedAfterStart_KeepsTheStoredPick()
    {
        await WithFreshStore(async store =>
        {
            var options = new FixedOptions<JudgeOptions>(
                new JudgeOptions { Agent = "claude", Model = "haiku" });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithJudgeOptions(options)
                .Build();

            var started = await coordinator.StartAsync(Request());

            started.Judge.ShouldNotBeNull();
            started.Judge!.Agent.ShouldBe("claude");
            started.Judge.Model.ShouldBe("haiku");

            options.Set(new JudgeOptions { Agent = "opencode", Model = "another-model" });

            var stored = store.Find(started.Id)!;

            stored.Judge.ShouldNotBeNull();
            stored.Judge!.Agent.ShouldBe("claude");
            stored.Judge.Model.ShouldBe("haiku");

            await WaitForEnd(store, started.Id);
            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_JudgeAgentThisToolCannotRun_LogsAWarningAndStartsWithoutAJudge()
    {
        await WithFreshStore(async store =>
        {
            var logger = new RecordingLogger<RunCoordinator>();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithJudge(new RecordingJudge())
                .WithJudgeOptions(new FixedOptions<JudgeOptions>(
                    new JudgeOptions { Agent = "no-such-agent" }))
                .WithLogger(logger)
                .Build();

            var started = await coordinator.StartAsync(Request());

            started.Judge.ShouldBeNull();
            logger.Entries.ShouldContain(entry =>
                entry.Level == LogLevel.Warning
                && entry.Message.Contains("no-such-agent", StringComparison.OrdinalIgnoreCase));

            await WaitForEnd(store, started.Id);
            await Cleared(coordinator, started.Id);
        });
    }
}
