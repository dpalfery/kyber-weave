using System.Globalization;
using System.Text.Json;
using KyberDash.Contracts.Repositories;
using KyberDash.Contracts.Services;
using KyberDash.Core.Exceptions;
using KyberDash.Domain;

namespace KyberDash.Application;

/// <summary>
/// OTLP admission and flushing: decodes JSON or Protobuf signal payloads, enforces the per-request
/// and backlog byte ceilings, and flushes queued telemetry into the canonical store.
/// </summary>
/// <remarks>
/// Admission returns the HTTP status the receiver should answer with (<c>200</c>, <c>413</c> for an
/// oversize payload, <c>503</c> with <c>Retry-After</c> when the backlog is full) instead of throwing,
/// so the transport layer stays free of policy. Pausing does not drop data: it flushes what is queued
/// and refuses new admissions until the pause ends.
/// <para>
/// A person's pause and a clean's pause are two flags, and ingestion runs only when neither is set. With one shared
/// flag the end of a clean also ended a pause the person had asked for. When a pause returns, everything admitted
/// before it is written and nothing more is admitted, so a wipe that starts then meets no late write.
/// </para>
/// <para>
/// Admission only queues; <see cref="FlushPending"/> is the only writer. Nothing else drives it
/// between a request and shutdown, so a flush runs on <see cref="FlushInterval"/>, and an admission
/// wakes it at once when it is idle. Without that timer accepted telemetry sat in the queue until
/// the process exited, invisible to every reader of the store.
/// </para>
/// </remarks>
public class OtlpCollectorService : IOtlpCollectorService, IDisposable
{
    /// <summary><c>Retry-After</c> seconds advertised while ingestion is paused.</summary>
    public const int PauseRetryAfterSeconds = 5;

    /// <summary>How long accepted telemetry may wait in the queue before it is written to the store.</summary>
    public static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(2);

    private readonly IBoundedIngestWriter writer;
    private readonly IRelationalStoreWriter relationalWriter;
    private readonly IOperationalStore operationalStore;
    private readonly long maxBodyBytes;
    private readonly TimeProvider timeProvider;
    private readonly Lock stateGate = new();
    private readonly CancellationTokenSource flushShutdown = new();
    private readonly SemaphoreSlim flushWake = new(0, 1);
    private const int FailureWindowCapacity = 1024;

    private readonly Queue<DateTimeOffset> failureTimes = new();
    private Task? flushLoop;
    private bool pausedByPerson;
    private bool pausedForClean;
    private string? lastAcceptedAt;
    private string? lastErrorCode;
    private string? lastError;
    private string? lastErrorAt;

    /// <summary>
    /// Initializes a new <see cref="OtlpCollectorService"/>.
    /// </summary>
    /// <param name="relationalWriter">Relational store writer receiving mapped log batches and diagnostic problems.</param>
    /// <param name="operationalStore">Operational store receiving quarantined spans, metric points, and ingest audit rows.</param>
    /// <param name="writer">Bounded ingest buffer queueing admitted telemetry for flush; owns the ingestion service.</param>
    /// <param name="options">Composition options carrying the payload ceiling.</param>
    /// <param name="timeProvider">Clock supplying failure and last-accepted timestamps; defaults to <see cref="TimeProvider.System"/>.</param>
    public OtlpCollectorService(
        IRelationalStoreWriter relationalWriter,
        IOperationalStore operationalStore,
        IBoundedIngestWriter writer,
        DashOptions options,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(relationalWriter);
        ArgumentNullException.ThrowIfNull(operationalStore);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(options);

        this.relationalWriter = relationalWriter;
        this.operationalStore = operationalStore;
        this.writer = writer;
        this.timeProvider = timeProvider ?? TimeProvider.System;
        maxBodyBytes = options.MaxOtlpBodyBytes > 0 ? options.MaxOtlpBodyBytes : OtlpCollector.DefaultMaxBodyBytes;
    }

    /// <inheritdoc />
    public long PendingBytes => writer.PendingBytes;

    /// <inheritdoc />
    public int PendingCount => writer.PendingItems;

    /// <inheritdoc />
    public bool IsPaused
    {
        get
        {
            lock (stateGate)
            {
                return pausedByPerson || pausedForClean;
            }
        }
    }

    /// <inheritdoc />
    public event EventHandler? StoreUpdated;

    /// <inheritdoc />
    public string? LastAcceptedAt
    {
        get
        {
            lock (stateGate)
            {
                return lastAcceptedAt;
            }
        }
    }

