using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Runs.StepRunning;

/// <summary>The sentence the board shows for the step.</summary>
public static class StepSentence
{
    /// <summary>The sentence the board shows. No jargon, no stack traces, no raw output.</summary>
    internal static string Explain(
        RunStep step,
        WatchedAgent watched,
        StepJudgement verdict,
        CheckVerdict? checkVerdict,
        DiffSize size,
        string? commit,
        StepRole role,
        bool touchedFiles,
        ReviewVerdict? reviewVerdict)
    {
        var changedNothing = role is StepRole.FixReview or StepRole.FixCheck && !touchedFiles;
        var answersReview = role == StepRole.FixReview;
        var recorded = commit is null ? "" : $" Recorded as {commit[..7]}.";

        if (watched.Outcome == AgentOutcome.OutOfAllowance)
        {
            return "Interrupted because the account's allowance ran out. Nothing is wrong with the"
                + $" work; retry the run once the allowance resets.{recorded}";
        }

        if (watched.Outcome == AgentOutcome.CouldNotRun)
        {
            return $"The agent could not be started: {watched.Message}";
        }

        if (watched.Outcome == AgentOutcome.TimedOut && watched.AskedAgain)
        {
            // The duration is both runs added; the limit that stopped it was the second ask's own.
            return "The agent was asked once more for its answer and was stopped after"
                + $" {AgentStepRunner.AskAgainLimit.TotalMinutes:0} minutes without finishing.";
        }

        if (watched.Outcome == AgentOutcome.TimedOut)
        {
            return $"The agent was stopped after {watched.Duration.TotalMinutes:0} minutes without finishing.";
        }

        var second = AnsweredOnSecondAsk(step, watched, checkVerdict, reviewVerdict) ? SecondAsk : "";

        if (checkVerdict == CheckVerdict.Blocked)
        {
            var why = verdict.Because ?? "it gave no reason";

            return "The check was blocked by something outside the change:"
                + $" {AsSentence(why)}{second}{recorded}";
        }

        if (!verdict.Succeeded)
        {
            var because = verdict.Because ?? ReplyJudge.FirstLine(watched.Message);

            return $"The {step.Name.ToLowerInvariant()} step failed: {AsSentence(because)}{second}{recorded}";
        }

        return step.Kind switch
        {
            RunStepKind.Plan =>
                $"Read the card and wrote a plan in {watched.Duration.TotalSeconds:0}s.{recorded}",

            // A fix that changed no files of its own leaves a commit carrying only the run's own
            // bookkeeping, so reporting a size would describe the tool's files rather than the
            // work. The card's sentence is only printed when the fixer's own reply claimed it,
            // because a fix may change nothing and still decline a finding. Only a fix answering a
            // review is asked for those words; after a failed Check its reason is the news (#477).
            RunStepKind.Edit when changedNothing && answersReview && SaysNothingToFix(watched.Message) =>
                $"Nothing to fix.{recorded}",

            RunStepKind.Edit when changedNothing =>
                $"Changed nothing in {watched.Duration.TotalSeconds:0}s. It said:"
                + $" {AsSentence(ReplyJudge.FirstLine(watched.Message))}{recorded}",

            RunStepKind.Edit =>
                $"Changed {size.Describe()} in {watched.Duration.TotalSeconds:0}s.{recorded}",

            RunStepKind.Review =>
                $"Reviewed the change in {watched.Duration.TotalSeconds:0}s: {reviewVerdict?.ToString().ToUpperInvariant()}.{second}{recorded}",

            // A passing Check carries its own Verify line, so the pull request never reads "passed"
            // over a plan's check that was not run.
            _ => size.IsNothing
                ? $"The build and tests passed.{second}{VerifyOf(watched.Message)}{recorded}"
                : $"The build and tests passed, after also changing {size.Describe()}."
                    + $"{second}{VerifyOf(watched.Message)}{recorded}",
        };
    }

    private const string SecondAsk = " The answer came on a second ask.";

    /// <summary>
    /// Whether the step's answer came from the extra ask: it was made, it finished, and a press now
    /// stands. An ask that failed says nothing, because the step's reason is the news.
    /// </summary>
    private static bool AnsweredOnSecondAsk(
        RunStep step, WatchedAgent watched, CheckVerdict? checkVerdict, ReviewVerdict? reviewVerdict) =>
        watched.AskedAgain
        && watched.Outcome == AgentOutcome.Succeeded
        && (step.Kind == RunStepKind.Check ? checkVerdict is not null : reviewVerdict is not null);

    /// <summary>
    /// The Check reply's "Verify:" line as a sentence with a leading space, or " Verify: not
    /// reported." when the reply has no readable one.
    /// </summary>
    /// <remarks>
    /// The reply is asked for as a numbered list, and agents dress the line up, so it is read past a
    /// list number, bullet, heading mark, and bold or code marks around the word: "4. Verify:",
    /// "- **Verify:**", "**Verify**:" and "### Verify:" all count. When the line comes more than
    /// once the last one wins, because the reply puts Verify last. A Verify line with nothing after
    /// it takes the next line, unless that line is the next numbered item.
    /// <para>
    /// A pass with no readable Verify line says so rather than reading as a plain pass, so the
    /// pull request never reads "passed" over a plan's check it cannot vouch for.
    /// </para>
    /// </remarks>
    private static string VerifyOf(string message)
    {
        var lines = message.Split('\n').Select(l => l.Trim()).ToArray();
        string? said = null;

        for (var i = 0; i < lines.Length; i++)
        {
            var verify = ReplyJudge.VerifyLine.Match(lines[i]);

            if (!verify.Success)
            {
                continue;
            }

            var value = WithoutMarks(verify.Groups["said"].Value);

            if (value.Length == 0 && i + 1 < lines.Length && !ReplyJudge.NumberedItem.IsMatch(lines[i + 1]))
            {
                value = WithoutMarks(lines[i + 1].TrimStart('-', '*', '•', ' '));
            }

            if (value.Length > 0)
            {
                said = value;
            }
        }

        if (said is null)
        {
            return " Verify: not reported.";
        }

        var line = "Verify: " + said;
        return " " + AsSentence(line.Shortened());
    }

    /// <summary>The text with the bold and code marks left around it taken off.</summary>
    private static string WithoutMarks(string text) =>
        text.Trim().Trim('*', '`').TrimStart('_').Trim();

    /// <summary>
    /// The line as a sentence, with a period only when it does not already end in a period or an
    /// ellipsis.
    /// </summary>
    /// <remarks>
    /// The agent's own line usually ends in a period, and a cut <see cref="ReplyJudge.FirstLine"/> ends in an
    /// ellipsis, so adding one unconditionally would print ".." or "….".
    /// </remarks>
    private static string AsSentence(string line) =>
        line.EndsWith('.') || line.EndsWith('…') ? line : line + ".";

    /// <summary>
    /// Whether the fixer's own reply said there was nothing to fix.
    /// </summary>
    /// <remarks>
    /// The prompt asks for exactly those words when there is no finding in the level's fixed buckets
    /// and, with a person's answer, nothing in that answer to do, and for one line per finding
    /// otherwise, so the claim is read from the reply's first line. Searching the whole reply would
    /// also match a decline reason that happens to mention fixing nothing, and the board would then
    /// print "Nothing to fix." over a finding the fixer declined.
    /// </remarks>
    private static bool SaysNothingToFix(string message) =>
        ReplyJudge.FirstLine(message).StartsWith("Nothing to fix", StringComparison.OrdinalIgnoreCase);
}
