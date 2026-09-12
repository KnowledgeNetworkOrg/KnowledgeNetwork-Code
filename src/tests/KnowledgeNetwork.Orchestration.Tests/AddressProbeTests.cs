using System.Net;
using System.Net.Sockets;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Startup;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// Asking whether anything is there, and asking a running engine what is happening at its board.
/// </summary>
/// <remarks>
/// Worth testing because both answers are acted on by something that then decides <em>not</em> to
/// do the obvious thing. A wrong yes makes a start hand over to a tool that is not running; a wrong
/// no makes it compile on top of one that is, which is the failure this pair was written to end.
/// <para>
/// Two distinctions are easy to get wrong and are covered deliberately. An error reply is still a
/// reply — something serving an error page is still holding the address. And a board that has not
/// come up yet is not a board that has gone: the first wants waiting for, the second wants
/// restarting, and telling the two apart is the difference between good advice and advice that
/// throws away a session that was about to be fine.
/// </para>
/// </remarks>
public sealed class AddressProbeTests
{
    [Fact]
    public async Task An_address_with_nothing_on_it_is_silence()
    {
        var address = $"http://localhost:{FreePort()}";

        Assert.False(await AddressProbe.AnswersAsync(address, TestPatience, CancellationToken.None));
    }

    [Fact]
    public async Task An_address_that_replies_is_answering()
    {
        var port = FreePort();
        using var server = Serve(port, HttpStatusCode.OK);

        Assert.True(await AddressProbe.AnswersAsync(
            $"http://localhost:{port}", TestPatience, CancellationToken.None));
    }

    [Fact]
    public async Task A_reply_that_is_an_error_still_counts_as_answering()
    {
        var port = FreePort();
        using var server = Serve(port, HttpStatusCode.InternalServerError);

        // The question is whether something is there, not whether it is happy. A dev server that
        // is serving a compile error is still a dev server, and still holds the address.
        Assert.True(await AddressProbe.AnswersAsync(
            $"http://localhost:{port}", TestPatience, CancellationToken.None));
    }

    [Fact]
    public async Task A_board_that_answers_is_serving()
    {
        var port = FreePort();
        var configured = $"http://localhost:{port}";
        using var server = Serve(port, HttpStatusCode.OK);

        var address = await PageServerWith(configured).AddressAsync();

        // The point of the whole endpoint: the address is a setting, so nothing outside the engine
        // can guess it. Reporting back something other than what it was told would be worse than
        // saying nothing.
        Assert.Equal(configured, address.Url);
        Assert.Equal(BoardState.Serving, address.State);
    }

    [Fact]
    public async Task A_board_nobody_is_starting_is_absent()
    {
        var configured = $"http://localhost:{FreePort()}";

        var address = await PageServerWith(configured).AddressAsync();

        // The address is still given rather than withheld. Whoever asked wants to know that the
        // engine is up and its board is not, which gets different advice from nothing running.
        Assert.Equal(configured, address.Url);
        Assert.Equal(BoardState.Absent, address.State);
    }

    [Fact]
    public async Task A_board_still_coming_up_is_starting_rather_than_absent()
    {
        var configured = $"http://localhost:{FreePort()}";
        var start = new PageServerStart();

        using (start.Begin())
        {
            var address = await PageServerWith(configured, start).AddressAsync();

            // Nothing answers at the address in either case, so this is the whole difference
            // between being told to wait and being told to close the window and start again.
            Assert.Equal(BoardState.Starting, address.State);
        }
    }

    [Fact]
    public async Task A_start_that_has_finished_stops_being_a_start()
    {
        var configured = $"http://localhost:{FreePort()}";
        var start = new PageServerStart();

        start.Begin().Dispose();

        var address = await PageServerWith(configured, start).AddressAsync();

        Assert.Equal(BoardState.Absent, address.State);
    }

    [Fact]
    public void Releasing_the_same_start_twice_does_not_cancel_another_one()
    {
        var start = new PageServerStart();

        var first = start.Begin();
        using var second = start.Begin();

        first.Dispose();
        first.Dispose();

        // Were the double release counted, the second start would be declared finished while it
        // was still going — an answer of "nothing is happening" during the thing happening.
        Assert.True(start.UnderWay);
    }

    /// <summary>
    /// Generous next to a loopback reply, which arrives in single-figure milliseconds, so that a
    /// busy machine cannot fail this suite for being busy.
    /// </summary>
    private static readonly TimeSpan TestPatience = TimeSpan.FromSeconds(5);

    private static PageServer PageServerWith(string pageUrl, PageServerStart? starting = null) =>
        new(
            new NoProcesses(),
            new PageServerOutput(),
            starting ?? new PageServerStart(),
            Options.Create(new StartupOptions { PageUrl = pageUrl }));

    /// <summary>An address nothing is using, found by briefly taking one and letting it go.</summary>
    /// <remarks>
    /// There is no way to reserve a port and also leave it free, so this is a small race by
    /// construction. It is the ordinary way of doing it, and the alternative — a fixed number —
    /// races with whatever else is on the machine instead, which is worse and harder to see.
    /// </remarks>
    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        return port;
    }

    /// <summary>Something that answers once, with the status asked for, and then stops.</summary>
    private static HttpListener Serve(int port, HttpStatusCode status)
    {
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");
        listener.Start();

        _ = Task.Run(async () =>
        {
            try
            {
                var context = await listener.GetContextAsync();
                context.Response.StatusCode = (int)status;
                context.Response.Close();
            }
            catch (Exception)
            {
                // The listener was disposed at the end of the test, which is how this loop is
                // meant to end. Nothing here outlives the test that started it.
            }
        });

        return listener;
    }

    /// <summary>
    /// Stands in for the thing that launches the dev server, which asking for an address never does.
    /// </summary>
    /// <remarks>
    /// Throws rather than returning an empty answer, so that a future change which quietly starts
    /// running programs on this path fails a test instead of starting programs.
    /// </remarks>
    private sealed class NoProcesses : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(
            ProcessRequest request,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException(
                $"Asking where the board is should run nothing, but it tried to run '{request.FileName}'.");
    }
}
