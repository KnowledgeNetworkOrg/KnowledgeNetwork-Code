using KnowledgeNetwork.Orchestration.Agents;

namespace KnowledgeNetwork.Orchestration.Runs.RunModel;

/// <summary>What one agent step amounted to.</summary>
public sealed record AgentStepResult
{
    public required bool Succeeded { get; init; }

    /// <summary>
    /// One sentence a person can read without opening anything. This is what the board shows.
    /// </summary>
    public required string Detail { get; init; }

    /// <summary>The commit this step ended in, when it managed to write one.</summary>
    public string? Commit { get; init; }

    /// <summary>The agent's own id for this conversation, when it announced one.</summary>
    public string? SessionId { get; init; }

    /// <summary>What the agent actually ran with: its program and version, model and effort.</summary>
    public StepRanWith? RanWith { get; init; }

    public AgentOutcome Outcome { get; init; }

    /// <summary>
    /// What a Review step's reviewer pressed as its verdict. Null for every other kind, and for a
    /// review that gave none.
    /// </summary>
    /// <remarks>
    /// The verdict is the button's, not the reply's (ADR-010 §1). Handed back rather than left in
    /// the step's sentence, because the review loop decides by it (ADR-008): a REVISE goes round
    /// again, and anything else lets the run move on.
    /// </remarks>
    public ReviewVerdict? Verdict { get; init; }

    /// <summary>
    /// The findings and answers the step pressed, when its presses count. Null for a step offered no
    /// finding buttons, and for one that did not finish.
    /// </summary>
    public StepFindings? Findings { get; init; }

    /// <summary>
    /// What a Check step's agent pressed with <c>submit_check</c>: PASS, FAIL or BLOCKED (#420). Null
    /// for every other kind, for a check that pressed none, and for an agent that did not finish.
    /// </summary>
    /// <remarks>
    /// Handed back because the loop that owns the Check decides by it (ADR-008): a FAIL goes round,
    /// a Fix and another Check; once the loop has no rounds left, or the check says BLOCKED, it stops at a
    /// Decide step. A check with no verdict fails the run at once, since running it again would not
    /// change anything.
    /// </remarks>
    public CheckVerdict? CheckVerdict { get; init; }

    /// <summary>
    /// A question the step raised by ending its reply with a <c>FLAG:</c> line, or null when it did
    /// not. Carries the category the reply named (an unknown one read as <c>ambiguous</c>) and the
    /// one question it asked. Reported for a Review or a Fix; only the review loop turns it into a
    /// decision (<see cref="LoopRules"/>).
    /// </summary>
    public Flag? Flag { get; init; }

    /// <summary>
    /// Whether a repeat review marked one of its Must fix findings with <c>(again)</c>, saying it
    /// repeats a finding that was under Must fix earlier in the review thread it was handed (#212,
    /// #309): one that was only under Optional or Nit before is new, not a repeat. Another round
    /// will not change it, so the coordinator asks the person rather than sending the loop round.
    /// </summary>
    public bool HadNoProgress { get; init; }

    /// <summary>
    /// The locked files this step's commit changed, which a person must allow or drop before the
    /// change is published (ADR-010, addendum of 2026-10-13). Empty when it changed none.
    /// </summary>
    public IReadOnlyList<string> Held { get; init; } = [];

    /// <summary>
    /// The files a Review or a Check left in the working copy besides its record and words, which
    /// were committed apart from it (ADR-013 §5). Empty for every other step and for one that left
    /// nothing.
    /// </summary>
    public IReadOnlyList<string> FilesCommittedApart { get; init; } = [];
}

/// <summary>The fixed list a FLAG line may name, decided now because extending it is the costly part.</summary>
public static class FlagCategories
{
    /// <summary>The categories, in the order the prompt lists them.</summary>
    public static readonly string[] Names =
        ["conflict", "scope", "ambiguous", "test-contract", "adr", "risky", "unverifiable"];

    /// <summary>
    /// The category a reply named, or <c>ambiguous</c> when it named none of these.
    /// </summary>
    public static string Read(string category) =>
        Array.Find(Names, name => string.Equals(name, category, StringComparison.OrdinalIgnoreCase))
        ?? "ambiguous";
}

/// <summary>A question a reviewer or a fixer raised in its reply, read line by line off the reply.</summary>
public sealed record Flag
{
    public required string Category { get; init; }

    public required string Question { get; init; }
}

/// <summary>The three answers a check may give.</summary>
public enum CheckVerdict
{
    /// <summary>The build and the tests it ran both succeeded.</summary>
    Pass,

    /// <summary>The build or a test failed.</summary>
    Fail,

    /// <summary>
    /// Something outside the change stopped the build or the tests: the machine, a missing tool or
    /// SDK, the network. No fix is tried, because the agent cannot fix the machine.
    /// </summary>
    Blocked,
}

/// <summary>The three answers a reviewer may give, in the order the prompt lists them.</summary>
public enum ReviewVerdict
{
    /// <summary>No Must fix finding and no Optional finding. Nits may remain.</summary>
    Pass,

    /// <summary>No Must fix finding, and at least one Optional finding.</summary>
    Minor,

    /// <summary>At least one Must fix finding.</summary>
    Revise,
}
