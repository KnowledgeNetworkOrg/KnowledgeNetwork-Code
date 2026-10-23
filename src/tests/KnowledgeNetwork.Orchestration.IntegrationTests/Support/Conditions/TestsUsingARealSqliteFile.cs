namespace KnowledgeNetwork.Orchestration.IntegrationTests.Support.Conditions;

/// <summary>
/// Test classes that open a real SQLite file run one after another, not side by side.
/// </summary>
/// <remarks>
/// The connection pool is shared by the whole test process, and several of these classes empty it
/// (<c>SqliteConnection.ClearAllPools</c>) so a file can be deleted on Windows. Emptied while another
/// class is mid-query, the other class fails with "cannot access a disposed object". Running them in
/// one group removes that overlap without changing what the program under test does.
/// </remarks>
[CollectionDefinition(Name)]
public sealed class TestsUsingARealSqliteFile
{
    public const string Name = "Tests using a real SQLite file";
}
