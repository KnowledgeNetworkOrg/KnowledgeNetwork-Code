using System.Net;
using System.Net.Sockets;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Conditions;

/// <summary>
/// Addresses on this machine for a test to probe: one nothing is using, or one that answers.
/// </summary>
internal static class LocalAddresses
{
    /// <summary>The ports a run may use, counted from here in blocks that a run claims for itself.</summary>
    private const int FirstPort = 20000;

    private const int PoolSize = 100;

    private const int BlockSize = 10;

    private const int BlockCount = PoolSize / BlockSize;

    /// <summary>How many times a bind is tried when another program takes the port in between.</summary>
    private const int BindAttempts = 5;

    /// <summary>The variable that names the block a run prefers, which <c>five-at-once.ps1</c> sets.</summary>
    private const string BlockVariable = "KN_TEST_PORT_BLOCK";

    /// <summary>
    /// Where a run's claim on its block lives. A block is held rather than found free, because two
    /// runs can check the same port in the same instant and only one of them can bind it.
    /// </summary>
    private static readonly string LockFolder =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "kn-tests-port-blocks");

    /// <summary>Held open for as long as this process runs, which is what keeps the claim.</summary>
    private static FileStream? claim;

    /// <summary>
    /// The block this process may use, claimed on first use rather than at startup, so a host that
    /// starts no port test holds no block.
    /// </summary>
    private static readonly Lazy<int> Block = new(ClaimBlock);

    /// <summary>The next port to try within the block, seeded from the process id.</summary>
    private static int next = Environment.ProcessId % BlockSize;

    /// <summary>
    /// A port in this process's block that nothing is using, found by trying the next one in turn.
    /// </summary>
    /// <remarks>
    /// The block is the run's own, so another run cannot take a port between the check and the
    /// caller's bind. Another program still can: a listener retries its bind and then names the
    /// port, while a caller that only probes the address can still lose that race.
    /// </remarks>
    public static int FreePort()
    {
        var block = Block.Value;
        var start = Interlocked.Increment(ref next);

        for (var attempt = 0; attempt < BlockSize; attempt++)
        {
            var port = FirstPort + (block * BlockSize) + ((start + attempt) % BlockSize);

            if (IsFree(port))
            {
                return port;
            }
        }

        throw new InvalidOperationException(
            $"Test resource collision: no free port left in block {BlockRange(block)}, which this "
            + $"process claimed through {LockFolder}. Another program, or this process's own tests, "
            + $"may be using it.");
    }

    /// <summary>A started listener on a port in this process's block, retrying when the port is taken in between.</summary>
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
            catch (HttpListenerException ex)
            {
                listener.Close();
                throw new InvalidOperationException(
                    $"Test resource collision: port {port} in block {BlockRange(Block.Value)} could "
                    + $"not be bound after {BindAttempts} attempts ({ex.Message}). Another program "
                    + $"may be holding it; this process claims its block through {LockFolder}.", ex);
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

    /// <summary>Claims a block for this process, the preferred one first, or reports which one it could not get.</summary>
    private static int ClaimBlock()
    {
        var preferred = PreferredBlock();

        for (var offset = 0; offset < BlockCount; offset++)
        {
            var block = (preferred + offset) % BlockCount;

            if (TryClaim(block))
            {
                return block;
            }
        }

        throw new InvalidOperationException(
            $"Test resource collision: no free port block in {FirstPort}-{FirstPort + PoolSize - 1}: "
            + $"each of the {BlockCount} blocks is held by a process through an exclusive file in "
            + $"{LockFolder}, so another run started at the same time is still holding one. "
            + $"{BlockVariable} names the block a run prefers.");
    }

    /// <summary>The block <c>KN_TEST_PORT_BLOCK</c> names, or the one this process id points at.</summary>
    private static int PreferredBlock()
    {
        var named = Environment.GetEnvironmentVariable(BlockVariable);

        if (string.IsNullOrWhiteSpace(named))
        {
            return Environment.ProcessId % BlockCount;
        }

        if (int.TryParse(named, out var block) && block >= 0 && block < BlockCount)
        {
            return block;
        }

        throw new InvalidOperationException(
            $"{BlockVariable} is \"{named}\", but it must name a block from 0 to {BlockCount - 1}.");
    }

    /// <summary>Takes the exclusive claim on <paramref name="block"/>, or says it is already held.</summary>
    private static bool TryClaim(int block)
    {
        if (claim is not null)
        {
            throw new InvalidOperationException(
                "A process claims one port block; ClaimBlock is called once, through Block.");
        }

        Directory.CreateDirectory(LockFolder);

        try
        {
            claim = new FileStream(
                System.IO.Path.Combine(LockFolder, $"block-{block}.lock"),
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None);

            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>The ports of <paramref name="block"/>, as <c>first-last</c>.</summary>
    private static string BlockRange(int block) =>
        $"{FirstPort + (block * BlockSize)}-{FirstPort + ((block + 1) * BlockSize) - 1}";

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
