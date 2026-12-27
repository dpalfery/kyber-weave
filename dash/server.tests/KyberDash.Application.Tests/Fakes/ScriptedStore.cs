using KyberDash.Data.Repositories;
using KyberDash.Data.Tests.Repositories;

namespace KyberDash.Application.Tests.Fakes;

/// <summary>Relational stores over a scripted database, so a rebuild runs without a real file.</summary>
internal static class ScriptedStore
{
    /// <summary>A store holding no records, whose schema is current.</summary>
    /// <param name="databasePath">Database file path to report.</param>
    /// <returns>The store.</returns>
    public static SqliteRelationalStore Current(string databasePath)
    {
        FakeRelationalStoreFileSystem files = new();
        return new SqliteRelationalStore(new ScriptedStoreDatabase(databasePath, files), files);
    }

    /// <summary>A store that has just been rebuilt from an older schema, so one history import is pending.</summary>
    /// <param name="databasePath">Database file path to report.</param>
    /// <returns>The store.</returns>
    public static SqliteRelationalStore Rebuilt(string databasePath)
    {
        FakeRelationalStoreFileSystem files = new();
        files.AddExistingFile(databasePath);
        ScriptedStoreDatabase database = new(databasePath, files);
        database.EnqueueResponse("store_state");
        database.EnqueueResponse("24\t5");
        SqliteRelationalStore store = new(database, files, log: static _ => { });
        store.EnsureInitialized();
        return store;
    }
}
