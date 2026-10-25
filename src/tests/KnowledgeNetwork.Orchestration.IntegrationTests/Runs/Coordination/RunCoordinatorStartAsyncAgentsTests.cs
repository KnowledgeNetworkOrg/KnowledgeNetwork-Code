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
    public async Task StartAsync_ChosenEfforts_StampedOnEveryWritingAndReviewingStep()
    {
        // A pick made at start reaches the run it stores, on every agent step it covers.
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

        run.Picks.ShouldNotBeNull();
        run.Picks!.Writer.ShouldBe(new AgentPick { Agent = "claude", Model = "sonnet", Effort = "high" });
        run.Picks.Reviewer.ShouldBe(new AgentPick { Agent = "claude", Model = "sonnet", Effort = "max" });
        run.Picks.SecondReviewer.ShouldBe(new AgentPick { Agent = "claude", Model = "fable", Effort = "xhigh" });
    }

    [Fact]
    public async Task StartAsync_NoReviewerNamedAndASecondReviewerNamed_StoresTheOtherAgentAndTheNamedSecond()
    {
        // The coordinator itself hands the choice rules their inputs: with no reviewer named the review
        // goes to the agent that is not writing, and a named second reviewer's own model and effort are
        // the ones stored. The unit tables only see the inputs they are given.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with { SecondReviewer = "claude", SecondReviewerModel = "haiku", SecondReviewerEffort = "low" },
            agents: BothAgents(),
            agentModels: BothListed());

        run.Picks.ShouldNotBeNull();
        run.Picks!.Writer.Agent.ShouldBe("claude");
        run.Picks.Reviewer.Agent.ShouldBe("opencode");
        run.Picks.Reviewer.Model.ShouldBe("opencode/big-pickle");
        run.Picks.SecondReviewer.ShouldBe(new AgentPick { Agent = "claude", Model = "haiku", Effort = "low" });
    }

    [Fact]
    public async Task StartAsync_JudgeSettingsChangedAfterStart_KeepsTheStoredPick()
    {
        // The pick is stored with the run, so a later settings change cannot move it.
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
        // A judge that cannot be started is a warning, not a failed start.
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
