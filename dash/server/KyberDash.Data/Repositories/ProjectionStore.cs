using System.Globalization;
using System.Text;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Data.Repositories.TextSql;
using KyberDash.Domain;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories;

/// <summary>
/// Keeps the precomputed sessions, runs, executions, rollups, findings and predictions: every read of them and
/// every replacement.
/// </summary>
internal sealed class ProjectionStore : IProjectionStore, ISessionProjectionReads
{
    /// <summary>
    /// The projection header: every <c>session_projection</c> column and its five single-row
    /// satellites, with no child collection. The full projection read and the paged header reads
    /// select the same fifteen columns, so both parse one row shape.
    /// </summary>
    private const string SessionProjectionHeaderColumns =
        "sp.session_id, sp.label, sp.is_subagent, sp.span_count, " +
        "sp.started_at_utc, sp.ended_at_utc, " +
        "spp.parent_session_id, " +
        "spa.agent_name, " +
        "CASE WHEN spip.session_id IS NOT NULL THEN 1 ELSE 0 END, " +
        "scu.reason, " +
        "ssu.reason";

    /// <summary>The single-row satellites <see cref="SessionProjectionHeaderColumns"/> reads, joined on <c>sp.session_id</c>.</summary>
    private const string SessionProjectionHeaderJoins =
        "LEFT JOIN session_projection_parent spp ON spp.session_id = sp.session_id " +
        "LEFT JOIN session_projection_agent spa ON spa.session_id = sp.session_id " +
        "LEFT JOIN session_projection_included_in_parent spip ON spip.session_id = sp.session_id " +
        "LEFT JOIN session_context_unmeasurable scu ON scu.session_id = sp.session_id " +
        "LEFT JOIN session_schema_unmeasurable ssu ON ssu.session_id = sp.session_id";

    /// <summary>
    /// The sessions still standing after the root rule's last round: exactly the sessions on a
    /// parent chain that loops back to itself. No acyclic session outlives as many rounds as the
    /// store has projections.
    /// </summary>
    private const string CyclicSessionSet =
        "(SELECT session_id FROM keep WHERE round = (SELECT COUNT(*) FROM session_projection) + 1)";

    private readonly IStoreDatabase database;
    private readonly IStoreTransactions transactions;

