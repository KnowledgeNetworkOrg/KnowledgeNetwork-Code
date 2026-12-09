using KnowledgeNetworkCode.Orchestration.GitHub;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>A GitHub that records what it was asked for, and never leaves the machine.</summary>
internal sealed class PretendPullRequests : IPullRequestClient
{
    /// <summary>The pull request it was asked to open, or null when it was never asked.</summary>
    public NewPullRequest? Asked { get; private set; }

    /// <summary>The open pull request a find-or-open returns, or null when there is none.</summary>
    public PullRequest? Found { get; init; }

    /// <summary>The branch it was asked to find an open pull request for, or null when never asked.</summary>
    public (string Repository, string Head)? FindAsked { get; private set; }

    /// <summary>The bodies it was asked to put on a pull request, in order.</summary>
    public List<(string Repository, int Number, string Body)> Updated { get; } = [];

    /// <summary>The comments it was asked to post, in order.</summary>
    public List<(string Repository, int Number, string Body)> Posted { get; } = [];

    /// <summary>Set to make posting a comment fail, for a run whose reviews could not be posted.</summary>
    public string? RefuseComment { get; init; }

    /// <summary>Run while a comment is being posted, so a test can hold one open.</summary>
    public Func<Task>? WhenPosting { get; init; }

    /// <summary>The pull request it was asked to mark ready, or null when it was never asked.</summary>
    public (string Repository, int Number)? Ready { get; private set; }

    /// <summary>The pull request it was asked to close, or null when it was never asked.</summary>
    public (string Repository, int Number)? Closed { get; private set; }

    /// <summary>The pull request it was asked to reopen, or null when it was never asked.</summary>
    public (string Repository, int Number)? Reopened { get; private set; }

    /// <summary>The pull request it was asked to merge, or null when it was never asked.</summary>
    public (string Repository, int Number)? Merged { get; private set; }

    /// <summary>The pull request whose state it was asked for, or null when it was never asked.</summary>
    public (string Repository, int Number)? StateAsked { get; private set; }

    /// <summary>The batched state reads, with the repository and numbers each asked for.</summary>
    public List<(string Repository, IReadOnlyCollection<int> Numbers)> StatesAsked { get; } = [];

    /// <summary>The states set for particular pull request numbers.</summary>
    private readonly Dictionary<int, PullRequestState> _statesFor = [];

    /// <summary>The pull request numbers GitHub does not have.</summary>
    private readonly HashSet<int> _goneFor = [];

    /// <summary>The repositories whose batched state read is refused, with the sentence.</summary>
    private readonly Dictionary<string, string> _refuseStatesFor = new(StringComparer.Ordinal);

    /// <summary>Sets what the batched read answers for one pull request, and the single read too.</summary>
    public void StateFor(int number, PullRequestState state) => _statesFor[number] = state;

    /// <summary>Makes GitHub no longer have this pull request, for either read.</summary>
    public void GoneFor(int number) => _goneFor.Add(number);

    /// <summary>Refuses the batched read of a repository, or lifts the refusal when <paramref name="why"/> is null.</summary>
    public void RefuseStatesFor(string repository, string? why)
    {
        if (why is null)
        {
            _refuseStatesFor.Remove(repository);
        }
        else
        {
            _refuseStatesFor[repository] = why;
        }
    }

    /// <summary>
    /// What <see cref="StateAsync"/> reports. Open by default; a close or a merge changes it, as
    /// GitHub's would.
    /// </summary>
    public PullRequestState State { get; set; } = PullRequestState.Open;

    /// <summary>
    /// What it was asked to do, in order, as words: open, update, ready, close, state, states,
    /// reopen, merge.
    /// </summary>
    /// <remarks>
    /// The only way to check an ordering from the outside — that a draft's body is rebuilt before
    /// it is marked ready, say — because afterwards all of it is simply done.
    /// </remarks>
    public List<string> Calls { get; } = [];

    /// <summary>Set to make looking for an open pull request fail, for a GitHub that cannot be reached.</summary>
    public string? RefuseFind { get; init; }

    /// <summary>Set to make opening fail, for the case where the push worked and this did not.</summary>
    public string? Refuse { get; init; }

    /// <summary>Set to make updating the body fail, for a draft whose account could not be rebuilt.</summary>
    public string? RefuseUpdate { get; init; }

    /// <summary>Set to make marking a draft ready fail, for a run that is finished but unpublished.</summary>
    public string? RefuseReady { get; init; }

    /// <summary>Set to make closing fail, for a draft that will not go away.</summary>
    public string? RefuseClose { get; init; }

    /// <summary>Set to make reading the state fail, for a GitHub that cannot be reached.</summary>
    public string? RefuseState { get; set; }

    /// <summary>
    /// Run while a state is being read, by either the single read or the batched one, so a test can
    /// hold whichever comes first.
    /// </summary>
    public Func<Task>? WhenStateAsked { get; init; }

    /// <summary>Set to make reopening fail, for a draft an interrupt left open.</summary>
    public string? RefuseReopen { get; init; }

    /// <summary>
    /// Set to make merging fail, for the case where the pull request opened fine and the merge was
    /// then refused — the only shape a refusal really takes, since a pull request nobody could open
    /// is never merged.
    /// </summary>
    public string? RefuseMerge { get; init; }

    /// <summary>Run while a merge is in flight, so a test can hold one open.</summary>
    public Func<Task>? WhenMerging { get; init; }

    /// <summary>
    /// Run at the moment a draft is asked to be closed, with the token, so a test can hold it open
    /// until a time limit ends the wait.
    /// </summary>
    public Func<CancellationToken, Task>? WhenClosing { get; init; }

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

    /// <summary>
    /// Run at the moment a body is asked to be put on a pull request, so a test can hold that
    /// request open and see what waits on it.
    /// </summary>
    public Func<Task>? WhenUpdated { get; init; }