    /// <inheritdoc />
    public string? LastErrorCode
    {
        get
        {
            lock (stateGate)
            {
                return lastErrorCode;
            }
        }
    }

    /// <inheritdoc />
    public string? LastError
    {
        get
        {
            lock (stateGate)
            {
                return lastError;
            }
        }
    }

    /// <inheritdoc />
    public string? LastErrorAt
    {
        get
        {
            lock (stateGate)
            {
                return lastErrorAt;
            }
        }
    }

    /// <inheritdoc />
    public int CountFailuresSince(DateTimeOffset cutoff)
    {
        lock (stateGate)
        {
            PruneFailures(FailureRetentionCutoff(cutoff, timeProvider.GetUtcNow()));
            int count = 0;
            foreach (DateTimeOffset at in failureTimes)
            {
                if (at >= cutoff)
                    count++;
            }

            return count;
        }
    }

    /// <summary>Maximum request payload bytes accepted on any signal path.</summary>
    public long MaxBodyBytes => maxBodyBytes;

    /// <inheritdoc />
    public IngestAdmissionResult AdmitTraces(ReadOnlyMemory<byte> payload, string contentType) =>
        Admit(payload, contentType, "traces");

    /// <inheritdoc />
    public IngestAdmissionResult AdmitLogs(ReadOnlyMemory<byte> payload, string contentType) =>
        Admit(payload, contentType, "logs");

    /// <inheritdoc />
    public IngestAdmissionResult AdmitMetrics(ReadOnlyMemory<byte> payload, string contentType) =>
        Admit(payload, contentType, "metrics");

    /// <inheritdoc />
    public void PauseIngestion()
    {
        lock (stateGate)
        {
            pausedByPerson = true;
        }

        _ = FlushQueue();
    }

    /// <inheritdoc />
    public void ResumeIngestion()
    {
        lock (stateGate)
        {
            pausedByPerson = false;
        }
    }

    /// <inheritdoc />
    public void PauseForClean()
    {
        lock (stateGate)
        {
            pausedForClean = true;
        }

        _ = FlushQueue();
    }

    /// <inheritdoc />
    public void ResumeAfterClean()
    {
        lock (stateGate)
        {
            pausedForClean = false;
        }
    }

    /// <summary>Decodes and admits one payload, then flushes the queue synchronously (legacy request path).</summary>
    /// <param name="payload">Raw request body.</param>
    /// <param name="contentType">Request content type, with or without parameters.</param>
    /// <returns>Admission result carrying the HTTP status the receiver should answer with.</returns>
    /// <exception cref="OtlpPayloadTooLargeException">The payload exceeds <see cref="MaxBodyBytes"/>.</exception>
    /// <exception cref="OtlpDecodeException">The payload is malformed or not OTLP.</exception>
    /// <exception cref="NotSupportedException">The content type names neither JSON nor Protobuf.</exception>
    public IngestAdmissionResult AdmitAndFlush(ReadOnlyMemory<byte> payload, string contentType)
    {
        IngestAdmissionResult admission = Admit(payload, contentType, signal: null);
        if (!admission.Accepted)
        {
            return admission;
        }

        FlushPending();
        return admission;
    }

    /// <summary>Starts the background flush loop that turns admitted telemetry into store rows.</summary>
    /// <remarks>
    /// Safe to call more than once: the second call is a no-op. A collector used only through
    /// <see cref="FlushPending"/> (as the collector's own tests do) works the same with or
    /// without the loop, because both run the same <see cref="FlushPending"/>.
    /// </remarks>
    public void Start()
    {
        lock (stateGate)
        {
            flushLoop ??= Task.Run(FlushLoopAsync);
        }
    }

    /// <summary>Stops the flush loop, writes whatever it still holds, and releases its wait handles.</summary>
    /// <returns>A task that completes once the collector is stopped.</returns>
    public async ValueTask StopAsync()
    {
        Task? loop;
        lock (stateGate)
        {
            loop = flushLoop;
            flushLoop = null;
        }

        if (loop is not null)
        {
            await flushShutdown.CancelAsync().ConfigureAwait(false);
            try
            {
                await loop.ConfigureAwait(false);
            }
            // slopwatch-ignore: SW003 flush loop ends by cancellation after StopAsync cancels its shutdown token
            catch (OperationCanceledException)
            {
            }
        }

        // The loop has stopped, so this is the only writer now and the last flush cannot race it.
        FlushPending();
        flushWake.Dispose();
        flushShutdown.Dispose();
    }

