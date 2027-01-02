using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KyberDash.Data.Collector;
using KyberDash.Data.Collector.Sources;
using KyberDash.Data.Repositories;
using KyberDash.Domain;

namespace KyberDash.Data.Harnesses.Codex;

/// <summary>Native Codex rollout tool invocation extracted from <c>function_call</c>, <c>custom_tool_call</c>, or <c>local_shell_call</c>.</summary>
/// <param name="CallId">Correlation identifier from <c>call_id</c> or fallback <c>id</c>.</param>
/// <param name="ToolName">Invoked tool name.</param>
/// <param name="RawInputText">Raw <c>arguments</c>, <c>input</c>, or <c>action</c> text prior to measurement/withholding.</param>
/// <param name="IsCustomTool">True when the entry originated from <c>custom_tool_call</c>; false for <c>function_call</c> or <c>local_shell_call</c>.</param>
/// <param name="Timestamp">Optional ISO-8601 rollout entry timestamp.</param>
/// <param name="Status">Optional call-level status reported on <c>local_shell_call</c> (<c>completed</c>, <c>incomplete</c>, <c>in_progress</c>).</param>
/// <param name="WithholdInputPlainText">True when input plain text must always be withheld (such as <c>local_shell_call.action</c>), retaining size and fingerprint only.</param>
/// <param name="McpServerName">MCP server parsed from a documented <c>mcp__&lt;server&gt;</c> <c>namespace</c>, or <see langword="null"/> when the call carries none.</param>
public record CodexRolloutToolCall(
    string CallId,
    string ToolName,
    string RawInputText,
    bool IsCustomTool,
    string? Timestamp,
    string? Status = null,
    bool WithholdInputPlainText = false,
    string? McpServerName = null);

/// <summary>Native Codex rollout tool execution result extracted from <c>function_call_output</c>, <c>custom_tool_call_output</c>, or <c>local_shell_call_output</c>.</summary>
/// <param name="CallId">Correlation identifier from <c>call_id</c> or fallback <c>id</c>.</param>
/// <param name="ToolName">Optional tool name reported alongside the output.</param>
/// <param name="OutputText">Extracted result text or serialized JSON payload, when present.</param>
/// <param name="IsError">True when the tool execution failed or exited non-zero.</param>
/// <param name="ExitCode">Optional process exit code reported on the output item.</param>
/// <param name="Timestamp">Optional ISO-8601 rollout entry timestamp.</param>
public record CodexRolloutToolResult(
    string CallId,
    string? ToolName,
    string? OutputText,
    bool IsError,
    long? ExitCode,
    string? Timestamp);

/// <summary>Native Codex rollout message item extracted from <c>response_item</c> (<c>message</c>).</summary>
/// <param name="Role">Optional message role (<c>user</c>, <c>assistant</c>, <c>developer</c>, etc.).</param>
/// <param name="Text">Extracted message text.</param>
/// <param name="CorrectionRule">Matched deterministic user-correction rule, if any.</param>
/// <param name="Timestamp">Optional ISO-8601 rollout entry timestamp.</param>
public record CodexRolloutMessage(
    string? Role,
    string Text,
    string? CorrectionRule,
    string? Timestamp);

/// <summary>Native Codex rollout token usage snapshot extracted from <c>event_msg</c> (<c>token_count</c>).</summary>
/// <param name="Model">Resolved model identifier.</param>
/// <param name="InputTokens">Inclusive input token count reported by Codex.</param>
/// <param name="CachedInputTokens">Cached input token count subset.</param>
/// <param name="OutputTokens">Output token count (already inclusive of reasoning tokens for Codex).</param>
/// <param name="ReasoningTokens">Reasoning output token count subset.</param>
public record CodexRolloutUsage(
    string Model,
    long InputTokens,
    long CachedInputTokens,
    long OutputTokens,
    long ReasoningTokens);

/// <summary>Native Codex rollout turn grouping messages, tool calls, tool results, and token usage.</summary>
/// <param name="TurnIndex">One-based turn ordinal within the rollout unit.</param>
/// <param name="Timestamp">Optional ISO-8601 turn timestamp.</param>
/// <param name="Model">Resolved model identifier for the turn.</param>
/// <param name="TerminationReason">Turn completion or abort discriminator, if observed.</param>
/// <param name="ExitCode">Turn exit code, if observed.</param>
/// <param name="Usage">Optional token usage snapshot.</param>
/// <param name="Messages">Messages accumulated in this turn.</param>
/// <param name="ToolCalls">Tool calls invoked in this turn.</param>
/// <param name="ToolResults">Tool outputs observed in this turn.</param>
public record CodexRolloutTurn(
    int TurnIndex,
    string? Timestamp,
    string? Model,
    string? TerminationReason,
    int? ExitCode,
    CodexRolloutUsage? Usage,
    IReadOnlyList<CodexRolloutMessage> Messages,
    IReadOnlyList<CodexRolloutToolCall> ToolCalls,
    IReadOnlyList<CodexRolloutToolResult> ToolResults)
{
    /// <summary>Context size in force on the turn (<c>model_context_window</c>), if observed.</summary>
    public long? ModelContextWindow { get; init; }
}

/// <summary>Parsed in-memory representation of a Codex rollout JSONL source unit.</summary>
/// <param name="SessionId">Native session identifier from <c>session_meta</c>, if present.</param>
/// <param name="Model">Last observed session/turn model identifier, if any.</param>
/// <param name="SystemPrompt">System prompt or base instructions, if present.</param>
/// <param name="InstructionContext">Workspace <c>AGENTS.md</c> instruction context, if present.</param>
/// <param name="WorkingDirectory">Reported workspace working directory, if present.</param>
/// <param name="Turns">Ordered rollout turns.</param>
/// <param name="AllToolResults">All tool outputs observed across the rollout unit for cross-turn pairing.</param>
/// <param name="Problems">Structured ingest problems observed while parsing the rollout unit.</param>
public record CodexRolloutDocument(
    string? SessionId,
    string? Model,
    string? SystemPrompt,
    string? InstructionContext,
    string? WorkingDirectory,
    IReadOnlyList<CodexRolloutTurn> Turns,
    IReadOnlyList<CodexRolloutToolResult> AllToolResults,
    IReadOnlyList<CollectedProblem> Problems);

