using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Domain;

namespace KyberDash.Data.Repositories;

/// <summary>
/// Reads the figures the session list, summary, report and turn views show. A read over many sessions issues a
/// fixed number of statements per batch of keys, however many sessions it covers.
/// </summary>
internal sealed class SessionFigureReader : ISessionFigureReader
{
    private readonly IStoreDatabase database;
    private readonly ISessionRecordReader sessionRecords;
    private readonly ISessionRecordBatches recordBatches;
    private readonly ISessionProjectionReads projections;
    private readonly IRecordDetailReader recordDetails;
    private readonly ISessionToolReader sessionTools;

    /// <summary>Creates the reader.</summary>
    /// <param name="database">Database the reads run against.</param>
    /// <param name="sessionRecords">Loads one session's records.</param>
    /// <param name="recordBatches">Loads what many sessions need at once.</param>
    /// <param name="projections">Reads the precomputed session rows.</param>
    /// <param name="recordDetails">Reads record details.</param>
    /// <param name="sessionTools">Reads tool and skill use.</param>
    public SessionFigureReader(
        IStoreDatabase database,
        ISessionRecordReader sessionRecords,
        ISessionRecordBatches recordBatches,
        ISessionProjectionReads projections,
        IRecordDetailReader recordDetails,
        ISessionToolReader sessionTools)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(sessionRecords);
        ArgumentNullException.ThrowIfNull(recordBatches);
        ArgumentNullException.ThrowIfNull(projections);
        ArgumentNullException.ThrowIfNull(recordDetails);
        ArgumentNullException.ThrowIfNull(sessionTools);
        this.database = database;
        this.sessionRecords = sessionRecords;
        this.recordBatches = recordBatches;
        this.projections = projections;
        this.recordDetails = recordDetails;
        this.sessionTools = sessionTools;
    }

    /// <inheritdoc />
    public IReadOnlyList<SessionListFigure> SessionListFigures(string? harnessId = null, IModelPricingLookup? pricing = null)
    {
        IReadOnlyList<CollectedSession> sessions = sessionRecords.Sessions(harnessId);
        if (sessions.Count == 0)
        {
            return [];
        }

        // One batch each for the sessions, the
        // content-free record scalars, the projections, the fallback turns of sessions without
        // a projection, and the stored ingest problems. The record batch reads no
        // content-bearing table, so a sessions list never materializes conversation text.
        Dictionary<string, SessionListProjectionShape> shapesBySession = new(StringComparer.Ordinal);
        foreach (StoredSessionProjection projection in projections.ListSessionProjections(harnessId))
        {
            shapesBySession.TryAdd(projection.SessionId, new SessionListProjectionShape(projection.RequestSpanIds.Count, projection.Turns));
        }

        return BuildSessionListFigures(sessions, shapesBySession, pricing);
    }

    /// <inheritdoc />
    public IReadOnlyList<SessionListFigure> SessionListFigures(IReadOnlyCollection<string> sessionKeys, IModelPricingLookup? pricing = null)
    {
        ArgumentNullException.ThrowIfNull(sessionKeys);
        string[] keys = [.. sessionKeys.Distinct(StringComparer.Ordinal)];
        if (keys.Length == 0)
        {
            return [];
        }

        // The same batches as the harness-scoped read, each bound to the named keys by its own
        // statement: the session rows, the content-free record scalars, what the figures take
        // from the projections, the fallback turns of sessions without a projection, and the
        // stored ingest problems. No statement lists the store's sessions or projections, and
        // each binds at most MaxKeysPerStatement keys.
        IReadOnlyList<CollectedSession> sessions = recordBatches.QuerySessionsByKeys(keys);
        if (sessions.Count == 0)
        {
            return [];
        }

        Dictionary<string, SessionListProjectionShape> shapes = SqlText.MergeKeyChunks(keys, chunk =>
        {
            Dictionary<string, object?> parameters = new(StringComparer.Ordinal);
            return QuerySessionListProjectionShapes(SqlText.SessionKeyListFilter(chunk, parameters), parameters);
        });
        return BuildSessionListFigures(sessions, shapes, pricing);
    }

    /// <summary>
    /// Builds one sessions-list figure per session from the batched reads both figures passes
    /// share: content-free record scalars, the stored turns a session without a projection falls
    /// back to, and the stored ingest problems.
    /// </summary>
    /// <param name="sessions">Session rows to build figures for, with their workspace and usage.</param>
    /// <param name="shapesBySession">What each projected session's figure takes from its projection, by session id.</param>
    /// <param name="pricing">Optional pricing lookup overriding default bundled rate tables.</param>
    /// <returns>One figure per session, in the order the sessions were read.</returns>
    private IReadOnlyList<SessionListFigure> BuildSessionListFigures(
        IReadOnlyList<CollectedSession> sessions,
        IReadOnlyDictionary<string, SessionListProjectionShape> shapesBySession,
        IModelPricingLookup? pricing)
    {
        List<string> sessionKeys = [.. sessions.Select(static s => s.SessionKey)];
        Dictionary<string, List<CollectedRecord>> recordsBySession = recordBatches.QueryContentFreeRecordsBySession(sessionKeys);
        List<string> missingProjectionKeys = [.. sessionKeys.Where(key => !shapesBySession.ContainsKey(key))];
        Dictionary<string, IReadOnlyList<StoredSessionTurn>> fallbackTurnsBySession = recordBatches.QuerySessionTurnsBySession(missingProjectionKeys);
        Dictionary<string, List<Problem>> problemsBySession = recordBatches.QuerySessionIngestProblemsBySession(sessionKeys);

        List<SessionListFigure> figures = new(sessions.Count);
        foreach (CollectedSession session in sessions)
        {
            IReadOnlyList<CollectedRecord> records = recordsBySession.TryGetValue(session.SessionKey, out List<CollectedRecord>? sessionRecords)
                ? sessionRecords
                : [];
            shapesBySession.TryGetValue(session.SessionKey, out SessionListProjectionShape? shape);
            IReadOnlyList<StoredSessionTurn> projectedTurns = shape?.Turns
                ?? (fallbackTurnsBySession.TryGetValue(session.SessionKey, out IReadOnlyList<StoredSessionTurn>? fallbackTurns) ? fallbackTurns : []);
            IReadOnlyList<Problem> storedProblems = problemsBySession.TryGetValue(session.SessionKey, out List<Problem>? stored) ? stored : [];
            figures.Add(SessionFigureMath.BuildSessionListFigure(session, records, shape?.RequestSpanCount, projectedTurns, storedProblems, pricing));
        }

        return figures;
    }

    /// <summary>
    /// Reads what a session's list figure takes from its projection, for the keyed figures pass:
    /// whether the projection exists, its request span ids, and its turn entries. No context,
    /// schema or timeline row is read.
    /// </summary>
    /// <param name="filter">The <c>IN (…)</c> list binding the session keys.</param>
    /// <param name="parameters">Parameter values the read binds.</param>
    /// <returns>Each named session that has a projection, by session id.</returns>
    private Dictionary<string, SessionListProjectionShape> QuerySessionListProjectionShapes(string filter, Dictionary<string, object?> parameters)
    {
        HashSet<string> projectedSessionIds = [];
        foreach (string sessionId in database.QueryRows<string>(
                     $"SELECT sp.session_id FROM session_projection sp WHERE sp.session_id IN ({filter})",
                     parameters,
                     static reader => reader.GetString(0)))
        {
            _ = projectedSessionIds.Add(sessionId);
        }

        Dictionary<string, List<string>> requestsBySession = new(StringComparer.Ordinal);
        foreach ((string SessionId, string RequestSpanId) row in database.QueryRows<(string SessionId, string RequestSpanId)>(
                     $"SELECT session_id, request_span_id FROM session_request WHERE session_id IN ({filter}) ORDER BY session_id ASC, position ASC",
                     parameters,
                     static reader => (reader.GetString(0), reader.GetString(1))))
        {
            SqlText.GetOrCreateList(requestsBySession, row.SessionId).Add(row.RequestSpanId);
        }

        Dictionary<string, List<StoredSessionTurn>> turnsBySession = new(StringComparer.Ordinal);
        foreach ((string SessionId, int Position, string SpanId) row in database.QueryRows<(string SessionId, int Position, string SpanId)>(
                     $"SELECT session_id, position, span_id FROM session_turn WHERE session_id IN ({filter}) ORDER BY session_id ASC, position ASC",
                     parameters,
                     static reader => (reader.GetString(0), reader.GetInt32(1), reader.GetString(2))))
        {
            SqlText.GetOrCreateList(turnsBySession, row.SessionId).Add(new StoredSessionTurn(row.SessionId, row.Position, row.SpanId));
        }

        Dictionary<string, SessionListProjectionShape> shapes = new(projectedSessionIds.Count, StringComparer.Ordinal);
        foreach (string sessionId in projectedSessionIds)
        {
            shapes[sessionId] = new SessionListProjectionShape(
                requestsBySession.TryGetValue(sessionId, out List<string>? requests) ? requests.Count : 0,
                turnsBySession.TryGetValue(sessionId, out List<StoredSessionTurn>? turns) ? turns : []);
        }

        return shapes;
    }

    /// <inheritdoc />
    public SessionSummaryFigure? SessionSummaryFigures(string sessionKey, IModelPricingLookup? pricing = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);

        CollectedSession? session = sessionRecords.GetSession(sessionKey);
        if (session is null)
        {
            return null;
        }

        SessionSummaryFigure summary = SessionFigureMath.BuildSessionFigures(
            session,
            sessionRecords.SessionRecordsContentFree(sessionKey),
            projections.GetSessionProjection(sessionKey),
            projections.GetSessionTurns(sessionKey),
            recordBatches.QuerySessionIngestProblems(sessionKey),
            pricing).Summary;
        return summary with
        {
            SkillInvocations = recordDetails.SkillsInvoked(sessionKey: sessionKey),
            SkillsListed = DistinctListingNames(sessionTools.SessionSkillListings(sessionKey)),
        };
    }

    /// <summary>
    /// Projects skill listing rows onto the distinct names in listing order, or <see langword="null"/>
    /// when the rows carry none — an unmeasured listing is absent, never an empty list.
    /// </summary>
    /// <param name="listings">The session's listing rows in listing order.</param>
    /// <returns>Distinct names in listing order, or <see langword="null"/> when the list is empty.</returns>
    private static List<string>? DistinctListingNames(IReadOnlyList<StoredSkillListing> listings)
    {
        if (listings.Count == 0)
        {
            return null;
        }

        List<string> names = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (StoredSkillListing listing in listings)
        {
            if (!string.IsNullOrWhiteSpace(listing.SkillName) && seen.Add(listing.SkillName))
            {
                names.Add(listing.SkillName);
            }
        }

        return names;
    }

    /// <inheritdoc />
    public IReadOnlyList<SessionReportFigure> SessionReportFigures(IReadOnlyCollection<string> sessionKeys, IModelPricingLookup? pricing = null)
    {
        ArgumentNullException.ThrowIfNull(sessionKeys);
        string[] keys = [.. sessionKeys.Distinct(StringComparer.Ordinal)];
        if (keys.Length == 0)
        {
            return [];
        }

        // One batch each for the named sessions, their content-free record scalars (tool
        // metadata included — the report prices offered and invoked tools), and their stored
        // turns. The report figures are projection-independent, so no projection, problem, or
        // skill read runs, and no statement lists the store's sessions or projections.
        IReadOnlyList<CollectedSession> sessions = recordBatches.QuerySessionsByKeys(keys);
        if (sessions.Count == 0)
        {
            return [];
        }

        List<string> pricedKeys = [.. sessions.Select(static s => s.SessionKey)];
        Dictionary<string, List<CollectedRecord>> recordsBySession = recordBatches.QueryContentFreeRecordsBySession(pricedKeys, includeToolMetadata: true);
        Dictionary<string, IReadOnlyList<StoredSessionTurn>> turnsBySession = recordBatches.QuerySessionTurnsBySession(pricedKeys);

        List<SessionReportFigure> figures = new(sessions.Count);
        foreach (CollectedSession session in sessions)
        {
            IReadOnlyList<CollectedRecord> records = recordsBySession.TryGetValue(session.SessionKey, out List<CollectedRecord>? sessionRecords)
                ? sessionRecords
                : [];
            IReadOnlyList<StoredSessionTurn> turns = turnsBySession.TryGetValue(session.SessionKey, out IReadOnlyList<StoredSessionTurn>? sessionTurns)
                ? sessionTurns
                : [];
            figures.Add(BuildSessionReportFigure(session, records, turns, pricing));
        }

        return figures;
    }

    /// <summary>
    /// Projects one session's report figures from the shared summary builder with the projection
    /// left unread: every field the report prices — the token totals, the tool names, and the two
    /// cost summaries — is computed from the content-free records and the stored turns alone, so
    /// the batched read answers exactly what <see cref="SessionSummaryFigures"/> answers for the
    /// session, byte for byte.
    /// </summary>
    private static SessionReportFigure BuildSessionReportFigure(
        CollectedSession session,
        IReadOnlyList<CollectedRecord> records,
        IReadOnlyList<StoredSessionTurn> projectedTurns,
        IModelPricingLookup? pricing)
    {
        SessionSummaryFigure summary = SessionFigureMath.BuildSessionFigures(session, records, null, projectedTurns, [], pricing).Summary;
        return new SessionReportFigure(summary);
    }

    /// <inheritdoc />
    public ReadTimeTurnSummary? TurnFigures(string sessionKey, int turnIndex, IModelPricingLookup? pricing = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        if (turnIndex < 0)
        {
            return null;
        }

        CollectedSession? session = sessionRecords.GetSession(sessionKey);
        IReadOnlyList<CollectedRecord> records = sessionRecords.SessionRecordsContentFree(sessionKey);
        if (session is null && records.Count == 0)
        {
            return null;
        }

        string harnessId = session is not null ? session.HarnessId : records[0].HarnessId;
        IReadOnlyList<ReadTimeTurnSummary> turns =
            SessionFigureMath.BuildContentFreeTurnSummaries(projections.GetSessionTurns(sessionKey), records, harnessId, pricing);
        return turnIndex < turns.Count ? turns[turnIndex] : null;
    }

    /// <inheritdoc />
    public SessionTurnFigureSet? SessionTurnFigures(string sessionKey, IModelPricingLookup? pricing = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);

        CollectedSession? session = sessionRecords.GetSession(sessionKey);
        IReadOnlyList<CollectedRecord> records = sessionRecords.SessionRecordsContentFree(sessionKey);
        if (session is null && records.Count == 0)
        {
            return null;
        }

        string harnessId = session is not null ? session.HarnessId : records[0].HarnessId;
        IReadOnlyList<StoredSessionTurn> projectedTurns = projections.GetSessionTurns(sessionKey);
        IReadOnlyList<ReadTimeTurnSummary> turns =
            SessionFigureMath.BuildContentFreeTurnSummaries(projectedTurns, records, harnessId, pricing);
        ReadTimeContextBucketSummary? firstContextBucket = null;
        ReadTimeContextBucketSummary? lastContextBucket = null;
        if (projections.GetSessionProjection(sessionKey)?.Context?.Turns is { Count: > 0 } contextTurns)
        {
            List<StoredSessionContextTurn> orderedContext = [.. contextTurns.OrderBy(static t => t.Position)];
            List<(int Position, CollectedRecord Record)> turnEntries =
                SessionFigureMath.ResolveTurnEntries(projectedTurns, records);
            firstContextBucket = SessionFigureMath.BuildContextBucketSummary(orderedContext[0], turnEntries);
            lastContextBucket = SessionFigureMath.BuildContextBucketSummary(orderedContext[^1], turnEntries);
        }

        return new SessionTurnFigureSet(turns, firstContextBucket, lastContextBucket);
    }

    /// <summary>
    /// What a session's list figure takes from its projection: the number of request spans, which
    /// a figure prefers over its record-derived request count, and the stored turn entries.
    /// </summary>
    private sealed record SessionListProjectionShape(
        int RequestSpanCount,
        IReadOnlyList<StoredSessionTurn> Turns);
}
