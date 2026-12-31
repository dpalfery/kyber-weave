using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>The SQL the session section statements share. Each one reads the session <c>$sessionKey</c> names.</summary>
internal static class SessionSectionSql
{
    /// <summary>
    /// The common table expressions every section read starts with, ending in a comma. <c>spans</c> is the
    /// session's record spans, <c>roots</c> the ones without a parent in the session, and <c>turn_entries</c> its
    /// turns: the stored ones, or without any its model calls by start time.
    /// </summary>
    /// <remarks>
    /// A <c>+</c> before a column keeps SQLite from choosing that column's index. Without it a read of one
    /// session scans every model call in the store, and a walk down to a request's children looks at every
    /// span of the session for each request.
    /// </remarks>
    internal const string SessionCtes = """
        WITH RECURSIVE spans(span_id) AS (SELECT rsl.span_id FROM record_session_link rsl WHERE rsl.session_key = $sessionKey),
        roots(span_id) AS (
        SELECT r.span_id FROM record r LEFT JOIN record_parent rp ON rp.span_id = r.span_id
        WHERE r.span_id IN (SELECT span_id FROM spans)
        AND (rp.parent_span_id IS NULL OR rp.parent_span_id = r.span_id OR rp.parent_span_id NOT IN (SELECT span_id FROM spans))),
        projected_turns(position, span_id) AS (SELECT position, span_id FROM session_turn WHERE session_id = $sessionKey),
        fallback_turns(position, span_id) AS (
        SELECT ROW_NUMBER() OVER (ORDER BY r.started_at_utc ASC, r.span_id ASC), r.span_id FROM record r
        WHERE r.span_id IN (SELECT span_id FROM spans) AND +r.op = 'llm.invoke'
        AND NOT EXISTS (SELECT 1 FROM session_turn WHERE session_id = $sessionKey)),
        turn_entries(position, span_id) AS (
        SELECT position, span_id FROM projected_turns WHERE EXISTS (SELECT 1 FROM session_turn WHERE session_id = $sessionKey)
        UNION ALL SELECT position, span_id FROM fallback_turns),
        """;

    /// <summary>The session's requests: the stored ones, or without any its roots by start time.</summary>
    internal const string RequestCtes = $"""
        {SessionCtes}
        named_requests(position, request_span_id) AS (SELECT position, request_span_id FROM session_request WHERE session_id = $sessionKey),
        fallback_requests(position, request_span_id) AS (
        SELECT ROW_NUMBER() OVER (ORDER BY rr.started_at_utc ASC, rr.span_id ASC), rr.span_id
        FROM roots ro JOIN record rr ON rr.span_id = ro.span_id
        WHERE NOT EXISTS (SELECT 1 FROM session_request WHERE session_id = $sessionKey)),
        all_requests(position, request_span_id) AS (
        SELECT position, request_span_id FROM named_requests WHERE EXISTS (SELECT 1 FROM session_request WHERE session_id = $sessionKey)
        UNION ALL SELECT position, request_span_id FROM fallback_requests)
        """;

    /// <summary>A page of requests, up to the direction of its order.</summary>
    internal const string RequestPageStart = $"""
        {RequestCtes},
        page(position, request_span_id) AS (SELECT position, request_span_id FROM all_requests ORDER BY position
        """;

    /// <summary>A page of requests, from its cut to the direction of the result's order.</summary>
    internal const string RequestPageEnd = $"""
        {PageWindow.Sql}),
        subtree(root, span) AS (
        SELECT request_span_id, request_span_id FROM page
        UNION SELECT s.root, ch.span_id FROM subtree s
        JOIN record_parent ch ON ch.parent_span_id = s.span AND +ch.span_id IN (SELECT span_id FROM spans)),
        owned(root, turn_position, turn_span) AS (
        SELECT s.root, t.position, t.span_id FROM subtree s JOIN turn_entries t ON t.span_id = s.span),
        ranked(root, turn_position, turn_span, turn_rank, turn_total) AS (
        SELECT root, turn_position, turn_span,
        ROW_NUMBER() OVER (PARTITION BY root ORDER BY turn_position ASC), COUNT(*) OVER (PARTITION BY root) FROM owned),
        first_model(root, model_id) AS (
        SELECT root, model_id FROM (
        SELECT o.root, rm.model_id, ROW_NUMBER() OVER (PARTITION BY o.root ORDER BY o.turn_position ASC) AS model_rank
        FROM owned o JOIN record_model rm ON rm.span_id = o.turn_span) WHERE model_rank = 1)
        SELECT (SELECT COUNT(*) FROM all_requests) AS page_total, p.request_span_id AS request_span_id,
        rr.started_at_utc AS request_started_at_utc, rm.model_id AS request_model_id,
        COALESCE(rk.turn_total, 0) AS turn_total,
        fts.started_at_utc AS first_turn_started_at_utc, fmm.model_id AS first_turn_model_id
        FROM page p
        LEFT JOIN record rr ON rr.span_id = p.request_span_id
        LEFT JOIN record_model rm ON rm.span_id = p.request_span_id
        LEFT JOIN (SELECT root, MAX(turn_total) AS turn_total FROM ranked GROUP BY root) rk ON rk.root = p.request_span_id
        LEFT JOIN (SELECT root, turn_span FROM ranked WHERE turn_rank = 1) ft ON ft.root = p.request_span_id
        LEFT JOIN record fts ON fts.span_id = ft.turn_span
        LEFT JOIN first_model fmm ON fmm.root = p.request_span_id
        ORDER BY p.position
        """;