/// <summary>
/// Pure <see cref="IHarnessMapper"/> for Codex CLI rollout JSONL files, pairing <c>function_call</c>,
/// <c>custom_tool_call</c>, and <c>local_shell_call</c> items with <c>function_call_output</c>,
/// <c>custom_tool_call_output</c>, and <c>local_shell_call_output</c> by <c>call_id</c> (with <c>id</c> fallback)
/// into child <c>tool.invoke</c> <see cref="CollectedRecord"/>s.
/// </summary>
public class CodexRolloutMapper : IHarnessMapper
{
    private const string DefaultModel = "codex";
    private const string MalformedJsonCode = "MALFORMED_JSON_LINE";
    private const string UnknownEventTypeCode = "UNKNOWN_EVENT_TYPE";
    private const string DefaultToolErrorMessage = "Tool execution failed.";
    private const string IncompleteLocalShellErrorMessage = "Local shell call incomplete.";
    private const string LocalShellToolName = "local_shell";
    private const string ModelContextWindowField = "model_context_window";

    /// <inheritdoc />
    public string HarnessId => TranscriptReaderRepository.CodexHarnessId;

    /// <inheritdoc />
    public CollectedBatch Map(NativeSourceUnit unit, DateTimeOffset importedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(unit.Unit);

        string harnessId = ResolveHarnessId(unit.Unit.HarnessId);
        CollectedSource source = new(harnessId, unit.Unit.Kind, unit.Unit.SourceKey);

        if (string.IsNullOrWhiteSpace(unit.RawText))
        {
            return new CollectedBatch(source, [], [], []);
        }

        CodexRolloutDocument document = Parse(unit, importedAtUtc);
        return MapDocument(unit, harnessId, source, document);
    }

    /// <summary>
    /// Parses <paramref name="unit"/> into a strongly typed <see cref="CodexRolloutDocument"/>
    /// without touching the filesystem or ambient clock.
    /// </summary>
    /// <param name="unit">Loaded Codex rollout source unit.</param>
    /// <param name="importedAtUtc">Caller-supplied UTC import timestamp for problem metadata.</param>
    /// <returns>The parsed rollout document and any safe parse diagnostics.</returns>
    public CodexRolloutDocument Parse(NativeSourceUnit unit, DateTimeOffset importedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(unit.Unit);

        RolloutParser parser = new(unit, importedAtUtc);
        return parser.Parse();
    }

    private static CollectedBatch MapDocument(
        NativeSourceUnit unit,
        string harnessId,
        CollectedSource source,
        CodexRolloutDocument document)
    {
        if (document.Turns.Count == 0 && string.IsNullOrWhiteSpace(document.SessionId))
        {
            return new CollectedBatch(source, [], [], document.Problems);
        }

        string fileStem = Path.GetFileNameWithoutExtension(unit.Unit.SourceKey);
        string nativeSessionId = SafeOptionalText(document.SessionId)
            ?? (string.IsNullOrWhiteSpace(fileStem) ? "codex-session" : fileStem);
        string sessionKey = nativeSessionId;
        string traceId = $"synth:{harnessId}:{nativeSessionId}";

        CollectedWorkspace? workspace = SafeOptionalText(document.WorkingDirectory) is string cwd
            ? new CollectedWorkspace(cwd, null, null)
            : null;

        List<CollectedSession> sessions =
        [
            new CollectedSession(
                SessionKey: sessionKey,
                HarnessId: harnessId,
                NativeSessionId: nativeSessionId,
                Workspace: workspace,
                Title: null,
                ReportedUsage: []),
        ];

        Dictionary<string, Queue<CodexRolloutToolResult>> resultsByCallId = BuildResultLookup(document.AllToolResults);
        DateTimeOffset fallbackTimestamp = ResolveFallbackTimestamp(document.Turns);

        List<CollectedRecord> records = [];
        HashSet<string> usedRecordIds = new(StringComparer.Ordinal);

        for (int i = 0; i < document.Turns.Count; i++)
        {
            CodexRolloutTurn turn = document.Turns[i];
            string parentRecordId = EnsureUniqueRecordId(
                usedRecordIds,
                string.Create(CultureInfo.InvariantCulture, $"synth:{harnessId}:{nativeSessionId}:turn-{turn.TurnIndex}"));

            DateTimeOffset turnStartedAt = ParseTimestampOrDefault(turn.Timestamp, fallbackTimestamp);
            RecordStatus turnStatus = MapTurnStatus(turn.TerminationReason, turn.ExitCode);
            string? turnModel = SafeOptionalText(turn.Model ?? document.Model);
            string turnName = turnModel is not null ? $"codex:{turnModel}" : "codex:codex";

            List<CollectedTokenCount> tokens = BuildTurnTokens(turn.Usage);
            List<CollectedContentPart> turnParts = BuildTurnParts(document, turn, includeSessionHeaders: i == 0, turnModel);

            string? correctionRule = null;
            foreach (CodexRolloutMessage msg in turn.Messages)
            {
                if (!string.IsNullOrWhiteSpace(msg.CorrectionRule))
                {
                    correctionRule = msg.CorrectionRule;
                    break;
                }
            }

            string? turnError = turnStatus == RecordStatus.Error
                ? string.Create(CultureInfo.InvariantCulture, $"Codex turn ended with '{SafeOptionalText(turn.TerminationReason) ?? "error"}'.")
                : null;

            CollectedRecord parentRecord = new(
                RecordId: parentRecordId,
                HarnessId: harnessId,
                Op: RecordOp.LlmInvoke,
                Kind: RecordKind.Internal,
                Name: turnName,
                StartedAt: turnStartedAt,
                Status: turnStatus,
                SessionKey: sessionKey,
                ParentRecordId: null,
                TraceId: traceId,
                Model: turnModel,
                EndedAt: null,
                ReportedDurationMs: null,
                Tokens: tokens,
                ReportedCost: null,
                Parts: turnParts,
                Tool: null,
                Agent: null,
                SkillsInvoked: [],
                AgentInstanceId: null,
                ToolDefinitions: [],
                Signals: new CollectedRecordSignals(turnError, null, correctionRule, null)
                {
                    ReportedContextWindow = CollectedContextWindow.From(turn.ModelContextWindow, ModelContextWindowField),
                },
                ReportedInputTokens: turn.Usage?.InputTokens,
                ReportedOutputTokens: turn.Usage?.OutputTokens);

            records.Add(parentRecord);

            for (int t = 0; t < turn.ToolCalls.Count; t++)
            {
                CodexRolloutToolCall toolCall = turn.ToolCalls[t];
                CodexRolloutToolResult? matched = DequeueResult(resultsByCallId, toolCall.CallId);
                CollectedRecord child = BuildToolInvokeRecord(
                    parentRecord,
                    harnessId,
                    sessionKey,
                    traceId,
                    turn.TurnIndex,
                    t,
                    toolCall,
                    matched,
                    usedRecordIds);
                records.Add(child);
            }
        }

        return new CollectedBatch(source, sessions, records, document.Problems);
    }

