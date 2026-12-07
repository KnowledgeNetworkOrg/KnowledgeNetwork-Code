namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>What a person's action on a run amounted to.</summary>
/// <remarks>
/// A refusal is not a failure: the action did not apply, and the run is left exactly as it was.
/// </remarks>
public sealed record PersonActionResult
{
    public required bool Succeeded { get; init; }

    /// <summary>One sentence a person can read without opening anything.</summary>
    public required string Detail { get; init; }

    /// <summary>
    /// The cancel was taken but the run's work had not come to rest within the request's wait, so
    /// it finishes in the background. Only ever true with <see cref="Succeeded"/>, and only set by
    /// Cancel.
    /// </summary>
    public bool StillStopping { get; init; }

    /// <summary>The one way to make a refusal: an action that did not apply, in a sentence.</summary>
    public static PersonActionResult Refused(string detail) => new() { Succeeded = false, Detail = detail };

    /// <summary>
    /// A sentence about something the action did not do that is not a refusal of the action itself,
    /// or null when there is nothing to say.
    /// </summary>
    public string? Notice { get; init; }

    /// <summary>The refusal when another action holds the run.</summary>
    public static PersonActionResult Busy =>
        Refused("This run is busy with something else, so try again in a moment.");

    /// <summary>The refusal when the run's last pass is still coming to rest.</summary>
    public static PersonActionResult NotAtRest =>
        Refused("This run is still stopping, so try again in a moment.");
}