    /// <summary>The turns whose reported totals can be compared with their token counts.</summary>
    internal const string ReconciliationCtes = $"""
        {SessionCtes}
        turn_tokens(position, span_id, fresh_input, cache_read, cache_write, output) AS (
        SELECT t.position, t.span_id,
        MAX(CASE WHEN tc.token_class = 'input' THEN tc.token_count END),
        MAX(CASE WHEN tc.token_class = 'cache_read' THEN tc.token_count END),
        MAX(CASE WHEN tc.token_class = 'cache_write' THEN tc.token_count END),
        MAX(CASE WHEN tc.token_class = 'output' THEN tc.token_count END)
        FROM turn_entries t LEFT JOIN record_token_count tc ON tc.span_id = t.span_id GROUP BY t.position, t.span_id),
        turn_reported(position, span_id, reported_input, reported_output) AS (
        SELECT t.position, t.span_id,
        MAX(CASE WHEN rt.direction = 'input' THEN rt.token_count END),
        MAX(CASE WHEN rt.direction = 'output' THEN rt.token_count END)
        FROM turn_entries t LEFT JOIN record_reported_total rt ON rt.span_id = t.span_id GROUP BY t.position, t.span_id),
        reconciled(position, span_id, reported_input, sum_chat_input, input_match, reported_output, sum_chat_output, output_match) AS (
        SELECT s.position, s.span_id, r.reported_input,
        CASE WHEN s.fresh_input IS NULL AND s.cache_read IS NULL AND s.cache_write IS NULL THEN NULL
        ELSE COALESCE(s.fresh_input, 0) + COALESCE(s.cache_read, 0) + COALESCE(s.cache_write, 0) END,
        CASE WHEN r.reported_input IS NULL OR (s.fresh_input IS NULL AND s.cache_read IS NULL AND s.cache_write IS NULL) THEN NULL
        ELSE r.reported_input = COALESCE(s.fresh_input, 0) + COALESCE(s.cache_read, 0) + COALESCE(s.cache_write, 0) END,
        r.reported_output, s.output,
        CASE WHEN r.reported_output IS NULL OR s.output IS NULL THEN NULL ELSE r.reported_output = s.output END
        FROM turn_tokens s JOIN turn_reported r ON r.position = s.position AND r.span_id = s.span_id),
        measurable AS (SELECT * FROM reconciled WHERE input_match IS NOT NULL AND output_match IS NOT NULL)
        """;

    /// <summary>A page of reconciliations, up to the direction of its order.</summary>
    internal const string ReconciliationPage = $"""
        {ReconciliationCtes}
        SELECT (SELECT COUNT(*) FROM measurable) AS page_total, position, span_id,
        reported_input, sum_chat_input, input_match, reported_output, sum_chat_output, output_match
        FROM measurable ORDER BY position
        """;

    /// <summary>Selects the problems attached to the session or to one of its spans, each once.</summary>
    internal const string AttachedProblems = """
        SELECT DISTINCT problem_id FROM (
        SELECT problem_id FROM ingest_problem_session WHERE session_id = $sessionKey
        UNION SELECT psp.problem_id FROM ingest_problem_span psp
        JOIN record_session_link rsl ON rsl.span_id = psp.span_id WHERE rsl.session_key = $sessionKey)
        """;

    /// <summary>A page of problems, up to the direction of its order. Problems without a time come last.</summary>
    internal const string ProblemPage = $"""
        SELECT ip.severity, ip.code, ip.message, ipl.location, ips.span_id AS problem_span_id, ipst.stack
        FROM ingest_problem ip
        LEFT JOIN ingest_problem_location ipl ON ipl.problem_id = ip.problem_id
        LEFT JOIN ingest_problem_span ips ON ips.problem_id = ip.problem_id
        LEFT JOIN ingest_problem_stack ipst ON ipst.problem_id = ip.problem_id
        LEFT JOIN ingest_problem_timestamp ipt ON ipt.problem_id = ip.problem_id
        WHERE ip.problem_id IN ({AttachedProblems})
        ORDER BY CASE WHEN ipt.timestamp_utc IS NULL THEN 1 ELSE 0 END ASC, ipt.timestamp_utc
        """;
}

