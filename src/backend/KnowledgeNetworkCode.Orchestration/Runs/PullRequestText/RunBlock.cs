using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;

/// <summary>One step of a run, as the run block carries it.</summary>
public sealed record RunBlockStep
{
    /// <summary>The stop's key, the same one the record draws, so both paths pick the same stop.</summary>
    public required string Key { get; init; }

    public required string Name { get; init; }

    public required string Kind { get; init; }

    /// <summary>The pipeline's own word for the step, as the board paints it.</summary>
    public required string State { get; init; }

    /// <summary>Which time the name has come up in the run, from 1; a repeat draws its own stop.</summary>
    public int? Round { get; init; }

    public string? Who { get; init; }

    public string? Model { get; init; }

    public string? Effort { get; init; }

    public string? Sentence { get; init; }
}

/// <summary>
/// The last round's verdict and its still-open findings, as the run block carries them. With two
/// reviewers the verdict is the worse of the two and the findings are both lists, the journey
/// reviewer's first.
/// </summary>
public sealed record RunBlockReview
{
    public string? Verdict { get; init; }

    public IReadOnlyList<string> MustFix { get; init; } = [];
}

/// <summary>
/// A run's story as its pull request's description carries it: every step, the review and the
/// assumptions, in one HTML comment GitHub does not display. Version 1.
/// </summary>
/// <remarks>
/// No time and no money: those stay on the computer that ran it. A change that removes or renames a
/// field is version 2, and a reader that meets a version it does not know reads nothing.
/// </remarks>
public sealed record RunBlock
{
    public int V { get; init; } = 1;

    public int? Card { get; init; }

    public string? State { get; init; }

    public string? StartedBy { get; init; }

    public string? Profile { get; init; }

    public IReadOnlyList<RunBlockStep> Steps { get; init; } = [];

    public RunBlockReview? Review { get; init; }

    public IReadOnlyList<string> Assumptions { get; init; } = [];

    /// <summary>The pull request the block was read from: set by the reader, never written.</summary>
    public int? PullRequest { get; init; }

    internal static readonly JsonSerializerOptions Serializer = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // The default encoder writes '>' as \u003E, so a sentence can never close the comment early.
        Encoder = JavaScriptEncoder.Default,
    };

    /// <summary>
    /// The block as the description carries it: the marker, the JSON, and the closing comment.
    /// <paramref name="reviews"/> are the last round's reviews, the journey reviewer's first.
    /// </summary>
    public static string Write(
        Run run,
        IReadOnlyList<(string Reply, ReviewVerdict? Verdict)> reviews,
        IReadOnlyList<string> assumptions,
        string state)
    {
        var block = new RunBlock
        {
            Card = run.CardNumber,
            State = Part(state),
            StartedBy = Part(run.Picks?.StartedBy),
            Profile = Part(run.Picks?.Profile?.Name),
            Steps = StepsOf(run),
            Review = ReviewOf(reviews),
            Assumptions = assumptions,
        };

        var text = new StringBuilder("<!-- kn-code-run v1");
        text.Append('\n');
        text.Append(JsonSerializer.Serialize(block, Serializer));
        text.Append('\n');
        text.Append("-->");

        return text.ToString();
    }

    private static IReadOnlyList<RunBlockStep> StepsOf(Run run)
    {
        var times = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var steps = new List<RunBlockStep>(run.Steps.Count);
        var runState = run.State;

        foreach (var step in run.Steps)
        {
            var name = step.Name.ToLowerInvariant();
            times.TryGetValue(name, out var seen);
            var nth = seen + 1;
            times[name] = nth;

            steps.Add(new RunBlockStep
            {
                Key = $"step-{name}-{nth}",
                Name = name,
                Kind = step.Kind.ToString(),
                State = Drawn(runState, step),
                Round = nth,
                Who = Who(run, step),
                Model = Part(step.RanWith?.Model ?? step.Model),
                Effort = Part(step.RanWith?.Effort),
                Sentence = Sentence(step.Detail),
            });
        }

        return steps;
    }

    /// <summary>The pipeline's word for a step, mapped the same way the board maps it (<c>CardStepState</c>).</summary>
    private static string Drawn(RunState runState, RunStep step) => step.State switch
    {
        RunStepState.Succeeded => "done",
        RunStepState.FixRequested => "fix",
        RunStepState.Running => step.Performer == RunPerformer.Person ? "asks" : "running",
        RunStepState.Paused => "paused",
        RunStepState.Failed => "failed",
        RunStepState.Interrupted or RunStepState.Cancelled => "cancelled",
        _ => runState is RunState.Failed or RunState.Interrupted or RunState.Cancelled ? "skipped" : "next",
    };

    private static string Who(Run run, RunStep step) => step.Performer switch
    {
        RunPerformer.Agent => RunAgents.Of(run, step),
        RunPerformer.Person => "a person",
        _ => "the tool",
    };

    private static RunBlockReview? ReviewOf(IReadOnlyList<(string Reply, ReviewVerdict? Verdict)> reviews)
    {
        var pressed = reviews.Where(review => review.Verdict is not null).ToList();

        if (pressed.Count == 0)
        {
            return null;
        }

        return new RunBlockReview
        {
            // Pass, Minor and Revise are declared from least to most serious.
            Verdict = pressed.Max(review => review.Verdict)!.Value.ToString().ToUpperInvariant(),
            MustFix = pressed.SelectMany(review => StepReply.MustFixFindingsOf(review.Reply)).ToList(),
        };
    }

    private static string? Part(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>A step's sentence as one line, or null when it said nothing.</summary>
    private static string? Sentence(string? detail) =>
        string.IsNullOrWhiteSpace(detail)
            ? null
            : string.Join(' ', detail.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>Finds the run block in a pull request's description and reads it back, or nothing.</summary>
public static class RunBlockReader
{
    /// <summary>
    /// The block a description carries, or null when it has none, is malformed, or is a version this
    /// reader does not know.
    /// </summary>
    public static RunBlock? Read(string? description)
    {
        if (string.IsNullOrEmpty(description))
        {
            return null;
        }

        // The last one: the readable account above it quotes assumptions and findings word for
        // word, and one of those may quote the marker.
        const string marker = "<!-- kn-code-run v1";
        var start = description.LastIndexOf(marker, StringComparison.Ordinal);

        if (start < 0)
        {
            return null;
        }

        var from = start + marker.Length;
        var end = description.IndexOf("-->", from, StringComparison.Ordinal);

        if (end < 0)
        {
            return null;
        }

        var json = description[from..end].Trim();

        if (json.Length == 0)
        {
            return null;
        }

        try
        {
            var block = JsonSerializer.Deserialize<RunBlock>(json, RunBlock.Serializer);

            return block is { V: 1 } && Whole(block) ? block : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether a block has every field it promises. A description is the person's to edit, and a
    /// JSON null gets past <c>required</c>.
    /// </summary>
    private static bool Whole(RunBlock block) =>
        block.Steps is not null
        && block.Steps.All(step => step is { Key: not null, Name: not null, Kind: not null, State: not null })
        && block.Assumptions is not null
        && !block.Assumptions.Contains(null!)
        && (block.Review is null || (block.Review.MustFix is not null && !block.Review.MustFix.Contains(null!)));
}
