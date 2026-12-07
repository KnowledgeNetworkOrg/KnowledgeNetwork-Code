using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Settings;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;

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
    /// Returns the missing-branch sentence when the move was refused for it, otherwise null.
    /// </summary>
    /// <remarks>
    /// <b>Never throws.</b> See the implementation for why that is a rule rather than laziness.
    /// </remarks>
    Task<string?> ReportAsync(Run run, RunMoment moment, CancellationToken cancellationToken = default);
}

/// <summary>
/// Turns a moment in a run into a move on somebody's board — or into nothing, which is the default.
/// The started moment also claims the card for the person running the tool.
/// </summary>
public sealed class RunStatusReporter(
    IBoardStatusWriter board,
    CardBoards cards,
    ListedBoards boards,
    IRunEventHub events,
    ICardClaim claim,
    ILogger<RunStatusReporter> logger) : IRunStatusReporter
{
    public async Task<string?> ReportAsync(
        Run run,
        RunMoment moment,
        CancellationToken cancellationToken = default)
    {
        // A run can be started against something that is not on the board at all, in which case
        // there is no card to move and nothing has gone wrong.
        if (run.ItemId is not { Length: > 0 } itemId)
        {
            return null;
        }

        if (moment == RunMoment.Started && run.CardNumber is { } cardNumber)
        {
            // Its own try, so a claim that cannot be made never stops the card from moving.
            try
            {
                if (await claim.ClaimAsync(run.Repository, cardNumber, cancellationToken) is { } sentence)
                {
                    logger.LogWarning(
                        "Run {RunId}'s card {Repository} #{Number} was not claimed: {Sentence}",
                        run.Id, run.Repository, cardNumber, sentence);

                    Tell(run, sentence);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "Run {RunId}'s card {Repository} #{Number} could not be claimed. The run is unaffected.",
                    run.Id, run.Repository, cardNumber);
            }
        }

        // Asked before GitHub is, so a moment nobody mapped costs nothing. A refusing project's
        // mapping is unknown, so its card is still looked for.
        if (!boards.AnyRefusing
            && !boards.All.Any(entry => Column(entry.StatusMapping, moment) is { Length: > 0 }))
        {
            return null;
        }

        string? status = null;

        try
        {
            if (await cards.OfAsync(itemId, cancellationToken) is not { } card)
            {
                return null;
            }

            if (boards.RefusalFor(card.Owner, card.Number) is { } refusal)
            {
                logger.LogInformation(
                    "Run {RunId}'s card is on {Owner} #{Number}, whose picked branch is missing, so it was not moved.",
                    run.Id, card.Owner, card.Number);

                Tell(run, refusal);

                return refusal;
            }

            if (boards.Find(card.Owner, card.Number) is not { } listed)
            {
                logger.LogInformation(
                    "Run {RunId}'s card is on {Owner} #{Number}, which is not a listed board, so it was left alone.",
                    run.Id, card.Owner, card.Number);

                return null;
            }

            if (Column(listed.StatusMapping, moment) is not { Length: > 0 } column)
            {
                return null;
            }

            status = column;

            await board.MoveAsync(itemId, status, cancellationToken, card.ProjectId);

            return null;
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

            return null;
        }
    }

    /// <summary>
    /// Says the refusal on the run's feed, on its current step or its last one when it has none,
    /// the way a step's trouble is said. A feed that cannot take it costs only the feed's line: the
    /// sentence is still given back, so a merge still carries it as its notice.
    /// </summary>
    private void Tell(Run run, string sentence)
    {
        if (run.Steps.Count == 0)
        {
            return;
        }

        var position = run.CurrentPosition ?? run.Steps.Count - 1;

        try
        {
            events.Publish(run.Id, position, run.Steps[position].Name, new AgentTrouble(sentence));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Run {RunId}'s feed could not be told its card was not moved.", run.Id);
        }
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
