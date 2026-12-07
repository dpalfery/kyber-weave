using System.Globalization;
using System.Text.Json;
using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Harnesses.Claude;
using KyberDash.Domain;

namespace KyberDash.Data.Harnesses.Otlp;

/// <summary>
/// A parsed Claude Code <c>api_request_body</c> log, held for the model call it belongs to.
/// </summary>
/// <param name="LogId">The body log's identifier, the tie-break key when two bodies claim one call.</param>
/// <param name="TraceId">Trace the log names, or <see langword="null"/> when context-free.</param>
/// <param name="SpanId">Span the log names, or <see langword="null"/> when context-free.</param>
/// <param name="SessionKey">Session the log names, or <see langword="null"/>.</param>
/// <param name="Model">Model the request was sent to, or <see langword="null"/> when unknown.</param>
/// <param name="Timestamp">The log's own ISO timestamp.</param>
/// <param name="RequestBodyId">The sender's <c>request_body_id</c>, when present.</param>
/// <param name="Parts">System-prompt, conversation and tool-result pieces the body supplies, in request order.</param>
/// <param name="ToolDefinitions">Measured tool schemas the body advertised, empty for a main-thread body.</param>
public record CollectedClaudeRequestBodyCandidate(
    string LogId,
    string? TraceId,
    string? SpanId,
    string? SessionKey,
    string? Model,
    string Timestamp,
    string? RequestBodyId,
    IReadOnlyList<ClaudeRequestBodyPart> Parts,
    IReadOnlyList<CollectedToolDefinition> ToolDefinitions);

/// <summary>
/// Result of mapping decoded OTLP log records into normalized relational collector batches
/// and standalone <c>ingest_problem</c> entries.
/// </summary>
/// <param name="Batches">Normalized collector batches grouped by harness and source.</param>
/// <param name="StandaloneProblems">Diagnostic problems for unmappable logs not attached to a batch.</param>
/// <param name="Outcome">Accepted and rejected log counters.</param>
/// <param name="RequestBodies">Parsed Claude request bodies held for their model call.</param>
public record OtlpLogMapResult(
    IReadOnlyList<CollectedBatch> Batches,
    IReadOnlyList<CollectedProblem> StandaloneProblems,
    IngestOutcome Outcome,
    IReadOnlyList<CollectedClaudeRequestBodyCandidate> RequestBodies);

/// <summary>
/// Maps decoded <see cref="OtlpLog"/> records directly on receipt into relational collector DTOs
/// (<see cref="CollectedBatch"/>) or payload-free <see cref="CollectedProblem"/> entries
/// (<c>ingest_problem</c>), eliminating intermediate <c>pending_logs</c>, <c>quarantined_logs</c>,
/// and <c>enriched_logs</c> staging tables.
/// </summary>
public static class OtlpLogMapper
{
    private const string UnnamedSource = "otlp";
    private const string IsoTimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    /// <summary>Problem code recorded when an OTLP log carries no valid plain-text log identifier.</summary>
    public const string InvalidIdCode = "OTLP_LOG_INVALID_ID";

    /// <summary>Problem code recorded when an OTLP log carries an unparseable timestamp.</summary>
    public const string InvalidTimestampCode = "OTLP_LOG_INVALID_TIMESTAMP";

    /// <summary>Problem code recorded when an OTLP log cannot be attributed to any supported harness.</summary>
    public const string UnattributedCode = "OTLP_LOG_UNATTRIBUTED";

    /// <summary>Problem code recorded when an attributed log carries an unsupported OpenCode contract version.</summary>
    public const string UnknownOpencodeContractCode = "UNKNOWN_OPENCODE_CONTRACT_VERSION";

    /// <summary>Problem code recorded when an attributed log carries an unsupported Droid contract version.</summary>
    public const string UnknownDroidContractCode = "UNKNOWN_DROID_CONTRACT_VERSION";

    /// <summary>Problem code recorded when an adapter throws while normalizing an attributed OTLP log.</summary>
    public const string NormalizeFailedCode = "ADAPTER_NORMALIZE_FAILED";

    /// <summary>Problem code recorded when a Claude Code request body cannot be used or matched.</summary>
    public const string ClaudeRequestBodyUnusableCode = "CLAUDE_REQUEST_BODY_UNUSABLE";

    private const string ClaudeRequestBodyEventName = "api_request_body";
    private const string ClaudeRequestBodyEventNamePrefixed = "claude_code.api_request_body";
    private const string ClaudeRequestBodyLogBody = "claude_code.api_request_body";
    private const string ClaudeBodyTruncatedReason =
        "The Claude Code request body was cut at the sender limit (body_truncated). Set CLAUDE_CODE_OTEL_CONTENT_MAX_LENGTH to raise it.";

    private static readonly string[] ModelKeys = ["gen_ai.response.model", "gen_ai.request.model", "model"];
    private static readonly string[] DurationKeys = ["duration_ms", "durationMs"];
    private static readonly string[] CostUsdKeys = ["gen_ai.usage.cost", "cost_usd", "costUsd"];
    private static readonly string[] ErrorMessageKeys = ["error.message", "error"];
    private static readonly string[] EventNameKeys = ["event.name", "event_name"];
    private static readonly string[] SkillAttributeKeys =
    [
        "gen_ai.skill.name",
        "skill.name",
        "skill_name",
        "kyber.skills.invoked",
    ];
    private static readonly string[] ToolNameKeys =
    [
        "gen_ai.tool.name",
        "opencode.tool.name",
        "factory.tool.name",
        "tool.name",
        "tool_name",
    ];
    private static readonly string[] ToolArgumentKeys =
    [
        "gen_ai.tool.call.arguments",
        "gen_ai.tool.arguments",
        "tool.arguments",
        "tool_arguments",
        "arguments",
        "input",
        "opencode.tool.input",
        "tool.input",
    ];
    private static readonly string[] SkillArgumentPropertyKeys = ["skill", "skill_name", "name"];

