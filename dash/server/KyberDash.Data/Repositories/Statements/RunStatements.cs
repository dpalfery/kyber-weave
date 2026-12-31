using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>The SQL the reads of runs and executions share.</summary>
internal static class RunSql
{
    /// <summary>Selects runs with their details.</summary>
    internal const string Runs = """
        SELECT r.run_id, r.harness_id, r.grouping_basis, r.grouping_rule, r.execution_count,
        rl.label, rw.working_directory, rb.started_at_utc, rb.ended_at_utc
        FROM run r
        LEFT JOIN run_label rl ON rl.run_id = r.run_id
        LEFT JOIN run_working_directory rw ON rw.run_id = r.run_id
        LEFT JOIN run_bounds rb ON rb.run_id = r.run_id
        """;

    /// <summary>Selects executions with their details.</summary>
    internal const string Executions = """
        SELECT e.execution_id, e.run_id, e.harness_id, e.is_root,
        es.session_id, ep.parent_execution_id, ea.agent_name, eb.started_at_utc, eb.ended_at_utc
        FROM execution e
        LEFT JOIN execution_session es ON es.execution_id = e.execution_id
        LEFT JOIN execution_parent ep ON ep.execution_id = e.execution_id
        LEFT JOIN execution_agent ea ON ea.execution_id = e.execution_id
        LEFT JOIN execution_bounds eb ON eb.execution_id = e.execution_id
        """;
}

/// <summary>Reads every run, in storage order.</summary>
[StoreSql($"""
    {RunSql.Runs}
    ORDER BY r.rowid ASC
    """)]
internal sealed record AllRuns : IStoreStatement;

/// <summary>Reads the runs of one harness, in storage order.</summary>
[StoreSql($"""
    {RunSql.Runs}
    WHERE r.harness_id = $harnessId
    ORDER BY r.rowid ASC
    """)]
internal sealed record RunsOfHarness : IStoreStatement
{
    /// <summary>Harness to read.</summary>
    public required string HarnessId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
}

/// <summary>Reads one run.</summary>
[StoreSql($"""
    {RunSql.Runs}
    WHERE r.run_id = $runId
    """)]
internal sealed record RunById : IStoreStatement
{
    /// <summary>Run to read.</summary>
    public required string RunId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$runId", SqliteType.Text).Value = RunId;
}

/// <summary>Reads every execution, in storage order.</summary>
[StoreSql($"""
    {RunSql.Executions}
    ORDER BY e.rowid ASC
    """)]
internal sealed record AllExecutions : IStoreStatement;

/// <summary>Reads one execution.</summary>
[StoreSql($"""
    {RunSql.Executions}
    WHERE e.execution_id = $executionId
    """)]
internal sealed record ExecutionById : IStoreStatement
{
    /// <summary>Execution to read.</summary>
    public required string ExecutionId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$executionId", SqliteType.Text).Value = ExecutionId;
}

/// <summary>Reads the executions of some runs, in storage order.</summary>
[StoreSql($"""
    {RunSql.Executions}
    WHERE e.run_id IN (SELECT value FROM json_each($runIds))
    ORDER BY e.rowid ASC
    """)]
internal sealed record ExecutionsOfRuns : IStoreStatement
{
    /// <summary>Runs to read.</summary>
    public required IReadOnlyCollection<string> RunIds { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$runIds", SqliteType.Text).Value = StoreValue.JsonArray(RunIds);
}

/// <summary>Reads the executions of some sessions, in storage order.</summary>
[StoreSql($"""
    {RunSql.Executions}
    WHERE e.execution_id IN (
    SELECT execution_id FROM execution_session WHERE session_id IN (SELECT value FROM json_each($sessionKeys)))
    ORDER BY e.rowid ASC
    """)]
internal sealed record ExecutionsOfSessions : IStoreStatement
{
    /// <summary>Sessions to read.</summary>
    public required IReadOnlyCollection<string> SessionKeys { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionKeys", SqliteType.Text).Value = StoreValue.JsonArray(SessionKeys);
}

/// <summary>Reads the executions of one harness, in storage order.</summary>
[StoreSql($"""
    {RunSql.Executions}
    WHERE e.harness_id = $harnessId
    ORDER BY e.rowid ASC
    """)]
internal sealed record ExecutionsOfHarness : IStoreStatement
{
    /// <summary>Harness to read.</summary>
    public required string HarnessId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
}
