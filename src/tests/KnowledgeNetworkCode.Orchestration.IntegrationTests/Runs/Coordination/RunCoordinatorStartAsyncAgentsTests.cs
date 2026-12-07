using KnowledgeNetworkCode.Orchestration.Profiles;
using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Power;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorStartAsyncAgentsTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task StartAsync_ChosenEfforts_StampedOnEveryWritingAndReviewingStep()
    {
        // A pick made at start reaches the run it stores, on every agent step it covers.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with { Agent = "claude", Reviewer = "claude", Effort = "high", ReviewerEffort = "max" },
            agents: BothAgents(),
            agentModels: BothListed());

        foreach (var name in new[] { "Plan", "Edit", "Check" })
        {
            Step(run, name).Effort.ShouldBe("high");
        }

        Step(run, "Review").Effort.ShouldBe("max");

        run.Picks.ShouldNotBeNull();
        run.Picks!.Writer.ShouldBe(new AgentPick { Agent = "claude", Model = "sonnet", Effort = "high", From = ValueSource.RunChoices });
        run.Picks.Reviewer.ShouldBe(new AgentPick { Agent = "claude", Model = "sonnet", Effort = "max", From = ValueSource.RunChoices });
        run.Picks.SecondReviewer.ShouldBe(new AgentPick { Agent = "claude", Model = "fable", Effort = "xhigh", From = ValueSource.Automatic });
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
        run.Picks.SecondReviewer.ShouldBe(new AgentPick { Agent = "claude", Model = "haiku", Effort = "low", From = ValueSource.RunChoices });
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
                .WithHowARunGoes(HowARunGoesSource(HowARunGoes.ShippedDefault with
                {
                    Judge = new RolePick { Agent = "no-such-agent" },
                }))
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