    /// <summary>
    /// Maps <paramref name="logs"/> into relational <see cref="CollectedBatch"/> outputs and
    /// payload-free <see cref="CollectedProblem"/> entries.
    /// </summary>
    /// <param name="logs">Decoded OTLP log records to map.</param>
    /// <param name="adapters">Optional harness adapters in tie-break priority order.</param>
    /// <returns>Mapped relational batches, standalone problems, and outcome counters.</returns>
    public static OtlpLogMapResult Map(
        IReadOnlyList<OtlpLog> logs,
        IReadOnlyList<IHarnessAdapter>? adapters = null)
    {
        ArgumentNullException.ThrowIfNull(logs);
        if (logs.Count == 0)
        {
            return new OtlpLogMapResult([], [], new IngestOutcome(0, 0, 0), []);
        }

        IReadOnlyList<IHarnessAdapter> activeAdapters = adapters ?? CanonAdapters.DefaultAdapters;
        AdapterRegistry registry = new(activeAdapters);
        Dictionary<string, IHarnessAdapter> adapterByName = new(StringComparer.Ordinal);
        foreach (IHarnessAdapter adapter in activeAdapters)
        {
            adapterByName[adapter.Name] = adapter;
        }

        List<PreparedLog> prepared = new(logs.Count);
        List<RawSpan> votable = [];
        HashSet<string> usedProblemKeys = new(StringComparer.Ordinal);
        List<(string? HarnessId, string Source, CollectedProblem Problem)> problemAssignments = [];
        int rejected = 0;

        for (int index = 0; index < logs.Count; index++)
        {
            OtlpLog log = logs[index];
            ArgumentNullException.ThrowIfNull(log);

            string source = ExtractSource(log.Resource);
            string? sessionKey = SafeOptionalText(log.SessionId ?? CanonAdapters.CanonicalSessionId(log.Attributes));

            if (string.IsNullOrWhiteSpace(log.LogId) || JsonDocumentText.IsDocument(log.LogId))
            {
                rejected++;
                string fallbackKey = string.Create(CultureInfo.InvariantCulture, $"missing-id-{index}");
                problemAssignments.Add((
                    null,
                    source,
                    new CollectedProblem(
                        ProblemKey: CanonRecordVocabulary.UniqueProblemKey(usedProblemKeys, "otlp-log:", fallbackKey, InvalidIdCode, index),
                        Severity: ProblemSeverityWireString(ProblemSeverity.Error),
                        Code: InvalidIdCode,
                        Message: "OTLP log record lacked a valid plain-text log identifier; raw payload was not retained.",
                        SpanId: SafeOptionalText(log.SpanId),
                        Location: SafeOptionalText(log.SpanId),
                        SessionKey: sessionKey,
                        HarnessId: null,
                        TimestampUtc: null,
                        Stack: null)));
                continue;
            }

            if (!DateTimeOffset.TryParse(
                log.Timestamp,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind | DateTimeStyles.AssumeUniversal,
                out DateTimeOffset parsedTimestamp))
            {
                rejected++;
                problemAssignments.Add((
                    null,
                    source,
                    new CollectedProblem(
                        ProblemKey: CanonRecordVocabulary.UniqueProblemKey(usedProblemKeys, "otlp-log:", log.LogId, InvalidTimestampCode, index),
                        Severity: ProblemSeverityWireString(ProblemSeverity.Error),
                        Code: InvalidTimestampCode,
                        Message: "OTLP log record lacked a valid UTC timestamp; raw payload was not retained.",
                        SpanId: SafeOptionalText(log.SpanId),
                        Location: log.LogId,
                        SessionKey: sessionKey,
                        HarnessId: null,
                        TimestampUtc: null,
                        Stack: null)));
                continue;
            }

            DateTimeOffset startedAtUtc = parsedTimestamp.ToUniversalTime();
            string timestampUtc = startedAtUtc.UtcDateTime.ToString(IsoTimestampFormat, CultureInfo.InvariantCulture);
            string? eventName = ExtractSafeAttributeString(log.Attributes, EventNameKeys);
            string spanName = eventName ?? SafeOptionalText(log.Scope.Name) ?? "otlp.log";

            RawSpan rawSpan = new(
                SpanId: log.LogId,
                TraceId: SafeOptionalText(log.TraceId),
                ParentSpanId: SafeOptionalText(log.SpanId),
                Source: source,
                Attributes: log.Attributes,
                Name: spanName,
                Kind: "internal",
                Timestamp: timestampUtc);

            if (CanonAdapters.IsOpencodeEnvelopeSpan(rawSpan) && !CanonAdapters.IsSupportedOpencodeEnvelope(rawSpan))
            {
                rejected++;
                problemAssignments.Add((
                    null,
                    source,
                    new CollectedProblem(
                        ProblemKey: CanonRecordVocabulary.UniqueProblemKey(usedProblemKeys, "otlp-log:", log.LogId, UnknownOpencodeContractCode, index),
                        Severity: ProblemSeverityWireString(ProblemSeverity.Error),
                        Code: UnknownOpencodeContractCode,
                        Message: "OTLP log carried an unsupported OpenCode contract version; raw payload was not retained.",
                        SpanId: SafeOptionalText(log.SpanId),
                        Location: log.LogId,
                        SessionKey: sessionKey,
                        HarnessId: null,
                        TimestampUtc: timestampUtc,
                        Stack: null)));
                continue;
            }

            if (CanonAdapters.IsDroidEnvelopeSpan(rawSpan) && !CanonAdapters.IsSupportedDroidEnvelope(rawSpan))
            {
                rejected++;
                problemAssignments.Add((
                    null,
                    source,
                    new CollectedProblem(
                        ProblemKey: CanonRecordVocabulary.UniqueProblemKey(usedProblemKeys, "otlp-log:", log.LogId, UnknownDroidContractCode, index),
                        Severity: ProblemSeverityWireString(ProblemSeverity.Error),
                        Code: UnknownDroidContractCode,
                        Message: "OTLP log carried an unsupported Droid contract version; raw payload was not retained.",
                        SpanId: SafeOptionalText(log.SpanId),
                        Location: log.LogId,
                        SessionKey: sessionKey,
                        HarnessId: null,
                        TimestampUtc: timestampUtc,
                        Stack: null)));
                continue;
            }

            votable.Add(rawSpan);
            prepared.Add(new PreparedLog(index, log, rawSpan, source, sessionKey, startedAtUtc, timestampUtc, eventName));
        }

        IReadOnlyDictionary<string, string> attributed = votable.Count > 0
            ? registry.Attribute(votable)
            : new Dictionary<string, string>(StringComparer.Ordinal);

        List<MappedRecordEntry> accepted = [];
        List<CollectedClaudeRequestBodyCandidate> requestBodies = [];
        int acceptedBodyCount = 0;

        foreach (PreparedLog item in prepared)
        {
            string? harness = ResolveHarness(item, attributed, adapterByName);
            if (harness is null || !adapterByName.TryGetValue(harness, out IHarnessAdapter? adapter))
            {
                rejected++;
                IReadOnlyList<string> namespaces = ObservedNamespaces(item.Log.Attributes);
                string message = namespaces.Count > 0
                    ? string.Create(
                        CultureInfo.InvariantCulture,
                        $"OTLP log could not be attributed to a supported harness (namespaces: {string.Join(", ", namespaces)}); raw payload was not retained.")
                    : "OTLP log could not be attributed to a supported harness; raw payload was not retained.";

                problemAssignments.Add((
                    null,
                    item.Source,
                    new CollectedProblem(
                        ProblemKey: CanonRecordVocabulary.UniqueProblemKey(usedProblemKeys, "otlp-log:", item.Log.LogId, UnattributedCode, item.Index),
                        Severity: ProblemSeverityWireString(ProblemSeverity.Error),
                        Code: UnattributedCode,
                        Message: message,
                        SpanId: SafeOptionalText(item.Log.SpanId),
                        Location: item.Log.LogId,
                        SessionKey: item.SessionKey,
                        HarnessId: null,
                        TimestampUtc: item.TimestampUtc,
                        Stack: null)));
                continue;
            }

            if (TryMapSpecialLog(
                item,
                harness,
                requestBodies,
                accepted,
                problemAssignments,
                usedProblemKeys,
                out int acceptedBody,
                out int rejectedLog))
            {
                acceptedBodyCount += acceptedBody;
                rejected += rejectedLog;
                continue;
            }

            CanonicalRecord normalized;
            try
            {
                normalized = adapter.Normalize(item.RawSpan);
            }
            catch (Exception exception) when (CanonAdapters.IsNormalizeRejection(exception))
            {
                rejected++;
                problemAssignments.Add((
                    harness,
                    item.Source,
                    new CollectedProblem(
                        ProblemKey: CanonRecordVocabulary.UniqueProblemKey(usedProblemKeys, "otlp-log:", item.Log.LogId, NormalizeFailedCode, item.Index),
                        Severity: ProblemSeverityWireString(ProblemSeverity.Error),
                        Code: NormalizeFailedCode,
                        Message: SafeProblemMessage(exception.Message, "OTLP log normalization failed; raw payload was not retained."),
                        SpanId: SafeOptionalText(item.Log.SpanId),
                        Location: item.Log.LogId,
                        SessionKey: item.SessionKey,
                        HarnessId: harness,
                        TimestampUtc: item.TimestampUtc,
                        Stack: SafeOptionalText(exception.StackTrace))));
                continue;
            }

            Problem? validationProblem = adapter.Validate(normalized);
            if (validationProblem is not null)
            {
                rejected++;
                problemAssignments.Add((
                    normalized.Harness,
                    item.Source,
                    new CollectedProblem(
                        ProblemKey: CanonRecordVocabulary.UniqueProblemKey(usedProblemKeys, "otlp-log:", item.Log.LogId, validationProblem.Code, item.Index),
                        Severity: ProblemSeverityWireString(validationProblem.Severity),
                        Code: validationProblem.Code,
                        Message: SafeProblemMessage(validationProblem.Message, "OTLP log failed validation; raw payload was not retained."),
                        SpanId: SafeOptionalText(item.Log.SpanId),
                        Location: SafeOptionalText(validationProblem.Location) ?? item.Log.LogId,
                        SessionKey: item.SessionKey,
                        HarnessId: normalized.Harness,
                        TimestampUtc: item.TimestampUtc,
                        Stack: SafeOptionalText(validationProblem.Stack))));
                continue;
            }

            CollectedRecord collected = ToCollectedRecord(item, normalized);
            accepted.Add(new MappedRecordEntry(item.Source, collected));
        }

        (IReadOnlyList<CollectedBatch> batches, IReadOnlyList<CollectedProblem> standaloneProblems) =
            BuildBatches(accepted, problemAssignments);

        return new OtlpLogMapResult(
            Batches: batches,
            StandaloneProblems: standaloneProblems,
            Outcome: new IngestOutcome(accepted.Count + acceptedBodyCount, 0, rejected),
            RequestBodies: requestBodies);
    }

