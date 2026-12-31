using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Collector.Sources;

/// <summary>
/// One read of a harness database. A type stands for one query: its SQL is fixed in a
/// <see cref="HarnessSqlAttribute"/>, and its values are properties bound as parameters.
/// </summary>
public interface IHarnessQuery
{
    /// <summary>Stable query name, for messages and for fakes that key canned rows by it.</summary>
    string Name { get; }

    /// <summary>Adds the values the SQL names.</summary>
    /// <param name="parameters">Parameters of the command that runs the query.</param>
    void Bind(SqliteParameterCollection parameters);
}
