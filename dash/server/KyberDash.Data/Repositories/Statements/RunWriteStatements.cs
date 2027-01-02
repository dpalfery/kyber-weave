using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Stores a run, or updates the one with the same id.</summary>
[StoreSql("""
    INSERT INTO run (run_id, harness_id, grouping_basis, grouping_rule, execution_count)
    VALUES ($runId, $harnessId, $groupingBasis, $groupingRule, $executionCount)
    ON CONFLICT(run_id) DO UPDATE SET harness_id = excluded.harness_id, grouping_basis = excluded.grouping_basis,
    grouping_rule = excluded.grouping_rule, execution_count = excluded.execution_count;
    """)]
internal sealed record UpsertRun : IStoreStatement
{
    /// <summary>The run.</summary>
    public required string RunId { get; init => field = StoreValue.Text("run", "run_id", value); }

    /// <summary>Harness that made it.</summary>
    public required string HarnessId { get; init => field = StoreValue.Text("run", "harness_id", value); }

    /// <summary>Whether the run was given or derived.</summary>
    public required string GroupingBasis { get; init => field = StoreValue.Text("run", "grouping_basis", value); }

    /// <summary>Rule that made the run.</summary>
    public required string GroupingRule { get; init => field = StoreValue.Text("run", "grouping_rule", value); }

    /// <summary>Number of executions.</summary>
    public required int ExecutionCount { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$runId", SqliteType.Text).Value = RunId;
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$groupingBasis", SqliteType.Text).Value = GroupingBasis;
        parameters.Add("$groupingRule", SqliteType.Text).Value = GroupingRule;
        parameters.Add("$executionCount", SqliteType.Integer).Value = ExecutionCount;
    }
}

/// <summary>Deletes a run and, by cascade, its executions.</summary>
[StoreSql("DELETE FROM run WHERE run_id = $runId;")]
internal sealed record DeleteRun : IStoreStatement
{
    /// <summary>Run to delete.</summary>
    public required string RunId { get; init => field = StoreValue.Text("run", "run_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$runId", SqliteType.Text).Value = RunId;
}

/// <summary>Deletes the label of a run.</summary>
[StoreSql("DELETE FROM run_label WHERE run_id = $runId;")]
internal sealed record DeleteRunLabel : IStoreStatement
{
    /// <summary>Run to clear.</summary>
    public required string RunId { get; init => field = StoreValue.Text("run_label", "run_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$runId", SqliteType.Text).Value = RunId;
}

/// <summary>Deletes the working directory of a run.</summary>
[StoreSql("DELETE FROM run_working_directory WHERE run_id = $runId;")]
internal sealed record DeleteRunWorkingDirectory : IStoreStatement
{
    /// <summary>Run to clear.</summary>
    public required string RunId { get; init => field = StoreValue.Text("run_working_directory", "run_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$runId", SqliteType.Text).Value = RunId;
}

/// <summary>Deletes the start and end of a run.</summary>
[StoreSql("DELETE FROM run_bounds WHERE run_id = $runId;")]
internal sealed record DeleteRunBounds : IStoreStatement
{
    /// <summary>Run to clear.</summary>
    public required string RunId { get; init => field = StoreValue.Text("run_bounds", "run_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$runId", SqliteType.Text).Value = RunId;
}

/// <summary>Stores the label of a run.</summary>
[StoreSql("INSERT INTO run_label (run_id, label) VALUES ($runId, $label);")]
internal sealed record InsertRunLabel : IStoreStatement
{
    /// <summary>Run the value belongs to.</summary>
    public required string RunId { get; init => field = StoreValue.Text("run_label", "run_id", value); }

