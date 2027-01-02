using System.Buffers;
using System.Text;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Contracts.Services;
using KyberDash.Core.Exceptions;
using KyberDash.Data.Collector;
using KyberDash.Data.Collector.Sources;
using KyberDash.Data.Tests.Collector;
using KyberDash.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace KyberDash.Application.Tests;

/// <summary>
/// OTLP admission policy: payload ceilings, decode failures, pause/resume, backlog backpressure,
/// log mapping, metric persistence, DI wiring, and the store-changed signal against
/// <see cref="InMemoryRelationalStore"/>.
/// </summary>
public class OtlpCollectorServiceTests
{
    private const string CopilotTracePayload = """
        {
          "resourceSpans": [{
            "resource": { "attributes": [ { "key": "service.name", "value": { "stringValue": "copilot-host" } } ] },
            "scopeSpans": [{
              "scope": { "name": "test", "version": "1" },
              "spans": [{
                "traceId": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                "spanId": "1111111111111111",
                "name": "chat",
                "kind": "SPAN_KIND_CLIENT",
                "startTimeUnixNano": "1760000000000000000",
                "endTimeUnixNano": "1760000000100000000",
                "status": { "code": "STATUS_CODE_OK" },
                "attributes": [
                  { "key": "copilot_chat.chat_session_id", "value": { "stringValue": "sess-otlp" } },
                  { "key": "gen_ai.usage.input_tokens", "value": { "intValue": "100" } },
                  { "key": "gen_ai.usage.output_tokens", "value": { "intValue": "20" } }
                ]
              }]
            }]
          }]
        }
        """;

    private const string UnknownTracePayload = """
        {
          "resourceSpans": [{
            "resource": { "attributes": [ { "key": "service.name", "value": { "stringValue": "mystery-host" } } ] },
            "scopeSpans": [{
              "scope": { "name": "test", "version": "1" },
              "spans": [{
                "traceId": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                "spanId": "2222222222222222",
                "name": "mystery.op",
                "kind": "SPAN_KIND_INTERNAL",
                "startTimeUnixNano": "1760000000000000000",
                "endTimeUnixNano": "1760000000100000000",
                "status": { "code": "STATUS_CODE_OK" },
                "attributes": [
                  { "key": "mystery.key", "value": { "stringValue": "mystery-value" } }
                ]
              }]
            }]
          }]
        }
        """;

    [Fact]
    public async Task OversizePayloadIsRejectedWith413WithoutDecoding()
    {
        Harness harness = new(maxBodyBytes: 16);
        byte[] payload = Encoding.UTF8.GetBytes(CopilotTracePayload);

        IngestAdmissionResult result = harness.Collector.AdmitTraces(
            payload,
            "application/json");

        Assert.False(result.Accepted);
        Assert.Equal(413, result.HttpStatusCode);
        Assert.Contains("exceeds", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, harness.Store.CountRecords());
    }

    [Fact]
    public async Task MalformedJsonSurfacesAsADecodeFailure()
    {
        Harness harness = new();

        Assert.Throws<OtlpDecodeException>(() => harness.Collector.AdmitTraces(
            Encoding.UTF8.GetBytes("{\"resourceSpans\": 5}"),
            "application/json"));

        Assert.Equal(1, harness.Collector.CountFailuresSince(DateTimeOffset.UtcNow.AddMinutes(-5)));
        Assert.Equal("OTLP_MALFORMED_PAYLOAD", harness.Collector.LastErrorCode);
    }

    [Fact]
    public void WiderFailureWindowIsNotClippedToFiveMinutes()
    {
        DateTimeOffset now = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);

