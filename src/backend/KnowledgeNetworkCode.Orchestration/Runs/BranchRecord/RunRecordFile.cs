using System.Globalization;
using System.Text;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;

/// <summary>
/// A run's account of itself, written into its own working copy as one readable page.
/// </summary>
/// <remarks>
/// <b>It is a rendering, never a source.</b> The whole file is rebuilt from the <see cref="Run"/>
/// before every step's commit and overwritten, and nothing ever reads it back. Two things follow,
/// and both are the reason it is done this way: the agent works in this same folder and may edit or
/// delete the file, and a file rebuilt in full repairs itself at the very next step; and there is
/// no second copy of the truth that can quietly drift away from the first.
/// <para>
/// It exists because a merged run's step commits no longer survive. The repository squash-merges,
/// which replaces a pull request's commits with one combined commit, so the account that used to be
/// spread across a run's commit messages now lives only on the pull request's page
/// (<c>docs/ADR-003-steps-pushed-and-runs-resumed.md</c>, corrected 2026-09-17). This puts the whole
/// run on one page on its branch <em>while it is still working</em>, and clears it away again when
/// the pull request is opened, so nothing reaches <c>main</c>.
/// </para>
/// </remarks>
public interface IRunRecordFile
{
    /// <summary>
    /// Where the file sits inside the working copy, spelled the way git names a path.
    /// </summary>
    /// <remarks>
    /// Relative and forward-slashed, because its one caller hands it straight to git as a pathspec.
    /// One file per run, named by the run's own id, so two runs can never write the same path and a
    /// conflict on it is not possible.
    /// </remarks>
    string PathOf(Run run);

    /// <summary>Rebuilds the file in full, creating its folder if it is not there yet.</summary>
    /// <remarks>
    /// <b>Never throws.</b> A run must not fail because a bookkeeping file could not be written —
    /// the same rule <see cref="IStepCommits.PushAsync"/> already follows, for the same reason.
    /// </remarks>
    Task WriteAsync(Run run, string directory, CancellationToken cancellationToken = default);

    /// <summary>Deletes the file if it is there, and does nothing quietly if it is not.</summary>
    /// <remarks><b>Never throws</b>, for the reason given on <see cref="WriteAsync"/>.</remarks>
    Task RemoveAsync(Run run, string directory, CancellationToken cancellationToken = default);
}

public sealed class RunRecordFile(ILogger<RunRecordFile> logger) : IRunRecordFile
{
    /// <summary>
    /// The folder a run keeps the tool's own bookkeeping in, inside the working copy.
    /// </summary>
    /// <remarks>
    /// Deliberately <b>not</b> in <c>.gitignore</c>: the record under it is committed on purpose, so
    /// that the branch on GitHub carries it. What keeps it from being mistaken for work the run did
    /// is a path filter on the questions <see cref="StepCommits"/> asks git: only
    /// <see cref="RunsFolder"/> is left out, and the rest of this folder is not.
    /// </remarks>
    public const string Folder = ".kncode";

    /// <summary>
    /// The folder a run keeps its own record and step files in, below <see cref="Folder"/>.
    /// </summary>
    /// <remarks>
    /// Named once here so that the change checks' exclusion, the record's path and the step files'
    /// folder cannot drift apart.
    /// </remarks>
    public const string RunsFolder = $"{Folder}/runs";

    public string PathOf(Run run) => RelativePathOf(run);

    /// <summary>
    /// <see cref="PathOf"/> for a caller with no record file in hand, such as a retry putting the
    /// page back from a commit.
    /// </summary>
    public static string RelativePathOf(Run run) => $"{RunsFolder}/{run.Id}.md";