    private static CollectedRecord BuildToolInvokeRecord(
        CollectedRecord parentRecord,
        string harnessId,
        string sessionKey,
        string traceId,
        int turnIndex,
        int toolIndex,
        CodexRolloutToolCall toolCall,
        CodexRolloutToolResult? matchedResult,
        HashSet<string> usedRecordIds)
    {
        string safeCallId = SafeOptionalText(toolCall.CallId)
            ?? string.Create(CultureInfo.InvariantCulture, $"call-{turnIndex}-{toolIndex}");
        string safeToolName = SafeOptionalText(toolCall.ToolName) ?? "tool";

        string toolKeyId = !string.IsNullOrEmpty(toolCall.CallId)
            ? toolCall.CallId
            : toolIndex.ToString(CultureInfo.InvariantCulture);
        byte[] hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{toolKeyId}:{toolCall.ToolName}:{toolCall.RawInputText}"));
        string toolHash = Convert.ToHexStringLower(hashBytes)[..12];
        string childRecordId = EnsureUniqueRecordId(usedRecordIds, $"{parentRecord.RecordId}-t{toolHash}");

        DateTimeOffset startedAt = ParseTimestampOrDefault(toolCall.Timestamp, parentRecord.StartedAt);
        DateTimeOffset? endedAt = null;
        long? durationMs = null;

        if (!string.IsNullOrEmpty(toolCall.Timestamp)
            && !string.IsNullOrEmpty(matchedResult?.Timestamp)
            && TryParseTimestamp(toolCall.Timestamp, out DateTimeOffset parsedStart)
            && TryParseTimestamp(matchedResult.Timestamp, out DateTimeOffset parsedEnd))
        {
            long diffMs = (long)Math.Round((parsedEnd - parsedStart).TotalMilliseconds);
            if (diffMs >= 0)
            {
                endedAt = parsedEnd;
                durationMs = diffMs;
            }
        }

        (RecordStatus status, bool? succeeded, string? errorMessage) = ResolveToolOutcome(toolCall, matchedResult);

        ToolContentMeasurement inputMeasurement = ToolContentMeasurer.Measure(toolCall.RawInputText, model: parentRecord.Model);
        CollectedToolContent inputContent = toolCall.WithholdInputPlainText
            ? inputMeasurement.ToToolContent(includeFingerprint: true) with { PlainText = null, OriginalUtf8BytesWhenTruncated = null }
            : inputMeasurement.ToToolContent(includeFingerprint: true);

        CollectedToolContent? resultContent = null;
        List<CollectedContentPart> parts = [];
        if (matchedResult?.OutputText is not null)
        {
            ToolContentMeasurement resultMeasurement = ToolContentMeasurer.Measure(matchedResult.OutputText, model: parentRecord.Model);
            resultContent = resultMeasurement.ToToolContent(includeFingerprint: false);

            string? plainText = resultMeasurement.IsDocument ? null : resultMeasurement.PlainText;
            CollectedWithheldText? withheld = resultMeasurement.IsDocument ? resultMeasurement.ToWithheldText() : null;
            long? originalBytes = resultMeasurement.IsDocument ? null : resultMeasurement.OriginalUtf8BytesWhenTruncated;

            parts.Add(new CollectedContentPart(
                Position: 0,
                Bucket: ContentBucket.ToolResultContent,
                PlainText: plainText,
                Withheld: withheld,
                ReportedTokens: null,
                Server: null,
                Role: "tool",
                Resident: null,
                OriginalUtf8BytesWhenTruncated: originalBytes));
        }

        CollectedError? error = errorMessage is not null ? new CollectedError(errorMessage, null) : null;

        CollectedToolCall collectedTool = new(
            CallId: safeCallId,
            ToolName: safeToolName,
            McpServerName: toolCall.McpServerName,
            McpToolName: toolCall.McpServerName is null ? null : safeToolName,
            Input: inputContent,
            Result: resultContent,
            Succeeded: succeeded,
            Error: error,
            ExitCode: matchedResult?.ExitCode);

        return new CollectedRecord(
            RecordId: childRecordId,
            HarnessId: harnessId,
            Op: RecordOp.ToolInvoke,
            Kind: RecordKind.Internal,
            Name: safeToolName,
            StartedAt: startedAt,
            Status: status,
            SessionKey: sessionKey,
            ParentRecordId: parentRecord.RecordId,
            TraceId: traceId,
            Model: null,
            EndedAt: endedAt,
            ReportedDurationMs: durationMs,
            Tokens: [],
            ReportedCost: null,
            Parts: parts,
            Tool: collectedTool,
            Agent: null,
            SkillsInvoked: [],
            AgentInstanceId: null,
            ToolDefinitions: [],
            Signals: new CollectedRecordSignals(errorMessage, null, null, null));
    }

