using System.Security.Cryptography;
using System.Text;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories.Statements;

namespace KyberDash.Data.Repositories;

/// <summary>Writes collected sources, sessions, records and problems. Each write is one transaction.</summary>
internal sealed class RecordWriter : IRelationalStoreWriter
{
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

        List<IStoreStatement> statements = [];

        HashSet<string> harnesses = new(StringComparer.Ordinal);
        AppendHarnessInsert(statements, harnesses, batch.Source.HarnessId);
        foreach (CollectedSession session in batch.Sessions)
        {
            ArgumentNullException.ThrowIfNull(session);
            AppendHarnessInsert(statements, harnesses, session.HarnessId);
        }

        foreach (CollectedRecord record in batch.Records)
        {
            ArgumentNullException.ThrowIfNull(record);
            AppendHarnessInsert(statements, harnesses, record.HarnessId);
        }

        if (replaceSource)
        {
            AppendSourceDelete(statements, SourceIdOf(batch.Source));
        }

        string sourceId = AppendSourceInsert(statements, batch.Source);

        HashSet<string> seenSessions = new(StringComparer.Ordinal);
        foreach (CollectedSession session in batch.Sessions)
        {
            if (!seenSessions.Add(session.SessionKey))
            {
                throw new DashValidationException(
                    StoreErrorCodes.ConstraintViolatedCode,
                    $"Duplicate session_id '{session.SessionKey}' in CollectedBatch.Sessions.");
            }

            AppendSessionUpsert(statements, session);
        }

        // The marker advance guards the same keys under its own table's name, so the records' keys are guarded first.
        foreach (string sessionKey in batch.Records.Select(static record => record.SessionKey).OfType<string>())
        {
            _ = StoreValue.NonEmptyText("record_session_link", "session_key", sessionKey);
        }

        if (replaceSource)
        {
            // As DeleteSource: the cascade removes records of sessions this batch may not name.
            StoreWriteMarker.AppendWriteMarkerAdvance(statements, dirtyKeys: null);
        }
        else if (batch.Sessions.Count > 0 || batch.Records.Count > 0)
        {
            StoreWriteMarker.AppendWriteMarkerAdvance(statements, StoreWriteMarker.DirtySessionKeysOf(batch));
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

            AppendRecordInsert(statements, sourceId, record);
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

            IngestProblemSql.AppendUpsert(statements, problem);
        }

