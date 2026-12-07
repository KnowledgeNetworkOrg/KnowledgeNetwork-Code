using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace KnowledgeNetworkCode.Orchestration.Startup;

/// <summary>
/// One copy of the tool at a time per data folder, held by an open file inside it.
/// </summary>
/// <remarks>
/// <b>An open handle, not a process id.</b> Writing a process id and later asking whether that
/// process is alive reads wrongly after a crash or a reboot, when the same number can belong to an
/// unrelated program. An open file handle belongs to the operating system, which releases it the
/// moment this process ends — including a crash or a killed process — so there is never a stale
/// lock to clean up by hand. The process id is written only so a refusal can name the copy that is
/// running.
///
/// <b>On the whole data folder, not the runs database or the network address</b> (#538). The
/// address is a setting and can differ between two copies, and the database is only part of what
/// two copies must not share: that is everything the data folder holds.
/// </remarks>
public sealed class InstanceLock : IDisposable
{
    /// <summary>The data folders this process holds the lock on, so a clean-up can ask before it deletes.</summary>
    /// <remarks>
    /// Static because the lock itself is a fact about the process, not about any one object: the
    /// operating system holds it for the process until the handle closes.
    /// </remarks>
    private static readonly ConcurrentDictionary<InstanceLock, DataFolder> Held = new();

    private readonly FileStream _stream;

    private InstanceLock(FileStream stream) => _stream = stream;

    /// <summary>
    /// Whether this process holds the lock on a data folder that holds <paramref name="path"/>.
    /// </summary>
    /// <remarks>
    /// Asked by every clean-up that deletes folders: a copy deletes only what it holds the lock
    /// over, so a store it opened somewhere else can never vouch for another copy's folders.
    /// </remarks>
    public static bool Covers(string path) => Held.Values.Any(folder => folder.Holds(path));

    /// <summary>
    /// Takes the lock on <paramref name="folder"/>, or returns null when another copy holds it.
    /// Any other failure to open the file throws.
    /// </summary>
    /// <remarks>The file is left behind on release: the open handle is the lock, not the file.</remarks>
    public static InstanceLock? TryAcquire(DataFolder folder)
    {
        var acquired = TryAcquire(folder.LockFile);

        if (acquired is not null)
        {
            Held[acquired] = folder;
        }

        return acquired;
    }

    /// <summary>
    /// The process id written into <paramref name="folder"/>'s lock file, or null when none can be read.
    /// </summary>
    /// <remarks>It decides nothing: whether the lock is held is the open handle's answer.</remarks>
    public static int? HolderOf(DataFolder folder) => HolderOf(folder.LockFile);

    private static InstanceLock? TryAcquire(string lockPath)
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

    private static int? HolderOf(string lockPath)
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

    public void Dispose()
    {
        Held.TryRemove(this, out _);
        _stream.Dispose();
    }
}
