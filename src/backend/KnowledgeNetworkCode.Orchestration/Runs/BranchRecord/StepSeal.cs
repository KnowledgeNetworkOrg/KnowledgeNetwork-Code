using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;

/// <summary>
/// Writes the commit that seals a step, and pushes it.
/// </summary>
/// <remarks>
/// A step ends with the same moves wherever it ran: the record is rebuilt, the words file is put
/// beside it, and the commit carries the step's trailers. Keeping that shape in one class means the
/// subject's wording and the order of the staged paths cannot drift apart from commit to commit.
/// </remarks>
public sealed class StepSeal(
    IStepCommits commits,
    IRunRecordFile record,
    ILogger<StepSeal> logger)
{
    /// <summary>
    /// The card as a subject names it: <c>#31 — The agent steps</c>, or <c>card</c>.
    /// </summary>
    /// <remarks>
    /// Shared with the commits that are no step's ending, so a retry's "left behind" commit and a
    /// judge's commit apart name the card the way a step's own subject does.
    /// </remarks>
    public static string CardWords(Run run)
    {
        var card = run.CardNumber is { } number ? $"#{number}" : "card";
        var title = run.CardTitle.Length > 0 ? $" — {run.CardTitle}" : "";

        return $"{card}{title}";
    }

    /// <summary>Writes the commit and lets a git refusal through to the caller.</summary>
    /// <remarks>
    /// The retry's left-behind commit and a person's answer need to know a commit did not happen;
    /// each has its own rule for what that means.
    /// </remarks>
    /// <exception cref="GitCommandException">git could not commit.</exception>
    public Task<string> CommitOrThrowAsync(StepSealRequest request, CancellationToken token) =>
        commits.WriteAsync(Ask(request), token);

    /// <summary>Writes the commit, or logs a git refusal and answers null.</summary>
    /// <remarks>
    /// The step endings that can carry on without their commit use this: the step happened, and
    /// only the record of it failed.
    /// </remarks>
    public async Task<string?> CommitAsync(StepSealRequest request, CancellationToken token)
    {
        try
        {
            return await CommitOrThrowAsync(request, token);
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(
                ex, "Run {RunId} could not commit its {Step} step", request.Run.Id, request.Step.Name.ToLowerInvariant());

            return null;
        }
    }

    /// <summary>Pushes the run's branch when it has one, and does nothing otherwise.</summary>
    /// <remarks>A push that fails is logged inside <see cref="IStepCommits.PushAsync"/> and changes nothing.</remarks>
    public Task PushAsync(Run run, string directory, CancellationToken token) =>
        run.Branch is { Length: > 0 } branch
            ? commits.PushAsync(directory, branch, token)
            : Task.CompletedTask;

    private StepCommitRequest Ask(StepSealRequest request)
    {
        var alsoStage = new List<string>();

        if (request.WithRecord)
        {
            alsoStage.Add(record.PathOf(request.Run));
        }

        if (request.WordsFile is { Length: > 0 } words)
        {
            alsoStage.Add(words);
        }

        alsoStage.AddRange(request.AlsoStage);

        return new StepCommitRequest
        {
            Directory = request.Directory,
            Subject = $"{request.Verb} {CardWords(request.Run)}{request.Ending}",
            Body = request.Body,
            StageEverything = request.StageEverything,
            AlsoStage = alsoStage,
            Trailers = StepTrailers.For(
                request.Run,
                request.Step.Name.ToLowerInvariant(),
                request.Step.Id,
                request.Position,
                request.StepBase,
                request.Outcome,
                request.Agent,
                request.Session,
                request.Attempt,
                request.Attempt is { } attempt ? StepTrailers.CauseOf(attempt) : null,
                request.Held,
                request.Spending),
        };
    }
}

/// <summary>What one step's seal should say, named field by field so a caller sets only what it means.</summary>
public sealed record StepSealRequest
{
    public required Run Run { get; init; }

    public required RunStep Step { get; init; }

    public required int Position { get; init; }

    public required string StepBase { get; init; }

    public required string Directory { get; init; }

    /// <summary>The first word of the subject, before the card's words.</summary>
    public required string Verb { get; init; }

    public required StepOutcome Outcome { get; init; }

    public bool StageEverything { get; init; }

    /// <summary>Whether the run's own record rides in the commit. False for a commit apart.</summary>
    public bool WithRecord { get; init; } = true;

    /// <summary>The step's words file, or null when this commit seals no words.</summary>
    public string? WordsFile { get; init; }

    public IReadOnlyList<string> AlsoStage { get; init; } = [];

    public string Body { get; init; } = "";

    /// <summary>Text after the card's words, such as a retry's attempt number.</summary>
    public string Ending { get; init; } = "";

    public string? Agent { get; init; }

    public string? Session { get; init; }

    /// <summary>The attempt this commit ends, or null for a commit that is no attempt's record.</summary>
    public int? Attempt { get; init; }

    public IReadOnlyList<string> Held { get; init; } = [];

    /// <summary>What the attempt spent, or null for a commit that reports none.</summary>
    public StepSpending? Spending { get; init; }
}
