using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>The SQL the reads of findings share, and which statement answers a filter.</summary>
internal static class FindingSql
{
    /// <summary>Selects findings with their details.</summary>
    internal const string Findings = """
        SELECT f.finding_id, f.detector_id, f.title, f.mechanism, f.confidence, f.recommendation,
        f.outcome_risk_caveat, f.rank_score, few.tokens, feb.lower, feb.upper, fr.run_id, fs.session_id,
        fmc.measurement_class, fcb.confidence_basis, fww.text, fch.context_limit, fch.context_limit_source
        FROM finding f
        LEFT JOIN finding_estimated_waste few ON few.finding_id = f.finding_id
        LEFT JOIN finding_error_bar feb ON feb.finding_id = f.finding_id
        LEFT JOIN finding_run fr ON fr.finding_id = f.finding_id
        LEFT JOIN finding_session fs ON fs.finding_id = f.finding_id
        LEFT JOIN finding_measurement_class fmc ON fmc.finding_id = f.finding_id
        LEFT JOIN finding_confidence_basis fcb ON fcb.finding_id = f.finding_id
        LEFT JOIN finding_what_would_raise_it fww ON fww.finding_id = f.finding_id
        LEFT JOIN finding_compaction_hazard fch ON fch.finding_id = f.finding_id
        """;

    /// <summary>Selects the columns findings are filtered and ranked by.</summary>
    internal const string Keys = """
        SELECT f.finding_id, f.detector_id, f.rank_score, fr.run_id, fs.session_id FROM finding f
        LEFT JOIN finding_run fr ON fr.finding_id = f.finding_id
        LEFT JOIN finding_session fs ON fs.finding_id = f.finding_id
        """;

    /// <summary>
    /// Keeps the findings of one run. A derived run groups sessions and is not named on the finding rows, so these
    /// are the findings that name the run or any of its sessions.
    /// </summary>
    internal const string OfRun = """
        WHERE (fr.run_id = $runId OR fs.session_id IN (
            SELECT es.session_id FROM execution e
            JOIN execution_session es ON es.execution_id = e.execution_id
            WHERE e.run_id = $runId))
        AND ($sessionId IS NULL OR fs.session_id = $sessionId)
        """;

    /// <summary>Makes the statement that reads findings by the filters given.</summary>
    /// <param name="runId">Run a finding must belong to, or <see langword="null"/> for any.</param>
    /// <param name="sessionId">Session a finding must have, or <see langword="null"/> for any.</param>
    /// <returns>The statement.</returns>
    internal static IStoreStatement FindingsFor(string? runId, string? sessionId) =>
        runId is not null ? new FindingsOfRun { RunId = runId, SessionId = sessionId }
        : sessionId is not null ? new FindingsOfSession { SessionId = sessionId }
        : new AllFindings();

    /// <summary>Makes the statement that reads the keys of findings by the filters given.</summary>
    /// <param name="runId">Run a finding must belong to, or <see langword="null"/> for any.</param>
    /// <param name="sessionId">Session a finding must have, or <see langword="null"/> for any.</param>
    /// <returns>The statement.</returns>
    internal static IStoreStatement KeysFor(string? runId, string? sessionId) =>
        runId is not null ? new FindingKeysOfRun { RunId = runId, SessionId = sessionId }
        : sessionId is not null ? new FindingKeysOfSession { SessionId = sessionId }
        : new AllFindingKeys();
}

/// <summary>Reads the details of every finding, best rank first.</summary>
[StoreSql($"""
    {FindingSql.Findings}
    ORDER BY f.rank_score DESC, f.rowid ASC
    """)]
internal sealed record AllFindings : IStoreStatement;

/// <summary>Reads the details of one run's findings, best rank first.</summary>
[StoreSql($"""
    {FindingSql.Findings}
    {FindingSql.OfRun}
    ORDER BY f.rank_score DESC, f.rowid ASC
    """)]
internal sealed record FindingsOfRun : IStoreStatement
{
    /// <summary>Run to read.</summary>
    public required string RunId { get; init => field = StoreValue.Key(value); }

    /// <summary>Session a finding must also have, or <see langword="null"/> for any.</summary>
    public required string? SessionId { get; init => field = value is null ? null : StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$runId", SqliteType.Text).Value = RunId;
        parameters.Add("$sessionId", SqliteType.Text).Value = StoreValue.OrNull(SessionId);
    }
}

/// <summary>Reads the details of one session's findings, best rank first.</summary>
[StoreSql($"""
    {FindingSql.Findings}
    WHERE fs.session_id = $sessionId
    ORDER BY f.rank_score DESC, f.rowid ASC
    """)]
internal sealed record FindingsOfSession : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}

/// <summary>Reads some findings, best rank first.</summary>
[StoreSql($"""
    {FindingSql.Findings}
    WHERE f.finding_id IN (SELECT value FROM json_each($findingIds))
    ORDER BY f.rank_score DESC, f.rowid ASC
    """)]
internal sealed record FindingsById : IStoreStatement
{
    /// <summary>Findings to read.</summary>
    public required IReadOnlyCollection<string> FindingIds { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$findingIds", SqliteType.Text).Value = StoreValue.JsonArray(FindingIds);
}

/// <summary>Reads the keys of every finding, best rank first.</summary>
[StoreSql($"""
    {FindingSql.Keys}
    ORDER BY f.rank_score DESC, f.rowid ASC
    """)]
internal sealed record AllFindingKeys : IStoreStatement;

/// <summary>Reads the keys of one run's findings, best rank first.</summary>
[StoreSql($"""
    {FindingSql.Keys}
    {FindingSql.OfRun}
    ORDER BY f.rank_score DESC, f.rowid ASC
    """)]
internal sealed record FindingKeysOfRun : IStoreStatement
{
    /// <summary>Run to read.</summary>
    public required string RunId { get; init => field = StoreValue.Key(value); }

    /// <summary>Session a finding must also have, or <see langword="null"/> for any.</summary>
    public required string? SessionId { get; init => field = value is null ? null : StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$runId", SqliteType.Text).Value = RunId;
        parameters.Add("$sessionId", SqliteType.Text).Value = StoreValue.OrNull(SessionId);
    }
}

/// <summary>Reads the keys of one session's findings, best rank first.</summary>
[StoreSql($"""
    {FindingSql.Keys}
    WHERE fs.session_id = $sessionId
    ORDER BY f.rank_score DESC, f.rowid ASC
    """)]
internal sealed record FindingKeysOfSession : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionId { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
}

/// <summary>Reads the evidence of some findings, in order.</summary>
[StoreSql("""
    SELECT finding_id, span_id, turn_index, description FROM finding_evidence_link
    WHERE finding_id IN (SELECT value FROM json_each($findingIds))
    ORDER BY finding_id ASC, position ASC
    """)]
internal sealed record FindingEvidence : IStoreStatement
{
    /// <summary>Findings to read.</summary>
    public required IReadOnlyCollection<string> FindingIds { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$findingIds", SqliteType.Text).Value = StoreValue.JsonArray(FindingIds);
}

/// <summary>Counts the findings.</summary>
[StoreSql("SELECT COUNT(*) AS finding_count FROM finding")]
internal sealed record CountFindings : IStoreStatement;
