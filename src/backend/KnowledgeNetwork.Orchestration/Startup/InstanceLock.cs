using System.Globalization;
using System.Text;

namespace KnowledgeNetwork.Orchestration.Startup;

/// <summary>
/// One copy of the tool at a time, held by an open file beside the runs database.
/// </summary>
/// <remarks>
/// <b>An open handle, not a process id.</b> Writing a process id and later asking whether that
/// process is alive reads wrongly after a crash or a reboot, when the same number can belong to an
/// unrelated program. An open file handle belongs to the operating system, which releases it the
/// moment this process ends — including a crash or a killed process — so there is never a stale
/// lock to clean up by hand. The process id is written only so a refusal can name the copy that is
/// running.
///
/// <b>Beside the runs database, not the network address.</b> The address is a setting and can
/// differ between two copies; the database is what two copies must not share. Anyone pointing the
/// database at another file — a test, a second install — gets a lock of their own automatically.
/// </remarks>
public sealed class InstanceLock : IDisposable
{
    private readonly FileStream _stream;

    private InstanceLock(FileStream stream) => _stream = stream;

    /// <summary>The lock file that guards <paramref name="runsDatabasePath"/>.</summary>
    public static string PathFor(string runsDatabasePath) => runsDatabasePath + ".lock";

    /// <summary>
    /// Takes the lock at <paramref name="lockPath"/>, or returns null when another process holds it.
    /// Any other failure to open the file throws.
    /// </summary>
    /// <remarks>The file is left behind on release: the open handle is the lock, not the file.</remarks>
    public static InstanceLock? TryAcquire(string lockPath)
    {
        var folder = Path.GetDirectoryName(lockPath);
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        FileStream stream;

        try
        {
            stream = new FileStream(
                lockPath,
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.Read);
        }
        catch (IOException ex) when (ex.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021))
        {
            // Sharing and lock violations are the only failures that mean another process is
            // holding the file, which is the whole question this asks. Every other IOException —
            // a path the file system rejects, an unreachable share — is this start's own failure;
            // swallowing it would refuse the start and name the process id a finished start left
            // in the file, hiding the real reason.
            return null;
        }

        try
        {
            var id = Encoding.UTF8.GetBytes(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));

            stream.SetLength(0);
            stream.Seek(0, SeekOrigin.Begin);
            stream.Write(id);
            stream.Flush();
        }
        catch
        {
            // Hand back a halfway-written file's handle at once rather than hold a lock this
            // process never managed to claim.
            stream.Dispose();
            throw;
        }

        return new InstanceLock(stream);
    }

    /// <summary>
    /// The process id written into <paramref name="lockPath"/>, or null when none can be read.
    /// </summary>
    /// <remarks>It decides nothing: whether the lock is held is the open handle's answer.</remarks>
    public static int? HolderOf(string lockPath)
    {
        try
        {
            using var stream = new FileStream(
                lockPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite);

            using var reader = new StreamReader(stream, Encoding.UTF8);

            return int.TryParse(
                reader.ReadToEnd().Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var id)
                ? id
                : null;
        }
        catch
        {
            // Missing, unreadable, or holding something that is not a process id. The caller has
            // nothing to say in that case, which is not a reason to interrupt a start.
            return null;
        }
    }

    public void Dispose() => _stream.Dispose();
}
