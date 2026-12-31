using KyberDash.Data.Tests.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Application.Tests.Fakes;

/// <summary>Relational stores over a scripted database, so a rebuild runs without a real file.</summary>
internal static class ScriptedStore
{
    /// <summary>A store holding no records, whose schema is current.</summary>
    /// <param name="databasePath">Database file path to report.</param>
    /// <param name="countsNoRecords">Whether the next two reads are the record and session counts, answered with zero.</param>
    /// <returns>The store.</returns>
    public static TestStore Current(string databasePath, bool countsNoRecords = false)
    {
        FakeRelationalStoreFileSystem files = new();
        ScriptedStoreDatabase database = new(databasePath, files);
        if (countsNoRecords)
        {
            database.EnqueueRow(NoRecords);
            database.EnqueueRow(NoSessions);
        }

        return new TestStore(database, files);
    }

    /// <summary>A store that has just been rebuilt from an older schema, so one history import is pending.</summary>
    /// <param name="databasePath">Database file path to report.</param>
    /// <param name="countsNoRecords">Whether the first two reads after the rebuild are the record and session counts, answered with zero.</param>
    /// <returns>The store.</returns>
    public static TestStore Rebuilt(string databasePath, bool countsNoRecords = false)
    {
        FakeRelationalStoreFileSystem files = new();
        files.AddExistingFile(databasePath);
        ScriptedStoreDatabase database = new(databasePath, files);
        database.EnqueueResponse("store_state");
        database.EnqueueResponse("24\t5");
        TestStore store = new(database, files, log: static _ => { });
        store.EnsureInitialized();
        if (countsNoRecords)
        {
            database.EnqueueRow(NoRecords);
            database.EnqueueRow(NoSessions);
        }

        return store;
    }

    private static void NoRecords(SqliteCommand command) => command.CommandText = "SELECT 0 AS record_count;";

    private static void NoSessions(SqliteCommand command) => command.CommandText = "SELECT 0 AS session_count;";
}
