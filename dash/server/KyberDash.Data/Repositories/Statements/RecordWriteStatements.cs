using KyberDash.Contracts.Repositories;
using KyberDash.Core.Repositories;
using KyberDash.Data.Collector;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Deletes a record and, by cascade, everything stored about it.</summary>
[StoreSql("DELETE FROM record WHERE span_id = $spanId;")]
internal sealed record DeleteRecord : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record", "span_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
}

/// <summary>Records that a source holds a span, also when another source owns it.</summary>
[StoreSql("INSERT OR IGNORE INTO record_source_claim (span_id, source_id) VALUES ($spanId, $sourceId);")]
internal sealed record InsertRecordSourceClaim : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_source_claim", "span_id", value); }

    /// <summary>Source that holds the span.</summary>
    public required string SourceId { get; init => field = StoreValue.Text("record_source_claim", "source_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$sourceId", SqliteType.Text).Value = SourceId;
    }
}

/// <summary>Stores a record.</summary>
[StoreSql("""
    INSERT INTO record (span_id, source_id, harness_id, op, kind, name, started_at_utc, status)
    VALUES ($spanId, $sourceId, $harnessId, $op, $kind, $name, $startedAt, $status);
    """)]
internal sealed record InsertRecord : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record", "span_id", value); }

    /// <summary>Source that owns the record.</summary>
    public required string SourceId { get; init => field = StoreValue.Text("record", "source_id", value); }

    /// <summary>Harness that made the record.</summary>
    public required string HarnessId { get; init => field = StoreValue.Text("record", "harness_id", value); }

    /// <summary>What the record does.</summary>
    public required RecordOp Op { get; init => field = StoreValue.InSet(value, StoredVocabulary.FormatRecordOp); }

    /// <summary>What kind of span it is.</summary>
    public required RecordKind Kind { get; init => field = StoreValue.InSet(value, StoredVocabulary.FormatRecordKind); }

    /// <summary>Name of the span.</summary>
    public required string Name { get; init => field = StoreValue.Text("record", "name", value); }

    /// <summary>When it started.</summary>
    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>How it ended.</summary>
    public required RecordStatus Status { get; init => field = StoreValue.InSet(value, StoredVocabulary.FormatRecordStatus); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$sourceId", SqliteType.Text).Value = SourceId;
        parameters.Add("$harnessId", SqliteType.Text).Value = HarnessId;
        parameters.Add("$op", SqliteType.Text).Value = StoredVocabulary.FormatRecordOp(Op);
        parameters.Add("$kind", SqliteType.Text).Value = StoredVocabulary.FormatRecordKind(Kind);
        parameters.Add("$name", SqliteType.Text).Value = Name;
        parameters.Add("$startedAt", SqliteType.Text).Value = StoredTimestamp.Format(StartedAt);
        parameters.Add("$status", SqliteType.Text).Value = StoredVocabulary.FormatRecordStatus(Status);
    }
}

/// <summary>Stores the session a record belongs to.</summary>
[StoreSql("INSERT INTO record_session_link (span_id, session_key) VALUES ($spanId, $sessionKey);")]
internal sealed record InsertRecordSessionLink : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_session_link", "span_id", value); }

    /// <summary>Key of the session.</summary>
    public required string SessionKey { get; init => field = StoreValue.NonEmptyText("record_session_link", "session_key", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$sessionKey", SqliteType.Text).Value = SessionKey;
    }
}

/// <summary>Stores the parent of a record.</summary>
[StoreSql("INSERT INTO record_parent (span_id, parent_span_id) VALUES ($spanId, $parentSpanId);")]
internal sealed record InsertRecordParent : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_parent", "span_id", value); }

    /// <summary>Span of the parent.</summary>
    public required string ParentSpanId { get; init => field = StoreValue.Text("record_parent", "parent_span_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$parentSpanId", SqliteType.Text).Value = ParentSpanId;
    }
}

/// <summary>Stores the trace a record belongs to.</summary>
[StoreSql("INSERT INTO record_trace (span_id, trace_id) VALUES ($spanId, $traceId);")]
internal sealed record InsertRecordTrace : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_trace", "span_id", value); }

    /// <summary>Id of the trace.</summary>
    public required string TraceId { get; init => field = StoreValue.Text("record_trace", "trace_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$traceId", SqliteType.Text).Value = TraceId;
    }
}

