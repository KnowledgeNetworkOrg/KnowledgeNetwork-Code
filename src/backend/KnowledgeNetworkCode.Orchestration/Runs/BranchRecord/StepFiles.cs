using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;

/// <summary>
/// Where one turn's words sit inside a working copy, named so a folder listing reads as the run's
/// shape.
/// </summary>
/// <remarks>
/// Decided by <c>docs/ADR-007-step-words-live-in-files.md</c> §2: one file per turn,
/// <c>.kncode/runs/&lt;runId&gt;/&lt;NNN&gt;-&lt;stepname&gt;-&lt;performer&gt;.md</c>. Both the writer and a
/// later reader compute the name from the same step facts; the folder listing is never the source,
/// so two computations that disagree mean the file is simply not found.
/// </remarks>
public static class StepFiles
{
    /// <summary>The opening line of the section a step's file records its pressed findings in.</summary>
    public const string FindingsStart = "<!-- kncode-findings";

    /// <summary>The closing line of that section.</summary>
    public const string FindingsEnd = "-->";

    /// <summary>
    /// How the section is written and read: words for buckets and answers, as the run store writes
    /// them, so the file still reads right if the enums are ever reordered. The default encoder
    /// escapes <c>&gt;</c>, so the line can never hold the section's own closing <c>--&gt;</c>.
    /// </summary>
    private static readonly JsonSerializerOptions FindingsFormat = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>The folder a run's step files live in, as git names a path.</summary>
    public static string FolderOf(Run run) => $"{RunRecordFile.RunsFolder}/{run.Id}";

    /// <summary>
    /// A step's words with the findings it pressed added at the end, so its commit carries them
    /// (#213). Words with nothing pressed are unchanged.
    /// </summary>
    public static string WithFindings(string words, StepFindings? findings)
    {
        if (findings is null || (findings.Reports.Count == 0 && findings.Answers.Count == 0))
        {
            return words;
        }

        return $"{words}\n\n{FindingsStart}\n{JsonSerializer.Serialize(findings, FindingsFormat)}\n{FindingsEnd}\n";
    }

    /// <summary>
    /// A step's words without the pressed-findings section its file may end with (#213), so the
    /// thread, the pull request's quotes and the run page keep reading and showing the agent's words.
    /// </summary>
    public static string WithoutFindings(string words)
    {
        var lines = words.Split('\n');

        for (var start = lines.Length - 1; start >= 0; start--)
        {
            if (lines[start].TrimEnd('\r') != FindingsStart || start + 2 >= lines.Length)
            {
                continue;
            }

            if (lines[start + 2].TrimEnd('\r') != FindingsEnd)
            {
                continue;
            }

            if (lines.Skip(start + 3).Any(line => line.Trim().Length > 0))
            {
                continue;
            }

            if (!ReadsAsFindings(lines[start + 1].TrimEnd('\r')))
            {
                continue;
            }

            return string.Join('\n', lines.Take(start)).TrimEnd();
        }

        return words;
    }

