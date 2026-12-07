using System.Globalization;

namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

/// <summary>
/// The one line a discard leaves on the card's issue: which run it was, how it ended, and what its
/// pull request — or its having none — leaves to read.
/// </summary>
/// <remarks>
/// Its hidden last line is what a later run's brief looks for, so the line never reaches a run that
/// starts from the card.
/// </remarks>
public static class DiscardedRunNote
{
    /// <summary>The start of the line's hidden last line.</summary>
    public const string MarkerStart = "<!-- kn-code-discarded-run";

    private const int SentenceCut = 300;

    /// <summary>The line as it is posted, <paramref name="at"/> being the tool's clock.</summary>
    public static string Words(Run run, DateTimeOffset at)
    {
        var pullRequest = run.PullRequestNumber is { } number
            ? $"Its pull request, #{number}, was closed; GitHub keeps its commits at `pull/{number}/head`,"
                + " so the steps and the reviews can still be read there."
            : "It never opened a pull request. Its working copy and its record are gone, and this line"
                + " is what is left of it.";

        // The date is read by other people through GitHub, so it is not the machine's calendar.
        var date = at.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        return $"**Discarded:** run `{run.Id}` of this card was discarded on {date}."
            + $" {Ending(run)} {pullRequest}\n{Marker(run.Id)}";
    }

    /// <summary>Whether a comment is a discard's line: the marker is its last non-blank line.</summary>
    public static bool IsDiscardedRunNote(string body) =>
        LastNonBlankLine(body).StartsWith(MarkerStart, StringComparison.Ordinal);

    private static string Marker(string runId) => $"{MarkerStart}:{runId} -->";

    private static string LastNonBlankLine(string body)
    {
        var lines = body.Split('\n');

        for (var index = lines.Length - 1; index >= 0; index--)
        {
            var line = lines[index].TrimEnd();

            if (line.Length > 0)
            {
                return line;
            }
        }

        return "";
    }

    private static string Ending(Run run)
    {
        var step = StoppedAt(run);
        var where = step is null ? null : Named(step);
        var sentence = OneLine(step?.Detail);
        var quoted = sentence is null ? null : $"`{sentence}`";

        if (run.State is RunState.Finished)
        {
            return where is null ? "It had finished."
                : quoted is null ? $"It had finished; its last step was {where}."
                : $"It had finished; its last step, {where}, said {quoted}{FullStop(sentence)}";
        }

        var ended = run.State switch
        {
            RunState.Cancelled => "It had been cancelled",
            RunState.Interrupted => "It had been interrupted",
            RunState.Failed => "It had failed",
            _ => "It had ended",
        };

        return where is null ? $"{ended}."
            : quoted is null ? $"{ended} at {where}."
            : $"{ended} at {where}, which said {quoted}{FullStop(sentence)}";
    }

    /// <summary>The step the run stopped at, or the last one for a run that got past every step.</summary>
    private static RunStep? StoppedAt(Run run) =>
        run.State is RunState.Finished
            ? run.Steps.LastOrDefault()
            : run.CurrentPosition is { } position ? run.Steps[position] : run.Steps.LastOrDefault();

    private static string Named(RunStep step) =>
        step.Round is { } round ? $"{step.Name} (round {round})" : step.Name;

    /// <summary>
    /// A step's sentence as one line inside a code span, or null when it said nothing. A backtick
    /// would end the span, so each becomes an apostrophe; nothing else in it can mention a person or
    /// link another card there.
    /// </summary>
    private static string? OneLine(string? detail) =>
        string.IsNullOrWhiteSpace(detail)
            ? null
            : string
                .Join(' ', detail.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
                .Replace('`', '\'')
                .Shortened(SentenceCut);

    private static string FullStop(string? sentence) =>
        sentence is { Length: > 0 } && (sentence.EndsWith('.') || sentence.EndsWith('…')) ? "" : ".";
}
