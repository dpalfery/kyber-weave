using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Data.Collector;
using KyberDash.Domain;

namespace KyberDash.Application.Tests.Fakes;

/// <summary>
/// Reader decorator that fails the overridden figure, turn, problem, and record reads for one session
/// key, standing in for a store whose projection of that session is broken beyond recovery. A batched
/// read faults when it would cover that session. Turn-skill, skill-load, and skill-listing reads pass
/// through to the inner reader.
/// </summary>
/// <param name="innerReader">Reader answering for every other session.</param>
/// <param name="failingSessionKey">Session key whose reads fail.</param>
internal sealed class FaultingSessionReader(IRelationalStoreReader innerReader, string failingSessionKey)
    : DelegatingRelationalStoreReader(innerReader)
{
    /// <inheritdoc />
    public override IReadOnlyList<SessionListFigure> SessionListFigures(string? harnessId = null, IModelPricingLookup? pricing = null)
    {
        IReadOnlyList<SessionListFigure> figures = inner.SessionListFigures(harnessId, pricing);
        ThrowIfFailing([.. figures.Select(static figure => figure.SessionKey)]);
        return figures;
    }

    /// <inheritdoc />
    public override IReadOnlyList<SessionListFigure> SessionListFigures(IReadOnlyCollection<string> sessionKeys, IModelPricingLookup? pricing = null)
    {
        IReadOnlyList<SessionListFigure> figures = inner.SessionListFigures(sessionKeys, pricing);
        ThrowIfFailing([.. figures.Select(static figure => figure.SessionKey)]);
        return figures;
    }

    /// <inheritdoc />
    public override SessionSummaryFigure? SessionSummaryFigures(string sessionKey, IModelPricingLookup? pricing = null)
    {
        ThrowIfFailing(sessionKey);
        return inner.SessionSummaryFigures(sessionKey, pricing);
    }

    /// <inheritdoc />
    public override IReadOnlyList<SessionReportFigure> SessionReportFigures(IReadOnlyCollection<string> sessionKeys, IModelPricingLookup? pricing = null)
    {
        IReadOnlyList<SessionReportFigure> figures = inner.SessionReportFigures(sessionKeys, pricing);
        ThrowIfFailing([.. figures.Select(static figure => figure.SessionKey)]);
        return figures;
    }

    /// <inheritdoc />
    public override ReadTimeTurnSummary? TurnFigures(string sessionKey, int turnIndex, IModelPricingLookup? pricing = null)
    {
        ThrowIfFailing(sessionKey);
        return inner.TurnFigures(sessionKey, turnIndex, pricing);
    }

    /// <inheritdoc />
    public override SessionTurnFigureSet? SessionTurnFigures(string sessionKey, IModelPricingLookup? pricing = null)
    {
        ThrowIfFailing(sessionKey);
        return inner.SessionTurnFigures(sessionKey, pricing);
    }

    /// <inheritdoc />
    public override SessionRequestFigurePageResult SessionRequestFigures(string sessionKey, int page, int limit, string order = "desc")
    {
        ThrowIfFailing(sessionKey);
        return inner.SessionRequestFigures(sessionKey, page, limit, order);
    }

    /// <inheritdoc />
    public override SessionReconciliationFigurePageResult SessionReconciliationFigures(string sessionKey, int page, int limit, string order = "desc")
    {
        ThrowIfFailing(sessionKey);
        return inner.SessionReconciliationFigures(sessionKey, page, limit, order);
    }

    /// <inheritdoc />
    public override SessionProblemPageResult SessionProblems(string sessionKey, int page, int limit, string order = "desc")
    {
        ThrowIfFailing(sessionKey);
        return inner.SessionProblems(sessionKey, page, limit, order);
    }

    /// <inheritdoc />
    public override IReadOnlyList<CollectedRecord> SessionRecordsContentFree(string sessionKey)
    {
        ThrowIfFailing(sessionKey);
        return inner.SessionRecordsContentFree(sessionKey);
    }

    /// <inheritdoc />
    public override SessionToolFigureSet SessionToolFigures(string sessionKey, IModelPricingLookup? pricing = null)
    {
        ThrowIfFailing(sessionKey);
        return inner.SessionToolFigures(sessionKey, pricing);
    }

    /// <inheritdoc />
    public override IReadOnlyList<StoredSkillInvocation> SessionSkillFigures(string sessionKey)
    {
        ThrowIfFailing(sessionKey);
        return inner.SessionSkillFigures(sessionKey);
    }

    /// <inheritdoc />
    public override IReadOnlyList<CollectedRecord> SessionTimelineRecords(string sessionKey)
    {
        ThrowIfFailing(sessionKey);
        return inner.SessionTimelineRecords(sessionKey);
    }

    private void ThrowIfFailing(params string[] sessionKeys)
    {
        if (sessionKeys.Contains(failingSessionKey, StringComparer.Ordinal))
        {
            throw new StoredDataException("projection exploded");
        }
    }
}
