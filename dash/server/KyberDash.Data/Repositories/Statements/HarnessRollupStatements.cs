using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Reads the totals of every harness, by harness id.</summary>
[StoreSql("""
    SELECT harness_id, session_count, run_count, execution_count, unknown_window_sessions, window_sessions_total
    FROM harness_rollup
    ORDER BY harness_id ASC
    """)]
internal sealed record AllHarnessRollups : IStoreStatement;

/// <summary>Reads the totals of one harness.</summary>
[StoreSql("""
    SELECT harness_id, session_count, run_count, execution_count, unknown_window_sessions, window_sessions_total
    FROM harness_rollup
    WHERE harness_id = $harnessId
    """)]
internal sealed record HarnessRollupById : IStoreStatement
{
    /// <summary>Harness to read.</summary>
    public required string HarnessId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
}

/// <summary>Reads the metrics of some harnesses, in storage order.</summary>
[StoreSql("""
    SELECT harness_id, metric, value, basis FROM harness_rollup_metric
    WHERE harness_id IN (SELECT value FROM json_each($harnessIds))
    ORDER BY harness_id ASC, rowid ASC
    """)]
internal sealed record HarnessRollupMetrics : IStoreStatement
{
    /// <summary>Harnesses to read.</summary>
    public required IReadOnlyCollection<string> HarnessIds { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$harnessIds", SqliteType.Text).Value = StoreValue.JsonArray(HarnessIds);
}
