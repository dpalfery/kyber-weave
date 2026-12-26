using KyberDash.Contracts.Repositories;
using KyberDash.Domain;

namespace KyberDash.Data.Repositories;

/// <summary>
/// Tool and tool-server figures computed from a session's schema projection and its invocation counts.
/// The relational stores share this arithmetic, but each reads its own inputs, so a change to what one
/// store loads can still make its figures differ.
/// </summary>
internal static class ToolFigureMath
{
    /// <summary>Summarizes each tool: ranked tools first, then other definitions by schema cost, then tools that were only invoked.</summary>
    internal static List<ReadTimeSessionToolSummary> BuildToolSummaries(
        StoredSessionProjection? projection,
        int turnCount,
        IReadOnlyDictionary<string, (long SchemaTokens, string? Server, HashSet<string> SpanIds)> defStats,
        IReadOnlyList<string> toolsInvoked,
        IReadOnlyDictionary<string, int> invCounts,
        IReadOnlyDictionary<string, int> errCounts)
    {
        List<ReadTimeSessionToolSummary> result = [];
        HashSet<string> seenNames = new(StringComparer.Ordinal);

        if (projection?.Schema is not null)
        {
            foreach (StoredSchemaRankedTool ranked in projection.Schema.RankedTools)
            {
                _ = seenNames.Add(ranked.ToolName);
                bool hasDef = defStats.TryGetValue(ranked.ToolName, out (long SchemaTokens, string? Server, HashSet<string> SpanIds) def);
                long schemaTokens = hasDef ? def.SchemaTokens : 0L;
                string? server = ranked.ServerName ?? (hasDef ? def.Server : null);
                int invocations = invCounts.GetValueOrDefault(ranked.ToolName);
                int errors = errCounts.GetValueOrDefault(ranked.ToolName);
                int turnsResident = hasDef && schemaTokens > 0 && ranked.CostTokens >= schemaTokens
                    ? (int)Math.Min(int.MaxValue, Math.Max(def.SpanIds.Count, ranked.CostTokens / schemaTokens))
                    : (turnCount > 0 ? turnCount : (hasDef ? def.SpanIds.Count : 0));
                result.Add(new ReadTimeSessionToolSummary(
                    Name: ranked.ToolName,
                    Server: server,
                    SchemaTokens: schemaTokens,
                    Invocations: invocations,
                    TurnsResident: turnsResident,
                    Errors: errors,
                    TotalSchemaCost: ranked.CostTokens,
                    Invoked: ranked.Invoked || invocations > 0));
            }
        }

        List<ReadTimeSessionToolSummary> remainingDefinitions = [];
        foreach (KeyValuePair<string, (long SchemaTokens, string? Server, HashSet<string> SpanIds)> kv in defStats)
        {
            if (!seenNames.Add(kv.Key))
            {
                continue;
            }

            int turnsResident = turnCount > 0 ? turnCount : kv.Value.SpanIds.Count;
            long totalSchemaCost = kv.Value.SchemaTokens * turnsResident;
            int invocations = invCounts.GetValueOrDefault(kv.Key);
            int errors = errCounts.GetValueOrDefault(kv.Key);
            remainingDefinitions.Add(new ReadTimeSessionToolSummary(
                Name: kv.Key,
                Server: kv.Value.Server,
                SchemaTokens: kv.Value.SchemaTokens,
                Invocations: invocations,
                TurnsResident: turnsResident,
                Errors: errors,
                TotalSchemaCost: totalSchemaCost,
                Invoked: invocations > 0));
        }

        remainingDefinitions.Sort(static (left, right) =>
        {
            int cmp = right.TotalSchemaCost.CompareTo(left.TotalSchemaCost);
            return cmp != 0 ? cmp : string.CompareOrdinal(left.Name, right.Name);
        });
        result.AddRange(remainingDefinitions);

        foreach (string invokedName in toolsInvoked)
        {
            if (!seenNames.Add(invokedName))
            {
                continue;
            }

            result.Add(new ReadTimeSessionToolSummary(
                Name: invokedName,
                Server: null,
                SchemaTokens: 0L,
                Invocations: invCounts.GetValueOrDefault(invokedName),
                TurnsResident: 0,
                Errors: errCounts.GetValueOrDefault(invokedName),
                TotalSchemaCost: 0L,
                Invoked: true));
        }

        return result;
    }

