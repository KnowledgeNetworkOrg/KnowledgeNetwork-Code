namespace KnowledgeNetworkCode.Orchestration.Startup;

/// <summary>Settings for starting the whole tool from one file.</summary>
/// <remarks>
/// These only apply on the one-file start. Running the engine on its own ignores all of it, which
/// is how it should be: an engine that insists on starting a browser is an engine that cannot be
/// run by a test, a script, or anybody debugging just the one half.
/// </remarks>
public sealed class StartupOptions
{
    public const string SectionName = "Startup";

    /// <summary>
    /// Where the browser-side project lives. Left unset, it is found by looking upwards from the
    /// running program for a folder holding the front end, which keeps this working whether the
    /// tool was started from the repository root, from the build output, or from a shortcut.
    /// </summary>
    public string? FrontendPath { get; set; }

    /// <summary>The address the page is served on, and the one opened in the browser.</summary>
    /// <remarks>
    /// Must agree with two other things: the list of origins the engine will accept calls from,
    /// and the address the dev server is told to bind. It is stated once, here, so that a change
    /// cannot half-happen.
    /// </remarks>
    public string PageUrl { get; set; } = "http://localhost:5173";

    /// <summary>Whether to open the board in a browser once both halves are answering.</summary>
    public bool OpenBrowser { get; set; } = true;

    /// <summary>
    /// Whether the page server's output should also be printed into this window.
    /// </summary>
    /// <remarks>
    /// Off wherever there is a second pane watching the live stream, which is the ordinary case:
    /// the same lines in two places would be noise, and mixing two sources into one window is
    /// exactly the thing the second pane exists to avoid. On only where there is no second pane
    /// to show them, because output nobody can see may as well not exist.
    /// </remarks>
    public bool EchoPageServer { get; set; }

    /// <summary>How long to wait for the dev server before giving up and saying what it logged.</summary>
    /// <remarks>
    /// Generous, because a first start after a dependency install has real work to do, and a
    /// timeout that fires during honest work produces a scary message about nothing.
    /// </remarks>
    public TimeSpan ReadyTimeout { get; set; } = TimeSpan.FromSeconds(90);
}
