namespace KnowledgeNetworkCode.Orchestration.Processes;

/// <summary>The folders the PATH variable names, in order, where a bare program name is looked for.</summary>
public static class SearchPath
{
    public static IEnumerable<string> Folders() =>
        (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
