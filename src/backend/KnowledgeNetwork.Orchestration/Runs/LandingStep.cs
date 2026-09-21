using System.Security;
using System.Text;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>What landing a run amounted to.</summary>
public sealed record LandingResult
{
    public required bool Succeeded { get; init; }

    /// <summary>
    /// One sentence a person can read without opening anything. This is what the board shows.
    /// </summary>
    public required string Detail { get; init; }

    public int? PullRequestNumber { get; init; }

    public string? PullRequestUrl { get; init; }
}

/// <summary>
/// The <c>land</c> step: publishes what the other steps built.
/// </summary>
/// <remarks>
/// Always the last step, and the second of the two the tool performs itself. Whether to open a
/// pull request, what to put in it and when, are decisions made by code we wrote — the agent is
/// denied git and the GitHub CLI at launch, so it could not do any of this if it wanted to.
/// <para>
/// <b>It commits nothing of the run's own work.</b> <c>ADR-001-step-commits.md</c> is explicit that
/// <c>prepare</c> and <c>land</c> bracket the work rather than doing it, and that still holds. The
/// one commit this step writes carries no work at all: it removes the run's bookkeeping — the
/// readable record and the folder of the steps' own words — once the pull request carries the same
/// account (<c>ADR-007-step-words-live-in-files.md</c> §7).
/// </para>
/// </remarks>
public interface ILandingStep
{
    Task<LandingResult> RunAsync(Run run, CancellationToken cancellationToken = default);
}

