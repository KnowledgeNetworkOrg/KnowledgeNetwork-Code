using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Settings;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Runs.LiveUpdates;

/// <summary>
/// The moments in a run that a project board might want to hear about.
/// </summary>
/// <remarks>
/// Four, and deliberately not one per step. These are not the run's steps — a run's steps are facts
/// about a machine and belong on the run board. These are the moments that change what a
/// <em>person</em> would say about the card: somebody is working on this, this is ready to look at,
/// this is done, this went wrong. A teammate reading the project board cares about those and about
/// nothing else here.
/// <para>
/// <see cref="PullRequestMerged"/> is the one moment the tool writes as a consequence of a person's
/// choice rather than of its own progress: they pressed Merge, so the card is done. It stays a
/// mapping with no default like the rest, because the column a board calls that is the board
/// owner's word, never this code's. Merging also closes the linked issue, so a project whose own
/// automation moves the card needs nothing set here and leaves it unset.
/// </para>
/// </remarks>
public enum RunMoment
{
    Started,
    PullRequestOpened,
    PullRequestMerged,
    Failed,
}

/// <summary>Tells the project board what a run is doing, if the settings say to.</summary>
public interface IRunStatusReporter
{
    /// <summary>
    /// Moves the run's card, if this moment is mapped to a column and the run has a card at all.
    /// </summary>
    /// <remarks>
    /// <b>Never throws.</b> See the implementation for why that is a rule rather than laziness.
    /// </remarks>
    Task ReportAsync(Run run, RunMoment moment, CancellationToken cancellationToken = default);
}

/// <summary>
/// Turns a moment in a run into a move on somebody's board — or into nothing, which is the default.
/// </summary>
public sealed class RunStatusReporter(
    IBoardStatusWriter board,
    IGitHubBoardClient boardClient,
    ListedBoards boards,
    ILogger<RunStatusReporter> logger) : IRunStatusReporter
{
    /// <summary>
    /// The owner and number of each project met, by node id. A project never changes owner or
    /// number, so only a successful read is kept.
    /// </summary>
    private readonly ConcurrentDictionary<string, ProjectLocation> _locations = new();

    public async Task ReportAsync(
        Run run,
        RunMoment moment,
        CancellationToken cancellationToken = default)
    {
        // A run can be started against something that is not on the board at all, in which case
        // there is no card to move and nothing has gone wrong.
        if (run.ItemId is not { Length: > 0 } itemId)
        {
            return;
        }

        // Asked before GitHub is, so a moment nobody mapped costs nothing.
        if (!boards.All.Any(entry => Column(entry.StatusMapping, moment) is { Length: > 0 }))
        {
            return;
        }

        string? status = null;

        try
        {
            if (await board.ProjectOfAsync(itemId, cancellationToken) is not { } projectId)
            {
                return;
            }

            var location = await LocationOfAsync(projectId, cancellationToken);

            if (boards.Find(location.Owner, location.Number) is not { } listed)
            {
                logger.LogInformation(
                    "Run {RunId}'s card is on {Owner} #{Number}, which is not a listed board, so it was left alone.",
                    run.Id, location.Owner, location.Number);

                return;
            }

            if (Column(listed.StatusMapping, moment) is not { Length: > 0 } column)
            {
                return;
            }

            status = column;

            await board.MoveAsync(itemId, status, cancellationToken, projectId);
        }
        catch (Exception ex)
        {
            // Caught broadly on purpose, and this is the rule the whole class exists to keep:
            // GitHub owns what needs doing, this tool owns the running of it, and they never write
            // the same field. A run that failed because a card would not move would be task state
            // deciding run state — precisely the coupling this design is built to avoid. The work
            // is done, committed and pushed either way; only the label on the card is missing, and
            // a person can drag that.
            logger.LogWarning(
                ex,
                "Run {RunId} could not move its card to {Status}. The run is unaffected.",
                run.Id, status ?? "a column");
        }
    }

    private async Task<ProjectLocation> LocationOfAsync(string projectId, CancellationToken cancellationToken)
    {
        if (_locations.TryGetValue(projectId, out var known))
        {
            return known;
        }

        return _locations[projectId] = await boardClient.ResolveProjectAsync(projectId, cancellationToken);
    }

    private static string? Column(StatusMappingOptions mapping, RunMoment moment) => moment switch
    {
        RunMoment.Started => mapping.RunStarted,
        RunMoment.PullRequestOpened => mapping.PullRequestOpened,
        RunMoment.PullRequestMerged => mapping.PullRequestMerged,
        RunMoment.Failed => mapping.RunFailed,
        _ => null,
    };
}
