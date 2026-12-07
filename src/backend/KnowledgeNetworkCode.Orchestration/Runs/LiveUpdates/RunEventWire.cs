using KnowledgeNetworkCode.Orchestration.Agents;

namespace KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;

/// <summary>
/// One event from inside a run, shaped for a browser rather than for .NET.
/// </summary>
/// <remarks>
/// <b>Why this exists rather than serializing <see cref="AgentEvent"/> straight out.</b>
/// <see cref="AgentEvent"/> is a discriminated union — an abstract record with several closed
/// subtypes — and handing that to the default JSON serializer would mean either exposing .NET's
/// own polymorphism mechanics (a <c>$type</c> discriminator naming CLR types) or losing the
/// subtype's fields entirely, since a value declared as the abstract base serializes as the base.
/// Neither is a wire format this project would choose on purpose. So this is a second, deliberate
/// translation, the same rule <c>AgentEventReader</c> already applies to the vendor's own JSON:
/// <b>a "kind" plus only the fields that kind carries</b>, chosen and named here rather than
/// inherited from a serializer's defaults.
/// </remarks>
public sealed record RunEventWire
{
    /// <summary>What a reconnecting browser tab de-duplicates on, after a backlog replay.</summary>
    public required long Sequence { get; init; }

    public required string Step { get; init; }

    /// <summary>Where the step that produced this event sits in the run, counted from 0.</summary>
    public required int Position { get; init; }

    public required DateTimeOffset At { get; init; }

    /// <summary>
    /// "started", "said", "thought", "usedTool", "toolReturned", "refused", "allowance",
    /// "trouble", or "finished" — one per <see cref="AgentEvent"/> subtype, named here rather than
    /// derived from a CLR type name.
    /// </summary>
    public required string Kind { get; init; }

    /// <summary>What the agent said, thought, was refused, ran into trouble over, or closed with.</summary>
    public string? Text { get; init; }

    /// <summary>The tool's name, when <see cref="Kind"/> is <c>usedTool</c>.</summary>
    public string? Tool { get; init; }

    /// <summary>The one-line summary of a tool call or its result.</summary>
    public string? Summary { get; init; }

    /// <summary>Whether a tool that returned reported a failure. Ordinary, not an error in the run.</summary>
    public bool? Failed { get; init; }

    /// <summary>Which model the agent is running as, when <see cref="Kind"/> is <c>started</c>.</summary>
    public string? Model { get; init; }

    public int? ToolCount { get; init; }

    /// <summary>How much of the account's allowance is used, as fractions between 0 and 1.</summary>
    public double? FiveHourUsed { get; init; }

    public double? SevenDayUsed { get; init; }

    public static RunEventWire From(RunPublishedEvent published) => published.Event switch
    {
        AgentRunStarted e => New(published, "started") with { Model = e.Model, ToolCount = e.ToolCount },
        AgentSaid e => New(published, "said") with { Text = e.Text },
        AgentThought e => New(published, "thought") with { Text = e.Text },
        AgentUsedTool e => New(published, "usedTool") with { Tool = e.Tool, Summary = e.Summary },
        AgentToolReturned e => New(published, "toolReturned") with { Summary = e.Summary, Failed = e.Failed },
        AgentRefused e => New(published, "refused") with { Text = e.Reason },
        AgentAllowance e => New(published, "allowance") with
        {
            FiveHourUsed = e.FiveHourUsed,
            SevenDayUsed = e.SevenDayUsed,
        },
        AgentTrouble e => New(published, "trouble") with { Text = e.Reason },
        AgentRunFinished e => New(published, "finished") with { Text = e.Text },
        _ => New(published, "unknown"),
    };

    private static RunEventWire New(RunPublishedEvent published, string kind) => new()
    {
        Sequence = published.Sequence,
        Step = published.Step,
        Position = published.Position,
        At = published.At,
        Kind = kind,
    };
}
