using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

public sealed partial class AgentStepRunnerTests
{
    [NeedsGitFact]
    public async Task RecordCancelAsync_AgentLeftAChange_CommitsItCancelledAndAsksForAPush()
    {
        // Nothing an attempt did is thrown away (ADR-003): what the agent left when it was ended is
        // committed with the step marked cancelled, and pushed, so a retry has a checkpoint.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync("src/Reader.cs", "// half written when it was cancelled\n");

        var commits = new CommitsThatRecordPushes(repository.Commits);
        var runner = Runner(repository, ScriptedAgent.Saying(""), commits);

        var commit = await runner.RecordCancelAsync(NewRun(repository.Path), 2);

        Assert.Equal(await repository.Commits.HeadAsync(repository.Path), commit);

        var trailers = await repository.TrailersOfHeadAsync();

        Assert.Equal("cancelled", trailers["Outcome"]);
        Assert.Equal("edit", trailers["Step"]);
        Assert.Equal("claude-code test", trailers["Agent"]);

        // The killed agent never finished its reply, so there is no session to name.
        Assert.False(trailers.ContainsKey("Session"));

        var message = await repository.MessageOfHeadAsync();

        Assert.StartsWith("Cancelled edit #31 — The agent steps", message);
        Assert.Contains(RunEdits.CancelledByAPerson, message);

        // What the agent left rides in the commit, beside a record that says the step was cancelled.
        Assert.False(await repository.Commits.AnythingChangedAsync(repository.Path));

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        Assert.Contains("### 3. edit — agent — cancelled", page.StandardOutput);

        Assert.Equal(["run/31-the-agent-steps-0badcafe"], commits.Pushed);
    }

    [NeedsGitFact]
    public async Task RecordCancelAsync_SecondAttempt_WritesAttemptTwoAndCausePerson()
    {
        // A cancel of a retried step records the attempt it ended and that a person caused it.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync("src/Reader.cs", "half written\n");

        var run = NewRun(repository.Path).WithStep(2, step => step with { Attempt = 2 });

        await Runner(repository, ScriptedAgent.Saying("")).RecordCancelAsync(run, 2);

        var trailers = await repository.TrailersOfHeadAsync();

        Assert.Equal("cancelled", trailers["Outcome"]);
        Assert.Equal("2", trailers["Attempt"]);
        Assert.Equal("person", trailers["Cause"]);
    }
}
