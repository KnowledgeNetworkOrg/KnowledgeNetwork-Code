using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Storage;

/// <summary>
/// The runs database's layout rule, which the store and the wipe both read so neither can disagree
/// about which file is a layout mismatch and which is not this tool's at all.
/// </summary>
public sealed class RunsDatabaseLayoutTests
{
    [Fact]
    public void Classify_CurrentVersion_IsNone() =>
        RunsDatabaseLayout.Classify(RunsDatabaseLayout.Version, holdsTables: true, holdsRunsTable: true).ShouldBe(RunsDatabaseProblem.None);

    [Fact]
    public void Classify_VersionZeroWithNoTables_IsNone() =>
        RunsDatabaseLayout.Classify(0, holdsTables: false, holdsRunsTable: false).ShouldBe(RunsDatabaseProblem.None);

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void Classify_OlderVersionWithARunsTable_IsOlder(int version) =>
        RunsDatabaseLayout.Classify(version, holdsTables: true, holdsRunsTable: true).ShouldBe(RunsDatabaseProblem.Older);

    [Fact]
    public void Classify_NewerVersionWithARunsTable_IsNewer() =>
        RunsDatabaseLayout.Classify(RunsDatabaseLayout.Version + 1, holdsTables: true, holdsRunsTable: true).ShouldBe(RunsDatabaseProblem.Newer);

    [Theory]
    [InlineData(3)]
    [InlineData(9)]
    public void Classify_AnyOtherVersionWithNoRunsTable_IsNotThisToolsFile(int version) =>
        RunsDatabaseLayout.Classify(version, holdsTables: true, holdsRunsTable: false).ShouldBe(RunsDatabaseProblem.ForeignTables);

    [Fact]
    public void Classify_VersionZeroWithTables_IsForeignTables() =>
        RunsDatabaseLayout.Classify(0, holdsTables: true, holdsRunsTable: true).ShouldBe(RunsDatabaseProblem.ForeignTables);

    [Fact]
    public void LooksLikeRunsTable_EveryRequiredColumn_IsTrue() =>
        RunsDatabaseLayout.LooksLikeRunsTable(
            [.. RunsDatabaseLayout.RunsTableColumns.Select(column => column.ToUpperInvariant()), "Extra"]).ShouldBeTrue();

    [Fact]
    public void LooksLikeRunsTable_AColumnMissing_IsFalse() =>
        RunsDatabaseLayout.LooksLikeRunsTable(RunsDatabaseLayout.RunsTableColumns.Skip(1)).ShouldBeFalse();

    [Fact]
    public void LooksLikeRunsTable_AnotherProgramsRunsTable_IsFalse() =>
        RunsDatabaseLayout.LooksLikeRunsTable(["Id", "Distance"]).ShouldBeFalse();

    [Fact]
    public void FilesToDelete_Always_NamesTheSideFilesThenTheDatabaseButNotTheLock()
    {
        var path = Path.Combine(Path.GetTempPath(), "kn-layout", "runs.db");

        // The database last, so a side file that will not go leaves the database in place.
        RunsDatabaseLayout.FilesToDelete(path).ShouldBe([path + "-wal", path + "-shm", path]);
    }
}
