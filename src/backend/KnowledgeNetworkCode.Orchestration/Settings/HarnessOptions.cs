namespace KnowledgeNetworkCode.Orchestration.Settings;

/// <summary>
/// Where each agent compacts its context mid-run, in tokens. Bound from the "Harnesses"
/// configuration section, and edited on the settings page.
/// </summary>
/// <remarks>
/// A harness setting rather than a role's: it applies wherever that agent runs. 0, the default,
/// means the agent's own point, so a person who never opens the page sees today's behaviour.
/// </remarks>
public sealed class HarnessOptions
{
    public const string SectionName = "Harnesses";

    /// <summary>The lowest point the page offers, and the lowest Claude Code accepts.</summary>
    public const int LowestPoint = 100_000;

    /// <summary>The highest point the page offers, and the highest Claude Code accepts.</summary>
    public const int HighestPoint = 1_000_000;

    /// <summary>
    /// Each agent's compaction point in tokens, keyed by the name a run stores. A name that is
    /// missing is the same as 0.
    /// </summary>
    public Dictionary<string, int> CompactAt { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The points a caller may ask for, as a sentence continues after "must be": Auto, or a point
    /// between the page's lowest and highest.
    /// </summary>
    public static string RangeWords =>
        $"Auto, or between {PointWord(LowestPoint)} and {PointWord(HighestPoint)} tokens";

    /// <summary>Whether a point is one the page offers: Auto, or a point in its range.</summary>
    public static bool IsUsablePoint(int point) =>
        point == 0 || point is >= LowestPoint and <= HighestPoint;

    /// <summary>
    /// A point a launch can use. A hand-edited number below the page's range is raised to its
    /// lowest point, one above it is lowered to its highest, and 0 or less means Auto.
    /// </summary>
    public static int Normalise(int point) =>
        point <= 0 ? 0 : Math.Clamp(point, LowestPoint, HighestPoint);

    /// <summary>The point for <paramref name="harness"/>, or 0 when it has none.</summary>
    public int For(string harness)
    {
        if (CompactAt is null)
        {
            return 0;
        }

        foreach (var (name, point) in CompactAt)
        {
            if (string.Equals(name, harness, StringComparison.OrdinalIgnoreCase))
            {
                return Normalise(point);
            }
        }

        return 0;
    }

    /// <summary>
    /// Why these points cannot be saved, in a sentence a person reads, or null when they can.
    /// </summary>
    /// <remarks>
    /// A save request is refused before it reaches the store, so a typo in the page is not stored.
    /// The store clamps as a safety net when a caller skips that check. A file a person edited by
    /// hand is forgiving: <see cref="For"/> and the store's read clamp it to the nearest usable
    /// point, so one bad number never stops a run.
    /// </remarks>
    public string? WhyRefused()
    {
        if (CompactAt is null)
        {
            return "The harnesses' compaction points are missing.";
        }

        foreach (var (name, point) in CompactAt)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "A harness name is blank.";
            }

            if (!IsUsablePoint(point))
            {
                return $"The compaction point for {name.Trim()} must be {RangeWords}.";
            }
        }

        return null;
    }

    /// <summary>A point as a person reads it: 100000 is "100k", 1000000 is "1M".</summary>
    private static string PointWord(int point) =>
        point % 1_000_000 == 0
            ? $"{point / 1_000_000}M"
            : $"{point / 1_000}k";
}