    /// <summary>
    /// Run at the moment the pull request is asked for, with the token, so a test can hold it open
    /// until a time limit ends the wait.
    /// </summary>
    public Func<CancellationToken, Task>? WhenAskedWithToken { get; init; }

    /// <summary>
    /// Run at the moment a draft is asked to be marked ready, with the token, so a test can hold it
    /// open until a time limit ends the wait.
    /// </summary>
    public Func<CancellationToken, Task>? WhenReady { get; init; }

    /// <summary>The token opening was handed.</summary>
    public CancellationToken OpenedWith { get; private set; }

    public Task<PullRequest?> FindOpenAsync(
        string repository,
        string head,
        CancellationToken cancellationToken = default)
    {
        Calls.Add("find");
        FindAsked = (repository, head);

        if (RefuseFind is { } why)
        {
            throw new GitHubCliException(why);
        }

        return Task.FromResult(Found);
    }

    public async Task<PullRequest> OpenAsync(
        NewPullRequest request,
        CancellationToken cancellationToken = default)
    {
        Asked = request;
        OpenedWith = cancellationToken;
        Calls.Add("open");

        if (WhenAsked is { } look)
        {
            await look();
        }

        if (WhenAskedWithToken is { } hold)
        {
            await hold(cancellationToken);
        }

        if (Refuse is { } why)
        {
            throw new GitHubCliException(why);
        }

        return new PullRequest(50, $"https://github.com/{request.Repository}/pull/50");
    }

    public async Task UpdateBodyAsync(
        string repository,
        int number,
        string body,
        CancellationToken cancellationToken = default)
    {
        Calls.Add("update");

        if (WhenUpdated is { } look)
        {
            await look();
        }

        if (RefuseUpdate is { } why)
        {
            throw new GitHubCliException(why);
        }

        Updated.Add((repository, number, body));
    }

    public async Task<string> PostCommentAsync(
        string repository,
        int number,
        string body,
        CancellationToken cancellationToken = default)
    {
        Calls.Add("comment");

        if (WhenPosting is { } hold)
        {
            await hold();
        }

        if (RefuseComment is { } why)
        {
            throw new GitHubCliException(why);
        }

        Posted.Add((repository, number, body));

        return $"https://github.com/{repository}/pull/{number}#issuecomment-{Posted.Count}";
    }

    public async Task MarkReadyAsync(
        string repository,
        int number,
        CancellationToken cancellationToken = default)
    {
        Calls.Add("ready");

        if (WhenReady is { } hold)
        {
            await hold(cancellationToken);
        }

        if (RefuseReady is { } why)
        {
            throw new GitHubCliException(why);
        }

        Ready = (repository, number);
    }

    public async Task CloseAsync(
        string repository,
        int number,
        CancellationToken cancellationToken = default)
    {
        Calls.Add("close");

        if (WhenClosing is { } hold)
        {
            await hold(cancellationToken);
        }

        if (RefuseClose is { } why)
        {
            throw new GitHubCliException(why);
        }

        Closed = (repository, number);
        State = PullRequestState.Closed;

        if (_statesFor.ContainsKey(number))
        {
            _statesFor[number] = PullRequestState.Closed;
        }
    }

    public async Task<PullRequestState> StateAsync(
        string repository,
        int number,
        CancellationToken cancellationToken = default)
    {
        Calls.Add("state");
        StateAsked = (repository, number);

        if (WhenStateAsked is { } hold)
        {
            await hold();
        }

        if (_goneFor.Contains(number))
        {
            throw Gone(number);
        }

        if (_statesFor.TryGetValue(number, out var stateFor))
        {
            return stateFor;
        }

        if (RefuseState is { } why)
        {
            throw new GitHubCliException(why);
        }

        return State;
    }

    public async Task<IReadOnlyDictionary<int, PullRequestState>> StatesAsync(
        string repository,
        IReadOnlyCollection<int> numbers,
        CancellationToken cancellationToken = default)
    {
        Calls.Add("states");
        StatesAsked.Add((repository, numbers));

        if (WhenStateAsked is { } hold)
        {
            await hold();
        }

        if (_refuseStatesFor.TryGetValue(repository, out var why))
        {
            throw new GitHubCliException(why);
        }

        if (RefuseState is { } refused)
        {
            throw new GitHubCliException(refused);
        }

        var states = new Dictionary<int, PullRequestState>();

        foreach (var number in numbers)
        {
            if (_goneFor.Contains(number))
            {
                continue;
            }

            states[number] = _statesFor.TryGetValue(number, out var stateFor) ? stateFor : State;
        }

        return states;
    }

    private static GitHubCliException Gone(int number) =>
        new($"GraphQL: Could not resolve to a PullRequest with the number of {number}. (repository.pullRequest)");

    public Task ReopenAsync(
        string repository,
        int number,
        CancellationToken cancellationToken = default)
    {
        Calls.Add("reopen");

        if (RefuseReopen is { } why)
        {
            throw new GitHubCliException(why);
        }

        Reopened = (repository, number);

        return Task.CompletedTask;
    }

    public async Task MergeAsync(
        string repository,
        int number,
        CancellationToken cancellationToken = default)
    {
        Calls.Add("merge");

        if (WhenMerging is { } hold)
        {
            await hold();
        }

        if (RefuseMerge is { } why)
        {
            throw new GitHubCliException(why);
        }

        // Recorded only once the merge has been allowed to happen, so a refusal does not leave
        // behind the look of a merge that never took place.
        Merged = (repository, number);
        State = PullRequestState.Merged;

        if (_statesFor.ContainsKey(number))
        {
            _statesFor[number] = PullRequestState.Merged;
        }
    }
}
