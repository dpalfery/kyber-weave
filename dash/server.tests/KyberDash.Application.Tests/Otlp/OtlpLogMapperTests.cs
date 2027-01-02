using System.Text.Json;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Data.Collector;
using KyberDash.Data.Harnesses.Otlp;
using KyberDash.Data.Tokenization;
using KyberDash.Domain;
using Xunit;

namespace KyberDash.Application.Tests.Otlp;

/// <summary>
/// Unit tests for <see cref="OtlpLogMapper"/> verifying on-receipt OTLP log mapping to
/// relational collector DTOs and payload-free <c>ingest_problem</c> recording for unmappable logs.
/// </summary>
public class OtlpLogMapperTests
{
    [Fact]
    public void Map_EmptyBatch_ReturnsEmptyBatchesProblemsAndZeroOutcome()
    {
        OtlpLogMapResult result = OtlpLogMapper.Map([]);

        Assert.Empty(result.Batches);
        Assert.Empty(result.StandaloneProblems);
        Assert.Equal(new IngestOutcome(0, 0, 0), result.Outcome);
    }

    /// <summary>
    /// A Claude Code <c>api_request_body</c> event carries the request JSON, not a log message: it becomes
    /// parsed content held for its model call and produces no record of its own (R1, R2).
    /// </summary>
    [Fact]
    public void Map_ClaudeRequestBodyLog_EmitsCandidateAndNoRecord()
    {
        string rawBody = """
        {"model":"claude-sonnet-4-5","system":[{"type":"text","text":"system one"},{"type":"text","text":"system two"}],
        "tools":[{"name":"Bash","description":"runs"},{"name":"mcp__docs__lookup","server":"kw-docs","description":"looks"}],
        "messages":[
          {"role":"user","content":"plain user text"},
          {"role":"assistant","content":[{"type":"text","text":"assistant text"},{"type":"thinking","thinking":"secret reasoning"},{"type":"image","source":{"data":"bytes"}}]},
          {"role":"system","content":[{"type":"text","text":"The following skills are available"}]},
          {"role":"user","content":[{"type":"tool_result","tool_use_id":"t1","content":"tool output"}]}
        ],"stream":true}
        """;
        OtlpLog log = ClaudeRequestBodyLog("log-claude-1", rawBody, model: "claude-sonnet-4-5");

        OtlpLogMapResult result = OtlpLogMapper.Map([log]);

        Assert.Equal(new IngestOutcome(1, 0, 0), result.Outcome);
        Assert.Empty(result.Batches);
        Assert.Empty(result.StandaloneProblems);

        CollectedClaudeRequestBodyCandidate candidate = Assert.Single(result.RequestBodies);
        Assert.Equal("log-claude-1", candidate.LogId);
        Assert.Equal("abc00000000000000000000000000001", candidate.TraceId);
        Assert.Equal("0000000000000001", candidate.SpanId);
        Assert.Equal("sess-claude-body", candidate.SessionKey);
        Assert.Equal("claude-sonnet-4-5", candidate.Model);

        Assert.Equal(
            [
                (ContentBucket.SystemPrompt, "system one", null),
                (ContentBucket.SystemPrompt, "system two", null),
                (ContentBucket.ConversationHistory, "plain user text", "user"),
                (ContentBucket.ConversationHistory, "assistant text", "assistant"),
                (ContentBucket.ConversationHistory, "[image block]", "assistant"),
                (ContentBucket.ConversationHistory, "The following skills are available", "system"),
                (ContentBucket.ToolResultContent, "tool output", "user"),
            ],
            candidate.Parts.Select(static p => (p.Bucket, p.Text, p.Role)));

        Assert.Equal(2, candidate.ToolDefinitions.Count);
        CollectedToolDefinition bash = candidate.ToolDefinitions[0];
        Assert.Equal(0, bash.Position);
        Assert.Equal("Bash", bash.ToolName);
        Assert.Null(bash.Server);
        Assert.True(bash.SchemaTokens > 0);
        Assert.Equal(LocalTextTokenizer.Shared.Count(
            "{\"name\":\"Bash\",\"description\":\"runs\"}", "claude-sonnet-4-5").Count, bash.SchemaTokens);

        CollectedToolDefinition docs = candidate.ToolDefinitions[1];
        Assert.Equal(1, docs.Position);
        Assert.Equal("mcp__docs__lookup", docs.ToolName);
        Assert.Equal("kw-docs", docs.Server);
        Assert.True(docs.SchemaTokens > 0);
    }

    /// <summary>A body log in the fixture shape carries its JSON in the <c>body</c> attribute.</summary>
    [Fact]
    public void Map_ClaudeRequestBodyLogWithBodyAttribute_EmitsCandidate()
    {
        OtlpLog log = ClaudeRequestBodyLog(
            "log-claude-attr",
            bodyInAttribute: "{\"messages\":[{\"role\":\"user\",\"content\":\"from attribute\"}]}",
            model: "claude-sonnet-4-5");

        OtlpLogMapResult result = OtlpLogMapper.Map([log]);

        Assert.Equal(new IngestOutcome(1, 0, 0), result.Outcome);
        Assert.Empty(result.Batches);
        Assert.Empty(result.StandaloneProblems);
        CollectedClaudeRequestBodyCandidate candidate = Assert.Single(result.RequestBodies);
        Assert.Equal([(ContentBucket.ConversationHistory, "from attribute", "user")],
            candidate.Parts.Select(static p => (p.Bucket, p.Text, p.Role)));
    }