/// <summary>Stores the model a record used.</summary>
[StoreSql("INSERT INTO record_model (span_id, model_id) VALUES ($spanId, $modelId);")]
internal sealed record InsertRecordModel : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_model", "span_id", value); }

    /// <summary>Id of the model.</summary>
    public required string ModelId { get; init => field = StoreValue.Text("record_model", "model_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$modelId", SqliteType.Text).Value = ModelId;
    }
}

/// <summary>Stores the provider's response id.</summary>
[StoreSql("INSERT INTO record_response_id (span_id, response_id) VALUES ($spanId, $responseId);")]
internal sealed record InsertRecordResponseId : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_response_id", "span_id", value); }

    /// <summary>The response id.</summary>
    public required string ResponseId { get; init => field = StoreValue.Text("record_response_id", "response_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$responseId", SqliteType.Text).Value = ResponseId;
    }
}

/// <summary>Stores the provider's request id.</summary>
[StoreSql("INSERT INTO record_request_id (span_id, request_id) VALUES ($spanId, $requestId);")]
internal sealed record InsertRecordRequestId : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_request_id", "span_id", value); }

    /// <summary>The request id.</summary>
    public required string RequestId { get; init => field = StoreValue.Text("record_request_id", "request_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$requestId", SqliteType.Text).Value = RequestId;
    }
}

/// <summary>Stores when a record ended.</summary>
[StoreSql("INSERT INTO record_end (span_id, ended_at_utc) VALUES ($spanId, $endedAt);")]
internal sealed record InsertRecordEnd : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_end", "span_id", value); }

    /// <summary>When it ended.</summary>
    public required DateTimeOffset EndedAt { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$endedAt", SqliteType.Text).Value = StoredTimestamp.Format(EndedAt);
    }
}

/// <summary>Stores the duration a harness reported.</summary>
[StoreSql("INSERT INTO record_reported_duration (span_id, duration_ms) VALUES ($spanId, $durationMs);")]
internal sealed record InsertRecordReportedDuration : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_reported_duration", "span_id", value); }

    /// <summary>Duration in milliseconds.</summary>
    public required long DurationMs { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$durationMs", SqliteType.Integer).Value = DurationMs;
    }
}

/// <summary>Stores one token count of a record.</summary>
[StoreSql("INSERT INTO record_token_count (span_id, token_class, token_count) VALUES ($spanId, $tokenClass, $tokenCount);")]
internal sealed record InsertRecordTokenCount : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_token_count", "span_id", value); }

    /// <summary>Which tokens were counted.</summary>
    public required TokenClass TokenClass { get; init => field = StoreValue.InSet(value, StoredVocabulary.FormatTokenClass); }

    /// <summary>The count.</summary>
    public required long TokenCount { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$tokenClass", SqliteType.Text).Value = StoredVocabulary.FormatTokenClass(TokenClass);
        parameters.Add("$tokenCount", SqliteType.Integer).Value = TokenCount;
    }
}

/// <summary>Stores a token total a harness reported.</summary>
[StoreSql("INSERT INTO record_reported_total (span_id, direction, token_count) VALUES ($spanId, $direction, $tokenCount);")]
internal sealed record InsertRecordReportedTotal : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_reported_total", "span_id", value); }

    /// <summary>Whether the tokens went in or out.</summary>
    public required ReportedTotalDirection Direction { get; init => field = StoreValue.InSet(value, StoredVocabulary.FormatReportedDirection); }

    /// <summary>The total.</summary>
    public required long TokenCount { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$direction", SqliteType.Text).Value = StoredVocabulary.FormatReportedDirection(Direction);
        parameters.Add("$tokenCount", SqliteType.Integer).Value = TokenCount;
    }
}

/// <summary>Stores the cost a harness reported.</summary>
[StoreSql("INSERT INTO record_reported_cost (span_id, amount, currency) VALUES ($spanId, $amount, $currency);")]
internal sealed record InsertRecordReportedCost : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_reported_cost", "span_id", value); }

    /// <summary>The amount.</summary>
    public required double Amount { get; init => field = StoreValue.Finite("record_reported_cost", "amount", value); }

    /// <summary>Currency of the amount.</summary>
    public required string Currency { get; init => field = StoreValue.Text("record_reported_cost", "currency", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$amount", SqliteType.Real).Value = Amount;
        parameters.Add("$currency", SqliteType.Text).Value = Currency;
    }
}

