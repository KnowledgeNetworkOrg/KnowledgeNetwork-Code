using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.Settings;

/// <summary>
/// What each moment in a run means on <em>this user's</em> board.
/// </summary>
/// <remarks>
/// The tool knows a fixed handful of moments. Which column each one corresponds to is not
/// something code can know: "In review" is a column on the board this tool was built against and
/// on nobody else's necessarily. So the moments are ours and the column names are theirs, and
/// this is the join between them.
/// <para>
/// <b>Null or empty means write nothing.</b> That is the default for every moment, so a freshly
/// installed tool changes nobody's board until somebody asks it to. It is also the correct
/// setting for a board that simply has no equivalent column.
/// </para>
/// </remarks>
public sealed class StatusMappingOptions
{
    public const string SectionName = "StatusMapping";

    /// <summary>Where a card should go when a run starts against it.</summary>
    public string? RunStarted { get; set; }

    /// <summary>Where a card should go when a run opens a pull request for it.</summary>
    public string? PullRequestOpened { get; set; }

    /// <summary>
    /// Where a card should go when the run's pull request is merged. Unset by default: merging
    /// closes the linked issue, and a project whose own automation moves the card to Done needs
    /// nothing here. Set it only for a board that has no such automation.
    /// </summary>
    public string? PullRequestMerged { get; set; }

    /// <summary>
    /// Where a card should go when a run fails. Unset by default, deliberately: moving somebody's
    /// card backwards because a machine had a bad minute is worse than leaving it where it was.
    /// </summary>
    public string? RunFailed { get; set; }

    /// <summary>Every moment paired with the column it is mapped to, for reporting and validation.</summary>
    public IEnumerable<(string Moment, string? Status)> All()
    {
        yield return (nameof(RunStarted), RunStarted);
        yield return (nameof(PullRequestOpened), PullRequestOpened);
        yield return (nameof(PullRequestMerged), PullRequestMerged);
        yield return (nameof(RunFailed), RunFailed);
    }

    /// <summary>
    /// The same mapping with every column tidied: blank and whitespace become absent, the rest is
    /// trimmed.
    /// </summary>
    /// <remarks>
    /// On the type rather than in the store that reads and writes it, because that store copies the
    /// mapping twice — once reading it back, once saving it — and a moment listed in one copy and
    /// not the other is a column somebody can choose and never have kept. One method both call
    /// means the list of moments for <em>writing</em> exists once. <see cref="All"/> names the same
    /// moments for <em>reading</em>, and a test holds the two lists together so a new moment cannot
    /// be added to one without the other.
    /// </remarks>
    public StatusMappingOptions Clean() => new()
    {
        RunStarted = Clean(RunStarted),
        PullRequestOpened = Clean(PullRequestOpened),
        PullRequestMerged = Clean(PullRequestMerged),
        RunFailed = Clean(RunFailed),
    };

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>How the conflict judge runs, when a person has turned it on (ADR-014).</summary>
/// <remarks>
/// An empty <see cref="Agent"/> turns the judge off. The pick is read when a run starts and stamped
/// on the run, so changing this never changes a run already going.
/// </remarks>
public sealed class JudgeOptions
{
    public const string SectionName = "Judge";

    /// <summary>The agent that judges a run, or empty for no judge.</summary>
    public string? Agent { get; set; } = "opencode";

    /// <summary>The model that agent runs with, or empty for its configured model.</summary>
    public string? Model { get; set; } = "opencode-go/deepseek-v4.1-flash";

    /// <summary>The effort that agent runs with, or empty for its configured effort.</summary>
    public string? Effort { get; set; } = "";

