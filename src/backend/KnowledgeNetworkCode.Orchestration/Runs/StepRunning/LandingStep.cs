using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.Runs.StepRunning;

/// <summary>What landing a run amounted to.</summary>
public sealed record LandingResult
{
    public required bool Succeeded { get; init; }

    /// <summary>
    /// One sentence a person can read without opening anything. This is what the board shows.
    /// </summary>
    public required string Detail { get; init; }

    /// <summary>
    /// The run's pull request, when there is one: on success, and on a failure after it was found
    /// or opened.
    /// </summary>
    public int? PullRequestNumber { get; init; }

    public string? PullRequestUrl { get; init; }
}

/// <summary>
/// The <c>land</c> step: publishes what the other steps built.
/// </summary>
/// <remarks>
/// Always the last step, and the second of the two the tool performs itself. Whether to open a
/// pull request, what to put in it and when, are decisions made by code we wrote — the agent is
/// denied git and the GitHub CLI at launch, so it could not do any of this if it wanted to.
/// <para>
/// <b>It commits nothing of the run's own work.</b> <c>ADR-001-step-commits.md</c> is explicit that
/// <c>prepare</c> and <c>land</c> bracket the work rather than doing it, and that still holds. The
/// one commit this step writes carries no work at all: it removes the run's bookkeeping — the
/// readable record and the folder of the steps' own words — once the pull request carries the same
/// account (<c>ADR-007-step-words-live-in-files.md</c> §7).
/// </para>
/// <para>
/// A run that pushed a step had its pull request opened as a draft mid-run (#144), and this step
/// marks that one ready instead of opening a second. This step opens one itself only when no step
/// before Land pushed, or when every attempt to open the draft failed.
/// </para>
/// </remarks>
public interface ILandingStep
{
    Task<LandingResult> RunAsync(
        Run run, CancellationToken cancellationToken = default, string? card = null);
}

