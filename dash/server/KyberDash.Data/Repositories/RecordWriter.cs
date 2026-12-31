using System.Security.Cryptography;
using System.Text;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Data.Collector;

namespace KyberDash.Data.Repositories;

/// <summary>Writes collected sources, sessions, records and problems. Each write is one transaction.</summary>
internal sealed class RecordWriter : IRelationalStoreWriter
{
    private static readonly string[] ProblemChildTables =
    [
        "ingest_problem_span",
        "ingest_problem_location",
        "ingest_problem_session",
        "ingest_problem_harness",
        "ingest_problem_timestamp",
        "ingest_problem_stack",
    ];

    private readonly IStoreTransactions transactions;

    /// <summary>Creates the writer.</summary>
    /// <param name="transactions">Runs the writes.</param>
    public RecordWriter(IStoreTransactions transactions)
    {
        ArgumentNullException.ThrowIfNull(transactions);
        this.transactions = transactions;
    }

    /// <inheritdoc />
    public void WriteBatch(CollectedBatch batch) => WriteBatchCore(batch, replaceSource: false);

    /// <inheritdoc />
    public void ReplaceSource(CollectedBatch batch) => WriteBatchCore(batch, replaceSource: true);

    private void WriteBatchCore(CollectedBatch batch, bool replaceSource)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(batch.Source);
        ArgumentNullException.ThrowIfNull(batch.Sessions);
        ArgumentNullException.ThrowIfNull(batch.Records);
        ArgumentNullException.ThrowIfNull(batch.Problems);

        SqlBatch sqlBatch = new();

        HashSet<string> harnesses = new(StringComparer.Ordinal);
        AppendHarnessInsert(sqlBatch, harnesses, batch.Source.HarnessId);
        foreach (CollectedSession session in batch.Sessions)
        {
            ArgumentNullException.ThrowIfNull(session);
            AppendHarnessInsert(sqlBatch, harnesses, session.HarnessId);
        }

        foreach (CollectedRecord record in batch.Records)
        {
            ArgumentNullException.ThrowIfNull(record);
            AppendHarnessInsert(sqlBatch, harnesses, record.HarnessId);
        }

        if (replaceSource)
        {
            AppendSourceDelete(sqlBatch, SourceIdOf(batch.Source));
        }

        string sourceId = AppendSourceInsert(sqlBatch, batch.Source);

        HashSet<string> seenSessions = new(StringComparer.Ordinal);
        foreach (CollectedSession session in batch.Sessions)
        {
            if (!seenSessions.Add(session.SessionKey))
            {
                throw new DashValidationException(
                    StoreErrorCodes.ConstraintViolatedCode,
                    $"Duplicate session_id '{session.SessionKey}' in CollectedBatch.Sessions.");
            }

            AppendSessionUpsert(sqlBatch, session);
        }

        // The marker advance guards the same keys under its own table's name, so the records' keys are guarded first.
        foreach (string sessionKey in batch.Records.Select(static record => record.SessionKey).OfType<string>())
        {
            _ = SqlText.GuardedNonEmptyText("record_session_link", "session_key", sessionKey);
        }

        if (replaceSource)
        {
            // As DeleteSource: the cascade removes records of sessions this batch may not name.
            StoreWriteMarker.AppendWriteMarkerAdvance(sqlBatch, dirtyKeys: null);
        }
        else if (batch.Sessions.Count > 0 || batch.Records.Count > 0)
        {
            StoreWriteMarker.AppendWriteMarkerAdvance(sqlBatch, StoreWriteMarker.DirtySessionKeysOf(batch));
        }

        HashSet<string> seenRecords = new(StringComparer.Ordinal);
        foreach (CollectedRecord record in batch.Records)
        {
            if (!seenRecords.Add(record.RecordId))
            {
                throw new DashValidationException(
                    StoreErrorCodes.ConstraintViolatedCode,
                    $"Duplicate span_id '{record.RecordId}' in CollectedBatch.Records.");
            }

            AppendRecordInsert(sqlBatch, sourceId, record);
        }

        HashSet<string> seenProblems = new(StringComparer.Ordinal);
        foreach (CollectedProblem problem in batch.Problems)
        {
            ArgumentNullException.ThrowIfNull(problem);
            if (!seenProblems.Add(problem.ProblemKey))
            {
                throw new DashValidationException(
                    StoreErrorCodes.ConstraintViolatedCode,
                    $"Duplicate problem_key '{problem.ProblemKey}' in CollectedBatch.Problems.");
            }

            AppendProblemUpsert(sqlBatch, problem);
        }

