using System.Globalization;
using KnowledgeNetworkCode.Orchestration.Startup;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Startup;

/// <summary>
/// The file one copy of the tool holds so that no second copy can start on the same data folder.
/// </summary>
/// <remarks>
/// Every test makes its own folder under the system temp folder and removes it afterwards. None
/// touches the real <c>%LocalAppData%\KnowledgeNetwork-Code</c>, whose lock belongs to the copy of
/// the tool that is running while these run.
/// </remarks>
public sealed class InstanceLockTests
{
    [Fact]
    public void TryAcquire_FreshFolder_HoldsProcessId()
    {
        // A refusal names the running copy by the id this file holds.
        using var folder = new TempFolder();
        var data = DataFolder.Resolve(folder.Path);

        using var held = InstanceLock.TryAcquire(data);

        held.ShouldNotBeNull();

        // Read through a handle that permits the lock's own write access; File.ReadAllText does
        // not, because it shares only for reading.
        using var reader = new StreamReader(new FileStream(
            data.LockFile,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite));

        int.Parse(reader.ReadToEnd(), CultureInfo.InvariantCulture).ShouldBe(Environment.ProcessId);
    }

    [Fact]
    public void TryAcquire_AlreadyHeld_ReturnsNull()
    {
        // The case the whole class exists for: a second copy must be refused while the first holds
        // the folder, and refused with no exception so the caller can say why.
        using var folder = new TempFolder();
        var data = DataFolder.Resolve(folder.Path);

        using var held = InstanceLock.TryAcquire(data);
        held.ShouldNotBeNull();

        InstanceLock.TryAcquire(DataFolder.Resolve(folder.Path)).ShouldBeNull();
    }

    [Fact]
    public void TryAcquire_LockFileOlderCopiesTake_ReturnsNull()
    {
        // An older copy locked runs.db.lock beside the database, which by default sat in this
        // folder. Taking the same file keeps an older copy and this one from running side by side.
        using var folder = new TempFolder();
        using var older = new FileStream(
            Path.Combine(folder.Path, "runs.db.lock"),
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.Read);

        InstanceLock.TryAcquire(DataFolder.Resolve(folder.Path)).ShouldBeNull();
    }

    [Fact]
    public void TryAcquire_AfterRelease_Succeeds()
    {
        // A copy that has let go does not lock out the next start.
        using var folder = new TempFolder();
        var data = DataFolder.Resolve(folder.Path);

        var first = InstanceLock.TryAcquire(data);
        first.ShouldNotBeNull();
        first!.Dispose();

        using var second = InstanceLock.TryAcquire(data);
        second.ShouldNotBeNull();
    }

    [Fact]
    public void TryAcquire_MissingFolder_CreatesFolder()
    {
        // A fresh install has not made its data folder yet.
        using var folder = new TempFolder();
        var nested = Path.Combine(folder.Path, "missing", "deeper");

        using var held = InstanceLock.TryAcquire(DataFolder.Resolve(nested));

        held.ShouldNotBeNull();
        Directory.Exists(nested).ShouldBeTrue();
    }

    [Fact]
    public void TryAcquire_FolderNameTooLong_Throws()
    {
        // 256 characters is past the file system's limit for one name.
        using var folder = new TempFolder();
        var data = DataFolder.Resolve(Path.Combine(folder.Path, new string('a', 256)));

        Should.Throw<IOException>(() => InstanceLock.TryAcquire(data));
    }

    [Fact]
    public void HolderOf_WhileHeld_ReturnsProcessId()
    {
        // What the refusal sentence names: the copy that is running.
        using var folder = new TempFolder();
        var data = DataFolder.Resolve(folder.Path);

        using var held = InstanceLock.TryAcquire(data);

        InstanceLock.HolderOf(data).ShouldBe(Environment.ProcessId);
    }

    [Fact]
    public void HolderOf_NoLockFile_ReturnsNull()
    {
        // Nothing to name, and no reason to interrupt a start over it.
        using var folder = new TempFolder();

        InstanceLock.HolderOf(DataFolder.Resolve(folder.Path)).ShouldBeNull();
    }

    [Fact]
    public void Covers_PathInsideHeldFolder_ReturnsTrue()
    {
        using var folder = new TempFolder();
        var data = DataFolder.Resolve(folder.Path);

        using var held = InstanceLock.TryAcquire(data);

        InstanceLock.Covers(Path.Combine(data.Workspaces, "runs")).ShouldBeTrue();
    }

    [Fact]
    public void Covers_SecondCopyWithAnotherDataFolder_ReturnsFalseForFirstCopysFolders()
    {
        // A second copy with a data folder of its own starts, but speaks for none of the first
        // copy's folders (#538).
        using var first = new TempFolder();
        using var second = new TempFolder();
        var firstData = DataFolder.Resolve(first.Path);
        var secondData = DataFolder.Resolve(second.Path);

        using var secondLock = InstanceLock.TryAcquire(secondData);
        secondLock.ShouldNotBeNull();

        InstanceLock.Covers(Path.Combine(firstData.Workspaces, "runs")).ShouldBeFalse();
        InstanceLock.Covers(firstData.RunsDatabase).ShouldBeFalse();
    }

    [Fact]
    public void Covers_AfterRelease_ReturnsFalse()
    {
        // Once the handle is closed another copy may take the folder, so this one no longer
        // speaks for it.
        using var folder = new TempFolder();
        var data = DataFolder.Resolve(folder.Path);

        InstanceLock.TryAcquire(data)!.Dispose();

        InstanceLock.Covers(data.Workspaces).ShouldBeFalse();
    }
}
