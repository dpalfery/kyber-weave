using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Harnesses.Otlp;
using KyberDash.Domain;

namespace KyberDash.Application;

/// <summary>Gives the turns of a local model the context size the model is loaded with.</summary>
internal static class LoadedContextWindows
{
    /// <summary>
    /// Returns <paramref name="batches"/> with the loaded size on each model call whose provider is LM Studio. It
    /// replaces a size the tool sent: that one is configured by hand, and the server runs the model with its own. A turn
    /// of another provider is never asked about, because a remote service can serve a model of the same name.
    /// </summary>
    /// <param name="batches">Batches about to be written.</param>
    /// <param name="records">Records the batches were built from, which still name the provider.</param>
    /// <param name="loadedModels">Sizes the local server has its models loaded with, or <see langword="null"/> to ask none.</param>
    /// <returns>The batches to write.</returns>
    public static IReadOnlyList<CollectedBatch> Apply(
        IReadOnlyList<CollectedBatch> batches,
        IReadOnlyList<CanonicalRecord> records,
        ILoadedModelSizes? loadedModels)
    {
        if (loadedModels is null)
        {
            return batches;
        }

        // A batch keeps the first of the records that share an id, so only that one's provider counts.
        HashSet<string> localTurns = records
            .DistinctBy(static record => record.SpanId, StringComparer.Ordinal)
            .Where(static record => IsLmStudioTurn(record))
            .Select(static record => record.SpanId)
            .ToHashSet(StringComparer.Ordinal);
        return localTurns.Count == 0
            ? batches
            : [.. batches.Select(batch => batch with { Records = [.. batch.Records.Select(record => WithLoadedSize(record, localTurns, loadedModels))] })];
    }

    private static bool IsLmStudioTurn(CanonicalRecord record) =>
        string.Equals(record.Op, "llm.invoke", StringComparison.Ordinal)
        && SafeAttributeText.ReadFirst(record.Raw, [OtlpSpanNative.OpenCodeModelProviderKey]) is string provider
        && OtlpSpanNative.LmStudioProviders.Contains(provider.Trim());

    private static CollectedRecord WithLoadedSize(CollectedRecord record, HashSet<string> localTurns, ILoadedModelSizes loadedModels) =>
        localTurns.Contains(record.RecordId)
        && !string.IsNullOrWhiteSpace(record.Model)
        && loadedModels.Find(record.Model.Trim(), record.EndedAt ?? record.StartedAt) is { Tokens: > 0 } size
            ? record with { Signals = (record.Signals ?? new CollectedRecordSignals(null, null, null, null)) with { ReportedContextWindow = size } }
            : record;
}
