using System.Globalization;
using System.Text;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories.TextSql;
using KyberDash.Domain;

namespace KyberDash.Data.Repositories;

/// <summary>
/// Reads one page of a session's requests, reconciliations or problems, and the prompt previews its requests
/// show. Each section is one paged read that returns only its page.
/// </summary>
internal sealed class SessionSectionReader : ISessionSectionReader
{
    private readonly IStoreDatabase database;

    /// <summary>Creates the reader.</summary>
    /// <param name="database">Database the reads run against.</param>
    public SessionSectionReader(IStoreDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        this.database = database;
    }

    /// <inheritdoc />
    public SessionRequestFigurePageResult SessionRequestFigures(string sessionKey, int page, int limit, string order = "desc")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        string sqlOrder = SqlText.NormalizeSortOrderSql(order);

        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string key = SqlText.Bind(parameters, sessionKey);
        StringBuilder ctes = new("WITH RECURSIVE ");
        AppendSessionSectionCtes(ctes, key);
        ctes.Append(CultureInfo.InvariantCulture, $"named_requests(position, request_span_id) AS (SELECT position, request_span_id FROM session_request WHERE session_id = {key}), ");
        ctes.Append("fallback_requests(position, request_span_id) AS (SELECT ROW_NUMBER() OVER (ORDER BY rr.started_at_utc ASC, rr.span_id ASC), rr.span_id FROM roots ro JOIN record rr ON rr.span_id = ro.span_id WHERE NOT EXISTS (SELECT 1 FROM session_request WHERE session_id = ");
        ctes.Append(key);
        ctes.Append(")), ");
        ctes.Append("all_requests(position, request_span_id) AS (SELECT position, request_span_id FROM named_requests WHERE EXISTS (SELECT 1 FROM session_request WHERE session_id = ");
        ctes.Append(key);
        ctes.Append(") UNION ALL SELECT position, request_span_id FROM fallback_requests) ");

        StringBuilder sql = new();
        sql.Append(ctes);
        string limitMarker = SqlText.Bind(parameters, limit);
        string offsetMarker = SqlText.Bind(parameters, ((long)page - 1) * limit);
        sql.Append(CultureInfo.InvariantCulture, $", page(position, request_span_id) AS (SELECT position, request_span_id FROM all_requests ORDER BY position {sqlOrder} LIMIT {limitMarker} OFFSET {offsetMarker}), ");
        sql.Append("subtree(root, span) AS (SELECT request_span_id, request_span_id FROM page UNION SELECT s.root, ch.span_id FROM subtree s JOIN record_parent ch ON ch.parent_span_id = s.span AND +ch.span_id IN (SELECT span_id FROM spans)), ");
        sql.Append("owned(root, turn_position, turn_span) AS (SELECT s.root, t.position, t.span_id FROM subtree s JOIN turn_entries t ON t.span_id = s.span), ");
        sql.Append("ranked(root, turn_position, turn_span, turn_rank, turn_total) AS (SELECT root, turn_position, turn_span, ROW_NUMBER() OVER (PARTITION BY root ORDER BY turn_position ASC), COUNT(*) OVER (PARTITION BY root) FROM owned), ");
        sql.Append("first_model(root, model_id) AS (SELECT root, model_id FROM (SELECT o.root, rm.model_id, ROW_NUMBER() OVER (PARTITION BY o.root ORDER BY o.turn_position ASC) AS model_rank FROM owned o JOIN record_model rm ON rm.span_id = o.turn_span) WHERE model_rank = 1) ");

