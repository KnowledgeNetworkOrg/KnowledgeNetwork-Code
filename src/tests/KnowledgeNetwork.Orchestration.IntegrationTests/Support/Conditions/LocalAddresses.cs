using System.Net;
using System.Net.Sockets;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Support.Conditions;

/// <summary>
/// Addresses on this machine for a test to probe: one nothing is using, or one that answers.
/// </summary>
internal static class LocalAddresses
{
    /// <summary>An address nothing is using, found by briefly taking one and letting it go.</summary>
    /// <remarks>
    /// There is no way to reserve a port and also leave it free, so this is a small race by
    /// construction. It is the ordinary way of doing it, and the alternative — a fixed number —
    /// races with whatever else is on the machine instead, which is worse and harder to see.
    /// </remarks>
    public static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        return port;
    }

    /// <summary>Something that answers once, with the status asked for, and then stops.</summary>
    public static HttpListener Serve(int port, HttpStatusCode status)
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
}
