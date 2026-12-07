namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

/// <summary>A list of files as one phrase, shared by every area that names a few to a person.</summary>
public static class FileListText
{
    /// <summary>A list of file names, at most five, then how many were left unnamed.</summary>
    internal static string FilesNamed(IReadOnlyList<string> files)
    {
        var named = string.Join(", ", files.Take(5));

        return files.Count > 5 ? $"{named}, and {files.Count - 5} more" : named;
    }
}