    /// <summary>Creates the store.</summary>
    /// <param name="database">Database the reads run against.</param>
    /// <param name="transactions">Runs the writes.</param>
    public ProjectionStore(
        IStoreDatabase database,
        IStoreTransactions transactions)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(transactions);
        this.database = database;
        this.transactions = transactions;
    }

    public void ReplaceSessionProjection(StoredSessionProjection projection)
    {
        ArgumentNullException.ThrowIfNull(projection);
        ReplaceSessionProjections([projection]);
    }

    /// <inheritdoc />
    public void ReplaceSessionProjections(IEnumerable<StoredSessionProjection> projections)
    {
        ArgumentNullException.ThrowIfNull(projections);

        SqlBatch batch = new();
        HashSet<string> seenSessions = new(StringComparer.Ordinal);
        foreach (StoredSessionProjection projection in projections)
        {
            ArgumentNullException.ThrowIfNull(projection);
            if (!seenSessions.Add(projection.SessionId))
            {
                throw new DashValidationException(
                    StoreErrorCodes.ConstraintViolatedCode,
                    $"Duplicate session_id '{projection.SessionId}' in ReplaceSessionProjections.");
            }

            ProjectionWriteSql.AppendSessionProjectionReplace(batch, projection);
        }

        transactions.Execute(batch.ToStatements());
    }

    /// <inheritdoc />
    public void DeleteSessionProjection(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        string sessionIdValue = SqlText.GuardedText("session_projection", "session_id", sessionId);
        SqlBatch batch = new();
        string sessionIdParam = batch.Add(sessionIdValue);
        batch.Append($"DELETE FROM session_projection WHERE session_id = {sessionIdParam};\n");
        transactions.Execute(batch.ToStatements());
    }

    public void ReplaceSessionTurns(string sessionId, IEnumerable<StoredSessionTurn> turns)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(turns);
        string sessionIdValue = SqlText.GuardedText("session_turn", "session_id", sessionId);

        SqlBatch batch = new();
        string deleteSessionIdParam = batch.Add(sessionIdValue);
        batch.Append($"DELETE FROM session_turn WHERE session_id = {deleteSessionIdParam};\n");

        foreach (StoredSessionTurn turn in turns)
        {
            ArgumentNullException.ThrowIfNull(turn);
            if (!string.Equals(turn.SessionId, sessionId, StringComparison.Ordinal))
            {
                throw new DashValidationException(
                    StoreErrorCodes.ConstraintViolatedCode,
                    $"StoredSessionTurn.SessionId '{turn.SessionId}' does not match '{sessionId}'.");
            }

            string spanIdValue = SqlText.GuardedText("session_turn", "span_id", turn.SpanId);
            string insertSessionIdParam = batch.Add(sessionIdValue);
            string insertSpanIdParam = batch.Add(spanIdValue);
            string positionParam = batch.Add(turn.Position);
            batch.Append(
                $"INSERT INTO session_turn (session_id, position, span_id) VALUES ({insertSessionIdParam}, {positionParam}, {insertSpanIdParam});\n");
        }

        transactions.Execute(batch.ToStatements());
    }

    public void ReplaceRuns(IEnumerable<StoredRun> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);

        SqlBatch batch = new();
        HashSet<string> seenRuns = new(StringComparer.Ordinal);
        foreach (StoredRun run in runs)
        {
            ArgumentNullException.ThrowIfNull(run);
            if (!seenRuns.Add(run.RunId))
            {
                throw new DashValidationException(
                    StoreErrorCodes.ConstraintViolatedCode,
                    $"Duplicate run_id '{run.RunId}' in ReplaceRuns.");
            }

            ProjectionWriteSql.AppendRunUpsert(batch, run);
        }

        transactions.Execute(batch.ToStatements());
    }

    /// <inheritdoc />
    public void DeleteRun(string runId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        string runIdValue = SqlText.GuardedText("run", "run_id", runId);
        SqlBatch batch = new();
        string runIdParam = batch.Add(runIdValue);
        batch.Append($"DELETE FROM run WHERE run_id = {runIdParam};\n");
        transactions.Execute(batch.ToStatements());
    }

    public void ReplaceExecutions(IEnumerable<StoredExecution> executions)
    {
        ArgumentNullException.ThrowIfNull(executions);

        List<StoredExecution> items = [];
        HashSet<string> seenExecutions = new(StringComparer.Ordinal);
        foreach (StoredExecution execution in executions)
        {
            ArgumentNullException.ThrowIfNull(execution);
            if (!seenExecutions.Add(execution.ExecutionId))
            {
                throw new DashValidationException(
                    StoreErrorCodes.ConstraintViolatedCode,
                    $"Duplicate execution_id '{execution.ExecutionId}' in ReplaceExecutions.");
            }

            items.Add(execution);
        }

        SqlBatch batch = new();

        foreach (StoredExecution execution in items)
        {
            string executionId = SqlText.GuardedText("execution", "execution_id", execution.ExecutionId);
            string runId = SqlText.GuardedText("execution", "run_id", execution.RunId);
            string harnessId = SqlText.GuardedText("execution", "harness_id", execution.HarnessId);

            string deleteExecutionIdParam = batch.Add(executionId);
            batch.Append($"DELETE FROM execution WHERE execution_id = {deleteExecutionIdParam};\n");

            string insertExecutionIdParam = batch.Add(executionId);
            string insertRunIdParam = batch.Add(runId);
            string insertHarnessIdParam = batch.Add(harnessId);
            string insertIsRootParam = batch.Add(execution.IsRoot ? 1 : 0);
            batch.Append(
                $"INSERT INTO execution (execution_id, run_id, harness_id, is_root) VALUES ({insertExecutionIdParam}, {insertRunIdParam}, {insertHarnessIdParam}, {insertIsRootParam});\n");
        }

        foreach (StoredExecution execution in items)
        {
            string executionId = SqlText.GuardedText("execution", "execution_id", execution.ExecutionId);
            SqlText.AppendOptionalTextChild(batch, "execution_session", "execution_id", executionId, "session_id", execution.SessionId);
            SqlText.AppendOptionalTextChild(batch, "execution_parent", "execution_id", executionId, "parent_execution_id", execution.ParentExecutionId);
            SqlText.AppendOptionalTextChild(batch, "execution_agent", "execution_id", executionId, "agent_name", execution.AgentName);

            SqlText.RequireMatchedPair(
                execution.StartedAtUtc is not null,
                execution.EndedAtUtc is not null,
                "execution_bounds",
                "started_at_utc",
                "ended_at_utc");

            if (execution.StartedAtUtc is not null && execution.EndedAtUtc is not null)
            {
                string started = SqlText.GuardedText("execution_bounds", "started_at_utc", execution.StartedAtUtc);
                string ended = SqlText.GuardedText("execution_bounds", "ended_at_utc", execution.EndedAtUtc);
                string boundsExecutionIdParam = batch.Add(executionId);
                string startedParam = batch.Add(started);
                string endedParam = batch.Add(ended);
                batch.Append(
                    $"INSERT INTO execution_bounds (execution_id, started_at_utc, ended_at_utc) VALUES ({boundsExecutionIdParam}, {startedParam}, {endedParam});\n");
            }
        }

        transactions.Execute(batch.ToStatements());
    }

    /// <inheritdoc />
    public void DeleteExecutionsForRuns(IReadOnlyCollection<string> runIds)
    {
        ArgumentNullException.ThrowIfNull(runIds);
        foreach (string runId in runIds)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(runId, nameof(runIds));
        }

        SqlBatch batch = new();
        foreach (string[] chunk in runIds.Distinct(StringComparer.Ordinal).Chunk(SqlText.MaxKeysPerStatement))
        {
            string markers = string.Join(", ", chunk.Select(runId => batch.Add(SqlText.GuardedText("execution", "run_id", runId))));
            batch.Append($"DELETE FROM execution WHERE run_id IN ({markers});\n");
        }

        transactions.Execute(batch.ToStatements());
    }

    public void ReplaceHarnessRollups(IEnumerable<StoredHarnessRollup> rollups)
    {
        ArgumentNullException.ThrowIfNull(rollups);

        SqlBatch batch = new();
        HashSet<string> seenHarnesses = new(StringComparer.Ordinal);
        foreach (StoredHarnessRollup rollup in rollups)
        {
            ArgumentNullException.ThrowIfNull(rollup);
            if (!seenHarnesses.Add(rollup.HarnessId))
            {
                throw new DashValidationException(
                    StoreErrorCodes.ConstraintViolatedCode,
                    $"Duplicate harness_id '{rollup.HarnessId}' in ReplaceHarnessRollups.");
            }

            ProjectionWriteSql.AppendHarnessRollupReplace(batch, rollup);
        }

        transactions.Execute(batch.ToStatements());
    }

    /// <inheritdoc />
    public void DeleteHarnessRollup(string harnessId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(harnessId);
        string harnessIdValue = SqlText.GuardedText("harness_rollup", "harness_id", harnessId);
        SqlBatch batch = new();
        string harnessIdParam = batch.Add(harnessIdValue);
        batch.Append($"DELETE FROM harness_rollup WHERE harness_id = {harnessIdParam};\n");
        transactions.Execute(batch.ToStatements());
    }

    public void ReplaceFindings(IEnumerable<StoredFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);

        SqlBatch batch = new();
        HashSet<string> seenFindings = new(StringComparer.Ordinal);
        foreach (StoredFinding finding in findings)
        {
            ArgumentNullException.ThrowIfNull(finding);
            if (!seenFindings.Add(finding.FindingId))
            {
                throw new DashValidationException(
                    StoreErrorCodes.ConstraintViolatedCode,
                    $"Duplicate finding_id '{finding.FindingId}' in ReplaceFindings.");
            }

            ProjectionWriteSql.AppendFindingReplace(batch, finding);
        }

        transactions.Execute(batch.ToStatements());
    }

    /// <inheritdoc />
    public void DeleteFindingsForSession(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        string sessionIdValue = SqlText.GuardedText("finding_session", "session_id", sessionId);
        SqlBatch batch = new();
        string sessionIdParam = batch.Add(sessionIdValue);
        batch.Append(
            $"DELETE FROM finding WHERE finding_id IN (SELECT finding_id FROM finding_session WHERE session_id = {sessionIdParam});\n");
        transactions.Execute(batch.ToStatements());
    }

    public void ReplacePrediction(StoredPrediction prediction)
    {
        ArgumentNullException.ThrowIfNull(prediction);

        SqlBatch batch = new();
        ProjectionWriteSql.AppendPredictionReplace(batch, prediction);
        transactions.Execute(batch.ToStatements());
    }

    /// <inheritdoc />
    public void DeletePrediction(string predictionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(predictionId);
        string predictionIdValue = SqlText.GuardedText("prediction", "prediction_id", predictionId);
        SqlBatch batch = new();
        string predictionIdParam = batch.Add(predictionIdValue);
        batch.Append($"DELETE FROM prediction WHERE prediction_id = {predictionIdParam};\n");
        transactions.Execute(batch.ToStatements());
    }

    /// <summary>
    /// Reads the eleven projection header columns <see cref="SessionProjectionHeaderColumns"/>
    /// selects, starting at <paramref name="startIndex"/>.
    /// </summary>
    /// <param name="reader">Reader positioned on a header row.</param>
    /// <param name="startIndex">Index of the session id column.</param>
    /// <returns>The projection header.</returns>
    private static StoredSessionHeader ReadSessionHeader(SqliteDataReader reader, int startIndex) => new(
        reader.GetString(startIndex),
        reader.GetString(startIndex + 1),
        reader.GetInt64(startIndex + 2) == 1L,
        reader.GetInt32(startIndex + 3),
        reader.GetString(startIndex + 4),
        reader.GetString(startIndex + 5),
        reader.IsDBNull(startIndex + 6) ? null : reader.GetString(startIndex + 6),
        reader.IsDBNull(startIndex + 7) ? null : reader.GetString(startIndex + 7),
        reader.GetInt64(startIndex + 8) == 1L,
        reader.IsDBNull(startIndex + 9) ? null : reader.GetString(startIndex + 9),
        reader.IsDBNull(startIndex + 10) ? null : reader.GetString(startIndex + 10));

    private IReadOnlyList<StoredSessionProjection> QuerySessionProjections(string? filterPredicate, Dictionary<string, object?> parameters)
    {
        string projWhere = filterPredicate is null ? string.Empty : $" WHERE {filterPredicate}";
        string subSelect = filterPredicate is null
            ? "SELECT session_id FROM session_projection"
            : $"SELECT sp.session_id FROM session_projection sp WHERE {filterPredicate}";
        string childWhere = filterPredicate is null ? string.Empty : $" WHERE session_id IN ({subSelect})";
        string childAliasedWhere = filterPredicate is null ? string.Empty : $" WHERE t.session_id IN ({subSelect})";

        List<StoredSessionHeader> projHeaders = [.. database.QueryRows<StoredSessionHeader>(
            "SELECT " + SessionProjectionHeaderColumns + " " +
            "FROM session_projection sp " + SessionProjectionHeaderJoins +
            $"{projWhere} ORDER BY sp.started_at_utc DESC, sp.rowid ASC",
            parameters,
            static reader => ReadSessionHeader(reader, 0))];

        Dictionary<string, List<string>> requestsBySess = new(StringComparer.Ordinal);
        foreach ((string SessionId, string RequestSpanId) row in database.QueryRows<(string SessionId, string RequestSpanId)>(
                     $"SELECT session_id, request_span_id FROM session_request{childWhere} ORDER BY session_id ASC, position ASC",
                     parameters,
                     static reader => (reader.GetString(0), reader.GetString(1))))
        {
            SqlText.GetOrCreateList(requestsBySess, row.SessionId).Add(row.RequestSpanId);
        }

        Dictionary<string, List<StoredSessionTurn>> turnsBySess = new(StringComparer.Ordinal);
        foreach ((string SessionId, int Position, string SpanId) row in database.QueryRows<(string SessionId, int Position, string SpanId)>(
                     $"SELECT session_id, position, span_id FROM session_turn{childWhere} ORDER BY session_id ASC, position ASC",
                     parameters,
                     static reader => (reader.GetString(0), reader.GetInt32(1), reader.GetString(2))))
        {
            SqlText.GetOrCreateList(turnsBySess, row.SessionId).Add(new StoredSessionTurn(row.SessionId, row.Position, row.SpanId));
        }

        Dictionary<string, RawContextHeader> ctxHeadersBySess = new(StringComparer.Ordinal);
        foreach ((string SessionId, RawContextHeader Header) row in database.QueryRows<(string SessionId, RawContextHeader Header)>(
                     $"SELECT session_id, context_limit, context_limit_source, residual_total, fresh_jump_factor, accumulation_rate FROM session_context{childWhere}",
                     parameters,
                     static reader => (
                         reader.GetString(reader.GetOrdinal("session_id")),
                         new RawContextHeader(
                             reader.GetInt64(reader.GetOrdinal("context_limit")),
                             reader.GetString(reader.GetOrdinal("context_limit_source")),
                             reader.GetInt64(reader.GetOrdinal("residual_total")),
                             reader.GetDouble(reader.GetOrdinal("fresh_jump_factor")),
                             reader.GetDouble(reader.GetOrdinal("accumulation_rate"))))))
        {
            ctxHeadersBySess[row.SessionId] = row.Header;
        }

        Dictionary<string, List<string>> obsBucketsBySess = new(StringComparer.Ordinal);
        foreach ((string SessionId, string Bucket) row in database.QueryRows<(string SessionId, string Bucket)>(
                     $"SELECT session_id, bucket FROM session_context_observed_part{childWhere} ORDER BY session_id ASC, rowid ASC",
                     parameters,
                     static reader => (reader.GetString(0), reader.GetString(1))))
        {
            SqlText.GetOrCreateList(obsBucketsBySess, row.SessionId).Add(row.Bucket);
        }

        Dictionary<string, List<StoredSessionContextDerivedCount>> derivedBySess = new(StringComparer.Ordinal);
        foreach ((string SessionId, StoredSessionContextDerivedCount Count) row in database.QueryRows<(string SessionId, StoredSessionContextDerivedCount Count)>(
                     $"SELECT session_id, counter, count FROM session_context_derived_count{childWhere} ORDER BY session_id ASC, rowid ASC",
                     parameters,
                     static reader => (
                         reader.GetString(reader.GetOrdinal("session_id")),
                         new StoredSessionContextDerivedCount(
                             reader.GetString(reader.GetOrdinal("counter")),
                             reader.GetInt64(reader.GetOrdinal("count"))))))
        {
            SqlText.GetOrCreateList(derivedBySess, row.SessionId).Add(row.Count);
        }

        Dictionary<string, List<int>> flaggedBySess = new(StringComparer.Ordinal);
        foreach ((string SessionId, int TurnIndex) row in database.QueryRows<(string SessionId, int TurnIndex)>(
                     $"SELECT session_id, turn_index FROM session_context_flagged_turn{childWhere} ORDER BY session_id ASC, turn_index ASC",
                     parameters,
                     static reader => (reader.GetString(0), reader.GetInt32(1))))
        {
            SqlText.GetOrCreateList(flaggedBySess, row.SessionId).Add(row.TurnIndex);
        }

        Dictionary<string, List<RawContextTurnHeader>> ctxTurnsBySess = new(StringComparer.Ordinal);
        string ctxTurnSql =
            "SELECT t.session_id, t.position, t.input_tokens, t.bucketed_tokens, t.residual_tokens, " +
            "t.residual_attribution, t.builtin_tool_definition_tokens, t.fresh_input, " +
            "h.headroom, h.pressure, a.rate, si.block_count, si.tokens, " +
            "fj.previous_fresh_input, fj.factor, nr.tokens AS non_resident_tokens " +
            "FROM session_context_turn t " +
            "LEFT JOIN session_context_turn_headroom h ON h.session_id = t.session_id AND h.position = t.position " +
            "LEFT JOIN session_context_turn_accumulation a ON a.session_id = t.session_id AND a.position = t.position " +
            "LEFT JOIN session_context_turn_stripped_instructions si ON si.session_id = t.session_id AND si.position = t.position " +
            "LEFT JOIN session_context_turn_fresh_jump fj ON fj.session_id = t.session_id AND fj.position = t.position " +
            "LEFT JOIN session_context_turn_non_resident nr ON nr.session_id = t.session_id AND nr.position = t.position" +
            $"{childAliasedWhere} ORDER BY t.session_id ASC, t.position ASC";
        foreach ((string SessionId, RawContextTurnHeader Header) row in database.QueryRows<(string SessionId, RawContextTurnHeader Header)>(
                     ctxTurnSql,
                     parameters,
                     static reader => (
                         reader.GetString(reader.GetOrdinal("session_id")),
                         new RawContextTurnHeader(
                             reader.GetInt32(reader.GetOrdinal("position")),
                             reader.GetInt64(reader.GetOrdinal("input_tokens")),
                             reader.GetInt64(reader.GetOrdinal("bucketed_tokens")),
                             reader.GetInt64(reader.GetOrdinal("residual_tokens")),
                             reader.GetString(reader.GetOrdinal("residual_attribution")),
                             reader.GetInt64(reader.GetOrdinal("builtin_tool_definition_tokens")),
                             reader.GetInt64(reader.GetOrdinal("fresh_input")),
                             SqlText.ReadNullableInt64(reader, "headroom"),
                             SqlText.ReadNullableDouble(reader, "pressure"),
                             SqlText.ReadNullableDouble(reader, "rate"),
                             SqlText.ReadNullableInt64(reader, "block_count"),
                             SqlText.ReadNullableInt64(reader, "tokens"),
                             SqlText.ReadNullableInt64(reader, "previous_fresh_input"),
                             SqlText.ReadNullableDouble(reader, "factor"),
                             SqlText.ReadNullableInt64(reader, "non_resident_tokens")))))
        {
            SqlText.GetOrCreateList(ctxTurnsBySess, row.SessionId).Add(row.Header);
        }

        Dictionary<(string SessionId, int Position), List<StoredTurnBucketTokens>> ctxBucketsByTurn = [];
        foreach ((string SessionId, int Position, StoredTurnBucketTokens Bucket) row in database.QueryRows<(string SessionId, int Position, StoredTurnBucketTokens Bucket)>(
                     $"SELECT session_id, position, bucket, tokens FROM session_context_turn_bucket{childWhere} ORDER BY session_id ASC, position ASC, rowid ASC",
                     parameters,
                     static reader => (
                         reader.GetString(reader.GetOrdinal("session_id")),
                         reader.GetInt32(reader.GetOrdinal("position")),
                         new StoredTurnBucketTokens(
                             reader.GetString(reader.GetOrdinal("bucket")),
                             reader.GetInt64(reader.GetOrdinal("tokens"))))))
        {
            SqlText.GetOrCreateList(ctxBucketsByTurn, (row.SessionId, row.Position)).Add(row.Bucket);
        }

        Dictionary<(string SessionId, int Position), List<StoredTurnServerDefinitionTokens>> ctxServersByTurn = [];
        foreach ((string SessionId, int Position, StoredTurnServerDefinitionTokens Server) row in database.QueryRows<(string SessionId, int Position, StoredTurnServerDefinitionTokens Server)>(
                     $"SELECT session_id, position, server, tokens FROM session_context_turn_server_definitions{childWhere} ORDER BY session_id ASC, position ASC, rowid ASC",
                     parameters,
                     static reader => (
                         reader.GetString(reader.GetOrdinal("session_id")),
                         reader.GetInt32(reader.GetOrdinal("position")),
                         new StoredTurnServerDefinitionTokens(
                             reader.GetString(reader.GetOrdinal("server")),
                             reader.GetInt64(reader.GetOrdinal("tokens"))))))
        {
            SqlText.GetOrCreateList(ctxServersByTurn, (row.SessionId, row.Position)).Add(row.Server);
        }

        Dictionary<(string SessionId, int Position), List<TokenizerLabel>> ctxTokenizersByTurn = [];
        foreach ((string SessionId, int Position, TokenizerLabel Label) row in database.QueryRows<(string SessionId, int Position, TokenizerLabel Label)>(
                     $"SELECT session_id, position, tokenizer, is_model_own FROM session_context_turn_tokenizer{childWhere} ORDER BY session_id ASC, position ASC, tokenizer ASC",
                     parameters,
                     static reader => (
                         reader.GetString(reader.GetOrdinal("session_id")),
                         reader.GetInt32(reader.GetOrdinal("position")),
                         new TokenizerLabel(
                             reader.GetString(reader.GetOrdinal("tokenizer")),
                             reader.GetInt64(reader.GetOrdinal("is_model_own")) == 1L))))
        {
            SqlText.GetOrCreateList(ctxTokenizersByTurn, (row.SessionId, row.Position)).Add(row.Label);
        }

        Dictionary<string, (int InvocationCount, int TurnCount, long? Unused)> schemaHeadersBySess = new(StringComparer.Ordinal);
        foreach ((string SessionId, int InvocationCount, int TurnCount, long? Unused) row in database.QueryRows<(string SessionId, int InvocationCount, int TurnCount, long? Unused)>(
                     "SELECT t.session_id, t.invocation_count, t.turn_count, u.token_residencies " +
                     "FROM session_schema t " +
                     $"LEFT JOIN session_schema_unused u ON u.session_id = t.session_id{childAliasedWhere}",
                     parameters,
                     static reader => (
                         reader.GetString(reader.GetOrdinal("session_id")),
                         reader.GetInt32(reader.GetOrdinal("invocation_count")),
                         reader.GetInt32(reader.GetOrdinal("turn_count")),
                         SqlText.ReadNullableInt64(reader, "token_residencies"))))
        {
            schemaHeadersBySess[row.SessionId] = (row.InvocationCount, row.TurnCount, row.Unused);
        }

        Dictionary<string, List<StoredSchemaRankedTool>> rankedToolsBySess = new(StringComparer.Ordinal);
        foreach ((string SessionId, StoredSchemaRankedTool Tool) row in database.QueryRows<(string SessionId, StoredSchemaRankedTool Tool)>(
                     "SELECT t.session_id, t.position, t.tool_name, t.cost_tokens, t.invoked, s.server_name " +
                     "FROM session_schema_ranked_tool t " +
                     $"LEFT JOIN session_schema_ranked_tool_server s ON s.session_id = t.session_id AND s.position = t.position{childAliasedWhere} ORDER BY t.session_id ASC, t.position ASC",
                     parameters,
                     static reader => (
                         reader.GetString(reader.GetOrdinal("session_id")),
                         new StoredSchemaRankedTool(
                             reader.GetInt32(reader.GetOrdinal("position")),
                             reader.GetString(reader.GetOrdinal("tool_name")),
                             reader.GetInt64(reader.GetOrdinal("cost_tokens")),
                             reader.GetInt64(reader.GetOrdinal("invoked")) == 1L,
                             SqlText.ReadNullableString(reader, "server_name")))))
        {
            SqlText.GetOrCreateList(rankedToolsBySess, row.SessionId).Add(row.Tool);
        }

        Dictionary<string, List<StoredSchemaServerTokens>> schemaServersBySess = new(StringComparer.Ordinal);
        foreach ((string SessionId, StoredSchemaServerTokens Server) row in database.QueryRows<(string SessionId, StoredSchemaServerTokens Server)>(
                     $"SELECT session_id, server_name, tokens FROM session_schema_server{childWhere} ORDER BY session_id ASC, rowid ASC",
                     parameters,
                     static reader => (
                         reader.GetString(reader.GetOrdinal("session_id")),
                         new StoredSchemaServerTokens(
                             reader.GetString(reader.GetOrdinal("server_name")),
                             reader.GetInt64(reader.GetOrdinal("tokens"))))))
        {
            SqlText.GetOrCreateList(schemaServersBySess, row.SessionId).Add(row.Server);
        }

        Dictionary<string, List<string>> subagentsBySess = new(StringComparer.Ordinal);
        foreach ((string SessionId, string SpanId) row in database.QueryRows<(string SessionId, string SpanId)>(
                     $"SELECT session_id, span_id FROM session_timeline_subagent{childWhere} ORDER BY session_id ASC, rowid ASC",
                     parameters,
                     static reader => (reader.GetString(0), reader.GetString(1))))
        {
            SqlText.GetOrCreateList(subagentsBySess, row.SessionId).Add(row.SpanId);
        }

        Dictionary<string, List<string>> auxiliariesBySess = new(StringComparer.Ordinal);
        foreach ((string SessionId, string SpanId) row in database.QueryRows<(string SessionId, string SpanId)>(
                     $"SELECT session_id, span_id FROM session_timeline_auxiliary{childWhere} ORDER BY session_id ASC, rowid ASC",
                     parameters,
                     static reader => (reader.GetString(0), reader.GetString(1))))
        {
            SqlText.GetOrCreateList(auxiliariesBySess, row.SessionId).Add(row.SpanId);
        }

        SessionProjectionRowSets rows = new(
            requestsBySess,
            turnsBySess,
            ctxHeadersBySess,
            obsBucketsBySess,
            derivedBySess,
            flaggedBySess,
            ctxTurnsBySess,
            ctxBucketsByTurn,
            ctxServersByTurn,
            ctxTokenizersByTurn,
            schemaHeadersBySess,
            rankedToolsBySess,
            schemaServersBySess,
            subagentsBySess,
            auxiliariesBySess);
        return BuildSessionProjections(projHeaders, rows);
    }

    private static List<StoredSessionProjection> BuildSessionProjections(
        List<StoredSessionHeader> projHeaders,
        SessionProjectionRowSets rows)
    {
        List<StoredSessionProjection> projections = new(projHeaders.Count);
        foreach (StoredSessionHeader header in projHeaders)
        {
            StoredSessionContext? context = null;
            if (rows.CtxHeadersBySess.TryGetValue(header.SessionId, out RawContextHeader? ctxHeader))
            {
                List<RawContextTurnHeader> rawTurns = rows.CtxTurnsBySess.TryGetValue(header.SessionId, out List<RawContextTurnHeader>? ct)
                    ? ct
                    : [];
                List<StoredSessionContextTurn> ctxTurns = new(rawTurns.Count);
                foreach (RawContextTurnHeader rt in rawTurns)
                {
                    (string, int) turnKey = (header.SessionId, rt.Position);
                    // A turn with no label rows means its figures came only from harness-reported
                    // counts — the schema-29 rebuild leaves no unlabelled measured row — so it is
                    // shown as reported, never as not measured.
                    ctxTurns.Add(new StoredSessionContextTurn(
                        rt.Position,
                        rt.InputTokens,
                        rt.BucketedTokens,
                        rt.ResidualTokens,
                        rt.ResidualAttribution,
                        rt.BuiltinToolDefinitionTokens,
                        rt.FreshInput,
                        rows.CtxBucketsByTurn.TryGetValue(turnKey, out List<StoredTurnBucketTokens>? bkts) ? bkts : [],
                        rows.CtxServersByTurn.TryGetValue(turnKey, out List<StoredTurnServerDefinitionTokens>? srvs) ? srvs : [],
                        rt.Headroom,
                        rt.Pressure,
                        rt.AccumulationRate,
                        rt.StrippedBlockCount,
                        rt.StrippedTokens,
                        rt.PreviousFreshInput,
                        rt.FreshJumpFactor,
                        rt.NonResidentTokens)
                    {
                        Tokenizers = rows.CtxTokenizersByTurn.TryGetValue(turnKey, out List<TokenizerLabel>? labels) ? labels : [],
                    });
                }

                context = new StoredSessionContext(
                    ctxHeader.ContextLimit,
                    ctxHeader.ContextLimitSource,
                    ctxHeader.ResidualTotal,
                    ctxHeader.FreshJumpFactor,
                    ctxHeader.AccumulationRate,
                    rows.ObsBucketsBySess.TryGetValue(header.SessionId, out List<string>? obs) ? obs : [],
                    rows.DerivedBySess.TryGetValue(header.SessionId, out List<StoredSessionContextDerivedCount>? der) ? der : [],
                    rows.FlaggedBySess.TryGetValue(header.SessionId, out List<int>? flg) ? flg : [],
                    ctxTurns);
            }

            StoredSessionSchema? schema = null;
            if (rows.SchemaHeadersBySess.TryGetValue(header.SessionId, out (int InvocationCount, int TurnCount, long? Unused) schHeader))
            {
                schema = new StoredSessionSchema(
                    schHeader.InvocationCount,
                    schHeader.TurnCount,
                    rows.RankedToolsBySess.TryGetValue(header.SessionId, out List<StoredSchemaRankedTool>? rtList) ? rtList : [],
                    rows.SchemaServersBySess.TryGetValue(header.SessionId, out List<StoredSchemaServerTokens>? ssList) ? ssList : [],
                    schHeader.Unused);
            }

            IReadOnlyList<string>? timelineSubagents = rows.SubagentsBySess.TryGetValue(header.SessionId, out List<string>? subList) && subList.Count > 0
                ? subList
                : null;
            IReadOnlyList<string>? timelineAuxiliaries = rows.AuxiliariesBySess.TryGetValue(header.SessionId, out List<string>? auxList) && auxList.Count > 0
                ? auxList
                : null;

            projections.Add(new StoredSessionProjection(
                header.SessionId,
                header.Label,
                header.IsSubagent,
                header.SpanCount,
                header.StartedAtUtc,
                header.EndedAtUtc,
                header.ParentSessionId,
                header.AgentName,
                header.IncludedInParent,
                rows.RequestsBySess.TryGetValue(header.SessionId, out List<string>? reqList) ? reqList : [],
                rows.TurnsBySess.TryGetValue(header.SessionId, out List<StoredSessionTurn>? turnList) ? turnList : [],
                context,
                header.ContextUnmeasurableReason,
                schema,
                header.SchemaUnmeasurableReason,
                timelineSubagents,
                timelineAuxiliaries));
        }

        return projections;
    }

    private IReadOnlyList<StoredRun> QueryRuns(string? filterPredicate, Dictionary<string, object?> parameters)
    {
        string whereClause = filterPredicate is null ? string.Empty : $" WHERE {filterPredicate}";
        string sql =
            "SELECT r.run_id, r.harness_id, r.grouping_basis, r.grouping_rule, r.execution_count, " +
            "rl.label, rw.working_directory, rb.started_at_utc, rb.ended_at_utc " +
            "FROM run r " +
            "LEFT JOIN run_label rl ON rl.run_id = r.run_id " +
            "LEFT JOIN run_working_directory rw ON rw.run_id = r.run_id " +
            $"LEFT JOIN run_bounds rb ON rb.run_id = r.run_id{whereClause} ORDER BY r.rowid ASC";
        return database.QueryRows<StoredRun>(sql, parameters, static reader => new StoredRun(
            reader.GetString(reader.GetOrdinal("run_id")),
            reader.GetString(reader.GetOrdinal("harness_id")),
            reader.GetString(reader.GetOrdinal("grouping_basis")),
            reader.GetString(reader.GetOrdinal("grouping_rule")),
            reader.GetInt32(reader.GetOrdinal("execution_count")),
            SqlText.ReadNullableString(reader, "label"),
            SqlText.ReadNullableString(reader, "working_directory"),
            SqlText.ReadNullableString(reader, "started_at_utc"),
            SqlText.ReadNullableString(reader, "ended_at_utc")));
    }

    private IReadOnlyList<StoredExecution> QueryExecutions(string? filterPredicate, Dictionary<string, object?> parameters)
    {
        string whereClause = filterPredicate is null ? string.Empty : $" WHERE {filterPredicate}";
        string sql =
            "SELECT e.execution_id, e.run_id, e.harness_id, e.is_root, " +
            "es.session_id, ep.parent_execution_id, ea.agent_name, eb.started_at_utc, eb.ended_at_utc " +
            "FROM execution e " +
            "LEFT JOIN execution_session es ON es.execution_id = e.execution_id " +
            "LEFT JOIN execution_parent ep ON ep.execution_id = e.execution_id " +
            "LEFT JOIN execution_agent ea ON ea.execution_id = e.execution_id " +
            $"LEFT JOIN execution_bounds eb ON eb.execution_id = e.execution_id{whereClause} ORDER BY e.rowid ASC";
        return database.QueryRows<StoredExecution>(sql, parameters, static reader => new StoredExecution(
            reader.GetString(reader.GetOrdinal("execution_id")),
            reader.GetString(reader.GetOrdinal("run_id")),
            reader.GetString(reader.GetOrdinal("harness_id")),
            reader.GetInt64(reader.GetOrdinal("is_root")) == 1L,
            SqlText.ReadNullableString(reader, "session_id"),
            SqlText.ReadNullableString(reader, "parent_execution_id"),
            SqlText.ReadNullableString(reader, "agent_name"),
            SqlText.ReadNullableString(reader, "started_at_utc"),
            SqlText.ReadNullableString(reader, "ended_at_utc")));
    }

    private IReadOnlyList<StoredHarnessRollup> QueryHarnessRollups(string? filterPredicate, Dictionary<string, object?> parameters)
    {
        string whereClause = filterPredicate is null ? string.Empty : $" WHERE {filterPredicate}";
        List<(string HarnessId, int Sessions, int Runs, int Executions, int Unknown, int Total)> headers =
            [.. database.QueryRows<(string HarnessId, int Sessions, int Runs, int Executions, int Unknown, int Total)>(
                "SELECT harness_id, session_count, run_count, execution_count, unknown_window_sessions, window_sessions_total " +
                $"FROM harness_rollup{whereClause} ORDER BY harness_id ASC",
                parameters,
                static reader => (
                    reader.GetString(reader.GetOrdinal("harness_id")),
                    reader.GetInt32(reader.GetOrdinal("session_count")),
                    reader.GetInt32(reader.GetOrdinal("run_count")),
                    reader.GetInt32(reader.GetOrdinal("execution_count")),
                    reader.GetInt32(reader.GetOrdinal("unknown_window_sessions")),
                    reader.GetInt32(reader.GetOrdinal("window_sessions_total"))))];

        Dictionary<string, List<StoredHarnessRollupMetric>> metricsByHarness = new(StringComparer.Ordinal);
        foreach ((string HarnessId, StoredHarnessRollupMetric Metric) row in database.QueryRows<(string HarnessId, StoredHarnessRollupMetric Metric)>(
                     "SELECT harness_id, metric, value, basis " +
                     $"FROM harness_rollup_metric{whereClause} ORDER BY harness_id ASC, rowid ASC",
                     parameters,
                     static reader => (
                         reader.GetString(reader.GetOrdinal("harness_id")),
                         new StoredHarnessRollupMetric(
                             reader.GetString(reader.GetOrdinal("metric")),
                             reader.GetDouble(reader.GetOrdinal("value")),
                             reader.GetString(reader.GetOrdinal("basis"))))))
        {
            SqlText.GetOrCreateList(metricsByHarness, row.HarnessId).Add(row.Metric);
        }

        List<StoredHarnessRollup> rollups = new(headers.Count);
        foreach ((string harnessId, int sess, int runs, int execs, int unk, int tot) in headers)
        {
            rollups.Add(new StoredHarnessRollup(
                harnessId,
                sess,
                runs,
                execs,
                unk,
                tot,
                metricsByHarness.TryGetValue(harnessId, out List<StoredHarnessRollupMetric>? metrics) ? metrics : []));
        }

        return rollups;
    }

    private IReadOnlyList<StoredFinding> QueryFindings(string? filterPredicate, Dictionary<string, object?> parameters)
    {
        string whereClause = filterPredicate is null ? string.Empty : $" WHERE {filterPredicate}";
        string linkFilter = filterPredicate is null
            ? string.Empty
            : " WHERE fel.finding_id IN (SELECT f.finding_id FROM finding f LEFT JOIN finding_run fr ON fr.finding_id = f.finding_id LEFT JOIN finding_session fs ON fs.finding_id = f.finding_id WHERE " + filterPredicate + ")";

        string findSql =
            "SELECT f.finding_id, f.detector_id, f.title, f.mechanism, f.confidence, f.recommendation, " +
            "f.outcome_risk_caveat, f.rank_score, few.tokens, feb.lower, feb.upper, fr.run_id, fs.session_id, " +
            "fmc.measurement_class, fcb.confidence_basis, fww.text, fch.context_limit, fch.context_limit_source " +
            "FROM finding f " +
            "LEFT JOIN finding_estimated_waste few ON few.finding_id = f.finding_id " +
            "LEFT JOIN finding_error_bar feb ON feb.finding_id = f.finding_id " +
            "LEFT JOIN finding_run fr ON fr.finding_id = f.finding_id " +
            "LEFT JOIN finding_session fs ON fs.finding_id = f.finding_id " +
            "LEFT JOIN finding_measurement_class fmc ON fmc.finding_id = f.finding_id " +
            "LEFT JOIN finding_confidence_basis fcb ON fcb.finding_id = f.finding_id " +
            "LEFT JOIN finding_what_would_raise_it fww ON fww.finding_id = f.finding_id " +
            $"LEFT JOIN finding_compaction_hazard fch ON fch.finding_id = f.finding_id{whereClause} " +
            "ORDER BY f.rank_score DESC, f.rowid ASC";
        List<RawFindingHeader> headers = [.. database.QueryRows<RawFindingHeader>(
            findSql,
            parameters,
            static reader =>
            {
                double? lower = SqlText.ReadNullableDouble(reader, "lower");
                double? upper = SqlText.ReadNullableDouble(reader, "upper");
                FindingErrorBar? errorBar = lower.HasValue && upper.HasValue
                    ? new FindingErrorBar((long)lower.Value, (long)upper.Value)
                    : lower.HasValue || upper.HasValue
                        ? throw new StoredDataException("Partial finding_error_bar row returned.")
                        : null;

                long? hazardLimit = SqlText.ReadNullableInt64(reader, "context_limit");
                string? hazardSource = SqlText.ReadNullableString(reader, "context_limit_source");
                StoredCompactionHazard? hazard = hazardLimit.HasValue && hazardSource is not null
                    ? new StoredCompactionHazard(hazardLimit.Value, hazardSource)
                    : hazardLimit.HasValue || hazardSource is not null
                        ? throw new StoredDataException("Partial finding_compaction_hazard row returned.")
                        : null;

                return new RawFindingHeader(
                    reader.GetString(reader.GetOrdinal("finding_id")),
                    reader.GetString(reader.GetOrdinal("detector_id")),
                    reader.GetString(reader.GetOrdinal("title")),
                    reader.GetString(reader.GetOrdinal("mechanism")),
                    reader.GetString(reader.GetOrdinal("confidence")),
                    reader.GetString(reader.GetOrdinal("recommendation")),
                    reader.GetString(reader.GetOrdinal("outcome_risk_caveat")),
                    reader.GetDouble(reader.GetOrdinal("rank_score")),
                    SqlText.ReadNullableInt64(reader, "tokens"),
                    errorBar,
                    SqlText.ReadNullableString(reader, "run_id"),
                    SqlText.ReadNullableString(reader, "session_id"),
                    SqlText.ReadNullableString(reader, "measurement_class"),
                    SqlText.ReadNullableString(reader, "confidence_basis"),
                    SqlText.ReadNullableString(reader, "text"),
                    hazard);
            })];

        Dictionary<string, List<FindingEvidenceLink>> linksByFinding = new(StringComparer.Ordinal);
        foreach ((string FindingId, FindingEvidenceLink Link) row in database.QueryRows<(string FindingId, FindingEvidenceLink Link)>(
                     "SELECT fel.finding_id, fel.span_id, fel.turn_index, fel.description " +
                     $"FROM finding_evidence_link fel{linkFilter} ORDER BY fel.finding_id ASC, fel.position ASC",
                     parameters,
                     static reader => (
                         reader.GetString(reader.GetOrdinal("finding_id")),
                         new FindingEvidenceLink(
                             reader.GetString(reader.GetOrdinal("span_id")),
                             reader.GetInt32(reader.GetOrdinal("turn_index")),
                             reader.GetString(reader.GetOrdinal("description"))))))
        {
            SqlText.GetOrCreateList(linksByFinding, row.FindingId).Add(row.Link);
        }

        List<StoredFinding> findings = new(headers.Count);
        foreach (RawFindingHeader h in headers)
        {
            findings.Add(new StoredFinding(
                h.FindingId,
                h.DetectorId,
                h.Title,
                h.Mechanism,
                h.Confidence,
                h.Recommendation,
                h.OutcomeRiskCaveat,
                h.RankScore,
                linksByFinding.TryGetValue(h.FindingId, out List<FindingEvidenceLink>? links) ? links : [],
                h.EstimatedWasteTokens,
                h.ErrorBar,
                h.RunId,
                h.SessionId,
                h.MeasurementClass,
                h.ConfidenceBasis,
                h.WhatWouldRaiseIt,
                h.CompactionHazard));
        }

        return findings;
    }

    private IReadOnlyList<StoredPrediction> QueryPredictions(string? filterPredicate, Dictionary<string, object?> parameters)
    {
        string whereClause = filterPredicate is null ? string.Empty : $" WHERE {filterPredicate}";
        string sql =
            "SELECT p.prediction_id, p.finding_id, p.run_id, p.predicted_waste_tokens, p.confidence, " +
            "p.confidence_tier, p.created_at_utc, pc.comparison_run_id, pod.tokens, pcal.score " +
            "FROM prediction p " +
            "LEFT JOIN prediction_comparison pc ON pc.prediction_id = p.prediction_id " +
            "LEFT JOIN prediction_observed_delta pod ON pod.prediction_id = p.prediction_id " +
            $"LEFT JOIN prediction_calibration pcal ON pcal.prediction_id = p.prediction_id{whereClause} " +
            "ORDER BY p.rowid ASC";
        return database.QueryRows<StoredPrediction>(sql, parameters, static reader => new StoredPrediction(
            reader.GetString(reader.GetOrdinal("prediction_id")),
            reader.GetString(reader.GetOrdinal("finding_id")),
            reader.GetString(reader.GetOrdinal("run_id")),
            reader.GetInt64(reader.GetOrdinal("predicted_waste_tokens")),
            reader.GetDouble(reader.GetOrdinal("confidence")),
            reader.GetString(reader.GetOrdinal("confidence_tier")),
            reader.GetString(reader.GetOrdinal("created_at_utc")),
            SqlText.ReadNullableString(reader, "comparison_run_id"),
            SqlText.ReadNullableInt64(reader, "tokens"),
            SqlText.ReadNullableDouble(reader, "score")));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionProjection> ListSessionProjections(string? harnessId = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        if (harnessId is null)
        {
            return QuerySessionProjections(filterPredicate: null, parameters);
        }

        string marker = SqlText.Bind(parameters, harnessId);
        return QuerySessionProjections($"EXISTS (SELECT 1 FROM session s WHERE s.session_id = sp.session_id AND s.harness_id = {marker})", parameters);
    }

    /// <inheritdoc />
    public int CountSessionProjections() =>
        database.QueryRows(
            "SELECT COUNT(*) AS projection_count FROM session_projection",
            SqlText.NewParameters(),
            static reader => reader.GetInt32(reader.GetOrdinal("projection_count")))[0];

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionHeader> ListSessionHeaders() =>
        database.QueryRows(
            "SELECT " + SessionProjectionHeaderColumns + " FROM session_projection sp " + SessionProjectionHeaderJoins +
            " ORDER BY sp.started_at_utc DESC, sp.session_id ASC",
            SqlText.NewParameters(),
            static reader => ReadSessionHeader(reader, 0));

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionContextPeak> SessionContextPeaks(IReadOnlyCollection<string>? sessionIds = null) =>
        sessionIds is null
            ? QueryContextPeaks(string.Empty, SqlText.NewParameters())
            : [.. sessionIds.Distinct(StringComparer.Ordinal).Chunk(SqlText.MaxKeysPerStatement).SelectMany(keys =>
            {
                Dictionary<string, object?> parameters = SqlText.NewParameters();
                return QueryContextPeaks($" WHERE sc.session_id IN ({SqlText.SessionKeyListFilter(keys, parameters)})", parameters);
            })];

    // 9e999 reads as infinity, so the comparison keeps finite pressures only.
    private IReadOnlyList<StoredSessionContextPeak> QueryContextPeaks(string filter, Dictionary<string, object?> parameters) =>
        database.QueryRows(
            "SELECT sc.session_id, sc.context_limit_source, " +
            "EXISTS (SELECT 1 FROM session_context_derived_count dc WHERE dc.session_id = sc.session_id) AS has_derived, " +
            "(SELECT MAX(h.pressure) FROM session_context_turn_headroom h WHERE h.session_id = sc.session_id AND ABS(h.pressure) < 9e999) AS peak_pressure " +
            "FROM session_context sc" + filter,
            parameters,
            static reader => new StoredSessionContextPeak(
                reader.GetString(reader.GetOrdinal("session_id")),
                reader.GetString(reader.GetOrdinal("context_limit_source")),
                reader.GetInt64(reader.GetOrdinal("has_derived")) == 1L,
                SqlText.ReadNullableDouble(reader, "peak_pressure")));

    /// <inheritdoc />
    public SessionHeaderPageResult SessionHeaderPage(string? harnessId, string? search, int page, int limit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        StringBuilder sql = new();
        AppendSessionRootRule(sql, harnessId, parameters);
        sql.Append("page_set AS (SELECT sc.session_id, sp.started_at_utc FROM scope sc JOIN session_projection sp ON sp.session_id = sc.session_id WHERE (");
        sql.Append("sc.parent_session_id IS NULL OR sc.parent_session_id = '' OR NOT EXISTS (SELECT 1 FROM scope p WHERE p.session_id = sc.parent_session_id) OR sc.session_id IN ");
        sql.Append(CyclicSessionSet);
        sql.Append(')');
        if (!string.IsNullOrEmpty(search))
        {
            // The search text is bound as one parameter, so a quote in it is data, and the ESCAPE
            // clause makes a %, _ or backslash in it match itself.
            string pattern = SqlText.Bind(parameters, "%" + EscapeLikePattern(search) + "%");
            sql.Append(CultureInfo.InvariantCulture, $" AND (sp.label LIKE {pattern} ESCAPE '\\' OR sp.session_id LIKE {pattern} ESCAPE '\\')");
        }

        sql.Append(')');
        return ReadSessionHeaderPage(sql, "DESC", page, limit, parameters);
    }

    /// <inheritdoc />
    public SessionHeaderPageResult SessionChildHeaderPage(string parentSessionId, int page, int limit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parentSessionId);
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        StringBuilder sql = new();
        AppendSessionRootRule(sql, harnessId: null, parameters);
        sql.Append("page_set AS (SELECT sp.session_id, sp.started_at_utc FROM session_projection_parent spp JOIN session_projection sp ON sp.session_id = spp.session_id WHERE ");
        AppendSessionAttachPredicate(sql, $"spp.parent_session_id = {SqlText.Bind(parameters, parentSessionId)}");
        sql.Append(')');
        return ReadSessionHeaderPage(sql, "ASC", page, limit, parameters);
    }

    /// <inheritdoc />
    public IReadOnlyList<SessionChildPreviewEntry> SessionChildPreview(IReadOnlyCollection<string> parentSessionIds, int perParent)
    {
        ArgumentNullException.ThrowIfNull(parentSessionIds);
        ArgumentOutOfRangeException.ThrowIfLessThan(perParent, 1);
        string[] parents = [.. parentSessionIds.Distinct(StringComparer.Ordinal)];
        if (parents.Length == 0)
        {
            return [];
        }

        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        StringBuilder sql = new();
        AppendSessionRootRule(sql, harnessId: null, parameters);
        sql.Append("ranked AS (SELECT spp.parent_session_id, sp.session_id, sp.started_at_utc, ");
        sql.Append("row_number() OVER (PARTITION BY spp.parent_session_id ORDER BY sp.started_at_utc ASC, sp.session_id ASC) AS child_rank, ");
        sql.Append("COUNT(*) OVER (PARTITION BY spp.parent_session_id) AS child_total ");
        sql.Append("FROM session_projection_parent spp JOIN session_projection sp ON sp.session_id = spp.session_id WHERE ");
        AppendSessionAttachPredicate(sql, $"spp.parent_session_id IN ({SqlText.SessionKeyListFilter(parents, parameters)})");
        sql.Append(CultureInfo.InvariantCulture, $"), preview AS (SELECT * FROM ranked WHERE child_rank <= {SqlText.IntSql(perParent)}) ");
        sql.Append("SELECT r.parent_session_id, r.child_total, r.child_rank, r.session_id ");
        sql.Append("FROM preview r JOIN session_projection p ON p.session_id = r.parent_session_id ");
        sql.Append("ORDER BY p.started_at_utc DESC, r.parent_session_id ASC, r.child_rank ASC");

        IReadOnlyList<(string ParentSessionId, int TotalChildren, int ChildRank, string ChildSessionId)> rows =
            database.QueryRows<(string ParentSessionId, int TotalChildren, int ChildRank, string ChildSessionId)>(
                sql.ToString(),
                parameters,
                static reader => (
                    reader.GetString(reader.GetOrdinal("parent_session_id")),
                    reader.GetInt32(reader.GetOrdinal("child_total")),
                    reader.GetInt32(reader.GetOrdinal("child_rank")),
                    reader.GetString(reader.GetOrdinal("session_id"))));
        List<(string ParentSessionId, int TotalChildren, List<string> Children)> previews = [];
        foreach ((string parentSessionId, int totalChildren, int childRank, string childSessionId) in rows)
        {
            if (previews.Count == 0 || !string.Equals(previews[^1].ParentSessionId, parentSessionId, StringComparison.Ordinal))
            {
                previews.Add((parentSessionId, totalChildren, []));
            }

            // Rows arrive ranked 1, 2, … within a parent; a rank out of step means the order the
            // preview promises was not the order the store answered.
            if (childRank != previews[^1].Children.Count + 1 || totalChildren != previews[^1].TotalChildren)
            {
                throw new StoredDataException($"Session child preview rows arrived out of rank order for parent '{parentSessionId}'.");
            }

            previews[^1].Children.Add(childSessionId);
        }

        return [.. previews.Select(static preview => new SessionChildPreviewEntry(preview.ParentSessionId, preview.TotalChildren, preview.Children))];
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionHeader> SessionHeadersByKeys(IReadOnlyCollection<string> sessionIds)
    {
        ArgumentNullException.ThrowIfNull(sessionIds);
        return
        [
            .. sessionIds.Distinct(StringComparer.Ordinal)
                .Chunk(SqlText.MaxKeysPerStatement)
                .SelectMany(QuerySessionHeaders)
                .OrderByDescending(static header => header.StartedAtUtc, StringComparer.Ordinal)
                .ThenBy(static header => header.SessionId, StringComparer.Ordinal),
        ];
    }

    private IReadOnlyList<StoredSessionHeader> QuerySessionHeaders(string[] keys)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string sql =
            "SELECT " + SessionProjectionHeaderColumns + " " +
            "FROM session_projection sp " + SessionProjectionHeaderJoins + " " +
            $"WHERE sp.session_id IN ({SqlText.SessionKeyListFilter(keys, parameters)})";
        return database.QueryRows<StoredSessionHeader>(sql, parameters, static reader => ReadSessionHeader(reader, 0));
    }

    /// <summary>
    /// Appends the root rule's common table expressions, ending in a comma so the caller adds
    /// <c>page_set</c>, the set its page is cut from.
    /// </summary>
    /// <param name="sql">Script the expressions are appended to.</param>
    /// <param name="harnessId">Optional harness filter over the session rows, which also scopes the rule.</param>
    /// <remarks>
    /// <para>
    /// <c>scope</c> is every projected session in the harness scope, with its parent link.
    /// <c>keep</c> then drops, round by round, every session that no longer has a candidate child:
    /// a session stands at one round only when it is the parent of a session that stood at the round
    /// before. A session on an acyclic chain loses its last standing child within as many rounds as
    /// its longest descendant chain, which cannot exceed the store's projection count, so the round
    /// after that count holds exactly the sessions on a cycle — those whose parent chain loops
    /// back to them.
    /// </para>
    /// <para>
    /// Parent links are followed across the whole scope, not just the page being read, so a cycle
    /// is recognised even when its members fall on different pages.
    /// </para>
    /// </remarks>
    private static void AppendSessionRootRule(StringBuilder sql, string? harnessId, Dictionary<string, object?> parameters)
    {
        sql.Append("WITH RECURSIVE scope(session_id, parent_session_id) AS (SELECT sp.session_id, spp.parent_session_id FROM session_projection sp LEFT JOIN session_projection_parent spp ON spp.session_id = sp.session_id");
        if (harnessId is not null)
        {
            sql.Append(CultureInfo.InvariantCulture, $" WHERE EXISTS (SELECT 1 FROM session s WHERE s.session_id = sp.session_id AND s.harness_id = {SqlText.Bind(parameters, harnessId)})");
        }

        sql.Append("), keep(session_id, round) AS (SELECT session_id, 0 FROM scope UNION ALL SELECT spp.parent_session_id, k.round + 1 FROM keep k JOIN session_projection_parent spp ON spp.session_id = k.session_id WHERE spp.parent_session_id IN (SELECT session_id FROM scope) AND k.round < (SELECT COUNT(*) FROM session_projection) + 1), ");
    }

    /// <summary>
    /// Appends the condition under which the session in <c>sp</c> attaches to a parent: the parent
    /// is a projected session in the scope, and the session is not on a cycle, which attaching
    /// would complete.
    /// </summary>
    /// <param name="sql">Script the condition is appended to.</param>
    /// <param name="parentCondition">Predicate naming the parent, over alias <c>spp</c>.</param>
    private static void AppendSessionAttachPredicate(StringBuilder sql, string parentCondition)
    {
        sql.Append('(');
        sql.Append(parentCondition);
        sql.Append(" AND spp.parent_session_id IN (SELECT session_id FROM scope) AND sp.session_id NOT IN ");
        sql.Append(CyclicSessionSet);
        sql.Append(')');
    }

    /// <summary>
    /// Pages a header read whose common table expressions end in <c>page_set</c>. The total rides
    /// on every row the page returns, so one evaluation of the root rule answers a page that has
    /// rows; a page past the end returns none and asks for the count on its own.
    /// </summary>
    /// <param name="cte">The read's common table expressions, ending in <c>page_set</c>.</param>
    /// <param name="order"><c>ASC</c> for oldest start first, <c>DESC</c> for newest start first; session id breaks ties ascending.</param>
    /// <param name="page">One-based page number.</param>
    /// <param name="limit">Rows on a page.</param>
    /// <param name="parameters">Parameter values the read binds.</param>
    /// <returns>The page's headers and the size of <c>page_set</c>.</returns>
    private SessionHeaderPageResult ReadSessionHeaderPage(StringBuilder cte, string order, int page, int limit, Dictionary<string, object?> parameters)
    {
        long offset = ((long)page - 1) * limit;
        string limitMarker = SqlText.Bind(parameters, limit);
        string offsetMarker = SqlText.Bind(parameters, offset);
        string sql = cte +
                     "SELECT (SELECT COUNT(*) FROM page_set) AS page_total, " + SessionProjectionHeaderColumns + " " +
                     "FROM (SELECT session_id FROM page_set ORDER BY started_at_utc " + order + ", session_id ASC" +
                     $" LIMIT {limitMarker} OFFSET {offsetMarker}) page " +
                     "JOIN session_projection sp ON sp.session_id = page.session_id " + SessionProjectionHeaderJoins + " " +
                     "ORDER BY sp.started_at_utc " + order + ", sp.session_id ASC";

        IReadOnlyList<(StoredSessionHeader Header, int Total)> rows =
            database.QueryRows<(StoredSessionHeader Header, int Total)>(
                sql,
                parameters,
                static reader => (ReadSessionHeader(reader, 1), reader.GetInt32(reader.GetOrdinal("page_total"))));
        List<StoredSessionHeader> headers = [];
        int total = 0;
        foreach ((StoredSessionHeader header, int rowTotal) in rows)
        {
            headers.Add(header);
            total = rowTotal;
        }

        if (headers.Count == 0)
        {
            string countSql = cte + "SELECT COUNT(*) AS page_total FROM page_set";
            IReadOnlyList<int> countRows = database.QueryRows<int>(countSql, parameters, static reader => reader.GetInt32(reader.GetOrdinal("page_total")));
            if (countRows.Count != 1)
            {
                throw new StoredDataException($"Expected 1 count row for the session header page, got {countRows.Count.ToString(CultureInfo.InvariantCulture)}.");
            }

            total = countRows[0];
        }

        return new SessionHeaderPageResult(headers, total);
    }

    /// <summary>
    /// Escapes search text for a SQLite <c>LIKE</c> pattern read with <c>ESCAPE '\'</c>, so a
    /// <c>%</c>, <c>_</c> or backslash in the text matches itself.
    /// </summary>
    /// <param name="search">Search text as typed.</param>
    /// <returns>The text with its wildcard and escape characters escaped.</returns>
    private static string EscapeLikePattern(string search) => search
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("%", "\\%", StringComparison.Ordinal)
        .Replace("_", "\\_", StringComparison.Ordinal);

    /// <inheritdoc />
    public StoredRun? GetRun(string runId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        IReadOnlyList<StoredRun> runs = QueryRuns($"r.run_id = {SqlText.Bind(parameters, runId)}", parameters);
        return runs.Count == 0 ? null : runs[0];
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredRun> ListRuns(string? harnessId = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        return QueryRuns(harnessId is null ? null : $"r.harness_id = {SqlText.Bind(parameters, harnessId)}", parameters);
    }

    /// <inheritdoc />
    public StoredExecution? GetExecution(string executionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executionId);
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        IReadOnlyList<StoredExecution> executions = QueryExecutions($"e.execution_id = {SqlText.Bind(parameters, executionId)}", parameters);
        return executions.Count == 0 ? null : executions[0];
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredExecution> ListExecutionsForRun(string runId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        return QueryExecutions($"e.run_id = {SqlText.Bind(parameters, runId)}", parameters);
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredExecution> ListExecutions() =>
        QueryExecutions(filterPredicate: null, SqlText.NewParameters());

    /// <inheritdoc />
    public IReadOnlyList<StoredExecution> ListExecutionsForRuns(IReadOnlyList<string> runIds)
    {
        ArgumentNullException.ThrowIfNull(runIds);
        return [.. runIds.Distinct(StringComparer.Ordinal).Chunk(SqlText.MaxKeysPerStatement).SelectMany(ids =>
        {
            Dictionary<string, object?> parameters = SqlText.NewParameters();
            return QueryExecutions($"e.run_id IN ({SqlText.SessionKeyListFilter(ids, parameters)})", parameters);
        })];
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredExecution> ListExecutionsForSessions(IReadOnlyCollection<string> sessionIds)
    {
        ArgumentNullException.ThrowIfNull(sessionIds);
        return [.. sessionIds.Distinct(StringComparer.Ordinal).Chunk(SqlText.MaxKeysPerStatement).SelectMany(ids =>
        {
            Dictionary<string, object?> parameters = SqlText.NewParameters();
            return QueryExecutions(
                "e.execution_id IN (SELECT execution_id FROM execution_session WHERE session_id IN " +
                $"({SqlText.SessionKeyListFilter(ids, parameters)}))",
                parameters);
        })];
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredExecution> ListExecutionsByHarness(string harnessId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(harnessId);
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        return QueryExecutions($"e.harness_id = {SqlText.Bind(parameters, harnessId)}", parameters);
    }

    /// <inheritdoc />
    public StoredHarnessRollup? GetHarnessRollup(string harnessId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(harnessId);
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        IReadOnlyList<StoredHarnessRollup> rollups = QueryHarnessRollups($"harness_id = {SqlText.Bind(parameters, harnessId)}", parameters);
        return rollups.Count == 0 ? null : rollups[0];
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredHarnessRollup> ListHarnessRollups() =>
        QueryHarnessRollups(filterPredicate: null, new Dictionary<string, object?>(StringComparer.Ordinal));

    /// <inheritdoc />
    public StoredFinding? GetFinding(string findingId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(findingId);
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        IReadOnlyList<StoredFinding> findings = QueryFindings($"f.finding_id = {SqlText.Bind(parameters, findingId)}", parameters);
        return findings.Count == 0 ? null : findings[0];
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredFinding> ListFindings(string? runId = null, string? sessionId = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        return QueryFindings(FindingFilter(runId, sessionId, parameters), parameters);
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredFindingKey> ListFindingKeys(string? runId = null, string? sessionId = null)
    {
        Dictionary<string, object?> parameters = SqlText.NewParameters();
        string? filter = FindingFilter(runId, sessionId, parameters);
        string whereClause = filter is null ? string.Empty : $" WHERE {filter}";
        return database.QueryRows(
            "SELECT f.finding_id, f.detector_id, f.rank_score, fr.run_id, fs.session_id FROM finding f " +
            "LEFT JOIN finding_run fr ON fr.finding_id = f.finding_id " +
            $"LEFT JOIN finding_session fs ON fs.finding_id = f.finding_id{whereClause} " +
            "ORDER BY f.rank_score DESC, f.rowid ASC",
            parameters,
            static reader => new StoredFindingKey(
                reader.GetString(reader.GetOrdinal("finding_id")),
                reader.GetString(reader.GetOrdinal("detector_id")),
                reader.GetDouble(reader.GetOrdinal("rank_score")),
                SqlText.ReadNullableString(reader, "run_id"),
                SqlText.ReadNullableString(reader, "session_id")));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredFinding> FindingsByIds(IReadOnlyCollection<string> findingIds)
    {
        ArgumentNullException.ThrowIfNull(findingIds);
        string[] ids = [.. findingIds.Distinct(StringComparer.Ordinal)];
        if (ids.Length == 0)
        {
            return [];
        }

        Dictionary<string, StoredFinding> findings = SqlText.MergeKeyChunks(ids, chunk =>
        {
            Dictionary<string, object?> parameters = SqlText.NewParameters();
            return QueryFindings($"f.finding_id IN ({SqlText.SessionKeyListFilter(chunk, parameters)})", parameters)
                .ToDictionary(static finding => finding.FindingId, StringComparer.Ordinal);
        });
        return [.. ids.Where(findings.ContainsKey).Select(id => findings[id])];
    }

    /// <inheritdoc />
    public int CountFindings() =>
        database.QueryRows(
            "SELECT COUNT(*) AS finding_count FROM finding",
            SqlText.NewParameters(),
            static reader => reader.GetInt32(reader.GetOrdinal("finding_count")))[0];

    private static string? FindingFilter(string? runId, string? sessionId, Dictionary<string, object?> parameters)
    {
        List<string> predicates = [];
        if (runId is not null)
        {
            predicates.Add($"fr.run_id = {SqlText.Bind(parameters, runId)}");
        }

        if (sessionId is not null)
        {
            predicates.Add($"fs.session_id = {SqlText.Bind(parameters, sessionId)}");
        }

        return predicates.Count > 0 ? string.Join(" AND ", predicates) : null;
    }

    /// <inheritdoc />
    public StoredPrediction? GetPrediction(string predictionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(predictionId);
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        IReadOnlyList<StoredPrediction> predictions = QueryPredictions($"p.prediction_id = {SqlText.Bind(parameters, predictionId)}", parameters);
        return predictions.Count == 0 ? null : predictions[0];
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredPrediction> ListPredictions(string? runId = null, string? findingId = null)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        List<string> predicates = [];
        if (runId is not null)
        {
            predicates.Add($"p.run_id = {SqlText.Bind(parameters, runId)}");
        }

        if (findingId is not null)
        {
            predicates.Add($"p.finding_id = {SqlText.Bind(parameters, findingId)}");
        }

        string? filter = predicates.Count > 0 ? string.Join(" AND ", predicates) : null;
        return QueryPredictions(filter, parameters);
    }

    /// <inheritdoc />
    public StoredSessionProjection? GetSessionProjection(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string marker = SqlText.Bind(parameters, sessionId);
        IReadOnlyList<StoredSessionProjection> projections = QuerySessionProjections($"sp.session_id = {marker}", parameters);
        return projections.Count == 0 ? null : projections[0];
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionTurn> GetSessionTurns(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
        string marker = SqlText.Bind(parameters, sessionId);
        string sql = $"SELECT session_id, position, span_id FROM session_turn WHERE session_id = {marker} ORDER BY position ASC";
        return database.QueryRows<StoredSessionTurn>(sql, parameters, static reader => new StoredSessionTurn(
            reader.GetString(reader.GetOrdinal("session_id")),
            reader.GetInt32(reader.GetOrdinal("position")),
            reader.GetString(reader.GetOrdinal("span_id"))));
    }

    private record RawContextHeader(
        long ContextLimit,
        string ContextLimitSource,
        long ResidualTotal,
        double FreshJumpFactor,
        double AccumulationRate);

    private record RawFindingHeader(
        string FindingId,
        string DetectorId,
        string Title,
        string Mechanism,
        string Confidence,
        string Recommendation,
        string OutcomeRiskCaveat,
        double RankScore,
        long? EstimatedWasteTokens,
        FindingErrorBar? ErrorBar,
        string? RunId,
        string? SessionId,
        string? MeasurementClass,
        string? ConfidenceBasis,
        string? WhatWouldRaiseIt,
        StoredCompactionHazard? CompactionHazard);

    private record RawContextTurnHeader(
        int Position,
        long InputTokens,
        long BucketedTokens,
        long ResidualTokens,
        string ResidualAttribution,
        long BuiltinToolDefinitionTokens,
        long FreshInput,
        long? Headroom,
        double? Pressure,
        double? AccumulationRate,
        long? StrippedBlockCount,
        long? StrippedTokens,
        long? PreviousFreshInput,
        double? FreshJumpFactor,
        long? NonResidentTokens);

    private sealed record SessionProjectionRowSets(
        Dictionary<string, List<string>> RequestsBySess,
        Dictionary<string, List<StoredSessionTurn>> TurnsBySess,
        Dictionary<string, RawContextHeader> CtxHeadersBySess,
        Dictionary<string, List<string>> ObsBucketsBySess,
        Dictionary<string, List<StoredSessionContextDerivedCount>> DerivedBySess,
        Dictionary<string, List<int>> FlaggedBySess,
        Dictionary<string, List<RawContextTurnHeader>> CtxTurnsBySess,
        Dictionary<(string SessionId, int Position), List<StoredTurnBucketTokens>> CtxBucketsByTurn,
        Dictionary<(string SessionId, int Position), List<StoredTurnServerDefinitionTokens>> CtxServersByTurn,
        Dictionary<(string SessionId, int Position), List<TokenizerLabel>> CtxTokenizersByTurn,
        Dictionary<string, (int InvocationCount, int TurnCount, long? Unused)> SchemaHeadersBySess,
        Dictionary<string, List<StoredSchemaRankedTool>> RankedToolsBySess,
        Dictionary<string, List<StoredSchemaServerTokens>> SchemaServersBySess,
        Dictionary<string, List<string>> SubagentsBySess,
        Dictionary<string, List<string>> AuxiliariesBySess);
}
