using KyberDash.Contracts.Repositories;
using KyberDash.Domain;

namespace KyberDash.Contracts.Services;

/// <summary>
/// Bounded OTLP ingest buffer: admits decoded spans, logs, and metrics subject to per-batch and
/// backlog ceilings, then flushes them into the relational store.
/// </summary>
public interface IBoundedIngestWriter
{
    /// <summary>Total accounted bytes currently queued or in flight to the store.</summary>
    long PendingBytes { get; }

    /// <summary>Total queued plus in-flight spans, logs, and metrics combined.</summary>
    int PendingItems { get; }

    /// <summary>Attempts to enqueue decoded <paramref name="spans"/> accounting <paramref name="wireBytes"/>.</summary>
    IngestAdmissionResult TryEnqueueSpans(IReadOnlyList<OtlpSpan> spans, long wireBytes);

    /// <summary>Attempts to enqueue decoded <paramref name="logs"/> accounting <paramref name="wireBytes"/>.</summary>
    IngestAdmissionResult TryEnqueueLogs(IReadOnlyList<OtlpLog> logs, long wireBytes);

    /// <summary>Attempts to enqueue decoded <paramref name="metrics"/> accounting <paramref name="wireBytes"/>.</summary>
    IngestAdmissionResult TryEnqueueMetrics(IReadOnlyList<OtlpMetric> metrics, long wireBytes);

    /// <summary>
    /// Drains queued spans, logs, and metrics into <paramref name="relationalWriter"/> and
    /// <paramref name="operationalStore"/> in bounded batches.
    /// </summary>
    /// <returns>Aggregate ingest outcome and the number of metric points written.</returns>
    (IngestOutcome Outcome, int MetricPointsWritten) FlushRelational(
        IRelationalStoreWriter writer,
        IOperationalStore operationalStore);
}
