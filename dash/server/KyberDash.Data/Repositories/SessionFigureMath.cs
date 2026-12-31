using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Domain;

namespace KyberDash.Data.Repositories;

/// <summary>
/// Session, turn, request, and cost figures computed from collected records. The relational stores share
/// this arithmetic, but each reads its own inputs, so a change to what one store loads can still make
/// its figures differ.
/// </summary>
internal static class SessionFigureMath
{
    /// <summary>Pairs each projected turn with its record, or numbers the model calls in start order when no turn is projected.</summary>
    internal static List<(int Position, CollectedRecord Record)> ResolveTurnEntries(
        IReadOnlyList<StoredSessionTurn> projectedTurns,
        IReadOnlyList<CollectedRecord> records) =>
        ResolveTurnEntries(
            projectedTurns,
            records,
            static record => new SessionSpan(record.RecordId, record.HarnessId, record.Op, record.StartedAt));

    /// <summary>Numbers a session's turns: the projected ones it still has records for, or its model calls by start time.</summary>
    internal static List<(int Position, T Record)> ResolveTurnEntries<T>(
        IReadOnlyList<StoredSessionTurn> projectedTurns,
        IReadOnlyList<T> records,
        Func<T, SessionSpan> spanOf)
    {
        if (projectedTurns.Count > 0)
        {
            Dictionary<string, T> bySpan = new(records.Count, StringComparer.Ordinal);
            foreach (T record in records)
            {
                bySpan[spanOf(record).SpanId] = record;
            }

            List<(int Position, T Record)> resolved = new(projectedTurns.Count);
            foreach (StoredSessionTurn turn in projectedTurns)
            {
                if (bySpan.TryGetValue(turn.SpanId, out T? record))
                {
                    resolved.Add((turn.Position, record));
                }
            }

            return resolved;
        }

        List<T> llmRecords =
        [
            .. records
                .Where(record => spanOf(record).Op == RecordOp.LlmInvoke)
                .OrderBy(record => spanOf(record).StartedAt)
                .ThenBy(record => spanOf(record).SpanId, StringComparer.Ordinal),
        ];

        List<(int Position, T Record)> fallback = new(llmRecords.Count);
        for (int index = 0; index < llmRecords.Count; index++)
        {
            fallback.Add((index, llmRecords[index]));
        }

        return fallback;
    }

    /// <summary>Builds one turn's figures from its record, with the published and harness cost blocks they came from.</summary>
    internal static ReadTimeTurnSummary BuildTurnSummary(
        CollectedRecord record,
        int position,
        string harnessId,
        IModelPricingLookup? pricing,
        out CostBlock publishedBlock,
        out CostBlock? harnessBlock)
    {
        long? freshInput = TryFindTokenCount(record.Tokens, TokenClass.Input);
        long? cacheRead = TryFindTokenCount(record.Tokens, TokenClass.CacheRead);
        long? cacheCreation = TryFindTokenCount(record.Tokens, TokenClass.CacheWrite);
        long? output = TryFindTokenCount(record.Tokens, TokenClass.Output);
        long? reasoning = TryFindTokenCount(record.Tokens, TokenClass.Reasoning);

        long? inputTokens = freshInput.HasValue || cacheRead.HasValue || cacheCreation.HasValue
            ? (freshInput ?? 0L) + (cacheRead ?? 0L) + (cacheCreation ?? 0L)
            : null;

        long? durationMs = ComputeDurationMs(record);

        ReadTimeCostSummary? reportedCost = null;
        harnessBlock = null;
        if (record.ReportedCost is not null)
        {
            IReadOnlyDictionary<string, double>? byModel = !string.IsNullOrEmpty(record.Model)
                ? new Dictionary<string, double>(StringComparer.Ordinal) { [record.Model] = record.ReportedCost.Amount }
                : null;
            harnessBlock = new CostBlock(
                CostBasis.Harness,
                CostStatus.Priced,
                record.ReportedCost.Amount,
                record.ReportedCost.Currency,
                byModel);
            reportedCost = ToCostSummary(harnessBlock);
        }

        publishedBlock = CanonPricing.PriceStoredTokens(
            freshInput,
            cacheRead,
            cacheCreation,
            output,
            reasoning,
            record.ReportedInputTokens,
            record.ReportedOutputTokens,
            record.Model,
            harnessId,
            pricing);

        return new ReadTimeTurnSummary(
            Position: position,
            SpanId: record.RecordId,
            TimestampUtc: StoredTimestamp.Format(record.StartedAt),
            Model: record.Model,
            InputTokens: inputTokens,
            OutputTokens: output,
            FreshInputTokens: freshInput,
            CacheReadTokens: cacheRead,
            CacheCreationTokens: cacheCreation,
            ReasoningTokens: reasoning,
            DurationMs: durationMs,
            ReportedCost: reportedCost,
            PublishedCost: ToCostSummary(publishedBlock));
    }

