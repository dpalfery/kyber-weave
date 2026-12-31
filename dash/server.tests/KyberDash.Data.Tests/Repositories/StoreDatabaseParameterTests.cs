using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;
using KyberDash.Core.Resilience;
using KyberDash.Data.Repositories;
using KyberDash.Data.Repositories.Statements;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>
/// Verifies the parameterized command path on <see cref="SqliteStoreDatabase"/>: hostile text
/// round-trips as data, a null parameter stores SQL NULL, and a failed batch rolls back the
/// statements that preceded it.
/// </summary>
public sealed class StoreDatabaseParameterTests : IDisposable
{
    private readonly string directory;
    private readonly ParameterTestRepository repository;

    public StoreDatabaseParameterTests()
    {
        directory = Path.Combine(Path.GetTempPath(), "kyberdash-parameters-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        repository = new ParameterTestRepository(Path.Combine(directory, "store.db"));
        repository.Execute([new CreateValues()]);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ExecuteStatementsAndQuery_RoundTripHostileTextUnchanged()
    {
        const string hostile = "quote ' and \"double\"\nnewline; semicolon\n'; DROP TABLE x; --";

        repository.Execute(
        [
            new InsertValue { Id = 1, Value = hostile },
        ]);

        IReadOnlyList<string?> values = repository.SelectValues();

        Assert.Single(values);
        Assert.Equal(hostile, values[0]);
    }

    [Fact]
    public void ExecuteStatements_NullParameterStoresSqlNull()
    {
        repository.Execute(
        [
            new InsertValue { Id = 1, Value = null },
        ]);

        IReadOnlyList<string?> values = repository.SelectValues();
        long nullCount = repository.SelectNullCount();

        Assert.Single(values);
        Assert.Null(values[0]);
        Assert.Equal(1, nullCount);
    }

    [Fact]
    public void ExecuteStatements_WhenSecondStatementFails_RollsBackFirst()
    {
        Assert.Throws<SqliteExecutionException>(() => repository.Execute(
        [
            new InsertValue { Id = 1, Value = "first" },
            new InsertIntoMissingTable(),
        ]));

        Assert.Equal(0, repository.SelectRowCount());
    }

    [StoreSql("CREATE TABLE x (id INTEGER PRIMARY KEY, value TEXT);")]
    private sealed record CreateValues : IStoreStatement;

    [StoreSql("INSERT INTO missing_table (id) VALUES (1);")]
    private sealed record InsertIntoMissingTable : IStoreStatement;

    [StoreSql("SELECT value FROM x ORDER BY id;")]
    private sealed record Values : IStoreStatement;

    [StoreSql("SELECT COUNT(*) AS counted FROM x WHERE value IS NULL;")]
    private sealed record CountNullValues : IStoreStatement;

    [StoreSql("SELECT COUNT(*) AS counted FROM x;")]
    private sealed record CountValues : IStoreStatement;

    [StoreSql("INSERT INTO x (id, value) VALUES ($id, $value);")]
    private sealed record InsertValue : IStoreStatement
    {
        public required long Id { get; init; }

        public required string? Value { get; init; }

        public void Bind(SqliteParameterCollection parameters)
        {
            parameters.Add("$id", SqliteType.Integer).Value = Id;
            parameters.Add("$value", SqliteType.Text).Value = (object?)Value ?? DBNull.Value;
        }
    }

    private sealed class ParameterTestRepository(string databasePath)
    {
        private readonly SqliteStoreDatabase database = new(
            databasePath,
            new SqliteCircuitBreaker(),
            PhysicalRelationalStoreFileSystem.Instance);

        public void Execute(IReadOnlyList<IStoreStatement> statements) => database.ExecuteStatements(statements);

        public IReadOnlyList<string?> SelectValues() =>
            database.QueryRows(
                new Values(),
                static reader =>
                {
                    int ordinal = reader.GetOrdinal("value");
                    return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
                });

        public long SelectNullCount() => Count(new CountNullValues());

        public long SelectRowCount() => Count(new CountValues());

        private long Count(IStoreStatement statement) =>
            database.QueryRows(statement, static reader => reader.GetInt64(reader.GetOrdinal("counted")))[0];
    }
}
