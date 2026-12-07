using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>Landing that opens nothing, and remembers whether it was ever asked to.</summary>
internal sealed class PretendLanding(LandingResult? answer = null) : ILandingStep
{
    public bool WasAsked { get; private set; }

    public Task<LandingResult> RunAsync(
        Run run, CancellationToken cancellationToken = default, string? card = null)
    {
        WasAsked = true;

        return Task.FromResult(answer ?? new LandingResult
        {
            Succeeded = true,
            Detail = "Pushed the branch and opened pull request #50, carrying 1 file.",
            PullRequestNumber = 50,
            PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
        });
    }
}
