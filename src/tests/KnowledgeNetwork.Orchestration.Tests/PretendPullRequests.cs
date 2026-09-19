using KnowledgeNetwork.Orchestration.GitHub;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>A GitHub that records what it was asked for, and never leaves the machine.</summary>
internal sealed class PretendPullRequests : IPullRequestClient
{
    public NewPullRequest? Asked { get; private set; }

    /// <summary>Set to make opening fail, for the case where the push worked and this did not.</summary>
    public string? Refuse { get; init; }

    /// <summary>
    /// Run at the moment the pull request is asked for, so a test can see what had and had not yet
    /// happened by then.
    /// </summary>
    /// <remarks>
    /// The only way to check an ordering from the outside. Landing must open the pull request
    /// before it clears the run's record away, and afterwards both are simply done — nothing left
    /// on disk says which came first.
    /// </remarks>
    public Func<Task>? WhenAsked { get; init; }

    public async Task<PullRequest> OpenAsync(
        NewPullRequest request,
        CancellationToken cancellationToken = default)
    {
        Asked = request;

        if (WhenAsked is { } look)
        {
            await look();
        }

        if (Refuse is { } why)
        {
            throw new GitHubCliException(why);
        }

        return new PullRequest(50, $"https://github.com/{request.Repository}/pull/50");
    }
}
