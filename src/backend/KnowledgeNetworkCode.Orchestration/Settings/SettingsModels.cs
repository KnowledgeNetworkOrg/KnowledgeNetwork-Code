using System.Text.Json.Serialization;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Settings;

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

/// <summary>How the conflict judge runs (ADR-014).</summary>
/// <remarks>
/// Who judges a run comes from the run's profile, read when the run starts. This holds
/// only what is left of the computer-wide setting.
/// </remarks>
public sealed class JudgeOptions
{
    public const string SectionName = "Judge";

    /// <summary>How long one judge session may run before it is stopped.</summary>
    public int TimeLimitMinutes { get; set; } = 15;
}

/// <summary>
/// Everything a person can change about how this tool behaves, in the shape the settings page
/// edits it.
/// </summary>
/// <remarks>
/// The values are written to two files: the computer file (<see cref="Computer"/> and
/// <c>Runs:RunsAtOnce</c>) and the user file (everything else). A board and its mapping are not
/// here at all: they are read from each project's committed <c>.kncode/settings.json</c>.
/// <para>
/// <see cref="Boards"/> is kept only so that a request carrying one can be refused. It is never
/// stored and never served, hence its null default and its omission from the wire.
/// </para>
/// </remarks>
public sealed class ToolSettings
{
    /// <summary>A list of boards from a request, read only so it can be refused.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<BoardEntry>? Boards { get; set; }

    public ComputerOptions Computer { get; set; } = new();

    public RunOptions Runs { get; set; } = new();

    public JudgeOptions Judge { get; set; } = new();

    public HarnessOptions Harnesses { get; set; } = new();

    public ChatOptions Chat { get; set; } = new();

    /// <summary>
    /// Why these settings cannot be saved, in a sentence a person reads, or null when they can.
    /// </summary>
    /// <remarks>
    /// A section sent as null is refused rather than read: the page always sends every section, so
    /// a null one is a broken request, and reading it would fail as a server error instead.
    /// </remarks>
    public string? WhyRefused() => this switch
    {
        { Boards: not null } =>
            "The board and its column mapping are read from each project's .kncode/settings.json, "
            + "and are changed there by pull request.",
        { Runs: null } => "The runs section is missing.",
        { Judge: null } => "The judge section is missing.",
        { Computer: null } => "The computer section is missing.",
        { Harnesses: null } => "The harnesses section is missing.",
        { Chat: null } => "The chat section is missing.",
        _ when Harnesses.WhyRefused() is { } why => why,
        _ when WhyChatRefused() is { } why => why,
        _ when WhyProjectsRefused() is { } why => why,
        _ when Runs.RunsAtOnce < 1 => "Runs at once must be 1 or more.",
        _ when Runs.SilenceNoteMinutes < 0 || Runs.SilenceStopMinutes < 0 =>
            "Silence lengths must be 0 or more minutes.",
        _ when Runs.SilenceNoteMinutes > 0
            && Runs.SilenceStopMinutes > 0
            && Runs.SilenceStopMinutes <= Runs.SilenceNoteMinutes =>
            "The second silence must be longer than the first.",
        _ when Runs.ReleaseEndedRunsAfterDays < 0 =>
            "The number of days must be 0 or more. 0 means ended runs are never released.",
        _ when Judge.TimeLimitMinutes < 1 =>
            "The conflict judge's time limit must be 1 minute or more.",
        _ => null,
    };

    /// <summary>Why the chat pair cannot be saved, checked as one choice of two settings.</summary>
    private string? WhyChatRefused()
    {
        var agent = !string.IsNullOrWhiteSpace(Chat.Agent);
        var model = !string.IsNullOrWhiteSpace(Chat.Model);

        return agent == model
            ? null
            : "Choose both an agent and a model for chat, or neither.";
    }

    /// <summary>Why the list of checkouts cannot be saved, checked across the whole list.</summary>
    private string? WhyProjectsRefused()
    {
        var paths = new List<string>();

        foreach (var path in Computer.HomeRepositories)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return "A project's checkout path is blank.";
            }

            var full = Path.GetFullPath(path.Trim());

            if (paths.Contains(full, StringComparer.OrdinalIgnoreCase))
            {
                return $"{full} is listed twice. Each project needs its own checkout.";
            }

            paths.Add(full);
        }

        if (Computer.PickedBranches is null)
        {
            return "The computer's picked branches are missing.";
        }

        var picked = new List<string>();

        foreach (var pick in Computer.PickedBranches)
        {
            if (string.IsNullOrWhiteSpace(pick.Branch))
            {
                return "A project's branch cannot be blank. Pick a branch, or pick the default branch.";
            }

            if (string.IsNullOrWhiteSpace(pick.Path))
            {
                return "A picked branch has no checkout path.";
            }

            var full = Path.GetFullPath(pick.Path.Trim());

            if (picked.Contains(full, StringComparer.OrdinalIgnoreCase))
            {
                return $"{full} has two branches picked. Pick one.";
            }

            picked.Add(full);
        }

        return null;
    }
}