    /// <summary>Releases the wait handles the service owns.</summary>
    /// <remarks>
    /// <see cref="StopAsync"/> is the shutdown path: it stops the flush loop, writes the last batch,
    /// and releases the same handles, whose second disposal is a no-op. A collector whose loop was
    /// never started releases its handles through this instead.
    /// </remarks>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            flushWake.Dispose();
            flushShutdown.Dispose();
        }
    }

    /// <summary>Wakes the flush loop without blocking the request that admitted the telemetry.</summary>
    private void WakeFlushLoop()
    {
        if (flushLoop is null || flushShutdown.IsCancellationRequested)
            return;

        try
        {
            _ = flushWake.Release();
        }
        // slopwatch-ignore: SW003 already-pending flush wake is enough; semaphore full means loop is already owed a flush
        catch (SemaphoreFullException)
        {
            // A flush is already owed: the loop reads newest-only, so one pending wake is enough.
        }
    }

    private async Task FlushLoopAsync()
    {
        CancellationToken stopping = flushShutdown.Token;
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                await flushWake.WaitAsync(FlushInterval, stopping).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                FlushPending();
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // A failed write must not kill the loop: the rows stay queued for the next tick,
                // and the receiving surfaces report the failure through the store they read.
                await Console.Error.WriteLineAsync(
                    $"kyberdash: OTLP flush failed; the batch stays queued: {exception.Message}").ConfigureAwait(false);
            }
        }
    }

    /// <summary>Admits <paramref name="payload"/> for one signal without decoding when it is paused or oversize.</summary>
    /// <param name="payload">Raw request body.</param>
    /// <param name="contentType">Request content type, with or without parameters.</param>
    /// <param name="signal">Signal name used for the decode step, or <see langword="null"/> to sniff the JSON shape.</param>
    /// <returns>Admission result.</returns>
    private IngestAdmissionResult Admit(ReadOnlyMemory<byte> payload, string contentType, string? signal)
    {
        if (IsPaused)
        {
            return RefusedWhilePaused();
        }

        if (payload.Length > maxBodyBytes)
        {
            string message = string.Create(
                CultureInfo.InvariantCulture,
                $"OTLP payload of {payload.Length} bytes exceeds the {maxBodyBytes} byte limit.");
            NoteFailure("OTLP_PAYLOAD_TOO_LARGE", message);
            return new IngestAdmissionResult(false, 413, null, message);
        }

        bool isJson = IsJsonContentType(contentType);
        if (!isJson && !IsProtobufContentType(contentType))
        {
            throw new NotSupportedException(string.Create(
                CultureInfo.InvariantCulture,
                $"OTLP content type '{contentType}' is not supported: use application/json or application/x-protobuf."));
        }

        int max = (int)Math.Min(maxBodyBytes, int.MaxValue);
        int wireBytes = payload.Length;
        string? resolvedSignal = signal ?? SniffJsonSignal(payload.Span);

        IngestAdmissionResult admission;
        try
        {
            admission = resolvedSignal switch
            {
                "logs" => EnqueueUnlessPaused(
                    writer.TryEnqueueLogs,
                    isJson ? OtlpCollector.DecodeLogsJson(payload.Span, max) : OtlpCollector.DecodeLogsProtobuf(payload.Span, max),
                    wireBytes),
                "metrics" => EnqueueUnlessPaused(
                    writer.TryEnqueueMetrics,
                    isJson ? OtlpCollector.DecodeMetricsJson(payload.Span, max) : OtlpCollector.DecodeMetricsProtobuf(payload.Span, max),
                    wireBytes),
                _ => EnqueueUnlessPaused(
                    writer.TryEnqueueSpans,
                    isJson ? OtlpCollector.DecodeTracesJson(payload.Span, max) : OtlpCollector.DecodeTracesProtobuf(payload.Span, max),
                    wireBytes),
            };
        }
        catch (Exception ex) when (ex is OtlpDecodeException or OtlpPayloadTooLargeException)
        {
            NoteFailure(ex is OtlpDecodeException ? "OTLP_MALFORMED_PAYLOAD" : "OTLP_PAYLOAD_TOO_LARGE", ex.Message);
            throw;
        }

        // A pause is administrative, not a failed batch. Oversize and backlog rejections are.
        if (!admission.Accepted && admission.HttpStatusCode != 503)
            NoteFailure(admission.HttpStatusCode == 413 ? "OTLP_PAYLOAD_TOO_LARGE" : "OTLP_REJECTED", admission.ErrorMessage ?? "rejected");

        // The exporter already has its 2xx, so this only shortens the wait before the rows are
        // readable; the periodic flush would catch it either way.
        if (admission.Accepted)
            WakeFlushLoop();

        return admission;
    }

    /// <summary>
    /// Queues decoded telemetry unless a pause started while it was decoding. The check and the queueing share the
    /// lock a pause takes, so whatever gets in is there for the pause's own flush.
    /// </summary>
    private IngestAdmissionResult EnqueueUnlessPaused<T>(
        Func<IReadOnlyList<T>, long, IngestAdmissionResult> enqueue,
        IReadOnlyList<T> decoded,
        long wireBytes)
    {
        lock (stateGate)
        {
            return IsPaused ? RefusedWhilePaused() : enqueue(decoded, wireBytes);
        }
    }

    private static IngestAdmissionResult RefusedWhilePaused() =>
        new(false, 503, PauseRetryAfterSeconds, "OTLP receiver paused; retry");

    /// <summary>
    /// Earliest timestamp a failure count keeps. A wider requested window is kept whole.
    /// A narrower one does not erase the five-minute history coverage reads next.
    /// </summary>
    /// <param name="requestedCutoff">The start of the window the caller asked to count.</param>
    /// <param name="utcNow">The clock reading for this count.</param>
    /// <returns>The oldest timestamp that remains queued after the count.</returns>
    public static DateTimeOffset FailureRetentionCutoff(DateTimeOffset requestedCutoff, DateTimeOffset utcNow)
    {
        DateTimeOffset fiveMinutes = utcNow.AddMinutes(-5);
        return requestedCutoff < fiveMinutes ? requestedCutoff : fiveMinutes;
    }

    private void PruneFailures(DateTimeOffset cutoff)
    {
        while (failureTimes.Count > 0 && failureTimes.Peek() < cutoff)
            _ = failureTimes.Dequeue();
    }

    /// <summary>Records one rejected batch so coverage can count a real five-minute window.</summary>
    private void NoteFailure(string code, string message)
    {
        lock (stateGate)
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            failureTimes.Enqueue(now);
            while (failureTimes.Count > FailureWindowCapacity)
                _ = failureTimes.Dequeue();

            lastErrorCode = code;
            lastError = message;
            lastErrorAt = now.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        }
    }

    /// <inheritdoc />
    /// <remarks>Drains the queue into the relational store and raises <see cref="StoreUpdated"/> when anything landed.</remarks>
    public int FlushPending() => writer.PendingItems == 0 ? 0 : FlushQueue();

    /// <summary>
    /// Writes what is queued, after any flush that is already running. A pause calls this even when nothing counts as
    /// pending: a running flush lowers that count before its last store writes.
    /// </summary>
    private int FlushQueue()
    {
        (IngestOutcome outcome, int metricPointsWritten) = writer.FlushRelational(relationalWriter, operationalStore);
        int flushed = outcome.Accepted + outcome.Quarantined + outcome.Rejected + metricPointsWritten;
        if (flushed == 0)
        {
            return 0;
        }

        lock (stateGate)
        {
            lastAcceptedAt = timeProvider.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        }

        StoreUpdated?.Invoke(this, EventArgs.Empty);
        return flushed;
    }

    private static bool IsJsonContentType(string? contentType) =>
        string.Equals(OtlpMediaType.Parse(contentType), "application/json", StringComparison.OrdinalIgnoreCase);

    private static bool IsProtobufContentType(string? contentType)
    {
        string? mediaType = OtlpMediaType.Parse(contentType);
        return string.Equals(mediaType, "application/x-protobuf", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mediaType, "application/protobuf", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Picks the signal from the top-level JSON property when the caller did not name one, matching the
    /// three OTLP export request shapes.
    /// </summary>
    private static string? SniffJsonSignal(ReadOnlySpan<byte> payload)
    {
        try
        {
            Utf8JsonReader reader = new(payload);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
                return null;

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                    break;

                if (reader.TokenType != JsonTokenType.PropertyName)
                    continue;

                // Only a top-level property name decides the signal; a value that merely mentions
                // one of these names (for example in an attribute) must not.
                string? name = reader.GetString();
                if (string.Equals(name, "resourceLogs", StringComparison.Ordinal))
                    return "logs";
                if (string.Equals(name, "resourceMetrics", StringComparison.Ordinal))
                    return "metrics";

                reader.Skip();
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }
}
