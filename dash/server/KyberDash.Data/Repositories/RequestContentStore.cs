using KyberDash.Contracts.Repositories;
using KyberDash.Core.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories.Statements;

namespace KyberDash.Data.Repositories;

/// <summary>Finds the model call a captured request body belongs to and stores the content that body held.</summary>
internal sealed class RequestContentStore : IRequestContentStore
{
    private readonly IStoreDatabase database;
    private readonly IStoreTransactions transactions;

    /// <summary>Creates the store.</summary>
    /// <param name="database">Database the reads run against.</param>
    /// <param name="transactions">Runs the writes.</param>
    public RequestContentStore(
        IStoreDatabase database,
        IStoreTransactions transactions)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(transactions);
        this.database = database;
        this.transactions = transactions;
    }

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

        IStoreStatement calls = byTrace
            ? new ModelCallsOfTrace { TraceId = traceId!, StartedFrom = startedFrom, StartedTo = startedTo }
            : new ModelCallsOfSession { SessionKey = sessionKey!, StartedFrom = startedFrom, StartedTo = startedTo };
        return database.QueryRows(
            calls,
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
                    SqlText.ParseTimestampRequired(reader.GetString(reader.GetOrdinal("started_at_utc")), "record.started_at_utc"),
                    reader.IsDBNull(ended) ? null : SqlText.ParseTimestampRequired(reader.GetString(ended), "record_end.ended_at_utc"),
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

        string[] buckets = [.. IRequestContentStore.RequestBodyBuckets.Select(StoredVocabulary.FormatContentBucket)];
        IReadOnlyList<(string? SessionKey, int NextPosition)> found = database.QueryRows(
            new RequestContentTarget { SpanId = recordId, Buckets = buckets },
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
        List<IStoreStatement> batch =
        [
            new DeleteRequestContent { SpanId = recordId, Buckets = buckets },
            new DeleteToolDefinitions { SpanId = recordId },
        ];
        if (parts.Any(static part => part.PlainText is not null))
        {
            // Without new text the record still lacks what was deleted, and its session keeps what it showed.
            batch.Add(new UnmarkTextDeleted { SpanId = recordId });
        }

        RecordContentSql.AppendContentParts(batch, recordId, [.. parts.Select(part => part with { Position = part.Position + nextPosition })]);
        RecordContentSql.AppendToolDefinitions(batch, recordId, toolDefinitions);

        // The call's session projects again; a call with no session link cannot name one, so the range is wildcard.
        StoreWriteMarker.AppendWriteMarkerAdvance(batch, sessionKey is null ? null : [sessionKey]);
        transactions.Execute(batch);
        return true;
    }
}
