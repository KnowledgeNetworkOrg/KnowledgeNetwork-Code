using System.Text.RegularExpressions;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.Runs.StepRunning;

/// <summary>Judging the agent's reply.</summary>
public static class ReplyJudge
{
    /// <summary>
    /// Whether the step did its job, which is not the same question as whether the agent finished.
    /// </summary>
    /// <remarks>
    /// Each job has a different test. A plan is a plan if the agent wrote one. A change is a change
    /// only if the working copy actually differs — unless it is a fix answering a review or a check,
    /// which may correctly find nothing to fix. A check is a pass only if the agent pressed that
    /// answer. A review is a review if the reviewer pressed one of its three verdicts — and whichever
    /// it pressed, the review succeeded.
    /// </remarks>
    public static StepJudgement Judge(
        StepRole role,
        WatchedAgent watched,
        bool touchedFiles,
        ReviewVerdict? pressed,
        CheckVerdict? checkVerdict = null,
        string? blockedLine = null,
        IReadOnlyList<FindingReport>? failures = null)
    {
        if (watched.Outcome != AgentOutcome.Succeeded)
        {
            // A failed run still commits, so the failure can be examined rather than guessed at.
            // A plan, a review or a check stages nothing even then: all were told not to edit, and
            // sweeping up files they were not supposed to create would hide the fact that they did.
            return new StepJudgement(
                false,
                role is not (StepRole.Plan or StepRole.Review or StepRole.SecondReview or StepRole.Check),
                null);
        }

#pragma warning disable CS8524 // An unnamed role cannot reach here, but a new named one must be a warning.
        return role switch
        {
            StepRole.Plan => new StepJudgement(
                watched.Message.Length > 0,
                false,
                watched.Message.Length > 0 ? null : "the agent produced no plan"),

            StepRole.Change => ChangeJudged(watched, touchedFiles),

            StepRole.FixReview => FixJudged(watched, touchedFiles),

            StepRole.FixCheck => FixJudged(watched, touchedFiles),

            StepRole.Resolve => touchedFiles
                ? new StepJudgement(true, true, null)
                : new StepJudgement(false, true, "the agent finished but changed no files"),

            StepRole.Check => checkVerdict switch
            {
                CheckVerdict.Pass => new StepJudgement(true, false, null),
                CheckVerdict.Fail => new StepJudgement(false, false, FailBecause(failures)),
                CheckVerdict.Blocked => new StepJudgement(false, false, BlockedBecause(blockedLine)),
                _ => new StepJudgement(false, false, "the check finished without pressing its answer"),
            },

            StepRole.Review => ReviewJudged(pressed),

            StepRole.SecondReview => ReviewJudged(pressed),
        };
#pragma warning restore CS8524
    }

    private static StepJudgement ChangeJudged(WatchedAgent watched, bool touchedFiles) =>
        touchedFiles
            ? new StepJudgement(true, true, null)
            : new StepJudgement(false, true, "the agent finished but changed no files");

    /// <summary>
    /// A fix may correctly find nothing to fix, but only an agent that said something can claim it:
    /// one that exits succeeded with no closing words at all did not answer the review or the check,
    /// and reading that as "nothing to fix" is how a finding reaches a pull request unaddressed.
    /// Plan guards its own empty result the same way.
    /// </summary>
    private static StepJudgement FixJudged(WatchedAgent watched, bool touchedFiles) =>
        touchedFiles || watched.Message.Length > 0
            ? new StepJudgement(true, true, null)
            : new StepJudgement(false, true, "the agent said nothing");

    private static StepJudgement ReviewJudged(ReviewVerdict? pressed) =>
        pressed is not null
            ? new StepJudgement(true, false, null)
            : new StepJudgement(false, false, "the reviewer finished without giving a verdict");

    /// <summary>
    /// The reason a check's BLOCKED press gave, or <c>it gave no reason</c> when the line names
    /// none. The button refuses a BLOCKED press with no line, so this is only a fallback.
    /// </summary>
    /// <remarks>Cut at 200 characters, as the failure names are.</remarks>
    private static string BlockedBecause(string? line)
    {
        var why = line?.Trim() ?? "";

        return why.Length == 0 ? "it gave no reason" : why.Shortened();
    }

    /// <summary>The failure name a FAIL with no failure pressed is stored under (#420).</summary>
    public const string UnnamedFailure = "unnamed failure";

    /// <summary>
    /// What a check's FAIL names as the failure: the first failure it pressed, or
    /// <c>it named no failure</c> for the unnamed one.
    /// </summary>
    private static string FailBecause(IReadOnlyList<FindingReport>? failures)
    {
        var failure = failures?.FirstOrDefault()?.Failure?.Trim();

        return failure is { Length: > 0 } and not UnnamedFailure ? failure.Shortened() : "it named no failure";
    }

