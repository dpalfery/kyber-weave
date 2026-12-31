namespace KyberDash.Contracts.Repositories;

/// <summary>Reads one kind of record detail at a time: sources, counts, costs, tool calls, content parts and signals.</summary>
public interface IRecordDetailReader
{
    /// <summary>Lists observed harness identifiers (<c>harness</c>).</summary>
    IReadOnlyList<string> Harnesses();

    /// <summary>Lists registered telemetry sources (<c>source</c>).</summary>
    /// <param name="harnessId">Optional harness filter.</param>
    IReadOnlyList<StoredSource> Sources(string? harnessId = null);

    /// <summary>Counts persisted telemetry records (<c>record</c>).</summary>
    /// <param name="harnessId">Optional harness filter.</param>
    int CountRecords(string? harnessId = null);

    /// <summary>Counts stored sessions (<c>session</c>).</summary>
    int CountSessions();

    /// <summary>
    /// Counts persisted telemetry records per source (<c>record</c>).
    /// </summary>
    /// <remarks>
    /// The coverage page shows a record count per source. Counting must never materialize the
    /// records, so this answers the count in the store rather than reading them back.
    /// </remarks>
    IReadOnlyList<StoredSourceCount> SourceRecordCounts();

    /// <summary>
    /// Lists the distinct session keys of <paramref name="harnessId"/> that hold at least one
    /// record whose stored source is named <paramref name="sourceName"/> — for an OTLP source,
    /// its locator (the service name).
    /// </summary>
    /// <remarks>
    /// The plugin-captured counter pass asks this once per scheduler tick for the sessions the
    /// Factory plugin captured, then reads only those sessions' transcript files. Ordering is
    /// newest record timestamp first, then session key, so the limit keeps the sessions a user
    /// most recently worked in. Existing indexes serve the query; the limit bounds every pass.
    /// </remarks>
    /// <param name="harnessId">Harness whose records are matched.</param>
    /// <param name="sourceName">Stored source locator to match.</param>
    /// <param name="limit">Positive maximum number of session keys returned.</param>
    /// <returns>Distinct session keys, newest record first, at most <paramref name="limit"/> rows.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="limit"/> is below 1.</exception>
    IReadOnlyList<string> SessionKeysWithRecordSource(string harnessId, string sourceName, int limit);

    /// <summary>
    /// Reads that span's first captured prompt part text — the consent-allowed prompt the
    /// span inspector shows — or <see langword="null"/> when the span carries none.
    /// </summary>
    /// <param name="spanId">Record span identifier.</param>
    /// <returns>
    /// The span's first non-empty <c>user_prompt</c>, <c>user_message</c>, or
    /// <c>conversation_history</c> part text in position order, or <see langword="null"/>
    /// when no such part text was captured. A prompt withheld for consent never becomes a
    /// part, so a consent-off span answers <see langword="null"/>.
    /// </returns>
    /// <remarks>
    /// One query scoped to the span over the content-part tables, so the inspector pays for
    /// one span's prompt text rather than its session's whole conversation.
    /// </remarks>
    string? SpanPromptText(string spanId);

    /// <summary>
    /// Lists per-session-key, per-harness record attributions — one grouped query over
    /// <c>record</c> joined to <c>record_session_link</c> — so a projection pass can plan
    /// identities, skip decisions, and per-session record budgets without materializing any
    /// record content.
    /// </summary>
    /// <remarks>
    /// Rows are ordered by session key then harness identifier (ordinal), the order
    /// attribution-driven session-id claiming depends on to keep assigned ids stable.
    /// </remarks>
    IReadOnlyList<StoredSessionAttribution> SessionAttributions();

    /// <summary>Counts the records of one session per harness, as <see cref="SessionAttributions"/> does for every session.</summary>
    /// <param name="sessionKey">Session key to count.</param>
    IReadOnlyList<StoredSessionAttribution> AttributionsOfSession(string sessionKey);

    /// <summary>Queries per-class token counts (<c>record_token_count</c>).</summary>
    /// <param name="spanId">Optional record span identifier filter.</param>
    /// <param name="sessionKey">Optional session key filter.</param>
    IReadOnlyList<StoredTokenCount> TokenCounts(string? spanId = null, string? sessionKey = null);

    /// <summary>Queries harness-reported input/output token totals (<c>record_reported_total</c>).</summary>
    /// <param name="spanId">Optional record span identifier filter.</param>
    /// <param name="sessionKey">Optional session key filter.</param>
    IReadOnlyList<StoredReportedTotal> ReportedTotals(string? spanId = null, string? sessionKey = null);

    /// <summary>Queries harness-reported monetary costs (<c>record_reported_cost</c>).</summary>
    /// <param name="spanId">Optional record span identifier filter.</param>
    /// <param name="sessionKey">Optional session key filter.</param>
    IReadOnlyList<StoredReportedCost> ReportedCosts(string? spanId = null, string? sessionKey = null);

