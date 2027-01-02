using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Domain;

namespace KyberDash.Data.Repositories;

/// <summary>Answers the whole read contract by passing each call to the reader that owns it.</summary>
internal sealed class RelationalStoreReader : IRelationalStoreReader
{
    private readonly IRecordDetailReader recordDetails;
    private readonly ISessionRecordReader sessionRecords;
    private readonly IStoredFieldsReader storedFields;
    private readonly ISessionSectionReader sessionSections;
    private readonly ISessionToolReader sessionTools;
    private readonly ISessionFigureReader sessionFigures;
    private readonly IModelUsageReader modelUsage;

    /// <summary>Creates the reader.</summary>
    /// <param name="recordDetails">Reads record details.</param>
    /// <param name="sessionRecords">Loads sessions and their records.</param>
    /// <param name="storedFields">Shows raw stored rows.</param>
    /// <param name="sessionSections">Reads one page of a session section.</param>
    /// <param name="sessionTools">Reads tool and skill use.</param>
    /// <param name="sessionFigures">Reads session figures.</param>
    /// <param name="modelUsage">Reads which models ran without a context size.</param>
    public RelationalStoreReader(
        IRecordDetailReader recordDetails,
        ISessionRecordReader sessionRecords,
        IStoredFieldsReader storedFields,
        ISessionSectionReader sessionSections,
        ISessionToolReader sessionTools,
        ISessionFigureReader sessionFigures,
        IModelUsageReader modelUsage)
    {
        ArgumentNullException.ThrowIfNull(recordDetails);
        ArgumentNullException.ThrowIfNull(sessionRecords);
        ArgumentNullException.ThrowIfNull(storedFields);
        ArgumentNullException.ThrowIfNull(sessionSections);
        ArgumentNullException.ThrowIfNull(sessionTools);
        ArgumentNullException.ThrowIfNull(sessionFigures);
        ArgumentNullException.ThrowIfNull(modelUsage);
        this.recordDetails = recordDetails;
        this.sessionRecords = sessionRecords;
        this.storedFields = storedFields;
        this.sessionSections = sessionSections;
        this.sessionTools = sessionTools;
        this.sessionFigures = sessionFigures;
        this.modelUsage = modelUsage;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Harnesses() =>
        recordDetails.Harnesses();

    /// <inheritdoc />
    public IReadOnlyList<StoredSource> Sources(string? harnessId = null) =>
        recordDetails.Sources(harnessId);

    /// <inheritdoc />
    public int CountRecords(string? harnessId = null) =>
        recordDetails.CountRecords(harnessId);

    /// <inheritdoc />
    public int CountSessions() =>
        recordDetails.CountSessions();

    /// <inheritdoc />
    public IReadOnlyList<StoredSourceCount> SourceRecordCounts() =>
        recordDetails.SourceRecordCounts();

    /// <inheritdoc />
    public IReadOnlyList<string> SessionKeysWithRecordSource(string harnessId, string sourceName, int limit) =>
        recordDetails.SessionKeysWithRecordSource(harnessId, sourceName, limit);

    /// <inheritdoc />
    public CollectedRecord? RecordContentFree(string spanId) =>
        sessionRecords.RecordContentFree(spanId);

    /// <inheritdoc />
    public string? SpanPromptText(string spanId) =>
        recordDetails.SpanPromptText(spanId);

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionAttribution> SessionAttributions() =>
        recordDetails.SessionAttributions();

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionAttribution> AttributionsOfSession(string sessionKey) =>
        recordDetails.AttributionsOfSession(sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> SessionRecordsForRebuild(string sessionKey) =>
        sessionRecords.SessionRecordsForRebuild(sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> AllSessionRecordsForMaintenance() =>
        sessionRecords.AllSessionRecordsForMaintenance();

    /// <inheritdoc />
    public IReadOnlyList<StoredTokenCount> TokenCounts(string? spanId = null, string? sessionKey = null) =>
        recordDetails.TokenCounts(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredReportedTotal> ReportedTotals(string? spanId = null, string? sessionKey = null) =>
        recordDetails.ReportedTotals(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredReportedCost> ReportedCosts(string? spanId = null, string? sessionKey = null) =>
        recordDetails.ReportedCosts(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredToolCall> ToolCalls(string? spanId = null, string? sessionKey = null) =>
        recordDetails.ToolCalls(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredContentPart> TurnContentParts(
        string sessionKey,
        int? turnIndex = null,
        string? spanId = null,
        string? part = null,
        int budget = 0,
        bool full = false) =>
        recordDetails.TurnContentParts(sessionKey, turnIndex, spanId, part, budget, full);

    /// <inheritdoc />
    public int TurnContentPartCount(
        string sessionKey,
        int? turnIndex = null,
        string? spanId = null,
        string? part = null) =>
        recordDetails.TurnContentPartCount(sessionKey, turnIndex, spanId, part);

    /// <inheritdoc />
    public IReadOnlyList<StoredToolDefinition> ToolDefinitions(string? spanId = null, string? sessionKey = null) =>
        recordDetails.ToolDefinitions(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredAgentInvocation> AgentInvocations(string? spanId = null, string? sessionKey = null) =>
        recordDetails.AgentInvocations(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<StoredRecordSignals> RecordSignals(string? spanId = null, string? sessionKey = null) =>
        recordDetails.RecordSignals(spanId, sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<CollectedSession> Sessions(string? harnessId = null) =>
        sessionRecords.Sessions(harnessId);

    /// <inheritdoc />
    public IReadOnlyList<StoredSessionModelUsage> SessionModelUsages(string? sessionKey = null) =>
        sessionRecords.SessionModelUsages(sessionKey);

    /// <inheritdoc />
    public StoredFieldsInventoryView StoredFieldsInventory(string sessionKey) =>
        storedFields.StoredFieldsInventory(sessionKey);

    /// <inheritdoc />
    public StoredTableRows? StoredFieldsRows(string sessionKey, string table, int page, int limit) =>
        storedFields.StoredFieldsRows(sessionKey, table, page, limit);

    /// <inheritdoc />
    public IReadOnlyList<SessionListFigure> SessionListFigures(string? harnessId = null, IModelPricingLookup? pricing = null) =>
        sessionFigures.SessionListFigures(harnessId, pricing);

    /// <inheritdoc />
    public IReadOnlyList<SessionListFigure> SessionListFigures(IReadOnlyCollection<string> sessionKeys, IModelPricingLookup? pricing = null) =>
        sessionFigures.SessionListFigures(sessionKeys, pricing);

    /// <inheritdoc />
    public IReadOnlyList<StoredSkillInvocation> SkillsInvoked(string? spanId = null, string? sessionKey = null) =>
        recordDetails.SkillsInvoked(spanId, sessionKey);

    /// <inheritdoc />
    public CollectedSession? GetSession(string sessionKey) =>
        sessionRecords.GetSession(sessionKey);

    /// <inheritdoc />
    public SessionSummaryFigure? SessionSummaryFigures(string sessionKey, IModelPricingLookup? pricing = null) =>
        sessionFigures.SessionSummaryFigures(sessionKey, pricing);

    /// <inheritdoc />
    public IReadOnlyList<SessionReportFigure> SessionReportFigures(IReadOnlyCollection<string> sessionKeys, IModelPricingLookup? pricing = null) =>
        sessionFigures.SessionReportFigures(sessionKeys, pricing);

    /// <inheritdoc />
    public ReadTimeTurnSummary? TurnFigures(string sessionKey, int turnIndex, IModelPricingLookup? pricing = null) =>
        sessionFigures.TurnFigures(sessionKey, turnIndex, pricing);

    /// <inheritdoc />
    public SessionTurnFigureSet? SessionTurnFigures(string sessionKey, IModelPricingLookup? pricing = null) =>
        sessionFigures.SessionTurnFigures(sessionKey, pricing);

    /// <inheritdoc />
    public SessionRequestFigurePageResult SessionRequestFigures(string sessionKey, int page, int limit, string order = "desc") =>
        sessionSections.SessionRequestFigures(sessionKey, page, limit, order);

    /// <inheritdoc />
    public SessionReconciliationFigurePageResult SessionReconciliationFigures(string sessionKey, int page, int limit, string order = "desc") =>
        sessionSections.SessionReconciliationFigures(sessionKey, page, limit, order);

    /// <inheritdoc />
    public SessionProblemPageResult SessionProblems(string sessionKey, int page, int limit, string order = "desc") =>
        sessionSections.SessionProblems(sessionKey, page, limit, order);

    /// <inheritdoc />
    public SessionToolFigureSet SessionToolFigures(string sessionKey, IModelPricingLookup? pricing = null) =>
        sessionTools.SessionToolFigures(sessionKey, pricing);

    /// <inheritdoc />
    public IReadOnlyList<StoredSkillInvocation> SessionSkillFigures(string sessionKey) =>
        sessionTools.SessionSkillFigures(sessionKey);

    /// <inheritdoc />
    public TurnSkillFigure? SessionTurnSkillFigure(string sessionKey, int turnIndex) =>
        sessionTools.SessionTurnSkillFigure(sessionKey, turnIndex);

    /// <inheritdoc />
    public IReadOnlyList<StoredSkillListing> SessionSkillListings(string sessionKey) =>
        sessionTools.SessionSkillListings(sessionKey);

    /// <inheritdoc />
    public SessionKwSkillLoadPageResult SessionKwSkillLoads(string sessionKey, int page, int limit, string order = "desc") =>
        sessionTools.SessionKwSkillLoads(sessionKey, page, limit, order);

    /// <inheritdoc />
    public IReadOnlyList<StoredRequestPromptPreview> RequestPromptPreviews(string sessionKey, IReadOnlyCollection<string> requestSpanIds) =>
        sessionSections.RequestPromptPreviews(sessionKey, requestSpanIds);

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> SessionRecordsContentFree(string sessionKey) =>
        sessionRecords.SessionRecordsContentFree(sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<CollectedRecord> SessionTimelineRecords(string sessionKey) =>
        sessionRecords.SessionTimelineRecords(sessionKey);

    /// <inheritdoc />
    public IReadOnlyList<UnsizedModel> ListUnsizedModels() =>
        modelUsage.ListUnsizedModels();

    /// <inheritdoc />
    public IReadOnlyList<UnsizedModelUse> ListUnsizedModelUse(IReadOnlyCollection<string> models) =>
        modelUsage.ListUnsizedModelUse(models);
}
