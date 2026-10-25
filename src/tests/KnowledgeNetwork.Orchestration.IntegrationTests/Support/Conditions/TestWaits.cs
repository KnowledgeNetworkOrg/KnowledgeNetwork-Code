namespace KnowledgeNetwork.Orchestration.IntegrationTests.Support.Conditions;

/// <summary>
/// How long a test waits for something it expects before giving up.
/// </summary>
internal static class TestWaits
{
    /// <summary>
    /// Catches a test that is stuck, never one that is slow: without it a stuck test is caught only
    /// by the suite's ten-minute hang limit, which ends the whole run, reporting nothing else.
    /// </summary>
    public static readonly TimeSpan StuckAfter = TimeSpan.FromMinutes(2);
}
