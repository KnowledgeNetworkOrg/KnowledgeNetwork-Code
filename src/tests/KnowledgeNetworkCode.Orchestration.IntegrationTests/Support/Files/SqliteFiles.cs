using Microsoft.Data.Sqlite;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Files;

/// <summary>
/// Lets go of the pooled connections to the SQLite files in one folder, so the folder can be
/// deleted on Windows.
/// </summary>
/// <remarks>
/// Only that folder's. The pool is shared by the whole test process, and emptying all of it
/// (<c>SqliteConnection.ClearAllPools</c>) breaks another test mid-query with "cannot access a
/// disposed object" — which is why a test that does so has to run alone. A pool belongs to one
/// connection string, so both spellings a test's file is opened by are let go of: the store's,
/// built from the full path by the same builder, and a test's own <c>Data Source=</c> string.
/// </remarks>
internal static class SqliteFiles
{
    public static void LetGoOfDatabasesIn(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(folder, "*.db", SearchOption.AllDirectories))
        {
            var path = Path.GetFullPath(file);

            // The store's spelling, and a test's own: the builder quotes a path with a space in it,
            // and a test's "Data Source=" string does not, so each names a pool of its own.
            string[] spellings = [new SqliteConnectionStringBuilder { DataSource = path }.ToString(), $"Data Source={path}"];

            foreach (var connectionString in spellings)
            {
                using var connection = new SqliteConnection(connectionString);

                SqliteConnection.ClearPool(connection);
            }
        }
    }
}