    /// <summary>The label.</summary>
    public required string Label { get; init => field = StoreValue.Text("run_label", "label", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$runId", SqliteType.Text).Value = RunId;
        parameters.Add("$label", SqliteType.Text).Value = Label;
    }
}

/// <summary>Stores the directory a run worked in.</summary>
[StoreSql("INSERT INTO run_working_directory (run_id, working_directory) VALUES ($runId, $workingDirectory);")]
internal sealed record InsertRunWorkingDirectory : IStoreStatement
{
    /// <summary>Run the value belongs to.</summary>
    public required string RunId { get; init => field = StoreValue.Text("run_working_directory", "run_id", value); }

    /// <summary>Path of the directory.</summary>
    public required string WorkingDirectory { get; init => field = StoreValue.Text("run_working_directory", "working_directory", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$runId", SqliteType.Text).Value = RunId;
        parameters.Add("$workingDirectory", SqliteType.Text).Value = WorkingDirectory;
    }
}

/// <summary>Stores the start and end of a run.</summary>
[StoreSql("INSERT INTO run_bounds (run_id, started_at_utc, ended_at_utc) VALUES ($runId, $startedAtUtc, $endedAtUtc);")]
internal sealed record InsertRunBounds : IStoreStatement
{
    /// <summary>Run the value belongs to.</summary>
    public required string RunId { get; init => field = StoreValue.Text("run_bounds", "run_id", value); }

    /// <summary>When it started.</summary>
    public required string StartedAtUtc { get; init => field = StoreValue.NonEmptyText("run_bounds", "started_at_utc", value); }

    /// <summary>When it ended.</summary>
    public required string EndedAtUtc { get; init => field = StoreValue.NonEmptyText("run_bounds", "ended_at_utc", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$runId", SqliteType.Text).Value = RunId;
        parameters.Add("$startedAtUtc", SqliteType.Text).Value = StartedAtUtc;
        parameters.Add("$endedAtUtc", SqliteType.Text).Value = EndedAtUtc;
    }
}

/// <summary>Deletes the session of an execution.</summary>
[StoreSql("DELETE FROM execution_session WHERE execution_id = $executionId;")]
internal sealed record DeleteExecutionSession : IStoreStatement
{
    /// <summary>Execution to clear.</summary>
    public required string ExecutionId { get; init => field = StoreValue.Text("execution_session", "execution_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$executionId", SqliteType.Text).Value = ExecutionId;
}

/// <summary>Deletes the parent link of an execution.</summary>
[StoreSql("DELETE FROM execution_parent WHERE execution_id = $executionId;")]
internal sealed record DeleteExecutionParent : IStoreStatement
{
    /// <summary>Execution to clear.</summary>
    public required string ExecutionId { get; init => field = StoreValue.Text("execution_parent", "execution_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$executionId", SqliteType.Text).Value = ExecutionId;
}

/// <summary>Deletes the agent of an execution.</summary>
[StoreSql("DELETE FROM execution_agent WHERE execution_id = $executionId;")]
internal sealed record DeleteExecutionAgent : IStoreStatement
{
    /// <summary>Execution to clear.</summary>
    public required string ExecutionId { get; init => field = StoreValue.Text("execution_agent", "execution_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$executionId", SqliteType.Text).Value = ExecutionId;
}

/// <summary>Deletes the start and end of an execution.</summary>
[StoreSql("DELETE FROM execution_bounds WHERE execution_id = $executionId;")]
internal sealed record DeleteExecutionBounds : IStoreStatement
{
    /// <summary>Execution to clear.</summary>
    public required string ExecutionId { get; init => field = StoreValue.Text("execution_bounds", "execution_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$executionId", SqliteType.Text).Value = ExecutionId;
}

/// <summary>Deletes the executions of some runs.</summary>
[StoreSql("DELETE FROM execution WHERE run_id IN (SELECT value FROM json_each($runIds));")]
internal sealed record DeleteExecutionsOfRuns : IStoreStatement
{
    /// <summary>Runs to clear.</summary>
    public required IReadOnlyCollection<string> RunIds { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$runIds", SqliteType.Text).Value = StoreValue.JsonArray(RunIds);
}

/// <summary>Deletes specific executions by identifier.</summary>
[StoreSql("DELETE FROM execution WHERE execution_id IN (SELECT value FROM json_each($executionIds));")]
internal sealed record DeleteExecutionsById : IStoreStatement
{
    /// <summary>Executions to delete.</summary>
    public required IReadOnlyCollection<string> ExecutionIds { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$executionIds", SqliteType.Text).Value = StoreValue.JsonArray(ExecutionIds);
}

/// <summary>Stores an execution, or updates the one with the same id.</summary>
[StoreSql("""
    INSERT INTO execution (execution_id, run_id, harness_id, is_root)
    VALUES ($executionId, $runId, $harnessId, $isRoot)
    ON CONFLICT(execution_id) DO UPDATE SET run_id = excluded.run_id, harness_id = excluded.harness_id,
    is_root = excluded.is_root;
    """)]
internal sealed record UpsertExecution : IStoreStatement
{
    /// <summary>The execution.</summary>
    public required string ExecutionId { get; init => field = StoreValue.Text("execution", "execution_id", value); }

