namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

/// <summary>How far a run got with posting its one review comment.</summary>
public enum ReviewCommentState
{
    /// <summary>The post is being made; a restart leaves it alone rather than posting twice.</summary>
    AboutToPost,

    /// <summary>The comment is on the pull request.</summary>
    Posted,

    /// <summary>The post was refused. It is never tried again.</summary>
    Failed,
}

/// <summary>
/// A run's one posted review comment, or the attempt at it.
/// </summary>
/// <remarks>
/// The record is the run's, not the pull request's: the ledger stays what the tool reads, and
/// nothing is read back from GitHub (#147).
/// </remarks>
public sealed record ReviewComment
{
    public ReviewCommentState State { get; init; }

    /// <summary>The first posted part's address, or null unless <see cref="State"/> is Posted.</summary>
    public string? Url { get; init; }

    /// <summary>The refusal in one sentence, or null unless <see cref="State"/> is Failed.</summary>
    public string? Failure { get; init; }

    public static ReviewComment AboutToPost { get; } = new() { State = ReviewCommentState.AboutToPost };

    public static ReviewComment Posted(string url) =>
        new() { State = ReviewCommentState.Posted, Url = url };

    public static ReviewComment Failed(string failure) =>
        new() { State = ReviewCommentState.Failed, Failure = failure };
}
