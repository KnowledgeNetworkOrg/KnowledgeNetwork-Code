using KnowledgeNetwork.Orchestration.Startup;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// What the watching pane says about itself before the engine has said anything.
/// </summary>
/// <remarks>
/// The hint tells somebody to press a key combination. Where that combination does nothing — a
/// plain console rather than a terminal with panes — printing it is worse than staying quiet, so
/// the condition is worth holding onto rather than trusting the launcher to only ever open this
/// pane in the right place.
/// </remarks>
public sealed class PageServerWatchTests
{
    [Fact]
    public void In_a_terminal_with_panes_the_pane_says_how_to_resize_itself()
    {
        var said = new StringWriter();

        PageServerWatch.WriteResizeHint(said, "a-windows-terminal-session-id");

        var lines = said.ToString().Split(Environment.NewLine);

        Assert.Equal(PageServerWatch.ResizeHint, lines[0]);

        // Separated from the page server's own output, so it reads as something about the window
        // rather than as the first thing the page server said.
        Assert.Equal(string.Empty, lines[1]);
    }

    [Fact]
    public void Somewhere_without_panes_it_says_nothing_at_all()
    {
        foreach (var noTerminal in new[] { null, string.Empty, "   " })
        {
            var said = new StringWriter();

            PageServerWatch.WriteResizeHint(said, noTerminal);

            Assert.Equal(string.Empty, said.ToString());
        }
    }

    [Fact]
    public void The_hint_names_the_keys_rather_than_describing_them_vaguely()
    {
        // The wording is free to change; what it must never lose is the keystroke itself, which is
        // the only part a reader cannot work out for themselves.
        Assert.Contains("Alt+Shift", PageServerWatch.ResizeHint);
        Assert.Contains("Left", PageServerWatch.ResizeHint);
        Assert.Contains("Right", PageServerWatch.ResizeHint);
    }

    [Fact]
    public void The_hint_fits_the_pane_it_is_printed_in()
    {
        // The launcher gives this pane two fifths of the window, which on Windows Terminal's own
        // default of a hundred and twenty columns is forty-eight. A note about keeping the window
        // tidy should not itself wrap, so the wording is held to what fits there. A narrower window
        // than the default will still wrap it, and nothing here can prevent that.
        const int PaneColumns = 48;

        Assert.True(
            PageServerWatch.ResizeHint.Length <= PaneColumns,
            $"The hint is {PageServerWatch.ResizeHint.Length} characters, which wraps in a "
                + $"{PaneColumns}-column pane.");
    }
}
