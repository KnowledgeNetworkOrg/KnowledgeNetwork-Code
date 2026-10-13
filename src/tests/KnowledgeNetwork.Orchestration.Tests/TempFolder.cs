namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>A throwaway folder standing in for a run's working copy.</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder(string prefix = "kn-record-") =>
        Path = System.IO.Directory.CreateTempSubdirectory(prefix).FullName;

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            // Git marks objects and refs read-only, and Windows refuses to delete those until the
            // flag is cleared.
            foreach (var file in System.IO.Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            System.IO.Directory.Delete(Path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
        }
    }
}
