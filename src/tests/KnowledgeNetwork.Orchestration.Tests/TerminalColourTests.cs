using KnowledgeNetwork.Orchestration.Startup;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// Taking the colour out of a line written for a terminal.
/// </summary>
/// <remarks>
/// One line of the dev server's output now goes to three places that want different things: a
/// terminal pane, which obeys colour; a kept file, which does not; and a plain console on a machine
/// with no second pane, which prints the instructions instead of following them. This is the
/// difference between the versions, so it is worth being sure it removes the instructions and only
/// the instructions.
/// </remarks>
public sealed class TerminalColourTests
{
    /// <summary>
    /// Written as a number rather than as a text escape, for the same reason the code is: an
    /// invisible character in a source file is one nobody can safely edit afterwards.
    /// </summary>
    private const char Escape = (char)27;

    [Fact]
    public void A_coloured_line_keeps_its_words_and_loses_its_instructions()
    {
        // What the dev server actually prints when it is ready, colours and all.
        var coloured =
            $"{Escape}[32m➜{Escape}[39m  {Escape}[1mLocal{Escape}[22m:   " +
            $"{Escape}[36mhttp://localhost:5173/{Escape}[39m";

        Assert.Equal("➜  Local:   http://localhost:5173/", TerminalColour.Strip(coloured));
    }

    [Fact]
    public void A_line_that_was_never_coloured_is_left_exactly_as_it_was()
    {
        const string plain = "8:42:11 PM [vite] page reload src/App.tsx";

        Assert.Equal(plain, TerminalColour.Strip(plain));
    }

    /// <summary>
    /// Cursor movement is the same kind of thing as colour and just as unwanted in a file.
    /// </summary>
    /// <remarks>
    /// Progress indicators redraw a line in place by moving the cursor back over it. Matching only
    /// the colour codes would leave those behind, and a file full of them reads as corruption.
    /// </remarks>
    [Fact]
    public void Instructions_that_move_the_cursor_rather_than_colour_it_go_too()
    {
        Assert.Equal(
            "building...",
            TerminalColour.Strip($"{Escape}[2K{Escape}[1Gbuilding..."));
    }
}