    private static long? TryFindTokenCount(IReadOnlyList<CollectedTokenCount> tokens, TokenClass tokenClass)
    {
        foreach (CollectedTokenCount entry in tokens)
        {
            if (entry.TokenClass == tokenClass)
            {
                return entry.Count;
            }
        }

        return null;
    }

    /// <summary>Returns a record's measured span, or the duration the harness reported when it has no end time.</summary>
    internal static long? ComputeDurationMs(CollectedRecord record)
    {
        if (record.EndedAt.HasValue)
        {
            return Math.Max(0L, (long)Math.Round((record.EndedAt.Value - record.StartedAt).TotalMilliseconds));
        }

        return record.ReportedDurationMs;
    }

    /// <summary>Converts a cost block to its read-time summary, models in ordinal order.</summary>
    internal static ReadTimeCostSummary ToCostSummary(CostBlock block)
    {
        List<ReadTimeModelCost> byModel = block.ByModel is null
            ? []
            :
            [
                .. block.ByModel
                    .OrderBy(static kv => kv.Key, StringComparer.Ordinal)
                    .Select(static kv => new ReadTimeModelCost(kv.Key, kv.Value)),
            ];

        return new ReadTimeCostSummary(block.Basis, block.Status, block.Value, block.Currency, byModel);
    }

    /// <summary>Sums cost blocks; blocks that refuse to sum yield a partial cost and add the problem to <paramref name="problems"/>.</summary>
    internal static ReadTimeCostSummary AggregateCostBlocks(
        IReadOnlyList<CostBlock> blocks,
        CostBasis fallbackBasis,
        List<Problem> problems)
    {
        CostTotalResult result = CanonPricing.SumCosts(blocks);
        if (result.Ok && result.Total is not null)
        {
            return ToCostSummary(result.Total);
        }

        if (result.Problem is not null)
        {
            problems.Add(result.Problem);
        }

        return new ReadTimeCostSummary(fallbackBasis, CostStatus.Partial, null, null, []);
    }

    /// <summary>Summarizes each request from its own record and the turns below it.</summary>
    internal static List<ReadTimeSessionRequestSummary> BuildRequestSummaries(
        IReadOnlyList<string> requestSpanIds,
        IReadOnlyList<CollectedRecord> records,
        IReadOnlyDictionary<string, CollectedRecord> recordsBySpanId,
        IReadOnlyList<(int Position, CollectedRecord Record)> turnEntries)
    {
        List<ReadTimeSessionRequestSummary> summaries = new(requestSpanIds.Count);
        Dictionary<string, List<string>> childrenByParent = ChildSpanIdsByParent(records);
        ILookup<string, int> turnIndexesBySpan = Enumerable.Range(0, turnEntries.Count)
            .ToLookup(index => turnEntries[index].Record.RecordId, StringComparer.Ordinal);
        foreach (string requestSpanId in requestSpanIds)
        {
            HashSet<string> subtree = CollectDescendantSpanIds(requestSpanId, childrenByParent);
            List<CollectedRecord> ownedTurns =
            [
                .. subtree
                    .SelectMany(spanId => turnIndexesBySpan[spanId])
                    .Order()
                    .Select(index => turnEntries[index].Record),
            ];

            CollectedRecord? requestRecord = recordsBySpanId.GetValueOrDefault(requestSpanId);
            string? model = requestRecord?.Model;
            if (string.IsNullOrEmpty(model))
            {
                foreach (CollectedRecord ownedTurn in ownedTurns)
                {
                    if (!string.IsNullOrEmpty(ownedTurn.Model))
                    {
                        model = ownedTurn.Model;
                        break;
                    }
                }
            }

            string timestampUtc = requestRecord is not null
                ? StoredTimestamp.Format(requestRecord.StartedAt)
                : (ownedTurns.Count > 0 ? StoredTimestamp.Format(ownedTurns[0].StartedAt) : string.Empty);

            string? promptPreview = ExtractPromptPreview(requestRecord, ownedTurns);
            summaries.Add(new ReadTimeSessionRequestSummary(
                RequestSpanId: requestSpanId,
                TimestampUtc: timestampUtc,
                Turns: ownedTurns.Count,
                Model: model,
                PromptPreview: promptPreview));
        }

        return summaries;
    }

    /// <summary>Returns <paramref name="rootSpanId"/> and every span id below it.</summary>
    internal static HashSet<string> CollectDescendantSpanIds(string rootSpanId, IReadOnlyList<CollectedRecord> records) =>
        CollectDescendantSpanIds(rootSpanId, ChildSpanIdsByParent(records));

    private static Dictionary<string, List<string>> ChildSpanIdsByParent(IReadOnlyList<CollectedRecord> records)
    {
        Dictionary<string, List<string>> childrenByParent = new(StringComparer.Ordinal);
        foreach (CollectedRecord record in records)
        {
            if (string.IsNullOrEmpty(record.ParentRecordId))
            {
                continue;
            }

            if (!childrenByParent.TryGetValue(record.ParentRecordId, out List<string>? children))
            {
                children = [];
                childrenByParent[record.ParentRecordId] = children;
            }

            children.Add(record.RecordId);
        }

        return childrenByParent;
    }