    public async Task WriteAsync(
        Run run,
        string directory,
        CancellationToken cancellationToken = default)
    {
        var file = FullPath(run, directory);

        try
        {
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(file)!);

            // Written whole rather than appended to, which is what makes the agent unable to break
            // it for longer than one step.
            await File.WriteAllTextAsync(file, Render(run), cancellationToken);
        }
        catch (Exception ex) when (DiskErrors.Includes(ex))
        {
            logger.LogWarning(ex, "Run {RunId} could not write its record to {File}", run.Id, file);
        }
    }

    public Task RemoveAsync(
        Run run,
        string directory,
        CancellationToken cancellationToken = default)
    {
        var file = FullPath(run, directory);

        try
        {
            // Already quiet about a file that is not there. What it is not quiet about is a folder
            // that is not there, which means the same thing to everyone above: nothing to remove.
            File.Delete(file);
        }
        catch (Exception ex) when (DiskErrors.Includes(ex))
        {
            logger.LogWarning(ex, "Run {RunId} could not remove its record at {File}", run.Id, file);
        }

        return Task.CompletedTask;
    }

    private static string FullPath(Run run, string directory) =>
        Path.Combine(directory, RunsFolder, $"{run.Id}.md");

    /// <summary>
    /// The whole page, built from the run record and nothing else — no git, no agent output.
    /// </summary>
    private static string Render(Run run)
    {
        // Resolved once: it names the agent in the opening line, and decides whether a step also
        // names its own below.
        var agents = RunAgents.Performed(run);
        var mixed = agents.Count > 1;

        var lines = new List<string>
        {
            $"# Run {run.Id}",
            "",
            $"{Working(agents)} inside an isolated copy of the repository.",
            "This file is written by the tool, never by the agent, and is rebuilt in full before every",
            "step's commit. It is removed when the pull request is opened, so it never reaches `main`.",
            "",
            "| | |",
            "| --- | --- |",
            $"| Card | {Card(run)} |",
        };

        // A run that has not been prepared yet has no branch to name, and a row naming an empty one
        // reads as a fact rather than as an absence.
        if (run.Branch is { Length: > 0 } branch)
        {
            lines.Add($"| Branch | {branch} |");
        }

        if (CutFrom(run) is { } origin)
        {
            lines.Add($"| Cut from | {origin} |");
        }

        lines.Add($"| Started | {Moment(run.StartedAt)} UTC |");
        lines.Add("");
        lines.Add("## Steps");

        // Numbered from 1 by position, whatever the list is. A run carries any number of steps in
        // any order, including repeated ones (ADR-004), so nothing here may assume five, and the
        // position rather than the name is what tells two steps of the same name apart.
        for (var position = 0; position < run.Steps.Count; position++)
        {
            var step = run.Steps[position];

            lines.Add("");
            lines.Add(
                $"### {position + 1}. {step.Name.ToLowerInvariant()} — {Performer(mixed, run, step)} — {StateOf(run, step)}");

            var facts = Facts(step);

            if (facts.Count > 0)
            {
                lines.Add("");
                lines.AddRange(facts);
            }
        }

        return string.Join("\n", lines) + "\n";
    }

    /// <summary>
    /// What is known about one step: when it ran and what it ended on, what its agent ran with, then
    /// its one sentence.
    /// </summary>
    /// <remarks>
    /// Everything here is omitted rather than written empty. A step that has not started has no
    /// times, a step that has written no commit has no commit line, and the step being committed
    /// right now has neither a commit nor a sentence — both are produced by the very commit that
    /// carries this file, and the next step's rebuild fills them in.
    /// </remarks>
    private static IReadOnlyList<string> Facts(RunStep step)
    {
        var found = new List<string>();
        var first = new StringBuilder();

        if (When(step) is { } when)
        {
            first.Append(when);
        }

        if (step.Commit is { Length: > 0 } commit)
        {
            if (first.Length > 0)
            {
                first.Append(' ');
            }

            first.Append($"Commit `{Short(commit)}`.");
        }

        if (first.Length > 0)
        {
            found.Add(first.ToString());
        }

        // Only once the step has run: before that there is nothing it ran with, only what it asked
        // for, and the heading already names that.
        if (step.RanWith is { } ran)
        {
            found.Add($"Ran with {RunAgents.Describe(ran)}.");
        }

        if (step.Detail is { Length: > 0 } detail)
        {
            found.Add(detail);
        }

        return found;
    }

    private static string? When(RunStep step)
    {
        if (step.StartedAt is not { } started)
        {
            return null;
        }

        if (step.FinishedAt is not { } finished)
        {
            return $"Started {Clock(started)} UTC.";
        }

        var seconds = (step.DurationSeconds ?? 0).ToString("0.0", CultureInfo.InvariantCulture);

        return $"{Clock(started)}–{Clock(finished)} UTC ({seconds}s).";
    }

    /// <summary>
    /// The branch and commit this run was cut from, or null until there is one to name.
    /// </summary>
    /// <remarks>
    /// Kept off the page until <c>prepare</c> has actually succeeded. Before that the two fields are
    /// empty because nothing has been cut yet, and a row saying so would be inventing an origin.
    /// </remarks>
    private static string? CutFrom(Run run)
    {
        var prepared = run.Steps.Any(step =>
            step.Kind == RunStepKind.Prepare && step.State == RunStepState.Succeeded);

        if (!prepared
            || run.BaseBranch is not { Length: > 0 } branch
            || run.BaseCommit is not { Length: > 0 } commit)
        {
            return null;
        }

        return $"{branch} at {Short(commit)}";
    }

    private static string Card(Run run)
    {
        var named = run.CardNumber is { } number ? $"{run.Repository}#{number}" : run.Repository;

        return run.CardTitle is { Length: > 0 } title ? $"{named} — {title}" : named;
    }

    /// <summary>
    /// Who is working the card, for the record's opening line: "The agent claude is working this
    /// card", or every name when the steps disagree.
    /// </summary>
    /// <remarks>
    /// Named once here rather than on every step, because a step's own heading only names its agent
    /// when the steps disagree — see <see cref="Performer"/>. With no agent step to name, it still
    /// says an agent rather than the tool, because the rest of the sentence says the tool never edits.
    /// </remarks>
    private static string Working(IReadOnlyList<string> agents) => agents.Count switch
    {
        0 => "An agent is working this card",
        1 => $"The agent {agents[0]} is working this card",
        _ => $"The agents {RunAgents.Join(agents)} are working this card",
    };

    /// <summary>
    /// One step's performer as the heading spells it: "agent", or "agent (opencode)" when the run's
    /// steps disagree about which agent performed them.
    /// </summary>
    /// <remarks>
    /// The agent is named per step only when the run's steps disagree — when they agree it is named
    /// once in the opening line — and a tool step has no agent to name at all. The version, model
    /// and effort are not here but on the step's own "Ran with" line, see <see cref="Facts"/>.
    /// </remarks>
    private static string Performer(bool mixed, Run run, RunStep step)
    {
        var word = Word(step.Performer);

        return mixed && step.Performer == RunPerformer.Agent
            ? $"{word} ({RunAgents.Of(run, step)})"
            : word;
    }

    /// <summary>
    /// A step's state as the heading spells it: its own word, except "skipped" for a waiting step of a
    /// run that has ended, which nothing stores (ADR-009 §7).
    /// </summary>
    private static string StateOf(Run run, RunStep step) =>
        step.State == RunStepState.Waiting && run.State.IsEnded()
            ? "skipped"
            : Word(step.State);

    /// <summary>
    /// A state or a performer as the plain words it already carries: <c>FixRequested</c> is
    /// "fix requested".
    /// </summary>
    /// <remarks>
    /// Taken from the name rather than switched on, so a word already on the enum — <c>person</c>
    /// arrived with the approval kind — appears here without this file being touched.
    /// </remarks>
    private static string Word<T>(T value) where T : struct, Enum
    {
        var name = value.ToString()!;
        var words = new StringBuilder(name.Length + 4);

        for (var index = 0; index < name.Length; index++)
        {
            if (index > 0 && char.IsUpper(name[index]))
            {
                words.Append(' ');
            }

            words.Append(char.ToLowerInvariant(name[index]));
        }

        return words.ToString();
    }

    private static string Moment(DateTimeOffset moment) =>
        moment.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static string Clock(DateTimeOffset moment) =>
        moment.ToUniversalTime().ToString("HH:mm", CultureInfo.InvariantCulture);

    private static string Short(string commit) => commit.Length > 7 ? commit[..7] : commit;
}
