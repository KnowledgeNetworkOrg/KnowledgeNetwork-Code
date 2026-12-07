namespace KnowledgeNetworkCode.Orchestration.Startup;

/// <summary>Whether a start of the page server is under way at this moment.</summary>
/// <remarks>
/// <b>Why this is a thing of its own rather than a field.</b> Two halves need it: the one doing the
/// starting, and the one answering somebody else's question about whether this tool is ready. Held
/// privately it would be knowable only by the half that cannot be asked.
/// <para>
/// <b>The distinction it exists to carry.</b> A board that is not answering because it is still
/// coming up is worth waiting four seconds for; one that is not answering because it has gone is
/// worth restarting. Both look identical from outside, and telling somebody to close their window
/// when all they had to do was wait is the worse of the two mistakes — it costs them the session
/// they already had.
/// </para>
/// <para>
/// Counted rather than set, so that overlapping starts cannot have the first one to finish declare
/// that nothing is happening. Nothing does two at once today; a counter costs nothing and removes
/// the question.
/// </para>
/// </remarks>
public sealed class PageServerStart
{
    private int _underWay;

    public bool UnderWay => Volatile.Read(ref _underWay) != 0;

    /// <summary>Marks a start as under way until the returned handle is disposed.</summary>
    public IDisposable Begin()
    {
        Interlocked.Increment(ref _underWay);

        return new Scope(this);
    }

    /// <summary>Disposed once and once only, however many times it is asked.</summary>
    /// <remarks>
    /// A double release would take the count below what is really happening, which reads as "not
    /// starting" while a start is still going — the exact wrong answer, arrived at silently.
    /// </remarks>
    private sealed class Scope(PageServerStart owner) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                Interlocked.Decrement(ref owner._underWay);
            }
        }
    }
}