        transactions.Execute(sqlBatch.ToStatements());
    }

    /// <inheritdoc />
    public void DeleteSource(string sourceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        string sourceIdValue = SqlText.GuardedText("source", "source_id", sourceId);
        SqlBatch batch = new();
        AppendSourceDelete(batch, sourceIdValue);

        // The cascade removes records of sessions this call does not know, so a source delete
        // always marks the range wildcard.
        StoreWriteMarker.AppendWriteMarkerAdvance(batch, dirtyKeys: null);
        transactions.Execute(batch.ToStatements());
    }

    /// <inheritdoc />
    public void ClearEstimatedRecordTokens(string harnessId, string sourceLocator, EstimatedRecordTokens estimated)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(harnessId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceLocator);
        if (estimated == EstimatedRecordTokens.None)
        {
            return;
        }

        string harness = SqlText.GuardedText("source", "harness_id", harnessId);
        string locator = SqlText.GuardedText("source", "locator", sourceLocator);
        SqlBatch batch = new();
        switch (estimated)
        {
            case EstimatedRecordTokens.AllRecordTokens:
                AppendSourceSpanTokenDelete(batch, "DELETE FROM record_token_count", harness, locator, excludeReportedTotal: false);
                AppendSourceSpanTokenDelete(batch, "DELETE FROM record_reported_total", harness, locator, excludeReportedTotal: false);
                break;
            case EstimatedRecordTokens.RecordsWithoutReportedTotal:
                AppendSourceSpanTokenDelete(batch, "DELETE FROM record_token_count", harness, locator, excludeReportedTotal: true);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(estimated), estimated, "Unsupported estimated token scope.");
        }

        transactions.Execute(batch.ToStatements());
    }

    private static void AppendSourceSpanTokenDelete(
        SqlBatch batch,
        string deleteClause,
        string harnessId,
        string sourceLocator,
        bool excludeReportedTotal)
    {
        string harnessParam = batch.Add(harnessId);
        string kindParam = batch.Add("file");
        string locatorParam = batch.Add(sourceLocator);
        string sourceSpans =
            "SELECT r.span_id FROM record r JOIN source s ON s.source_id = r.source_id " +
            $"WHERE s.harness_id = {harnessParam} AND s.source_kind = {kindParam} AND s.locator = {locatorParam}";
        string filter = excludeReportedTotal
            ? $" AND span_id NOT IN (SELECT span_id FROM record_reported_total)"
            : string.Empty;
        batch.Append($"{deleteClause} WHERE span_id IN ({sourceSpans}){filter};\n");
    }

    /// <inheritdoc />
    public void WriteProblem(CollectedProblem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);

        SqlBatch batch = new();
        AppendProblemUpsert(batch, problem);
        transactions.Execute(batch.ToStatements());
    }

    /// <inheritdoc />
    public void DeleteProblem(string problemKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(problemKey);
        string problemKeyParam = SqlText.GuardedText("ingest_problem", "problem_key", problemKey);
        SqlBatch batch = new();
        string problemKeyValue = batch.Add(problemKeyParam);
        batch.Append($"DELETE FROM ingest_problem WHERE problem_key = {problemKeyValue};\n");
        transactions.Execute(batch.ToStatements());
    }

    private static void AppendHarnessInsert(SqlBatch batch, HashSet<string> seenHarnesses, string harnessId)
    {
        string harnessValue = SqlText.GuardedText("harness", "harness_id", harnessId);
        if (seenHarnesses.Add(harnessId))
        {
            string harnessParam = batch.Add(harnessValue);
            batch.Append($"INSERT OR IGNORE INTO harness (harness_id) VALUES ({harnessParam});\n");
        }
    }

    /// <summary>
    /// Deletes one source and the records it owns, after handing each record another source still claims
    /// (<c>record_source_claim</c>) to that source, so a span shared with another transcript survives.
    /// </summary>
    private static void AppendSourceDelete(SqlBatch batch, string sourceId)
    {
        string updateSourceIdParam = batch.Add(sourceId);
        string otherClaim =
            $"FROM record_source_claim c WHERE c.span_id = record.span_id AND c.source_id <> {updateSourceIdParam}";
        batch.Append(
            $"UPDATE record SET source_id = (SELECT c.source_id {otherClaim} ORDER BY c.source_id LIMIT 1) " +
            $"WHERE source_id = {updateSourceIdParam} AND EXISTS (SELECT 1 {otherClaim});\n");
        string deleteSourceIdParam = batch.Add(sourceId);
        batch.Append($"DELETE FROM source WHERE source_id = {deleteSourceIdParam};\n");
    }

    private static string SourceIdOf(CollectedSource source)
    {
        string kindText = StoredVocabulary.FormatSourceKind(source.Kind);
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes($"{source.HarnessId}\0{kindText}\0{source.Locator}"));
        return $"src-{Convert.ToHexStringLower(digest)[..16]}";
    }

    private static string AppendSourceInsert(SqlBatch batch, CollectedSource source)
    {
        string kindText = StoredVocabulary.FormatSourceKind(source.Kind);
        string sourceId = SourceIdOf(source);
        string harnessValue = SqlText.GuardedText("source", "harness_id", source.HarnessId);
        string kindValue = SqlText.GuardedText("source", "source_kind", kindText);
        string locatorValue = SqlText.GuardedText("source", "locator", source.Locator);

        string sourceIdParam = batch.Add(sourceId);
        string harnessParam = batch.Add(harnessValue);
        string kindParam = batch.Add(kindValue);
        string locatorParam = batch.Add(locatorValue);

        batch.Append(
            $"INSERT OR IGNORE INTO source (source_id, harness_id, source_kind, locator) VALUES ({sourceIdParam}, {harnessParam}, {kindParam}, {locatorParam});\n");
        return sourceId;
    }

    private static void AppendSessionUpsert(SqlBatch batch, CollectedSession session)
    {
        string sessionId = SqlText.GuardedNonEmptyText("session", "session_id", session.SessionKey);
        string harnessId = SqlText.GuardedText("session", "harness_id", session.HarnessId);
        string nativeSessionId = SqlText.GuardedText("session", "native_session_id", session.NativeSessionId);

        string insertSessionIdParam = batch.Add(sessionId);
        string insertHarnessIdParam = batch.Add(harnessId);
        string insertNativeSessionIdParam = batch.Add(nativeSessionId);
        batch.Append(
            $"INSERT INTO session (session_id, harness_id, native_session_id) VALUES ({insertSessionIdParam}, {insertHarnessIdParam}, {insertNativeSessionIdParam}) ");
        batch.Append("ON CONFLICT(session_id) DO UPDATE SET harness_id = excluded.harness_id, native_session_id = excluded.native_session_id;\n");

        AppendSessionIdDelete(batch, "session_workspace", sessionId);
        AppendSessionIdDelete(batch, "session_repository", sessionId);
        AppendSessionIdDelete(batch, "session_branch", sessionId);
        AppendSessionIdDelete(batch, "session_title", sessionId);
        AppendSessionIdDelete(batch, "session_model_usage", sessionId);

        if (session.Workspace is not null)
        {
            SqlText.AppendOptionalTextChild(batch, "session_workspace", "session_id", sessionId, "working_directory", session.Workspace.WorkingDirectory);
            SqlText.AppendOptionalTextChild(batch, "session_repository", "session_id", sessionId, "repo_name", session.Workspace.Repository);
            SqlText.AppendOptionalTextChild(batch, "session_branch", "session_id", sessionId, "branch_name", session.Workspace.Branch);
        }

        SqlText.AppendOptionalTextChild(batch, "session_title", "session_id", sessionId, "title", session.Title);

        if (session.ReportedUsage is not null)
        {
            foreach (CollectedModelUsage usage in session.ReportedUsage)
            {
                ArgumentNullException.ThrowIfNull(usage);
                string modelValue = SqlText.GuardedText("session_model_usage", "model_id", usage.Model);
                string tokenClass = StoredVocabulary.FormatTokenClass(usage.TokenClass);
                string usageSessionIdParam = batch.Add(sessionId);
                string snapshotPositionParam = batch.Add(usage.SnapshotPosition);
                string modelParam = batch.Add(modelValue);
                string tokenClassParam = batch.Add(tokenClass);
                string countParam = batch.Add(usage.Count);
                batch.Append(
                    $"INSERT INTO session_model_usage (session_id, snapshot_position, model_id, token_class, token_count) VALUES ({usageSessionIdParam}, {snapshotPositionParam}, {modelParam}, {tokenClassParam}, {countParam});\n");
            }
        }
    }

    private static void AppendSessionIdDelete(SqlBatch batch, string tableName, string sessionId)
    {
        string sessionIdParam = batch.Add(sessionId);
        batch.Append($"DELETE FROM {tableName} WHERE session_id = {sessionIdParam};\n");
    }

    private static void AppendRecordInsert(SqlBatch batch, string sourceId, CollectedRecord record)
    {
        if (record.Signals is null)
        {
            throw new DashValidationException(StoreErrorCodes.ConstraintViolatedCode, "CollectedRecord.Signals cannot be null.");
        }

        string spanId = SqlText.GuardedText("record", "span_id", record.RecordId);
        string harnessId = SqlText.GuardedText("record", "harness_id", record.HarnessId);
        string op = StoredVocabulary.FormatRecordOp(record.Op);
        string kind = StoredVocabulary.FormatRecordKind(record.Kind);
        string name = SqlText.GuardedText("record", "name", record.Name);
        string started = StoredTimestamp.Format(record.StartedAt);
        string status = StoredVocabulary.FormatRecordStatus(record.Status);

        // One span can arrive from more than one source: a forked or resumed Claude Code transcript
        // copies its parent's lines, parent session id and message ids included, so both files map
        // to the same span id. The latest write owns the span; the delete cascades its child rows.
        // Each writer's claim is kept, so deleting the owner hands the span on (AppendSourceDelete).
        StoreWriteMarker.AppendPreviousOwnerDirty(batch, spanId);
        string deleteSpanParam = batch.Add(spanId);
        batch.Append($"DELETE FROM record WHERE span_id = {deleteSpanParam};\n");

        string claimSpanParam = batch.Add(spanId);
        string claimSourceParam = batch.Add(sourceId);
        batch.Append(
            $"INSERT OR IGNORE INTO record_source_claim (span_id, source_id) VALUES ({claimSpanParam}, {claimSourceParam});\n");

        string insertSpanParam = batch.Add(spanId);
        string insertSourceParam = batch.Add(sourceId);
        string insertHarnessParam = batch.Add(harnessId);
        string insertOpParam = batch.Add(op);
        string insertKindParam = batch.Add(kind);
        string insertNameParam = batch.Add(name);
        string insertStartedParam = batch.Add(started);
        string insertStatusParam = batch.Add(status);
        batch.Append(
            $"INSERT INTO record (span_id, source_id, harness_id, op, kind, name, started_at_utc, status) VALUES ({insertSpanParam}, {insertSourceParam}, {insertHarnessParam}, {insertOpParam}, {insertKindParam}, {insertNameParam}, {insertStartedParam}, {insertStatusParam});\n");

        SqlText.AppendOptionalNonEmptyTextChild(batch, "record_session_link", "span_id", spanId, "session_key", record.SessionKey);
        SqlText.AppendOptionalTextChild(batch, "record_parent", "span_id", spanId, "parent_span_id", record.ParentRecordId);
        SqlText.AppendOptionalTextChild(batch, "record_trace", "span_id", spanId, "trace_id", record.TraceId);
        SqlText.AppendOptionalTextChild(batch, "record_model", "span_id", spanId, "model_id", record.Model);
        SqlText.AppendOptionalTextChild(batch, "record_response_id", "span_id", spanId, "response_id", record.ResponseId);
        SqlText.AppendOptionalTextChild(batch, "record_request_id", "span_id", spanId, "request_id", record.RequestId);

        if (record.EndedAt.HasValue)
        {
            string ended = StoredTimestamp.Format(record.EndedAt.Value);
            string endedSpanParam = batch.Add(spanId);
            string endedParam = batch.Add(ended);
            batch.Append($"INSERT INTO record_end (span_id, ended_at_utc) VALUES ({endedSpanParam}, {endedParam});\n");
        }

        SqlText.AppendOptionalLongChild(batch, "record_reported_duration", "span_id", spanId, "duration_ms", record.ReportedDurationMs);

        if (record.Tokens is not null)
        {
            HashSet<TokenClass> seenTokenClasses = [];
            foreach (CollectedTokenCount tokenCount in record.Tokens)
            {
                ArgumentNullException.ThrowIfNull(tokenCount);
                if (!seenTokenClasses.Add(tokenCount.TokenClass))
                {
                    throw new DashValidationException(
                        StoreErrorCodes.ConstraintViolatedCode,
                        $"Duplicate token_class '{tokenCount.TokenClass}' on record '{record.RecordId}'.");
                }

                string tokenClass = StoredVocabulary.FormatTokenClass(tokenCount.TokenClass);
                string tokenSpanParam = batch.Add(spanId);
                string tokenClassParam = batch.Add(tokenClass);
                string countParam = batch.Add(tokenCount.Count);
                batch.Append(
                    $"INSERT INTO record_token_count (span_id, token_class, token_count) VALUES ({tokenSpanParam}, {tokenClassParam}, {countParam});\n");
            }
        }

        if (record.ReportedInputTokens.HasValue)
        {
            string inputSpanParam = batch.Add(spanId);
            string directionParam = batch.Add("input");
            string countParam = batch.Add(record.ReportedInputTokens.Value);
            batch.Append(
                $"INSERT INTO record_reported_total (span_id, direction, token_count) VALUES ({inputSpanParam}, {directionParam}, {countParam});\n");
        }

        if (record.ReportedOutputTokens.HasValue)
        {
            string outputSpanParam = batch.Add(spanId);
            string directionParam = batch.Add("output");
            string countParam = batch.Add(record.ReportedOutputTokens.Value);
            batch.Append(
                $"INSERT INTO record_reported_total (span_id, direction, token_count) VALUES ({outputSpanParam}, {directionParam}, {countParam});\n");
        }

        if (record.ReportedCost is not null)
        {
            double amount = SqlText.RequireFiniteReal("record_reported_cost", "amount", record.ReportedCost.Amount);
            string currencyValue = SqlText.GuardedText("record_reported_cost", "currency", record.ReportedCost.Currency);
            string costSpanParam = batch.Add(spanId);
            string amountParam = batch.Add(amount);
            string currencyParam = batch.Add(currencyValue);
            batch.Append(
                $"INSERT INTO record_reported_cost (span_id, amount, currency) VALUES ({costSpanParam}, {amountParam}, {currencyParam});\n");
        }

        if (record.SkillsInvoked is not null)
        {
            foreach (string skillName in record.SkillsInvoked)
            {
                string skillValue = SqlText.GuardedText("record_skill_invocation", "skill_name", skillName);
                string skillSpanParam = batch.Add(spanId);
                string skillParam = batch.Add(skillValue);
                batch.Append($"INSERT INTO record_skill_invocation (span_id, skill_name) VALUES ({skillSpanParam}, {skillParam});\n");
            }
        }

        if (record.SkillsListed is not null)
        {
            for (int position = 0; position < record.SkillsListed.Count; position++)
            {
                string skillValue = SqlText.GuardedText("record_skill_listing", "skill_name", record.SkillsListed[position]);
                string listingSpanParam = batch.Add(spanId);
                string positionParam = batch.Add(position);
                string skillParam = batch.Add(skillValue);
                batch.Append($"INSERT INTO record_skill_listing (span_id, position, skill_name) VALUES ({listingSpanParam}, {positionParam}, {skillParam});\n");
            }
        }

        SqlText.AppendOptionalTextChild(batch, "record_agent_instance", "span_id", spanId, "agent_instance_id", record.AgentInstanceId);
        SqlText.AppendOptionalTextChild(batch, "record_error", "span_id", spanId, "message", record.Signals.ErrorMessage);
        SqlText.AppendOptionalLongChild(batch, "record_edit_failure", "span_id", spanId, "failure_count", record.Signals.EditFailures);

        if (record.Signals.CorrectionRule is not null)
        {
            string ruleValue = SqlText.GuardedText("record_correction_rule", "correction_rule", record.Signals.CorrectionRule);
            string correctionSpanParam = batch.Add(spanId);
            batch.Append($"INSERT INTO record_correction (span_id) VALUES ({correctionSpanParam});\n");
            string ruleSpanParam = batch.Add(spanId);
            string ruleParam = batch.Add(ruleValue);
            batch.Append($"INSERT INTO record_correction_rule (span_id, correction_rule) VALUES ({ruleSpanParam}, {ruleParam});\n");
        }

        SqlText.AppendOptionalLongChild(
            batch,
            "record_declared_context_window",
            "span_id",
            spanId,
            "declared_context_window",
            record.Signals.DeclaredContextWindow);

        AppendRecordParts(batch, spanId, record);
        AppendRecordToolDefinitions(batch, spanId, record);
        AppendRecordToolCall(batch, spanId, record.Tool);
        AppendRecordAgentInvocation(batch, spanId, record.Agent);
    }

    private static void AppendRecordParts(SqlBatch batch, string spanId, CollectedRecord record) =>
        RecordContentSql.AppendContentParts(batch, spanId, record.Parts);

    private static void AppendRecordToolDefinitions(SqlBatch batch, string spanId, CollectedRecord record) =>
        RecordContentSql.AppendToolDefinitions(batch, spanId, record.ToolDefinitions);

    private static void AppendRecordToolCall(SqlBatch batch, string spanId, CollectedToolCall? tool)
    {
        if (tool is null)
        {
            return;
        }

        string callIdValue = SqlText.GuardedText("tool_call", "call_id", tool.CallId);
        string toolNameValue = SqlText.GuardedText("tool_call", "tool_name", tool.ToolName);
        string callSpanParam = batch.Add(spanId);
        string callIdParam = batch.Add(callIdValue);
        string callToolNameParam = batch.Add(toolNameValue);
        batch.Append($"INSERT INTO tool_call (span_id, call_id, tool_name) VALUES ({callSpanParam}, {callIdParam}, {callToolNameParam});\n");

        SqlText.RequireMatchedPair(
            tool.McpServerName is not null,
            tool.McpToolName is not null,
            "tool_call_mcp",
            "server_name",
            "server_tool_name");

        if (tool.McpServerName is not null && tool.McpToolName is not null)
        {
            string serverValue = SqlText.GuardedText("tool_call_mcp", "server_name", tool.McpServerName);
            string serverToolValue = SqlText.GuardedText("tool_call_mcp", "server_tool_name", tool.McpToolName);
            string mcpSpanParam = batch.Add(spanId);
            string serverParam = batch.Add(serverValue);
            string serverToolParam = batch.Add(serverToolValue);
            batch.Append(
                $"INSERT INTO tool_call_mcp (span_id, server_name, server_tool_name) VALUES ({mcpSpanParam}, {serverParam}, {serverToolParam});\n");
        }

        AppendToolContent(batch, spanId, tool.Input, "tool_call_input");
        AppendToolContent(batch, spanId, tool.Result, "tool_call_result");

        if (tool.Succeeded.HasValue)
        {
            string outcomeSpanParam = batch.Add(spanId);
            string succeededParam = batch.Add(tool.Succeeded.Value ? 1 : 0);
            batch.Append($"INSERT INTO tool_call_outcome (span_id, succeeded) VALUES ({outcomeSpanParam}, {succeededParam});\n");
        }

        if (tool.Error is not null)
        {
            string messageValue = SqlText.GuardedText("tool_call_error", "message", tool.Error.Message);
            string errorSpanParam = batch.Add(spanId);
            string messageParam = batch.Add(messageValue);
            batch.Append($"INSERT INTO tool_call_error (span_id, message) VALUES ({errorSpanParam}, {messageParam});\n");
            SqlText.AppendOptionalTextChild(batch, "tool_call_error_code", "span_id", spanId, "code", tool.Error.Code);
        }

        SqlText.AppendOptionalLongChild(batch, "tool_call_exit_code", "span_id", spanId, "exit_code", tool.ExitCode);
    }

    private static void AppendToolContent(
        SqlBatch batch,
        string spanId,
        CollectedToolContent? content,
        string tablePrefix)
    {
        if (content is null)
        {
            return;
        }

        string sizeSpanParam = batch.Add(spanId);
        string utf8Param = batch.Add(content.Utf8Bytes);
        string charactersParam = batch.Add(content.Characters);
        batch.Append(
            $"INSERT INTO {tablePrefix}_size (span_id, utf8_bytes, characters) VALUES ({sizeSpanParam}, {utf8Param}, {charactersParam});\n");

        if (string.Equals(tablePrefix, "tool_call_input", StringComparison.Ordinal))
        {
            SqlText.AppendOptionalTextChild(batch, "tool_call_input_fingerprint", "span_id", spanId, "sha256", content.Sha256Fingerprint);
        }

        SqlText.AppendOptionalTextChild(batch, $"{tablePrefix}_text", "span_id", spanId, "text", content.PlainText);
        SqlText.AppendOptionalLongChild(batch, $"{tablePrefix}_truncation", "span_id", spanId, "original_utf8_bytes", content.OriginalUtf8BytesWhenTruncated);
    }

    private static void AppendRecordAgentInvocation(SqlBatch batch, string spanId, CollectedAgentInvocation? agent)
    {
        if (agent is null)
        {
            return;
        }

        string agentNameValue = SqlText.GuardedText("agent_invocation", "agent_name", agent.AgentName);
        string agentSpanParam = batch.Add(spanId);
        string agentNameParam = batch.Add(agentNameValue);
        batch.Append($"INSERT INTO agent_invocation (span_id, agent_name) VALUES ({agentSpanParam}, {agentNameParam});\n");

        SqlText.AppendOptionalTextChild(batch, "agent_invocation_spawn", "span_id", spanId, "spawning_record_id", agent.SpawningCallId);

        if (agent.Succeeded.HasValue)
        {
            string outcomeSpanParam = batch.Add(spanId);
            string succeededParam = batch.Add(agent.Succeeded.Value ? 1 : 0);
            batch.Append(
                $"INSERT INTO agent_invocation_outcome (span_id, succeeded) VALUES ({outcomeSpanParam}, {succeededParam});\n");
        }

        SqlText.AppendOptionalTextChild(batch, "agent_invocation_error", "span_id", spanId, "message", agent.Error);
    }

    private static void AppendProblemUpsert(SqlBatch batch, CollectedProblem problem)
    {
        string problemKeyValue = SqlText.GuardedText("ingest_problem", "problem_key", problem.ProblemKey);
        string severityValue = SqlText.GuardedText("ingest_problem", "severity", problem.Severity);
        string codeValue = SqlText.GuardedText("ingest_problem", "code", problem.Code);
        string messageValue = SqlText.GuardedText("ingest_problem", "message", problem.Message);

        string upsertProblemKeyParam = batch.Add(problemKeyValue);
        string severityParam = batch.Add(severityValue);
        string codeParam = batch.Add(codeValue);
        string messageParam = batch.Add(messageValue);
        batch.Append(
            $"INSERT INTO ingest_problem (problem_key, severity, code, message) VALUES ({upsertProblemKeyParam}, {severityParam}, {codeParam}, {messageParam}) ");
        batch.Append("ON CONFLICT(problem_key) DO UPDATE SET severity = excluded.severity, code = excluded.code, message = excluded.message;\n");

        foreach (string childTable in ProblemChildTables)
        {
            string deleteProblemKeyParam = batch.Add(problemKeyValue);
            batch.Append(
                $"DELETE FROM {childTable} WHERE problem_id = (SELECT problem_id FROM ingest_problem WHERE problem_key = {deleteProblemKeyParam});\n");
        }

        AppendProblemOptionalChild(batch, problemKeyValue, "ingest_problem_span", "span_id", problem.SpanId);
        AppendProblemOptionalChild(batch, problemKeyValue, "ingest_problem_location", "location", problem.Location);
        AppendProblemOptionalChild(batch, problemKeyValue, "ingest_problem_session", "session_id", problem.SessionKey);
        AppendProblemOptionalChild(batch, problemKeyValue, "ingest_problem_harness", "harness_id", problem.HarnessId);
        AppendProblemOptionalChild(batch, problemKeyValue, "ingest_problem_timestamp", "timestamp_utc", problem.TimestampUtc);
        AppendProblemOptionalChild(batch, problemKeyValue, "ingest_problem_stack", "stack", problem.Stack);
    }

    private static void AppendProblemOptionalChild(
        SqlBatch batch,
        string problemKeyValue,
        string tableName,
        string columnName,
        string? value)
    {
        if (value is null)
        {
            return;
        }

        string valueText = SqlText.GuardedText(tableName, columnName, value);
        string valueParam = batch.Add(valueText);
        string problemKeyParam = batch.Add(problemKeyValue);
        batch.Append(
            $"INSERT INTO {tableName} (problem_id, {columnName}) SELECT problem_id, {valueParam} FROM ingest_problem WHERE problem_key = {problemKeyParam};\n");
    }
}