    /// <summary>Summarizes tools per server: the projection's servers first, then the others by schema cost.</summary>
    internal static List<ReadTimeSessionServerSummary> BuildServerSummaries(
        StoredSessionProjection? projection,
        IReadOnlyList<ReadTimeSessionToolSummary> tools)
    {
        List<string> orderedServers = [];
        HashSet<string> seenServers = new(StringComparer.Ordinal);

        if (projection?.Schema is not null)
        {
            foreach (StoredSchemaServerTokens server in projection.Schema.Servers)
            {
                if (seenServers.Add(server.ServerName))
                {
                    orderedServers.Add(server.ServerName);
                }
            }
        }

        Dictionary<string, long> remainingByCost = new(StringComparer.Ordinal);
        foreach (ReadTimeSessionToolSummary tool in tools)
        {
            if (tool.Server is null || seenServers.Contains(tool.Server))
            {
                continue;
            }

            remainingByCost[tool.Server] = remainingByCost.GetValueOrDefault(tool.Server) + tool.TotalSchemaCost;
        }

        foreach (KeyValuePair<string, long> pair in remainingByCost
            .OrderByDescending(static kv => kv.Value)
            .ThenBy(static kv => kv.Key, StringComparer.Ordinal))
        {
            if (seenServers.Add(pair.Key))
            {
                orderedServers.Add(pair.Key);
            }
        }

        List<ReadTimeSessionServerSummary> summaries = new(orderedServers.Count);
        foreach (string server in orderedServers)
        {
            int toolCount = 0;
            long schemaTokens = 0;
            int invocations = 0;
            int unusedTools = 0;
            long unusedCost = 0;

            foreach (ReadTimeSessionToolSummary tool in tools)
            {
                if (!string.Equals(tool.Server, server, StringComparison.Ordinal))
                {
                    continue;
                }

                toolCount++;
                schemaTokens += tool.SchemaTokens;
                invocations += tool.Invocations;
                if (!tool.Invoked)
                {
                    unusedTools++;
                    unusedCost += tool.TotalSchemaCost;
                }
            }

            summaries.Add(new ReadTimeSessionServerSummary(
                Server: server,
                IsMcp: true,
                Tools: toolCount,
                SchemaTokens: schemaTokens,
                Invocations: invocations,
                UnusedTools: unusedTools,
                UnusedCost: unusedCost));
        }

        return summaries;
    }

    /// <summary>Prices the unused tool-schema residencies, or returns them unpriced when the model has no rate.</summary>
    internal static UnusedSchemaRange? ResolveUnusedRange(
        StoredSessionProjection? projection,
        string harnessId,
        IReadOnlyList<string> models,
        IModelPricingLookup? pricing)
    {
        if (projection?.Schema?.UnusedTokenResidencies is not long residencies)
        {
            return null;
        }

        string? primaryModel = models.Count > 0 ? models[0] : null;
        if (!string.IsNullOrEmpty(primaryModel))
        {
            UnusedSchemaRange? resolved = CanonPricing.IsCopilotHarness(harnessId)
                ? ResolveCopilotUnusedRange(primaryModel, residencies)
                : CanonPricing.IsPublishedTableHarness(harnessId) && !CanonPricing.IsFlatRateModel(primaryModel)
                    ? ResolvePublishedUnusedRange(primaryModel, residencies, pricing)
                    : null;
            if (resolved is not null)
            {
                return resolved;
            }
        }

        return new UnusedSchemaRange(residencies, 0, residencies, null);
    }

    private static UnusedSchemaRange? ResolveCopilotUnusedRange(string primaryModel, long residencies)
    {
        if (CanonPricing.CopilotCreditsTable.PublishedRates is not null &&
            CanonPricing.CopilotCreditsTable.PublishedRates.TryGetValue(primaryModel, out TableRate? tableRate) &&
            tableRate.Billed)
        {
            RateTier? firstTier = tableRate.Tiers is { Count: > 0 } ? tableRate.Tiers[0] : null;
            double freshRate = firstTier?.InputRate ?? tableRate.InputRate;
            double cacheReadRate = (firstTier?.CacheReadRate ?? tableRate.CacheReadRate) ?? freshRate;
            if (freshRate > 0 || cacheReadRate > 0)
            {
                double cacheBound = (residencies * cacheReadRate) / CanonPricing.TokensPerMillion;
                double freshBound = (residencies * freshRate) / CanonPricing.TokensPerMillion;
                return new UnusedSchemaRange(
                    TokenResidencies: residencies,
                    Floor: Math.Min(cacheBound, freshBound),
                    Ceiling: Math.Max(cacheBound, freshBound),
                    Currency: CanonPricing.CopilotCreditsTable.Currency ?? "USD");
            }
        }

        return null;
    }