    private static List<CollectedTokenCount> BuildTurnTokens(CodexRolloutUsage? usage)
    {
        if (usage is null)
        {
            return [];
        }

        long freshInput = Math.Max(0L, usage.InputTokens - usage.CachedInputTokens);
        long cacheRead = Math.Max(0L, usage.CachedInputTokens);
        long output = Math.Max(0L, usage.OutputTokens);

        List<CollectedTokenCount> tokens =
        [
            new CollectedTokenCount(TokenClass.Input, freshInput),
            new CollectedTokenCount(TokenClass.CacheRead, cacheRead),
            new CollectedTokenCount(TokenClass.Output, output),
        ];

        if (usage.ReasoningTokens > 0)
        {
            tokens.Add(new CollectedTokenCount(TokenClass.Reasoning, usage.ReasoningTokens));
        }

        return tokens;
    }

    private static List<CollectedContentPart> BuildTurnParts(
        CodexRolloutDocument document,
        CodexRolloutTurn turn,
        bool includeSessionHeaders,
        string? model)
    {
        List<CollectedContentPart> parts = [];
        int position = 0;

        if (includeSessionHeaders)
        {
            if (document.SystemPrompt is not null)
            {
                parts.Add(MeasurePart(position++, ContentBucket.SystemPrompt, document.SystemPrompt, "system", model));
            }

            if (document.InstructionContext is not null)
            {
                parts.Add(MeasurePart(position++, ContentBucket.InstructionContext, document.InstructionContext, "system", model));
            }
        }

        foreach (CodexRolloutMessage message in turn.Messages)
        {
            parts.Add(MeasurePart(position++, ContentBucket.ConversationHistory, message.Text, SafeOptionalText(message.Role), model));
        }

        return parts;
    }

    private static CollectedContentPart MeasurePart(
        int position,
        ContentBucket bucket,
        string text,
        string? role,
        string? model)
    {
        ToolContentMeasurement measurement = ToolContentMeasurer.Measure(text, model: model);
        string? plainText = measurement.IsDocument ? null : measurement.PlainText;
        CollectedWithheldText? withheld = measurement.IsDocument ? measurement.ToWithheldText() : null;
        long? originalBytes = measurement.IsDocument ? null : measurement.OriginalUtf8BytesWhenTruncated;

        return new CollectedContentPart(
            Position: position,
            Bucket: bucket,
            PlainText: plainText,
            Withheld: withheld,
            ReportedTokens: null,
            Server: null,
            Role: role,
            Resident: null,
            OriginalUtf8BytesWhenTruncated: originalBytes);
    }

    private static Dictionary<string, Queue<CodexRolloutToolResult>> BuildResultLookup(IReadOnlyList<CodexRolloutToolResult> results)
    {
        Dictionary<string, Queue<CodexRolloutToolResult>> lookup = new(StringComparer.Ordinal);
        foreach (CodexRolloutToolResult result in results)
        {
            if (string.IsNullOrEmpty(result.CallId))
            {
                continue;
            }

            if (!lookup.TryGetValue(result.CallId, out Queue<CodexRolloutToolResult>? queue))
            {
                queue = new Queue<CodexRolloutToolResult>();
                lookup[result.CallId] = queue;
            }

            queue.Enqueue(result);
        }

        return lookup;
    }

    private static CodexRolloutToolResult? DequeueResult(
        Dictionary<string, Queue<CodexRolloutToolResult>> resultsByCallId,
        string callId)
    {
        if (string.IsNullOrEmpty(callId))
        {
            return null;
        }

        if (resultsByCallId.TryGetValue(callId, out Queue<CodexRolloutToolResult>? queue) && queue.Count > 0)
        {
            return queue.Dequeue();
        }

        return null;
    }

    private static string EnsureUniqueRecordId(HashSet<string> usedRecordIds, string candidate) =>
        HarnessJson.EnsureUniqueRecordId(usedRecordIds, candidate);

    private static RecordStatus MapTurnStatus(string? terminationReason, int? exitCode)
    {
        if (exitCode is not null and not 0)
        {
            return RecordStatus.Error;
        }

        if (string.Equals(terminationReason, "task_complete", StringComparison.Ordinal))
        {
            return RecordStatus.Ok;
        }

        return RecordStatus.Unspecified;
    }

    private static DateTimeOffset ResolveFallbackTimestamp(IReadOnlyList<CodexRolloutTurn> turns)
    {
        foreach (CodexRolloutTurn turn in turns)
        {
            if (TryParseTimestamp(turn.Timestamp, out DateTimeOffset parsed))
            {
                return parsed;
            }

            foreach (CodexRolloutToolCall call in turn.ToolCalls)
            {
                if (TryParseTimestamp(call.Timestamp, out DateTimeOffset callTs))
                {
                    return callTs;
                }
            }

            foreach (CodexRolloutMessage message in turn.Messages)
            {
                if (TryParseTimestamp(message.Timestamp, out DateTimeOffset msgTs))
                {
                    return msgTs;
                }
            }
        }

        return DateTimeOffset.UnixEpoch;
    }

    private static DateTimeOffset ParseTimestampOrDefault(string? timestamp, DateTimeOffset fallback) =>
        TryParseTimestamp(timestamp, out DateTimeOffset parsed) ? parsed : fallback;

    private static bool TryParseTimestamp(string? timestamp, out DateTimeOffset parsed) =>
        HarnessJson.TryParseTimestamp(timestamp, out parsed);

