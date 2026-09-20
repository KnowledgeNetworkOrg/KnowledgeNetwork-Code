using System.Text;
using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Agents;

/// <summary>
/// What each agent step is told to do.
/// </summary>
/// <remarks>
/// Four prompts, one per agent step, sharing a header that states the card. The rules repeated
/// in each are not belt-and-braces: an agent told what it may not do produces a cleaner refusal
/// than one that discovers it by being denied halfway through.
/// <para>
/// Every step ends by asking for an <c>Assumptions:</c> line. That is the cheapest answer this
/// project has to its own worst failure mode — an agent that cannot ask a question guesses
/// instead, and a guess nobody wrote down is only found by reading the diff.
/// </para>
/// </remarks>
public static class AgentPrompts
{
    /// <summary>Enough of an issue for any real card, without letting one enormous one dominate.</summary>
    private const int MaxBodyLength = 20_000;

    /// <summary>
    /// How much of the change a review is handed.
    /// </summary>
    /// <remarks>
    /// Larger than the other limits because the change itself is what is being judged. A reviewer
    /// that cannot see it can only guess, and the working copy is right there for whatever does
    /// not fit.
    /// </remarks>
    private const int MaxChangeLength = 60_000;

    private const int MaxCommentLength = 2_000;

    /// <summary>The last few, because a long thread's conclusion sits at the end.</summary>
    private const int MaxComments = 10;

    /// <summary>
    /// What replaces the change when it is longer than a reviewer can be handed, saying where to
    /// find the rest rather than leaving the reviewer to assume it has seen everything.
    /// </summary>
    private const string TruncatedChange = "(...truncated — read the changed files directly)";

    /// <summary>
    /// Everything a prompt is built from beyond the card itself, gathered by whoever runs the step.
    /// </summary>
    /// <remarks>
    /// A plan step is handed none of the three; an edit or check step only <see cref="Previous"/>.
    /// <see cref="Plan"/> and <see cref="Change"/> are the review step's material, read back out of
    /// git rather than held in memory.
    /// </remarks>
    public sealed record PromptInput(string Previous, string Plan = "", string Change = "");

    /// <summary>The prompt for a step, chosen by its kind.</summary>
    /// <remarks>
    /// The one place the mapping from <see cref="RunStepKind"/> to prompt lives, so the engine and
    /// its tests cannot disagree about what a step is told. A kind with no prompt — prepare, approve
    /// and land are performed by the tool or a person, never the agent — is a programming error.
    /// </remarks>
    public static string For(RunStepKind kind, TaskBrief brief, PromptInput input) => kind switch
    {
        RunStepKind.Plan => Plan(brief),
        RunStepKind.Edit => Edit(brief, input.Previous),
        RunStepKind.Check => Check(brief, input.Previous),
        RunStepKind.Review => Review(brief, input.Plan, input.Previous, input.Change),
        _ => throw new ArgumentOutOfRangeException(
            nameof(kind), kind, "Only plan, edit, check and review steps run here."),
    };

    public static string Plan(TaskBrief brief) =>
        $"""
        {Header(brief)}

        Do this now: work out how to do the task, and produce a plan.

        Rules for this step:
        - Read whatever you need to. Do NOT create, edit or delete any file.
        - Do not run git, the GitHub CLI or docker. They are denied to you, and every one of
          those actions is performed by the tool rather than by you.

        Reply with:
        1. A short numbered plan, one line per step.
        2. A line beginning "Files:" listing the files you expect to change.
        3. A line beginning "Out of scope:" naming what this card must not change, taken from the
           card where it says so. Write "Out of scope: nothing stated" if it does not.
        4. A line beginning "Verify:" stating one end-to-end check that would show the change
           works — something a person could observe, not only "tests pass" — followed by the
           exact build and test commands on the next lines.
        5. A line beginning "Assumptions:" naming anything the card left ambiguous and what you
           decided to assume. Write "Assumptions: none" if there were none.
        """;

    public static string Edit(TaskBrief brief, string plan) =>
        $"""
        {Header(brief)}

        This is the plan you produced for this task:

        <plan>
        {Trim(plan, MaxBodyLength)}
        </plan>

        Do this now: make the changes.

        Rules for this step:
        - Edit files. That is the only thing you do.
        - Do not run git, the GitHub CLI or docker. The tool commits, pushes and opens the pull
          request; you never do.
        - Follow the conventions of the code you are changing.
        - Keep the change to what the card asked for. Anything else belongs on another card.

        Reply with:
        1. A short summary of what you changed and why, in plain sentences.
        2. A line beginning "Assumptions:" naming anything you had to decide for yourself.
        """;

