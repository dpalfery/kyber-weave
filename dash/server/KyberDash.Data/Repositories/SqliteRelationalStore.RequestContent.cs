using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;

namespace KyberDash.Data.Repositories;

/// <summary>The request-body content operations of <see cref="SqliteRelationalStore"/>.</summary>
public partial class SqliteRelationalStore : IRequestContentStore
{
    private const string ClaudeCodeHarnessId = "claude-code";

    /// <inheritdoc />
    public IReadOnlyList<StoredModelCallCandidate> ModelCallCandidates(
        string? traceId,
        string? sessionKey,
        DateTimeOffset startedFrom,
        DateTimeOffset startedTo)
    {
        bool byTrace = !string.IsNullOrWhiteSpace(traceId);
        if (!byTrace && string.IsNullOrWhiteSpace(sessionKey))
        {
            return [];
        }

        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string harness = Bind(parameters, ClaudeCodeHarnessId);
        string op = Bind(parameters, FormatRecordOp(RecordOp.LlmInvoke));
        string kind = Bind(parameters, "otlp");
        string from = Bind(parameters, StoredTimestamp.Format(startedFrom));
        string to = Bind(parameters, StoredTimestamp.Format(startedTo));
        string scope = byTrace
            ? $"rt.trace_id = {Bind(parameters, traceId)}"
            : $"sl.session_key = {Bind(parameters, sessionKey)}";

        string sql =
            "SELECT r.span_id, sl.session_key, rt.trace_id, r.started_at_utc, re.ended_at_utc, rd.duration_ms " +
            "FROM record r " +
            "JOIN source s ON s.source_id = r.source_id " +
            "LEFT JOIN record_session_link sl ON sl.span_id = r.span_id " +
            "LEFT JOIN record_trace rt ON rt.span_id = r.span_id " +
            "LEFT JOIN record_end re ON re.span_id = r.span_id " +
            "LEFT JOIN record_reported_duration rd ON rd.span_id = r.span_id " +
            $"WHERE r.harness_id = {harness} AND r.op = {op} AND s.source_kind = {kind} " +
            $"AND r.started_at_utc >= {from} AND r.started_at_utc <= {to} AND {scope} " +
            "AND EXISTS (SELECT 1 FROM record_token_count t WHERE t.span_id = r.span_id) " +
            "ORDER BY r.started_at_utc ASC, r.span_id ASC";

        return QueryRows(
            sql,
            parameters,
            static reader =>
            {
                int session = reader.GetOrdinal("session_key");
                int trace = reader.GetOrdinal("trace_id");
                int ended = reader.GetOrdinal("ended_at_utc");
                int duration = reader.GetOrdinal("duration_ms");
                return new StoredModelCallCandidate(
                    reader.GetString(reader.GetOrdinal("span_id")),
                    reader.IsDBNull(session) ? null : reader.GetString(session),
                    reader.IsDBNull(trace) ? null : reader.GetString(trace),
                    ParseTimestampRequired(reader.GetString(reader.GetOrdinal("started_at_utc")), "record.started_at_utc"),
                    reader.IsDBNull(ended) ? null : ParseTimestampRequired(reader.GetString(ended), "record_end.ended_at_utc"),
                    reader.IsDBNull(duration) ? null : reader.GetInt64(duration));
            });
    }

    /// <inheritdoc />
    public bool ReplaceRequestContent(
        string recordId,
        IReadOnlyList<CollectedContentPart> parts,
        IReadOnlyList<CollectedToolDefinition> toolDefinitions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recordId);
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(toolDefinitions);

        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string spanMarker = Bind(parameters, recordId);
        string bucketList = string.Join(
            ", ",
            IRequestContentStore.RequestBodyBuckets.Select(bucket => Bind(parameters, FormatContentBucket(bucket))));
        string sql =
            "SELECT sl.session_key, " +
            $"(SELECT COALESCE(MAX(cp.position) + 1, 0) FROM content_part cp WHERE cp.span_id = r.span_id AND cp.bucket NOT IN ({bucketList})) AS next_position " +
            "FROM record r LEFT JOIN record_session_link sl ON sl.span_id = r.span_id " +
            $"WHERE r.span_id = {spanMarker}";
        IReadOnlyList<(string? SessionKey, int NextPosition)> found = QueryRows(
            sql,
            parameters,
            static reader =>
            {
                int session = reader.GetOrdinal("session_key");
                return (reader.IsDBNull(session) ? null : reader.GetString(session), reader.GetInt32(reader.GetOrdinal("next_position")));
            });
        if (found.Count == 0)
        {
            return false;
        }

        (string? sessionKey, int nextPosition) = found[0];
        string spanId = GuardedText("record", "span_id", recordId);
        SqlBatch batch = new();
        foreach (ContentBucket bucket in IRequestContentStore.RequestBodyBuckets)
        {
            string spanParam = batch.Add(spanId);
            string bucketParam = batch.Add(FormatContentBucket(bucket));
            batch.Append($"DELETE FROM content_part WHERE span_id = {spanParam} AND bucket = {bucketParam};\n");
        }

        string toolSpanParam = batch.Add(spanId);
        batch.Append($"DELETE FROM tool_definition WHERE span_id = {toolSpanParam};\n");

        AppendContentParts(batch, spanId, [.. parts.Select(part => part with { Position = part.Position + nextPosition })]);
        AppendToolDefinitions(batch, spanId, toolDefinitions);

        // The call's session projects again; a call with no session link cannot name one, so the range is wildcard.
        AppendWriteMarkerAdvance(batch, sessionKey is null ? null : [sessionKey]);
        ExecuteTransaction(batch.ToStatements());
        return true;
    }
}