    /// <summary>How long one judge session may run before it is stopped.</summary>
    public int TimeLimitMinutes { get; set; } = 15;
}

/// <summary>
/// Everything a person can change about how this tool behaves, in the shape it is stored in.
/// </summary>
/// <remarks>
/// Serialising this produces exactly the settings file's contents, and the settings file is
/// layered over the shipped defaults as an ordinary configuration source. That is why there is no
/// second set of types here: the thing the page edits, the thing written to disk, and the thing
/// the rest of the application binds its options from are all the same shape.
/// <para>
/// A file written while review rounds were a setting still carries <c>Review:Rounds</c>. Nothing
/// binds it any more, so it is read without complaint and ignored, and the next save drops it.
/// The loops' limits are settings again, under <c>Runs</c>, and a run copies them onto its own
/// steps when it starts (ADR-013, addendum of 2026-10-13 on loop limits).
/// </para>
/// </remarks>
public sealed class ToolSettings
{
    public List<BoardEntry> Boards { get; set; } = [];

    public RunOptions Runs { get; set; } = new();

    public JudgeOptions Judge { get; set; } = new();

    /// <summary>
    /// Why these settings cannot be saved, in a sentence a person reads, or null when they can.
    /// </summary>
    /// <remarks>
    /// A section sent as null is refused rather than read: the page always sends every section, so
    /// a null one is a broken request, and reading it would fail as a server error instead.
    /// </remarks>
    public string? WhyRefused() => this switch
    {
        { Boards: null } => "The boards section is missing.",
        { Boards.Count: 0 } => "At least one board is needed.",
        _ when WhyBoardsRefused() is { } why => why,
        { Runs: null } => "The runs section is missing.",
        { Judge: null } => "The judge section is missing.",
        _ when Runs.RunsAtOnce < 1 => "Runs at once must be 1 or more.",
        _ when Runs.ReviewRounds < 1 || Runs.CheckFixes < 1 || Runs.ConflictRounds < 1 =>
            "Each loop's rounds must be 1 or more.",
        _ when ReviewLevels.Named(Runs.Level) is null =>
            "The default review level must be one of "
                + string.Join(", ", ReviewLevels.All.Select(level => level.Name))
                + ".",
        _ when Runs.SilenceNoteMinutes < 0 || Runs.SilenceStopMinutes < 0 =>
            "Silence lengths must be 0 or more minutes.",
        _ when Runs.SilenceNoteMinutes > 0
            && Runs.SilenceStopMinutes > 0
            && Runs.SilenceStopMinutes <= Runs.SilenceNoteMinutes =>
            "The second silence must be longer than the first.",
        _ when Judge.TimeLimitMinutes < 1 =>
            "The conflict judge's time limit must be 1 minute or more.",
        _ => null,
    };

    /// <summary>
    /// Why the list of boards cannot be saved, for a list that is neither missing nor empty. Each
    /// rule is checked across the whole list before the next, so the same mistake is always
    /// named first.
    /// </summary>
    private string? WhyBoardsRefused()
    {
        for (var i = 0; i < Boards.Count; i++)
        {
            if (Boards[i]?.Board is null)
            {
                return $"The board section of board {i + 1} is missing.";
            }
        }

        for (var i = 0; i < Boards.Count; i++)
        {
            if (Boards[i].StatusMapping is null)
            {
                return $"The status mapping section of board {i + 1} is missing.";
            }
        }

        for (var i = 0; i < Boards.Count; i++)
        {
            var board = Boards[i].Board;
            var which = Boards.Count > 1 ? $"Board {i + 1}: " : "";

            if (string.IsNullOrWhiteSpace(board.Owner))
            {
                return which + "A board owner is needed — the GitHub user or organisation that owns the project.";
            }

            if (board.ProjectNumber <= 0)
            {
                return which + "A project number is needed. It is the number in the project's own URL, not its id.";
            }
        }

        for (var i = 0; i < Boards.Count; i++)
        {
            var first = Boards[i].Board;

            for (var j = i + 1; j < Boards.Count; j++)
            {
                if (Boards[j].Board.IsSameBoard(first.Owner, first.ProjectNumber))
                {
                    return $"{first.Owner.Trim()} #{first.ProjectNumber} is listed twice. "
                        + "Each board can be listed once, because each has one column mapping.";
                }
            }
        }

        return null;
    }
}
