namespace KnowledgeNetworkCode.Orchestration;

/// <summary>
/// The one cut that long text goes through on its way to a board line or a log message, so every
/// cut ends the same way.
/// </summary>
/// <remarks>
/// Named <c>Shortening</c> rather than <c>Text</c>, which would clash with the event readers' own
/// <c>Text(...)</c> accessors. It does not join lines: a reader that needs one line does that
/// first, then cuts.
/// </remarks>
public static class Shortening
{
    /// <summary>
    /// The text unchanged when it fits, or its first <paramref name="max"/> characters followed by
    /// an ellipsis. The default is long enough to identify a command or a path, and short enough
    /// to sit on one line.
    /// </summary>
    public static string Shortened(this string text, int max = 200) =>
        text.Length <= max ? text : text[..max] + "…";
}