        transactions.Execute(statements);
    }

    /// <inheritdoc />
    public void DeleteSource(string sourceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        List<IStoreStatement> batch = [];
        AppendSourceDelete(batch, sourceId);

        // The cascade removes records of sessions this call does not know, so a source delete
        // always marks the range wildcard.
        StoreWriteMarker.AppendWriteMarkerAdvance(batch, dirtyKeys: null);
        transactions.Execute(batch);
    }

    /// <inheritdoc />
    public void AssignSessionsToRemainingHarness(string harnessId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(harnessId);
        transactions.Execute([new AssignSessionsToRemainingHarness { HarnessId = harnessId }]);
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

        List<IStoreStatement> batch = [.. EstimatedTokenSql.Clear(harnessId, sourceLocator, estimated)];

        // In the same write, so nothing can take the old projection for a current one: text is deleted only from
        // sessions whose projection is current.
        StoreWriteMarker.AppendWriteMarkerAdvance(batch, dirtyKeys: null);
        transactions.Execute(batch);
    }

    /// <inheritdoc />
    public void WriteProblem(CollectedProblem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);

        List<IStoreStatement> batch = [];
        IngestProblemSql.AppendUpsert(batch, problem);
        transactions.Execute(batch);
    }

    /// <inheritdoc />
    public void DeleteProblem(string problemKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(problemKey);
        transactions.Execute(IngestProblemSql.Delete(problemKey));
    }

    /// <inheritdoc />
    public void DeleteProblemsNotReported(string harnessId, IReadOnlyCollection<string> locations, IReadOnlyCollection<string> reportedProblemKeys) =>
        transactions.Execute(IngestProblemSql.DeleteNotReported(harnessId, locations, reportedProblemKeys));

    /// <inheritdoc />
    public void DeleteSettledSessionProblems(string code, IReadOnlyCollection<string> settledSessionKeys) =>
        transactions.Execute(IngestProblemSql.DeleteSettled(code, settledSessionKeys));

    private static void AppendHarnessInsert(List<IStoreStatement> batch, HashSet<string> seenHarnesses, string harnessId)
    {
        if (seenHarnesses.Add(harnessId))
        {
            batch.Add(new InsertHarness { HarnessId = harnessId });
        }
    }

    /// <summary>
    /// Deletes one source and the records it owns, after handing each record another source still claims
    /// (<c>record_source_claim</c>) to that source, so a span shared with another transcript survives.
    /// </summary>
    private static void AppendSourceDelete(List<IStoreStatement> batch, string sourceId)
    {
        batch.Add(new HandOverSharedRecords { SourceId = sourceId });
        batch.Add(new DeleteSource { SourceId = sourceId });
    }

    private static string SourceIdOf(CollectedSource source)
    {
        string kindText = StoredVocabulary.FormatSourceKind(source.Kind);
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes($"{source.HarnessId}\0{kindText}\0{source.Locator}"));
        return $"src-{Convert.ToHexStringLower(digest)[..16]}";
    }

    private static string AppendSourceInsert(List<IStoreStatement> batch, CollectedSource source)
    {
        string sourceId = SourceIdOf(source);
        batch.Add(new InsertSource
        {
            SourceId = sourceId,
            HarnessId = source.HarnessId,
            SourceKind = source.Kind,
            Locator = source.Locator,
        });
        return sourceId;
    }

    private static void AppendSessionUpsert(List<IStoreStatement> batch, CollectedSession session)
    {
        string sessionId = session.SessionKey;
        batch.Add(new UpsertSession { SessionId = sessionId, HarnessId = session.HarnessId, NativeSessionId = session.NativeSessionId });
        batch.Add(new DeleteSessionWorkspace { SessionId = sessionId });
        batch.Add(new DeleteSessionRepository { SessionId = sessionId });
        batch.Add(new DeleteSessionBranch { SessionId = sessionId });
        batch.Add(new DeleteSessionTitle { SessionId = sessionId });
        batch.Add(new DeleteSessionModelUsage { SessionId = sessionId });

        if (session.Workspace?.WorkingDirectory is string workingDirectory)
        {
            batch.Add(new InsertSessionWorkspace { SessionId = sessionId, WorkingDirectory = workingDirectory });
        }

        if (session.Workspace?.Repository is string repository)
        {
            batch.Add(new InsertSessionRepository { SessionId = sessionId, RepoName = repository });
        }

        if (session.Workspace?.Branch is string branch)
        {
            batch.Add(new InsertSessionBranch { SessionId = sessionId, BranchName = branch });
        }

        if (session.Title is not null)
        {
            batch.Add(new InsertSessionTitle { SessionId = sessionId, Title = session.Title });
        }

        foreach (CollectedModelUsage usage in session.ReportedUsage ?? [])
        {
            ArgumentNullException.ThrowIfNull(usage);
            batch.Add(new InsertSessionModelUsage
            {
                SessionId = sessionId,
                SnapshotPosition = usage.SnapshotPosition,
                ModelId = usage.Model,
                TokenClass = usage.TokenClass,
                TokenCount = usage.Count,
            });
        }
    }

    private static void AppendRecordInsert(List<IStoreStatement> batch, string sourceId, CollectedRecord record)
    {
        if (record.Signals is null)
        {
            throw new DashValidationException(StoreErrorCodes.ConstraintViolatedCode, "CollectedRecord.Signals cannot be null.");
        }

        string spanId = record.RecordId;

        // One span can arrive from more than one source: a forked or resumed Claude Code transcript
        // copies its parent's lines, parent session id and message ids included, so both files map
        // to the same span id. The latest write owns the span; the delete cascades its child rows.
        // Each writer's claim is kept, so deleting the owner hands the span on (AppendSourceDelete).
        StoreWriteMarker.AppendPreviousOwnerDirty(batch, spanId);
        batch.Add(new DeleteRecord { SpanId = spanId });
        batch.Add(new InsertRecordSourceClaim { SpanId = spanId, SourceId = sourceId });
        batch.Add(new InsertRecord
        {
            SpanId = spanId,
            SourceId = sourceId,
            HarnessId = record.HarnessId,
            Op = record.Op,
            Kind = record.Kind,
            Name = record.Name,
            StartedAt = record.StartedAt,
            Status = record.Status,
        });

        AppendLinks(batch, spanId, record);
        AppendMeasures(batch, spanId, record);
        AppendSkills(batch, spanId, record);
        AppendSignals(batch, spanId, record);
        RecordContentSql.AppendContentParts(batch, spanId, record.Parts);
        RecordContentSql.AppendToolDefinitions(batch, spanId, record.ToolDefinitions);
        RecordToolSql.AppendToolCall(batch, spanId, record.Tool);
        RecordToolSql.AppendAgentInvocation(batch, spanId, record.Agent);
    }

    private static void AppendLinks(List<IStoreStatement> batch, string spanId, CollectedRecord record)
    {
        if (record.SessionKey is not null)
        {
            batch.Add(new InsertRecordSessionLink { SpanId = spanId, SessionKey = record.SessionKey });
        }

        if (record.ParentRecordId is not null)
        {
            batch.Add(new InsertRecordParent { SpanId = spanId, ParentSpanId = record.ParentRecordId });
        }

        if (record.TraceId is not null)
        {
            batch.Add(new InsertRecordTrace { SpanId = spanId, TraceId = record.TraceId });
        }

        if (record.Model is not null)
        {
            batch.Add(new InsertRecordModel { SpanId = spanId, ModelId = record.Model });
        }

        if (record.ResponseId is not null)
        {
            batch.Add(new InsertRecordResponseId { SpanId = spanId, ResponseId = record.ResponseId });
        }

        if (record.RequestId is not null)
        {
            batch.Add(new InsertRecordRequestId { SpanId = spanId, RequestId = record.RequestId });
        }
    }

    private static void AppendMeasures(List<IStoreStatement> batch, string spanId, CollectedRecord record)
    {
        if (record.EndedAt is DateTimeOffset endedAt)
        {
            batch.Add(new InsertRecordEnd { SpanId = spanId, EndedAt = endedAt });
        }

        if (record.ReportedDurationMs is long durationMs)
        {
            batch.Add(new InsertRecordReportedDuration { SpanId = spanId, DurationMs = durationMs });
        }

        HashSet<TokenClass> seenTokenClasses = [];
        foreach (CollectedTokenCount tokenCount in record.Tokens ?? [])
        {
            ArgumentNullException.ThrowIfNull(tokenCount);
            if (!seenTokenClasses.Add(tokenCount.TokenClass))
            {
                throw new DashValidationException(
                    StoreErrorCodes.ConstraintViolatedCode,
                    $"Duplicate token_class '{tokenCount.TokenClass}' on record '{record.RecordId}'.");
            }

            batch.Add(new InsertRecordTokenCount { SpanId = spanId, TokenClass = tokenCount.TokenClass, TokenCount = tokenCount.Count });
        }

        if (record.ReportedInputTokens is long inputTokens)
        {
            batch.Add(new InsertRecordReportedTotal { SpanId = spanId, Direction = ReportedTotalDirection.Input, TokenCount = inputTokens });
        }

        if (record.ReportedOutputTokens is long outputTokens)
        {
            batch.Add(new InsertRecordReportedTotal { SpanId = spanId, Direction = ReportedTotalDirection.Output, TokenCount = outputTokens });
        }

        if (record.ReportedCost is not null)
        {
            batch.Add(new InsertRecordReportedCost { SpanId = spanId, Amount = record.ReportedCost.Amount, Currency = record.ReportedCost.Currency });
        }
    }

    private static void AppendSkills(List<IStoreStatement> batch, string spanId, CollectedRecord record)
    {
        batch.AddRange((record.SkillsInvoked ?? []).Select(skill => new InsertRecordSkillInvocation { SpanId = spanId, SkillName = skill }));
        batch.AddRange((record.SkillsListed ?? []).Select((skill, position) =>
            new InsertRecordSkillListing { SpanId = spanId, Position = position, SkillName = skill }));
    }

    private static void AppendSignals(List<IStoreStatement> batch, string spanId, CollectedRecord record)
    {
        if (record.AgentInstanceId is not null)
        {
            batch.Add(new InsertRecordAgentInstance { SpanId = spanId, AgentInstanceId = record.AgentInstanceId });
        }

        if (record.Signals.ErrorMessage is not null)
        {
            batch.Add(new InsertRecordError { SpanId = spanId, Message = record.Signals.ErrorMessage });
        }

        if (record.Signals.EditFailures is long failureCount)
        {
            batch.Add(new InsertRecordEditFailure { SpanId = spanId, FailureCount = failureCount });
        }

        if (record.Signals.CorrectionRule is not null)
        {
            batch.Add(new InsertRecordCorrection { SpanId = spanId });
            batch.Add(new InsertRecordCorrectionRule { SpanId = spanId, CorrectionRule = record.Signals.CorrectionRule });
        }

        if (record.Signals.DeclaredContextWindow is long contextWindow)
        {
            batch.Add(new InsertRecordDeclaredContextWindow { SpanId = spanId, DeclaredContextWindow = contextWindow });
        }

        if (record.Signals.ReportedContextWindow is { } reported)
        {
            batch.Add(new InsertRecordContextWindow { SpanId = spanId, ContextWindow = reported.Tokens, WindowSource = reported.Source });
        }
    }
}
