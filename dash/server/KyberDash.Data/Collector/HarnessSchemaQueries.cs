using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Collector.Sources;

/// <summary>Counts the objects of a schema, which makes SQLite read it.</summary>
[HarnessSql("SELECT count(*) FROM sqlite_master")]
internal sealed record HarnessSchemaObjectCount : IHarnessQuery
{
    /// <inheritdoc />
    public string Name => "schema";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
    }
}

/// <summary>Lists the columns of a table, or none when the table is absent.</summary>
[HarnessSql("SELECT name FROM pragma_table_info($table)")]
internal sealed record HarnessTableColumns : IHarnessQuery
{
    /// <summary>Table to describe.</summary>
    public required string Table { get; init; }

    /// <inheritdoc />
    public string Name => "columns";

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$table", SqliteType.Text).Value = Table;
}
