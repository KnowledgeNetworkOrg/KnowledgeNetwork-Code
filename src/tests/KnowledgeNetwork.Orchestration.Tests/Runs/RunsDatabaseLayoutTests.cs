using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

/// <summary>
/// The runs database's layout rule, which the store and the wipe both read so neither can disagree
/// about which file is a layout mismatch and which is not this tool's at all.
/// </summary>
public sealed class RunsDatabaseLayoutTests
{
    [Fact]
    public void Classify_CurrentVersion_IsNone() =>
        Assert.Equal(
            RunsDatabaseProblem.None,
            RunsDatabaseLayout.Classify(RunsDatabaseLayout.Version, holdsTables: true, holdsRunsTable: true));

    [Fact]
    public void Classify_VersionZeroWithNoTables_IsNone() =>
        Assert.Equal(RunsDatabaseProblem.None, RunsDatabaseLayout.Classify(0, holdsTables: false, holdsRunsTable: false));

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(7)]
    public void Classify_OlderVersionWithARunsTable_IsOlder(int version) =>
        Assert.Equal(RunsDatabaseProblem.Older, RunsDatabaseLayout.Classify(version, holdsTables: true, holdsRunsTable: true));

    [Fact]
    public void Classify_NewerVersionWithARunsTable_IsNewer() =>
        Assert.Equal(
            RunsDatabaseProblem.Newer,
            RunsDatabaseLayout.Classify(RunsDatabaseLayout.Version + 1, holdsTables: true, holdsRunsTable: true));

    [Theory]
    [InlineData(3)]
    [InlineData(9)]
    public void Classify_AnyOtherVersionWithNoRunsTable_IsNotThisToolsFile(int version) =>
        Assert.Equal(
            RunsDatabaseProblem.ForeignTables,
            RunsDatabaseLayout.Classify(version, holdsTables: true, holdsRunsTable: false));

    [Fact]
    public void Classify_VersionZeroWithTables_IsForeignTables() =>
        Assert.Equal(RunsDatabaseProblem.ForeignTables, RunsDatabaseLayout.Classify(0, holdsTables: true, holdsRunsTable: true));

    [Fact]
    public void LooksLikeRunsTable_EveryRequiredColumn_IsTrue() =>
        Assert.True(RunsDatabaseLayout.LooksLikeRunsTable(
            [.. RunsDatabaseLayout.RunsTableColumns.Select(column => column.ToUpperInvariant()), "Extra"]));

    [Fact]
    public void LooksLikeRunsTable_AColumnMissing_IsFalse() =>
        Assert.False(RunsDatabaseLayout.LooksLikeRunsTable(RunsDatabaseLayout.RunsTableColumns.Skip(1)));

    [Fact]
    public void LooksLikeRunsTable_AnotherProgramsRunsTable_IsFalse() =>
        Assert.False(RunsDatabaseLayout.LooksLikeRunsTable(["Id", "Distance"]));

    [Fact]
    public void FilesToDelete_Always_NamesTheSideFilesThenTheDatabaseButNotTheLock()
    {
        var path = Path.Combine(Path.GetTempPath(), "kn-layout", "runs.db");

        // The database last, so a side file that will not go leaves the database in place.
        Assert.Equal(
            [path + "-wal", path + "-shm", path],
            RunsDatabaseLayout.FilesToDelete(path));
    }
}
