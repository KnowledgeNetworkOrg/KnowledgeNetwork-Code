using System.Security;

namespace KnowledgeNetworkCode.Orchestration;

/// <summary>
/// The one list of errors that mean "the disk said no".
/// </summary>
public static class DiskErrors
{
    /// <summary>
    /// Every fault <c>File.WriteAllText</c> and <c>File.Delete</c> document, and nothing else.
    /// </summary>
    /// <remarks>
    /// Cancellation is deliberately not in the list. A step being cancelled is not a filesystem
    /// error, and swallowing it here would leave the run working after it had been told to stop.
    /// </remarks>
    public static bool Includes(Exception ex) =>
        ex is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or NotSupportedException
            or SecurityException;
}