    /// <summary>Run it is part of.</summary>
    public required string RunId { get; init => field = StoreValue.Text("execution", "run_id", value); }

    /// <summary>Harness that made it.</summary>
    public required string HarnessId { get; init => field = StoreValue.Text("execution", "harness_id", value); }

    /// <summary>Whether it has no parent.</summary>
    public required bool IsRoot { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$executionId", SqliteType.Text).Value = ExecutionId;
        parameters.Add("$runId", SqliteType.Text).Value = RunId;
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$isRoot", SqliteType.Integer).Value = IsRoot;
    }
}

/// <summary>Stores the session of an execution.</summary>
[StoreSql("INSERT INTO execution_session (execution_id, session_id) VALUES ($executionId, $sessionId);")]
internal sealed record InsertExecutionSession : IStoreStatement
{
    /// <summary>Execution the value belongs to.</summary>
    public required string ExecutionId { get; init => field = StoreValue.Text("execution_session", "execution_id", value); }

    /// <summary>The session.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("execution_session", "session_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$executionId", SqliteType.Text).Value = ExecutionId;
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
    }
}

/// <summary>Stores the parent of an execution.</summary>
[StoreSql("INSERT INTO execution_parent (execution_id, parent_execution_id) VALUES ($executionId, $parentExecutionId);")]
internal sealed record InsertExecutionParent : IStoreStatement
{
    /// <summary>Execution the value belongs to.</summary>
    public required string ExecutionId { get; init => field = StoreValue.Text("execution_parent", "execution_id", value); }

    /// <summary>The parent.</summary>
    public required string ParentExecutionId { get; init => field = StoreValue.Text("execution_parent", "parent_execution_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$executionId", SqliteType.Text).Value = ExecutionId;
        parameters.Add("$parentExecutionId", SqliteType.Text).Value = ParentExecutionId;
    }
}

/// <summary>Stores the agent of an execution.</summary>
[StoreSql("INSERT INTO execution_agent (execution_id, agent_name) VALUES ($executionId, $agentName);")]
internal sealed record InsertExecutionAgent : IStoreStatement
{
    /// <summary>Execution the value belongs to.</summary>
    public required string ExecutionId { get; init => field = StoreValue.Text("execution_agent", "execution_id", value); }

    /// <summary>Name of the agent.</summary>
    public required string AgentName { get; init => field = StoreValue.Text("execution_agent", "agent_name", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$executionId", SqliteType.Text).Value = ExecutionId;
        parameters.Add("$agentName", SqliteType.Text).Value = AgentName;
    }
}

/// <summary>Stores the start and end of an execution.</summary>
[StoreSql("INSERT INTO execution_bounds (execution_id, started_at_utc, ended_at_utc) VALUES ($executionId, $startedAtUtc, $endedAtUtc);")]
internal sealed record InsertExecutionBounds : IStoreStatement
{
    /// <summary>Execution the value belongs to.</summary>
    public required string ExecutionId { get; init => field = StoreValue.Text("execution_bounds", "execution_id", value); }

