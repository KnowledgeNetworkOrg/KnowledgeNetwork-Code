using System.Text.RegularExpressions;

namespace KnowledgeNetworkCode.Orchestration.Startup;

/// <summary>
/// Takes the colour out of a line a program wrote for a terminal.
/// </summary>
/// <remarks>
/// Colour in console output is not a property of the text, it is instructions embedded in it —
/// short sequences saying "green from here" and "back to normal". A terminal obeys them. Anything
/// else prints them, so the same line that reads well in a pane reads as debris in a file or in a
/// console that was never taught to obey them. Hence one line, two versions, decided by where it
/// is going rather than by what it says.
/// </remarks>
public static class TerminalColour
{
    /// <summary>
    /// The escape character, written as a number rather than as a text escape on purpose: it is
    /// invisible in an editor, and a source file with one embedded in a string is a file nobody can
    /// safely edit.
    /// </summary>
    private const char Escape = (char)0x1B;

    /// <summary>
    /// One colour instruction: the escape character, an opening bracket, then a short code.
    /// </summary>
    /// <remarks>
    /// Written to the published shape of these sequences rather than to the handful this project
    /// happens to have seen — any number of digits and separators, then any punctuation, then one
    /// letter or symbol that ends it. Matching only the colours seen so far would leave the cursor
    /// movements a progress indicator emits, which are the same kind of thing and just as unwanted.
    /// </remarks>
    private static readonly Regex Sequences = new(
        Escape + "[[][0-9;?]*[ -/]*[@-~]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string Strip(string line) => Sequences.Replace(line, string.Empty);
}
