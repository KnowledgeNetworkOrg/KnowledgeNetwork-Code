using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>What the newest answered outside-card concern says about a card's current version.</summary>
public enum OutsideCardApprovalResult
{
    /// <summary>The newest answer is Allow, for exactly this version.</summary>
    Allowed,

    /// <summary>The newest answer is Drop, for exactly this version.</summary>
    Dropped,

    /// <summary>The newest answer is Allow, but for another version.</summary>
    EditedSinceAllowed,

    /// <summary>No answer, or a Drop for another version.</summary>
    NotAskedYet,
}

/// <summary>
/// Whether a person has allowed the exact text of a card written by someone outside the repository.
/// </summary>
/// <remarks>
/// An outside writer can edit their issue after the owner has looked at it, so the approval is pinned
/// to the version the tool asked about. Comments are never part of it: they never reach an agent.
/// </remarks>
public static class OutsideCardApproval
{
    private const string WithheldTitle = "(withheld)";

    private const string WithheldBody =
        "(This card was written by someone outside the repository, and its text changed after the person allowed it, so it is not shown.)";

    /// <summary>The newest answered outside-card concern, by step position, decides.</summary>
    public static OutsideCardApprovalResult Of(Run run, string cardVersion)
    {
        PauseConcern? newest = null;

        foreach (var step in run.Steps)
        {
            foreach (var concern in step.Concerns ?? [])
            {
                if (concern is { Kind: PauseConcernKind.OutsideCard, Answer: not null })
                {
                    newest = concern;
                }
            }
        }

        if (newest is null)
        {
            return OutsideCardApprovalResult.NotAskedYet;
        }

        var same = string.Equals(newest.CardVersion, cardVersion, StringComparison.Ordinal);

        return newest.Answer switch
        {
            DecideAnswer.Allow when same => OutsideCardApprovalResult.Allowed,
            DecideAnswer.Allow => OutsideCardApprovalResult.EditedSinceAllowed,
            DecideAnswer.Drop when same => OutsideCardApprovalResult.Dropped,
            _ => OutsideCardApprovalResult.NotAskedYet,
        };
    }

    /// <summary>Whether the newest answered outside-card concern, by step position, is a Drop.</summary>
    public static bool NewestAnswerIsDrop(Run run)
    {
        PauseConcern? newest = null;

        foreach (var step in run.Steps)
        {
            foreach (var concern in step.Concerns ?? [])
            {
                if (concern is { Kind: PauseConcernKind.OutsideCard, Answer: not null })
                {
                    newest = concern;
                }
            }
        }

        return newest?.Answer == DecideAnswer.Drop;
    }

    /// <summary>
    /// The brief an agent or a judge may be handed: unchanged for a trusted card or one whose exact
    /// text the person allowed, and with its title, body and comments withheld otherwise.
    /// </summary>
    public static TaskBrief ForAgents(Run run, TaskBrief brief) =>
        brief.WrittenByTrustedWriter || Of(run, brief.CardVersion) == OutsideCardApprovalResult.Allowed
            ? brief
            : brief with
            {
                Title = WithheldTitle,
                Body = WithheldBody,
                Comments = [],
                OutsideCommentsNotShown = 0,
            };
}