    /// <summary>When it started.</summary>
    public required string StartedAtUtc { get; init => field = StoreValue.NonEmptyText("execution_bounds", "started_at_utc", value); }

    /// <summary>When it ended.</summary>
    public required string EndedAtUtc { get; init => field = StoreValue.NonEmptyText("execution_bounds", "ended_at_utc", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$executionId", SqliteType.Text).Value = ExecutionId;
        parameters.Add("$startedAtUtc", SqliteType.Text).Value = StartedAtUtc;
        parameters.Add("$endedAtUtc", SqliteType.Text).Value = EndedAtUtc;
    }
}

/// <summary>Deletes the totals of a harness and, by cascade, its metrics.</summary>
[StoreSql("DELETE FROM harness_rollup WHERE harness_id = $harnessId;")]
internal sealed record DeleteHarnessRollup : IStoreStatement
{
    /// <summary>Harness to delete.</summary>
    public required string HarnessId { get; init => field = StoreValue.Text("harness_rollup", "harness_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
}

/// <summary>Stores the totals of a harness.</summary>
[StoreSql("""
    INSERT INTO harness_rollup (harness_id, session_count, run_count, execution_count, unknown_window_sessions, window_sessions_total)
    VALUES ($harnessId, $sessionCount, $runCount, $executionCount, $unknownWindowSessions, $windowSessionsTotal);
    """)]
internal sealed record InsertHarnessRollup : IStoreStatement
{
    /// <summary>The harness.</summary>
    public required string HarnessId { get; init => field = StoreValue.Text("harness_rollup", "harness_id", value); }

    /// <summary>Number of sessions.</summary>
    public required int SessionCount { get; init; }

    /// <summary>Number of runs.</summary>
    public required int RunCount { get; init; }

    /// <summary>Number of executions.</summary>
    public required int ExecutionCount { get; init; }

    /// <summary>Sessions whose context window is not known.</summary>
    public required int UnknownWindowSessions { get; init; }

    /// <summary>Sessions with a context.</summary>
    public required int WindowSessionsTotal { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$sessionCount", SqliteType.Integer).Value = SessionCount;
        parameters.Add("$runCount", SqliteType.Integer).Value = RunCount;
        parameters.Add("$executionCount", SqliteType.Integer).Value = ExecutionCount;
        parameters.Add("$unknownWindowSessions", SqliteType.Integer).Value = UnknownWindowSessions;
        parameters.Add("$windowSessionsTotal", SqliteType.Integer).Value = WindowSessionsTotal;
    }
}

/// <summary>Stores one metric of a harness.</summary>
[StoreSql("INSERT INTO harness_rollup_metric (harness_id, metric, value, basis) VALUES ($harnessId, $metric, $value, $basis);")]
internal sealed record InsertHarnessRollupMetric : IStoreStatement
{
    /// <summary>The harness.</summary>
    public required string HarnessId { get; init => field = StoreValue.Text("harness_rollup_metric", "harness_id", value); }

    /// <summary>Name of the metric.</summary>
    public required string Metric { get; init => field = StoreValue.Text("harness_rollup_metric", "metric", value); }

    /// <summary>The value.</summary>
    public required double Value { get; init => field = StoreValue.Finite("harness_rollup_metric", "value", value); }

    /// <summary>Whether it was measured or derived.</summary>
    public required string Basis { get; init => field = StoreValue.Text("harness_rollup_metric", "basis", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$metric", SqliteType.Text).Value = Metric;
        parameters.Add("$value", SqliteType.Real).Value = Value;
        parameters.Add("$basis", SqliteType.Text).Value = Basis;
    }
}