        sql.Append("SELECT (SELECT COUNT(*) FROM all_requests) AS page_total, p.request_span_id AS request_span_id, ");
        sql.Append("rr.started_at_utc AS request_started_at_utc, rm.model_id AS request_model_id, ");
        sql.Append("COALESCE(rk.turn_total, 0) AS turn_total, ");
        sql.Append("fts.started_at_utc AS first_turn_started_at_utc, fmm.model_id AS first_turn_model_id ");
        sql.Append("FROM page p ");
        sql.Append("LEFT JOIN record rr ON rr.span_id = p.request_span_id ");
        sql.Append("LEFT JOIN record_model rm ON rm.span_id = p.request_span_id ");
        sql.Append("LEFT JOIN (SELECT root, MAX(turn_total) AS turn_total FROM ranked GROUP BY root) rk ON rk.root = p.request_span_id ");
        sql.Append("LEFT JOIN (SELECT root, turn_span FROM ranked WHERE turn_rank = 1) ft ON ft.root = p.request_span_id ");
        sql.Append("LEFT JOIN record fts ON fts.span_id = ft.turn_span ");
        sql.Append("LEFT JOIN first_model fmm ON fmm.root = p.request_span_id ");
        sql.Append(CultureInfo.InvariantCulture, $"ORDER BY p.position {sqlOrder}");

        // The page statement carries the total in every row, so the page and its total come from one
        // evaluation of the request chain; only an empty page needs a second statement for the total.
        IReadOnlyList<(ReadTimeSessionRequestSummary Row, int PageTotal)> paged = database.QueryRows<(ReadTimeSessionRequestSummary Row, int PageTotal)>(
            sql.ToString(),
            parameters,
            static reader =>
            {
                string? requestStartedRaw = SqlText.ReadNullableString(reader, "request_started_at_utc");
                DateTimeOffset? requestStarted = requestStartedRaw is null ? null : SqlText.ParseTimestampRequired(requestStartedRaw, "record.started_at_utc");
                string? requestModel = SqlText.ReadNullableString(reader, "request_model_id");
                string? firstTurnStartedRaw = SqlText.ReadNullableString(reader, "first_turn_started_at_utc");
                DateTimeOffset? firstTurnStarted = firstTurnStartedRaw is null ? null : SqlText.ParseTimestampRequired(firstTurnStartedRaw, "owned turn started_at_utc");
                string? firstTurnModel = SqlText.ReadNullableString(reader, "first_turn_model_id");
                string? model = string.IsNullOrEmpty(requestModel) ? firstTurnModel : requestModel;
                string timestampUtc = requestStarted.HasValue
                    ? StoredTimestamp.Format(requestStarted.Value)
                    : (firstTurnStarted.HasValue ? StoredTimestamp.Format(firstTurnStarted.Value) : string.Empty);
                return (new ReadTimeSessionRequestSummary(
                    RequestSpanId: reader.GetString(reader.GetOrdinal("request_span_id")),
                    TimestampUtc: timestampUtc,
                    Turns: reader.GetInt32(reader.GetOrdinal("turn_total")),
                    Model: model,
                    PromptPreview: null), reader.GetInt32(reader.GetOrdinal("page_total")));
            });

        ReadTimeSessionRequestSummary[] rows = [.. paged.Select(static entry => entry.Row)];
        int total = paged.Count > 0
            ? paged[0].PageTotal
            : database.QueryRows<int>(
                ctes + "SELECT (SELECT COUNT(*) FROM all_requests) AS page_total",
                parameters,
                static reader => reader.GetInt32(reader.GetOrdinal("page_total")))[0];