        Assert.Equal(now.AddMinutes(-10), OtlpCollectorService.FailureRetentionCutoff(now.AddMinutes(-10), now));
        Assert.Equal(now.AddMinutes(-5), OtlpCollectorService.FailureRetentionCutoff(now.AddMinutes(-1), now));
    }

    [Fact]
    public async Task FailureWindowStopsGrowingPastItsCap()
    {
        Harness harness = new();
        byte[] payload = Encoding.UTF8.GetBytes("{\"resourceSpans\": 5}");

        for (int i = 0; i < 1100; i++)
        {
            Assert.Throws<OtlpDecodeException>(() => harness.Collector.AdmitTraces(
            payload,
                "application/json"));
        }

        int counted = harness.Collector.CountFailuresSince(DateTimeOffset.UtcNow.AddMinutes(-5));
        Assert.Equal(1024, counted);
    }

    [Fact]
    public async Task UnsupportedContentTypeIsRefusedWithoutDecoding()
    {
        Harness harness = new();

        Assert.Throws<NotSupportedException>(() => harness.Collector.AdmitLogs(
            Encoding.UTF8.GetBytes("{}"),
            "text/plain"));
    }

    [Fact]
    public async Task AcceptedPayloadIsQueuedAndFlushedThroughIngestionService()
    {
        Harness harness = new();

        IngestAdmissionResult result = harness.Collector.AdmitTraces(
            Encoding.UTF8.GetBytes(CopilotTracePayload),
            "application/json; charset=utf-8");

        // Admission queues; the flush is what writes. Before a flush is owed, nothing has landed.
        Assert.True(result.Accepted);
        Assert.Equal(200, result.HttpStatusCode);
        Assert.Equal(1, harness.Collector.PendingCount);
        Assert.True(harness.Collector.PendingBytes > 0);
        Assert.Equal(0, harness.Store.CountRecords());

        int flushed = harness.Collector.FlushPending();

        Assert.Equal(1, flushed);
        Assert.Equal(0, harness.Collector.PendingCount);
        Assert.Equal(0, harness.Collector.PendingBytes);
        CollectedRecord? record = harness.Store.FindRecord("1111111111111111");
        Assert.NotNull(record);
        Assert.Equal("copilot", record.HarnessId);
        Assert.NotNull(harness.Collector.LastAcceptedAt);
    }

    /// <summary>
    /// The regression that made live capture invisible: nothing on the request path flushes, so
    /// accepted telemetry must reach the store from the running collector alone. Asserting the
    /// store write rather than the queue is deliberate: a queued batch satisfies every status-code
    /// assertion while a harness's spans never appear in any reader.
    /// </summary>
    [Fact]
    public async Task StartedCollectorFlushesAdmittedSpansWithoutAnExplicitFlush()
    {
        Harness harness = new();

        int storeUpdated = 0;
        harness.Collector.StoreUpdated += (_, _) => Interlocked.Increment(ref storeUpdated);
        harness.Collector.Start();

        try
        {
            IngestAdmissionResult result = harness.Collector.AdmitTraces(
                Encoding.UTF8.GetBytes(CopilotTracePayload),
                "application/json");
            Assert.True(result.Accepted);

            // The floor is the loop's own interval plus generous scheduling room; the wake on
            // admission normally lands it in milliseconds.
            DateTime deadline = DateTime.UtcNow + OtlpCollectorService.FlushInterval + TimeSpan.FromSeconds(10);
            // Wait for everything asserted below: the store write lands before the flush raises
            // StoreUpdated and drains the pending count, so waiting on the record alone races them.
            while ((harness.Store.CountRecords() == 0
                    || harness.Collector.PendingCount != 0
                    || Volatile.Read(ref storeUpdated) == 0)
                && DateTime.UtcNow < deadline)
                // slopwatch-ignore: SW004 20 ms poll waits for the background collector flush loop to store the record, drain pending count and raise StoreUpdated
                await Task.Delay(20, TestContext.Current.CancellationToken);

            Assert.NotNull(harness.Store.FindRecord("1111111111111111"));
            Assert.Equal(0, harness.Collector.PendingCount);
            Assert.True(Volatile.Read(ref storeUpdated) >= 1);
            Assert.NotNull(harness.Collector.LastAcceptedAt);
        }
        finally
        {
            await harness.Collector.StopAsync();
        }
    }

    [Fact]
    public async Task FlushRaisesStoreUpdatedExactlyOnceForABatchThatLanded()
    {
        Harness harness = new();

        int raised = 0;
        harness.Collector.StoreUpdated += (_, _) => raised++;

        harness.Collector.AdmitTraces(
            Encoding.UTF8.GetBytes(CopilotTracePayload),
            "application/json");
        _ = harness.Collector.FlushPending();

        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task FlushThatQuarantinesStillSignalsBecauseStoreStateChanged()
    {
        Harness harness = new();

        int raised = 0;
        harness.Collector.StoreUpdated += (_, _) => raised++;

        harness.Collector.AdmitTraces(
            Encoding.UTF8.GetBytes(UnknownTracePayload),
            "application/json");
        _ = harness.Collector.FlushPending();

        Assert.Equal(1, raised);
        Assert.Equal(0, harness.Collector.PendingCount);
        Assert.Equal(1, harness.Store.CountQuarantinedSpans());
    }

    [Fact]
    public async Task EmptyFlushRaisesNoStoreUpdatedAndKerpPendingAtZero()
    {
        Harness harness = new();

        int raised = 0;
        harness.Collector.StoreUpdated += (_, _) => raised++;

        int flushed = harness.Collector.FlushPending();

        Assert.Equal(0, flushed);
        Assert.Equal(0, raised);
        Assert.Equal(0, harness.Collector.PendingCount);
    }

    [Fact]
    public async Task PauseFlushesAndRefusesAdmissionUntilResumed()
    {
        Harness harness = new();

        harness.Collector.AdmitTraces(
            Encoding.UTF8.GetBytes(CopilotTracePayload),
            "application/json");

        harness.Collector.PauseIngestion();

        Assert.True(harness.Collector.IsPaused);
        Assert.Equal(0, harness.Collector.PendingCount);
        Assert.Equal(1, harness.Store.CountRecords());

        IngestAdmissionResult paused = harness.Collector.AdmitTraces(
            Encoding.UTF8.GetBytes(CopilotTracePayload),
            "application/json");
        Assert.False(paused.Accepted);
        Assert.Equal(503, paused.HttpStatusCode);
        Assert.Equal(OtlpCollectorService.PauseRetryAfterSeconds, paused.RetryAfterSeconds);

        harness.Collector.ResumeIngestion();
        Assert.False(harness.Collector.IsPaused);

        IngestAdmissionResult resumed = harness.Collector.AdmitTraces(
            Encoding.UTF8.GetBytes(CopilotTracePayload),
            "application/json");
        Assert.True(resumed.Accepted);
    }

    [Theory]
    [InlineData("traces", "{\"resourceSpans\":[]}", false)]
    [InlineData("traces", "{\"resourceSpans\":[]}", true)]
    [InlineData("logs", "{\"resourceLogs\":[]}", false)]
    [InlineData("logs", "{\"resourceLogs\":[]}", true)]
    [InlineData("metrics", "{\"resourceMetrics\":[]}", false)]
    [InlineData("metrics", "{\"resourceMetrics\":[]}", true)]
    public void TelemetryStillDecodingWhenAPauseStartsIsRefused(string signal, string json, bool pausedForClean)
    {
        Harness harness = new();
        using PayloadReadDuring payload = new(
            Encoding.UTF8.GetBytes(json),
            pausedForClean ? harness.Collector.PauseForClean : harness.Collector.PauseIngestion);

        IngestAdmissionResult result = signal switch
        {
            "traces" => harness.Collector.AdmitTraces(payload.Payload, "application/json"),
            "logs" => harness.Collector.AdmitLogs(payload.Payload, "application/json"),
            _ => harness.Collector.AdmitMetrics(payload.Payload, "application/json"),
        };

        Assert.True(harness.Collector.IsPaused);
        Assert.False(result.Accepted);
        Assert.Equal(503, result.HttpStatusCode);
        Assert.Equal(OtlpCollectorService.PauseRetryAfterSeconds, result.RetryAfterSeconds);
    }

    /// <summary>
    /// The queue counts as empty before a running flush has made its last store writes, so a pause that trusted the
    /// count would let a clean start under them. The queue's flush lock is what it has to wait for.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APauseWaitsForARunningFlushAlsoWhenNothingIsQueued(bool pausedForClean)
    {
        RecordingBoundedIngestWriter queue = new();
        InMemoryRelationalStore store = new();
        using OtlpCollectorService collector = new(store, store, queue, new DashOptions());

        if (pausedForClean)
        {
            collector.PauseForClean();
        }
        else
        {
            collector.PauseIngestion();
        }

        Assert.Equal(1, queue.FlushCalls);
    }

    [Fact]
    public async Task ExhaustedBacklogReturns503WithRetryAfter()
    {
        Harness harness = new(maxPendingBytes: 64);
        byte[] payload = Encoding.UTF8.GetBytes(CopilotTracePayload);
        Assert.True(payload.Length > 64);

        IngestAdmissionResult result = harness.Collector.AdmitTraces(
            payload,
            "application/json");

        Assert.False(result.Accepted);
        Assert.Equal(503, result.HttpStatusCode);
        Assert.Equal(BoundedIngestWriter.RetryAfterSeconds, result.RetryAfterSeconds);
    }

    [Fact]
    public void AdmitAndFlush_ThreeCodexToolResultLogs_WritesThreeToolCallsAndNoTurn()
    {
        Harness harness = new();

        IngestAdmissionResult result = harness.Collector.AdmitAndFlush(
            Encoding.UTF8.GetBytes("""
                {
                  "resourceLogs": [{
                    "resource": { "attributes": [{ "key": "service.name", "value": { "stringValue": "codex_cli_rs" } }] },
                    "scopeLogs": [{
                      "scope": { "name": "codex.otel", "version": "1.0" },
                      "logRecords": [
                        {
                          "timeUnixNano": "1760000000000000000",
                          "traceId": "0102030405060708090a0b0c0d0e0f10",
                          "spanId": "aabbccddeeff0101",
                          "body": { "stringValue": "Codex tool result 1" },
                          "attributes": [
                            { "key": "event.name", "value": { "stringValue": "codex.tool_result" } },
                            { "key": "conversation.id", "value": { "stringValue": "sess-codex-tools" } },
                            { "key": "tool_name", "value": { "stringValue": "shell" } },
                            { "key": "call_id", "value": { "stringValue": "sess-codex-tools_call_1" } },
                            { "key": "success", "value": { "boolValue": true } },
                            { "key": "duration_ms", "value": { "intValue": "120" } },
                            { "key": "output", "value": { "stringValue": "ok" } }
                          ]
                        },
                        {
                          "timeUnixNano": "1760000000001000000",
                          "traceId": "0102030405060708090a0b0c0d0e0f10",
                          "spanId": "aabbccddeeff0102",
                          "body": { "stringValue": "Codex tool result 2" },
                          "attributes": [
                            { "key": "event.name", "value": { "stringValue": "codex.tool_result" } },
                            { "key": "conversation.id", "value": { "stringValue": "sess-codex-tools" } },
                            { "key": "tool_name", "value": { "stringValue": "apply_patch" } },
                            { "key": "call_id", "value": { "stringValue": "sess-codex-tools_call_2" } },
                            { "key": "success", "value": { "boolValue": true } },
                            { "key": "duration_ms", "value": { "intValue": "80" } },
                            { "key": "output", "value": { "stringValue": "ok" } }
                          ]
                        },
                        {
                          "timeUnixNano": "1760000000002000000",
                          "traceId": "0102030405060708090a0b0c0d0e0f10",
                          "spanId": "aabbccddeeff0103",
                          "body": { "stringValue": "Codex tool result 3" },
                          "attributes": [
                            { "key": "event.name", "value": { "stringValue": "codex.tool_result" } },
                            { "key": "conversation.id", "value": { "stringValue": "sess-codex-tools" } },
                            { "key": "tool_name", "value": { "stringValue": "shell" } },
                            { "key": "call_id", "value": { "stringValue": "sess-codex-tools_call_3" } },
                            { "key": "success", "value": { "boolValue": true } },
                            { "key": "duration_ms", "value": { "intValue": "60" } },
                            { "key": "output", "value": { "stringValue": "ok" } }
                          ]
                        }
                      ]
                    }]
                  }]
                }
                """),
            "application/json");

        Assert.True(result.Accepted);

        IReadOnlyList<StoredToolCall> toolCalls = harness.Store.ToolCalls(sessionKey: "sess-codex-tools");
        Assert.Equal(3, toolCalls.Count);
        Assert.All(toolCalls, static call => Assert.NotNull(call.Call));

        SessionSummaryFigure summary = harness.Store.SessionSummaryFigures("sess-codex-tools")!;
        Assert.Equal(3, summary.ToolCalls);
        Assert.Equal(0, summary.TurnCount);
        Assert.Null(summary.TotalInput);
        Assert.Null(summary.TotalOutput);
        Assert.Null(summary.ReportedCost);
    }


    [Fact]
    public void AdmitAndFlushPersistsMappedLogsProblemsForUnmappableLogsAndMetricsWithoutRemovedLogTables()
    {
        Harness harness = new();
        InMemoryRelationalStore store = harness.Store;

        IngestAdmissionResult mappedLog = harness.Collector.AdmitAndFlush(
            Encoding.UTF8.GetBytes("""
                {
                  "resourceLogs": [{
                    "resource": { "attributes": [{ "key": "service.name", "value": { "stringValue": "claude-code" } }] },
                    "scopeLogs": [{
                      "scope": { "name": "claude_code", "version": "1.0" },
                      "logRecords": [{
                        "timeUnixNano": "1760000000000000000",
                        "traceId": "0102030405060708090a0b0c0d0e0f10",
                        "spanId": "aabbccddeeff0102",
                        "body": { "stringValue": "mapped prompt text" },
                        "attributes": [
                          { "key": "claude_code.event", "value": { "stringValue": "user_prompt" } },
                          { "key": "event.name", "value": { "stringValue": "claude_code.user_prompt" } },
                          { "key": "session.id", "value": { "stringValue": "sess-log-1" } }
                        ]
                      }]
                    }]
                  }]
                }
                """),
            "application/json");
        Assert.True(mappedLog.Accepted);
        Assert.Equal(1, store.CountRecords("claude-code"));
        Assert.NotNull(store.GetSession("sess-log-1"));
        Assert.Equal(0, store.CountIngestProblems());

        IngestAdmissionResult unmappableLog = harness.Collector.AdmitAndFlush(
            Encoding.UTF8.GetBytes("""
                {"resourceLogs":[{"scopeLogs":[{"logRecords":[{"timeUnixNano":"1760000000000000000","body":{"stringValue":"secret-unmapped-hi"}}]}]}]}
                """),
            "application/json");
        Assert.True(unmappableLog.Accepted);
        Assert.Equal(1, store.CountRecords("claude-code"));
        Assert.Equal(1, store.CountIngestProblems());
        StoredIngestProblem problem = Assert.Single(store.ListIngestProblems());
        Assert.DoesNotContain("secret-unmapped-hi", problem.Problem.Message, StringComparison.Ordinal);

        IngestAdmissionResult metrics = harness.Collector.AdmitAndFlush(
            Encoding.UTF8.GetBytes("""
                {"resourceMetrics":[{"scopeMetrics":[{"metrics":[{"name":"gen_ai.client.token.usage","gauge":{"dataPoints":[{"asDouble":1.0,"timeUnixNano":"1760000000000000000"}]}}]}]}]}
                """),
            "application/json");
        Assert.True(metrics.Accepted);
        StoredMetricPoint point = Assert.Single(store.ListMetricPoints("gen_ai.client.token.usage"));
        Assert.Equal("gauge", point.Kind);
        Assert.Equal(1.0, point.Value);
    }

    [Theory]
    [InlineData("7", 7L)]
    [InlineData("-3.7", null)]
    [InlineData("-0.5", null)]
    [InlineData("9223372036854775807", null)]
    public void AMetricCount_IsStoredOnlyWhenItCanBeACount(string count, long? expected)
    {
        Harness harness = new();
        InMemoryRelationalStore store = harness.Store;

        Assert.True(harness.Collector.AdmitAndFlush(
            Encoding.UTF8.GetBytes(
                """{"resourceMetrics":[{"scopeMetrics":[{"metrics":[{"name":"latency","histogram":{"dataPoints":[{"count":COUNT,"sum":2.5,"timeUnixNano":"1760000000000000000"}]}}]}]}]}"""
                    .Replace("COUNT", count, StringComparison.Ordinal)),
            "application/json").Accepted);

        StoredMetricPoint point = Assert.Single(store.ListMetricPoints("latency"));
        Assert.Equal(expected, point.PointCount);
        Assert.Equal(2.5, point.PointSum);
    }

    [Fact]
    public async Task ServiceCollectionExtensions_WiresOtlpCollectorServiceThroughRelationalWriterAndOperationalStore()
    {
        InMemoryRelationalStore store = new();

        ServiceCollection services = new();
        services.AddSingleton<IRelationalStoreWriter>(store);
        services.AddSingleton<IOperationalStore>(store);
        services.AddSingleton<ITextRetentionStore>(store);
        services.AddSingleton<IRequestContentStore>(store);
        using TempDirectory directory = new();
        string databasePath = directory.Combine("canon.db");
        _ = services.AddDashApplication(new DashOptions { DatabasePath = databasePath });

        await using ServiceProvider provider = services.BuildServiceProvider();
        IOtlpCollectorService collector = provider.GetRequiredService<IOtlpCollectorService>();

        IngestAdmissionResult logResult = collector.AdmitLogs(
            Encoding.UTF8.GetBytes("""
                {"resourceLogs":[{"scopeLogs":[{"logRecords":[{"timeUnixNano":"1760000000000000000","body":{"stringValue":"unmapped"}}]}]}]}
                """),
            "application/json");
        Assert.True(logResult.Accepted);

        int flushed = collector.FlushPending();
        Assert.Equal(1, flushed);
        Assert.Equal(1, store.CountIngestProblems());
        Assert.False(File.Exists(databasePath), "A store this test does not bring was resolved, and it opened the database.");
    }

    [Fact]
    public void BoundedIngestWriter_ImplementsIBoundedIngestWriter()
    {
        Assert.IsAssignableFrom<IBoundedIngestWriter>(new BoundedIngestWriter());
    }

    [Fact]
    public void AdmitLogs_UsesTheInjectedBoundedIngestWriter()
    {
        RecordingBoundedIngestWriter writer = new();
        using OtlpCollectorService collector = new(
            new InMemoryRelationalStore(),
            new InMemoryRelationalStore(),
            writer,
            new DashOptions());

        IngestAdmissionResult result = collector.AdmitLogs(
            Encoding.UTF8.GetBytes("""
                {"resourceLogs":[{"scopeLogs":[{"logRecords":[{"timeUnixNano":"1760000000000000000","body":{"stringValue":"via-fake"}}]}]}]}
                """),
            "application/json");

        Assert.False(result.Accepted);
        Assert.Equal(503, result.HttpStatusCode);
        Assert.Equal(7, result.RetryAfterSeconds);
        IReadOnlyList<OtlpLog> enqueued = Assert.Single(writer.EnqueuedLogs);
        _ = Assert.Single(enqueued);
        Assert.True(writer.LastWireBytes > 0);
    }

    [Fact]
    public void FlushPending_FlushesThroughTheInjectedBoundedIngestWriter()
    {
        RecordingBoundedIngestWriter writer = new() { PendingItemsValue = 2 };
        using OtlpCollectorService collector = new(
            new InMemoryRelationalStore(),
            new InMemoryRelationalStore(),
            writer,
            new DashOptions());

        Assert.Equal(2, collector.FlushPending());
        Assert.Equal(0, collector.FlushPending());
        Assert.Equal(1, writer.FlushCalls);
    }

    [Fact]
    public void ServiceCollectionExtensions_RegistersIBoundedIngestWriter()
    {
        InMemoryRelationalStore store = new();
        ServiceCollection services = new();
        services.AddSingleton<IRelationalStoreWriter>(store);
        services.AddSingleton<IOperationalStore>(store);
        services.AddSingleton<ITextRetentionStore>(store);
        services.AddSingleton<IRequestContentStore>(store);
        using TempDirectory directory = new();
        string databasePath = directory.Combine("canon.db");
        _ = services.AddDashApplication(new DashOptions { DatabasePath = databasePath });

        using ServiceProvider provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<IBoundedIngestWriter>());
        Assert.NotNull(provider.GetService<IOtlpCollectorService>());
        Assert.False(File.Exists(databasePath), "A store this test does not bring was resolved, and it opened the database.");
    }

    [Fact]
    public async Task OtlpConstructorRejectsNullDependencies()
    {
        InMemoryRelationalStore store = new();

        Assert.Throws<ArgumentNullException>(() => new OtlpCollectorService(null!, store, new BoundedIngestWriter(), new DashOptions()));
        Assert.Throws<ArgumentNullException>(() => new OtlpCollectorService(store, null!, new BoundedIngestWriter(), new DashOptions()));
        Assert.Throws<ArgumentNullException>(() => new OtlpCollectorService(store, store, null!, new DashOptions()));
        Assert.Throws<ArgumentNullException>(() => new OtlpCollectorService(store, store, new BoundedIngestWriter(), null!));
        await Task.CompletedTask;
    }

    /// <summary>Collector over <see cref="InMemoryRelationalStore"/> with configurable ceilings.</summary>
    private class Harness
    {
        public Harness(long? maxBodyBytes = null, long? maxPendingBytes = null)
        {
            DashOptions options = new();
            if (maxBodyBytes.HasValue)
            {
                options.MaxOtlpBodyBytes = maxBodyBytes.Value;
            }

            if (maxPendingBytes.HasValue)
            {
                options.MaxPendingBytes = maxPendingBytes.Value;
            }

            Store = new InMemoryRelationalStore();
            Ingestion = new TranscriptIngestionService(Store, Store, Store, new HarnessSourceRegistry(new InMemoryHarnessSqliteSource()), new FakeHarnessFileSystem(), Path.Combine(Path.GetPathRoot(Environment.CurrentDirectory) ?? "/", "kyberdash-di-test-home"), new ManualTimeProvider(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero)));
            Collector = new OtlpCollectorService(
                Store,
                Store,
                new BoundedIngestWriter(
                    maxBodyBytes: options.MaxOtlpBodyBytes > 0 ? options.MaxOtlpBodyBytes : BoundedIngestWriter.DefaultMaxBodyBytes,
                    maxPendingBytes: options.MaxPendingBytes > 0 ? options.MaxPendingBytes : BoundedIngestWriter.DefaultMaxPendingBytes,
                    ingestion: Ingestion),
                options);
        }

        public InMemoryRelationalStore Store { get; }

        public TranscriptIngestionService Ingestion { get; }

        public OtlpCollectorService Collector { get; }
    }

    /// <summary>A payload that runs an action when it is read, which is after admission checked for a pause.</summary>
    private sealed class PayloadReadDuring(byte[] bytes, Action onRead) : MemoryManager<byte>
    {
        public ReadOnlyMemory<byte> Payload => CreateMemory(bytes.Length);

        public override Span<byte> GetSpan()
        {
            onRead();
            return bytes;
        }

        public override MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();

        public override void Unpin() => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
        }
    }

    private sealed class RecordingBoundedIngestWriter : IBoundedIngestWriter
    {
        public int PendingItemsValue { get; set; }

        public int FlushCalls { get; private set; }

        public long LastWireBytes { get; private set; }

        public List<IReadOnlyList<OtlpLog>> EnqueuedLogs { get; } = [];

        public long PendingBytes => 0;

        public int PendingItems => PendingItemsValue;

        public IngestAdmissionResult TryEnqueueSpans(IReadOnlyList<OtlpSpan> spans, long wireBytes) =>
            new(true, 200);

        public IngestAdmissionResult TryEnqueueLogs(IReadOnlyList<OtlpLog> logs, long wireBytes)
        {
            LastWireBytes = wireBytes;
            EnqueuedLogs.Add(logs);
            return new IngestAdmissionResult(false, 503, 7, "sentinel from injected writer");
        }

        public IngestAdmissionResult TryEnqueueMetrics(IReadOnlyList<OtlpMetric> metrics, long wireBytes) =>
            new(true, 200);

        public (IngestOutcome Outcome, int MetricPointsWritten) FlushRelational(
            IRelationalStoreWriter writer,
            IOperationalStore operationalStore)
        {
            FlushCalls++;
            int drained = PendingItemsValue;
            PendingItemsValue = 0;
            return (new IngestOutcome(drained, 0, 0), 0);
        }
    }
}
