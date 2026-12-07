using KnowledgeNetworkCode.Orchestration.Startup;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Startup;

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
    public void WriteResizeHint_TerminalWithPanes_WritesHintThenBlankLine()
    {
        var said = new StringWriter();

        PageServerWatch.WriteResizeHint(said, "a-windows-terminal-session-id");

        var lines = said.ToString().Split(Environment.NewLine);

        lines[0].ShouldBe(PageServerWatch.ResizeHint);

        // Separated from the page server's own output, so it reads as something about the window
        // rather than as the first thing the page server said.
        lines[1].ShouldBe(string.Empty);
    }

    [Fact]
    public void WriteResizeHint_NoTerminalSession_WritesNothing()
    {
        foreach (var noTerminal in new[] { null, string.Empty, "   " })
        {
            var said = new StringWriter();

            PageServerWatch.WriteResizeHint(said, noTerminal);

            said.ToString().ShouldBe(string.Empty);
        }
    }

    [Fact]
    public void ResizeHint_Always_NamesTheKeys()
    {
        // The wording is free to change; what it must never lose is the keystroke itself, which is
        // the only part a reader cannot work out for themselves.
        PageServerWatch.ResizeHint.ShouldContain("Alt+Shift", Case.Sensitive);
        PageServerWatch.ResizeHint.ShouldContain("Left", Case.Sensitive);
        PageServerWatch.ResizeHint.ShouldContain("Right", Case.Sensitive);
    }

    [Fact]
    public void ResizeHint_Always_FitsItsPane()
    {
        // The launcher gives this pane two fifths of the window, which on Windows Terminal's own
        // default of a hundred and twenty columns is forty-eight. A note about keeping the window
        // tidy should not itself wrap, so the wording is held to what fits there. A narrower window
        // than the default will still wrap it, and nothing here can prevent that.
        const int PaneColumns = 48;

        PageServerWatch.ResizeHint.Length.ShouldBeLessThanOrEqualTo(
            PaneColumns,
            $"The hint is {PageServerWatch.ResizeHint.Length} characters, which wraps in a "
                + $"{PaneColumns}-column pane.");
    }
}
