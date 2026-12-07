namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Files;

/// <summary>
/// The list the locked-files guard tests start from: one locked file, one locked folder, and one
/// file a card may name.
/// </summary>
internal static class LockedFilesList
{
    internal const string Text = "[locked]\nCLAUDE.md\ndocs/ADR-*.md\n\n[named by the card]\nstart.cmd\n";
}
