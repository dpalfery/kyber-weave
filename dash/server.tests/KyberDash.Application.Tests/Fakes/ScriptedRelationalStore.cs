using KyberDash.Core.Repositories;
using KyberDash.Core.Resilience;
using KyberDash.Data.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Application.Tests.Fakes;

/// <summary>Scripted store answering queued SQLite responses so a rebuild runs without a real database.</summary>
internal sealed class ScriptedRelationalStore : SqliteRelationalStore
{
    private readonly Queue<string> queuedResponses = new();
    private readonly List<string> executedSql = [];

    /// <summary>Every query sent, in order.</summary>
    public IReadOnlyList<string> ExecutedSql => executedSql;

    public ScriptedRelationalStore(
        string databasePath,
        ICircuitBreaker circuitBreaker,
        bool initialize,
        IRelationalStoreFileSystem fileSystem,
        Action<string>? log = null)
        : base(databasePath, circuitBreaker, initialize, fileSystem, onRebuiltFromOlderSchema: null, log)
    {
    }

    /// <summary>A store holding no records, whose schema is current.</summary>
    public static ScriptedRelationalStore Current(string databasePath) =>
        new(databasePath, new SqliteCircuitBreaker(), initialize: false, new FakeRelationalStoreFileSystem());

    /// <summary>A store that has just been rebuilt from an older schema, so one history import is pending.</summary>
    public static ScriptedRelationalStore Rebuilt(string databasePath)
    {
        FakeRelationalStoreFileSystem files = new();
        files.AddExistingFile(databasePath);
        ScriptedRelationalStore store = new(databasePath, new SqliteCircuitBreaker(), initialize: false, files, log: _ => { });
        store.EnqueueResponse("store_state");
        store.EnqueueResponse("24\t5");
        store.EnsureInitialized();
        return store;
    }

    public void EnqueueResponse(string response) => queuedResponses.Enqueue(response);

    protected override IReadOnlyList<T> QueryRows<T>(
        string sql,
        IReadOnlyDictionary<string, object?> parameters,
        Func<SqliteDataReader, T> map)
    {
        executedSql.Add(sql.Trim());
        if (sql.Contains("PRAGMA", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        if (queuedResponses.Count > 0)
        {
            string response = queuedResponses.Dequeue();
            if (typeof(T) == typeof(string))
            {
                return response.Length == 0
                    ? []
                    : (IReadOnlyList<T>)(object)new List<string> { response };
            }
        }

        if (typeof(T) == typeof(int))
        {
            return (IReadOnlyList<T>)(object)new List<int> { 0 };
        }

        return [];
    }

    protected override void ExecuteStatements(IReadOnlyList<SqlStatement> statements)
    {
    }

    protected override void ExecuteStatementsWithoutTransaction(IReadOnlyList<SqlStatement> statements)
    {
    }
}
