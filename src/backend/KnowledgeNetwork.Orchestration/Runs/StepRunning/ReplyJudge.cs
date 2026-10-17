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
    /// Each step has a different test. A plan is a plan if the agent wrote one. A change is a
    /// change only if the working copy actually differs — unless it is a fix answering a review or
    /// a check, which may correctly find nothing to fix. A check is a pass only if the agent said
    /// so in the one word it was asked for. A review is a review if the reviewer gave one of its
    /// three verdicts — and whichever it gave, the review succeeded.
    /// </remarks>
    internal static StepJudgement Judge(RunStepKind kind, WatchedAgent watched, bool touchedFiles, bool mayChangeNothing)
    {
        if (watched.Outcome != AgentOutcome.Succeeded)
        {
            // A failed run still commits, so the failure can be examined rather than guessed at.
            // A plan, a review or a check stages nothing even then: all were told not to edit, and
            // sweeping up files they were not supposed to create would hide the fact that they did.
            return new StepJudgement(false, kind is not (RunStepKind.Plan or RunStepKind.Review or RunStepKind.Check), null);
        }

        return kind switch
        {
            RunStepKind.Plan => new StepJudgement(
                watched.Message.Length > 0,
                false,
                watched.Message.Length > 0 ? null : "the agent produced no plan"),

            RunStepKind.Edit when touchedFiles => new StepJudgement(true, true, null),

            // A fix may correctly find nothing to fix, but only an agent that said something can
            // claim it: one that exits succeeded with no closing words at all did not answer the
            // review or the check, and reading that as "nothing to fix" is how a finding reaches a
            // pull request unaddressed. Plan guards its own empty result the same way.
            RunStepKind.Edit when mayChangeNothing && watched.Message.Length > 0 => new StepJudgement(true, true, null),

            RunStepKind.Edit when mayChangeNothing => new StepJudgement(false, true, "the agent said nothing"),

            RunStepKind.Edit => new StepJudgement(false, true, "the agent finished but changed no files"),

            RunStepKind.Check => CheckVerdictOf(watched.Message) switch
            {
                CheckVerdict.Pass => new StepJudgement(true, false, null),
                CheckVerdict.Fail => new StepJudgement(false, false, FailBecause(watched.Message)),
                CheckVerdict.Blocked => new StepJudgement(false, false, BlockedBecause(watched.Message)),
                _ => new StepJudgement(false, false, "the agent did not say whether the check passed"),
            },

            RunStepKind.Review when ReviewReply.VerdictOf(watched.Message) is not null =>
                new StepJudgement(true, false, null),

            RunStepKind.Review when string.IsNullOrWhiteSpace(watched.Message) =>
                new StepJudgement(false, false, "the reviewer said nothing"),

            RunStepKind.Review => new StepJudgement(
                false,
                false,
                "the reviewer answered, but the tool could not read a verdict from its answer"),

            _ => new StepJudgement(false, false, "this step is not the agent's to run"),
        };
    }

    /// <summary>
    /// Whether the check reported a pass, a failure, a block, or none of the three.
    /// </summary>
    /// <remarks>
    /// Null is a real answer and is treated as a failure on purpose. An agent that ignored the one
    /// instruction it was given about its reply has not demonstrated a passing build, and quietly
    /// reading that as success is how a broken change reaches a pull request.
    /// </remarks>
    internal static CheckVerdict? CheckVerdictOf(string message)
    {
        foreach (var line in message.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            if (line.StartsWith("PASS", StringComparison.OrdinalIgnoreCase)) return CheckVerdict.Pass;
            if (line.StartsWith("FAIL", StringComparison.OrdinalIgnoreCase)) return CheckVerdict.Fail;
            if (line.StartsWith("BLOCKED", StringComparison.OrdinalIgnoreCase)) return CheckVerdict.Blocked;
        }

        return null;
    }

    /// <summary>
    /// The reason a check's BLOCKED line gives, read after the word, or <c>it gave no reason</c>
    /// when the line names none.
    /// </summary>
    /// <remarks>Cut at 200 characters, as <see cref="FailBecause"/> cuts a FAIL's reason.</remarks>
    private static string BlockedBecause(string message)
    {
        var line = message
            .Split('\n')
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.StartsWith("BLOCKED", StringComparison.OrdinalIgnoreCase));

        var why = line is null ? "" : line["BLOCKED".Length..].TrimStart(':', ' ').Trim();

        return why.Length == 0 ? "it gave no reason" : why.Shortened();
    }

    /// <summary>
    /// What a check's FAIL names as the failure: the words after <c>FAIL</c> on the verdict line,
    /// or the line after it, or the reply's first line when the FAIL line is all it wrote.
    /// </summary>
    /// <remarks>
    /// The prompt puts the failing thing on the line after the verdict, but a reply may name it on
    /// the verdict line itself instead. When it does not, the next line may be item 3 or 4 rather
    /// than the missing item 2, so a line that is those items is not read as the reason. Nor is a
    /// line with no words in it, such as a code fence or a rule, which would leave the board
    /// reading a lone period.
    /// </remarks>
    private static string FailBecause(string message)
    {
        var lines = message
            .Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();

        var verdict = lines.FindIndex(l => l.StartsWith("FAIL", StringComparison.OrdinalIgnoreCase));
        if (verdict < 0) return FirstLine(message);

        if (NamesTheFailure(lines[verdict], out var onVerdictLine))
        {
            return onVerdictLine.Shortened();
        }

        if (verdict + 1 < lines.Count && !NamesALaterItem(lines[verdict + 1]))
        {
            var why = Unmarked(lines[verdict + 1]);
            if (why.Any(char.IsLetterOrDigit))
            {
                return why.Shortened();
            }
        }

        return FirstLine(message);
    }

    /// <summary>
    /// Whether a FAIL line names the failure itself, and the words it names.
    /// </summary>
    /// <remarks>
    /// A line is a FAIL when it starts with <c>FAIL</c>, so it may be <c>FAILED</c> or <c>FAIL.</c>
    /// whose tail is the rest of the verdict word rather than a failure. Only the end of the word
    /// or a separator after it, followed by real words, makes the rest the failure.
    /// </remarks>
    private static bool NamesTheFailure(string line, out string why)
    {
        var rest = line["FAIL".Length..];
        why = "";

        if (rest.Length > 0 && rest[0] is not (':' or ' ' or '-' or '—' or '–'))
        {
            return false;
        }

        why = rest.TrimStart(':', ' ', '-', '—', '–').Trim();
        return why.Any(char.IsLetterOrDigit);
    }

    /// <summary>
    /// Whether a reply line is one of the Check reply's later items — a numbered command line, the
    /// <c>Left out:</c> line or the <c>Verify:</c> line — rather than a missing item 2.
    /// </summary>
    /// <remarks>
    /// The numbered line and the Verify line are read the way <see cref="StepSentence.VerifyOf"/> reads them, so
    /// a dressed <c>**Verify**:</c> or a <c>(3)</c> counts here too, and a reason that opens with a
    /// version such as "10.0.100" is not taken for item 10.
    /// </remarks>
    private static bool NamesALaterItem(string raw)
    {
        var line = raw.Trim();

        if (NumberedItem.IsMatch(line)
            && int.TryParse(string.Concat(line.TrimStart('(').TakeWhile(char.IsAsciiDigit)), out var item)
            && item >= 3)
        {
            return true;
        }

        return VerifyLine.IsMatch(line)
            || Unmarked(line).StartsWith("Left out:", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The flag a reply raised, read off a line on its own the way
    /// <see cref="ReviewReply.VerdictOf"/> reads a verdict: <c>FLAG: scope: one question</c> becomes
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
