using System.Globalization;
using KnowledgeNetwork.Orchestration.Startup;

namespace KnowledgeNetwork.Orchestration.Tests.Startup;

/// <summary>
/// The file one copy of the tool holds so that no second copy can start beside it.
/// </summary>
/// <remarks>
/// Every test makes its own folder under the system temp folder and removes it afterwards. None
/// touches the real <c>%LocalAppData%\KnowledgeNetwork-Code</c>, whose lock belongs to the copy of
/// the tool that is running while these run.
/// </remarks>
public sealed class InstanceLockTests
{
    [Fact]
    public void TryAcquire_FreshPath_HoldsProcessId()
    {
        // A refusal names the running copy by the id this file holds.
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "runs.db.lock");

        using var held = InstanceLock.TryAcquire(path);

        Assert.NotNull(held);

        // Read through a handle that permits the lock's own write access; File.ReadAllText does
        // not, because it shares only for reading.
        using var reader = new StreamReader(new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite));

        Assert.Equal(
            Environment.ProcessId,
            int.Parse(reader.ReadToEnd(), CultureInfo.InvariantCulture));
    }

    [Fact]
    public void TryAcquire_AlreadyHeld_ReturnsNull()
    {
        // The case the whole class exists for: a second copy must be refused while the first holds
        // the file, and refused with no exception so the caller can say why.
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "runs.db.lock");

        using var held = InstanceLock.TryAcquire(path);
        Assert.NotNull(held);

        Assert.Null(InstanceLock.TryAcquire(path));
    }

    [Fact]
    public void TryAcquire_AfterRelease_Succeeds()
    {
        // A copy that has let go does not lock out the next start.
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "runs.db.lock");

        var first = InstanceLock.TryAcquire(path);
        Assert.NotNull(first);
        first!.Dispose();

        using var second = InstanceLock.TryAcquire(path);
        Assert.NotNull(second);
    }

    [Fact]
    public void TryAcquire_MissingFolder_CreatesFolder()
    {
        // The lock sits beside the runs database, whose folder a fresh install has not made yet.
        using var folder = new TempFolder();
        var nested = Path.Combine(folder.Path, "missing", "deeper");
        var path = Path.Combine(nested, "runs.db.lock");

        using var held = InstanceLock.TryAcquire(path);

        Assert.NotNull(held);
        Assert.True(Directory.Exists(nested));
    }

    [Fact]
    public void TryAcquire_FileNameTooLong_Throws()
    {
        // 256 characters is past the file system's limit for one name.
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, new string('a', 256) + ".lock");

        Assert.ThrowsAny<IOException>(() => InstanceLock.TryAcquire(path));
    }

    [Fact]
    public void HolderOf_WhileHeld_ReturnsProcessId()
    {
        // What the refusal sentence names: the copy that is running.
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "runs.db.lock");

        using var held = InstanceLock.TryAcquire(path);

        Assert.Equal(Environment.ProcessId, InstanceLock.HolderOf(path));
    }

    [Fact]
    public void HolderOf_MissingPath_ReturnsNull()
    {
        // Nothing to name, and no reason to interrupt a start over it.
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "runs.db.lock");

        Assert.Null(InstanceLock.HolderOf(path));
    }
}