/// <summary>Stores a skill a record invoked.</summary>
[StoreSql("INSERT INTO record_skill_invocation (span_id, skill_name) VALUES ($spanId, $skillName);")]
internal sealed record InsertRecordSkillInvocation : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_skill_invocation", "span_id", value); }

    /// <summary>Name of the skill.</summary>
    public required string SkillName { get; init => field = StoreValue.Text("record_skill_invocation", "skill_name", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$skillName", SqliteType.Text).Value = SkillName;
    }
}

/// <summary>Stores one skill of the list a record was given.</summary>
[StoreSql("INSERT INTO record_skill_listing (span_id, position, skill_name) VALUES ($spanId, $position, $skillName);")]
internal sealed record InsertRecordSkillListing : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_skill_listing", "span_id", value); }

    /// <summary>Position in the list.</summary>
    public required int Position { get; init; }

    /// <summary>Name of the skill.</summary>
    public required string SkillName { get; init => field = StoreValue.Text("record_skill_listing", "skill_name", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$skillName", SqliteType.Text).Value = SkillName;
    }
}

/// <summary>Stores the agent instance that made a record.</summary>
[StoreSql("INSERT INTO record_agent_instance (span_id, agent_instance_id) VALUES ($spanId, $agentInstanceId);")]
internal sealed record InsertRecordAgentInstance : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_agent_instance", "span_id", value); }

    /// <summary>Id of the instance.</summary>
    public required string AgentInstanceId { get; init => field = StoreValue.Text("record_agent_instance", "agent_instance_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$agentInstanceId", SqliteType.Text).Value = AgentInstanceId;
    }
}

/// <summary>Stores the error of a record.</summary>
[StoreSql("INSERT INTO record_error (span_id, message) VALUES ($spanId, $message);")]
internal sealed record InsertRecordError : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_error", "span_id", value); }

    /// <summary>The error message.</summary>
    public required string Message { get; init => field = StoreValue.Text("record_error", "message", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$message", SqliteType.Text).Value = Message;
    }
}

/// <summary>Stores how many edits failed.</summary>
[StoreSql("INSERT INTO record_edit_failure (span_id, failure_count) VALUES ($spanId, $failureCount);")]
internal sealed record InsertRecordEditFailure : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_edit_failure", "span_id", value); }

    /// <summary>Number of failed edits.</summary>
    public required long FailureCount { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$failureCount", SqliteType.Integer).Value = FailureCount;
    }
}

/// <summary>Marks a record as a correction by the user.</summary>
[StoreSql("INSERT INTO record_correction (span_id) VALUES ($spanId);")]
internal sealed record InsertRecordCorrection : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_correction", "span_id", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
}

/// <summary>Stores the rule that found a correction.</summary>
[StoreSql("INSERT INTO record_correction_rule (span_id, correction_rule) VALUES ($spanId, $correctionRule);")]
internal sealed record InsertRecordCorrectionRule : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_correction_rule", "span_id", value); }

    /// <summary>Name of the rule.</summary>
    public required string CorrectionRule { get; init => field = StoreValue.Text("record_correction_rule", "correction_rule", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$correctionRule", SqliteType.Text).Value = CorrectionRule;
    }
}

/// <summary>Stores the context window a harness declared.</summary>
[StoreSql("INSERT INTO record_declared_context_window (span_id, declared_context_window) VALUES ($spanId, $declaredContextWindow);")]
internal sealed record InsertRecordDeclaredContextWindow : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_declared_context_window", "span_id", value); }

    /// <summary>Size in tokens.</summary>
    public required long DeclaredContextWindow { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$declaredContextWindow", SqliteType.Integer).Value = DeclaredContextWindow;
    }
}

/// <summary>Stores the context size a tool reported for a turn.</summary>
[StoreSql("INSERT INTO record_reported_context_window (span_id, context_window, window_source) VALUES ($spanId, $contextWindow, $windowSource);")]
internal sealed record InsertRecordContextWindow : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("record_reported_context_window", "span_id", value); }

    /// <summary>Size in tokens.</summary>
    public required long ContextWindow { get; init; }

    /// <summary>Name the tool gives the field.</summary>
    public required string WindowSource { get; init => field = StoreValue.Text("record_reported_context_window", "window_source", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$contextWindow", SqliteType.Integer).Value = ContextWindow;
        parameters.Add("$windowSource", SqliteType.Text).Value = WindowSource;
    }
}
