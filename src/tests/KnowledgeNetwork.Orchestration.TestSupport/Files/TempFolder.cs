namespace KnowledgeNetwork.Orchestration.TestSupport.Files;

/// <summary>
/// A throwaway folder made under <c>%TEMP%\kn-tests\</c>, deleted when it is disposed: a run's
/// working copy, but also a record folder, a git repository or a merge folder.
/// </summary>
internal sealed class TempFolder : IDisposable
{
    private const int DeleteAttempts = 5;

    private static readonly string Parent =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "kn-tests");

    public TempFolder(string prefix = "kn-record-")
    {
        System.IO.Directory.CreateDirectory(Parent);
        Path = System.IO.Directory
            .CreateDirectory(System.IO.Path.Combine(Parent, prefix + System.IO.Path.GetRandomFileName()))
            .FullName;
    }

    public string Path { get; }

    public void Dispose()
    {
        if (!System.IO.Directory.Exists(Path))
        {
            return;
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // Git marks objects and refs read-only, and Windows refuses to delete those until
                // the flag is cleared.
                foreach (var file in System.IO.Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                System.IO.Directory.Delete(Path, recursive: true);
                return;
            }
            catch (DirectoryNotFoundException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == DeleteAttempts)
                {
                    ReportLeftBehind(Path, ex);
                    return;
                }

                // Git and the virus scanner briefly hold files open on Windows.
                Thread.Sleep(TimeSpan.FromMilliseconds(50 * attempt));
            }
        }
    }

    private static void ReportLeftBehind(string path, Exception error)
    {
        try
        {
            TestContext.Current.SendDiagnosticMessage($"Test folder left behind: {path} ({error.Message})");
        }
        catch
        {
            // Reporting is a courtesy; it must not be what fails a test.
        }
    }
}
