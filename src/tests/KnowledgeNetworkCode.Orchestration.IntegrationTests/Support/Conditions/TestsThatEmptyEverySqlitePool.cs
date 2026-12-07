namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Conditions;

/// <summary>
/// Test classes that empty every SQLite connection pool in the process run alone, once nothing
/// else is running.
/// </summary>
/// <remarks>
/// The pool is shared by the whole test process. The runs database's wipe empties all of it
/// (<c>SqliteConnection.ClearAllPools</c>) so its files can be deleted on Windows, and a test
/// mid-query beside it fails with "cannot access a disposed object". Every other test that opens
/// a SQLite file lets go of only its own folder's connections (<see cref="SqliteFiles"/>) and runs
/// side by side with the rest.
/// </remarks>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TestsThatEmptyEverySqlitePool
{
    public const string Name = "Tests that empty every SQLite pool";
}
