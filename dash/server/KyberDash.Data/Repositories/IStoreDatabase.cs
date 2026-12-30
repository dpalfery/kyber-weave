using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories;

/// <summary>Runs statements against the relational store's database file.</summary>
public interface IStoreDatabase
{
    /// <summary>Full path to the SQLite database file.</summary>
    string DatabasePath { get; }

    /// <summary>Runs a parameterized read and maps every row.</summary>
    /// <typeparam name="T">Mapped row type.</typeparam>
    /// <param name="sql">SQL text whose values are supplied as <c>$name</c> parameters.</param>
    /// <param name="parameters">Parameter values keyed by their <c>$name</c> marker.</param>
    /// <param name="map">Maps one row.</param>
    /// <returns>The mapped rows, in query order.</returns>
    IReadOnlyList<T> QueryRows<T>(
        string sql,
        IReadOnlyDictionary<string, object?> parameters,
        Func<SqliteDataReader, T> map);

    /// <summary>Runs statements in one immediate transaction: all of them take effect, or none.</summary>
    /// <param name="statements">Statements to run in order.</param>
    void ExecuteStatements(IReadOnlyList<SqlStatement> statements);

    /// <summary>Runs statements SQLite refuses inside a transaction, such as <c>VACUUM</c> and journal-mode changes.</summary>
    /// <param name="statements">Statements to run in order.</param>
    void ExecuteStatementsWithoutTransaction(IReadOnlyList<SqlStatement> statements);
}