    private const string ClaudeHarnessId = "claude-code";
    private const string CodexHarnessId = "codex";
    private const string ClaudeEventPrefix = "claude_code.";

    /// <summary>
    /// Whether <paramref name="log"/> names a Claude Code <c>api_request_body</c> event, with or without the
    /// <c>claude_code.</c> prefix.
    /// </summary>
    private static bool IsClaudeRequestBodyLog(OtlpLog log)
    {
        string? eventName = ExtractSafeAttributeString(log.Attributes, EventNameKeys);
        return eventName is ClaudeRequestBodyEventName or ClaudeRequestBodyEventNamePrefixed
            || string.Equals(log.Body, ClaudeRequestBodyLogBody, StringComparison.Ordinal);
    }

    /// <summary>
    /// Maps a log that reaches no harness adapter normalization: a Claude request body held for its
    /// model call, or a Codex <c>codex.tool_result</c> stored as its own <c>tool.invoke</c> record
    /// (or payload-free problem).
    /// </summary>
    /// <param name="item">Prepared log to map.</param>
    /// <param name="harness">Harness the log was attributed to.</param>
    /// <param name="requestBodies">Held Claude request bodies, appended to when this log carries one.</param>
    /// <param name="accepted">Accepted mapped records, appended to when this log maps to a record.</param>
    /// <param name="problemAssignments">Diagnostic problems, appended to when this log maps to a problem.</param>
    /// <param name="usedProblemKeys">Problem keys already issued in this batch.</param>
    /// <param name="acceptedBody">One when the log was held as a Claude request body, otherwise zero.</param>
    /// <param name="rejected">One when the log became a problem, otherwise zero.</param>
    /// <returns><see langword="true"/> when the log was handled here and must not be normalized.</returns>
    private static bool TryMapSpecialLog(
        PreparedLog item,
        string harness,
        List<CollectedClaudeRequestBodyCandidate> requestBodies,
        List<MappedRecordEntry> accepted,
        List<(string? HarnessId, string Source, CollectedProblem Problem)> problemAssignments,
        HashSet<string> usedProblemKeys,
        out int acceptedBody,
        out int rejected)
    {
        acceptedBody = 0;
        rejected = 0;

        if (string.Equals(harness, ClaudeHarnessId, StringComparison.Ordinal)
            && IsClaudeRequestBodyLog(item.Log))
        {
            MapClaudeRequestBody(item, requestBodies, problemAssignments, usedProblemKeys);
            acceptedBody = 1;
            return true;
        }

        if (!string.Equals(harness, CodexHarnessId, StringComparison.Ordinal)
            || !CodexToolResultMapper.TryMap(
                item.Log,
                item.StartedAtUtc,
                harness,
                out CollectedRecord? toolRecord,
                out CollectedProblem? toolProblem))
        {
            return false;
        }

        if (toolRecord is not null)
        {
            accepted.Add(new MappedRecordEntry(item.Source, toolRecord));
            return true;
        }

        if (toolProblem is not null)
        {
            problemAssignments.Add((
                harness,
                item.Source,
                toolProblem with
                {
                    ProblemKey = CanonRecordVocabulary.UniqueProblemKey(
                        usedProblemKeys,
                        "otlp-log:",
                        item.Log.LogId,
                        toolProblem.Code,
                        item.Index),
                }));
            rejected = 1;
        }

        return true;
    }