    private static HashSet<string> CollectDescendantSpanIds(
        string rootSpanId,
        Dictionary<string, List<string>> childrenByParent)
    {
        HashSet<string> visited = new(StringComparer.Ordinal) { rootSpanId };
        Queue<string> pending = new();
        pending.Enqueue(rootSpanId);

        while (pending.Count > 0)
        {
            string current = pending.Dequeue();
            if (!childrenByParent.TryGetValue(current, out List<string>? children))
            {
                continue;
            }

            foreach (string child in children)
            {
                if (visited.Add(child))
                {
                    pending.Enqueue(child);
                }
            }
        }

        return visited;
    }

    /// <summary>Returns the truncated prompt text of the request record, else of the first owned turn that has prompt parts.</summary>
    internal static string? ExtractPromptPreview(
        CollectedRecord? requestRecord,
        IReadOnlyList<CollectedRecord> ownedTurns)
    {
        if (requestRecord is not null && HasPromptParts(requestRecord))
        {
            return ExtractPrompt(requestRecord);
        }

        foreach (CollectedRecord ownedTurn in ownedTurns)
        {
            if (HasPromptParts(ownedTurn))
            {
                return ExtractPrompt(ownedTurn);
            }
        }

        return null;
    }

    /// <summary>Returns whether a content bucket can supply a request's prompt preview.</summary>
    internal static bool IsPromptBucket(ContentBucket bucket) =>
        bucket is ContentBucket.UserPrompt or ContentBucket.UserMessage or ContentBucket.ConversationHistory;

    /// <summary>
    /// Returns the truncated text of the first non-blank prompt part, by bucket priority then part
    /// order, or <see langword="null"/> when a withheld part comes first or no part has text.
    /// </summary>
    internal static string? ExtractPrompt(IReadOnlyList<(ContentBucket Bucket, string? PlainText)> parts)
    {
        ContentBucket[] priorityBuckets =
        [
            ContentBucket.UserPrompt,
            ContentBucket.UserMessage,
            ContentBucket.ConversationHistory,
        ];

        foreach (ContentBucket targetBucket in priorityBuckets)
        {
            foreach ((ContentBucket bucket, string? plainText) in parts)
            {
                if (bucket != targetBucket)
                {
                    continue;
                }

                if (plainText is null)
                {
                    return null;
                }

                string trimmed = plainText.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                return TruncateSurrogateSafe(trimmed, 200);
            }
        }

        return null;
    }

    private static string? ExtractPrompt(CollectedRecord record) =>
        ExtractPrompt([.. record.Parts.Select(static part => (part.Bucket, part.PlainText))]);

    private static bool HasPromptParts(CollectedRecord record) =>
        record.Parts.Any(static part => IsPromptBucket(part.Bucket));