    /// <summary>
    /// Whether a line is the findings a step pressed, as <see cref="WithFindings"/> writes them, so
    /// words that merely mention the marker are never mistaken for a section.
    /// </summary>
    private static bool ReadsAsFindings(string json)
    {
        try
        {
            var findings = JsonSerializer.Deserialize<StepFindings>(json, FindingsFormat);

            return findings is not null
                && (findings.Reports.Count > 0 || findings.Answers.Count > 0);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// The run's working copy when this computer still has it, or null for one that never got one
    /// and one whose folder was let go or deleted.
    /// </summary>
    public static string? WorkingCopyOf(Run run) =>
        run.Directory is { Length: > 0 } directory && Directory.Exists(directory) ? directory : null;

    /// <summary>
    /// One step's words as its commit sealed them, or empty when it has no commit or the commit
    /// holds no file for it.
    /// </summary>
    /// <remarks>
    /// A git failure is left to the caller: what it means differs between the page and a command.
    /// </remarks>
    public static async Task<string> ReadWordsAsync(
        IStepCommits commits,
        string directory,
        Run run,
        RunStep step,
        CancellationToken cancellationToken)
    {
        // No commit means the step left nothing sealed anywhere: a step not reached yet, a person's
        // gate still waiting, or one whose commit failed. None of those has words.
        if (step.Commit is not { Length: > 0 } commit)
        {
            return "";
        }

        return WithoutFindings(await commits.FileAsync(
            directory, commit, PathOf(run, step.Id, step), cancellationToken));
    }

    /// <summary>The path of one step's file, as git names a path.</summary>
    public static string PathOf(Run run, int id, RunStep step) =>
        PathOf(run, id, step.Name, PerformerOf(run, step));

    /// <summary>
    /// The path of one turn's file, when the performer is already known rather than inferred from a
    /// step.
    /// </summary>
    /// <remarks>
    /// An approval step's words are written when the person answers, not when the step runs, so its
    /// caller names the performer itself rather than having a step to read it off (#145).
    /// </remarks>
    public static string PathOf(Run run, int id, string stepName, string performer) =>
        $"{FolderOf(run)}/{Number(id)}-{Slug(stepName)}-{Slug(performer)}.md";

    /// <summary>
    /// Writes a step's words file, making its folder first. Throws what the file calls throw.
    /// </summary>
    /// <remarks>
    /// The write itself, with no catch: what a failed write means differs by caller, so each caller
    /// decides.
    /// </remarks>
    public static async Task WriteAsync(
        string directory,
        string path,
        string text,
        CancellationToken cancellationToken)
    {
        var full = GitPaths.OnDisk(directory, path);

        Directory.CreateDirectory(Path.GetDirectoryName(full)!);

        await File.WriteAllTextAsync(full, text, cancellationToken);
    }

    /// <summary>
    /// Writes a step's words to its file, so the commit about to be written can seal them.
    /// </summary>
    /// <remarks>
    /// <b>Never throws</b>, the same rule <see cref="IStepCommits.PushAsync"/> follows: what a lost
    /// file costs depends on the step, so the caller decides. It says whether the file was written,
    /// because a lost handover fails a Review or Check (#196) and goes in any other step's own
    /// sentence: a log line is not where anyone looks mid-run.
    /// </remarks>
    /// <returns>Whether the file is on disk.</returns>
    internal static async Task<bool> WriteWordsAsync(
        string directory,
        string relative,
        string message,
        StepFindings? findings,
        ILogger logger,
        string runId,
        CancellationToken cancellationToken)
    {
        try
        {
            await WriteAsync(
                directory,
                relative,
                WithFindings(message.Length > 0 ? message : "The agent said nothing.", findings),
                cancellationToken);

            return true;
        }
        catch (Exception ex) when (DiskErrors.Includes(ex))
        {
            logger.LogWarning(
                ex, "Run {RunId} could not write the step's words to {Path}", runId, relative);

            return false;
        }
    }

    /// <summary>
    /// A step's lasting identity zero-padded to three digits. It is the number the step was given
    /// when it was created, so a listing sorts near the order the run ran and the name never moves
    /// when a step is inserted in front (#373, #374).
    /// </summary>
    private static string Number(int id) =>
        id.ToString("D3", CultureInfo.InvariantCulture);

    /// <summary>
    /// Who performed a step, as the name spells it: <c>tool</c>, <c>person</c>, or the model and
    /// effort an agent ran with.
    /// </summary>
    private static string PerformerOf(Run run, RunStep step) =>
        step.Performer == RunPerformer.Agent
            ? AgentPerformer(run, step)
            : step.Performer.ToString().ToLowerInvariant();

    /// <summary>
    /// The two parts that tell two agent runs apart: the model and the effort, joined by a dash. A
    /// part that is not known is left out rather than guessed, and when no model was recorded the
    /// agent's own name stands in — so the same step run by a different model leaves a different
    /// name, which is the point of putting them there.
    /// </summary>
    private static string AgentPerformer(Run run, RunStep step)
    {
        if (step.RanWith is not { } ran || string.IsNullOrWhiteSpace(ran.Model))
        {
            return RunAgents.Of(run, step);
        }

        return string.Join(
            '-',
            new[] { Slug(ran.Model), Slug(ran.Effort) }.Where(part => part.Length > 0));
    }

    /// <summary>
    /// Free text as part of a file name: lowercased, every run of characters outside
    /// <c>[a-z0-9]</c> folded to one dash, and the dashes trimmed off both ends.
    /// </summary>
    private static string Slug(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "";
        }

        return Regex.Replace(text.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
    }
}