public sealed class LandingStep(
    IGitRunner git,
    IStepCommits commits,
    IRunRecordFile record,
    IPullRequestClient pullRequests,
    PullRequestWords pullRequestWords,
    IOptionsMonitor<RunOptions> runOptions,
    TimeProvider time,
    ILogger<LandingStep> logger,
    ILockedFilesGuard? lockedFiles = null) : ILandingStep
{
    public async Task<LandingResult> RunAsync(
        Run run, CancellationToken cancellationToken = default, string? card = null)
    {
        if (run.Directory is not { Length: > 0 } directory
            || run.Branch is not { Length: > 0 } branch
            || run.BaseBranch is not { Length: > 0 } baseBranch
            || run.BaseCommit is not { Length: > 0 } baseCommit)
        {
            return Failed("There is no branch to publish, because the working copy was never made.");
        }

        // A run that ended, or has not finished, must not open a pull request at all. Nothing above
        // this calls landing in those cases, and the guard is here anyway: this is the one step that
        // makes work public, so it states its own condition rather than trusting its caller to have.
        // Every step except the last, which is always landing itself.
        if (run.Steps.SkipLast(1).FirstOrDefault(step => !step.State.IsDone()) is { } unfinished)
        {
            return Failed(
                $"Nothing was published, because the {Name(unfinished.Name)} step {WhatHappened(unfinished.State)}. "
                + "The branch is on GitHub without a pull request.");
        }

        if (lockedFiles is not null)
        {
            IReadOnlyList<string> unallowed;

            try
            {
                unallowed = await lockedFiles.UnallowedAsync(
                    directory, run, card ?? run.CardTitle, cancellationToken);
            }
            catch (GitCommandException ex)
            {
                logger.LogWarning(ex, "Run {RunId} could not check its locked files before landing", run.Id);

                return Failed(
                    $"Whether the locked files differ from the version the person allowed could not be "
                    + $"checked, so nothing was published. {ex.Explanation}");
            }

            if (unallowed.Count > 0)
            {
                return Failed(
                    $"Nothing was published, because the locked files {FileListText.FilesNamed(unallowed)} "
                    + "differ from the version the person allowed. Retry Land to be asked about them.");
            }
        }

        var limit = runOptions.CurrentValue.LandLimit;

        using var timed = new CancellationTokenSource(TimeSpan.FromMinutes(limit), time);
        using var publishing = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timed.Token);

        var attempted = new AttemptedPullRequest(run.PullRequestNumber, run.PullRequestUrl);

        try
        {
            DiffSize size;

            try
            {
                // Asked of the working copy rather than inferred from what the agent said. What a run
                // changed cannot be read off an agent's output — whether a model edits through the
                // shell or through the file tools is the model's own habit — so the guard that stops
                // an empty pull request has to be a real question put to git.
                //
                // Measured from the merge base with the base branch, so a base merged into the branch
                // by a Resolve is not counted as this run's own change. Without a merge that base is
                // the commit the run started from, so nothing changes.
                var from = await MergeBaseAsync(directory, baseBranch, baseCommit, publishing.Token);

                size = await commits.MeasureAsync(directory, from, "HEAD", publishing.Token);
            }
            catch (GitCommandException ex)
            {
                logger.LogWarning(ex, "Run {RunId} could not be measured before landing", run.Id);

                return Failed(
                    $"What this run changed could not be worked out, so nothing was published. {ex.Explanation}");
            }

            if (size.IsNothing)
            {
                return await NothingToPublishAsync(run, publishing.Token);
            }

            try
            {
                await commits.PushOrThrowAsync(directory, branch, publishing.Token);
            }
            catch (GitCommandException ex)
            {
                logger.LogWarning(ex, "Run {RunId} could not push {Branch}", run.Id, branch);

                return Failed(
                    $"The branch could not be pushed to GitHub, so nothing was published. {ex.Explanation}");
            }

            // A draft the run opened while it was working is the pull request this run carries; a run
            // that pushed nothing, or whose every attempt to open one failed, asks for one now.
            return run.PullRequestNumber is { } draft
                ? await MarkReadyAsync(
                    run, directory, branch, size, draft, run.PullRequestUrl, publishing.Token,
                    cancellationToken, card)
                : await OpenAsync(
                    run, directory, branch, baseBranch, size, attempted, publishing.Token,
                    cancellationToken, card);
        }
        catch (OperationCanceledException) when (timed.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Run {RunId} ran out of time landing", run.Id);

            return Failed(
                $"Landing ran out of time after {RunOptions.AsMinutes(limit)}. Retry it to try again.")
                with
                {
                    PullRequestNumber = attempted.Number,
                    PullRequestUrl = attempted.Url,
                };
        }
    }

    /// <summary>
    /// The run ended with the code exactly as it started: there is nothing for anyone to review.
    /// </summary>
    /// <remarks>
    /// Not a failure. A run can legitimately end with the code exactly as it started — a change
    /// undone by the check step, or edits that cancel out — and calling that broken would be a
    /// lie. Saying nothing at all would be a quieter one: a board showing a finished run with no
    /// pull request and no reason is a board nobody can read. A draft opened mid-run (#144) is
    /// closed instead of left asking somebody to review nothing.
    /// </remarks>
    private async Task<LandingResult> NothingToPublishAsync(Run run, CancellationToken cancellationToken)
    {
        logger.LogInformation("Run {RunId} had nothing to publish", run.Id);

        if (run.PullRequestNumber is not { } number)
        {
            return new LandingResult
            {
                Succeeded = true,
                Detail =
                    "No pull request was opened, because the run ended with the code exactly as it "
                    + "started. There is nothing for anyone to review. The branch is on GitHub "
                    + "without a pull request.",
            };
        }

        try
        {
            await pullRequests.CloseAsync(run.Repository, number, cancellationToken);
        }
        catch (GitHubCliException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not close its draft pull request #{Number}", run.Id, number);

            return Failed(
                $"The run ended with the code exactly as it started, but its draft pull request "
                + $"#{number} could not be closed: {ex.Message}");
        }

        return new LandingResult
        {
            Succeeded = true,
            Detail =
                "The draft pull request was closed, because the run ended with the code exactly as "
                + "it started. There is nothing for anyone to review. The branch stays on GitHub "
                + "as the record.",
        };
    }

    /// <summary>
    /// The run's draft pull request, finished: the body one last time, then ready for review.
    /// </summary>
    /// <remarks>
    /// The draft already carries an account of the run, rebuilt after every step that wrote a
    /// commit (#144); this is that same body with the last steps in it. A body that could not be
    /// updated is said and carried on from, because the pull request exists and a body one step
    /// stale is not a reason to leave finished work marked as a draft.
    /// </remarks>
    private async Task<LandingResult> MarkReadyAsync(
        Run run,
        string directory,
        string branch,
        DiffSize size,
        int number,
        string? url,
        CancellationToken publishingToken,
        CancellationToken cancellationToken,
        string? card)
    {
        try
        {
            await pullRequests.UpdateBodyAsync(
                run.Repository,
                number,
                await pullRequestWords.BodyAsync(run, size, publishingToken, card),
                publishingToken);
        }
        catch (GitHubCliException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not update pull request #{Number}", run.Id, number);
        }

        try
        {
            await pullRequests.MarkReadyAsync(run.Repository, number, publishingToken);
        }
        catch (GitHubCliException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not mark pull request #{Number} ready", run.Id, number);

            // Deliberately says that the work is safe, for the reason opening's own refusal does:
            // the branch is on GitHub and the pull request exists, and only the last act is missing.
            // The number goes with it, so a draft adopted here is still linked and Discard can
            // close it (#194).
            return Failed(
                $"The branch {branch} is on GitHub and pull request #{number} carries the run's "
                + $"account, but it could not be marked ready for review: {ex.Message}")
                with
                {
                    PullRequestNumber = number,
                    PullRequestUrl = url,
                };
        }

        await ClearRecordAsync(run, directory, branch, number, cancellationToken);

        return new LandingResult
        {
            Succeeded = true,
            Detail = $"Pushed {branch} and marked pull request #{number} ready, carrying {size.Describe()}.",
            PullRequestNumber = number,
            PullRequestUrl = url,
        };
    }

    /// <summary>
    /// The run pushed no step, or every attempt to open its draft failed, so it holds none:
    /// landing asks for the pull request itself, exactly as it did before #144.
    /// </summary>
    private async Task<LandingResult> OpenAsync(
        Run run,
        string directory,
        string branch,
        string baseBranch,
        DiffSize size,
        AttemptedPullRequest attempted,
        CancellationToken publishingToken,
        CancellationToken cancellationToken,
        string? card)
    {
        // Find or open: a stop between creating the pull request and writing its number down must
        // not leave the retry opening a second one (#194).
        PullRequest? found;

        try
        {
            found = await pullRequests.FindOpenAsync(run.Repository, branch, publishingToken);
        }
        catch (GitHubCliException ex)
        {
            logger.LogWarning(ex, "Run {RunId} pushed {Branch} but could not look for an open pull request", run.Id, branch);

            return Failed(
                $"The branch {branch} is on GitHub, but its pull request could not be looked for, so "
                + $"nobody has been asked to review it: {ex.Message}");
        }

        // A draft the run opened but lost the number of is this run's pull request: put the last
        // account in and ask for review, rather than reporting an opening that never happened (#194).
        if (found is { } adopted)
        {
            attempted.Number = adopted.Number;
            attempted.Url = adopted.Url;

            return await MarkReadyAsync(
                run, directory, branch, size, adopted.Number, adopted.Url, publishingToken,
                cancellationToken, card);
        }

        PullRequest opened;

        try
        {
            opened = await pullRequests.OpenAsync(
                new NewPullRequest
                {
                    Repository = run.Repository,
                    Head = branch,
                    Base = baseBranch,
                    Title = PullRequestWords.Title(run),
                    Body = await pullRequestWords.BodyAsync(run, size, publishingToken, card),
                },
                publishingToken);
        }
        catch (GitHubCliException ex)
        {
            logger.LogWarning(ex, "Run {RunId} pushed {Branch} but could not open a pull request", run.Id, branch);

            // Deliberately says that the work is safe. On a board this failure and a failed push
            // would otherwise look the same, and they are not: here everything the run did is
            // already on GitHub and only the request to review it is missing.
            return Failed(
                $"The branch {branch} is on GitHub, but the pull request could not be opened, so "
                + $"nobody has been asked to review it: {ex.Message}");
        }

        attempted.Number = opened.Number;
        attempted.Url = opened.Url;

        // Only now, with the pull request open and already carrying the whole account of the run.
        await ClearRecordAsync(run, directory, branch, opened.Number, cancellationToken);

        return new LandingResult
        {
            Succeeded = true,
            Detail = $"Pushed {branch} and opened pull request #{opened.Number}, carrying {size.Describe()}.",
            PullRequestNumber = opened.Number,
            PullRequestUrl = opened.Url,
        };
    }

    /// <summary>
    /// Takes the run's own bookkeeping off the branch, now that the pull request carries the same
    /// account: the record page and the folder of step files, together.
    /// </summary>
    /// <remarks>
    /// <b>Last, and only once the pull request is open.</b> If the pull request cannot be opened,
    /// the run's account stays on the branch where somebody can still read it; if the removal
    /// cannot be pushed, the pull request already holds everything and what is left behind is
    /// harmless. Doing it the other way round would trade a readable failure for an unreadable one.
    /// <para>
    /// Because both are added partway along the branch and removed before the end, the pull
    /// request's overall diff shows nothing for either — they are in neither the branch's first
    /// state nor its last. That is the intended result rather than an accident of ordering.
    /// </para>
    /// <para>
    /// Nothing here can fail the landing. The work is public by the time this runs, and leftover
    /// bookkeeping is not a reason to tell anyone that a published run failed.
    /// </para>
    /// </remarks>
    private async Task ClearRecordAsync(
        Run run,
        string directory,
        string branch,
        int number,
        CancellationToken cancellationToken)
    {
        try
        {
            await record.RemoveAsync(run, directory, cancellationToken);
            RemoveStepFiles(run, directory);

            // Both paths, so the one commit says the page and the folder are gone and nothing else
            // moved. A missing path is only logged by the writer, never raised.
            //
            // Staged whether or not the folder is still on disk: what needs clearing is what the
            // branch carries, and the agent may have deleted the folder itself.
            var cleared = new List<string> { record.PathOf(run), StepFiles.FolderOf(run) };

            await commits.WriteAsync(
                new StepCommitRequest
                {
                    Directory = directory,
                    Subject = $"Remove the run record now that #{number} carries it",
                    Body =
                        "The run kept a readable account of itself on this branch while it was "
                        + "working. The pull request now carries the same account, so the file and "
                        + "the steps' own words are cleared away here and never reach the branch "
                        + "this merges into.",

                    StageEverything = false,
                    AlsoStage = cleared,
                    Trailers = StepTrailers.ForRunCommit(run),
                },
                cancellationToken);

            await commits.PushAsync(directory, branch, cancellationToken);
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(
                ex,
                "Run {RunId} opened pull request #{Number} but could not clear its record away",
                run.Id,
                number);
        }
    }

    /// <summary>
    /// Deletes the folder the steps' files were written into, if it is there.
    /// </summary>
    /// <remarks>
    /// <b>Never throws</b>, for the reason the record's own removal is quiet: the work is public by
    /// now, and a leftover bookkeeping folder is not a reason to say a published run failed. The
    /// folder is deliberately not in <c>.gitignore</c> (ADR-007 §7), so what the commit stages
    /// afterwards is the deletion of files the branch really carried.
    /// </remarks>
    private void RemoveStepFiles(Run run, string directory)
    {
        try
        {
            var folder = FolderPath(run, directory);

            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception ex) when (DiskErrors.Includes(ex))
        {
            logger.LogWarning(ex, "Run {RunId} could not clear its step files away", run.Id);
        }
    }

    private static string FolderPath(Run run, string directory) =>
        GitPaths.OnDisk(directory, StepFiles.FolderOf(run));

    /// <summary>
    /// The commit the branch and the base branch last shared, or the stored base commit when git
    /// cannot say — an older run, or a base branch the working copy never fetched.
    /// </summary>
    private async Task<string> MergeBaseAsync(
        string directory,
        string baseBranch,
        string baseCommit,
        CancellationToken cancellationToken)
    {
        var result = await git.TryRunAsync(
            directory,
            ["merge-base", "HEAD", $"origin/{baseBranch}"],
            cancellationToken: cancellationToken);

        return result.Succeeded && result.StandardOutput.Trim() is { Length: > 0 } found
            ? found
            : baseCommit;
    }

    /// <summary>
    /// The pull request a landing attempt has reached, so a limit that ends it can still carry the
    /// number a Discard needs to close.
    /// </summary>
    private sealed class AttemptedPullRequest(int? number = null, string? url = null)
    {
        public int? Number { get; set; } = number;

        public string? Url { get; set; } = url;
    }

    private static LandingResult Failed(string detail) => new() { Succeeded = false, Detail = detail };

    /// <summary>What happened to a step that is not done, as the end of a sentence about it.</summary>
    private static string WhatHappened(RunStepState state) => state switch
    {
        RunStepState.Failed => "failed",
        RunStepState.Interrupted => "was interrupted",
        RunStepState.Cancelled => "was cancelled",
        RunStepState.Waiting => "has not run",
        _ => "has not finished",
    };

    private static string Name(string step) => step.ToLowerInvariant();
}