    private static string ResolveHarnessId(string? unitHarnessId) =>
        HarnessJson.ResolveCodexHarnessId(unitHarnessId);

    private static string? NormalizeLocalShellStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return null;
        }

        if (string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase))
        {
            return "completed";
        }

        if (string.Equals(status, "incomplete", StringComparison.OrdinalIgnoreCase))
        {
            return "incomplete";
        }

        if (string.Equals(status, "in_progress", StringComparison.OrdinalIgnoreCase))
        {
            return "in_progress";
        }

        return null;
    }

    private static (RecordStatus Status, bool? Succeeded, string? ErrorMessage) ResolveToolOutcome(
        CodexRolloutToolCall toolCall,
        CodexRolloutToolResult? matchedResult)
    {
        if (string.Equals(toolCall.Status, "in_progress", StringComparison.Ordinal))
        {
            return (RecordStatus.Unset, null, null);
        }

        if (string.Equals(toolCall.Status, "incomplete", StringComparison.Ordinal))
        {
            string message = matchedResult?.OutputText is not null
                ? SafeErrorMessage(matchedResult.OutputText)
                : IncompleteLocalShellErrorMessage;
            return (RecordStatus.Error, false, message);
        }

        if (string.Equals(toolCall.Status, "completed", StringComparison.Ordinal))
        {
            if (matchedResult is { IsError: true })
            {
                return (RecordStatus.Error, false, SafeErrorMessage(matchedResult.OutputText));
            }

            return (RecordStatus.Ok, true, null);
        }

        if (matchedResult is null)
        {
            return (RecordStatus.Unset, null, null);
        }

        if (matchedResult.IsError)
        {
            return (RecordStatus.Error, false, SafeErrorMessage(matchedResult.OutputText));
        }

        return (RecordStatus.Ok, true, null);
    }

    private static bool IsKnownTopLevelEntryType(string? entryType) =>
        entryType is "session_meta"
            or "world_state"
            or "turn_context"
            or "compacted"
            or "event_msg"
            or "response_item";

    private static string SafeEventTypeLabel(string? entryType)
    {
        if (string.IsNullOrWhiteSpace(entryType) || JsonDocumentText.IsDocument(entryType))
        {
            return "unknown";
        }

        return entryType.Length > 64 ? entryType[..64] : entryType;
    }

    private static string? SafeOptionalText(string? value) =>
        string.IsNullOrWhiteSpace(value) || JsonDocumentText.IsDocument(value) ? null : value;

    /// <summary>
    /// Parses the MCP server out of a Codex tool <c>namespace</c>. Codex names a namespaced MCP
    /// tool's namespace <c>mcp__&lt;server&gt;</c> (an optional trailing <c>__</c> is the legacy
    /// qualified prefix); any other namespace, or one whose server part is ambiguous, yields
    /// <see langword="null"/> because the server is never guessed.
    /// </summary>
    private static string? ParseMcpServerFromNamespace(string? value)
    {
        const string McpPrefix = "mcp__";
        if (value is null || !value.StartsWith(McpPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        string server = value[McpPrefix.Length..];
        if (server.EndsWith("__", StringComparison.Ordinal))
        {
            server = server[..^2];
        }

        return server.Length > 0 && !server.Contains("__", StringComparison.Ordinal)
            ? SafeOptionalText(server)
            : null;
    }

    private static string SafeErrorMessage(string? outputText)
    {
        if (string.IsNullOrWhiteSpace(outputText) || JsonDocumentText.IsDocument(outputText))
        {
            return DefaultToolErrorMessage;
        }

        return outputText.Length > 512 ? outputText[..512] : outputText;
    }

    private static string FormatUtc(DateTimeOffset instant) =>
        instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static string? ReadCodexSystemPrompt(JsonElement payload) =>
        HarnessJson.ReadCodexSystemPrompt(payload);

    private static string? ReadCodexAgentsMd(JsonElement payload) =>
        HarnessJson.ReadCodexAgentsMd(payload);

    private static string? ReadCodexMessageText(JsonElement payload) =>
        HarnessJson.ReadCodexMessageText(payload);

    private static string? ReadCodexToolResultText(JsonElement payload)
    {
        if (!payload.TryGetProperty("output", out JsonElement output))
        {
            return null;
        }

        if (output.ValueKind == JsonValueKind.String)
        {
            return output.GetString();
        }

        if (output.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
        {
            return output.GetRawText();
        }

        return null;
    }

    // A token count names the size inside "info"; the start of a task names it on the event itself.
    private static long? ReadModelContextWindow(JsonElement payload)
    {
        JsonElement holder = payload.TryGetProperty("info", out JsonElement info) && info.ValueKind == JsonValueKind.Object ? info : payload;
        return HarnessJson.ReadOptionalNonNegativeLong(holder, ModelContextWindowField) is > 0 and long size ? size : null;
    }

    private static CodexRolloutUsage? TryExtractUsage(
        JsonElement payload,
        string fallbackModel,
        out string? detectedModel)
    {
        detectedModel = null;

        JsonElement usageContainer = default;
        bool hasUsage = false;
        if (payload.TryGetProperty("info", out JsonElement infoEl) && infoEl.ValueKind == JsonValueKind.Object)
        {
            detectedModel = ReadString(infoEl, "model");
            if (infoEl.TryGetProperty("last_token_usage", out JsonElement lastUsage) && lastUsage.ValueKind == JsonValueKind.Object)
            {
                usageContainer = lastUsage;
                hasUsage = true;
            }
            else if (infoEl.TryGetProperty("total_token_usage", out JsonElement totalUsage) && totalUsage.ValueKind == JsonValueKind.Object)
            {
                usageContainer = totalUsage;
                hasUsage = true;
            }
        }
        else if (payload.TryGetProperty("usage", out JsonElement directUsage) && directUsage.ValueKind == JsonValueKind.Object)
        {
            usageContainer = directUsage;
            hasUsage = true;
        }

        if (!hasUsage)
        {
            return null;
        }

        string model = detectedModel ?? ReadString(payload, "model") ?? fallbackModel;
        long inputTokens = ReadLong(usageContainer, "input_tokens");
        long cachedInputTokens = ReadLong(usageContainer, "cached_input_tokens");
        long outputTokens = ReadLong(usageContainer, "output_tokens");
        long reasoningTokens = ReadLong(usageContainer, "reasoning_output_tokens");

        return new CodexRolloutUsage(model, inputTokens, cachedInputTokens, outputTokens, reasoningTokens);
    }

    private static string? ReadStringOrRawJson(JsonElement obj, string key)
    {
        if (!obj.TryGetProperty(key, out JsonElement el))
        {
            return null;
        }

        if (el.ValueKind == JsonValueKind.String)
        {
            return el.GetString();
        }

        if (el.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
        {
            return el.GetRawText();
        }

        return null;
    }

    private static string? ReadString(JsonElement obj, string key) =>
        HarnessJson.ReadString(obj, key);

    private static bool? ReadBool(JsonElement obj, string key)
    {
        if (!obj.TryGetProperty(key, out JsonElement el))
        {
            return null;
        }

        return el.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }

    private static long ReadLong(JsonElement obj, string key) =>
        TryReadLong(obj, key, out long val) ? val : 0L;

    private static bool TryReadLong(JsonElement obj, string key, out long value)
    {
        value = 0L;
        if (!obj.TryGetProperty(key, out JsonElement el) || el.ValueKind != JsonValueKind.Number)
        {
            return false;
        }

        return el.TryGetInt64(out value);
    }

    private static bool TryReadInt(JsonElement obj, string key, out int value) =>
        HarnessJson.TryReadInt(obj, key, out value);

    private static long? TryReadNestedExitCode(JsonElement payload)
    {
        if (payload.TryGetProperty("metadata", out JsonElement meta)
            && meta.ValueKind == JsonValueKind.Object
            && TryReadLong(meta, "exit_code", out long exitCode))
        {
            return exitCode;
        }

        return null;
    }

    /// <summary>
    /// Reads one rollout source unit line by line, keeping the mutable parse state and the per-entry handlers
    /// out of the mapper's public <see cref="Parse"/> entry point.
    /// </summary>
    private sealed class RolloutParser
    {
        private readonly NativeSourceUnit _unit;
        private readonly string _harnessId;
        private readonly string _importedAtText;
        private readonly List<CodexRolloutMessage> _pendingMessages = [];
        private readonly List<CodexRolloutToolCall> _pendingCalls = [];
        private readonly List<CodexRolloutToolResult> _pendingResults = [];
        private readonly List<CodexRolloutToolResult> _allResults = [];
        private readonly List<CodexRolloutTurn> _turns = [];
        private readonly List<CollectedProblem> _problems = [];
        private string? _sessionId;
        private string? _systemPrompt;
        private string? _instructionContext;
        private string? _workingDirectory;
        private string _currentModel = DefaultModel;
        private string? _terminationReason;
        private int? _exitCode;
        private long? _modelContextWindow;
        private string? _modelContextWindowModel;
        private string? _turnTimestamp;
        private bool _dirty;
        private int _turnIndex;

        public RolloutParser(NativeSourceUnit unit, DateTimeOffset importedAtUtc)
        {
            _unit = unit;
            _harnessId = ResolveHarnessId(unit.Unit.HarnessId);
            _importedAtText = FormatUtc(importedAtUtc);
        }

        public CodexRolloutDocument Parse()
        {
            using StringReader reader = new(_unit.RawText ?? string.Empty);
            string? line;
            int lineNumber = 0;
            while ((line = reader.ReadLine()) is not null)
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                ProcessLine(line, lineNumber);
            }

            if (_dirty || (_turns.Count == 0 && (_systemPrompt is not null || _instructionContext is not null)))
            {
                _turns.Add(FlushTurn(null, null));
            }

            return new CodexRolloutDocument(
                SessionId: _sessionId,
                Model: _currentModel,
                SystemPrompt: _systemPrompt,
                InstructionContext: _instructionContext,
                WorkingDirectory: _workingDirectory,
                Turns: _turns,
                AllToolResults: _allResults,
                Problems: _problems);
        }

        private void ProcessLine(string line, int lineNumber)
        {
            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(line);
            }
            catch (JsonException)
            {
                AddMalformedProblem(lineNumber, "Skipped malformed JSONL entry at line {0}.");
                return;
            }

            using (doc)
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    AddMalformedProblem(lineNumber, "Skipped non-object JSONL entry at line {0}.");
                    return;
                }

                JsonElement entry = doc.RootElement;
                string? entryType = ReadString(entry, "type");
                string? entryTimestamp = ReadString(entry, "timestamp");

                if (!IsKnownTopLevelEntryType(entryType))
                {
                    string safeType = SafeEventTypeLabel(entryType);
                    AddProblem(
                        "unknown-event",
                        UnknownEventTypeCode,
                        string.Create(CultureInfo.InvariantCulture, $"Skipped unknown Codex rollout entry type '{safeType}' at line {lineNumber}."),
                        lineNumber);
                    return;
                }

                if (!entry.TryGetProperty("payload", out JsonElement payload) || payload.ValueKind != JsonValueKind.Object)
                {
                    return;
                }

                if (string.Equals(entryType, "session_meta", StringComparison.Ordinal))
                {
                    ApplySessionMeta(payload, entryTimestamp);
                }
                else if (string.Equals(entryType, "world_state", StringComparison.Ordinal))
                {
                    ApplyWorldState(payload, entryTimestamp);
                }
                else if (string.Equals(entryType, "turn_context", StringComparison.Ordinal))
                {
                    ApplyTurnContext(payload);
                }
                else if (string.Equals(entryType, "event_msg", StringComparison.Ordinal))
                {
                    ApplyEventMessage(payload, entryTimestamp);
                }
                else if (string.Equals(entryType, "response_item", StringComparison.Ordinal))
                {
                    ApplyResponseItem(payload, entryTimestamp, lineNumber);
                }
            }
        }

        private void ApplySessionMeta(JsonElement payload, string? entryTimestamp)
        {
            string? sid = ReadString(payload, "session_id") ?? ReadString(payload, "id");
            if (!string.IsNullOrEmpty(sid))
            {
                _sessionId = sid;
            }

            string? prompt = ReadCodexSystemPrompt(payload);
            if (!string.IsNullOrEmpty(prompt))
            {
                _systemPrompt = prompt;
            }

            string? modelFromMeta = ReadString(payload, "model");
            if (!string.IsNullOrEmpty(modelFromMeta))
            {
                _currentModel = modelFromMeta;
            }

            string? cwd = ReadString(payload, "cwd");
            if (!string.IsNullOrEmpty(cwd))
            {
                _workingDirectory = cwd;
            }

            _turnTimestamp ??= entryTimestamp;
            _dirty = true;
        }

        private void ApplyWorldState(JsonElement payload, string? entryTimestamp)
        {
            string? agentsMd = ReadCodexAgentsMd(payload);
            if (!string.IsNullOrEmpty(agentsMd))
            {
                _instructionContext = agentsMd;
                _turnTimestamp ??= entryTimestamp;
                _dirty = true;
            }
        }

        private void ApplyTurnContext(JsonElement payload)
        {
            string? contextModel = ReadString(payload, "model");
            if (!string.IsNullOrEmpty(contextModel))
            {
                _currentModel = contextModel;
            }

            string? cwd = ReadString(payload, "cwd");
            if (!string.IsNullOrEmpty(cwd))
            {
                _workingDirectory = cwd;
            }
        }

        private void ApplyEventMessage(JsonElement payload, string? entryTimestamp)
        {
            string? eventType = ReadString(payload, "type");
            if (ReadModelContextWindow(payload) is long size)
            {
                _modelContextWindow = size;
                _modelContextWindowModel = null;
            }

            if (string.Equals(eventType, "task_complete", StringComparison.Ordinal))
            {
                ApplyTaskComplete();
            }
            else if (eventType is "task_failed" or "error")
            {
                int failCode = TryReadInt(payload, "exit_code", out int parsedCode) ? parsedCode : 1;
                ApplyTaskFailure(eventType, failCode);
            }
            else if (eventType is "turn_aborted" or "cancelled")
            {
                ApplyTurnAborted();
            }
            else if (string.Equals(eventType, "token_count", StringComparison.Ordinal))
            {
                CodexRolloutUsage? usage = TryExtractUsage(payload, _currentModel, out string? detectedModel);
                if (!string.IsNullOrEmpty(detectedModel))
                {
                    _currentModel = detectedModel;
                }

                _turns.Add(FlushTurn(entryTimestamp, usage));
            }
        }

        private void ApplyTaskComplete()
        {
            if (!_dirty && _turns.Count > 0)
            {
                CodexRolloutTurn last = _turns[^1];
                _turns[^1] = last with { TerminationReason = "task_complete", ExitCode = 0 };
            }
            else
            {
                _terminationReason = "task_complete";
                _exitCode = 0;
                _dirty = true;
            }
        }

        private void ApplyTaskFailure(string reason, int failCode)
        {
            if (!_dirty && _turns.Count > 0)
            {
                CodexRolloutTurn last = _turns[^1];
                _turns[^1] = last with { TerminationReason = reason, ExitCode = failCode };
            }
            else
            {
                _terminationReason = reason;
                _exitCode = failCode;
                _dirty = true;
            }
        }

        private void ApplyTurnAborted()
        {
            if (!_dirty && _turns.Count > 0)
            {
                CodexRolloutTurn last = _turns[^1];
                _turns[^1] = last with { TerminationReason = "aborted" };
            }
            else
            {
                _terminationReason = "aborted";
                _dirty = true;
            }
        }

        private void ApplyResponseItem(JsonElement payload, string? entryTimestamp, int lineNumber)
        {
            string? itemType = ReadString(payload, "type");
            if (string.Equals(itemType, "message", StringComparison.Ordinal))
            {
                ApplyMessageItem(payload, entryTimestamp);
            }
            else if (string.Equals(itemType, "function_call", StringComparison.Ordinal))
            {
                ApplyFunctionCall(payload, entryTimestamp);
            }
            else if (string.Equals(itemType, "custom_tool_call", StringComparison.Ordinal))
            {
                ApplyCustomToolCall(payload, entryTimestamp);
            }
            else if (string.Equals(itemType, "local_shell_call", StringComparison.Ordinal))
            {
                ApplyLocalShellCall(payload, entryTimestamp, lineNumber);
            }
            else if (itemType is "function_call_output" or "custom_tool_call_output" or "local_shell_call_output")
            {
                ApplyToolOutput(payload, entryTimestamp);
            }
        }

        private void ApplyMessageItem(JsonElement payload, string? entryTimestamp)
        {
            string? text = ReadCodexMessageText(payload);
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            string? role = ReadString(payload, "role");
            CorrectionDetectionResult correction = CanonFindings.DetectUserCorrection(text);
            _pendingMessages.Add(new CodexRolloutMessage(
                Role: role,
                Text: text,
                CorrectionRule: correction.Matched ? correction.Rule : null,
                Timestamp: entryTimestamp));
            _turnTimestamp ??= entryTimestamp;
            _dirty = true;
        }

        private void ApplyFunctionCall(JsonElement payload, string? entryTimestamp)
        {
            string callId = ReadString(payload, "call_id") ?? ReadString(payload, "id") ?? string.Empty;
            string? name = ReadString(payload, "name");
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            string rawArgs = ReadStringOrRawJson(payload, "arguments")
                ?? ReadStringOrRawJson(payload, "input")
                ?? "{}";
            _pendingCalls.Add(new CodexRolloutToolCall(
                CallId: callId,
                ToolName: name,
                RawInputText: rawArgs,
                IsCustomTool: false,
                Timestamp: entryTimestamp,
                McpServerName: ParseMcpServerFromNamespace(ReadString(payload, "namespace"))));
            _turnTimestamp ??= entryTimestamp;
            _dirty = true;
        }

        private void ApplyCustomToolCall(JsonElement payload, string? entryTimestamp)
        {
            string callId = ReadString(payload, "call_id") ?? ReadString(payload, "id") ?? string.Empty;
            string? name = ReadString(payload, "name");
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            string rawInput = ReadStringOrRawJson(payload, "input")
                ?? ReadStringOrRawJson(payload, "arguments")
                ?? string.Empty;
            _pendingCalls.Add(new CodexRolloutToolCall(
                CallId: callId,
                ToolName: name,
                RawInputText: rawInput,
                IsCustomTool: true,
                Timestamp: entryTimestamp));
            _turnTimestamp ??= entryTimestamp;
            _dirty = true;
        }

        private void ApplyLocalShellCall(JsonElement payload, string? entryTimestamp, int lineNumber)
        {
            string callId = ReadString(payload, "call_id") ?? ReadString(payload, "id") ?? string.Empty;
            string rawAction = ReadStringOrRawJson(payload, "action") ?? "{}";
            string? rawStatus = ReadString(payload, "status");
            string? normalizedStatus = NormalizeLocalShellStatus(rawStatus);
            if (rawStatus is not null && normalizedStatus is null)
            {
                string safeStatus = SafeEventTypeLabel(rawStatus);
                AddProblem(
                    "unknown-local-shell-status",
                    UnknownEventTypeCode,
                    string.Create(CultureInfo.InvariantCulture, $"Skipped unrecognized local_shell_call status '{safeStatus}' at line {lineNumber}."),
                    lineNumber);
            }

            _pendingCalls.Add(new CodexRolloutToolCall(
                CallId: callId,
                ToolName: LocalShellToolName,
                RawInputText: rawAction,
                IsCustomTool: false,
                Timestamp: entryTimestamp,
                Status: normalizedStatus,
                WithholdInputPlainText: true));
            _turnTimestamp ??= entryTimestamp;
            _dirty = true;
        }

        private void ApplyToolOutput(JsonElement payload, string? entryTimestamp)
        {
            string callId = ReadString(payload, "call_id") ?? ReadString(payload, "id") ?? string.Empty;
            string? toolName = ReadString(payload, "name");
            string? outputText = ReadCodexToolResultText(payload);
            long? toolExitCode = TryReadLong(payload, "exit_code", out long ec)
                ? ec
                : TryReadNestedExitCode(payload);
            string? statusText = ReadString(payload, "status");
            bool isError = ReadBool(payload, "is_error") == true
                || string.Equals(statusText, "error", StringComparison.OrdinalIgnoreCase)
                || string.Equals(statusText, "failed", StringComparison.OrdinalIgnoreCase)
                || string.Equals(statusText, "incomplete", StringComparison.OrdinalIgnoreCase)
                || (toolExitCode.HasValue && toolExitCode.Value != 0);

            if (!string.IsNullOrEmpty(callId))
            {
                CodexRolloutToolResult result = new(
                    CallId: callId,
                    ToolName: toolName,
                    OutputText: outputText,
                    IsError: isError,
                    ExitCode: toolExitCode,
                    Timestamp: entryTimestamp);
                _pendingResults.Add(result);
                _allResults.Add(result);
            }

            if (_turns.Count == 0 && !_dirty)
            {
                _turnTimestamp ??= entryTimestamp;
            }
        }

        private CodexRolloutTurn FlushTurn(string? fallbackTimestamp, CodexRolloutUsage? usage)
        {
            _turnIndex++;
            string model = usage?.Model ?? _currentModel;

            // The start of a task names the size before the file names the task's model, so a size belongs to
            // the first model named after it, and to no other. The placeholder model does not claim it.
            if (!string.Equals(model, DefaultModel, StringComparison.Ordinal))
            {
                _modelContextWindowModel ??= model;
            }

            CodexRolloutTurn turn = new(
                TurnIndex: _turnIndex,
                Timestamp: _turnTimestamp ?? fallbackTimestamp,
                Model: model,
                TerminationReason: _terminationReason,
                ExitCode: _exitCode,
                Usage: usage,
                Messages: [.. _pendingMessages],
                ToolCalls: [.. _pendingCalls],
                ToolResults: [.. _pendingResults])
            {
                ModelContextWindow = _modelContextWindowModel is null || string.Equals(_modelContextWindowModel, model, StringComparison.Ordinal)
                    ? _modelContextWindow
                    : null,
            };

            _pendingMessages.Clear();
            _pendingCalls.Clear();
            _pendingResults.Clear();
            _terminationReason = null;
            _exitCode = null;
            _turnTimestamp = null;
            _dirty = false;
            return turn;
        }

        private void AddMalformedProblem(int lineNumber, string messageTemplate)
        {
            AddProblem(
                "malformed-json",
                MalformedJsonCode,
                string.Format(CultureInfo.InvariantCulture, messageTemplate, lineNumber),
                lineNumber);
        }

        private void AddProblem(string keyPrefix, string code, string message, int lineNumber)
        {
            _problems.Add(new CollectedProblem(
                ProblemKey: string.Create(CultureInfo.InvariantCulture, $"{keyPrefix}:{_unit.Unit.SourceKey}:{lineNumber}"),
                Severity: "warning",
                Code: code,
                Message: message,
                Location: _unit.Unit.SourceKey,
                HarnessId: _harnessId,
                TimestampUtc: _importedAtText));
        }
    }
}