    /// <summary>
    /// Claude Code Desktop names its body event without the <c>claude_code.</c> prefix and exports it under the
    /// <c>com.anthropic.claude_code.events</c> scope; the log is still a Claude body log.
    /// </summary>
    [Fact]
    public void Map_DesktopRequestBodyLog_IsAttributedToClaudeByItsScope()
    {
        OtlpLog log = new(
            LogId: "log-desktop-1",
            TraceId: "5a1e0000000000000000000000000001",
            SpanId: "0000000000000001",
            SessionId: "sess-desktop",
            Timestamp: "2026-11-19T12:00:00.000Z",
            Body: "claude_code.api_request_body",
            Attributes: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["event.name"] = JsonSerializer.SerializeToElement("api_request_body"),
                ["body"] = JsonSerializer.SerializeToElement("""{"model":"claude-sonnet-5-5","system":"desktop system"}"""),
            },
            Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["service.name"] = JsonSerializer.SerializeToElement("claude-code-desktop"),
            },
            Scope: new OtlpScope("com.anthropic.claude_code.events", null));

        OtlpLogMapResult result = OtlpLogMapper.Map([log]);

        Assert.Empty(result.Batches);
        Assert.Empty(result.StandaloneProblems);
        CollectedClaudeRequestBodyCandidate candidate = Assert.Single(result.RequestBodies);
        Assert.Equal("desktop system", Assert.Single(candidate.Parts).Text);
    }

    /// <summary>
    /// A Claude log whose text merely repeats its event name supplies no conversation content: the request
    /// body lives in the attribute, and a log that lacks one must not fabricate a part from its own label.
    /// </summary>
    [Fact]
    public void Map_ClaudeEventLogWhoseBodyRepeatsEventName_GainsNoConversationPart()
    {
        OtlpLog log = new(
            LogId: "log-claude-event",
            TraceId: "abc00000000000000000000000000002",
            SpanId: "0000000000000002",
            SessionId: "sess-claude-event",
            Timestamp: "2026-11-19T12:00:00.000Z",
            Body: "claude_code.api_request_body",
            Attributes: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["event.name"] = JsonSerializer.SerializeToElement("api_request_body"),
            },
            Resource: ClaudeResource,
            Scope: ClaudeScope);

        OtlpLogMapResult result = OtlpLogMapper.Map([log]);

        Assert.Equal(new IngestOutcome(1, 0, 0), result.Outcome);
        Assert.Empty(result.Batches);
        Assert.Empty(result.RequestBodies);
        CollectedProblem problem = Assert.Single(result.StandaloneProblems);
        Assert.Equal(OtlpLogMapper.ClaudeRequestBodyUnusableCode, problem.Code);
        Assert.Equal("warning", problem.Severity);
        Assert.DoesNotContain("claude_code.api_request_body", problem.Message, StringComparison.Ordinal);
    }

    /// <summary>Every unusable body form in D7 produces a warning that carries no payload text.</summary>
    [Theory]
    [InlineData("body_truncated")]
    [InlineData("body_eats_own_tail")]
    [InlineData("body_garbage")]
    [InlineData("body_by_reference")]
    [InlineData("body_missing")]
    public void Map_ClaudeRequestBodyUnusableForm_WarnsWithoutPayloadText(string form)
    {
        string? rawBody = form switch
        {
            "body_eats_own_tail" => "{\"model\":\"claude-sonnet-4-5\",\"system\":[{\"type\":\"text\",\"text\":\"cut mid-string",
            "body_garbage" => "{oops not json at all}",
            _ => null,
        };
        Dictionary<string, JsonElement> attributes = new(StringComparer.Ordinal)
        {
            ["event.name"] = JsonSerializer.SerializeToElement("api_request_body"),
        };
        if (rawBody is not null)
        {
            attributes["body"] = JsonSerializer.SerializeToElement(rawBody);
        }

        if (form == "body_truncated")
        {
            attributes["body"] = JsonSerializer.SerializeToElement("{\"system\":[{\"type\":\"text\",\"text\":\"cut");
            attributes["body_truncated"] = JsonSerializer.SerializeToElement("true");
        }

        if (form == "body_by_reference")
        {
            attributes["body_ref"] = JsonSerializer.SerializeToElement("/home/dev/.claude/requests/req_01ABC.json");
        }

        OtlpLog log = new(
            LogId: "log-claude-unusable",
            TraceId: "abc00000000000000000000000000003",
            SpanId: "0000000000000003",
            SessionId: "sess-claude-unusable",
            Timestamp: "2026-11-19T12:00:00.000Z",
            Body: "claude_code.api_request_body",
            Attributes: attributes,
            Resource: ClaudeResource,
            Scope: ClaudeScope);

        OtlpLogMapResult result = OtlpLogMapper.Map([log]);

        Assert.Empty(result.Batches);
        Assert.Empty(result.RequestBodies);
        CollectedProblem problem = Assert.Single(result.StandaloneProblems);
        Assert.Equal(OtlpLogMapper.ClaudeRequestBodyUnusableCode, problem.Code);
        Assert.Equal("warning", problem.Severity);
        Assert.DoesNotContain("/home/dev", problem.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("req_01ABC", problem.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("cut mid-string", problem.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("oops not json", problem.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("{", problem.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A log carrying a model with its own published tokenizer counts its body part with that
    /// tokenizer: the measured tokens equal the model's own figure, not the stand-in's.
    /// </summary>
    [Fact]
    public void Map_CountsBodyPartsWithTheLogModelOwnTokenizer()
    {
        string body = "{\"こんにちは\":\"世界\"}";
        OtlpLog log = new(
            LogId: "log-model-own",
            TraceId: "cccccccccccccccccccccccccccccccc",
            SpanId: "3333333333333333",
            SessionId: "sess-model-own",
            Timestamp: "2026-11-19T12:10:00.000Z",
            Body: body,
            Attributes: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["event.name"] = JsonSerializer.SerializeToElement("codex.api_request"),
                ["gen_ai.request.model"] = JsonSerializer.SerializeToElement("gpt-3.5-turbo"),
                ["gen_ai.usage.input_tokens"] = JsonSerializer.SerializeToElement(120),
                ["gen_ai.usage.output_tokens"] = JsonSerializer.SerializeToElement(30),
            },
            Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["service.name"] = JsonSerializer.SerializeToElement("codex"),
            },
            Scope: new OtlpScope("codex", "0.1.0"));

        OtlpLogMapResult result = OtlpLogMapper.Map([log]);

        Assert.Equal(new IngestOutcome(1, 0, 0), result.Outcome);
        CollectedRecord record = Assert.Single(Assert.Single(result.Batches).Records);
        Assert.Equal("gpt-3.5-turbo", record.Model);
        CollectedContentPart part = Assert.Single(record.Parts);
        Assert.Null(part.PlainText);
        Assert.NotNull(part.Withheld);
        Assert.Equal(LocalTextTokenizer.Shared.Count(body, "gpt-3.5-turbo").Count, part.Withheld!.MeasuredTokens);
        Assert.NotEqual(LocalTextTokenizer.Shared.Count(body, null).Count, part.Withheld.MeasuredTokens);
    }

    private static readonly Dictionary<string, JsonElement> ClaudeResource = new(StringComparer.Ordinal)
    {
        ["service.name"] = JsonSerializer.SerializeToElement("claude-code"),
    };

    private static readonly OtlpScope ClaudeScope = new("claude_code", "1.0.0");

    /// <summary>
    /// A Claude Code <c>api_request_body</c> log, its JSON either in the log body or the <c>body</c> attribute.
    /// </summary>
    private static OtlpLog ClaudeRequestBodyLog(
        string logId,
        string? body = null,
        string? bodyInAttribute = null,
        string? model = null)
    {
        Dictionary<string, JsonElement> attributes = new(StringComparer.Ordinal)
        {
            ["event.name"] = JsonSerializer.SerializeToElement("api_request_body"),
        };
        if (model is not null)
        {
            attributes["gen_ai.request.model"] = JsonSerializer.SerializeToElement(model);
        }

        if (bodyInAttribute is not null)
        {
            attributes["body"] = JsonSerializer.SerializeToElement(bodyInAttribute);
        }

        return new OtlpLog(
            LogId: logId,
            TraceId: "abc00000000000000000000000000001",
            SpanId: "0000000000000001",
            SessionId: "sess-claude-body",
            Timestamp: "2026-11-19T12:00:00.000Z",
            Body: body ?? "claude_code.api_request_body",
            Attributes: attributes,
            Resource: ClaudeResource,
            Scope: ClaudeScope);
    }

    /// <summary>
    /// A Codex <c>codex.tool_result</c> OTLP log shaped like the Codex exporter emits it: the
    /// event carries its tool name, call id, outcome and duration, with its span id naming the
    /// model call it belongs to.
    /// </summary>
    private static OtlpLog CodexToolResultLog(
        string logId,
        string sessionKey,
        string? spanId,
        string? callId,
        string? toolName)
    {
        Dictionary<string, JsonElement> attributes = new(StringComparer.Ordinal)
        {
            ["event.name"] = JsonSerializer.SerializeToElement("codex.tool_result"),
            ["conversation.id"] = JsonSerializer.SerializeToElement(sessionKey),
            ["success"] = JsonSerializer.SerializeToElement(true),
            ["duration_ms"] = JsonSerializer.SerializeToElement(120),
            ["output"] = JsonSerializer.SerializeToElement("ok"),
        };
        if (toolName is not null)
        {
            attributes["tool_name"] = JsonSerializer.SerializeToElement(toolName);
        }

        if (callId is not null)
        {
            attributes["call_id"] = JsonSerializer.SerializeToElement(callId);
        }

        return new OtlpLog(
            LogId: logId,
            TraceId: "0102030405060708090a0b0c0d0e0f10",
            SpanId: spanId,
            SessionId: null,
            Timestamp: "2026-11-19T12:00:01.000Z",
            Body: "Codex tool result",
            Attributes: attributes,
            Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["service.name"] = JsonSerializer.SerializeToElement("codex_cli_rs"),
            },
            Scope: new OtlpScope("codex.otel", "1.0.0"));
    }

    [Fact]
    public void Map_AttributedLogWithPlainTextBody_PersistsBoundedPlainTextPart()
    {
        OtlpLog log = new(
            LogId: "log-codex-1",
            TraceId: "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
            SpanId: null,
            SessionId: "sess-codex-log",
            Timestamp: "2026-11-19T12:05:00.000Z",
            Body: "Summarize the failing test output.",
            Attributes: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["event.name"] = JsonSerializer.SerializeToElement("codex.user_prompt"),
                ["codex.turn"] = JsonSerializer.SerializeToElement("1"),
            },
            Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            Scope: new OtlpScope("codex", "0.1.0"));

        OtlpLogMapResult result = OtlpLogMapper.Map([log]);

        Assert.Equal(new IngestOutcome(1, 0, 0), result.Outcome);
        CollectedBatch batch = Assert.Single(result.Batches);
        Assert.Equal("codex", batch.Source.HarnessId);
        Assert.Equal("otlp", batch.Source.Locator);

        CollectedRecord record = Assert.Single(batch.Records);
        CollectedContentPart part = Assert.Single(record.Parts);
        Assert.Equal(ContentBucket.UserPrompt, part.Bucket);
        Assert.Equal("Summarize the failing test output.", part.PlainText);
        Assert.Null(part.Withheld);
    }

    /// <summary>
    /// A Codex <c>codex.tool_result</c> log maps to a <c>tool.invoke</c> record carrying its tool
    /// call, attributed to harness <c>codex</c>, instead of the generic <c>codex.tool_result</c>
    /// record the adapter would emit. The log's span id stays the parent link to its model call,
    /// and the record adds no tokens, cost or turn.
    /// </summary>
    [Fact]
    public void Map_CodexToolResultLog_MapsToolInvokeRecordInsteadOfGenericRecord()
    {
        OtlpLogMapResult result = OtlpLogMapper.Map(
            [CodexToolResultLog("log-codex-tool-1", "sess-codex-tools", "aabbccddeeff0101", "call_tool_1", "shell")]);

        Assert.Equal(new IngestOutcome(1, 0, 0), result.Outcome);
        CollectedBatch batch = Assert.Single(result.Batches);
        Assert.Equal("codex", batch.Source.HarnessId);

        CollectedRecord record = Assert.Single(batch.Records);
        Assert.Equal("log-codex-tool-1", record.RecordId);
        Assert.Equal("codex", record.HarnessId);
        Assert.Equal(RecordOp.ToolInvoke, record.Op);
        Assert.Equal("shell", record.Name);
        Assert.Equal("aabbccddeeff0101", record.ParentRecordId);
        Assert.Equal("sess-codex-tools", record.SessionKey);
        Assert.Equal(RecordStatus.Ok, record.Status);
        Assert.Equal(120L, record.ReportedDurationMs);
        Assert.Empty(record.Tokens);
        Assert.Null(record.ReportedCost);
        Assert.Empty(record.Parts);

        Assert.NotNull(record.Tool);
        Assert.Equal("call_tool_1", record.Tool.CallId);
        Assert.Equal("shell", record.Tool.ToolName);
        Assert.True(record.Tool.Succeeded);

        CollectedSession session = Assert.Single(batch.Sessions);
        Assert.Equal("sess-codex-tools", session.SessionKey);
        Assert.Equal("codex", session.HarnessId);
    }

    /// <summary>
    /// Three Codex tool results in one batch keep all three tool calls, and none becomes a model
    /// turn or reports tokens.
    /// </summary>
    [Fact]
    public void Map_ThreeCodexToolResultLogs_KeepsThreeToolCalls()
    {
        OtlpLogMapResult result = OtlpLogMapper.Map(
        [
            CodexToolResultLog("log-codex-tool-a", "sess-codex-tools", "aabbccddeeff0101", "call_tool_1", "shell"),
            CodexToolResultLog("log-codex-tool-b", "sess-codex-tools", "aabbccddeeff0102", "call_tool_2", "apply_patch"),
            CodexToolResultLog("log-codex-tool-c", "sess-codex-tools", "aabbccddeeff0103", "call_tool_3", "shell"),
        ]);

        Assert.Equal(new IngestOutcome(3, 0, 0), result.Outcome);
        CollectedBatch batch = Assert.Single(result.Batches);
        Assert.Equal(3, batch.Records.Count);
        Assert.All(batch.Records, static record =>
        {
            Assert.Equal(RecordOp.ToolInvoke, record.Op);
            Assert.NotNull(record.Tool);
            Assert.Empty(record.Tokens);
            Assert.Null(record.ReportedCost);
        });
        Assert.Equal(3, batch.Records.Select(static r => r.Tool!.CallId).Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>
    /// A malformed Codex tool-result log reports a payload-free problem and no generic record,
    /// and two logs sharing a log id get distinct problem keys.
    /// </summary>
    [Fact]
    public void Map_CodexToolResultWithoutCallId_RecordsProblemWithUniqueKey()
    {
        OtlpLogMapResult result = OtlpLogMapper.Map(
        [
            CodexToolResultLog("log-codex-tool-bad", "sess-codex-tools", "aabbccddeeff0104", callId: null, toolName: "shell"),
            CodexToolResultLog("log-codex-tool-bad", "sess-codex-tools", "aabbccddeeff0104", callId: null, toolName: "shell"),
        ]);

        Assert.Empty(result.Batches);
        Assert.Equal(new IngestOutcome(0, 0, 2), result.Outcome);
        Assert.Equal(2, result.StandaloneProblems.Count);
        Assert.All(result.StandaloneProblems, static problem =>
        {
            Assert.Equal(CodexToolResultMapper.InvalidToolResultCode, problem.Code);
            Assert.Equal("codex", problem.HarnessId);
            Assert.Equal("sess-codex-tools", problem.SessionKey);
        });
        Assert.Equal(
            2,
            result.StandaloneProblems.Select(static p => p.ProblemKey).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Map_UnattributableLog_RecordsIngestProblemWithZeroRawPayloadKept()
    {
        OtlpLog unknown = new(
            LogId: "log-unknown-1",
            TraceId: "cccccccccccccccccccccccccccccccc",
            SpanId: "2222222222222222",
            SessionId: "sess-unknown",
            Timestamp: "2026-11-19T12:10:00.000Z",
            Body: "sensitive-raw-log-body-never-persist",
            Attributes: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["mystery.vendor_secret"] = JsonSerializer.SerializeToElement("secret-value-do-not-store"),
            },
            Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["service.name"] = JsonSerializer.SerializeToElement("mystery-service"),
            },
            Scope: new OtlpScope());

        OtlpLogMapResult result = OtlpLogMapper.Map([unknown]);

        Assert.Empty(result.Batches);
        Assert.Equal(new IngestOutcome(0, 0, 1), result.Outcome);

        CollectedProblem problem = Assert.Single(result.StandaloneProblems);
        Assert.Equal("OTLP_LOG_UNATTRIBUTED", problem.Code);
        Assert.DoesNotContain("sensitive-raw-log-body-never-persist", problem.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-value-do-not-store", problem.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("{", problem.Message, StringComparison.Ordinal);
        Assert.Equal("2222222222222222", problem.SpanId);
        Assert.Equal("sess-unknown", problem.SessionKey);
        Assert.Null(problem.HarnessId);

        InMemoryRelationalStore store = new();
        store.WriteProblem(problem);
        Assert.Equal(1, store.CountIngestProblems());
        Assert.Equal(0, store.CountRecords());
    }

    [Fact]
    public void Map_InvalidTimestampOrValidationFailure_RecordsIngestProblemWithoutKeepingPayload()
    {
        OtlpLog badTimestamp = new(
            LogId: "log-bad-ts",
            TraceId: null,
            SpanId: null,
            SessionId: null,
            Timestamp: "not-a-timestamp",
            Body: "raw-body-must-not-appear",
            Attributes: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["claude_code.event"] = JsonSerializer.SerializeToElement("api_request"),
            },
            Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            Scope: new OtlpScope());

        OtlpLog negativeTokens = new(
            LogId: "log-neg-tokens",
            TraceId: null,
            SpanId: null,
            SessionId: "sess-bad",
            Timestamp: "2026-11-19T12:15:00.000Z",
            Body: "{\"secret\":\"negative-token-body\"}",
            Attributes: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["claude.session_id"] = JsonSerializer.SerializeToElement("sess-bad"),
                ["gen_ai.usage.input_tokens"] = JsonSerializer.SerializeToElement(10),
                ["gen_ai.usage.output_tokens"] = JsonSerializer.SerializeToElement(-5),
            },
            Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            Scope: new OtlpScope());

        OtlpLogMapResult result = OtlpLogMapper.Map([badTimestamp, negativeTokens]);

        Assert.Empty(result.Batches);
        Assert.Equal(new IngestOutcome(0, 0, 2), result.Outcome);
        Assert.Equal(2, result.StandaloneProblems.Count);

        Assert.Contains(result.StandaloneProblems, static p => p.Code == "OTLP_LOG_INVALID_TIMESTAMP");
        Assert.Contains(result.StandaloneProblems, static p => p.Code == CanonValidation.TokenNegativeClass);
        foreach (CollectedProblem problem in result.StandaloneProblems)
        {
            Assert.DoesNotContain("raw-body-must-not-appear", problem.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("negative-token-body", problem.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Map_MixedBatchAndUnsupportedEnvelope_RoutesMappedRecordsAndProblemsWithoutKeepingPayload()
    {
        OtlpLog validCopilotLog = new(
            LogId: "log-copilot-1",
            TraceId: "dddddddddddddddddddddddddddddddd",
            SpanId: null,
            SessionId: "sess-copilot-log",
            Timestamp: "2026-11-19T12:20:00.000Z",
            Body: "copilot log message",
            Attributes: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["copilot_chat.chat_session_id"] = JsonSerializer.SerializeToElement("sess-copilot-log"),
                ["gen_ai.usage.input_tokens"] = JsonSerializer.SerializeToElement(40),
                ["gen_ai.usage.output_tokens"] = JsonSerializer.SerializeToElement(10),
            },
            Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["service.name"] = JsonSerializer.SerializeToElement("copilot-host"),
            },
            Scope: new OtlpScope());

        OtlpLog badOpencodeVersion = new(
            LogId: "log-opencode-bad",
            TraceId: null,
            SpanId: null,
            SessionId: null,
            Timestamp: "2026-11-19T12:21:00.000Z",
            Body: "secret-opencode-payload",
            Attributes: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["opencode.contract_version"] = JsonSerializer.SerializeToElement("999"),
            },
            Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            Scope: new OtlpScope());

        OtlpLogMapResult result = OtlpLogMapper.Map([validCopilotLog, badOpencodeVersion]);

        Assert.Equal(new IngestOutcome(1, 0, 1), result.Outcome);
        CollectedBatch batch = Assert.Single(result.Batches);
        Assert.Equal("copilot", batch.Source.HarnessId);
        Assert.Equal("log-copilot-1", Assert.Single(batch.Records).RecordId);

        CollectedProblem problem = Assert.Single(result.StandaloneProblems);
        Assert.Equal(OtlpLogMapper.UnknownOpencodeContractCode, problem.Code);
        Assert.DoesNotContain("secret-opencode-payload", problem.Message, StringComparison.Ordinal);

        InMemoryRelationalStore store = new();
        store.WriteBatch(batch);
        store.WriteProblem(problem);
        Assert.Equal(1, store.CountRecords("copilot"));
        Assert.Equal(1, store.CountIngestProblems());
    }

    [Fact]
    public void Map_PiLogWithPiSessionId_TrimsNonWhitespaceAndRejectsWhitespace()
    {
        OtlpLog trimmedLog = new(
            LogId: "log-pi-trimmed",
            TraceId: "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee",
            SpanId: null,
            SessionId: null,
            Timestamp: "2026-11-19T12:25:00.000Z",
            Body: "pi turn",
            Attributes: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["pi.session.id"] = JsonSerializer.SerializeToElement("  sess-pi  "),
                ["gen_ai.usage.input_tokens"] = JsonSerializer.SerializeToElement(20),
                ["gen_ai.usage.output_tokens"] = JsonSerializer.SerializeToElement(10),
            },
            Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            Scope: new OtlpScope("pi", "1.0.0"));

        OtlpLog whitespaceLog = new(
            LogId: "log-pi-whitespace",
            TraceId: "ffffffffffffffffffffffffffffffff",
            SpanId: null,
            SessionId: null,
            Timestamp: "2026-11-19T12:26:00.000Z",
            Body: "pi blank",
            Attributes: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["pi.session.id"] = JsonSerializer.SerializeToElement("   \t  "),
                ["gen_ai.usage.input_tokens"] = JsonSerializer.SerializeToElement(10),
                ["gen_ai.usage.output_tokens"] = JsonSerializer.SerializeToElement(5),
            },
            Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            Scope: new OtlpScope("pi", "1.0.0"));

        OtlpLogMapResult result = OtlpLogMapper.Map([trimmedLog, whitespaceLog]);

        Assert.Equal(new IngestOutcome(2, 0, 0), result.Outcome);
        CollectedBatch batch = Assert.Single(result.Batches);
        Assert.Equal("pi", batch.Source.HarnessId);
        Assert.Equal("sess-pi", Assert.Single(batch.Sessions).SessionKey);
        Assert.Equal("sess-pi", Assert.Single(batch.Records, static r => r.RecordId == "log-pi-trimmed").SessionKey);
        Assert.Null(Assert.Single(batch.Records, static r => r.RecordId == "log-pi-whitespace").SessionKey);
    }

    [Fact]
    public void Map_LogWithSkillAttributesAndSkillToolCall_PopulatesSkillsInvoked()
    {
        OtlpLog attrLog = new(
            LogId: "log-skill-attrs",
            TraceId: null,
            SpanId: null,
            SessionId: "sess-pi-skills",
            Timestamp: "2026-11-19T12:30:00.000Z",
            Body: "skill attrs",
            Attributes: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["pi.session.id"] = JsonSerializer.SerializeToElement("sess-pi-skills"),
                ["gen_ai.skill.name"] = JsonSerializer.SerializeToElement("docs"),
                ["skill.name"] = JsonSerializer.SerializeToElement("deploy"),
                ["skill_name"] = JsonSerializer.SerializeToElement("lint"),
                ["kyber.skills.invoked"] = JsonSerializer.SerializeToElement(new List<string> { "release-notes", "docs" }),
                ["gen_ai.usage.input_tokens"] = JsonSerializer.SerializeToElement(15),
                ["gen_ai.usage.output_tokens"] = JsonSerializer.SerializeToElement(5),
            },
            Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            Scope: new OtlpScope("pi", "1.0.0"));

        OtlpLog toolLog = new(
            LogId: "log-skill-tool",
            TraceId: null,
            SpanId: null,
            SessionId: "sess-pi-skills",
            Timestamp: "2026-11-19T12:31:00.000Z",
            Body: "skill tool",
            Attributes: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["pi.session.id"] = JsonSerializer.SerializeToElement("sess-pi-skills"),
                ["gen_ai.tool.name"] = JsonSerializer.SerializeToElement("Skill"),
                ["gen_ai.tool.call.arguments"] = JsonSerializer.SerializeToElement("{\"skill\":\"triage\"}"),
                ["gen_ai.usage.input_tokens"] = JsonSerializer.SerializeToElement(10),
                ["gen_ai.usage.output_tokens"] = JsonSerializer.SerializeToElement(2),
            },
            Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            Scope: new OtlpScope("pi", "1.0.0"));

        OtlpLogMapResult result = OtlpLogMapper.Map([attrLog, toolLog]);

        Assert.Equal(new IngestOutcome(2, 0, 0), result.Outcome);
        CollectedBatch batch = Assert.Single(result.Batches);
        CollectedRecord first = Assert.Single(batch.Records, static r => r.RecordId == "log-skill-attrs");
        Assert.Equal(["docs", "deploy", "lint", "release-notes"], first.SkillsInvoked);
        CollectedRecord second = Assert.Single(batch.Records, static r => r.RecordId == "log-skill-tool");
        Assert.Equal(["triage"], second.SkillsInvoked);
    }

    [Fact]
    public void Map_LogWithGenAiUsageCostAttribute_ExtractsReportedCost()
    {
        OtlpLog log = new(
            LogId: "log-genai-cost-1",
            TraceId: "1234567890abcdef1234567890abcdef",
            SpanId: null,
            SessionId: "sess-genai-cost",
            Timestamp: "2026-11-19T12:35:00.000Z",
            Body: "api request",
            Attributes: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["claude_code.event"] = JsonSerializer.SerializeToElement("api_request"),
                ["event.name"] = JsonSerializer.SerializeToElement("claude_code.api_request"),
                ["gen_ai.request.model"] = JsonSerializer.SerializeToElement("claude-sonnet-4-5"),
                ["gen_ai.usage.input_tokens"] = JsonSerializer.SerializeToElement(100),
                ["gen_ai.usage.output_tokens"] = JsonSerializer.SerializeToElement(25),
                ["gen_ai.usage.cost"] = JsonSerializer.SerializeToElement(0.0425),
            },
            Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["service.name"] = JsonSerializer.SerializeToElement("claude-code"),
            },
            Scope: new OtlpScope("claude_code", "1.0.0"));

        OtlpLogMapResult result = OtlpLogMapper.Map([log]);

        Assert.Equal(new IngestOutcome(1, 0, 0), result.Outcome);
        CollectedBatch batch = Assert.Single(result.Batches);
        CollectedRecord record = Assert.Single(batch.Records);
        Assert.NotNull(record.ReportedCost);
        Assert.Equal(0.0425, record.ReportedCost.Amount, 6);
        Assert.Equal("USD", record.ReportedCost.Currency);
    }

    /// <summary>
    /// A Claude Code <c>api_response_body</c> log carrying the vendor-documented ids —
    /// <c>message.id</c> and <c>request_id</c> — maps to a record with both ids, the ids the
    /// projector joins it to its transcript twin on.
    /// </summary>
    [Fact]
    public void Map_ClaudeCodeResponseBodyLog_WritesMessageIdAndRequestId()
    {
        OtlpLogMapResult result = OtlpLogMapper.Map(
            [ClaudeJoinIdLog(eventKind: "api_response_body", messageId: "msg_01ABC", requestId: "req_01XYZ")]);

        CollectedBatch batch = Assert.Single(result.Batches);
        Assert.Equal("claude-code", batch.Source.HarnessId);
        CollectedRecord record = Assert.Single(batch.Records);
        Assert.Equal("msg_01ABC", record.ResponseId);
        Assert.Equal("req_01XYZ", record.RequestId);
    }

    /// <summary>
    /// A Claude Code log carrying only <c>gen_ai.response.id</c> — an attribute the vendor does not
    /// document — maps to a record with both ids absent: the join reads only the documented ids.
    /// </summary>
    [Fact]
    public void Map_ClaudeCodeLogWithGenAiResponseIdOnly_LeavesIdsAbsent()
    {
        OtlpLogMapResult result = OtlpLogMapper.Map(
            [ClaudeJoinIdLog(eventKind: "api_request", messageId: null, requestId: null, genAiResponseId: "resp_01ABC")]);

        CollectedRecord record = Assert.Single(Assert.Single(result.Batches).Records);
        Assert.Null(record.ResponseId);
        Assert.Null(record.RequestId);
    }

    /// <summary>
    /// A Codex log carrying <c>request_id</c> and <c>gen_ai.response.id</c> maps to a record with
    /// both ids absent: Codex OTel has no per-model-call id — <c>auth.request_id</c> names an auth
    /// request — so the projector never id-joins a Codex turn to its rollout file.
    /// </summary>
    [Fact]
    public void Map_CodexLog_LeavesJoinIdsAbsent()
    {
        Dictionary<string, JsonElement> attributes = new(StringComparer.Ordinal)
        {
            ["event.name"] = JsonSerializer.SerializeToElement("codex.api_request"),
            ["gen_ai.request.model"] = JsonSerializer.SerializeToElement("gpt-5-codex"),
            ["gen_ai.usage.input_tokens"] = JsonSerializer.SerializeToElement(100),
            ["gen_ai.usage.output_tokens"] = JsonSerializer.SerializeToElement(25),
            ["request_id"] = JsonSerializer.SerializeToElement("req_01XYZ"),
            ["gen_ai.response.id"] = JsonSerializer.SerializeToElement("resp_01ABC"),
        };

        OtlpLogMapResult result = OtlpLogMapper.Map(
            [new OtlpLog(
                LogId: "log-ids-codex",
                TraceId: "dddddddddddddddddddddddddddddddd",
                SpanId: null,
                SessionId: "sess-ids-codex",
                Timestamp: "2026-11-19T12:40:00.000Z",
                Body: "api request",
                Attributes: attributes,
                Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal),
                Scope: new OtlpScope("codex", "0.1.0"))]);

        CollectedBatch batch = Assert.Single(result.Batches);
        Assert.Equal("codex", batch.Source.HarnessId);
        CollectedRecord record = Assert.Single(batch.Records);
        Assert.Null(record.ResponseId);
        Assert.Null(record.RequestId);
    }

    /// <summary>A Claude Code log with neither id maps to a record with both ids absent.</summary>
    [Fact]
    public void Map_ClaudeCodeLogWithoutIds_LeavesIdsAbsent()
    {
        OtlpLogMapResult result = OtlpLogMapper.Map(
            [ClaudeJoinIdLog(eventKind: "api_request", messageId: null, requestId: null)]);

        CollectedRecord record = Assert.Single(Assert.Single(result.Batches).Records);
        Assert.Null(record.ResponseId);
        Assert.Null(record.RequestId);
    }

    /// <summary>
    /// A Claude Code event log whose text only repeats its event name gains no conversation part, so
    /// a label never reads as conversation content.
    /// </summary>
    [Theory]
    [InlineData("claude_code.api_request")]
    [InlineData("api_request")]
    public void Map_ClaudeApiRequestLogWhoseBodyRepeatsEventName_GainsNoConversationPart(string body)
    {
        OtlpLog template = ClaudeJoinIdLog(eventKind: "api_request", messageId: null, requestId: "req_01XYZ");
        OtlpLog log = template with { Body = body };

        OtlpLogMapResult result = OtlpLogMapper.Map([log]);

        CollectedRecord record = Assert.Single(Assert.Single(result.Batches).Records);
        Assert.DoesNotContain(record.Parts, static part => part.Bucket == ContentBucket.ConversationHistory);
    }

    /// <summary>
    /// A Claude <c>api_request</c> log with no usage counters writes no token rows. A measured
    /// zero stays a zero row, and an omitted sibling class stays omitted.
    /// </summary>
    [Fact]
    public void Map_ClaudeApiRequestWithoutCounters_WritesNoTokenRows()
    {
        OtlpLog log = new(
            LogId: "log-claude-counterless",
            TraceId: "dddddddddddddddddddddddddddddddd",
            SpanId: null,
            SessionId: "sess-claude-log-counterless",
            Timestamp: "2026-11-19T12:40:00.000Z",
            Body: "api request",
            Attributes: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["event.name"] = JsonSerializer.SerializeToElement("claude_code.api_request"),
                ["claude_code.event"] = JsonSerializer.SerializeToElement("api_request"),
                ["claude.session_id"] = JsonSerializer.SerializeToElement("sess-claude-log-counterless"),
            },
            Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["service.name"] = JsonSerializer.SerializeToElement("claude-code"),
            },
            Scope: new OtlpScope("claude_code", "1.0.0"));

        CollectedRecord record = Assert.Single(Assert.Single(OtlpLogMapper.Map([log]).Batches).Records);

        Assert.Empty(record.Tokens);
        Assert.Null(record.ReportedInputTokens);
        Assert.Null(record.ReportedOutputTokens);
    }

    [Fact]
    public void Map_ClaudeApiRequestWithMeasuredZero_WritesZeroRows()
    {
        OtlpLog log = ClaudeJoinIdLog("api_request", messageId: null, requestId: "req-zero") with
        {
            Attributes = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["event.name"] = JsonSerializer.SerializeToElement("claude_code.api_request"),
                ["claude_code.event"] = JsonSerializer.SerializeToElement("api_request"),
                ["gen_ai.usage.input_tokens"] = JsonSerializer.SerializeToElement(0),
                ["gen_ai.usage.output_tokens"] = JsonSerializer.SerializeToElement(0),
            },
        };

        CollectedRecord record = Assert.Single(Assert.Single(OtlpLogMapper.Map([log]).Batches).Records);

        Assert.Equal(0L, Assert.Single(record.Tokens, static t => t.TokenClass == TokenClass.Input).Count);
        Assert.Equal(0L, Assert.Single(record.Tokens, static t => t.TokenClass == TokenClass.Output).Count);
        Assert.DoesNotContain(record.Tokens, static t => t.TokenClass == TokenClass.CacheRead);
        Assert.DoesNotContain(record.Tokens, static t => t.TokenClass == TokenClass.CacheWrite);
    }

    /// <summary>
    /// A present key is not a measurement. A malformed counter, or an alias the Claude adapter
    /// does not read, writes no token row. An explicitly reported reasoning zero stays a zero row.
    /// </summary>
    [Fact]
    public void Map_ClaudeApiRequestMalformedOrUnreadAlias_WritesNoMeasuredZero()
    {
        OtlpLog malformed = ClaudeJoinIdLog("api_request", messageId: null, requestId: "req-malformed") with
        {
            Attributes = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["event.name"] = JsonSerializer.SerializeToElement("claude_code.api_request"),
                ["claude_code.event"] = JsonSerializer.SerializeToElement("api_request"),
                ["input_tokens"] = JsonSerializer.SerializeToElement("not-a-number"),
                ["prompt_tokens"] = JsonSerializer.SerializeToElement(99),
            },
        };

        CollectedRecord malformedRecord = Assert.Single(Assert.Single(OtlpLogMapper.Map([malformed]).Batches).Records);
        Assert.Empty(malformedRecord.Tokens);
        Assert.Null(malformedRecord.ReportedInputTokens);

        OtlpLog reasoningZero = ClaudeJoinIdLog("api_request", messageId: null, requestId: "req-reason-zero") with
        {
            Attributes = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["event.name"] = JsonSerializer.SerializeToElement("claude_code.api_request"),
                ["claude_code.event"] = JsonSerializer.SerializeToElement("api_request"),
                ["gen_ai.usage.input_tokens"] = JsonSerializer.SerializeToElement(8),
                ["gen_ai.usage.output_tokens"] = JsonSerializer.SerializeToElement(3),
                ["gen_ai.usage.reasoning_tokens"] = JsonSerializer.SerializeToElement(0),
            },
        };

        CollectedRecord reasoned = Assert.Single(Assert.Single(OtlpLogMapper.Map([reasoningZero]).Batches).Records);
        Assert.Equal(0L, Assert.Single(reasoned.Tokens, static t => t.TokenClass == TokenClass.Reasoning).Count);
    }

    /// <summary>
    /// Claude does not read the Codex cache-write alias. A negative foreign alias must not become
    /// a measured cache-write zero.
    /// </summary>
    [Fact]
    public void Map_ClaudeApiRequestForeignCacheWriteAlias_WritesNoCacheWriteRow()
    {
        OtlpLog log = ClaudeJoinIdLog("api_request", messageId: null, requestId: "req-foreign-write") with
        {
            Attributes = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["event.name"] = JsonSerializer.SerializeToElement("claude_code.api_request"),
                ["claude_code.event"] = JsonSerializer.SerializeToElement("api_request"),
                ["gen_ai.usage.input_tokens"] = JsonSerializer.SerializeToElement(8),
                ["gen_ai.usage.output_tokens"] = JsonSerializer.SerializeToElement(3),
                ["gen_ai.usage.cache_write.input_tokens"] = JsonSerializer.SerializeToElement(-1),
            },
        };

        CollectedRecord record = Assert.Single(Assert.Single(OtlpLogMapper.Map([log]).Batches).Records);
        Assert.DoesNotContain(record.Tokens, static t => t.TokenClass == TokenClass.CacheWrite);
        Assert.Equal(8L, Assert.Single(record.Tokens, static t => t.TokenClass == TokenClass.Input).Count);
    }

    /// <summary>
    /// Codex prefers <c>codex.usage.reasoning_output_tokens</c> over the generic reasoning key.
    /// The log writer must store the adapter's validated value.
    /// </summary>
    [Fact]
    public void Map_CodexConflictingReasoningAliases_StoresAdapterPrecedence()
    {
        OtlpLog log = new(
            LogId: "log-codex-reason-conflict",
            TraceId: "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee",
            SpanId: null,
            SessionId: "sess-codex-reason",
            Timestamp: "2026-11-19T12:40:00.000Z",
            Body: "api request",
            Attributes: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["event.name"] = JsonSerializer.SerializeToElement("codex.api_request"),
                ["conversation.id"] = JsonSerializer.SerializeToElement("sess-codex-reason"),
                ["gen_ai.usage.input_tokens"] = JsonSerializer.SerializeToElement(10),
                ["gen_ai.usage.output_tokens"] = JsonSerializer.SerializeToElement(6),
                ["codex.usage.reasoning_output_tokens"] = JsonSerializer.SerializeToElement(2),
                ["gen_ai.usage.reasoning_tokens"] = JsonSerializer.SerializeToElement(5),
            },
            Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["service.name"] = JsonSerializer.SerializeToElement("codex"),
            },
            Scope: new OtlpScope("codex", "0.1.0"));

        CollectedRecord record = Assert.Single(Assert.Single(OtlpLogMapper.Map([log]).Batches).Records);
        Assert.Equal(2L, Assert.Single(record.Tokens, static t => t.TokenClass == TokenClass.Reasoning).Count);
    }

    /// <summary>
    /// Builds a Claude Code OTLP log shaped like the vendor's monitoring-usage documentation:
    /// <c>api_request</c> carries <c>request_id</c>; <c>api_response_body</c> carries
    /// <c>message.id</c> (the transcript message id) and <c>request_id</c>.
    /// </summary>
    private static OtlpLog ClaudeJoinIdLog(
        string eventKind,
        string? messageId,
        string? requestId,
        string? genAiResponseId = null)
    {
        Dictionary<string, JsonElement> attributes = new(StringComparer.Ordinal)
        {
            ["event.name"] = JsonSerializer.SerializeToElement($"claude_code.{eventKind}"),
            ["claude_code.event"] = JsonSerializer.SerializeToElement(eventKind),
            ["gen_ai.request.model"] = JsonSerializer.SerializeToElement("claude-sonnet-4-5"),
            ["gen_ai.usage.input_tokens"] = JsonSerializer.SerializeToElement(100),
            ["gen_ai.usage.output_tokens"] = JsonSerializer.SerializeToElement(25),
        };
        if (messageId is not null)
        {
            attributes["message.id"] = JsonSerializer.SerializeToElement(messageId);
        }

        if (genAiResponseId is not null)
        {
            attributes["gen_ai.response.id"] = JsonSerializer.SerializeToElement(genAiResponseId);
        }

        if (requestId is not null)
        {
            attributes["request_id"] = JsonSerializer.SerializeToElement(requestId);
        }

        return new OtlpLog(
            LogId: "log-ids-claude-code",
            TraceId: "dddddddddddddddddddddddddddddddd",
            SpanId: null,
            SessionId: "sess-ids-claude-code",
            Timestamp: "2026-11-19T12:40:00.000Z",
            Body: "api request",
            Attributes: attributes,
            Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["service.name"] = JsonSerializer.SerializeToElement("claude-code"),
            },
            Scope: new OtlpScope("claude_code", "1.0.0"));
    }
}
