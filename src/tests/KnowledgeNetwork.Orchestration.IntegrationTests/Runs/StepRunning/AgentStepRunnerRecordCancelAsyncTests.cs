using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRecordCancelAsyncTests : AgentStepRunnerTestsBase
{
    [NeedsGitFact]
    public async Task RecordCancelAsync_AgentLeftAChange_CommitsItCancelledAndAsksForAPush()
    {
        // Nothing an attempt did is thrown away (ADR-003): what the agent left when it was ended is
        // committed with the step marked cancelled, and pushed, so a retry has a checkpoint.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync("src/Reader.cs", "// half written when it was cancelled\n");

        var commits = new CommitsThatRecordPushes(repository.Commits);
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(ScriptedAgent.Saying("")), commits).Build();

        var commit = await runner.RecordCancelAsync(
            RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build(),
            2);

        commit.ShouldBe(await repository.Commits.HeadAsync(repository.Path));

        var trailers = await repository.TrailersOfHeadAsync();

        trailers["Outcome"].ShouldBe("cancelled");
        trailers["Step"].ShouldBe("edit");
        trailers["Agent"].ShouldBe("claude-code test");

        // The killed agent never finished its reply, so there is no session to name.
        trailers.ContainsKey("Session").ShouldBeFalse();

        var message = await repository.MessageOfHeadAsync();

        message.ShouldStartWith("Cancelled edit #31 — The agent steps", Case.Sensitive);
        message.ShouldContain(RunEdits.CancelledByAPerson, Case.Sensitive);

        // What the agent left rides in the commit, beside a record that says the step was cancelled.
        (await repository.Commits.AnythingChangedAsync(repository.Path)).ShouldBeFalse();

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        page.StandardOutput.ShouldContain("### 3. edit — agent — cancelled", Case.Sensitive);

        commits.Pushed.ShouldBe([RunBranch]);
    }

    [NeedsGitFact]
    public async Task RecordCancelAsync_SecondAttempt_WritesAttemptTwoAndCausePerson()
    {
        // A cancel of a retried step records the attempt it ended and that a person caused it.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync("src/Reader.cs", "half written\n");

        var run = RunBuilder.Usual()
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build()
            .WithStep(2, step => step with { Attempt = 2 });

        await new AgentStepRunnerBuilder(new TestAgentRegistry(ScriptedAgent.Saying("")), repository.Commits)
            .Build()
            .RecordCancelAsync(run, 2);

        var trailers = await repository.TrailersOfHeadAsync();

        trailers["Outcome"].ShouldBe("cancelled");
        trailers["Attempt"].ShouldBe("2");
        trailers["Cause"].ShouldBe("person");
    }
}