    private static string TruncateSurrogateSafe(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        int cut = maxLength;
        if (cut > 0 && char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return text[..cut];
    }

    /// <summary>Pairs a context turn's buckets with the input its harness reported.</summary>
    internal static ReadTimeContextBucketSummary BuildContextBucketSummary(
        StoredSessionContextTurn contextTurn,
        IReadOnlyList<(int Position, CollectedRecord Record)> turnEntries)
    {
        long? reportedInput = null;
        foreach ((int position, CollectedRecord record) in turnEntries)
        {
            if (position == contextTurn.Position)
            {
                reportedInput = record.ReportedInputTokens;
                break;
            }
        }

        List<ReadTimeContextBucketTokens> buckets =
        [
            .. contextTurn.Buckets.Select(static b => new ReadTimeContextBucketTokens(b.Bucket, b.Tokens)),
        ];

        return new ReadTimeContextBucketSummary(buckets, reportedInput);
    }

    internal static IReadOnlyList<ReadTimeTurnSummary> BuildContentFreeTurnSummaries(
        IReadOnlyList<StoredSessionTurn> projectedTurns,
        IReadOnlyList<CollectedRecord> records,
        string harnessId,
        IModelPricingLookup? pricing)
    {
        List<(int Position, CollectedRecord Record)> turnEntries = ResolveTurnEntries(projectedTurns, records);
        List<ReadTimeTurnSummary> summaries = new(turnEntries.Count);
        foreach ((int position, CollectedRecord turnRecord) in turnEntries)
        {
            summaries.Add(BuildTurnSummary(turnRecord, position, harnessId, pricing, out _, out _));
        }

        return summaries;
    }

    /// <summary>
    /// Derives one session's bounded summary figures, tool residency rows, and request metadata
    /// from content-free record scalars, its stored projection, and ingest diagnostics: token
    /// counts, reported costs, models, timestamps, projection metadata, and tool metadata, with
    /// no content column read.
    /// </summary>
    internal static SessionFigureSet BuildSessionFigures(
        CollectedSession session,
        IReadOnlyList<CollectedRecord> records,
        StoredSessionProjection? projection,
        IReadOnlyList<StoredSessionTurn> projectedTurns,
        IReadOnlyList<Problem> storedProblems,
        IModelPricingLookup? pricing)
    {
        string sessionKey = session.SessionKey;
        string harnessId = session.HarnessId;

        HashSet<string> sessionSpanIds = new(StringComparer.Ordinal);
        Dictionary<string, CollectedRecord> recordsBySpanId = new(records.Count, StringComparer.Ordinal);
        foreach (CollectedRecord record in records)
        {
            _ = sessionSpanIds.Add(record.RecordId);
            recordsBySpanId[record.RecordId] = record;
        }

        List<(int Position, CollectedRecord Record)> turnEntries = ResolveTurnEntries(projectedTurns, records);
        SessionTurnAccumulation turns = AccumulateSessionTurns(turnEntries, harnessId, pricing);

        List<CollectedRecord> rootRecords = ResolveSessionRootRecords(records, sessionSpanIds);
        bool hasNesting = records.Any(r =>
            r.ParentRecordId is not null &&
            !string.Equals(r.ParentRecordId, r.RecordId, StringComparison.Ordinal) &&
            sessionSpanIds.Contains(r.ParentRecordId));

        IReadOnlyList<CollectedRecord> durationCandidates = hasNesting ? rootRecords : records;
        (long totalDuration, bool hasDuration) = ComputeSessionDuration(durationCandidates);

        List<Problem> extraProblems = [];
        ReadTimeCostSummary? sessionReportedCost = ResolveSessionReportedCost(records, extraProblems);

        // A session whose records carry no tokens is priced from the usage the harness reported
        // for the whole session, per model; records with tokens keep pricing per turn.
        ReportedUsageCost? reportedUsageCost = ReportedSessionUsage.Price(session, records, pricing);
        if (reportedUsageCost is not null)
        {
            extraProblems.AddRange(reportedUsageCost.Problems);
        }

        ReadTimeCostSummary sessionPublishedCost = ResolveSessionPublishedCost(
            reportedUsageCost,
            turns.TurnPublishedBlocks,
            extraProblems);
        ReadTimeCostBasisMismatch? basisMismatch = ResolveSessionCostBasisMismatch(
            turns.ValuedTurnHarnessBlocks,
            turns.ValuedTurnPublishedBlocks,
            extraProblems);

        long? nullableTotalInput = turns.TotalInput;
        long? nullableTotalOutput = turns.TotalOutput;
        long? nullableTotalCacheRead = turns.TotalCacheRead;
        long? nullableTotalCacheCreation = turns.TotalCacheCreation;

        ReportedSessionUsageTotals? reportedUsageTotals = ReportedSessionUsage.Resolve(session, records);
        if (reportedUsageTotals is not null)
        {
            nullableTotalInput = reportedUsageTotals.CombinedInput;
            nullableTotalOutput = reportedUsageTotals.Output;
            nullableTotalCacheRead = reportedUsageTotals.CacheRead;
            nullableTotalCacheCreation = reportedUsageTotals.CacheWrite;
        }

        double? cacheHitRatio = nullableTotalInput is > 0 && nullableTotalCacheRead.HasValue
            ? (double)nullableTotalCacheRead.Value / nullableTotalInput.Value
            : null;

        // Cache-creation coverage counts turns; reported session usage has no per-turn figures.
        int? cacheCreationCoverage = reportedUsageTotals is null && nullableTotalInput is > 0 && nullableTotalCacheCreation.HasValue && turnEntries.Count > 0
            ? turns.CacheCreationTurns
            : null;

        // Tool figures come from the metadata tables the content-free record read carries:
        // tool names, servers, definition schema sizes, and outcomes are metadata, while the
        // tool input and result text tables are never selected.
        SessionToolAggregation toolAggregation = AggregateSessionTools(records);
        int? toolCalls = toolAggregation.ToolCallTotal > 0 ? toolAggregation.ToolCallTotal : null;

        List<ReadTimeSessionToolSummary> tools = ToolFigureMath.BuildToolSummaries(
            projection,
            turnEntries.Count,
            toolAggregation.DefStats,
            toolAggregation.ToolsInvoked,
            toolAggregation.InvCounts,
            toolAggregation.ErrCounts);
        (int reconciliationTotal, int reconciliationMismatched) = CountReconciliation(turns.Reconciliation);

        IReadOnlyList<string> requestSpanIds = projection is not null && projection.RequestSpanIds.Count > 0
            ? projection.RequestSpanIds
            : [.. rootRecords.Select(static r => r.RecordId)];
        int requestCount = requestSpanIds.Count;
        List<ReadTimeSessionRequestSummary> requests = BuildRequestSummaries(
            requestSpanIds,
            records,
            recordsBySpanId,
            turnEntries);

        // Server rows, context buckets, and the unused-schema range all price the stored
        // projection and the content-free tool metadata above, so no content column is read.
        List<ReadTimeSessionServerSummary> servers = ToolFigureMath.BuildServerSummaries(projection, tools);
        (ReadTimeContextBucketSummary? firstContextBucket, ReadTimeContextBucketSummary? lastContextBucket) =
            BuildSessionContextBuckets(projection, turnEntries);
        UnusedSchemaRange? unusedRange = ToolFigureMath.ResolveUnusedRange(projection, harnessId, turns.Models, pricing);

        List<Problem> problems = [.. storedProblems, .. extraProblems];

        return new SessionFigureSet(
            new SessionSummaryFigure(
                SessionKey: sessionKey,
                HarnessId: harnessId,
                TurnCount: turnEntries.Count,
                RequestCount: requestCount,
                TotalInput: nullableTotalInput,
                TotalOutput: nullableTotalOutput,
                TotalCacheRead: nullableTotalCacheRead,
                TotalCacheCreation: nullableTotalCacheCreation,
                DurationMs: hasDuration ? totalDuration : null,
                Models: turns.Models,
                CacheHitRatio: cacheHitRatio,
                CacheCreationCoverage: cacheCreationCoverage,
                ToolCalls: toolCalls,
                ToolsInvoked: toolAggregation.ToolsInvoked,
                HasToolDefinitions: toolAggregation.ToolDefinitionRowCount > 0,
                ToolsOffered: toolAggregation.ToolsOffered,
                ReportedCost: sessionReportedCost,
                PublishedCost: sessionPublishedCost,
                CostBasisMismatch: basisMismatch,
                Coverage: BuildSessionCoverage(projection),
                Problems: problems,
                SkillInvocations: [],
                ToolRowsCount: tools.Count,
                UnmeasuredInputTurns: turns.UnmeasuredInputTurns,
                ReconciliationTotal: reconciliationTotal,
                ReconciliationMismatched: reconciliationMismatched,
                ReportedTotalTokens: reportedUsageTotals?.Total),
            tools,
            requests,
            servers,
            turns.Reconciliation,
            firstContextBucket,
            lastContextBucket,
            unusedRange);
    }

    private static SessionTurnAccumulation AccumulateSessionTurns(
        IReadOnlyList<(int Position, CollectedRecord Record)> turnEntries,
        string harnessId,
        IModelPricingLookup? pricing)
    {
        List<CostBlock> turnPublishedBlocks = new(turnEntries.Count);
        List<CostBlock> valuedTurnPublishedBlocks = [];
        List<CostBlock> valuedTurnHarnessBlocks = [];
        List<string> models = [];
        HashSet<string> seenModels = new(StringComparer.Ordinal);
        long totalInput = 0;
        bool hasInput = false;
        long totalOutput = 0;
        bool hasOutput = false;
        long totalCacheRead = 0;
        bool hasCacheRead = false;
        long totalCacheCreation = 0;
        bool hasCacheCreation = false;
        int cacheCreationTurns = 0;
        List<ReadTimeTurnReconciliation> reconciliation = new(turnEntries.Count);
        int unmeasuredInputTurns = 0;

        foreach ((int position, CollectedRecord turnRecord) in turnEntries)
        {
            ReadTimeTurnSummary turnSummary = BuildTurnSummary(
                turnRecord,
                position,
                harnessId,
                pricing,
                out CostBlock publishedBlock,
                out CostBlock? harnessBlock);

            if (!turnSummary.InputTokens.HasValue)
            {
                unmeasuredInputTurns++;
            }

            turnPublishedBlocks.Add(publishedBlock);
            if (publishedBlock.Value is double publishedValue && double.IsFinite(publishedValue))
            {
                valuedTurnPublishedBlocks.Add(publishedBlock);
            }

            if (harnessBlock is not null && harnessBlock.Value is double harnessValue && double.IsFinite(harnessValue))
            {
                valuedTurnHarnessBlocks.Add(harnessBlock);
            }

            if (!string.IsNullOrEmpty(turnRecord.Model) && seenModels.Add(turnRecord.Model))
            {
                models.Add(turnRecord.Model);
            }

            if (turnSummary.InputTokens.HasValue)
            {
                totalInput += turnSummary.InputTokens.Value;
                hasInput = true;
            }

            if (turnSummary.OutputTokens.HasValue)
            {
                totalOutput += turnSummary.OutputTokens.Value;
                hasOutput = true;
            }

            if (turnSummary.CacheReadTokens.HasValue)
            {
                totalCacheRead += turnSummary.CacheReadTokens.Value;
                hasCacheRead = true;
            }

            if (turnSummary.CacheCreationTokens.HasValue)
            {
                totalCacheCreation += turnSummary.CacheCreationTokens.Value;
                hasCacheCreation = true;
                if (turnSummary.CacheCreationTokens.Value > 0)
                {
                    cacheCreationTurns++;
                }
            }

            bool? inputMatch = turnRecord.ReportedInputTokens.HasValue && turnSummary.InputTokens.HasValue
                ? turnRecord.ReportedInputTokens.Value == turnSummary.InputTokens.Value
                : null;
            bool? outputMatch = turnRecord.ReportedOutputTokens.HasValue && turnSummary.OutputTokens.HasValue
                ? turnRecord.ReportedOutputTokens.Value == turnSummary.OutputTokens.Value
                : null;
            reconciliation.Add(new ReadTimeTurnReconciliation(
                turnRecord.RecordId,
                turnRecord.ReportedInputTokens,
                turnSummary.InputTokens,
                inputMatch,
                turnRecord.ReportedOutputTokens,
                turnSummary.OutputTokens,
                outputMatch));
        }

        return new SessionTurnAccumulation(
            turnPublishedBlocks,
            valuedTurnPublishedBlocks,
            valuedTurnHarnessBlocks,
            models,
            hasInput ? totalInput : null,
            hasOutput ? totalOutput : null,
            hasCacheRead ? totalCacheRead : null,
            hasCacheCreation ? totalCacheCreation : null,
            cacheCreationTurns,
            reconciliation,
            unmeasuredInputTurns);
    }

    private static List<CollectedRecord> ResolveSessionRootRecords(
        IReadOnlyList<CollectedRecord> records,
        HashSet<string> sessionSpanIds)
    {
        return
        [
            .. records
                .Where(r => r.ParentRecordId is null ||
                            string.Equals(r.ParentRecordId, r.RecordId, StringComparison.Ordinal) ||
                            !sessionSpanIds.Contains(r.ParentRecordId))
                .OrderBy(static r => r.StartedAt)
                .ThenBy(static r => r.RecordId, StringComparer.Ordinal),
        ];
    }

    private static (long TotalDuration, bool HasDuration) ComputeSessionDuration(IReadOnlyList<CollectedRecord> durationCandidates)
    {
        long totalDuration = 0;
        bool hasDuration = false;
        foreach (CollectedRecord candidate in durationCandidates)
        {
            long? ms = ComputeDurationMs(candidate);
            if (ms.HasValue)
            {
                totalDuration += ms.Value;
                hasDuration = true;
            }
        }

        return (totalDuration, hasDuration);
    }

    private static List<CostBlock> BuildReportedRecordBlocks(IReadOnlyList<CollectedRecord> records)
    {
        List<CostBlock> reportedRecordBlocks = [];
        foreach (CollectedRecord record in records)
        {
            if (record.ReportedCost is null)
            {
                continue;
            }

            IReadOnlyDictionary<string, double>? byModel = !string.IsNullOrEmpty(record.Model)
                ? new Dictionary<string, double>(StringComparer.Ordinal) { [record.Model] = record.ReportedCost.Amount }
                : null;
            reportedRecordBlocks.Add(new CostBlock(
                CostBasis.Harness,
                CostStatus.Priced,
                record.ReportedCost.Amount,
                record.ReportedCost.Currency,
                byModel));
        }

        return reportedRecordBlocks;
    }

    private static ReadTimeCostSummary? ResolveSessionReportedCost(
        IReadOnlyList<CollectedRecord> records,
        List<Problem> extraProblems)
    {
        List<CostBlock> reportedRecordBlocks = BuildReportedRecordBlocks(records);
        return reportedRecordBlocks.Count > 0
            ? AggregateCostBlocks(reportedRecordBlocks, CostBasis.Harness, extraProblems)
            : null;
    }

    private static ReadTimeCostSummary ResolveSessionPublishedCost(
        ReportedUsageCost? reportedUsageCost,
        List<CostBlock> turnPublishedBlocks,
        List<Problem> extraProblems)
    {
        if (reportedUsageCost is not null)
        {
            return ToCostSummary(reportedUsageCost.Cost);
        }

        return turnPublishedBlocks.Count > 0
            ? AggregateCostBlocks(turnPublishedBlocks, CostBasis.Published, extraProblems)
            : new ReadTimeCostSummary(CostBasis.Unknown, CostStatus.NoRate, null, null, []);
    }

    private static ReadTimeCostBasisMismatch? ResolveSessionCostBasisMismatch(
        List<CostBlock> valuedTurnHarnessBlocks,
        List<CostBlock> valuedTurnPublishedBlocks,
        List<Problem> extraProblems)
    {
        if (valuedTurnHarnessBlocks.Count == 0 || valuedTurnPublishedBlocks.Count == 0)
        {
            return null;
        }

        List<CostBlock> combined = [.. valuedTurnHarnessBlocks, .. valuedTurnPublishedBlocks];
        CostTotalResult mismatchTotal = CanonPricing.SumCosts(combined);
        CostBasisMismatch? domainMismatch = CanonPricing.CostBasisMismatchOf(combined, mismatchTotal);
        ReadTimeCostBasisMismatch? basisMismatch = null;
        if (domainMismatch is not null)
        {
            List<ReadTimeBasisTotal> totalsByBasis =
            [
                .. domainMismatch.TotalsByBasis
                    .OrderBy(static kv => kv.Key, StringComparer.Ordinal)
                    .Select(static kv => new ReadTimeBasisTotal(kv.Key, kv.Value)),
            ];
            basisMismatch = new ReadTimeCostBasisMismatch(
                domainMismatch.Code,
                domainMismatch.Message,
                domainMismatch.Bases,
                totalsByBasis);
        }

        if (mismatchTotal.Problem is not null)
        {
            extraProblems.Add(mismatchTotal.Problem);
        }

        return basisMismatch;
    }

    private static SessionToolAggregation AggregateSessionTools(IReadOnlyList<CollectedRecord> records)
    {
        int toolCallTotal = 0;
        List<string> toolsInvoked = [];
        HashSet<string> seenInvokedTools = new(StringComparer.Ordinal);
        Dictionary<string, int> invCounts = new(StringComparer.Ordinal);
        Dictionary<string, int> errCounts = new(StringComparer.Ordinal);
        foreach (CollectedRecord record in ToolCallSourceRule.CountedToolCalls(records, preferFile: false))
        {
            toolCallTotal++;
            string toolName = record.Tool!.ToolName;
            if (seenInvokedTools.Add(toolName))
            {
                toolsInvoked.Add(toolName);
            }

            invCounts[toolName] = invCounts.GetValueOrDefault(toolName) + 1;
            if (record.Status == RecordStatus.Error ||
                record.Tool.Succeeded == false ||
                record.Tool.Error is not null)
            {
                errCounts[toolName] = errCounts.GetValueOrDefault(toolName) + 1;
            }
        }

        List<string> toolsOffered = [];
        HashSet<string> seenOfferedTools = new(StringComparer.Ordinal);
        Dictionary<string, (long SchemaTokens, string? Server, HashSet<string> SpanIds)> defStats = new(StringComparer.Ordinal);
        int toolDefinitionRowCount = 0;
        foreach (CollectedRecord record in records)
        {
            foreach (CollectedToolDefinition def in record.ToolDefinitions)
            {
                toolDefinitionRowCount++;
                if (seenOfferedTools.Add(def.ToolName))
                {
                    toolsOffered.Add(def.ToolName);
                }

                if (!defStats.TryGetValue(def.ToolName, out (long SchemaTokens, string? Server, HashSet<string> SpanIds) existing))
                {
                    defStats[def.ToolName] = (
                        def.SchemaTokens,
                        def.Server,
                        new HashSet<string>(StringComparer.Ordinal) { record.RecordId });
                }
                else
                {
                    _ = existing.SpanIds.Add(record.RecordId);
                    defStats[def.ToolName] = (existing.SchemaTokens, existing.Server ?? def.Server, existing.SpanIds);
                }
            }
        }

        return new SessionToolAggregation(
            toolCallTotal,
            toolsInvoked,
            invCounts,
            errCounts,
            toolsOffered,
            defStats,
            toolDefinitionRowCount);
    }

    private static (int Total, int Mismatched) CountReconciliation(
        IReadOnlyList<ReadTimeTurnReconciliation> reconciliation)
    {
        int reconciliationTotal = 0;
        int reconciliationMismatched = 0;
        foreach (ReadTimeTurnReconciliation row in reconciliation)
        {
            if (!row.InputMatch.HasValue || !row.OutputMatch.HasValue)
            {
                continue;
            }

            reconciliationTotal++;
            if (!row.InputMatch.Value || !row.OutputMatch.Value)
            {
                reconciliationMismatched++;
            }
        }

        return (reconciliationTotal, reconciliationMismatched);
    }

    private static ReadTimeSessionCoverage BuildSessionCoverage(StoredSessionProjection? projection) =>
        new(
            SchemaMeasurable: projection?.Schema is not null,
            ContextMeasurable: projection?.Context is not null);

    private static (ReadTimeContextBucketSummary? First, ReadTimeContextBucketSummary? Last) BuildSessionContextBuckets(
        StoredSessionProjection? projection,
        IReadOnlyList<(int Position, CollectedRecord Record)> turnEntries)
    {
        if (projection?.Context?.Turns is not { Count: > 0 } contextTurns)
        {
            return (null, null);
        }

        List<StoredSessionContextTurn> orderedContext = [.. contextTurns.OrderBy(static t => t.Position)];
        return (
            BuildContextBucketSummary(orderedContext[0], turnEntries),
            BuildContextBucketSummary(orderedContext[^1], turnEntries));
    }

    /// <summary>
    /// Derives one session's sessions-list figures from its session row, content-free records,
    /// stored projection, and ingest problems. The turn loop walks the same scalar columns the
    /// retired session-aggregate read walked; the fields the sessions list renders are kept and
    /// the content-bearing aggregate fields are deliberately absent.
    /// </summary>
    internal static SessionListFigure BuildSessionListFigure(
        CollectedSession session,
        IReadOnlyList<CollectedRecord> records,
        int? projectionRequestCount,
        IReadOnlyList<StoredSessionTurn> projectedTurns,
        IReadOnlyList<Problem> storedProblems,
        IModelPricingLookup? pricing)
    {
        string sessionKey = session.SessionKey;
        string harnessId = session.HarnessId;

        HashSet<string> sessionSpanIds = new(StringComparer.Ordinal);
        foreach (CollectedRecord record in records)
        {
            _ = sessionSpanIds.Add(record.RecordId);
        }

        List<(int Position, CollectedRecord Record)> turnEntries = ResolveTurnEntries(projectedTurns, records);
        SessionTurnAccumulation turns = AccumulateSessionTurns(turnEntries, harnessId, pricing);
        List<CollectedRecord> rootRecords = ResolveSessionRootRecords(records, sessionSpanIds);

        List<Problem> extraProblems = [];
        List<CostBlock> reportedRecordBlocks = BuildReportedRecordBlocks(records);
        ReadTimeCostSummary? sessionReportedCost = reportedRecordBlocks.Count > 0
            ? AggregateCostBlocks(reportedRecordBlocks, CostBasis.Harness, extraProblems)
            : null;

        // A session whose records carry no tokens is priced from the usage the harness reported
        // for the whole session, per model; records with tokens keep pricing per turn.
        ReportedUsageCost? reportedUsageCost = ReportedSessionUsage.Price(session, records, pricing);
        if (reportedUsageCost is not null)
        {
            extraProblems.AddRange(reportedUsageCost.Problems);
        }

        ReadTimeCostSummary sessionPublishedCost = ResolveSessionPublishedCost(
            reportedUsageCost,
            turns.TurnPublishedBlocks,
            extraProblems);
        ReadTimeCostBasisMismatch? basisMismatch = ResolveSessionCostBasisMismatch(
            turns.ValuedTurnHarnessBlocks,
            turns.ValuedTurnPublishedBlocks,
            extraProblems);

        int requestCount = projectionRequestCount is > 0 ? projectionRequestCount.Value : rootRecords.Count;

        ReportedSessionUsageTotals? listUsageTotals = ReportedSessionUsage.Resolve(session, records);
        return new SessionListFigure(
            SessionKey: sessionKey,
            HarnessId: harnessId,
            Repo: session.Workspace?.Repository,
            Branch: session.Workspace?.Branch,
            TurnCount: turnEntries.Count,
            RequestCount: requestCount,
            TotalInput: listUsageTotals is not null ? listUsageTotals.CombinedInput : turns.TotalInput,
            TotalOutput: listUsageTotals is not null ? listUsageTotals.Output : turns.TotalOutput,
            ReportedCost: sessionReportedCost,
            PublishedCost: sessionPublishedCost,
            CostBasisMismatch: basisMismatch,
            Models: turns.Models,
            ProblemsCount: storedProblems.Count + extraProblems.Count,
            ReportedTotalTokens: listUsageTotals?.Total);
    }
}

internal sealed record SessionTurnAccumulation(
    List<CostBlock> TurnPublishedBlocks,
    List<CostBlock> ValuedTurnPublishedBlocks,
    List<CostBlock> ValuedTurnHarnessBlocks,
    List<string> Models,
    long? TotalInput,
    long? TotalOutput,
    long? TotalCacheRead,
    long? TotalCacheCreation,
    int CacheCreationTurns,
    List<ReadTimeTurnReconciliation> Reconciliation,
    int UnmeasuredInputTurns);

internal sealed record SessionToolAggregation(
    int ToolCallTotal,
    List<string> ToolsInvoked,
    Dictionary<string, int> InvCounts,
    Dictionary<string, int> ErrCounts,
    List<string> ToolsOffered,
    Dictionary<string, (long SchemaTokens, string? Server, HashSet<string> SpanIds)> DefStats,
    int ToolDefinitionRowCount);

/// <summary>One session's content-free figures with the detail page's tool and request rows.</summary>
internal sealed record SessionFigureSet(
    SessionSummaryFigure Summary,
    IReadOnlyList<ReadTimeSessionToolSummary> Tools,
    IReadOnlyList<ReadTimeSessionRequestSummary> Requests,
    IReadOnlyList<ReadTimeSessionServerSummary> Servers,
    IReadOnlyList<ReadTimeTurnReconciliation> Reconciliation,
    ReadTimeContextBucketSummary? FirstContextBucket,
    ReadTimeContextBucketSummary? LastContextBucket,
    UnusedSchemaRange? UnusedRange);
