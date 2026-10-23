using System.Net;
using KnowledgeNetwork.Orchestration.Startup;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Startup;

/// <summary>
/// Asking whether anything is there.
/// </summary>
/// <remarks>
/// Worth testing because the answer is acted on by something that then decides <em>not</em> to do
/// the obvious thing. A wrong yes makes a start hand over to a tool that is not running; a wrong no
/// makes it compile on top of one that is, which is the failure this was written to end.
/// <para>
/// One distinction is easy to get wrong and is covered deliberately: an error reply is still a
/// reply. Something serving an error page is still holding the address.
/// </para>
/// </remarks>
public sealed class AddressProbeTests
{
    [Fact]
    public async Task AnswersAsync_NothingListening_ReturnsFalse()
    {
        var address = $"http://localhost:{LocalAddresses.FreePort()}";

        (await AddressProbe.AnswersAsync(address, TestPatience, CancellationToken.None)).ShouldBeFalse();
    }

    [Fact]
    public async Task AnswersAsync_ServerReplies_ReturnsTrue()
    {
        var port = LocalAddresses.FreePort();
        using var server = LocalAddresses.Serve(port, HttpStatusCode.OK);

        (await AddressProbe.AnswersAsync(
            $"http://localhost:{port}", TestPatience, CancellationToken.None)).ShouldBeTrue();
    }

    [Fact]
    public async Task AnswersAsync_ServerRepliesWithError_ReturnsTrue()
    {
        var port = LocalAddresses.FreePort();
        using var server = LocalAddresses.Serve(port, HttpStatusCode.InternalServerError);

        // The question is whether something is there, not whether it is happy. A dev server that
        // is serving a compile error is still a dev server, and still holds the address.
        (await AddressProbe.AnswersAsync(
            $"http://localhost:{port}", TestPatience, CancellationToken.None)).ShouldBeTrue();
    }

    /// <summary>
    /// Generous next to a loopback reply, which arrives in single-figure milliseconds, so that a
    /// busy machine cannot fail this suite for being busy.
    /// </summary>
    private static readonly TimeSpan TestPatience = TimeSpan.FromSeconds(5);
}
