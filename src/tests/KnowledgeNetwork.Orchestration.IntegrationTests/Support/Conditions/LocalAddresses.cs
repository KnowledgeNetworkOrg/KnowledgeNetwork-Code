using System.Net;
using System.Net.Sockets;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Support.Conditions;

/// <summary>
/// Addresses on this machine for a test to probe: one nothing is using, or one that answers.
/// </summary>
internal static class LocalAddresses
{
    /// <summary>The first port in the pool, and how many it tries before giving up.</summary>
    private const int FirstPort = 20000;

    private const int PoolSize = 100;

    /// <summary>How many times a bind is tried when another run takes the port in between.</summary>
    private const int BindAttempts = 5;

    /// <summary>
    /// The next port to try. Seeded from the process id, so several suites started together do not
    /// all begin at the first port.
    /// </summary>
    private static int next = Environment.ProcessId % PoolSize;

    /// <summary>
    /// A port in the pool that nothing is using, found by trying the next one in turn.
    /// </summary>
    /// <remarks>
    /// The pool is small and checked one port at a time, so several suites started together rarely
    /// land on the same port. It is not a reservation: another program, or another run that checks
    /// the same port in the same instant, can still take it before the caller binds. A test that
    /// starts a listener retries the bind; a test that only probes an empty address has no bind to
    /// retry, and that residue is #722.
    /// </remarks>
    public static int FreePort()
    {
        var start = Interlocked.Increment(ref next);

        for (var attempt = 0; attempt < PoolSize; attempt++)
        {
            var port = FirstPort + ((start + attempt) % PoolSize);

            if (IsFree(port))
            {
                return port;
            }
        }

        throw new InvalidOperationException(
            $"No free port in the pool {FirstPort}-{FirstPort + PoolSize - 1}.");
    }

    /// <summary>A started listener on a pool port, retrying when the port is taken in between.</summary>
    public static HttpListener Listen(out int port)
    {
        for (var attempt = 1; ; attempt++)
        {
            port = FreePort();

            var listener = new HttpListener();

            try
            {
                listener.Prefixes.Add($"http://localhost:{port}/");
                listener.Start();
                return listener;
            }
            catch (HttpListenerException) when (attempt < BindAttempts)
            {
                listener.Close();
            }
            catch
            {
                listener.Close();
                throw;
            }
        }
    }

    /// <summary>Something that answers once, with the status asked for, and then stops.</summary>
    public static HttpListener ServeOnFreePort(HttpStatusCode status, out int port)
    {
        var listener = Listen(out port);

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

    private static bool IsFree(int port)
    {
        var listener = new TcpListener(IPAddress.Loopback, port);

        try
        {
            listener.Start();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
        finally
        {
            listener.Stop();
        }
    }
}
