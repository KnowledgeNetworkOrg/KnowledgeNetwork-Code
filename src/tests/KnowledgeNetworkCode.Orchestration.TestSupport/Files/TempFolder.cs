namespace KnowledgeNetworkCode.Orchestration.TestSupport.Files;

/// <summary>
/// A throwaway folder made under <c>%TEMP%\kn-tests\</c>, or under the folder
/// <c>KN_TEST_TEMP_ROOT</c> names, deleted when it is disposed: a run's working copy, but also a
/// record folder, a git repository or a merge folder.
/// </summary>
internal sealed class TempFolder : IDisposable
{
    private const int CreateAttempts = 5;

    private const int DeleteAttempts = 5;

    /// <summary>The variable that gives a run a root of its own, which <c>five-at-once.ps1</c> sets.</summary>
    private const string RootVariable = "KN_TEST_TEMP_ROOT";

    private static readonly string Parent = Root();

    public TempFolder(string prefix = "kn-record-")
    {
        Path = NewFolder(prefix);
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

    private static string Root()
    {
        var named = Environment.GetEnvironmentVariable(RootVariable);

        return string.IsNullOrWhiteSpace(named)
            ? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "kn-tests")
            : named;
    }

    private static string NewFolder(string prefix)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                System.IO.Directory.CreateDirectory(Parent);
                return System.IO.Directory
                    .CreateDirectory(System.IO.Path.Combine(Parent, prefix + System.IO.Path.GetRandomFileName()))
                    .FullName;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == CreateAttempts)
                {
                    var named = Environment.GetEnvironmentVariable(RootVariable);

                    throw new InvalidOperationException(
                        $"Test resource collision: no throwaway folder could be made under {Parent}"
                        + (string.IsNullOrWhiteSpace(named) ? string.Empty : $" (from {RootVariable})")
                        + $" after {CreateAttempts} attempts ({ex.Message}).", ex);
                }

                Thread.Sleep(TimeSpan.FromMilliseconds(20 * attempt));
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
