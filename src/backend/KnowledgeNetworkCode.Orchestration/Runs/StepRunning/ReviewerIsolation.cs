using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.StepRunning;

/// <summary>
/// Keeps a reviewer from reading its partner's words in the working copy while it runs (ADR-013 §5).
/// </summary>
/// <remarks>
/// The partner's words file is moved out of the working copy, and the run's record file is rebuilt
/// without the partner's ending, until the reviewer has ended. Both come back before the reviewer's
/// own commit is written, so no commit records either as removed or changed, and the check for files
/// a reader left behind never sees them. A stop that kills the tool leaves both as they were
/// moved, which <see cref="RestoreAsync"/> puts back from the branch's last commit.
/// </remarks>
public sealed class ReviewerIsolation : IAsyncDisposable
{
    /// <summary>
    /// One gate per run, held while the record page is deleted, rebuilt or put back, because both
    /// reviewers of a round may set themselves apart at the same time.
    /// </summary>
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Run _run;
    private readonly string _directory;
    private readonly string _wordsPath;
    private readonly string _words;
    private readonly string? _aside;
    private readonly IRunRecordFile _record;
    private readonly IStepCommits? _commits;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate;

    private ReviewerIsolation(
        Run run,
        string directory,
        string wordsPath,
        string words,
        string? aside,
        IRunRecordFile record,
        IStepCommits? commits,
        ILogger logger,
        SemaphoreSlim gate)
    {
        _run = run;
        _directory = directory;
        _wordsPath = wordsPath;
        _words = words;
        _aside = aside;
        _record = record;
        _commits = commits;
        _logger = logger;
        _gate = gate;
    }

    /// <summary>
    /// A Review's partner once it has ended, or null for any other step and for a Review whose
    /// partner has not run yet, which has no words to keep from it.
    /// </summary>
    public static (int Position, RunStep Step)? EndedPartnerOf(Run run, int position) =>
        PartnerOf(run, position) is { } partner
        && partner.Step.State is not (RunStepState.Waiting or RunStepState.Running)
            ? partner
            : null;

    private static (int Position, RunStep Step)? PartnerOf(Run run, int position)
    {
        if (run.Steps[position].Kind != RunStepKind.Review
            || LoopRules.PartnerOf(run, position) is not { } at)
        {
            return null;
        }

        return (at, run.Steps[at]);
    }

    /// <summary>
    /// Sets the step apart from its partner, or returns null when it has none to set apart from.
    /// </summary>
    /// <exception cref="IOException">The partner's words could not be moved out of the working copy.</exception>
    public static async Task<ReviewerIsolation?> BeginAsync(
        Run run,
        int position,
        string directory,
        IRunRecordFile record,
        ILogger logger,
        CancellationToken cancellationToken,
        IStepCommits? commits = null)
    {
        if (PartnerOf(run, position) is not { } partner)
        {
            return null;
        }

        var gate = Gates.GetOrAdd(run.Id, _ => new SemaphoreSlim(1, 1));

        await gate.WaitAsync(cancellationToken);

        try
        {
            var wordsPath = StepFiles.PathOf(run, partner.Step.Id, partner.Step);
            var words = GitPaths.OnDisk(directory, wordsPath);

            // A partner still waiting has not run. One still running has words to keep only when a
            // retry left them in the working copy, which is when both reviewers run again.
            if (partner.Step.State == RunStepState.Waiting
                || (partner.Step.State == RunStepState.Running && !File.Exists(words)))
            {
                return null;
            }

            string? aside = null;

            // Deleted before the rebuild, and before anything is moved, because the rebuild swallows disk
            // errors: a write that fails then leaves no page rather than the old one with the partner's
            // ending, and a delete that fails stops the review with nothing moved.
            var page = GitPaths.OnDisk(directory, RunRecordFile.RelativePathOf(run));

            if (File.Exists(page))
            {
                File.Delete(page);
            }

            if (File.Exists(words))
            {
                // Outside the working copy, so the file is neither in the reviewer's reach nor a change
                // in what git sees.
                aside = Path.Combine(Path.GetTempPath(), $"kn-aside-{Guid.NewGuid():N}.md");

                File.Move(words, aside);
            }

            try
            {
                await record.WriteAsync(run.Unended(partner.Position), directory, cancellationToken);
            }
            catch when (aside is not null)
            {
                // A cancel landing between the move and the rebuild leaves no isolation to put it back.
                // Best effort, so the first failure is the one reported; a later Retry or cancel commit
                // restores the file from the branch's last commit if this move fails too.
                try
                {
                    File.Move(aside, words, overwrite: true);
                }
                catch (Exception ex) when (DiskErrors.Includes(ex))
                {
                    logger.LogWarning(ex, "Run {RunId} could not put its partner's words back at {File}", run.Id, words);
                }

                throw;
            }

            return new ReviewerIsolation(run, directory, wordsPath, words, aside, record, commits, logger, gate);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Puts the partner's words file back and rebuilds the record from the run as it stands.
    /// </summary>
    /// <remarks>
    /// <b>Never throws</b>, so it is safe on every way out of a step, a cancel included.
    /// </remarks>
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync(CancellationToken.None);

        try
        {
            if (_aside is not null)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(_words)!);

                    File.Move(_aside, _words, overwrite: true);
                }
                catch (Exception ex) when (DiskErrors.Includes(ex))
                {
                    _logger.LogWarning(
                        ex, "Run {RunId} could not put its partner's words back at {File}", _run.Id, _words);

                    await RestoreWordsFromHeadAsync();
                }
            }

            await _record.WriteAsync(_run, _directory, CancellationToken.None);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Takes the partner's words from the branch's last commit when the moved copy could not come
    /// back, so the reviewer's commit still does not record the file as removed.
    /// </summary>
    private async Task RestoreWordsFromHeadAsync()
    {
        if (_commits is null)
        {
            return;
        }

        try
        {
            await _commits.RestoreFilesAsync(
                _directory, await _commits.HeadAsync(_directory, CancellationToken.None), [_wordsPath], CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex, "Run {RunId} could not restore its partner's words at {File} from its last commit", _run.Id, _words);
        }
    }

    /// <summary>
    /// Puts back, from the branch's last commit, the partner's words file when it is missing from the
    /// working copy, and the record file, for a Review whose partner has ended.
    /// </summary>
    /// <remarks>
    /// For a step an ended attempt left with the partner's words still moved aside and the record still
    /// the rebuilt one, so what is committed of the attempt holds neither change. Git refusing a file
    /// is not a failure, as <see cref="IStepCommits.RestoreFilesAsync"/> says.
    /// </remarks>
    public static async Task RestoreAsync(
        Run run,
        int position,
        string directory,
        IStepCommits commits,
        CancellationToken cancellationToken)
    {
        if (EndedPartnerOf(run, position) is not { } partner)
        {
            return;
        }

        var words = StepFiles.PathOf(run, partner.Step.Id, partner.Step);
        var paths = new List<string> { RunRecordFile.RelativePathOf(run) };

        if (!File.Exists(GitPaths.OnDisk(directory, words)))
        {
            paths.Add(words);
        }

        await commits.RestoreFilesAsync(
            directory, await commits.HeadAsync(directory, cancellationToken), paths, cancellationToken);
    }
}
