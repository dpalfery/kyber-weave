using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories.Statements;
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
        return BuildSessionListFigures(sessions, pricing);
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
        // stored ingest problems. No statement lists the store's sessions or projections.
        IReadOnlyList<CollectedSession> sessions = recordBatches.QuerySessionsByKeys(keys);
        if (sessions.Count == 0)
        {
            return [];
        }

        return BuildSessionListFigures(sessions, pricing);
    }

    /// <summary>
    /// Builds one sessions-list figure per session from the batched reads both figures passes
    /// share: content-free record scalars, the stored turns a session without a projection falls
    /// back to, and the stored ingest problems.
    /// </summary>
    /// <param name="sessions">Session rows to build figures for, with their workspace and usage.</param>
    /// <param name="pricing">Optional pricing lookup overriding default bundled rate tables.</param>
    /// <returns>One figure per session, in the order the sessions were read.</returns>
    private IReadOnlyList<SessionListFigure> BuildSessionListFigures(
        IReadOnlyList<CollectedSession> sessions,
        IModelPricingLookup? pricing)
    {
        List<string> sessionKeys = [.. sessions.Select(static s => s.SessionKey)];
        Dictionary<string, SessionListProjectionShape> shapesBySession = QuerySessionListProjectionShapes(sessionKeys);
        Dictionary<string, List<CollectedRecord>> recordsBySession = recordBatches.QueryListFigureRecordsBySession(sessionKeys);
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
    /// Reads what a session's list figure takes from its projection:
    /// whether the projection exists, its request span ids, and its turn entries. No context,
    /// schema or timeline row is read.
    /// </summary>
    /// <param name="sessionKeys">Sessions to read.</param>
    /// <returns>Each named session that has a projection, by session id.</returns>
    private Dictionary<string, SessionListProjectionShape> QuerySessionListProjectionShapes(IReadOnlyCollection<string> sessionKeys)
    {
        IReadOnlyList<string> projectedSessionIds = database.QueryRows(
            new ProjectedSessionIds { SessionKeys = sessionKeys },
            static reader => reader.GetString(reader.GetOrdinal("session_id")));

        Dictionary<string, List<string>> requestsBySession = new(StringComparer.Ordinal);
        foreach ((string sessionId, string requestSpanId) in database.QueryRows(
                     new ProjectedSessionRequests { SessionKeys = sessionKeys },
                     static reader => (
                         reader.GetString(reader.GetOrdinal("session_id")),
                         reader.GetString(reader.GetOrdinal("request_span_id")))))
        {
            SqlText.GetOrCreateList(requestsBySession, sessionId).Add(requestSpanId);
        }

        Dictionary<string, List<StoredSessionTurn>> turnsBySession = new(StringComparer.Ordinal);
        foreach (StoredSessionTurn turn in database.QueryRows(
                     new ProjectedSessionTurns { SessionKeys = sessionKeys },
                     static reader => new StoredSessionTurn(
                         reader.GetString(reader.GetOrdinal("session_id")),
                         reader.GetInt32(reader.GetOrdinal("position")),
                         reader.GetString(reader.GetOrdinal("span_id")))))
        {
            SqlText.GetOrCreateList(turnsBySession, turn.SessionId).Add(turn);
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
        // names included — the report counts offered and invoked tools), and their stored
        // turns. The report figures are projection-independent, so no projection, problem, or
        // skill read runs, and no statement lists the store's sessions or projections.
        IReadOnlyList<CollectedSession> sessions = recordBatches.QuerySessionsByKeys(keys);
        if (sessions.Count == 0)
        {
            return [];
        }

        List<string> pricedKeys = [.. sessions.Select(static s => s.SessionKey)];
        Dictionary<string, List<CollectedRecord>> recordsBySession = recordBatches.QueryReportFigureRecordsBySession(pricedKeys);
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
        if (SessionSpans.TurnAt(database, projections, sessionKey, turnIndex) is not (int position, string spanId))
        {
            return null;
        }

        CollectedRecord? record = sessionRecords.RecordContentFree(spanId);
        if (record is null)
        {
            return null;
        }

        string harnessId = sessionRecords.GetSession(sessionKey)?.HarnessId ?? record.HarnessId;
        return SessionFigureMath.BuildTurnSummary(record, position, harnessId, pricing, out _, out _);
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
