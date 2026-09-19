using System.Text;
using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Agents;

/// <summary>
/// A card turned into something an agent can act on.
/// </summary>
/// <remarks>
/// <b>This is the piece that most decides whether results are any good, and the hardest to get
/// right before watching real runs.</b> So it is deliberately thin: the card's own words, its
/// comments, and nothing about the repository's conventions. Everything a person is tempted to
/// add here is a guess until there are real runs to compare it against.
/// </remarks>
public sealed record TaskBrief
{
    /// <summary>The repository as <c>owner/name</c>.</summary>
    public required string Repository { get; init; }

    public int? CardNumber { get; init; }

    public required string Title { get; init; }

    public string? Url { get; init; }

    /// <summary>The issue's text. Empty for a card with no issue behind it.</summary>
    public string Body { get; init; } = "";

    public IReadOnlyList<IssueComment> Comments { get; init; } = [];
}

/// <summary>Turns a run's card into a brief, fetching the issue's words if there are any.</summary>
public interface ITaskBriefBuilder
{
    Task<TaskBrief> BuildAsync(Run run, CancellationToken cancellationToken = default);
}

public sealed class TaskBriefBuilder(IGitHubIssueReader issues) : ITaskBriefBuilder
{
    public async Task<TaskBrief> BuildAsync(Run run, CancellationToken cancellationToken = default)
    {
        var brief = new TaskBrief
        {
            Repository = run.Repository,
            CardNumber = run.CardNumber,
            Title = run.CardTitle,
            Url = run.CardUrl,
        };

        if (run.CardNumber is not { } number)
        {
            // A draft card has no issue behind it, so its title is all there is. That is thin but
            // it is not nothing, and refusing to run would be worse.
            return brief;
        }

        var issue = await issues.ReadAsync(run.Repository, number, cancellationToken);

        return issue is null
            ? brief
            : brief with
            {
                Title = issue.Title.Length > 0 ? issue.Title : brief.Title,
                Url = issue.Url.Length > 0 ? issue.Url : brief.Url,
                Body = issue.Body,
                Comments = issue.Comments,
            };
    }
}

/// <summary>
/// What each agent step is told to do.
/// </summary>
/// <remarks>
/// Three prompts, one per agent step, sharing a header that states the card. The rules repeated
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

    private const int MaxCommentLength = 2_000;

    /// <summary>The last few, because a long thread's conclusion sits at the end.</summary>
    private const int MaxComments = 10;

    public static string Understand(TaskBrief brief) =>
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

    public static string Change(TaskBrief brief, string plan) =>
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

    private static string Trim(string text, int limit) =>
        text.Length <= limit ? text : text[..limit] + "\n\n(...truncated)";
}