    /// <summary>
    /// A Check's presses with the unnamed failure added when it pressed FAIL and named none, so it
    /// is numbered, stored and written to the words file like any other press (#420).
    /// </summary>
    internal static StepFindings WithUnnamedFailure(StepFindings pressed, CheckVerdict? verdict) =>
        verdict == CheckVerdict.Fail && pressed.Reports.Count == 0
            ? pressed with
            {
                Reports =
                [
                    new FindingReport
                    {
                        Bucket = FindingBucket.MustFix,
                        What = "the check failed without naming a failure; read the check's words",
                        Failure = UnnamedFailure,
                    },
                ],
            }
            : pressed;

    /// <summary>
    /// The flag a reply raised, read off a line of its own: <c>FLAG: scope: one question</c> becomes
    /// a flag whose category is <c>scope</c> and whose question is the words after it. An unknown
    /// category is read as <c>ambiguous</c>, and the question is kept.
    /// </summary>
    /// <remarks>
    /// The flag sits in a numbered list of what to reply with, so a reply may number it, bullet it
    /// or wrap it in bold or backticks; those marks are not part of the line, and a flag written
    /// with them must still stop the loop at a decision. The same list tempts a reply to fill in
    /// every item, so <c>FLAG: none</c> is a step saying it is not stuck, and stopping on it would
    /// halt a healthy loop to ask the person a question nobody asked.
    /// </remarks>
    internal static Flag? FlagOf(string message)
    {
        foreach (var line in message.Split('\n').Select(Unmarked))
        {
            if (!line.StartsWith("FLAG:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var rest = line["FLAG:".Length..].Trim().Trim('*', '`').Trim();

            if (SaysNothing(rest))
            {
                continue;
            }

            var colon = rest.IndexOf(':');

            if (colon < 0)
            {
                return new Flag { Category = "ambiguous", Question = rest };
            }

            var category = FlagCategories.Read(rest[..colon].Trim());
            var question = rest[(colon + 1)..].Trim();

            return new Flag { Category = category, Question = question };
        }

        return null;
    }

    /// <summary>
    /// A reply line without the list number, bullet, bold or backticks a reply may put around it.
    /// </summary>
    private static string Unmarked(string raw)
    {
        var line = raw.Trim();
        var digits = line.TakeWhile(char.IsAsciiDigit).Count();

        if (digits > 0 && line.Length > digits && line[digits] is '.' or ')')
        {
            line = line[(digits + 1)..];
        }
        else if (line.Length > 1 && line[0] is '-' or '+' or '>' && line[1] == ' ')
        {
            line = line[1..];
        }

        return line.Trim().Trim('*', '`').Trim();
    }

    /// <summary>Whether the words after <c>FLAG:</c> say there is nothing to flag.</summary>
    private static bool SaysNothing(string rest) =>
        rest.TrimEnd('.').Trim().ToLowerInvariant() is "" or "none" or "n/a" or "no" or "nothing" or "no flag";

    /// <summary>
    /// Whether a review marked one of its Must fix findings with <c>(again)</c>, saying it repeats
    /// a finding that was under Must fix earlier in the review thread it was handed (#212, #309).
    /// Read off the marker's own text, so the exact form is what counts rather than a guess at
    /// what the reviewer meant.
    /// </summary>
    internal static bool NoProgressIn(string message)
    {
        // The mark only means anything on a Must fix finding, and a repeat review is told to put it
        // at the end of one. Reading the whole reply would also match "(again)" in an Optional
        // finding, an assumption or a scope note, and a passing review would then stop the loop at
        // a decision as though it had made no progress.
        return StepReply.MustFixFindingsOf(message)
            .Any(finding => finding.Contains("(again)", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A line that is only list, heading, bold or code marks, then the word Verify, then a colon.
    /// </summary>
    /// <remarks>
    /// Nothing but marks may come before the word, so a sentence that mentions "Verify:" midway,
    /// or a line such as "4.5 seconds", is not taken for it.
    /// </remarks>
    internal static readonly Regex VerifyLine = new(
        @"^[\s\d.()\-*•#>`_]*verify[\s*_`]*:(?<said>.*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A line that starts the next numbered item, such as "5." or "(5)".</summary>
    internal static readonly Regex NumberedItem = new(@"^\(?\d+[.)]\s");

    internal static string FirstLine(string message)
    {
        var line = message
            .Split('\n')
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.Length > 0) ?? "the agent gave no reason";

        return line.Shortened();
    }
}