public sealed class LandingStep(
    IGitRunner git,
    IStepCommits commits,
    IRunRecordFile record,
    IPullRequestClient pullRequests,
    ILogger<LandingStep> logger) : ILandingStep
{
    /// <summary>
    /// Longer than an ordinary git command, because this one talks to GitHub. A run's branch
    /// carries only its own commits onto a repository that already holds everything underneath
    /// them, so this is generous rather than necessary.
    /// </summary>
    private static readonly TimeSpan PushTimeout = TimeSpan.FromMinutes(5);

    public async Task<LandingResult> RunAsync(Run run, CancellationToken cancellationToken = default)
    {
        if (run.Directory is not { Length: > 0 } directory
            || run.Branch is not { Length: > 0 } branch
            || run.BaseBranch is not { Length: > 0 } baseBranch
            || run.BaseCommit is not { Length: > 0 } baseCommit)
        {
            return Failed("There is no branch to publish, because the working copy was never made.");
        }

        // A run that failed must not open a pull request at all. Nothing above this calls landing
        // after a failure, and the guard is here anyway: this is the one step that makes work
        // public, so it states its own condition rather than trusting its caller to have.
        // Every step except the last, which is always landing itself.
        if (run.Steps.SkipLast(1).FirstOrDefault(step => step.State == RunStepState.Failed) is { } broken)
        {
            return Failed(
                $"Nothing was published, because the {Name(broken.Name)} step failed. "
                + "The branch is on GitHub without a pull request.");
        }

        DiffSize size;

        try
        {
            // Asked of the working copy rather than inferred from what the agent said. What a run
            // changed cannot be read off an agent's output — whether a model edits through the
            // shell or through the file tools is the model's own habit — so the guard that stops
            // an empty pull request has to be a real question put to git.
            size = await commits.MeasureAsync(directory, baseCommit, "HEAD", cancellationToken);
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not be measured before landing", run.Id);

            return Failed(
                $"What this run changed could not be worked out, so nothing was published. {ex.Explanation}");
        }

        if (size.IsNothing)
        {
            // Not a failure. A run can legitimately end with the code exactly as it started — a
            // change undone by the check step, or edits that cancel out — and calling that broken
            // would be a lie. Saying nothing at all would be a quieter one: a board showing a
            // finished run with no pull request and no reason is a board nobody can read.
            logger.LogInformation("Run {RunId} had nothing to publish", run.Id);

            return new LandingResult
            {
                Succeeded = true,
                Detail =
                    "No pull request was opened, because the run ended with the code exactly as it "
                    + "started. There is nothing for anyone to review. The branch is on GitHub "
                    + "without a pull request.",
            };
        }

        try
        {
            // --set-upstream so that anyone opening the working copy by hand afterwards finds a
            // branch that knows where it belongs.
            await git.RunAsync(
                directory,
                ["push", "--set-upstream", "origin", branch],
                PushTimeout,
                cancellationToken);
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not push {Branch}", run.Id, branch);

            return Failed(
                $"The branch could not be pushed to GitHub, so nothing was published. {ex.Explanation}");
        }

        IReadOnlyList<string> assumptions;

        try
        {
            assumptions = await AssumptionsInAsync(run, directory, cancellationToken);
        }
        catch (GitCommandException ex)
        {
            // The branch is already on GitHub by now. A pull request without its assumptions list
            // is far better than telling the owner that a published run failed.
            logger.LogWarning(ex, "Run {RunId} could not gather its assumptions", run.Id);

            assumptions = [];
        }

        PullRequest opened;

        try
        {
            opened = await pullRequests.OpenAsync(
                new NewPullRequest
                {
                    Repository = run.Repository,
                    Head = branch,
                    Base = baseBranch,
                    Title = Title(run),
                    Body = Body(run, size, baseBranch, assumptions),
                },
                cancellationToken);
        }
        catch (GitHubCliException ex)
        {
            logger.LogWarning(ex, "Run {RunId} pushed {Branch} but could not open a pull request", run.Id, branch);

            // Deliberately says that the work is safe. On a board this failure and the one above
            // would otherwise look the same, and they are not: here everything the run did is
            // already on GitHub and only the request to review it is missing.
            return Failed(
                $"The branch {branch} is on GitHub, but the pull request could not be opened, so "
                + $"nobody has been asked to review it: {ex.Message}");
        }

        // Only now, with the pull request open and already carrying the whole account of the run.
        await ClearRecordAsync(run, directory, branch, opened.Number, cancellationToken);

        return new LandingResult
        {
            Succeeded = true,
            Detail = $"Pushed {branch} and opened pull request #{opened.Number}, carrying {size.Describe()}.",
            PullRequestNumber = opened.Number,
            PullRequestUrl = opened.Url,
        };
    }

    /// <summary>
    /// Takes the run's own bookkeeping off the branch, now that the pull request carries the same
    /// account: the record page and the folder of step files, together.
    /// </summary>
    /// <remarks>
    /// <b>Last, and only once the pull request is open.</b> If the pull request cannot be opened,
    /// the run's account stays on the branch where somebody can still read it; if the removal
    /// cannot be pushed, the pull request already holds everything and what is left behind is
    /// harmless. Doing it the other way round would trade a readable failure for an unreadable one.
    /// <para>
    /// Because both are added partway along the branch and removed before the end, the pull
    /// request's overall diff shows nothing for either — they are in neither the branch's first
    /// state nor its last. That is the intended result rather than an accident of ordering.
    /// </para>
    /// <para>
    /// Nothing here can fail the landing. The work is public by the time this runs, and leftover
    /// bookkeeping is not a reason to tell anyone that a published run failed.
    /// </para>
    /// </remarks>
    private async Task ClearRecordAsync(
        Run run,
        string directory,
        string branch,
        int number,
        CancellationToken cancellationToken)
    {
        try
        {
            await record.RemoveAsync(run, directory, cancellationToken);
            RemoveStepFiles(run, directory);

            // Both paths, so the one commit says the page and the folder are gone and nothing else
            // moved. A missing path is only logged by the writer, never raised.
            //
            // Staged whether or not the folder is still on disk: what needs clearing is what the
            // branch carries, and the agent may have deleted the folder itself.
            var cleared = new List<string> { record.PathOf(run), StepFiles.FolderOf(run) };

            await commits.WriteAsync(
                new StepCommitRequest
                {
                    Directory = directory,
                    Subject = $"Remove the run record now that #{number} carries it",
                    Body =
                        "The run kept a readable account of itself on this branch while it was "
                        + "working. The pull request now carries the same account, so the file and "
                        + "the steps' own words are cleared away here and never reach the branch "
                        + "this merges into.",

                    StageEverything = false,
                    AlsoStage = cleared,
                    Trailers = [new("Run-Id", run.Id), new("Outcome", "succeeded")],
                },
                cancellationToken);

            await commits.PushAsync(directory, branch, cancellationToken);
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(
                ex,
                "Run {RunId} opened pull request #{Number} but could not clear its record away",
                run.Id,
                number);
        }
    }

    /// <summary>
    /// Deletes the folder the steps' files were written into, if it is there.
    /// </summary>
    /// <remarks>
    /// <b>Never throws</b>, for the reason the record's own removal is quiet: the work is public by
    /// now, and a leftover bookkeeping folder is not a reason to say a published run failed. The
    /// folder is deliberately not in <c>.gitignore</c> (ADR-007 §7), so what the commit stages
    /// afterwards is the deletion of files the branch really carried.
    /// </remarks>
    private void RemoveStepFiles(Run run, string directory)
    {
        try
        {
            var folder = FolderPath(run, directory);

            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or SecurityException)
        {
            logger.LogWarning(ex, "Run {RunId} could not clear its step files away", run.Id);
        }
    }

    private static string FolderPath(Run run, string directory) =>
        Path.Combine(directory, StepFiles.FolderOf(run).Replace('/', Path.DirectorySeparatorChar));

    private static LandingResult Failed(string detail) => new() { Succeeded = false, Detail = detail };

    private static string Name(string step) => step.ToLowerInvariant();

    /// <summary>The card's own title, because that is the sentence a person already recognises.</summary>
    private static string Title(Run run) =>
        run.CardTitle is { Length: > 0 } title ? title : $"Run {run.Id} on {run.Repository}";

    /// <summary>
    /// The pull request body: what the run did, what it had to guess, and how to read it back.
    /// </summary>
    /// <remarks>
    /// Written for a programmer looking at a picture beside the diff. Every fact in it comes from
    /// the run itself or from git.
    /// </remarks>
    private static string Body(
        Run run,
        DiffSize size,
        string baseBranch,
        IReadOnlyList<string> assumptions)
    {
        var body = new StringBuilder();

        // The steps this body names: everything but the landing step, and only those that said what
        // they did. Worked out once here, so the opening line and the list below cannot disagree
        // about which agents did the work.
        var listed = run.Steps
            .SkipLast(1)
            .Where(step => step.Detail is { Length: > 0 })
            .ToList();

        body.AppendLine(Opening(run, listed));
        body.AppendLine();

        if (run.CardNumber is { } number)
        {
            // The line GitHub itself reads. Merging this closes the issue, and the project's own
            // automation then moves the card to Done — a transition never written from here.
            body.AppendLine($"Closes #{number}");
            body.AppendLine();
        }

        body.AppendLine("## What the run did");
        body.AppendLine();

        foreach (var step in listed)
        {
            body.AppendLine(Line(run, step));
        }

        body.AppendLine();
        body.AppendLine("## What the agent assumed");
        body.AppendLine();

        if (assumptions.Count == 0)
        {
            body.AppendLine("It recorded nothing that it had to guess at.");
        }
        else
        {
            body.AppendLine(
                "An unattended agent is never allowed to stop and ask a question, so it is told at "
                + "every step to write down whatever the card left it to decide. This is that list, "
                + "read back out of its own commits. It is the part worth reading before the diff.");
            body.AppendLine();

            foreach (var assumption in assumptions)
            {
                body.AppendLine($"- {assumption}");
            }
        }

        body.AppendLine();
        body.AppendLine("## Reading it back");
        body.AppendLine();
        body.AppendLine(
            $"{size.Describe()}, on `{run.Branch}`, cut from `{baseBranch}` at `{run.BaseCommit![..7]}`.");
        body.AppendLine();
        body.AppendLine(
            "Every commit carries structured trailers — the run, the step, the card, the agent and "
            + "the outcome — so the history is queryable with git alone:");
        body.AppendLine();
        body.AppendLine("```");
        body.AppendLine(
            $"git log {run.BaseCommit[..7]}..{run.Branch} --format='%(trailers:only=true,unfold=true)'");
        body.AppendLine("```");

        return body.ToString();
    }

    /// <summary>
    /// The pull request's opening line, which names who did the work rather than calling it "a
    /// coding agent".
    /// </summary>
    /// <remarks>
    /// It counts only the steps <paramref name="listed"/>, so it never names an agent that appears
    /// on no line below. A run's steps can name different agents, so it names the one agent when
    /// they agree and names them all when they do not.
    /// </remarks>
    private static string Opening(Run run, IReadOnlyList<RunStep> listed)
    {
        var performed = RunAgents.Performed(run, listed);

        var who = performed.Count switch
        {
            // No listed step names an agent. An agent still did the editing, so the line says so
            // rather than crediting the tool with work the rest of the sentence says it never does.
            0 => "An agent did this card",
            1 => $"The agent {performed[0]} did this card",
            _ => $"The agents {RunAgents.Join(performed)} did this card",
        };

        return who
            + " inside an isolated copy of the repository. Every commit on the branch was written "
            + "by the tool rather than by the agent: the agent edits files and nothing else, and is "
            + "denied git, the GitHub CLI and docker while it works. Every step was pushed to GitHub "
            + "as soon as it finished, so the branch was readable there while the run was still "
            + "working.";
    }

    /// <summary>
    /// One "what the run did" line. An agent step names the agent that performed it, always: this
    /// list is where a reader sees who did what — once the step has run, the program's version, the
    /// model and the effort it ran with. A tool step has no agent to name.
    /// </summary>
    private static string Line(Run run, RunStep step) =>
        step.Performer == RunPerformer.Agent
            ? $"- **{Name(step.Name)}** ({RunAgents.Label(run, step)}) — {step.Detail}"
            : $"- **{Name(step.Name)}** — {step.Detail}";

    /// <summary>
    /// The guesses the agent wrote down, gathered out of each step's own file.
    /// </summary>
    /// <remarks>
    /// This is the project's answer to its worst failure mode. An agent that cannot ask a question
    /// guesses instead, and a guess nobody wrote down is only ever found by reading the diff line
    /// by line. Asking for the list at the end of every step turns a question a person would have
    /// been interrupted by into something they read at review, which is where they already are.
    /// <para>
    /// Read out of each step's commit rather than off disk (ADR-007), because the commit is the
    /// run's record and the copy on disk is a rendering an agent may have mangled. A step without a
    /// file contributes nothing, which is what an old run — whose words live in commit bodies —
    /// amounts to.
    /// </para>
    /// </remarks>
    private async Task<IReadOnlyList<string>> AssumptionsInAsync(
        Run run,
        string directory,
        CancellationToken cancellationToken)
    {
        var files = new List<string>();

        for (var position = 0; position < run.Steps.Count; position++)
        {
            var step = run.Steps[position];

            if (step.Commit is not { Length: > 0 } commit)
            {
                continue;
            }

            files.Add(await commits.FileAsync(
                directory, commit, StepFiles.PathOf(run, position, step), cancellationToken));
        }

        return AssumptionsIn(files);
    }

    /// <summary>The assumption lines found in the text of a run's step files.</summary>
    private static IReadOnlyList<string> AssumptionsIn(IReadOnlyList<string> files)
    {
        const string label = "Assumptions:";

        var found = new List<string>();

        foreach (var line in files.SelectMany(file => file.Split('\n')))
        {
            // An agent writes prose, so the label arrives decorated as often as not: a bullet in
            // front of it, bold markers around it, or both.
            var bare = line
                .Replace("**", "")
                .Replace("__", "")
                .TrimStart('-', '*', '#', '>', ' ', '\t')
                .Trim();

            if (!bare.StartsWith(label, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var said = bare[label.Length..].Trim(' ', '\t', ':', '*', '-');

            // "Assumptions: none" is the agent answering honestly, and is worth nothing to a
            // reviewer. Only an actual guess is worth carrying to the pull request.
            if (said.Length == 0
                || IsNone(said)
                || found.Contains(said, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            found.Add(said);
        }

        return found;
    }

    private static bool IsNone(string said)
    {
        var bare = said.Trim().TrimEnd('.', '!').Trim();

        return bare.Equals("none", StringComparison.OrdinalIgnoreCase)
            || bare.Equals("no assumptions", StringComparison.OrdinalIgnoreCase)
            || bare.Equals("nothing", StringComparison.OrdinalIgnoreCase);
    }
}
