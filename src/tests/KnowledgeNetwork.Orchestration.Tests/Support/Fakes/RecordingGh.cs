using KnowledgeNetwork.Orchestration.GitHub;

namespace KnowledgeNetwork.Orchestration.Tests.Support.Fakes;

/// <summary>A GitHub CLI that records what it was told to do and does nothing.</summary>
internal sealed class RecordingGh : IGhCliRunner
{
    public List<IReadOnlyList<string>> Calls { get; } = [];

    public Task<string> RunAsync(
        IReadOnlyList<string> args,
        CancellationToken cancellationToken = default)
    {
        Calls.Add(args);

        return Task.FromResult("""{"data":{"updateProjectV2ItemFieldValue":{"projectV2Item":{"id":"PVTI_x"}}}}""");
    }
}
