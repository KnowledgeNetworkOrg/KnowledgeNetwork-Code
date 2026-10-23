using System.Net;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Startup;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Startup;

/// <summary>
/// Asking a running engine what is happening at its board.
/// </summary>
/// <remarks>
/// Worth testing because the answer is acted on by something that then decides <em>not</em> to do
/// the obvious thing: a start that is told the board is there hands over rather than starting
/// another one.
/// <para>
/// One distinction is easy to get wrong and is covered deliberately. A board that has not come up
/// yet is not a board that has gone: the first wants waiting for, the second wants restarting, and
/// telling the two apart is the difference between good advice and advice that throws away a
/// session that was about to be fine.
/// </para>
/// </remarks>
public sealed class PageServerTests
{
    [Fact]
    public async Task AddressAsync_BoardAnswers_ReportsServing()
    {
        var port = LocalAddresses.FreePort();
        var configured = $"http://localhost:{port}";
        using var server = LocalAddresses.Serve(port, HttpStatusCode.OK);

        var address = await PageServerWith(configured).AddressAsync();

        // The point of the whole endpoint: the address is a setting, so nothing outside the engine
        // can guess it. Reporting back something other than what it was told would be worse than
        // saying nothing.
        address.Url.ShouldBe(configured);
        address.State.ShouldBe(BoardState.Serving);
    }

    [Fact]
    public async Task AddressAsync_NothingStarting_ReportsAbsent()
    {
        var configured = $"http://localhost:{LocalAddresses.FreePort()}";

        var address = await PageServerWith(configured).AddressAsync();

        // The address is still given rather than withheld. Whoever asked wants to know that the
        // engine is up and its board is not, which gets different advice from nothing running.
        address.Url.ShouldBe(configured);
        address.State.ShouldBe(BoardState.Absent);
    }

    [Fact]
    public async Task AddressAsync_StartUnderWay_ReportsStarting()
    {
        var configured = $"http://localhost:{LocalAddresses.FreePort()}";
        var start = new PageServerStart();

        using (start.Begin())
        {
            var address = await PageServerWith(configured, start).AddressAsync();

            // Nothing answers at the address in either case, so this is the whole difference
            // between being told to wait and being told to close the window and start again.
            address.State.ShouldBe(BoardState.Starting);
        }
    }

    [Fact]
    public async Task AddressAsync_StartFinished_ReportsAbsent()
    {
        var configured = $"http://localhost:{LocalAddresses.FreePort()}";
        var start = new PageServerStart();

        start.Begin().Dispose();

        var address = await PageServerWith(configured, start).AddressAsync();

        address.State.ShouldBe(BoardState.Absent);
    }

    private static PageServer PageServerWith(string pageUrl, PageServerStart? starting = null) =>
        new(
            new NoProcesses(),
            new PageServerOutput(),
            starting ?? new PageServerStart(),
            Options.Create(new StartupOptions { PageUrl = pageUrl }),
            DataFolder.Resolve(Path.Combine(Path.GetTempPath(), "kn-page-server-unused")));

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
