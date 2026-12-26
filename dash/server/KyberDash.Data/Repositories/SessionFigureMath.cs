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
        IReadOnlyList<CollectedRecord> records)
    {
        Dictionary<string, CollectedRecord> bySpan = new(records.Count, StringComparer.Ordinal);
        foreach (CollectedRecord record in records)
        {
            bySpan[record.RecordId] = record;
        }

        if (projectedTurns.Count > 0)
        {
            List<(int Position, CollectedRecord Record)> resolved = new(projectedTurns.Count);
            foreach (StoredSessionTurn turn in projectedTurns)
            {
                if (bySpan.TryGetValue(turn.SpanId, out CollectedRecord? record))
                {
                    resolved.Add((turn.Position, record));
                }
            }

            return resolved;
        }

        List<CollectedRecord> llmRecords =
        [
            .. records
                .Where(static r => r.Op == RecordOp.LlmInvoke)
                .OrderBy(static r => r.StartedAt)
                .ThenBy(static r => r.RecordId, StringComparer.Ordinal),
        ];

        List<(int Position, CollectedRecord Record)> fallback = new(llmRecords.Count);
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
        foreach (string requestSpanId in requestSpanIds)
        {
            HashSet<string> subtree = CollectDescendantSpanIds(requestSpanId, childrenByParent);
            List<CollectedRecord> ownedTurns = [];
            foreach ((int _, CollectedRecord turnRecord) in turnEntries)
            {
                if (subtree.Contains(turnRecord.RecordId))
                {
                    ownedTurns.Add(turnRecord);
                }
            }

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
}