    public static string Check(TaskBrief brief, string summary) =>
        $"""
        {Header(brief)}

        This is what was just changed in this working copy:

        <summary>
        {Trim(summary, MaxBodyLength)}
        </summary>

        Do this now: work out how this repository builds and tests itself, and run it.

        Look for a solution or project file, a package manifest, a build script, or
        instructions in README or CONTRIBUTING. Build, then run the tests, for the part of the
        repository this change touched.

        Rules for this step:
        - Do not run git, the GitHub CLI or docker.
        - You may fix a mistake in the change if the build or a test fails because of it. Do not
          start new work.

        Reply with:
        1. PASS or FAIL on the first line, by itself. PASS only if the build and the tests you
           ran both succeeded.
        2. If FAIL, one line naming what failed.
        3. The commands you ran, one per line.
        """;

    /// <summary>
    /// The prompt for the step that judges the change against the card.
    /// </summary>
    /// <remarks>
    /// A fresh session with no memory of the run, handed the spec rather than the history: the
    /// card, the plan that restated it, the step before this one and the whole change. It reports
    /// and edits nothing, so its commit never carries files. A review never stops a run whichever
    /// verdict it gives; only a reply with no verdict at all fails the step.
    /// </remarks>
    public static string Review(TaskBrief brief, string plan, string previous, string change) =>
        $"""
        {Header(brief)}

        This is the plan this run produced:

        <plan>
        {Trim(plan, MaxBodyLength)}
        </plan>

        This is what the agent step before this one said:

        <previous-step>
        {Trim(previous, MaxBodyLength)}
        </previous-step>

        This is everything that changed since the run started, as a diff:

        <change>
        {Cut(change, MaxChangeLength, TruncatedChange)}
        </change>

        Do this now: review this change as the implementation of the card. Check that every requirement and every "Done when" line in the card is implemented, the tests the card lists exist, and nothing outside the card's scope changed. Report gaps, not style preferences.

        Rules for this step:
        - Read whatever you need to. Do NOT create, edit or delete any file.
        - Do not run git, the GitHub CLI or docker. They are denied to you.

        Reply with:
        1. PASS, MINOR or REVISE on the first line, by itself. PASS: no Must fix findings. MINOR: only Optional findings worth reading. REVISE: at least one Must fix finding.
        2. A heading "Must fix:" and a numbered list. Only gaps that affect correctness or a requirement the card states. Each names the file and line, and either quotes the card line it breaks or states the exact behaviour that goes wrong. Write "none" if there are none.
        3. A heading "Optional:" and a numbered list of everything else. A finding that cannot meet the Must fix rule goes here.
        4. A line beginning "Assumptions:" naming anything you had to decide for yourself.
        """;

    private static string Header(TaskBrief brief)
    {
        var card = brief.CardNumber is { } number ? $"#{number}" : "a card with no issue behind it";

        var text = new StringBuilder()
            .AppendLine($"You are working inside a checked-out copy of the repository {brief.Repository}.")
            .AppendLine("The whole repository is in the current directory.")
            .AppendLine()
            .AppendLine($"Your task is {card}, below.")
            .AppendLine()
            .AppendLine($"<card title=\"{brief.Title}\">");

        if (brief.Body.Length > 0)
        {
            text.AppendLine(Trim(brief.Body, MaxBodyLength));
        }
        else
        {
            text.AppendLine("(The card has no description. Its title is all there is.)");
        }

        text.AppendLine("</card>");

        foreach (var comment in brief.Comments.TakeLast(MaxComments))
        {
            text
                .AppendLine()
                .AppendLine($"<comment from=\"{comment.Author}\" on=\"{comment.WrittenAt:yyyy-MM-dd}\">")
                .AppendLine(Trim(comment.Body, MaxCommentLength))
                .AppendLine("</comment>");
        }

        return text.ToString().TrimEnd();
    }

    private static string Trim(string text, int limit) => Cut(text, limit, "(...truncated)");

    private static string Cut(string text, int limit, string note) =>
        text.Length <= limit ? text : text[..limit] + "\n\n" + note;
}
