using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;
using KyberDash.Data.Repositories.Statements;
using KyberDash.Domain;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories;

/// <summary>
/// Keeps the precomputed sessions, runs, executions, rollups, findings and predictions: every read of them and
/// every replacement.
/// </summary>
internal sealed class ProjectionStore : IProjectionStore
{
    private readonly IStoreDatabase database;
    private readonly IStoreTransactions transactions;
    private readonly ISessionProjectionReads sessions;

    /// <summary>Creates the store.</summary>
    /// <param name="database">Database the reads run against.</param>
    /// <param name="transactions">Runs the writes.</param>
    /// <param name="sessions">Reads whole precomputed sessions.</param>
    public ProjectionStore(
        IStoreDatabase database,
        IStoreTransactions transactions,
        ISessionProjectionReads sessions)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(transactions);
        ArgumentNullException.ThrowIfNull(sessions);
        this.database = database;
        this.transactions = transactions;
        this.sessions = sessions;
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
        transactions.Execute(SessionReplaceStatements(projections));
    }

    private static List<IStoreStatement> SessionReplaceStatements(IEnumerable<StoredSessionProjection> projections)
    {
        List<IStoreStatement> statements = [];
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

            ProjectionWriteSql.AppendSessionProjectionReplace(statements, projection);
        }

        return statements;
    }

    /// <inheritdoc />
    public void DeleteSessionProjection(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        transactions.Execute([new DeleteSessionProjection { SessionId = sessionId }]);
    }

    public void ReplaceSessionTurns(string sessionId, IEnumerable<StoredSessionTurn> turns)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(turns);

        List<IStoreStatement> statements = [new DeleteSessionTurns { SessionId = sessionId }];
        ProjectionWriteSql.AppendSessionTurns(statements, sessionId, turns);
        transactions.Execute(statements);
    }

    public void ReplaceRuns(IEnumerable<StoredRun> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);

        List<IStoreStatement> statements = [];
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

            ProjectionWriteSql.AppendRunUpsert(statements, run);
        }

        transactions.Execute(statements);
    }

    /// <inheritdoc />
    public void DeleteRun(string runId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        transactions.Execute([new DeleteRun { RunId = runId }]);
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

        List<IStoreStatement> statements = [];

        foreach (StoredExecution execution in items)
        {
            ProjectionWriteSql.AppendExecutionReplace(statements, execution);
        }

        // The details go last, because a parent may come after its child.
        foreach (StoredExecution execution in items)
        {
            ProjectionWriteSql.AppendExecutionDetails(statements, execution);
        }

        transactions.Execute(statements);
    }

    /// <inheritdoc />
    public void DeleteExecutionsForRuns(IReadOnlyCollection<string> runIds)
    {
        ArgumentNullException.ThrowIfNull(runIds);
        foreach (string runId in runIds)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(runId, nameof(runIds));
            _ = StoreValue.Text("execution", "run_id", runId);
        }

        transactions.Execute([new DeleteExecutionsOfRuns { RunIds = runIds }]);
    }

    /// <inheritdoc />
    public void DeleteExecutions(IReadOnlyCollection<string> executionIds)
    {
        ArgumentNullException.ThrowIfNull(executionIds);
        foreach (string executionId in executionIds)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(executionId, nameof(executionIds));
            _ = StoreValue.Text("execution", "execution_id", executionId);
        }

        transactions.Execute([new DeleteExecutionsById { ExecutionIds = executionIds }]);
    }

    public void ReplaceHarnessRollups(IEnumerable<StoredHarnessRollup> rollups)
    {
        ArgumentNullException.ThrowIfNull(rollups);

        List<IStoreStatement> statements = [];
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

            ProjectionWriteSql.AppendHarnessRollupReplace(statements, rollup);
        }

        transactions.Execute(statements);
    }

    /// <inheritdoc />
    public void DeleteHarnessRollup(string harnessId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(harnessId);
        transactions.Execute([new DeleteHarnessRollup { HarnessId = harnessId }]);
    }

    public void ReplaceFindings(IEnumerable<StoredFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);

        transactions.Execute(FindingReplaceStatements(findings));
    }

    /// <inheritdoc />
    public void ReplaceSessionsWithFindings(IReadOnlyCollection<ProjectedSession> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        transactions.Execute(
        [
            .. SessionReplaceStatements(sessions.Select(static session => session.Projection)),
            .. sessions.Select(static session => new DeleteFindingsOfSession { SessionId = session.Projection.SessionId }),
            .. FindingReplaceStatements(sessions.SelectMany(static session => session.Findings)),
        ]);
    }

    private static List<IStoreStatement> FindingReplaceStatements(IEnumerable<StoredFinding> findings)
    {
        List<IStoreStatement> statements = [];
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

            ProjectionWriteSql.AppendFindingReplace(statements, finding);
        }

        return statements;
    }

    /// <inheritdoc />
    public void DeleteFindingsForSession(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        transactions.Execute([new DeleteFindingsOfSession { SessionId = sessionId }]);
    }

    public void ReplacePrediction(StoredPrediction prediction)
    {
        ArgumentNullException.ThrowIfNull(prediction);

        List<IStoreStatement> statements = [];
        ProjectionWriteSql.AppendPredictionReplace(statements, prediction);
        transactions.Execute(statements);
    }

    /// <inheritdoc />
    public void DeletePrediction(string predictionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(predictionId);
        transactions.Execute([new DeletePrediction { PredictionId = predictionId }]);
    }

    private static StoredRun ReadRun(SqliteDataReader reader) => new(
        reader.GetString(reader.GetOrdinal("run_id")),
        reader.GetString(reader.GetOrdinal("harness_id")),
        reader.GetString(reader.GetOrdinal("grouping_basis")),
        reader.GetString(reader.GetOrdinal("grouping_rule")),
        reader.GetInt32(reader.GetOrdinal("execution_count")),
        SqlText.ReadNullableString(reader, "label"),
        SqlText.ReadNullableString(reader, "working_directory"),
        SqlText.ReadNullableString(reader, "started_at_utc"),
        SqlText.ReadNullableString(reader, "ended_at_utc"));

    private static StoredExecution ReadExecution(SqliteDataReader reader) => new(
        reader.GetString(reader.GetOrdinal("execution_id")),
        reader.GetString(reader.GetOrdinal("run_id")),
        reader.GetString(reader.GetOrdinal("harness_id")),
        SqlText.ReadFlag(reader, "execution", "is_root"),
        SqlText.ReadNullableString(reader, "session_id"),
        SqlText.ReadNullableString(reader, "parent_execution_id"),
        SqlText.ReadNullableString(reader, "agent_name"),
        SqlText.ReadNullableString(reader, "started_at_utc"),
        SqlText.ReadNullableString(reader, "ended_at_utc"));

    private static StoredPrediction ReadPrediction(SqliteDataReader reader) => new(
        reader.GetString(reader.GetOrdinal("prediction_id")),
        reader.GetString(reader.GetOrdinal("finding_id")),
        reader.GetString(reader.GetOrdinal("run_id")),
        reader.GetInt64(reader.GetOrdinal("predicted_waste_tokens")),
        reader.GetDouble(reader.GetOrdinal("confidence")),
        reader.GetString(reader.GetOrdinal("confidence_tier")),
        reader.GetString(reader.GetOrdinal("created_at_utc")),
        SqlText.ReadNullableString(reader, "comparison_run_id"),
        SqlText.ReadNullableInt64(reader, "tokens"),
        SqlText.ReadNullableDouble(reader, "score"));

    private List<StoredHarnessRollup> QueryHarnessRollups(IStoreStatement statement)
    {
        IReadOnlyList<StoredHarnessRollup> totals = database.QueryRows(statement, static reader => new StoredHarnessRollup(
            reader.GetString(reader.GetOrdinal("harness_id")),
            reader.GetInt32(reader.GetOrdinal("session_count")),
            reader.GetInt32(reader.GetOrdinal("run_count")),
            reader.GetInt32(reader.GetOrdinal("execution_count")),
            reader.GetInt32(reader.GetOrdinal("unknown_window_sessions")),
            reader.GetInt32(reader.GetOrdinal("window_sessions_total")),
            Metrics: []));
        if (totals.Count == 0)
        {
            return [];
        }

        Dictionary<string, List<StoredHarnessRollupMetric>> metrics = SqlText.Group(database.QueryRows(
            new HarnessRollupMetrics { HarnessIds = [.. totals.Select(static rollup => rollup.HarnessId)] },
            static reader => (
                reader.GetString(reader.GetOrdinal("harness_id")),
                new StoredHarnessRollupMetric(
                    reader.GetString(reader.GetOrdinal("metric")),
                    reader.GetDouble(reader.GetOrdinal("value")),
                    reader.GetString(reader.GetOrdinal("basis"))))));
        return [.. totals.Select(rollup => rollup with { Metrics = metrics.GetValueOrDefault(rollup.HarnessId, []) })];
    }

    private static RawFindingHeader ReadFindingHeader(SqliteDataReader reader)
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
    }

    private List<StoredFinding> QueryFindings(IStoreStatement statement)
    {
        IReadOnlyList<RawFindingHeader> headers = database.QueryRows(statement, ReadFindingHeader);
        if (headers.Count == 0)
        {
            return [];
        }

        Dictionary<string, List<FindingEvidenceLink>> linksByFinding = SqlText.Group(database.QueryRows(
            new FindingEvidence { FindingIds = [.. headers.Select(static header => header.FindingId)] },
            static reader => (
                reader.GetString(reader.GetOrdinal("finding_id")),
                new FindingEvidenceLink(
                    reader.GetString(reader.GetOrdinal("span_id")),
                    reader.GetInt32(reader.GetOrdinal("turn_index")),
                    reader.GetString(reader.GetOrdinal("description"))))));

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

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionProjection> ListSessionProjections(string? harnessId = null) => sessions.ListSessionProjections(harnessId);

    /// <inheritdoc />
    public StoredSessionProjection? GetSessionProjection(string sessionId) => sessions.GetSessionProjection(sessionId);

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionTurn> GetSessionTurns(string sessionId) => sessions.GetSessionTurns(sessionId);

    /// <inheritdoc />
    public int CountSessionProjections() => database.QueryRows(new CountSessionProjections(), static reader => reader.GetInt32(reader.GetOrdinal("session_count")))[0];

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionHeader> ListSessionHeaders() =>
        database.QueryRows(new AllSessionHeaders(), SessionProjectionReader.ReadHeader);

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionContextPeak> SessionContextPeaks(IReadOnlyCollection<string>? sessionIds = null) =>
        sessionIds is { Count: 0 }
            ? []
            : database.QueryRows<StoredSessionContextPeak>(
                sessionIds is null ? new AllContextPeaks() : new ContextPeaksOfSessions { SessionKeys = sessionIds },
                static reader => new StoredSessionContextPeak(
                    reader.GetString(reader.GetOrdinal("session_id")),
                    reader.GetString(reader.GetOrdinal("context_limit_source")),
                    reader.GetInt64(reader.GetOrdinal("has_derived")) == 1L,
                    SqlText.ReadNullableDouble(reader, "peak_pressure")));

    /// <inheritdoc />
    public SessionHeaderPageResult SessionHeaderPage(string? harnessId, string? search, int page, int limit)
    {
        PageWindow window = new(page, limit);

        // The search text is one parameter, so a quote in it is data, and the escape character makes a %, _ or
        // backslash in it match itself.
        string? pattern = string.IsNullOrEmpty(search) ? null : "%" + EscapeLikePattern(search) + "%";
        return ReadSessionHeaderPage(
            new RootSessionPage { HarnessId = harnessId, LabelPattern = pattern, Page = window },
            new CountRootSessions { HarnessId = harnessId, LabelPattern = pattern });
    }

    /// <inheritdoc />
    public SessionHeaderPageResult SessionChildHeaderPage(string parentSessionId, int page, int limit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parentSessionId);
        return ReadSessionHeaderPage(
            new ChildSessionPage { ParentSessionId = parentSessionId, Page = new PageWindow(page, limit) },
            new CountChildSessions { ParentSessionId = parentSessionId });
    }

    /// <inheritdoc />
    public IReadOnlyList<SessionChildPreviewEntry> SessionChildPreview(IReadOnlyCollection<string> parentSessionIds, int perParent)
    {
        ArgumentNullException.ThrowIfNull(parentSessionIds);
        ArgumentOutOfRangeException.ThrowIfLessThan(perParent, 1);
        if (parentSessionIds.Count == 0)
        {
            return [];
        }

        IReadOnlyList<(string ParentSessionId, int TotalChildren, int ChildRank, string ChildSessionId)> rows =
            database.QueryRows<(string ParentSessionId, int TotalChildren, int ChildRank, string ChildSessionId)>(
                new ChildSessionPreview { ParentSessionIds = parentSessionIds, PerParent = perParent },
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
        return sessionIds.Count == 0
            ? []
            : database.QueryRows(new SessionHeadersByKey { SessionKeys = sessionIds }, SessionProjectionReader.ReadHeader);
    }

    /// <summary>
    /// Reads a page of headers. The total rides on every row the page returns, so one evaluation of the root rule
    /// answers a page that has rows; a page past the end returns none and asks for the count on its own.
    /// </summary>
    /// <param name="page">Reads the page.</param>
    /// <param name="count">Counts the sessions the page is cut from.</param>
    /// <returns>The page's headers, and the count.</returns>
    private SessionHeaderPageResult ReadSessionHeaderPage(IStoreStatement page, IStoreStatement count)
    {
        IReadOnlyList<(StoredSessionHeader Header, int Total)> rows = database.QueryRows(
            page,
            static reader => (SessionProjectionReader.ReadHeader(reader), reader.GetInt32(reader.GetOrdinal("page_total"))));
        return new SessionHeaderPageResult(
            [.. rows.Select(static row => row.Header)],
            rows.Count > 0 ? rows[0].Total : SectionTotal.Read(database, count));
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
        return database.QueryRows(new RunById { RunId = runId }, ReadRun) is [var found, ..] ? found : null;
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredRun> ListRuns(string? harnessId = null) =>
        database.QueryRows(harnessId is null ? new AllRuns() : new RunsOfHarness { HarnessId = harnessId }, ReadRun);

    /// <inheritdoc />
    public StoredExecution? GetExecution(string executionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executionId);
        return database.QueryRows(new ExecutionById { ExecutionId = executionId }, ReadExecution) is [var found, ..] ? found : null;
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredExecution> ListExecutionsForRun(string runId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        return ListExecutionsForRuns([runId]);
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredExecution> ListExecutions() => database.QueryRows(new AllExecutions(), ReadExecution);

    /// <inheritdoc />
    public IReadOnlyList<StoredExecution> ListExecutionsForRuns(IReadOnlyList<string> runIds)
    {
        ArgumentNullException.ThrowIfNull(runIds);
        return runIds.Count == 0 ? [] : database.QueryRows(new ExecutionsOfRuns { RunIds = runIds }, ReadExecution);
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredExecution> ListExecutionsForSessions(IReadOnlyCollection<string> sessionIds)
    {
        ArgumentNullException.ThrowIfNull(sessionIds);
        return sessionIds.Count == 0 ? [] : database.QueryRows(new ExecutionsOfSessions { SessionKeys = sessionIds }, ReadExecution);
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredExecution> ListExecutionsByHarness(string harnessId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(harnessId);
        return database.QueryRows(new ExecutionsOfHarness { HarnessId = harnessId }, ReadExecution);
    }

    /// <inheritdoc />
    public StoredHarnessRollup? GetHarnessRollup(string harnessId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(harnessId);
        return QueryHarnessRollups(new HarnessRollupById { HarnessId = harnessId }).FirstOrDefault();
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredHarnessRollup> ListHarnessRollups() => QueryHarnessRollups(new AllHarnessRollups());

    /// <inheritdoc />
    public StoredFinding? GetFinding(string findingId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(findingId);
        return QueryFindings(new FindingsById { FindingIds = [findingId] }).FirstOrDefault();
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredFinding> ListFindings(string? runId = null, string? sessionId = null) =>
        QueryFindings(FindingSql.FindingsFor(runId, sessionId));

    /// <inheritdoc />
    public IReadOnlyList<StoredFindingKey> ListFindingKeys(string? runId = null, string? sessionId = null) =>
        database.QueryRows(FindingSql.KeysFor(runId, sessionId), static reader => new StoredFindingKey(
            reader.GetString(reader.GetOrdinal("finding_id")),
            reader.GetString(reader.GetOrdinal("detector_id")),
            reader.GetDouble(reader.GetOrdinal("rank_score")),
            SqlText.ReadNullableString(reader, "run_id"),
            SqlText.ReadNullableString(reader, "session_id")));

    /// <inheritdoc />
    public IReadOnlyList<StoredFinding> FindingsByIds(IReadOnlyCollection<string> findingIds)
    {
        ArgumentNullException.ThrowIfNull(findingIds);
        string[] named = [.. findingIds.Where(static id => !string.IsNullOrEmpty(id)).Distinct(StringComparer.Ordinal)];
        if (named.Length == 0)
        {
            return [];
        }

        Dictionary<string, StoredFinding> findings = QueryFindings(new FindingsById { FindingIds = named })
            .ToDictionary(static finding => finding.FindingId, StringComparer.Ordinal);
        return [.. named.Where(findings.ContainsKey).Select(id => findings[id])];
    }

    /// <inheritdoc />
    public int CountFindings() => database.QueryRows(new CountFindings(), static reader => reader.GetInt32(reader.GetOrdinal("finding_count")))[0];

    /// <inheritdoc />
    public StoredPrediction? GetPrediction(string predictionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(predictionId);
        return database.QueryRows(new PredictionById { PredictionId = predictionId }, ReadPrediction) is [var found, ..] ? found : null;
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredPrediction> ListPredictions(string? runId = null, string? findingId = null) =>
        database.QueryRows(PredictionSql.PredictionsFor(runId, findingId), ReadPrediction);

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
}