    private static UnusedSchemaRange? ResolvePublishedUnusedRange(
        string primaryModel,
        long residencies,
        IModelPricingLookup? pricing)
    {
        ModelCosts? costs = CanonPricing.GetModelCosts(primaryModel, pricing);
        if (costs is not null && (costs.InputCostPerToken > 0 || costs.CacheReadCostPerToken > 0))
        {
            double cacheRate = costs.CacheReadCostPerToken > 0 ? costs.CacheReadCostPerToken : costs.InputCostPerToken;
            double freshRate = costs.InputCostPerToken > 0 ? costs.InputCostPerToken : costs.CacheReadCostPerToken;
            double cacheBound = residencies * cacheRate;
            double freshBound = residencies * freshRate;
            return new UnusedSchemaRange(
                TokenResidencies: residencies,
                Floor: Math.Min(cacheBound, freshBound),
                Ceiling: Math.Max(cacheBound, freshBound),
                Currency: "USD");
        }

        return null;
    }

    /// <summary>Wraps a stored schema in the minimal projection the tool figures read, or returns null without one.</summary>
    internal static StoredSessionProjection? BuildSchemaProjection(string sessionKey, StoredSessionSchema? schema)
    {
        return schema is null
            ? null
            : new StoredSessionProjection(
                SessionId: sessionKey,
                Label: string.Empty,
                IsSubagent: false,
                SpanCount: 0,
                StartedAtUtc: string.Empty,
                EndedAtUtc: string.Empty,
                ParentSessionId: null,
                AgentName: null,
                IncludedInParent: false,
                RequestSpanIds: [],
                Turns: [],
                Schema: schema);
    }

    /// <summary>Returns the schema's server totals, or without a schema totals the tools' measured costs per server, largest first.</summary>
    internal static List<StoredSchemaServerTokens> BuildServerTokens(
        StoredSessionSchema? schema,
        IReadOnlyList<ReadTimeSessionToolSummary> tools)
    {
        List<StoredSchemaServerTokens> byServer = [];
        if (schema is not null)
        {
            foreach (StoredSchemaServerTokens server in schema.Servers)
            {
                byServer.Add(new StoredSchemaServerTokens(server.ServerName, server.Tokens));
            }
        }
        else
        {
            // The unmeasured ranking's rollup, priced from the tool rows themselves the way the
            // display layer derives it today: rows carrying a server and a measured cost, largest
            // cost first.
            Dictionary<string, long> totals = new(StringComparer.Ordinal);
            foreach (ReadTimeSessionToolSummary tool in tools)
            {
                if (tool.Server is null || tool.TotalSchemaCost <= 0)
                {
                    continue;
                }

                totals[tool.Server] = totals.GetValueOrDefault(tool.Server) + tool.TotalSchemaCost;
            }

            byServer.AddRange(totals
                .OrderByDescending(static kv => kv.Value)
                .ThenBy(static kv => kv.Key, StringComparer.Ordinal)
                .Select(static kv => new StoredSchemaServerTokens(kv.Key, kv.Value)));
        }

        return byServer;
    }

    /// <summary>Returns the largest tool cost, the total cost, and how many tools were never invoked.</summary>
    internal static (long? MaxCost, long ResidentCostTotal, int UnusedCount) SummarizeTools(
        IReadOnlyList<ReadTimeSessionToolSummary> tools)
    {
        long? maxCost = null;
        long residentCostTotal = 0;
        int unusedCount = 0;
        foreach (ReadTimeSessionToolSummary tool in tools)
        {
            if (!maxCost.HasValue || tool.TotalSchemaCost > maxCost.Value)
            {
                maxCost = tool.TotalSchemaCost;
            }

            residentCostTotal += tool.TotalSchemaCost;
            if (!tool.Invoked)
            {
                unusedCount++;
            }
        }

        return (maxCost, residentCostTotal, unusedCount);
    }
}