/// <summary>Reads a page of a session's requests, the oldest first, with the total in every row.</summary>
[StoreSql($"{SessionSectionSql.RequestPageStart} ASC {SessionSectionSql.RequestPageEnd} ASC")]
internal sealed record SessionRequestsAscending : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <summary>Rows to return.</summary>
    public required PageWindow Page { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
        Page.Bind(parameters);
    }
}

/// <summary>Reads a page of a session's requests, the newest first, with the total in every row.</summary>
[StoreSql($"{SessionSectionSql.RequestPageStart} DESC {SessionSectionSql.RequestPageEnd} DESC")]
internal sealed record SessionRequestsDescending : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <summary>Rows to return.</summary>
    public required PageWindow Page { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
        Page.Bind(parameters);
    }
}

/// <summary>Counts a session's requests.</summary>
[StoreSql($"""
    {SessionSectionSql.RequestCtes}
    SELECT (SELECT COUNT(*) FROM all_requests) AS page_total
    """)]
internal sealed record CountSessionRequests : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
}

/// <summary>Reads a page of a session's turn reconciliations, the first turn first, with the total in every row.</summary>
[StoreSql($"{SessionSectionSql.ReconciliationPage} ASC {PageWindow.Sql}")]
internal sealed record SessionReconciliationsAscending : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <summary>Rows to return.</summary>
    public required PageWindow Page { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
        Page.Bind(parameters);
    }
}

/// <summary>Reads a page of a session's turn reconciliations, the last turn first, with the total in every row.</summary>
[StoreSql($"{SessionSectionSql.ReconciliationPage} DESC {PageWindow.Sql}")]
internal sealed record SessionReconciliationsDescending : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <summary>Rows to return.</summary>
    public required PageWindow Page { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
        Page.Bind(parameters);
    }
}

/// <summary>Counts a session's turn reconciliations.</summary>
[StoreSql($"""
    {SessionSectionSql.ReconciliationCtes}
    SELECT COUNT(*) AS page_total FROM measurable
    """)]
internal sealed record CountSessionReconciliations : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
}

/// <summary>Reads a page of a session's ingest problems, the oldest first.</summary>
[StoreSql($"{SessionSectionSql.ProblemPage} ASC, ip.problem_id ASC {PageWindow.Sql}")]
internal sealed record SessionProblemsAscending : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <summary>Rows to return.</summary>
    public required PageWindow Page { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
        Page.Bind(parameters);
    }
}

/// <summary>Reads a page of a session's ingest problems, the newest first.</summary>
[StoreSql($"{SessionSectionSql.ProblemPage} DESC, ip.problem_id DESC {PageWindow.Sql}")]
internal sealed record SessionProblemsDescending : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <summary>Rows to return.</summary>
    public required PageWindow Page { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
        Page.Bind(parameters);
    }
}

/// <summary>Counts a session's ingest problems.</summary>
[StoreSql($"SELECT COUNT(*) AS page_total FROM ({SessionSectionSql.AttachedProblems})")]
internal sealed record CountSessionProblems : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
}

/// <summary>
/// Reads the content parts a request's prompt can come from: those of the request, then those of its turns.
/// <c>CROSS JOIN</c> keeps the join order; some SQLite versions otherwise start from every part in the store.
/// </summary>
[StoreSql($"""
    {SessionSectionSql.SessionCtes}
    requested(request_span_id) AS (SELECT value FROM json_each($requestSpanIds)),
    subtree(root, span) AS (
    SELECT request_span_id, request_span_id FROM requested
    UNION SELECT s.root, ch.span_id FROM subtree s
    JOIN record_parent ch ON ch.parent_span_id = s.span AND +ch.span_id IN (SELECT span_id FROM spans)),
    candidate(root, span, ord) AS (
    SELECT root, span, 0 FROM subtree WHERE span = root
    UNION SELECT s.root, t.span_id, 1 + t.position FROM subtree s JOIN turn_entries t ON t.span_id = s.span WHERE t.span_id <> s.root)
    SELECT c.root, cp.span_id, c.ord, cp.position, cp.bucket, cpt.part_text
    FROM candidate c
    CROSS JOIN content_part cp ON cp.span_id = c.span
    LEFT JOIN content_part_text cpt ON cpt.span_id = cp.span_id AND cpt.position = cp.position
    ORDER BY c.root ASC, c.ord ASC, cp.position ASC
    """)]
internal sealed record RequestPromptParts : IStoreStatement
{
    /// <summary>Session to read.</summary>
    public required string SessionKey { get; init => field = StoreValue.Key(value); }

    /// <summary>Requests to read.</summary>
    public required IReadOnlyCollection<string> RequestSpanIds { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
        parameters.Add("$requestSpanIds", SqliteType.Text).Value = StoreValue.JsonArray(RequestSpanIds);
    }
}
