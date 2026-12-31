using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>The SQL the reads of refresh runs share.</summary>
internal static class RefreshRunSql
{
    /// <summary>Selects refresh runs with their optional details.</summary>
    internal const string Rows = """
        SELECT rr.refresh_run_id, rr.started_at_utc, rrc.completed_at_utc, rr.status, rr.pid, rr.trigger,
        rrs.summary, rrhw.history_weeks
        FROM refresh_run rr
        LEFT JOIN refresh_run_completion rrc ON rrc.refresh_run_id = rr.refresh_run_id
        LEFT JOIN refresh_run_summary rrs ON rrs.refresh_run_id = rr.refresh_run_id
        LEFT JOIN refresh_run_history_window rrhw ON rrhw.refresh_run_id = rr.refresh_run_id
        """;
}

/// <summary>Reads one refresh run.</summary>
[StoreSql($"""
    {RefreshRunSql.Rows}
    WHERE rr.refresh_run_id = $refreshRunId;
    """)]
internal sealed record RefreshRunById : IStoreStatement
{
    /// <summary>Run to read.</summary>
    public required string RefreshRunId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$refreshRunId", SqliteType.Text).Value = RefreshRunId;
}

/// <summary>Reads the latest refresh runs, newest first and then in storage order.</summary>
[StoreSql($"""
    {RefreshRunSql.Rows}
    ORDER BY rr.started_at_utc DESC, rr.rowid ASC
    LIMIT $limit;
    """)]
internal sealed record RecentRefreshRuns : IStoreStatement
{
    /// <summary>Most runs to read.</summary>
    public required int Limit { get; init => field = StoreValue.Positive(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$limit", SqliteType.Integer).Value = Limit;
}

/// <summary>Reads the latest refresh runs that were not started by some triggers, newest first and then in storage order.</summary>
[StoreSql($"""
    {RefreshRunSql.Rows}
    WHERE rr.trigger NOT IN (SELECT value FROM json_each($excludedTriggers))
    ORDER BY rr.started_at_utc DESC, rr.rowid ASC
    LIMIT $limit;
    """)]
internal sealed record RecentRefreshRunsWithoutTriggers : IStoreStatement
{
    /// <summary>Triggers whose runs are left out.</summary>
    public required IReadOnlyCollection<string> ExcludedTriggers { get; init => field = StoreValue.Keys(value); }

    /// <summary>Most runs to read.</summary>
    public required int Limit { get; init => field = StoreValue.Positive(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$excludedTriggers", SqliteType.Text).Value = StoreValue.JsonArray(ExcludedTriggers);
        parameters.Add("$limit", SqliteType.Integer).Value = Limit;
    }
}

/// <summary>Deletes a refresh run and, by cascade, its details.</summary>
[StoreSql("DELETE FROM refresh_run WHERE refresh_run_id = $refreshRunId;")]
internal sealed record DeleteRefreshRun : IStoreStatement
{
    /// <summary>The run.</summary>
    public required string RefreshRunId { get; init => field = StoreValue.NonEmptyText("refresh_run", "refresh_run_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$refreshRunId", SqliteType.Text).Value = RefreshRunId;
}

/// <summary>Stores a refresh run.</summary>
[StoreSql("INSERT INTO refresh_run (refresh_run_id, started_at_utc, status, pid, trigger) VALUES ($refreshRunId, $startedAtUtc, $status, $pid, $trigger);")]
internal sealed record InsertRefreshRun : IStoreStatement
{
    /// <summary>The run.</summary>
    public required string RefreshRunId { get; init => field = StoreValue.NonEmptyText("refresh_run", "refresh_run_id", value); }

    /// <summary>When it started, as stored text.</summary>
    public required string StartedAtUtc { get; init => field = StoreValue.NonEmptyText("refresh_run", "started_at_utc", value); }

    /// <summary>How it stands.</summary>
    public required string Status { get; init => field = StoreValue.NonEmptyText("refresh_run", "status", value); }

    /// <summary>Process that runs it.</summary>
    public required int Pid { get; init; }

    /// <summary>What started it.</summary>
    public required string Trigger { get; init => field = StoreValue.NonEmptyText("refresh_run", "trigger", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$refreshRunId", SqliteType.Text).Value = RefreshRunId;
        parameters.Add("$startedAtUtc", SqliteType.Text).Value = StartedAtUtc;
        parameters.Add("$status", SqliteType.Text).Value = Status;
        parameters.Add("$pid", SqliteType.Integer).Value = Pid;
        parameters.Add("$trigger", SqliteType.Text).Value = Trigger;
    }
}

/// <summary>Stores how far back a refresh run reads.</summary>
[StoreSql("INSERT INTO refresh_run_history_window (refresh_run_id, history_weeks) VALUES ($refreshRunId, $historyWeeks);")]
internal sealed record InsertRefreshRunHistoryWindow : IStoreStatement
{
    /// <summary>The run.</summary>
    public required string RefreshRunId { get; init => field = StoreValue.NonEmptyText("refresh_run_history_window", "refresh_run_id", value); }

    /// <summary>Weeks it reads.</summary>
    public required int HistoryWeeks { get; init => field = StoreValue.PositiveInteger("refresh_run_history_window", "history_weeks", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$refreshRunId", SqliteType.Text).Value = RefreshRunId;
        parameters.Add("$historyWeeks", SqliteType.Integer).Value = HistoryWeeks;
    }
}

/// <summary>Stores when a refresh run ended.</summary>
[StoreSql("INSERT INTO refresh_run_completion (refresh_run_id, completed_at_utc) VALUES ($refreshRunId, $completedAtUtc);")]
internal sealed record InsertRefreshRunCompletion : IStoreStatement
{
    /// <summary>The run.</summary>
    public required string RefreshRunId { get; init => field = StoreValue.NonEmptyText("refresh_run_completion", "refresh_run_id", value); }

    /// <summary>When it ended, as stored text.</summary>
    public required string CompletedAtUtc { get; init => field = StoreValue.NonEmptyText("refresh_run_completion", "completed_at_utc", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$refreshRunId", SqliteType.Text).Value = RefreshRunId;
        parameters.Add("$completedAtUtc", SqliteType.Text).Value = CompletedAtUtc;
    }
}

/// <summary>Stores the summary of a refresh run.</summary>
[StoreSql("INSERT INTO refresh_run_summary (refresh_run_id, summary) VALUES ($refreshRunId, $summary);")]
internal sealed record InsertRefreshRunSummary : IStoreStatement
{
    /// <summary>The run.</summary>
    public required string RefreshRunId { get; init => field = StoreValue.NonEmptyText("refresh_run_summary", "refresh_run_id", value); }

    /// <summary>The summary.</summary>
    public required string Summary { get; init => field = StoreValue.NonEmptyText("refresh_run_summary", "summary", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$refreshRunId", SqliteType.Text).Value = RefreshRunId;
        parameters.Add("$summary", SqliteType.Text).Value = Summary;
    }
}
