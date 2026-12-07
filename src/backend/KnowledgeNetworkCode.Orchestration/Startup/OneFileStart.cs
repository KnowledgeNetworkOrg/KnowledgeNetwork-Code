using System.Diagnostics;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.Startup;

public interface IOneFileStart
{
    /// <summary>
    /// Looks for everything the tool needs, before the engine starts listening.
    /// </summary>
    /// <returns>False when something is missing that cannot be worked around.</returns>
    Task<bool> CheckPrerequisitesAsync(TextWriter say, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the page served and opens it, once the engine is answering.
    /// </summary>
    /// <returns>False when the page could not be got running, having said why.</returns>
    Task<bool> OpenTheBoardAsync(
        TextWriter say,
        IReadOnlyList<string> engineAddresses,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Starting the whole tool, in the order a person would expect it to happen.
/// </summary>
/// <remarks>
/// <b>This is deliberately interim.</b> The settled answer for a desktop shell is Electron, later.
/// What is here should be read as the honest stopgap it is, and not quietly become the plan.
///
/// It is nevertheless written in the engine rather than as a script, for two reasons that are
/// about the destination rather than about now. Tying a child program's life to this one's is
/// enforceable from here and not from a script — see <see cref="ChildProcessGroup"/> — and the
/// order below is exactly what a desktop shell will have to do too: check, start the other half,
/// wait for it to really answer, then show it. Written here it gets reused; written as a script it
/// gets thrown away.
///
/// <b>Why it narrates.</b> Everything here can take seconds, and two of the steps can take
/// minutes on a fresh machine. Whoever double-clicked a file is owed a running account of what is
/// happening, in words, and a failure that says which part failed and what to do.
/// </remarks>
public sealed class OneFileStart(
    IToolchainCheck toolchain,
    IPageServer pageServer,
    IOptions<StartupOptions> options,
    DataFolder data) : IOneFileStart
{
    private readonly StartupOptions _options = options.Value;

    public async Task<bool> CheckPrerequisitesAsync(
        TextWriter say,
        CancellationToken cancellationToken = default)
    {
        say.WriteLine();
        say.WriteLine("KnowledgeNetwork-Code");
        say.WriteLine();
        say.WriteLine("Checking what this machine has...");

        var report = await toolchain.RunAsync(cancellationToken);

        foreach (var finding in report.Findings.Where(f => f.Satisfied))
        {
            say.WriteLine($"  {finding.Name,-14} {finding.Detail}");
        }

        foreach (var warning in report.Warnings)
        {
            say.WriteLine($"  {warning.Name,-14} missing");
            say.WriteLine($"  {"",-14} {warning.Detail}");
        }

        if (report.CanStart)
        {
            return true;
        }

        say.WriteLine();
        say.WriteLine(report.Blockers.Count == 1
            ? "It cannot start yet. One thing needs fixing first:"
            : $"It cannot start yet. {report.Blockers.Count} things need fixing first:");

        foreach (var blocker in report.Blockers)
        {
            say.WriteLine();
            say.WriteLine($"  {blocker.Name}");
            say.WriteLine($"    {blocker.Detail}");
        }

        say.WriteLine();
        return false;
    }

    public async Task<bool> OpenTheBoardAsync(
        TextWriter say,
        IReadOnlyList<string> engineAddresses,
        CancellationToken cancellationToken = default)
    {
        var engine = engineAddresses.FirstOrDefault() ?? "http://localhost:5000";

        say.WriteLine();
        say.WriteLine($"The engine is listening on {engine}.");

        PageServerResult page;
        try
        {
            var narration = new Progress<string>(line => say.WriteLine(line));
            page = await pageServer.EnsureRunningAsync(narration, cancellationToken);
        }
        catch (PageServerException ex)
        {
            say.WriteLine();
            say.WriteLine($"The page could not be started. {ex.Message}");

            if (ex.RecentOutput is not null)
            {
                say.WriteLine();
                say.WriteLine("What it said before stopping:");
                say.WriteLine(ex.RecentOutput);
            }

            say.WriteLine();
            return false;
        }

        if (page.UntrackedReason is not null)
        {
            // Said out loud rather than swallowed: the consequence of this lands later, as a port
            // still held after the tool has gone, and by then the cause is unguessable.
            say.WriteLine(
                $"Note: the page server could not be tied to this window ({page.UntrackedReason}). " +
                "It may need stopping by hand.");
        }

        if (_options.OpenBrowser)
        {
            OpenInBrowser(say, page.Url);
        }

        say.WriteLine();
        say.WriteLine($"  Board          {page.Url}");
        say.WriteLine($"  Engine         {engine}");
        say.WriteLine($"  API explorer   {engine.TrimEnd('/')}/swagger");

        // Where both halves are kept. Named every time rather than only on failure, because the
        // moment you want this path is the moment the window has already gone.
        say.WriteLine($"  Logs kept in   {data.Logs}");

        say.WriteLine();
        say.WriteLine(page.Outcome == PageServerOutcome.Started
            ? "Close this window, or press Ctrl+C, to stop both halves."
            : "Close this window, or press Ctrl+C, to stop the engine. The page server was " +
              "already running and will be left as it was.");
        say.WriteLine();

        return true;
    }

    /// <summary>Hands the address to whatever the machine uses to open links.</summary>
    /// <remarks>
    /// Failing to open a browser is not a reason to fail the start: the address has just been
    /// printed, and opening it by hand is a click. Saying so beats stopping.
    /// </remarks>
    private static void OpenInBrowser(TextWriter say, string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            say.WriteLine($"Could not open a browser automatically ({ex.Message}). Open {url} yourself.");
        }
    }
}