        return new SessionRequestFigurePageResult(rows, total);
    }

    /// <inheritdoc />
    public SessionReconciliationFigurePageResult SessionReconciliationFigures(string sessionKey, int page, int limit, string order = "desc")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        string sqlOrder = SqlText.NormalizeSortOrderSql(order);

        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string key = SqlText.Bind(parameters, sessionKey);
        StringBuilder ctes = new("WITH RECURSIVE ");
        AppendSessionSectionCtes(ctes, key);
        ctes.Append("turn_tokens(position, span_id, fresh_input, cache_read, cache_write, output) AS (SELECT t.position, t.span_id, ");
        ctes.Append("MAX(CASE WHEN tc.token_class = 'input' THEN tc.token_count END), ");
        ctes.Append("MAX(CASE WHEN tc.token_class = 'cache_read' THEN tc.token_count END), ");
        ctes.Append("MAX(CASE WHEN tc.token_class = 'cache_write' THEN tc.token_count END), ");
        ctes.Append("MAX(CASE WHEN tc.token_class = 'output' THEN tc.token_count END) ");
        ctes.Append("FROM turn_entries t LEFT JOIN record_token_count tc ON tc.span_id = t.span_id GROUP BY t.position, t.span_id), ");
        ctes.Append("turn_reported(position, span_id, reported_input, reported_output) AS (SELECT t.position, t.span_id, ");
        ctes.Append("MAX(CASE WHEN rt.direction = 'input' THEN rt.token_count END), ");
        ctes.Append("MAX(CASE WHEN rt.direction = 'output' THEN rt.token_count END) ");
        ctes.Append("FROM turn_entries t LEFT JOIN record_reported_total rt ON rt.span_id = t.span_id GROUP BY t.position, t.span_id), ");
        ctes.Append("reconciled(position, span_id, reported_input, sum_chat_input, input_match, reported_output, sum_chat_output, output_match) AS (SELECT s.position, s.span_id, r.reported_input, ");
        ctes.Append("CASE WHEN s.fresh_input IS NULL AND s.cache_read IS NULL AND s.cache_write IS NULL THEN NULL ");
        ctes.Append("ELSE COALESCE(s.fresh_input, 0) + COALESCE(s.cache_read, 0) + COALESCE(s.cache_write, 0) END, ");
        ctes.Append("CASE WHEN r.reported_input IS NULL OR (s.fresh_input IS NULL AND s.cache_read IS NULL AND s.cache_write IS NULL) THEN NULL ");
        ctes.Append("ELSE r.reported_input = COALESCE(s.fresh_input, 0) + COALESCE(s.cache_read, 0) + COALESCE(s.cache_write, 0) END, ");
        ctes.Append("r.reported_output, s.output, ");
        ctes.Append("CASE WHEN r.reported_output IS NULL OR s.output IS NULL THEN NULL ELSE r.reported_output = s.output END ");
        ctes.Append("FROM turn_tokens s JOIN turn_reported r ON r.position = s.position AND r.span_id = s.span_id), ");
        ctes.Append("measurable AS (SELECT * FROM reconciled WHERE input_match IS NOT NULL AND output_match IS NOT NULL) ");

        string limitMarker = SqlText.Bind(parameters, limit);
        string offsetMarker = SqlText.Bind(parameters, ((long)page - 1) * limit);
        StringBuilder sql = new();
        sql.Append(ctes);
        sql.Append("SELECT (SELECT COUNT(*) FROM measurable) AS page_total, position, span_id, ");
        sql.Append("reported_input, ");
        sql.Append("sum_chat_input, input_match, ");
        sql.Append("reported_output, ");
        sql.Append("sum_chat_output, output_match ");
        sql.Append(CultureInfo.InvariantCulture, $"FROM measurable ORDER BY position {sqlOrder} LIMIT {limitMarker} OFFSET {offsetMarker}");

        IReadOnlyList<(ReadTimeTurnReconciliation Row, int PageTotal)> paged = database.QueryRows<(ReadTimeTurnReconciliation Row, int PageTotal)>(
            sql.ToString(),
            parameters,
            static reader => (new ReadTimeTurnReconciliation(
                RequestSpanId: reader.GetString(reader.GetOrdinal("span_id")),
                RootInput: SqlText.ReadNullableInt64(reader, "reported_input"),
                SumChatInput: reader.GetInt64(reader.GetOrdinal("sum_chat_input")),
                InputMatch: reader.GetInt64(reader.GetOrdinal("input_match")) == 1L,
                RootOutput: SqlText.ReadNullableInt64(reader, "reported_output"),
                SumChatOutput: reader.GetInt64(reader.GetOrdinal("sum_chat_output")),
                OutputMatch: reader.GetInt64(reader.GetOrdinal("output_match")) == 1L), reader.GetInt32(reader.GetOrdinal("page_total"))));

        // As for the request page: the total comes from the page statement's own rows.
        ReadTimeTurnReconciliation[] rows = [.. paged.Select(static entry => entry.Row)];
        int total = paged.Count == 0
            ? ReadSessionSectionTotal(ctes, "measurable", "session reconciliation page", parameters)
            : paged[0].PageTotal;

        return new SessionReconciliationFigurePageResult(rows, total);
    }

    /// <inheritdoc />
    public SessionProblemPageResult SessionProblems(string sessionKey, int page, int limit, string order = "desc")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        string sqlOrder = SqlText.NormalizeSortOrderSql(order);

        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string key = SqlText.Bind(parameters, sessionKey);
        StringBuilder sql = new();
        sql.Append("SELECT (SELECT COUNT(*) FROM (SELECT DISTINCT problem_id FROM (");
        AppendSessionProblemAttachment(sql, key);
        sql.Append(")) att) AS page_total, ");
        sql.Append("ip.severity, ip.code, ip.message, ");
        sql.Append("ipl.location, ");
        sql.Append("ips.span_id AS problem_span_id, ");
        sql.Append("ipst.stack ");
        sql.Append("FROM ingest_problem ip ");
        sql.Append("LEFT JOIN ingest_problem_location ipl ON ipl.problem_id = ip.problem_id ");
        sql.Append("LEFT JOIN ingest_problem_span ips ON ips.problem_id = ip.problem_id ");
        sql.Append("LEFT JOIN ingest_problem_stack ipst ON ipst.problem_id = ip.problem_id ");
        sql.Append("LEFT JOIN ingest_problem_timestamp ipt ON ipt.problem_id = ip.problem_id ");
        sql.Append("WHERE ip.problem_id IN (SELECT DISTINCT problem_id FROM (");
        AppendSessionProblemAttachment(sql, key);
        sql.Append(")) ");
        string limitMarker = SqlText.Bind(parameters, limit);
        string offsetMarker = SqlText.Bind(parameters, ((long)page - 1) * limit);
        sql.Append(CultureInfo.InvariantCulture, $"ORDER BY CASE WHEN ipt.timestamp_utc IS NULL THEN 1 ELSE 0 END ASC, ipt.timestamp_utc {sqlOrder}, ip.problem_id {sqlOrder} LIMIT {limitMarker} OFFSET {offsetMarker}");

        IReadOnlyList<Problem> rows = database.QueryRows<Problem>(
            sql.ToString(),
            parameters,
            static reader =>
            {
                string? location = SqlText.ReadNullableString(reader, "location") ?? SqlText.ReadNullableString(reader, "problem_span_id");
                return new Problem(
                    StoredVocabulary.ParseProblemSeverityValue(reader.GetString(reader.GetOrdinal("severity"))),
                    reader.GetString(reader.GetOrdinal("code")),
                    reader.GetString(reader.GetOrdinal("message")),
                    location,
                    SqlText.ReadNullableString(reader, "stack"));
            });

        int total;
        StringBuilder countSql = new();
        countSql.Append("SELECT COUNT(*) AS page_total FROM (SELECT DISTINCT problem_id FROM (");
        AppendSessionProblemAttachment(countSql, key);
        countSql.Append("))");
        IReadOnlyList<int> countRows = database.QueryRows<int>(countSql.ToString(), parameters, static reader => reader.GetInt32(reader.GetOrdinal("page_total")));
        if (countRows.Count != 1)
        {
            throw new StoredDataException($"Expected 1 count row for the session problem page, got {countRows.Count.ToString(CultureInfo.InvariantCulture)}.");
        }

        total = countRows[0];

        return new SessionProblemPageResult(rows, total);
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredRequestPromptPreview> RequestPromptPreviews(string sessionKey, IReadOnlyCollection<string> requestSpanIds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        ArgumentNullException.ThrowIfNull(requestSpanIds);
        string[] requested = [.. requestSpanIds.Distinct(StringComparer.Ordinal)];
        if (requested.Length == 0)
        {
            return [];
        }

        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string sessionMarker = SqlText.Bind(parameters, sessionKey);
        StringBuilder ctes = new("WITH RECURSIVE ");
        AppendSessionSectionCtes(ctes, sessionMarker);
        ctes.Append("requested(request_span_id) AS (SELECT ");
        ctes.Append(string.Join(" UNION ALL SELECT ", requested.Select(id => SqlText.Bind(parameters, id))));
        ctes.Append("), ");
        ctes.Append("subtree(root, span) AS (SELECT request_span_id, request_span_id FROM requested UNION SELECT s.root, ch.span_id FROM subtree s JOIN record_parent ch ON ch.parent_span_id = s.span AND +ch.span_id IN (SELECT span_id FROM spans)), ");
        ctes.Append("candidate(root, span, ord) AS (SELECT root, span, 0 FROM subtree WHERE span = root UNION SELECT s.root, t.span_id, 1 + t.position FROM subtree s JOIN turn_entries t ON t.span_id = s.span WHERE t.span_id <> s.root) ");

        StringBuilder sql = new();
        sql.Append(ctes);
        sql.Append("SELECT c.root, cp.span_id, c.ord, cp.position, ");
        sql.Append("cp.bucket, cpt.part_text ");
        sql.Append("FROM candidate c ");
        // CROSS JOIN keeps this order; some SQLite versions otherwise start from every content part in the store.
        sql.Append("CROSS JOIN content_part cp ON cp.span_id = c.span ");
        sql.Append("LEFT JOIN content_part_text cpt ON cpt.span_id = cp.span_id AND cpt.position = cp.position ");
        sql.Append("ORDER BY c.root ASC, c.ord ASC, cp.position ASC");

        List<(string Root, int Ord, string Span, int PartPosition, ContentBucket Bucket, string? PlainText)> partRows =
            [.. database.QueryRows<(string Root, int Ord, string Span, int PartPosition, ContentBucket Bucket, string? PlainText)>(
                sql.ToString(),
                parameters,
                static reader => (
                    reader.GetString(reader.GetOrdinal("root")),
                    reader.GetInt32(reader.GetOrdinal("ord")),
                    reader.GetString(reader.GetOrdinal("span_id")),
                    reader.GetInt32(reader.GetOrdinal("position")),
                    StoredVocabulary.ParseContentBucket(reader.GetString(reader.GetOrdinal("bucket"))),
                    SqlText.ReadNullableString(reader, "part_text")))];

        List<StoredRequestPromptPreview> previews = new(requested.Length);
        foreach (string root in requested)
        {
            previews.Add(new StoredRequestPromptPreview(root, ExtractRequestPreviewFromRows(root, partRows)));
        }

        return previews;
    }

    /// <summary>
    /// Resolves one request root's preview from the ordered part rows its subtree's candidates
    /// produced: the request's own prompt-bucket parts first, then its owned turns' in turn order,
    /// with the first candidate carrying a prompt-bucket part deciding — the same rule the detail
    /// figures' preview extraction applies. The rows carry only the two fields that rule reads,
    /// so no content part is materialized.
    /// </summary>
    /// <param name="root">Request span the preview answers.</param>
    /// <param name="partRows">The read's ordered part rows across every requested root.</param>
    /// <returns>The truncated preview, or <see langword="null"/> when no candidate carries one.</returns>
    private static string? ExtractRequestPreviewFromRows(
        string root,
        List<(string Root, int Ord, string Span, int PartPosition, ContentBucket Bucket, string? PlainText)> partRows)
    {
        foreach (IGrouping<(int Ord, string Span), (string Root, int Ord, string Span, int PartPosition, ContentBucket Bucket, string? PlainText)> group in partRows
            .Where(row => string.Equals(row.Root, root, StringComparison.Ordinal))
            .GroupBy(static row => (row.Ord, row.Span))
            .OrderBy(static group => group.Key.Ord))
        {
            if (group.Any(static row => SessionFigureMath.IsPromptBucket(row.Bucket)))
            {
                return SessionFigureMath.ExtractPrompt(
                    [.. group.OrderBy(static row => row.PartPosition).Select(static row => (row.Bucket, row.PlainText))]);
            }
        }

        return null;
    }

    /// <summary>Appends the common table expressions the three section reads share, ending in a comma.</summary>
    /// <param name="sql">Script the expressions are appended to, already carrying <c>WITH RECURSIVE </c>.</param>
    /// <param name="keyExpr">The session key bound as one hex literal.</param>
    /// <remarks>
    /// <para>
    /// <c>spans</c> is the session's record spans, <c>roots</c> the ones with no parent, a
    /// self-parent, or a parent outside the session — the request-row fallback — and
    /// <c>turn_entries</c> the session's turns in turn order: the stored <c>session_turn</c> rows
    /// when the session has them, else its <c>llm.invoke</c> records ordered by start and span.
    /// </para>
    /// <para>
    /// The fallback branches gate themselves on the store's own rows, so one expression tree
    /// answers sessions with and without projections: the <c>EXISTS</c>/<c>NOT EXISTS</c>
    /// predicates leave exactly one branch non-empty.
    /// </para>
    /// <para>
    /// A <c>+</c> before a column keeps SQLite from choosing that column's index. Without it a read of one
    /// session scans every model call in the store, and a walk down to a request's children looks at every
    /// span of the session for each request.
    /// </para>
    /// </remarks>
    private static void AppendSessionSectionCtes(StringBuilder sql, string keyExpr)
    {
        sql.Append(CultureInfo.InvariantCulture, $"spans(span_id) AS (SELECT rsl.span_id FROM record_session_link rsl WHERE rsl.session_key = {keyExpr}), ");
        sql.Append("roots(span_id) AS (SELECT r.span_id FROM record r LEFT JOIN record_parent rp ON rp.span_id = r.span_id WHERE r.span_id IN (SELECT span_id FROM spans) AND (rp.parent_span_id IS NULL OR rp.parent_span_id = r.span_id OR rp.parent_span_id NOT IN (SELECT span_id FROM spans))), ");
        sql.Append("projected_turns(position, span_id) AS (SELECT position, span_id FROM session_turn WHERE session_id = ");
        sql.Append(keyExpr);
        sql.Append("), ");
        sql.Append("fallback_turns(position, span_id) AS (SELECT ROW_NUMBER() OVER (ORDER BY r.started_at_utc ASC, r.span_id ASC), r.span_id FROM record r WHERE r.span_id IN (SELECT span_id FROM spans) AND +r.op = 'llm.invoke' AND NOT EXISTS (SELECT 1 FROM session_turn WHERE session_id = ");
        sql.Append(keyExpr);
        sql.Append(")), ");
        sql.Append("turn_entries(position, span_id) AS (SELECT position, span_id FROM projected_turns WHERE EXISTS (SELECT 1 FROM session_turn WHERE session_id = ");
        sql.Append(keyExpr);
        sql.Append(") UNION ALL SELECT position, span_id FROM fallback_turns), ");
    }

    /// <summary>
    /// Reads a section read's total when its page came back empty — no rows on the page or none in
    /// the set at all — by counting the set the read's common table expressions define.
    /// </summary>
    /// <param name="ctes">The read's common table expressions, already carrying <c>WITH RECURSIVE</c>.</param>
    /// <param name="setName">The CTE the rows are cut from.</param>
    /// <param name="displayName">Name the parse errors carry.</param>
    /// <param name="parameters">Parameter values the count binds.</param>
    /// <returns>The set's row count.</returns>
    private int ReadSessionSectionTotal(StringBuilder ctes, string setName, string displayName, Dictionary<string, object?> parameters)
    {
        StringBuilder countSql = new();
        countSql.Append(ctes);
        countSql.Append(CultureInfo.InvariantCulture, $"SELECT COUNT(*) AS total FROM {setName}");
        IReadOnlyList<int> countRows = database.QueryRows<int>(countSql.ToString(), parameters, static reader => reader.GetInt32(reader.GetOrdinal("total")));
        if (countRows.Count != 1)
        {
            throw new StoredDataException($"Expected 1 count row for the {displayName} count, got {countRows.Count.ToString(CultureInfo.InvariantCulture)}.");
        }

        return countRows[0];
    }

    /// <summary>
    /// Appends the set of problem ids attached to one session — by <c>ingest_problem_session</c> or
    /// by one of the session's spans — as one parenthesized select.
    /// </summary>
    /// <param name="sql">Script the select is appended to.</param>
    /// <param name="key">Session key bound as one parameter marker.</param>
    private static void AppendSessionProblemAttachment(StringBuilder sql, string key)
    {
        sql.Append("SELECT problem_id FROM ingest_problem_session WHERE session_id = ");
        sql.Append(key);
        sql.Append(" UNION SELECT psp.problem_id FROM ingest_problem_span psp JOIN record_session_link rsl ON rsl.span_id = psp.span_id WHERE rsl.session_key = ");
        sql.Append(key);
    }
}
