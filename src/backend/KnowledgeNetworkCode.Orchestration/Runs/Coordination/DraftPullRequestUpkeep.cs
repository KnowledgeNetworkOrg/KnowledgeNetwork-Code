using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>Keeps each run's draft pull request in step with its steps.</summary>
public sealed class DraftPullRequestUpkeep(
    IRunStore runs,
    ITaskBriefBuilder briefs,
    IStepCommits commits,
    IPullRequestClient pullRequests,
    PullRequestWords pullRequestWords,
    ILogger<DraftPullRequestUpkeep> logger)
{
    /// <summary>
    /// Keeps the run's draft pull request in step with the run: opens it once a step after Prepare
    /// has pushed a commit, and rebuilds its description while it is open.
    /// </summary>
    /// <remarks>
    /// Every run opens a draft, not only one with a review or approve step. A run that stops before
    /// anything is pushed opens none, because GitHub opens no pull request for a branch with no
    /// commits. Nothing here can fail the run: a GitHub that refused is tried again after the next
    /// step, and landing opens the pull request itself if the draft never made it.
    /// </remarks>
    internal async Task KeepPullRequestCurrentAsync(
        string runId, int position, CancellationToken token, string? card = null)
    {
        if (runs.Find(runId) is not { } run)
        {
            return;
        }

        if (run.PullRequestNumber is { } number)
        {
            await RefreshDescriptionAsync(run, number, token, card);

            return;
        }

        if (!HasPushedAStep(run, position) || OutsideCardApproval.NewestAnswerIsDrop(run))
        {
            return;
        }

        await OpenDraftAsync(run, token, card);
    }

    /// <summary>
    /// Whether a step after Prepare, at or before the position, recorded a commit.
    /// </summary>
    /// <remarks>
    /// The commit, not the position, decides: the walk also calls here when it reaches a pause, and
    /// an outside-card question sits at position 1 before anything is pushed.
    /// </remarks>
    internal static bool HasPushedAStep(Run run, int position) =>
        run.Steps.Take(position + 1).Skip(1).Any(step => step.Commit is { Length: > 0 });

    /// <summary>
    /// Opens the run's draft for an ending that has just pushed a commit, before the ending is
    /// stored, so a run whose first pushed step ends is still seen elsewhere.
    /// </summary>
    internal async Task OpenDraftAtEndingAsync(string runId, CancellationToken token)
    {
        if (runs.Find(runId) is not { PullRequestNumber: null } run)
        {
            return;
        }

        await OpenDraftAsync(run, token, card: null);
    }

    /// <summary>
    /// Rebuilds the description of an interrupted run the next time the tool starts, when it still
    /// holds a draft.
    /// </summary>
    /// <remarks>
    /// A tool that is stopping writes nothing to GitHub, so the word <c>interrupted</c> is written
    /// here instead. The run is read again first: a retry may already have rebuilt it.
    /// </remarks>
    internal async Task RebuildIfInterruptedAsync(string runId, CancellationToken token)
    {
        if (runs.Find(runId) is not { PullRequestNumber: { } number } run
            || RunBlockState.Of(run) != "interrupted")
        {
            return;
        }

        await RefreshDescriptionAsync(run, number, token);
    }

    /// <summary>
    /// Opens the run's pull request as a draft, pointing at the branch a step after Prepare has
    /// pushed.
    /// </summary>
    /// <remarks>
    /// Stored on the run the moment it exists, so the board shows it while the run is under way.
    /// A draft that could not be opened is logged rather than failed: the run's own step
    /// succeeded, and the next step tries again.
    /// </remarks>
    private async Task OpenDraftAsync(Run run, CancellationToken token, string? card)
    {
        if (run is not
            {
                Directory: { Length: > 0 } directory,
                Branch: { Length: > 0 } branch,
                BaseBranch: { Length: > 0 } baseBranch,
                BaseCommit: { Length: > 0 } baseCommit,
            })
        {
            return;
        }

        try
        {
            card ??= await CardTextAsync(run, token);

            // Find or open: a stop between creating the pull request and writing its number down
            // must not leave the retry opening a second one (#194).
            if (await pullRequests.FindOpenAsync(run.Repository, branch, token) is { } adopted)
            {
                // Saved before anything else is asked of GitHub, so a body that could not be
                // updated, or a stop in between, still leaves the run holding the draft and able
                // to close it.
                Holding(run.Id, adopted);

                // It keeps whatever body it was opened with until this; this is the run's account
                // of itself as it stands.
                await RefreshDescriptionAsync(runs.Find(run.Id) ?? run, adopted.Number, token, card);

                return;
            }

            var size = await commits.MeasureAsync(directory, baseCommit, "HEAD", token);

            var opened = await pullRequests.OpenAsync(
                new NewPullRequest
                {
                    Repository = run.Repository,
                    Head = branch,
                    Base = baseBranch,
                    Title = PullRequestWords.Title(run),
                    Body = await pullRequestWords.BodyAsync(run, size, token, card),
                    Draft = true,
                },
                token);

            logger.LogInformation("Run {RunId} opened draft pull request #{Number}", run.Id, opened.Number);

            Holding(run.Id, opened);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The tool is stopping. Nothing is owed to GitHub from here.
        }
        catch (Exception ex)
        {
            // Broad on purpose: this runs between two of the run's own steps, and a run must never
            // stall because the draft could not be opened. The step that just finished is already
            // recorded, and the next step tries again.
            logger.LogWarning(ex, "Run {RunId} could not open its draft pull request", run.Id);
        }
    }

    /// <summary>
    /// The card's full text for a rebuild the walk did not start, or null when it cannot be read.
    /// </summary>
    /// <remarks>
    /// The locked-file rules read the card's words: a file the card names is not waiting for the
    /// person. A rebuild handed only the title would list such a file as waiting, while Land,
    /// which has the whole card, holds nothing — the draft and the gate would disagree. So a
    /// rebuild that arrives without the text (after an answer, a retry or a stop) reads the card
    /// itself. An unreadable card is logged and leaves the title to stand in, as before.
    /// </remarks>
    private async Task<string?> CardTextAsync(Run run, CancellationToken token)
    {
        try
        {
            return (await briefs.BuildAsync(run, token)).CardText;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not read its card for the pull request description", run.Id);

            return null;
        }
    }

    /// <summary>Saves the pull request a run now holds.</summary>
    private void Holding(string runId, PullRequest pullRequest) =>
        runs.Update(runId, current => current with
        {
            PullRequestNumber = pullRequest.Number,
            PullRequestUrl = pullRequest.Url,
        });

    /// <summary>
    /// Rebuilds the description of the run's draft pull request, out of the run's facts and its
    /// files as they stand.
    /// </summary>
    /// <remarks>
    /// The description is the account of the run so far, so it is rebuilt after every step that
    /// wrote a commit rather than only at the end (#144): at an approval gate the person reads
    /// the plan and the reviews as they stand. A read or a write that failed is logged and the
    /// step's own work is untouched — the next step rebuilds it again.
    /// </remarks>
    internal async Task RefreshDescriptionAsync(
        Run run, int number, CancellationToken token, string? card = null)
    {
        if (run is not { Directory: { Length: > 0 } directory, BaseCommit: { Length: > 0 } baseCommit })
        {
            return;
        }

        try
        {
            card ??= await CardTextAsync(run, token);

            var size = await commits.MeasureAsync(directory, baseCommit, "HEAD", token);
            var body = await pullRequestWords.BodyAsync(run, size, token, card);

            await pullRequests.UpdateBodyAsync(run.Repository, number, body, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The tool is stopping. Nothing is owed to GitHub from here.
        }
        catch (Exception ex)
        {
            // Broad for the same reason opening the draft is: a step that succeeded is never
            // undone by a description that could not be rebuilt, and the next step rebuilds it.
            logger.LogWarning(ex, "Run {RunId} could not rebuild its pull request description", run.Id);
        }
    }

    /// <summary>
    /// Closes the draft a run opened, when a <see cref="StepEvent.Fail"/> ends it before landing;
    /// any other ending leaves the draft open and says so in the step's own sentence.
    /// </summary>
    /// <remarks>
    /// A run that failed would otherwise leave a pull request nobody will finish asking to be
    /// reviewed (#144). An ending at landing is the one exception: the draft is where the run's work
    /// is visible from, and landing's own sentence already says what is and is not published, so it is
    /// left for the person to look at. An interrupt or an allowance ending leaves the draft open for a
    /// retry to pick up where it was (#197).
    /// </remarks>
    /// <returns>The detail to record, with a sentence about the draft when there was one.</returns>
    internal async Task<string> CloseDraftIfAnyAsync(string runId, int position, string detail, StepEvent @event, CancellationToken token)
    {
        if (runs.Find(runId) is not { } run || position >= run.Steps.Count - 1)
        {
            return detail;
        }

        if (@event != StepEvent.Fail)
        {
            return run.PullRequestNumber is not null
                ? $"{detail} Its draft pull request was left open."
                : detail;
        }

        return await CloseDraftAsync(run, detail, token);
    }

    /// <summary>
    /// Whether a run cancelled at this position may have opened a pull request it never wrote
    /// down: it holds no number, and a step before it has pushed, or its Land has run before.
    /// </summary>
    /// <remarks>
    /// Opening a pull request is "find or open" (#194), so a retry or the next step adopts one whose
    /// number was lost when gh failed after GitHub had made it. A cancel ends the run instead, so it
    /// looks for itself: a step before it has pushed, so a draft was tried, or its Land has run
    /// before.
    /// </remarks>
    internal static bool MayHoldUnrecordedPullRequest(Run run, int position) =>
        run.PullRequestNumber is null
        && (HasPushedAStep(run, position - 1) || run.Steps[^1].Attempt > 1);

    /// <summary>
    /// Closes the pull request of a cancelled run, looking for it by the run's branch when the run
    /// holds no number, and says so after the sentence given.
    /// </summary>
    /// <remarks>
    /// A resumed Land waits and may be cancelled (#270), and so may a Resolve its trial put in front
    /// of it. The Land that failed may have opened its pull request without writing the number
    /// down; a retry that went on would have adopted it, so the cancel looks for it rather than
    /// leaving it open. Found, it is saved on the run as a retry would have saved it. A lookup that
    /// fails is said in words and the cancel goes on: it never refuses.
    /// </remarks>
    internal async Task<string> CloseUnrecordedAsync(Run run, string detail, CancellationToken token)
    {
        if (run.Branch is not { Length: > 0 } branch)
        {
            return detail;
        }

        if (token.IsCancellationRequested)
        {
            return $"{detail} Whether its branch has an open pull request could not be checked.";
        }

        try
        {
            if (await pullRequests.FindOpenAsync(run.Repository, branch, token) is not { } found)
            {
                return detail;
            }

            Holding(run.Id, found);

            // Found rather than opened as a draft: at Land it was opened ready.
            return await CloseDraftAsync(runs.Find(run.Id) ?? run, detail, token, "pull request");
        }
        catch (Exception ex)
        {
            // Broad on purpose, as for the close itself: the cancel is recorded whatever GitHub says.
            logger.LogWarning(ex, "Run {RunId} could not look for a pull request on its branch", run.Id);

            return $"{detail} Whether its branch has an open pull request could not be checked.";
        }
    }

    /// <summary>
    /// Closes the run's draft pull request, when it has one, and says so after the sentence given.
    /// </summary>
    /// <remarks>
    /// Shared by a failure and a cancel. Either may have opened the draft first when its ending
    /// wrote a commit, and a draft left open would be one nobody will finish asking to be reviewed.
    /// </remarks>
    internal async Task<string> CloseDraftAsync(Run run, string detail, CancellationToken token, string what = "draft pull request")
    {
        if (run.PullRequestNumber is not { } number)
        {
            return detail;
        }

        // The tool is stopping, so a close attempted here could only be cancelled on the way to
        // GitHub and recorded as a close that failed. Saying the draft was left open is the truth
        // — and it is what a restart says too: EndInterruptedRunsAsync leaves drafts where they are.
        if (token.IsCancellationRequested)
        {
            return $"{detail} Its draft pull request was left open.";
        }

        try
        {
            await pullRequests.CloseAsync(run.Repository, number, token);
        }
        catch (Exception ex)
        {
            // Broad on purpose: this runs on the way to recording a failure or a cancel, and either
            // must be recorded whatever the draft does. A close that did not happen is said in words.
            logger.LogWarning(ex, "Run {RunId} could not close its draft pull request #{Number}", run.Id, number);

            return $"{detail} Its draft pull request could not be closed.";
        }

        return $"{detail} The draft pull request was closed.";
    }
}