    /// <summary>
    /// Parses one Claude request-body log into a held candidate, or records a payload-free warning with the
    /// reason it could not be used.
    /// </summary>
    private static void MapClaudeRequestBody(
        PreparedLog item,
        List<CollectedClaudeRequestBodyCandidate> requestBodies,
        List<(string? HarnessId, string Source, CollectedProblem Problem)> problemAssignments,
        HashSet<string> usedProblemKeys)
    {
        OtlpLog log = item.Log;
        string? model = ExtractSafeAttributeString(log.Attributes, ModelKeys);
        string? failure = ClassifyClaudeBody(log);
        ClaudeApiRequestBody parsed = failure is null
            ? ClaudeApiRequestBodyParser.Parse(ReadClaudeBody(log), model)
            : new ClaudeApiRequestBody([], [], null);

        string? reason = failure ?? parsed.FailureReason;
        if (reason is null)
        {
            requestBodies.Add(new CollectedClaudeRequestBodyCandidate(
                LogId: log.LogId,
                TraceId: SafeOptionalText(log.TraceId),
                SpanId: SafeOptionalText(log.SpanId),
                SessionKey: SafeOptionalText(item.SessionKey),
                Model: model,
                Timestamp: item.TimestampUtc,
                RequestBodyId: ExtractSafeAttributeString(log.Attributes, ["request_body_id"]),
                Parts: parsed.Parts,
                ToolDefinitions: parsed.ToolDefinitions));
            return;
        }

        problemAssignments.Add((
            ClaudeHarnessId,
            item.Source,
            new CollectedProblem(
                ProblemKey: CanonRecordVocabulary.UniqueProblemKey(usedProblemKeys, "otlp-log:", log.LogId, ClaudeRequestBodyUnusableCode, item.Index),
                Severity: ProblemSeverityWireString(ProblemSeverity.Warning),
                Code: ClaudeRequestBodyUnusableCode,
                Message: reason,
                SpanId: SafeOptionalText(log.SpanId),
                Location: log.LogId,
                SessionKey: item.SessionKey,
                HarnessId: ClaudeHarnessId,
                TimestampUtc: item.TimestampUtc,
                Stack: null)));
    }

    /// <summary>
    /// Why a request body cannot be parsed at all, from attributes alone, or <see langword="null"/> when the
    /// body text may still be parsed. <c>body_ref</c> is inspected only to name the failure: the file it
    /// points at is a local path this receiver deliberately never opens.
    /// </summary>
    private static string? ClassifyClaudeBody(OtlpLog log)
    {
        if (IsTruncated(log.Attributes))
        {
            return ClaudeBodyTruncatedReason;
        }

        if (ReadClaudeBody(log) is not null)
        {
            return null;
        }

        string? reference = ExtractSafeAttributeString(log.Attributes, ["body_ref"]);
        if (reference is not null)
        {
            return "The Claude Code request body arrived as a file reference (body_ref), which this receiver does not read.";
        }

        return "The Claude Code api_request_body event carried no request body — neither a body attribute nor a body_ref was emitted.";
    }