    /// <summary>Queries skill invocations (<c>record_skill_invocation</c>).</summary>
    /// <param name="spanId">Optional record span identifier filter.</param>
    /// <param name="sessionKey">Optional session key filter.</param>
    IReadOnlyList<StoredSkillInvocation> SkillsInvoked(string? spanId = null, string? sessionKey = null);

    /// <summary>Queries tool invocations (<c>tool_call</c> and child extension tables).</summary>
    /// <param name="spanId">Optional record span identifier filter.</param>
    /// <param name="sessionKey">Optional session key filter.</param>
    IReadOnlyList<StoredToolCall> ToolCalls(string? spanId = null, string? sessionKey = null);

    /// <summary>
    /// Reads the captured content parts of one turn or one request — the content view's single
    /// scoped read, and the only <c>content_part_text</c> read allowed on a request path.
    /// </summary>
    /// <param name="sessionKey">Canonical session key the turn belongs to.</param>
    /// <param name="turnIndex">
    /// Zero-based turn index to scope to, resolved exactly as <see cref="ISessionFigureReader.TurnFigures"/> resolves it;
    /// <see langword="null"/> reads every turn in the session.
    /// </param>
    /// <param name="spanId">Span identifier to scope to; it wins over <paramref name="turnIndex"/> when both are given.</param>
    /// <param name="part">Canonical part key to scope to — the stored bucket name — or <see langword="null"/> for every part.</param>
    /// <param name="budget">
    /// Maximum UTF-8 bytes of part text to materialize when <paramref name="full"/> is
    /// <see langword="false"/>; zero or less reads the whole scope.
    /// </param>
    /// <param name="full">Whether to read every part of the scope untruncated, ignoring <paramref name="budget"/>.</param>
    /// <returns>The scoped parts in span then position order.</returns>
    /// <remarks>
    /// Scoped by <c>(session_key, span, position)</c>, so the content view pays for the parts it
    /// renders and never for the session's whole conversation. Every other read model in this
    /// contract is content-free: list, summary, turn figures, timeline, coverage,
    /// findings, problems, quarantine, harnesses, runs, report, and analytics must not reach a
    /// content-text column, and none of them calls this member. The span inspector's
    /// <see cref="SpanPromptText"/> is the only other content-text read on a request path.
    /// </remarks>
    IReadOnlyList<StoredContentPart> TurnContentParts(
        string sessionKey,
        int? turnIndex = null,
        string? spanId = null,
        string? part = null,
        int budget = 0,
        bool full = false);

    /// <summary>
    /// Counts the scoped content parts without reading any part text — a content-free
    /// <c>COUNT(*)</c> over the scope <see cref="TurnContentParts"/> would materialize.
    /// </summary>
    /// <param name="sessionKey">Canonical session key.</param>
    /// <param name="turnIndex">Zero-based turn index scoping the read; it resolves through the turn figures the way the parts read's does.</param>
    /// <param name="spanId">Span identifier to scope to; it wins over <paramref name="turnIndex"/> when both are given.</param>
    /// <param name="part">Canonical part key to scope to — the stored bucket name — or <see langword="null"/> for every part.</param>
    /// <returns>The number of parts in the scope, or zero when the scope resolves to nothing.</returns>
    /// <remarks>
    /// The turn content route reads this beside its budgeted <see cref="TurnContentParts"/> call
    /// to decide its <c>truncated</c> flag: the budgeted read left content behind exactly when it
    /// returned fewer parts than the scope holds. Counting in SQL keeps that verdict free of any
    /// text transfer.
    /// </remarks>
    int TurnContentPartCount(
        string sessionKey,
        int? turnIndex = null,
        string? spanId = null,
        string? part = null);

    /// <summary>Queries advertised tool definitions (<c>tool_definition</c> and <c>tool_definition_server</c>).</summary>
    /// <param name="spanId">Optional record span identifier filter.</param>
    /// <param name="sessionKey">Optional session key filter.</param>
    IReadOnlyList<StoredToolDefinition> ToolDefinitions(string? spanId = null, string? sessionKey = null);

    /// <summary>Queries agent/subagent invocations (<c>agent_invocation</c> and child extension tables).</summary>
    /// <param name="spanId">Optional record span identifier filter.</param>
    /// <param name="sessionKey">Optional session key filter.</param>
    IReadOnlyList<StoredAgentInvocation> AgentInvocations(string? spanId = null, string? sessionKey = null);

    /// <summary>Queries diagnostic signals attached to records (<c>record_error</c>, <c>record_edit_failure</c>, <c>record_correction*</c>, <c>record_declared_context_window</c>).</summary>
    /// <param name="spanId">Optional record span identifier filter.</param>
    /// <param name="sessionKey">Optional session key filter.</param>
    IReadOnlyList<StoredRecordSignals> RecordSignals(string? spanId = null, string? sessionKey = null);
}
