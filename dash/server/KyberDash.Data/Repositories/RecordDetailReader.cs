using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories.Statements;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories;

/// <summary>
/// Reads one kind of record detail at a time: sources, counts, costs, tool calls, content parts and signals.
/// </summary>
internal sealed class RecordDetailReader : IRecordDetailReader
{
    private readonly IStoreDatabase database;
    private readonly ISessionProjectionReads projections;

    /// <summary>Creates the reader.</summary>
    /// <param name="database">Database the reads run against.</param>
    /// <param name="projections">Reads the precomputed session rows.</param>
    public RecordDetailReader(
        IStoreDatabase database,
        ISessionProjectionReads projections)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(projections);
        this.database = database;
        this.projections = projections;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Harnesses() =>
        database.QueryRows<string>(new HarnessIds(), static reader => reader.GetString(reader.GetOrdinal("harness_id")));

    /// <inheritdoc />
    public IReadOnlyList<StoredSource> Sources(string? harnessId = null)
    {
        IStoreStatement sources = harnessId is null ? new AllSources() : new SourcesOfHarness { HarnessId = harnessId };
        return database.QueryRows<StoredSource>(sources, static reader => new StoredSource(
            reader.GetString(reader.GetOrdinal("source_id")),
            new CollectedSource(
                reader.GetString(reader.GetOrdinal("harness_id")),
                StoredVocabulary.ParseSourceKind(reader.GetString(reader.GetOrdinal("source_kind"))),
                reader.GetString(reader.GetOrdinal("locator")))));
    }

    /// <inheritdoc />
    public int CountRecords(string? harnessId = null)
    {
        IStoreStatement count = harnessId is null ? new CountAllRecords() : new CountRecordsOfHarness { HarnessId = harnessId };
        IReadOnlyList<int> rows = database.QueryRows<int>(count, static reader => reader.GetInt32(reader.GetOrdinal("record_count")));
        if (rows.Count != 1)
        {
            throw new StoredDataException($"Expected single scalar row from record count query, got {rows.Count}.");
        }

        return rows[0];
    }

    /// <inheritdoc />
    public int CountSessions() =>
        database.QueryRows(new CountAllSessions(), static reader => reader.GetInt32(reader.GetOrdinal("session_count")))[0];

    /// <inheritdoc />
    public IReadOnlyList<StoredSourceCount> SourceRecordCounts()
    {
        return database.QueryRows<StoredSourceCount>(new CountRecordsBySource(), static reader => new StoredSourceCount(
            reader.GetString(reader.GetOrdinal("source_id")),
            reader.GetInt32(reader.GetOrdinal("source_record_count"))));
    }