    private static bool IsTruncated(IReadOnlyDictionary<string, JsonElement> attributes)
    {
        if (!attributes.TryGetValue("body_truncated", out JsonElement truncated))
        {
            return false;
        }

        return truncated.ValueKind == JsonValueKind.True
            || (truncated.ValueKind == JsonValueKind.String
                && string.Equals(truncated.GetString(), "true", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The request JSON text: the <c>body</c> attribute when present, else the log body itself when the sender
    /// put the JSON there rather than the event name it otherwise repeats.
    /// </summary>
    private static string? ReadClaudeBody(OtlpLog log)
    {
        if (log.Attributes.TryGetValue("body", out JsonElement attributeBody)
            && attributeBody.ValueKind == JsonValueKind.String
            && attributeBody.GetString() is { Length: > 0 } attributeText)
        {
            return attributeText;
        }

        if (!string.IsNullOrWhiteSpace(log.Body)
            && !string.Equals(log.Body, ClaudeRequestBodyLogBody, StringComparison.Ordinal))
        {
            return log.Body;
        }

        return null;
    }

    private static string? ResolveHarness(
        PreparedLog item,
        IReadOnlyDictionary<string, string> attributed,
        IReadOnlyDictionary<string, IHarnessAdapter> adapterByName)
    {
        if (attributed.TryGetValue(item.RawSpan.SpanId, out string? harness))
        {
            if (string.Equals(harness, "droid", StringComparison.Ordinal)
                && !CanonAdapters.IsDroidEnvelopeSpan(item.RawSpan))
            {
                return null;
            }

            return harness;
        }

        string? byEvent = MatchHarnessPrefix(item.EventName);
        if (byEvent is not null && adapterByName.ContainsKey(byEvent))
        {
            return byEvent;
        }

        string? byScope = MatchHarnessPrefix(item.Log.Scope.Name);
        if (byScope is not null && adapterByName.ContainsKey(byScope))
        {
            return byScope;
        }

        return null;
    }

    private static string? MatchHarnessPrefix(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return null;
        }

        if (candidate.StartsWith("claude_code", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("claude.", StringComparison.OrdinalIgnoreCase)
            || string.Equals(candidate, "claude", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("com.anthropic.claude_code", StringComparison.OrdinalIgnoreCase))
        {
            return "claude-code";
        }

        if (candidate.StartsWith("codex", StringComparison.OrdinalIgnoreCase))
        {
            return "codex";
        }

        if (candidate.StartsWith("copilot", StringComparison.OrdinalIgnoreCase))
        {
            return "copilot";
        }

        if (candidate.StartsWith("gemini", StringComparison.OrdinalIgnoreCase))
        {
            return "gemini";
        }

        if (candidate.StartsWith("antigravity", StringComparison.OrdinalIgnoreCase))
        {
            return "antigravity";
        }

        if (candidate.StartsWith("pi.", StringComparison.OrdinalIgnoreCase)
            || string.Equals(candidate, "pi", StringComparison.OrdinalIgnoreCase))
        {
            return "pi";
        }

        return null;
    }

    private static CollectedRecord ToCollectedRecord(PreparedLog item, CanonicalRecord normalized)
    {
        OtlpLog log = item.Log;
        RecordOp op = ResolveLogOp(normalized.Op, item.EventName, log.Attributes, normalized.Tokens);
        string? model = ExtractSafeAttributeString(log.Attributes, ModelKeys);
        string? errorMessage = ExtractSafeAttributeString(log.Attributes, ErrorMessageKeys);
        RecordStatus status = errorMessage is not null
            ? RecordStatus.Error
            : CanonRecordVocabulary.ParseRecordStatus(normalized.Status);

        string name = !string.IsNullOrWhiteSpace(normalized.Name) && !JsonDocumentText.IsDocument(normalized.Name)
            ? normalized.Name
            : CanonRecordVocabulary.FormatRecordOp(op);

        (string? ResponseId, string? RequestId) joinIds = OtlpJoinIds.Read(normalized.Harness, log.Attributes);

        string? spanId = SafeOptionalText(log.SpanId);
        string? parentRecordId = spanId is not null && !string.Equals(spanId, log.LogId, StringComparison.Ordinal)
            ? spanId
            : null;

        List<CollectedTokenCount> tokens =
        [
            new CollectedTokenCount(TokenClass.Input, Math.Max(0L, normalized.Tokens.FreshInput)),
            new CollectedTokenCount(TokenClass.CacheRead, Math.Max(0L, normalized.Tokens.CacheRead)),
            new CollectedTokenCount(TokenClass.CacheWrite, Math.Max(0L, normalized.Tokens.CacheCreation)),
            new CollectedTokenCount(TokenClass.Output, Math.Max(0L, normalized.Tokens.Output)),
        ];

        if (normalized.Tokens.Reasoning is long reasoning && reasoning >= 0)
        {
            tokens.Add(new CollectedTokenCount(TokenClass.Reasoning, reasoning));
        }

        return new CollectedRecord(
            RecordId: log.LogId,
            HarnessId: normalized.Harness,
            Op: op,
            Kind: RecordKind.Internal,
            Name: name,
            StartedAt: item.StartedAtUtc,
            Status: status,
            SessionKey: item.SessionKey ?? SafeOptionalText(normalized.SessionId),
            ParentRecordId: parentRecordId,
            TraceId: SafeOptionalText(log.TraceId),
            Model: model,
            EndedAt: null,
            ReportedDurationMs: ExtractOptionalNonNegLong(log.Attributes, DurationKeys),
            Tokens: tokens,
            ReportedCost: ExtractReportedCost(normalized.Cost, log.Attributes),
            Parts: BuildCollectedParts(normalized, log.Body, item.EventName, model),
            Tool: null,
            Agent: null,
            SkillsInvoked: SkillExtraction.ExtractInvoked(log.Attributes),
            AgentInstanceId: null,
            ToolDefinitions: [],
            Signals: new CollectedRecordSignals(errorMessage, null, null, null),
            ReportedInputTokens: normalized.Tokens.ReportedInput >= 0 ? normalized.Tokens.ReportedInput : null,
            ReportedOutputTokens: normalized.Tokens.ReportedOutput >= 0 ? normalized.Tokens.ReportedOutput : null,
            ResponseId: joinIds.ResponseId,
            RequestId: joinIds.RequestId);
    }

    private static RecordOp ResolveLogOp(
        string normalizedOp,
        string? eventName,
        IReadOnlyDictionary<string, JsonElement> attributes,
        TokenUsage tokens)
    {
        RecordOp mapped = CanonRecordVocabulary.ParseRecordOp(normalizedOp);
        if (mapped != RecordOp.Unspecified)
        {
            return mapped;
        }

        if (attributes.ContainsKey("tool_name")
            || (eventName is not null && eventName.Contains("tool", StringComparison.OrdinalIgnoreCase)))
        {
            return RecordOp.ToolInvoke;
        }

        if ((eventName is not null
                && (eventName.Contains("api_request", StringComparison.OrdinalIgnoreCase)
                    || eventName.Contains("api_response", StringComparison.OrdinalIgnoreCase)
                    || eventName.Contains("sse_event", StringComparison.OrdinalIgnoreCase)
                    || eventName.Contains("llm", StringComparison.OrdinalIgnoreCase)))
            || tokens.ReportedInput > 0
            || tokens.ReportedOutput > 0
            || ExtractSafeAttributeString(attributes, ModelKeys) is not null)
        {
            return RecordOp.LlmInvoke;
        }

        return RecordOp.Unspecified;
    }

    private static List<CollectedContentPart> BuildCollectedParts(
        CanonicalRecord normalized,
        string? logBody,
        string? eventName,
        string? model)
    {
        List<CollectedContentPart> parts = [];
        HashSet<int> usedPositions = [];
        int nextPosition = 0;

        if (normalized.Parts is { Count: > 0 })
        {
            foreach (ContentPart part in normalized.Parts)
            {
                if (!ContentBuckets.TryMap(part.Part, out ContentBucket bucket))
                {
                    continue;
                }

                int position = part.Order is >= 0 ? part.Order.Value : nextPosition;
                while (!usedPositions.Add(position))
                {
                    position++;
                }

                nextPosition = Math.Max(nextPosition, position + 1);
                parts.Add(MeasureToCollectedPart(
                    position,
                    bucket,
                    part.Text ?? string.Empty,
                    part.Tokens is >= 0 ? part.Tokens : null,
                    SafeOptionalText(part.Server),
                    SafeOptionalText(part.Role),
                    part.Resident,
                    model));
            }
        }
        else if (normalized.Content is { Count: > 0 })
        {
            foreach (KeyValuePair<string, string> entry in normalized.Content.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
            {
                if (!ContentBuckets.TryMap(entry.Key, out ContentBucket bucket))
                {
                    continue;
                }

                int position = nextPosition++;
                _ = usedPositions.Add(position);
                parts.Add(MeasureToCollectedPart(position, bucket, entry.Value ?? string.Empty, null, null, null, null, model));
            }
        }

        if (!string.IsNullOrEmpty(logBody) && !RepeatsEventName(normalized.Harness, logBody, eventName))
        {
            int position = nextPosition;
            while (!usedPositions.Add(position))
            {
                position++;
            }

            ContentBucket bodyBucket = ResolveBodyBucket(eventName);
            parts.Add(MeasureToCollectedPart(position, bodyBucket, logBody, null, null, null, null, model));
        }

        return parts;
    }

    /// <summary>
    /// Measures a held Claude request body's pieces into content parts, positioned from zero in request
    /// order, so the size cap, JSON withholding and tokenizer labels apply as they do to any content.
    /// </summary>
    /// <param name="body">The held body.</param>
    /// <returns>The measured parts.</returns>
    public static IReadOnlyList<CollectedContentPart> MeasureRequestBodyParts(CollectedClaudeRequestBodyCandidate body)
    {
        ArgumentNullException.ThrowIfNull(body);
        List<CollectedContentPart> parts = new(body.Parts.Count);
        foreach (ClaudeRequestBodyPart piece in body.Parts)
        {
            parts.Add(MeasureToCollectedPart(
                parts.Count,
                piece.Bucket,
                piece.Text,
                reportedTokens: null,
                SafeOptionalText(piece.Server),
                SafeOptionalText(piece.Role),
                resident: null,
                body.Model));
        }

        return parts;
    }

    /// <summary>
    /// Whether a Claude Code log's text is only its own event label (<c>claude_code.api_request</c> or
    /// <c>api_request</c>), which the sender repeats as the log message and which is no conversation content.
    /// </summary>
    private static bool RepeatsEventName(string harness, string logBody, string? eventName)
    {
        if (!string.Equals(harness, ClaudeHarnessId, StringComparison.Ordinal))
        {
            return false;
        }

        string label = logBody.Trim();
        if (label.StartsWith(ClaudeEventPrefix, StringComparison.Ordinal))
        {
            label = label[ClaudeEventPrefix.Length..];
        }

        string? name = eventName?.Trim();
        if (name is not null && name.StartsWith(ClaudeEventPrefix, StringComparison.Ordinal))
        {
            name = name[ClaudeEventPrefix.Length..];
        }

        return name is not null && string.Equals(label, name, StringComparison.Ordinal);
    }

    private static CollectedContentPart MeasureToCollectedPart(
        int position,
        ContentBucket bucket,
        string rawText,
        long? reportedTokens,
        string? server,
        string? role,
        bool? resident,
        string? model)
    {
        ToolContentMeasurement measurement = ToolContentMeasurer.Measure(rawText, CanonValidation.MaxContentPartBytes, model);
        string? plainText = measurement.IsDocument ? null : measurement.PlainText;
        CollectedWithheldText? withheld = measurement.IsDocument ? measurement.ToWithheldText() : null;
        long? originalBytes = measurement.IsDocument ? null : measurement.OriginalUtf8BytesWhenTruncated;

        return new CollectedContentPart(
            Position: position,
            Bucket: bucket,
            PlainText: plainText,
            Withheld: withheld,
            ReportedTokens: reportedTokens,
            Server: server,
            Role: role,
            Resident: resident,
            OriginalUtf8BytesWhenTruncated: originalBytes);
    }

    private static ContentBucket ResolveBodyBucket(string? eventName)
    {
        if (string.IsNullOrWhiteSpace(eventName))
        {
            return ContentBucket.ConversationHistory;
        }

        if (eventName.EndsWith("user_prompt", StringComparison.OrdinalIgnoreCase))
        {
            return ContentBucket.UserPrompt;
        }

        if (eventName.Contains("tool_result", StringComparison.OrdinalIgnoreCase))
        {
            return ContentBucket.ToolResultContent;
        }

        if (eventName.Contains("system", StringComparison.OrdinalIgnoreCase))
        {
            return ContentBucket.SystemPrompt;
        }

        return ContentBucket.ConversationHistory;
    }

    private static (IReadOnlyList<CollectedBatch> Batches, IReadOnlyList<CollectedProblem> StandaloneProblems) BuildBatches(
        IReadOnlyList<MappedRecordEntry> accepted,
        IReadOnlyList<(string? HarnessId, string Source, CollectedProblem Problem)> problemAssignments)
    {
        Dictionary<(string HarnessId, string Source), (List<CollectedRecord> Records, Dictionary<string, CollectedSession> Sessions, List<CollectedProblem> Problems)> groups = [];
        List<(string HarnessId, string Source)> groupOrder = [];
        HashSet<string> seenRecordIds = new(StringComparer.Ordinal);

        foreach (MappedRecordEntry entry in accepted)
        {
            CollectedRecord record = entry.Record;
            if (!seenRecordIds.Add(record.RecordId))
            {
                continue;
            }

            (string HarnessId, string Source) key = (record.HarnessId, entry.Source);
            if (!groups.TryGetValue(key, out (List<CollectedRecord> Records, Dictionary<string, CollectedSession> Sessions, List<CollectedProblem> Problems) bucket))
            {
                bucket = ([], new Dictionary<string, CollectedSession>(StringComparer.Ordinal), []);
                groups[key] = bucket;
                groupOrder.Add(key);
            }

            bucket.Records.Add(record);

            if (!string.IsNullOrWhiteSpace(record.SessionKey)
                && !bucket.Sessions.ContainsKey(record.SessionKey))
            {
                bucket.Sessions[record.SessionKey] = new CollectedSession(
                    SessionKey: record.SessionKey,
                    HarnessId: record.HarnessId,
                    NativeSessionId: record.SessionKey,
                    Workspace: null,
                    Title: null,
                    ReportedUsage: []);
            }
        }

        List<CollectedProblem> standaloneProblems = [];
        foreach ((string? harnessId, string source, CollectedProblem problem) in problemAssignments)
        {
            if (harnessId is not null
                && groups.TryGetValue((harnessId, source), out (List<CollectedRecord> Records, Dictionary<string, CollectedSession> Sessions, List<CollectedProblem> Problems) bucket))
            {
                bucket.Problems.Add(problem);
            }
            else
            {
                standaloneProblems.Add(problem);
            }
        }

        List<CollectedBatch> batches = new(groupOrder.Count);
        foreach ((string harnessId, string source) key in groupOrder)
        {
            (List<CollectedRecord> records, Dictionary<string, CollectedSession> sessions, List<CollectedProblem> problems) = groups[key];
            batches.Add(new CollectedBatch(
                Source: new CollectedSource(key.harnessId, SourceKind.Otlp, key.source),
                Sessions: [.. sessions.Values],
                Records: records,
                Problems: problems));
        }

        return (batches, standaloneProblems);
    }

    private static string ExtractSource(IReadOnlyDictionary<string, JsonElement> resource)
    {
        if (resource.TryGetValue("service.name", out JsonElement serviceEl)
            && serviceEl.ValueKind == JsonValueKind.String)
        {
            string? value = serviceEl.GetString();
            if (!string.IsNullOrWhiteSpace(value) && !JsonDocumentText.IsDocument(value))
            {
                return value;
            }
        }

        return UnnamedSource;
    }

    private static IReadOnlyList<string> ObservedNamespaces(IReadOnlyDictionary<string, JsonElement> attributes)
    {
        HashSet<string> namespaces = new(StringComparer.Ordinal);
        foreach (string key in attributes.Keys)
        {
            int dot = key.IndexOf('.', StringComparison.Ordinal);
            string ns = dot >= 0 ? key[..dot] : key;
            if (!string.IsNullOrWhiteSpace(ns) && !JsonDocumentText.IsDocument(ns))
            {
                _ = namespaces.Add(ns);
            }
        }

        return [.. namespaces.Order(StringComparer.Ordinal)];
    }

    private static string? ExtractSafeAttributeString(
        IReadOnlyDictionary<string, JsonElement> attributes,
        IReadOnlyList<string> keys)
    {
        foreach (string key in keys)
        {
            if (attributes.TryGetValue(key, out JsonElement el) && el.ValueKind == JsonValueKind.String)
            {
                string? text = el.GetString();
                if (!string.IsNullOrWhiteSpace(text) && !JsonDocumentText.IsDocument(text))
                {
                    return text;
                }
            }
        }

        return null;
    }

    private static IReadOnlyList<string> ExtractSkillsInvoked(IReadOnlyDictionary<string, JsonElement>? attributes)
    {
        if (attributes is null || attributes.Count == 0)
        {
            return [];
        }

        List<string> skills = [];
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (string key in SkillAttributeKeys)
        {
            if (attributes.TryGetValue(key, out JsonElement element))
            {
                AddSkillsFromElement(element, skills, seen);
            }
        }

        string? toolName = ExtractSafeAttributeString(attributes, ToolNameKeys);
        if (string.Equals(toolName, "Skill", StringComparison.OrdinalIgnoreCase))
        {
            ExtractSkillFromToolArguments(attributes, skills, seen);
        }

        return skills;
    }

    private static void AddSkillsFromElement(JsonElement element, List<string> skills, HashSet<string> seen)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            string? raw = element.GetString();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            string trimmed = raw.Trim();
            if (trimmed.StartsWith('['))
            {
                try
                {
                    using JsonDocument doc = JsonDocument.Parse(trimmed);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement item in doc.RootElement.EnumerateArray())
                        {
                            if (item.ValueKind == JsonValueKind.String)
                            {
                                TryAddSkill(item.GetString(), skills, seen);
                            }
                        }

                        return;
                    }
                }
                catch (JsonException)
                {
                    return;
                }
            }

            TryAddSkill(trimmed, skills, seen);
            return;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    TryAddSkill(item.GetString(), skills, seen);
                }
            }
        }
    }

    private static void ExtractSkillFromToolArguments(
        IReadOnlyDictionary<string, JsonElement> attributes,
        List<string> skills,
        HashSet<string> seen)
    {
        foreach (string key in ToolArgumentKeys)
        {
            if (!attributes.TryGetValue(key, out JsonElement element))
            {
                continue;
            }

            if (element.ValueKind == JsonValueKind.Object)
            {
                AddSkillPropertyFromObject(element, skills, seen);
                return;
            }

            if (element.ValueKind == JsonValueKind.String)
            {
                string? raw = element.GetString();
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                string trimmed = raw.Trim();
                if (!trimmed.StartsWith('{'))
                {
                    continue;
                }

                try
                {
                    using JsonDocument doc = JsonDocument.Parse(trimmed);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        AddSkillPropertyFromObject(doc.RootElement, skills, seen);
                        return;
                    }
                }
                catch (JsonException)
                {
                    return;
                }
            }
        }
    }

    private static void AddSkillPropertyFromObject(JsonElement obj, List<string> skills, HashSet<string> seen)
    {
        foreach (string propKey in SkillArgumentPropertyKeys)
        {
            if (obj.TryGetProperty(propKey, out JsonElement prop) && prop.ValueKind == JsonValueKind.String)
            {
                if (TryAddSkill(prop.GetString(), skills, seen))
                {
                    return;
                }
            }
        }
    }

    private static bool TryAddSkill(string? raw, List<string> skills, HashSet<string> seen)
    {
        if (string.IsNullOrWhiteSpace(raw) || JsonDocumentText.IsDocument(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (seen.Add(trimmed))
        {
            skills.Add(trimmed);
        }

        return true;
    }

    private static long? ExtractOptionalNonNegLong(
        IReadOnlyDictionary<string, JsonElement> attributes,
        IReadOnlyList<string> keys)
    {
        foreach (string key in keys)
        {
            if (!attributes.TryGetValue(key, out JsonElement el))
            {
                continue;
            }

            if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out long longValue) && longValue >= 0)
            {
                return longValue;
            }

            if (el.ValueKind == JsonValueKind.Number
                && el.TryGetDouble(out double doubleValue)
                && double.IsFinite(doubleValue)
                && doubleValue >= 0
                && doubleValue <= long.MaxValue)
            {
                return (long)Math.Round(doubleValue, MidpointRounding.AwayFromZero);
            }
        }

        return null;
    }

    /// <summary>
    /// Extracts a finite non-negative reported cost from <paramref name="normalizedCost"/> or
    /// fallback USD cost attributes in <paramref name="attributes"/>.
    /// </summary>
    /// <param name="normalizedCost">Normalized adapter cost block.</param>
    /// <param name="attributes">Optional raw OTLP attributes inspected when <paramref name="normalizedCost"/> has no cost.</param>
    /// <returns>The reported <see cref="CollectedCost"/>, or <see langword="null"/> when absent or invalid.</returns>
    public static CollectedCost? ExtractReportedCost(
        CostBlock normalizedCost,
        IReadOnlyDictionary<string, JsonElement>? attributes)
    {
        ArgumentNullException.ThrowIfNull(normalizedCost);

        if (normalizedCost.Value is double costValue
            && double.IsFinite(costValue)
            && costValue >= 0
            && !string.IsNullOrWhiteSpace(normalizedCost.Currency)
            && !JsonDocumentText.IsDocument(normalizedCost.Currency))
        {
            return new CollectedCost(costValue, normalizedCost.Currency);
        }

        if (attributes is null)
        {
            return null;
        }

        foreach (string key in CostUsdKeys)
        {
            if (attributes.TryGetValue(key, out JsonElement el)
                && el.ValueKind == JsonValueKind.Number
                && el.TryGetDouble(out double usd)
                && double.IsFinite(usd)
                && usd >= 0)
            {
                return new CollectedCost(usd, "USD");
            }
        }

        return null;
    }

    private static string ProblemSeverityWireString(ProblemSeverity severity) => severity switch
    {
        ProblemSeverity.Error => "error",
        ProblemSeverity.Warning => "warning",
        _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, "Unknown ProblemSeverity."),
    };

    private static string? SafeOptionalText(string? value) =>
        HarnessJson.SafeOptionalText(value);

    private static string SafeProblemMessage(string? message, string fallback) =>
        string.IsNullOrWhiteSpace(message) || JsonDocumentText.IsDocument(message) ? fallback : message;


    private sealed record PreparedLog(
        int Index,
        OtlpLog Log,
        RawSpan RawSpan,
        string Source,
        string? SessionKey,
        DateTimeOffset StartedAtUtc,
        string TimestampUtc,
        string? EventName);

    private sealed record MappedRecordEntry(
        string Source,
        CollectedRecord Record);
}
