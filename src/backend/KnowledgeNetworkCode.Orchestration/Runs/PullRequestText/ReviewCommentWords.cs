using System.Text;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;

/// <summary>
/// Builds the one comment a finished run posts on its pull request: who reviewed, how the reviews
/// ended, the conflict judge's paragraph, one row per ledger finding, and a link to each step's
/// words.
/// </summary>
/// <remarks>
/// Built from the finished run alone. Nothing is read back from GitHub: the ledger stays the
/// tool's record of which findings are open (#147).
/// </remarks>
public sealed class ReviewCommentWords(
    IStepCommits commits,
    IJudgeSessionList? judgeSessions = null)
{
    /// <summary>The most characters GitHub takes in one comment.</summary>
    public const int MaxCommentLength = 65_536;

    private const int MaxFindingLength = 200;

    private const int MaxJudgeSummaryLength = 1_500;

    private const string NoFindings = "The reviews found no findings.";

    private const string NoJudgeSummary = "No conflict judge wrote a paragraph for this run.";

    private static readonly string TableHeader =
        "| Finding | Raised by | Where | What it says | How it ended |"
        + Environment.NewLine
        + "| --- | --- | --- | --- | --- |";

    private const string WordsHeading = "## The words";

    private static readonly string WordsPrefix =
        $"{Environment.NewLine}{Environment.NewLine}{WordsHeading}{Environment.NewLine}{Environment.NewLine}";

    /// <summary>
    /// The comment's parts, in the order they are posted. A single comment when it fits, otherwise
    /// the first holds what the comment is and who reviewed, the middle ones whole table rows, and
    /// the last the links to every step's words.
    /// </summary>
    public async Task<IReadOnlyList<string>> PartsAsync(
        Run run,
        CancellationToken cancellationToken = default)
    {
        var head = await HeadAsync(run, cancellationToken);
        var rows = await RowsAsync(run, cancellationToken);
        var links = Links(run);
        var findingsHeading = $"{Environment.NewLine}{Environment.NewLine}## Findings{Environment.NewLine}{Environment.NewLine}";

        var findings = rows.Count == 0
            ? findingsHeading + NoFindings
            : findingsHeading + TableHeader;

        var whole = head + findings
            + (rows.Count == 0 ? "" : Environment.NewLine + string.Join(Environment.NewLine, rows))
            + links;

        if (whole.Length <= MaxCommentLength)
        {
            return [whole];
        }

        return Split(head, findingsHeading, rows, links);
    }

    private static IReadOnlyList<string> Split(
        string head,
        string findingsHeading,
        IReadOnlyList<string> rows,
        string links)
    {
        const int room = MaxCommentLength - 32;
        var parts = new List<string>
        {
            rows.Count == 0
                ? head + findingsHeading + NoFindings
                : head,
        };
        var at = 0;
        var first = true;

        while (at < rows.Count)
        {
            var middle = new StringBuilder();

            // The heading introduces the rows, so it stays with them rather than ending part 1 empty.
            if (first)
            {
                middle.Append(findingsHeading);
                first = false;
            }

            middle.Append(TableHeader);
            var before = middle.Length;

            while (at < rows.Count && middle.Length + Environment.NewLine.Length + rows[at].Length <= room)
            {
                middle.Append(Environment.NewLine).Append(rows[at]);
                at++;
            }

            if (middle.Length == before)
            {
                middle.Append(Environment.NewLine).Append(rows[at]);
                at++;
            }

            parts.Add(middle.ToString());
        }

        foreach (var part in SplitLinks(links, room))
        {
            parts.Add(part);
        }

        return [.. parts.Select((part, index) => Label(part, index + 1, parts.Count))];
    }

    /// <summary>Splits the links section only when it alone is past what one comment takes.</summary>
    /// <remarks>
    /// Each part keeps the heading, so a part after the first is not a bare list of links. The
    /// heading's room is taken from every part, though only the later ones carry it, so no part
    /// passes the limit once its heading and its label are added.
    /// </remarks>
    private static IReadOnlyList<string> SplitLinks(string links, int room)
    {
        if (links.Length <= room)
        {
            return [links];
        }

        var parts = new List<string>();
        var current = new StringBuilder();
        var perPart = Math.Max(1, room - WordsPrefix.Length);

        foreach (var line in links.Split(Environment.NewLine))
        {
            if (current.Length > 0 && current.Length + Environment.NewLine.Length + line.Length > perPart)
            {
                parts.Add(current.ToString());
                current.Clear();
            }

            if (current.Length > 0)
            {
                current.Append(Environment.NewLine);
            }

            current.Append(line);
        }

        if (current.Length > 0)
        {
            parts.Add(current.ToString());
        }

        for (var index = 1; index < parts.Count; index++)
        {
            parts[index] = WordsPrefix + parts[index];
        }

        return parts;
    }

    private static string Label(string part, int number, int count) =>
        count == 1
            ? part
            : $"part {number} of {count}{Environment.NewLine}{Environment.NewLine}{part}";

    private async Task<string> HeadAsync(Run run, CancellationToken cancellationToken)
    {
        var body = new StringBuilder();

        body.AppendLine("## Reviews");
        body.AppendLine();
        body.AppendLine(
            $"This is the tool's record of the reviews of this card's run: **{SafeCell(run.CardTitle)}**"
            + (run.CardNumber is { } card ? $" (#{card})" : "")
            + $", run `{run.Id}`.");
        body.AppendLine();

        var level = ReviewLevels.Of(run);
        body.AppendLine($"The review level was **{level.Name}**: {level.Description}");
        body.AppendLine();
        body.AppendLine(HowReviewsEnded(run));
        body.AppendLine("The pull request's description says what changed after the last review.");
        body.AppendLine();
        body.AppendLine("### Who reviewed");
        body.AppendLine();
        body.AppendLine(Reviewers(run));
        body.AppendLine();
        body.AppendLine("### The conflict judge");
        body.AppendLine();
        body.AppendLine(await JudgeParagraphAsync(run, cancellationToken));

        return body.ToString();
    }

    private static string HowReviewsEnded(Run run)
    {
        var continued = LoopRules.PausesOf(run)
            .Where(pause => pause.Answer == DecideAnswer.ContinueWithoutResolution)
            .ToList();

        // A Check's pause and a Review's can both be here. The reviews' own heading wins, since
        // this line is about how the reviews ended, not how the tests did.
        if (continued.Any(pause =>
            run.Steps[pause.Position].BlockPart == RunStepBlockPart.Reviews
            || (run.Steps[pause.Position].ForTheLandReview == true
                && run.Steps.Any(step => step is
                {
                    Kind: RunStepKind.Review,
                    Origin: RunStepOrigin.LandLoop,
                }))))
        {
            return $"The reviews ended under **{PullRequestWords.ContinueWithoutResolutionFindingsHeading}**.";
        }

        if (continued.Any(pause =>
            run.Steps[pause.Position].BlockPart == RunStepBlockPart.Tests
            || run.Steps[pause.Position].Kind == RunStepKind.Check
            || run.Steps[pause.Position].ForACheck == true))
        {
            return $"The reviews ended under **{PullRequestWords.ContinueWithoutResolutionCheckHeading}**.";
        }

        // A Check-only block has no reviewer to sign anything off, and the line naming who reviewed
        // says so; this line must not claim a review that never ran.
        if (!run.Steps.Any(step => step.Kind == RunStepKind.Review))
        {
            return "The run had no review step, so no review signed it off.";
        }

        var both = run.Steps.Any(step =>
            step.Kind == RunStepKind.Review
            && step.ReviewerRole == ReviewerRole.Second
            && step.State is not (RunStepState.Waiting or RunStepState.Running));

        return both
            ? "The reviews ended signed off by both reviewers."
            : "The reviews ended signed off by the one reviewer.";
    }

    private static string Reviewers(Run run)
    {
        var reviews = run.Steps
            .Where(step => step.Kind == RunStepKind.Review)
            .OrderBy(step => step.Stage == RunStage.PlanReview ? 0 : step.Origin == RunStepOrigin.LandLoop ? 2 : 1)
            .ToList();

        if (reviews.Count == 0)
        {
            return "- The run had no review step.";
        }

        var lines = new List<string>();

        foreach (var step in reviews)
        {
            var signature = RunAgents.Signature(step);
            var role = step.ReviewerRole == ReviewerRole.Second ? "second reviewer" : "journey reviewer";
            var verdict = VerdictOf(step);
            var round = step.Round is { } number ? $", round {number}" : "";

            if (step.Stage == RunStage.PlanReview)
            {
                lines.Add($"- Plan review: **{signature}** — {verdict}.");
            }
            else if (step.Origin == RunStepOrigin.LandLoop)
            {
                lines.Add($"- **{signature}**, the {role}, the Land loop's review{round} — {verdict}.");
            }
            else
            {
                lines.Add($"- **{signature}**, the {role}{round} — {verdict}.");
            }
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static string VerdictOf(RunStep step) => step.State switch
    {
        RunStepState.Failed => "failed before giving a verdict",
        RunStepState.Waiting or RunStepState.Running => "did not run",
        _ => step.ReviewVerdict is { } verdict
            ? verdict.ToString().ToUpperInvariant()
            : "no verdict was recorded",
    };

    private async Task<string> JudgeParagraphAsync(Run run, CancellationToken cancellationToken)
    {
        var session = judgeSessions?.Of(run.Id)
            .Where(found => found.Outcome == JudgeSessionOutcome.Done
                && !string.IsNullOrWhiteSpace(found.Summary))
            .OrderBy(found => found.Number)
            .LastOrDefault();

        if (session is null)
        {
            return NoJudgeSummary;
        }

        var signature = Signature(session.Model, session.Effort);
        var paragraph = SafeText(session.Summary!, MaxJudgeSummaryLength);

        var quoted = new StringBuilder();
        quoted.AppendLine(
            $"> **The conflict judge ({signature}), an agent, wrote this paragraph; the table below is the tool's record.**");
        quoted.AppendLine(">");

        foreach (var line in paragraph.ReplaceLineEndings("\n").Split('\n'))
        {
            quoted.AppendLine($"> {line}");
        }

        return quoted.ToString().TrimEnd();
    }

    private static string Signature(string? model, string? effort)
    {
        var named = string.IsNullOrWhiteSpace(model) ? "unknown" : model.Trim();

        return string.IsNullOrWhiteSpace(effort) ? named : $"{named}-{effort.Trim()}";
    }

    private async Task<IReadOnlyList<string>> RowsAsync(Run run, CancellationToken cancellationToken)
    {
        var steps = run.Steps.Concat(run.DroppedSteps)
            .GroupBy(step => step.Id)
            .ToDictionary(group => group.Key, group => group.First());

        var rows = new List<string>();

        foreach (var finding in FindingsLedger.Of(run))
        {
            steps.TryGetValue(finding.RaisedBy, out var raisedBy);

            rows.Add(
                $"| {SafeCell(finding.Id)} · {BucketWord(finding.Bucket)} | {RaisedBy(finding, raisedBy)} | "
                + $"{await WhereAsync(run, finding, raisedBy, cancellationToken)} | "
                + $"{SafeText(FirstSentence(finding.What), MaxFindingLength)} | "
                + $"{Ending(run, finding, steps)} |");
        }

        return rows;
    }

    private static string RaisedBy(LedgerFinding finding, RunStep? step)
    {
        if (finding.RaisedByKind == RunStepKind.Check)
        {
            var loop = step?.Origin == RunStepOrigin.LandLoop ? ", the Land loop's" : "";

            return $"{CheckWho(step ?? EmptyCheck())} (round {finding.Round}{loop})";
        }

        var signature = $"**{RunAgents.Signature(step ?? EmptyReview())}**";

        // A plan review is neither the journey nor the second reviewer, and it has no round.
        if (step?.Stage == RunStage.PlanReview)
        {
            return signature;
        }

        var role = finding.RaisedByRole == ReviewerRole.Second ? "the second reviewer" : "the journey reviewer";
        var inLoop = step?.Origin == RunStepOrigin.LandLoop ? ", the Land loop's" : "";

        return $"{signature}, {role} (round {finding.Round}{inLoop})";
    }

    /// <summary>A Check is named by what ran; its model only when the run recorded one.</summary>
    private static string CheckWho(RunStep step)
    {
        var signature = RunAgents.Signature(step);

        return signature == "unknown" && !string.IsNullOrWhiteSpace(step.Name)
            ? $"the Check **{SafeCell(step.Name)}**"
            : $"the Check **{signature}**";
    }

    private static RunStep EmptyCheck() => new()
    {
        Name = "Check",
        Kind = RunStepKind.Check,
        Performer = RunPerformer.Agent,
    };

    private static RunStep EmptyReview() => new()
    {
        Name = "Review",
        Kind = RunStepKind.Review,
        Performer = RunPerformer.Agent,
    };

    /// <summary>
    /// Where the finding was: the reviewing step's starting commit, or a Check's named failure.
    /// A path that commit does not hold is shown rather than linked.
    /// </summary>
    private async Task<string> WhereAsync(
        Run run,
        LedgerFinding finding,
        RunStep? raisedBy,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(finding.Failure))
        {
            return $"its failure `{SafeText(finding.Failure!, 120)}`";
        }

        if (string.IsNullOrWhiteSpace(finding.File))
        {
            return "not given";
        }

        var path = finding.File!;
        var line = finding.Line is { } at ? $":{at}" : "";
        var start = raisedBy?.StartCommit;

        if (start is { Length: > 0 } commit
            && run.Directory is { Length: > 0 } directory
            && (await commits.FileAsync(directory, commit, path, cancellationToken)).Length > 0)
        {
            return $"[`{SafeCell(path)}{line}`]({BlobUrl(run, commit, path)}{(finding.Line is { } number ? $"#L{number}" : "")})";
        }

        return $"`{SafeCell(path)}{line}`";
    }

    private static string Ending(
        Run run,
        LedgerFinding finding,
        IReadOnlyDictionary<int, RunStep> steps)
    {
        return finding.Status switch
        {
            FindingStatus.Fixed => FixedEnding(run, finding, steps),
            FindingStatus.Dropped => BecauseOf(finding, FindingAnswerKind.Dropped) is { } reason
                ? $"Dropped: {SafeText(FirstSentence(reason), MaxFindingLength)}"
                : "Dropped.",
            FindingStatus.Duplicate => $"A duplicate of {SafeCell(finding.DuplicateOf ?? "another finding")}.",
            FindingStatus.Left => BecauseOf(finding, FindingAnswerKind.NotFixed) == FindingsLedger.NitCutoffReason
                ? $"Left {FindingsLedger.NitCutoffReason}."
                : "Left by the person.",
            FindingStatus.ClaimedFixed => "Said fixed by a Fix no review saw after it.",
            _ => BecauseOf(finding, FindingAnswerKind.NotFixed) is { } missing
                ? $"Still open: {SafeText(FirstSentence(missing), MaxFindingLength)}"
                : "Still open.",
        };
    }

    /// <summary>
    /// The reason last given with this answer, whatever answered the finding afterwards, so a Fix's
    /// words survive the Review that follows it.
    /// </summary>
    private static string? BecauseOf(LedgerFinding finding, FindingAnswerKind answer) =>
        finding.History
            .LastOrDefault(history => history.Answer is { } pressed
                && pressed.Answer == answer
                && !string.IsNullOrWhiteSpace(pressed.Because))
            ?.Answer?.Because;

    private static string FixedEnding(
        Run run,
        LedgerFinding finding,
        IReadOnlyDictionary<int, RunStep> steps)
    {
        var fix = finding.History
            .LastOrDefault(history =>
                history.Answer?.Answer == FindingAnswerKind.Fixed
                && steps.TryGetValue(history.Step, out var step)
                && step.Kind == RunStepKind.Edit)
            is { } fixedBy
            && steps.TryGetValue(fixedBy.Step, out var found)
                ? found
                : null;

        if (fix is { Commit: { Length: > 0 } commit })
        {
            return $"Fixed, in [{SafeCell(fix.Name)}'s commit]({CommitUrl(run, commit)}).";
        }

        return "Fixed.";
    }

    private static string CommitUrl(Run run, string commit) =>
        $"https://github.com/{run.Repository}/commit/{commit}";

    private static string BucketWord(FindingBucket bucket) => bucket switch
    {
        FindingBucket.MustFix => "must fix",
        FindingBucket.Optional => "optional",
        _ => "nit",
    };

    private static string Links(Run run)
    {
        var lines = new List<string>();

        for (var position = 0; position < run.Steps.Count; position++)
        {
            var step = run.Steps[position];

            if (step.Commit is not { Length: > 0 } commit)
            {
                continue;
            }

            var role = StepAssignment.TryOf(run, position)?.Role;

            if (step.Kind is not (RunStepKind.Review or RunStepKind.Check)
                && role is not (StepRole.FixReview or StepRole.FixCheck))
            {
                continue;
            }

            var round = step.Round is { } number ? $", round {number}" : "";
            var path = StepFiles.PathOf(run, step.Id, step);

            lines.Add($"- [{SafeCell(step.Name)}{round}]({BlobUrl(run, commit, path)})");
        }

        if (lines.Count == 0)
        {
            return $"{WordsPrefix}The run left no review, fix or check words to link.";
        }

        return WordsPrefix + string.Join(Environment.NewLine, lines);
    }

    private static string BlobUrl(Run run, string commit, string path) =>
        $"https://github.com/{run.Repository}/blob/{commit}/{EscapePath(path)}";

    private static string EscapePath(string path) =>
        Uri.EscapeDataString(path).Replace("%2F", "/", StringComparison.Ordinal);

    /// <summary>The first sentence, so a long finding keeps a table readable.</summary>
    private static string FirstSentence(string text)
    {
        var normal = text.ReplaceLineEndings(" ").Trim();

        for (var at = 0; at < normal.Length; at++)
        {
            if (normal[at] is '.' or '!' or '?'
                && (at + 1 == normal.Length || char.IsWhiteSpace(normal[at + 1])))
            {
                return normal[..(at + 1)];
            }
        }

        return normal;
    }

    /// <summary>
    /// Text copied from an agent, made safe for a table row and for GitHub: one line, no cell
    /// boundary, cut at a word, an open code span closed, and no mention or issue link.
    /// </summary>
    private static string SafeText(string text, int max)
    {
        var safe = MentionSafe(text
                .ReplaceLineEndings(" ")
                .Replace("|", "\\|", StringComparison.Ordinal))
            .Trim();

        var closed = Closed(safe);

        if (closed.Length <= max)
        {
            return closed;
        }

        // Leave room for the ellipsis and a closing backtick, so the cut value never passes max.
        var room = Math.Max(0, max - 2);
        var cut = safe[..Math.Min(safe.Length, room)];
        var space = cut.LastIndexOf(' ');

        if (space > 0)
        {
            cut = cut[..space];
        }

        return Closed(cut.TrimEnd()) + "…";
    }

    /// <summary>
    /// Escapes the two characters that can mention a person or link an issue, outside a code span
    /// only: inside one they can do neither, and the entity would show as itself.
    /// </summary>
    private static string MentionSafe(string text)
    {
        var safe = new StringBuilder(text.Length);
        var inCode = false;

        foreach (var character in text)
        {
            if (character == '`')
            {
                inCode = !inCode;
            }

            if (!inCode && character is '#' or '@')
            {
                safe.Append(character == '#' ? "&#35;" : "&#64;");
                continue;
            }

            safe.Append(character);
        }

        return safe.ToString();
    }

    private static string Closed(string text) =>
        text.Count(character => character == '`') % 2 == 0 ? text : text + "`";

    private static string SafeCell(string text) => SafeText(text, int.MaxValue);
}