    /// <inheritdoc />
    public IReadOnlyList<string> SessionKeysWithRecordSource(string harnessId, string sourceName, int limit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(harnessId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        SessionKeysOfSource keys = new() { HarnessId = harnessId, Locator = sourceName, Limit = limit };
        return database.QueryRows<string>(keys, static reader => reader.GetString(reader.GetOrdinal("session_key")));
    }

    /// <inheritdoc />
    public string? SpanPromptText(string spanId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(spanId);

        // One span-scoped pass over the content-part tables in position order: the first
        // non-empty prompt bucket wins, the same parts the timeline's captured-prompt rule
        // chose before the stall fix moved the inspector off the session-wide read.
        foreach ((ContentBucket bucket, string? text) in database.QueryRows<(ContentBucket Bucket, string? Text)>(
                     new SpanTextParts { SpanId = spanId },
                     static reader => (
                         StoredVocabulary.ParseContentBucket(reader.GetString(reader.GetOrdinal("bucket"))),
                         reader.IsDBNull(reader.GetOrdinal("part_text")) ? null : reader.GetString(reader.GetOrdinal("part_text")))))
        {
            if (bucket is not (ContentBucket.UserPrompt or ContentBucket.UserMessage or ContentBucket.ConversationHistory))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            return text;
        }

        return null;
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionAttribution> SessionAttributions() =>
        database.QueryRows(new CountRecordsBySessionAndHarness(), ReadAttribution);

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionAttribution> AttributionsOfSession(string sessionKey) =>
        database.QueryRows(new CountRecordsOfSessionByHarness { SessionKey = sessionKey }, ReadAttribution);

    private static StoredSessionAttribution ReadAttribution(SqliteDataReader reader) => new(
        reader.GetString(reader.GetOrdinal("session_key")),
        reader.GetString(reader.GetOrdinal("harness_id")),
        reader.GetInt32(reader.GetOrdinal("attribution_count")),
        reader.GetInt32(reader.GetOrdinal("text_deleted_count")),
        reader.GetInt32(reader.GetOrdinal("record_count_at_text_deletion")));

    /// <inheritdoc />
    public IReadOnlyList<StoredTokenCount> TokenCounts(string? spanId = null, string? sessionKey = null)
    {
        IStoreStatement statement = RecordStatements.TokenCounts(RecordScope.Of(spanId, sessionKey));
        return database.QueryRows<StoredTokenCount>(statement, static reader => new StoredTokenCount(
            reader.GetString(reader.GetOrdinal("span_id")),
            StoredVocabulary.ParseTokenClass(reader.GetString(reader.GetOrdinal("token_class"))),
            reader.GetInt64(reader.GetOrdinal("token_count"))));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredReportedTotal> ReportedTotals(string? spanId = null, string? sessionKey = null)
    {
        IStoreStatement statement = RecordStatements.ReportedTotals(RecordScope.Of(spanId, sessionKey));
        return database.QueryRows<StoredReportedTotal>(statement, static reader => new StoredReportedTotal(
            reader.GetString(reader.GetOrdinal("span_id")),
            StoredVocabulary.ParseReportedDirection(reader.GetString(reader.GetOrdinal("direction"))),
            reader.GetInt64(reader.GetOrdinal("token_count"))));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredReportedCost> ReportedCosts(string? spanId = null, string? sessionKey = null)
    {
        IStoreStatement statement = RecordStatements.ReportedCosts(RecordScope.Of(spanId, sessionKey));
        return database.QueryRows<StoredReportedCost>(statement, static reader => new StoredReportedCost(
            reader.GetString(reader.GetOrdinal("span_id")),
            reader.GetDouble(reader.GetOrdinal("amount")),
            reader.GetString(reader.GetOrdinal("currency"))));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredToolCall> ToolCalls(string? spanId = null, string? sessionKey = null)
    {
        IStoreStatement statement = RecordStatements.ToolCalls(RecordScope.Of(spanId, sessionKey));
        return database.QueryRows<StoredToolCall>(statement, static reader => new StoredToolCall(
            reader.GetString(reader.GetOrdinal("span_id")),
            RecordColumnSql.ReadToolCallColumns(reader)));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredContentPart> TurnContentParts(
        string sessionKey,
        int? turnIndex = null,
        string? spanId = null,
        string? part = null,
        int budget = 0,
        bool full = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);

        string? scopedSpan = string.IsNullOrEmpty(spanId) ? null : spanId;
        if (scopedSpan is null && turnIndex.HasValue)
        {
            scopedSpan = ResolveTurnContentSpan(sessionKey, turnIndex.Value);
            if (scopedSpan is null)
            {
                return [];
            }
        }

        RecordScope scope = RecordScope.Of(scopedSpan, sessionKey)!;
        string? bucket = string.IsNullOrEmpty(part) ? null : part;
        IStoreStatement parts = !full && budget > 0
            ? new BudgetedContentParts { Scope = scope, Bucket = bucket, Budget = budget }
            : new RecordContentParts { Scope = scope, Bucket = bucket };
        return database.QueryRows<StoredContentPart>(parts, static reader => new StoredContentPart(
            reader.GetString(reader.GetOrdinal("span_id")),
            RecordColumnSql.ReadContentPartColumns(reader)));
    }

    /// <summary>
    /// Resolves a turn index to the span the turn figures answer for that index, so the content
    /// read is scoped to the same turn the summary already priced.
    /// </summary>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <param name="turnIndex">Zero-based turn index.</param>
    /// <returns>The turn's span identifier, or <see langword="null"/> when the index is outside the session.</returns>
    private string? ResolveTurnContentSpan(string sessionKey, int turnIndex) =>
        SessionSpans.TurnAt(database, projections, sessionKey, turnIndex)?.SpanId;

    /// <inheritdoc />
    public int TurnContentPartCount(
        string sessionKey,
        int? turnIndex = null,
        string? spanId = null,
        string? part = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);

        string? scopedSpan = string.IsNullOrEmpty(spanId) ? null : spanId;
        if (scopedSpan is null && turnIndex.HasValue)
        {
            scopedSpan = ResolveTurnContentSpan(sessionKey, turnIndex.Value);
            if (scopedSpan is null)
            {
                return 0;
            }
        }

        RecordScope scope = RecordScope.Of(scopedSpan, sessionKey)!;
        IStoreStatement count = string.IsNullOrEmpty(part)
            ? new CountContentParts { Scope = scope }
            : new CountContentPartsInBucket { Scope = scope, Bucket = part };
        IReadOnlyList<int> rows = database.QueryRows<int>(count, static reader => reader.GetInt32(reader.GetOrdinal("part_count")));
        return rows.Count == 0 ? 0 : rows[0];
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredToolDefinition> ToolDefinitions(string? spanId = null, string? sessionKey = null)
    {
        IStoreStatement statement = RecordStatements.ToolDefinitions(RecordScope.Of(spanId, sessionKey));
        return database.QueryRows<StoredToolDefinition>(statement, static reader => new StoredToolDefinition(
            reader.GetString(reader.GetOrdinal("span_id")),
            new CollectedToolDefinition(
                reader.GetInt32(reader.GetOrdinal("position")),
                reader.GetString(reader.GetOrdinal("tool_name")),
                reader.IsDBNull(reader.GetOrdinal("server_name")) ? null : reader.GetString(reader.GetOrdinal("server_name")),
                reader.GetInt64(reader.GetOrdinal("schema_tokens")),
                reader.IsDBNull(reader.GetOrdinal("tokenizer")) ? null : reader.GetString(reader.GetOrdinal("tokenizer")),
                SqlText.ReadNullableFlag(reader, "tool_definition_tokenizer", "is_model_own") ?? false)));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredAgentInvocation> AgentInvocations(string? spanId = null, string? sessionKey = null)
    {
        IStoreStatement statement = RecordStatements.AgentInvocations(RecordScope.Of(spanId, sessionKey));
        return database.QueryRows<StoredAgentInvocation>(statement, static reader => new StoredAgentInvocation(
            reader.GetString(reader.GetOrdinal("span_id")),
            RecordColumnSql.ReadAgentInvocationColumns(reader)));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredRecordSignals> RecordSignals(string? spanId = null, string? sessionKey = null)
    {
        IStoreStatement statement = RecordStatements.Signals(RecordScope.Of(spanId, sessionKey));
        return database.QueryRows<StoredRecordSignals>(statement, static reader => new StoredRecordSignals(
            reader.GetString(reader.GetOrdinal("span_id")),
            new CollectedRecordSignals(
                SqlText.ReadNullableString(reader, "message"),
                SqlText.ReadNullableInt64(reader, "failure_count"),
                SqlText.ReadNullableString(reader, "correction_rule"),
                SqlText.ReadNullableInt64(reader, "declared_context_window"))
            {
                ReportedContextWindow = RecordColumnSql.ReadContextWindow(reader),
            }));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredSkillInvocation> SkillsInvoked(string? spanId = null, string? sessionKey = null)
    {
        IStoreStatement statement = RecordStatements.SkillInvocations(RecordScope.Of(spanId, sessionKey));
        return database.QueryRows<StoredSkillInvocation>(statement, static reader => new StoredSkillInvocation(
            reader.GetString(reader.GetOrdinal("span_id")),
            reader.GetString(reader.GetOrdinal("skill_name"))));
    }
}
