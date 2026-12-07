namespace KnowledgeNetworkCode.Orchestration.Startup;

/// <summary>Whether anything is listening and talking at an address.</summary>
/// <remarks>
/// <b>Any reply counts, including an error page.</b> The question is whether something is there and
/// answering, not whether it likes the particular path it was asked for.
/// <para>
/// Shared rather than written twice. The page server waits on this while it is coming up, and the
/// engine is asked the same question by whatever is about to start it — a starter that finds one
/// already running should hand over rather than begin a second. Two copies of that question would
/// be two timeouts to keep in step, and the day they disagree is the day one of them is wrong.
/// </para>
/// </remarks>
public static class AddressProbe
{
    /// <summary>How long to wait for a reply before calling it silence.</summary>
    /// <remarks>
    /// Short, because every use of this is something a person is waiting on, and because the
    /// answer it is after — is anything there at all — arrives in milliseconds when it is yes.
    /// A long wait would only ever make a no slower.
    /// </remarks>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3);

    public static Task<bool> AnswersAsync(string url, CancellationToken cancellationToken = default)
        => AnswersAsync(url, DefaultTimeout, cancellationToken);

    public static async Task<bool> AnswersAsync(
        string url,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var client = new HttpClient { Timeout = timeout };

        try
        {
            using var response = await client.GetAsync(
                url,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            return true;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}
