using System.Text;
using System.Text.Json;
using KyberDash.Data.Collector;
using KyberDash.Data.Collector.Sources;
using KyberDash.Data.Harnesses.Antigravity;
using KyberDash.Data.Harnesses.Codex;
using KyberDash.Data.Harnesses.CopilotCli;
using KyberDash.Data.Harnesses.CopilotVscode;
using KyberDash.Data.Harnesses.Cursor;
using KyberDash.Data.Harnesses.Otlp;
using KyberDash.Domain;
using Xunit;

namespace KyberDash.Data.Tests.Harnesses;

/// <summary>
/// Pins, for each tool, the one field its context size is read from, on a small sample in the tool's own
/// shape. A test fails when the field is renamed in the reader or the sample is updated to a new name.
/// </summary>
public class ReportedContextSizeFieldTests
{
    private static readonly DateTimeOffset ImportedAtUtc = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// A Copilot CLI reply takes the size of the latest usage record of its own agent, so a subagent on a
    /// smaller model does not change the size of the main conversation.
    /// </summary>
    [Fact]
    public void CopilotCli_ReadsMaxPromptTokensOfTheSameAgentsUsageRecord()
    {
        string[] lines =
        [
            """{"type":"session.start","id":"e1","timestamp":"2026-12-30T10:00:00.000Z","data":{"sessionId":"s1","selectedModel":"gpt-5.6-sol"}}""",
            """{"type":"session.usage_record","id":"e2","timestamp":"2026-12-30T10:00:01.000Z","data":{"usage":{"model":"gpt-5.6-sol","maxPromptTokens":922000}}}""",
            """{"type":"session.usage_record","id":"e3","agentId":"sub-1","timestamp":"2026-12-30T10:00:02.000Z","data":{"usage":{"model":"claude-haiku-4.5","maxPromptTokens":136000}}}""",
            """{"type":"assistant.message","id":"e4","agentId":"sub-1","timestamp":"2026-12-30T10:00:03.000Z","data":{"messageId":"m1","model":"claude-haiku-4.5","content":"Looked it up.","outputTokens":5}}""",
            """{"type":"assistant.message","id":"e5","timestamp":"2026-12-30T10:00:04.000Z","data":{"messageId":"m2","model":"gpt-5.6-sol","content":"Done.","outputTokens":5}}""",
        ];

        CollectedBatch batch = new CopilotCliMapper().Map(CopilotCliSourceUnits.MakeUnit("s1", string.Join('\n', lines)), ImportedAtUtc);

        Assert.Equal(
            [Size(136_000, "session.usage_record:maxPromptTokens"), Size(922_000, "session.usage_record:maxPromptTokens")],
            ModelTurnSizes(batch));
    }

    /// <summary>A Copilot CLI reply from another model than the latest usage record has no size: a guess is not stored.</summary>
    [Fact]
    public void CopilotCli_UsageRecordOfAnotherModel_LeavesTheSizeUnknown()
    {
        string[] lines =
        [
            """{"type":"session.start","id":"e1","timestamp":"2026-12-30T10:00:00.000Z","data":{"sessionId":"s1","selectedModel":"gpt-5.6-sol"}}""",
            """{"type":"session.usage_record","id":"e2","timestamp":"2026-12-30T10:00:01.000Z","data":{"usage":{"model":"gpt-5.6-sol","maxPromptTokens":922000}}}""",
            """{"type":"assistant.message","id":"e3","timestamp":"2026-12-30T10:00:02.000Z","data":{"messageId":"m1","model":"claude-opus-5.6","content":"Done.","outputTokens":5}}""",
        ];

        CollectedBatch batch = new CopilotCliMapper().Map(CopilotCliSourceUnits.MakeUnit("s1", string.Join('\n', lines)), ImportedAtUtc);

        Assert.Equal([null], ModelTurnSizes(batch));
    }

    /// <summary>A Copilot CLI or Codex size is a positive number; a fraction is cut to whole tokens.</summary>
    /// <param name="value">JSON the tool wrote where the size belongs.</param>
    /// <param name="expected">Size stored for the turn.</param>
    [Theory]
    [InlineData("0", null)]
    [InlineData("-1", null)]
    [InlineData("0.5", null)]
    [InlineData("\"272000\"", null)]
    [InlineData("272000.9", 272_000L)]
    public void SessionFiles_StoreOnlyAUsableSize(string value, long? expected)
    {
        string[] copilot =
        [
            """{"type":"session.start","id":"e1","timestamp":"2026-12-30T10:00:00.000Z","data":{"sessionId":"s1","selectedModel":"gpt-5.6-sol"}}""",
            """{"type":"session.usage_record","id":"e2","timestamp":"2026-12-30T10:00:01.000Z","data":{"usage":{"model":"gpt-5.6-sol","maxPromptTokens":SIZE}}}""".Replace("SIZE", value, StringComparison.Ordinal),
            """{"type":"assistant.message","id":"e3","timestamp":"2026-12-30T10:00:02.000Z","data":{"messageId":"m1","model":"gpt-5.6-sol","content":"Done.","outputTokens":5}}""",
        ];
        string[] codex =
        [
            """{"timestamp":"2026-12-30T10:00:00.000Z","type":"session_meta","payload":{"id":"codex-1"}}""",
            """{"timestamp":"2026-12-30T10:00:01.000Z","type":"event_msg","payload":{"type":"token_count","info":{"model_context_window":SIZE,"last_token_usage":{"input_tokens":50,"output_tokens":10}}}}""".Replace("SIZE", value, StringComparison.Ordinal),
        ];

        CollectedBatch fromCopilot = new CopilotCliMapper().Map(CopilotCliSourceUnits.MakeUnit("s1", string.Join('\n', copilot)), ImportedAtUtc);
        CollectedBatch fromCodex = new CodexRolloutMapper().Map(CodexSourceUnits.CreateUnit("rollout-size.jsonl", string.Join('\n', codex)), ImportedAtUtc);

        Assert.Equal([expected is long prompt ? Size(prompt, "session.usage_record:maxPromptTokens") : null], ModelTurnSizes(fromCopilot));
        Assert.Equal([expected is long window ? Size(window, "model_context_window") : null], ModelTurnSizes(fromCodex));
    }

    /// <summary>A Codex turn takes <c>model_context_window</c> from its token count, else from the start of its task.</summary>
    [Fact]
    public void Codex_ReadsModelContextWindow()
    {
        string[] lines =
        [
            """{"timestamp":"2026-12-30T10:00:00.000Z","type":"session_meta","payload":{"id":"codex-1"}}""",
            """{"timestamp":"2026-12-30T10:00:01.000Z","type":"event_msg","payload":{"type":"task_started","model_context_window":272000}}""",
            """{"timestamp":"2026-12-30T10:00:02.000Z","type":"event_msg","payload":{"type":"token_count","info":{"model":"gpt-5.6-sol","last_token_usage":{"input_tokens":50,"output_tokens":10}}}}""",
            """{"timestamp":"2026-12-30T10:00:03.000Z","type":"event_msg","payload":{"type":"token_count","info":{"model":"gpt-5.6-sol","model_context_window":475000,"last_token_usage":{"input_tokens":60,"output_tokens":10}}}}""",
        ];

        CollectedBatch batch = new CodexRolloutMapper().Map(CodexSourceUnits.CreateUnit("rollout-size.jsonl", string.Join('\n', lines)), ImportedAtUtc);

        Assert.Equal([Size(272_000, "model_context_window"), Size(475_000, "model_context_window")], ModelTurnSizes(batch));
    }

    /// <summary>
    /// A Codex size stays with its model. The start of a task names the size before the file names the new
    /// model, and a turn of another model that names none has none.
    /// </summary>
    [Fact]
    public void Codex_ASizeIsNotCarriedToAnotherModel()
    {
        const string Count = """{"timestamp":"2026-12-30T10:00:09.000Z","type":"event_msg","payload":{"type":"token_count","info":{"last_token_usage":{"input_tokens":50,"output_tokens":10}}}}""";
        string[] lines =
        [
            """{"timestamp":"2026-12-30T10:00:00.000Z","type":"session_meta","payload":{"id":"codex-1"}}""",
            """{"timestamp":"2026-12-30T10:00:01.000Z","type":"event_msg","payload":{"type":"task_started","model_context_window":272000}}""",
            """{"timestamp":"2026-12-30T10:00:02.000Z","type":"turn_context","payload":{"model":"gpt-5.6-sol"}}""",
            Count,
            Count,
            """{"timestamp":"2026-12-30T10:00:03.000Z","type":"event_msg","payload":{"type":"task_started","model_context_window":475000}}""",
            """{"timestamp":"2026-12-30T10:00:04.000Z","type":"turn_context","payload":{"model":"gpt-5.6-luna"}}""",
            Count,
            """{"timestamp":"2026-12-30T10:00:05.000Z","type":"event_msg","payload":{"type":"task_started"}}""",
            """{"timestamp":"2026-12-30T10:00:06.000Z","type":"turn_context","payload":{"model":"gpt-5.6-sol"}}""",
            Count,
        ];

        CollectedBatch batch = new CodexRolloutMapper().Map(CodexSourceUnits.CreateUnit("rollout-switch.jsonl", string.Join('\n', lines)), ImportedAtUtc);

        Assert.Equal(
            [Size(272_000, "model_context_window"), Size(272_000, "model_context_window"), Size(475_000, "model_context_window"), null],
            ModelTurnSizes(batch));
    }

    /// <summary>A turn written before the file names a model has the size, and the model named next has it too.</summary>
    [Fact]
    public void Codex_ATurnWithoutAModelLeavesTheSizeToTheNextModel()
    {
        const string Count = """{"timestamp":"2026-12-30T10:00:09.000Z","type":"event_msg","payload":{"type":"token_count","info":{"last_token_usage":{"input_tokens":50,"output_tokens":10}}}}""";
        string[] lines =
        [
            """{"timestamp":"2026-12-30T10:00:00.000Z","type":"session_meta","payload":{"id":"codex-1"}}""",
            """{"timestamp":"2026-12-30T10:00:01.000Z","type":"event_msg","payload":{"type":"task_started","model_context_window":475000}}""",
            Count,
            """{"timestamp":"2026-12-30T10:00:02.000Z","type":"turn_context","payload":{"model":"gpt-5.6-luna"}}""",
            Count,
            """{"timestamp":"2026-12-30T10:00:03.000Z","type":"turn_context","payload":{"model":"gpt-5.6-sol"}}""",
            Count,
        ];

        CollectedBatch batch = new CodexRolloutMapper().Map(CodexSourceUnits.CreateUnit("rollout-unnamed.jsonl", string.Join('\n', lines)), ImportedAtUtc);

        Assert.Equal(
            [Size(475_000, "model_context_window"), Size(475_000, "model_context_window"), null],
            ModelTurnSizes(batch));
    }

    /// <summary>A Cursor turn takes <c>contextWindow</c>, exported as <c>context_window</c>, from its bubbles.</summary>
    [Fact]
    public void Cursor_ReadsContextWindow()
    {
        const string Rows = """
            [
              {"bubble_key":"bubbleId:composer-1:1111","input_tokens":0,"output_tokens":0,"created_at":"2026-12-30T10:01:00.000Z","user_text":"summarize","text_length":9,"bubble_type":1,"context_window":null},
              {"bubble_key":"bubbleId:composer-1:2222","input_tokens":120,"output_tokens":45,"model":"claude-sonnet-5","created_at":"2026-12-30T10:02:00.000Z","user_text":"Here.","text_length":5,"bubble_type":2,"context_window":300000}
            ]
            """;

        CollectedBatch batch = new CursorMapper().Map(Unit("cursor", "/fake/state.vscdb", "cursor-vscdb", Rows), ImportedAtUtc);

        Assert.Equal([Size(300_000, "contextWindow")], ModelTurnSizes(batch));
    }

    /// <summary>
    /// A Cursor turn is stored under one model, so it takes the last size of an answer from that model, and
    /// none from the user's message or from an answer of another model.
    /// </summary>
    /// <param name="user">Size on the user's message.</param>
    /// <param name="first">Size on the first answer, from the turn's model.</param>
    /// <param name="second">Size on the second answer.</param>
    /// <param name="secondModel">Model of the second answer.</param>
    /// <param name="expected">Size of the turn.</param>
    [Theory]
    [InlineData("null", "200000", "1000000", "claude-opus-5-6", 200_000L)]
    [InlineData("null", "200000", "1000000", "claude-sonnet-5", 1_000_000L)]
    [InlineData("null", "200000", "1000000", "default", 1_000_000L)]
    [InlineData("null", "200000", "null", "claude-sonnet-5", 200_000L)]
    [InlineData("null", "200000", "0", "claude-sonnet-5", 200_000L)]
    [InlineData("300000", "null", "null", "claude-sonnet-5", null)]
    [InlineData("null", "0", "-1", "claude-sonnet-5", null)]
    public void Cursor_TakesTheSizeOfTheTurnsModel(string user, string first, string second, string secondModel, long? expected)
    {
        string rows = $$"""
            [
              {"bubble_key":"bubbleId:composer-1:1111","created_at":"2026-12-30T10:01:00.000Z","user_text":"summarize","text_length":9,"bubble_type":1,"context_window":{{user}}},
              {"bubble_key":"bubbleId:composer-1:2222","input_tokens":120,"output_tokens":45,"model":"claude-sonnet-5","created_at":"2026-12-30T10:02:00.000Z","bubble_type":2,"context_window":{{first}}},
              {"bubble_key":"bubbleId:composer-1:3333","input_tokens":130,"output_tokens":45,"model":"{{secondModel}}","created_at":"2026-12-30T10:03:00.000Z","bubble_type":2,"context_window":{{second}}}
            ]
            """;

        CollectedBatch batch = new CursorMapper().Map(Unit("cursor", "/fake/state.vscdb", "cursor-vscdb", rows), ImportedAtUtc);

        Assert.Equal([expected is long size ? Size(size, "contextWindow") : null], ModelTurnSizes(batch));
    }

    /// <summary>
    /// The Antigravity status line names <c>context_window.context_window_size</c>, which ADR 0030 ranks as
    /// declared.
    /// </summary>
    [Fact]
    public void AntigravityStatusLine_StoresContextWindowSizeAsDeclared()
    {
        const string Line = """{"conversation_id":"conv-1","model":{"id":"Gemini 3.8 Flash"},"context_window":{"context_window_size":1048576,"current_usage":{"input_tokens":10,"output_tokens":2}}}""";

        CollectedBatch batch = new AntigravityTranscriptMapper().Map(
            Unit("antigravity", "/fake/antigravity-statusline.jsonl", "antigravity-statusline-jsonl", Line),
            ImportedAtUtc);

        CollectedRecord record = Assert.Single(batch.Records);
        Assert.Equal(1_048_576, record.Signals.DeclaredContextWindow);
        Assert.Null(record.Signals.ReportedContextWindow);
    }

    /// <summary>A status line whose size is not a positive whole number stores none.</summary>
    /// <param name="contextWindow">JSON of the <c>context_window</c> field.</param>
    [Theory]
    [InlineData("""{"context_window_size":0}""")]
    [InlineData("""{"context_window_size":-1}""")]
    [InlineData("""{"context_window_size":"1048576"}""")]
    [InlineData("1048576")]
    public void AntigravityStatusLine_StoresOnlyAUsableSize(string contextWindow)
    {
        string line = $$"""{"conversation_id":"conv-1","model":{"id":"Gemini 3.8 Flash"},"usage":{"input_tokens":10,"output_tokens":2},"context_window":{{contextWindow}}}""";

        CollectedBatch batch = new AntigravityTranscriptMapper().Map(
            Unit("antigravity", "/fake/antigravity-statusline.jsonl", "antigravity-statusline-jsonl", line),
            ImportedAtUtc);

        Assert.Null(Assert.Single(batch.Records).Signals.DeclaredContextWindow);
    }

    /// <summary>
    /// A VS Code Copilot request takes the size the user chose for it, else the maximum of the selected model
    /// when that is the request's model, else none. The automatic model choice names a size that is not the
    /// answering model's.
    /// </summary>
    [Theory]
    [InlineData("copilot/claude-sonnet-5", ""","modelConfiguration":{"contextSize":200000}""", 200_000L, "modelConfiguration.contextSize")]
    [InlineData("copilot/claude-sonnet-5", "", 935_793L, "selectedModel.metadata.maxInputTokens")]
    [InlineData("copilot/grok-4.6", "", null, null)]
    [InlineData("copilot/claude-sonnet-5", ""","modelConfiguration":{"contextSize":0}""", 935_793L, "selectedModel.metadata.maxInputTokens")]
    [InlineData("copilot/claude-sonnet-5", ""","modelConfiguration":{"contextSize":-1}""", 935_793L, "selectedModel.metadata.maxInputTokens")]
    [InlineData("copilot/claude-sonnet-5", ""","modelConfiguration":{"contextSize":"200000"}""", 935_793L, "selectedModel.metadata.maxInputTokens")]
    public void CopilotVscode_ReadsTheRequestsSizeThenTheSelectedModels(string modelId, string configuration, long? tokens, string? source)
    {
        CollectedBatch batch = MapVscode(selected: "copilot/claude-sonnet-5", modelId, configuration);

        Assert.Equal([tokens is long size ? Size(size, source!) : null], ModelTurnSizes(batch));
    }

    /// <summary>
    /// The automatic choice is a router: its maximum is not the size of the model that answered. A size the
    /// user chose for the request still counts.
    /// </summary>
    [Fact]
    public void CopilotVscode_AutomaticModelChoice_TakesOnlyTheChosenSize()
    {
        Assert.Equal([null], ModelTurnSizes(MapVscode(selected: "copilot/auto", modelId: "copilot/auto", configuration: string.Empty)));
        Assert.Equal(
            [Size(200_000, "modelConfiguration.contextSize")],
            ModelTurnSizes(MapVscode(selected: "copilot/auto", modelId: "copilot/auto", configuration: ""","modelConfiguration":{"contextSize":200000}""")));
    }

    /// <summary>VS Code Copilot telemetry names the size on each model call.</summary>
    [Fact]
    public void CopilotTelemetry_ReadsMaxPromptTokens()
    {
        CollectedRecord record = new CopilotSpanMapper().MapSpan(ModelSpan("github.copilot", ("copilot_chat.request.max_prompt_tokens", 935_793)));

        Assert.Equal(Size(935_793, "copilot_chat.request.max_prompt_tokens"), record.Signals.ReportedContextWindow);
    }

    /// <summary>OpenCode telemetry names the size in the field its plugin defines; zero means the plugin knew none.</summary>
    [Theory]
    [InlineData(400_000L, true)]
    [InlineData(0L, false)]
    public void OpenCodeTelemetry_ReadsModelContextLimit(long value, bool isSize)
    {
        CollectedRecord record = new OpenCodeSpanMapper().MapSpan(ModelSpan("opencode", ("opencode.model.context_limit", value)));

        Assert.Equal(isSize ? Size(value, "opencode.model.context_limit") : null, record.Signals.ReportedContextWindow);
    }

    /// <summary>The first attribute that holds a usable size wins; a number may be written as text.</summary>
    /// <param name="copilot">JSON of Copilot's attribute, which comes first.</param>
    /// <param name="openCode">JSON of OpenCode's attribute.</param>
    /// <param name="tokens">Size stored for the call.</param>
    /// <param name="source">Attribute it came from.</param>
    [Theory]
    [InlineData("935793", "400000", 935_793L, "copilot_chat.request.max_prompt_tokens")]
    [InlineData("0", "400000", 400_000L, "opencode.model.context_limit")]
    [InlineData("-1", "\"400000\"", 400_000L, "opencode.model.context_limit")]
    [InlineData("\"unknown\"", "400000.9", 400_000L, "opencode.model.context_limit")]
    [InlineData("0.5", "null", null, null)]
    public void Telemetry_TakesTheFirstUsableSize(string copilot, string openCode, long? tokens, string? source)
    {
        Dictionary<string, JsonElement> attributes = new(StringComparer.Ordinal)
        {
            ["copilot_chat.request.max_prompt_tokens"] = JsonSerializer.Deserialize<JsonElement>(copilot),
            ["opencode.model.context_limit"] = JsonSerializer.Deserialize<JsonElement>(openCode),
        };

        Assert.Equal(tokens is long size ? Size(size, source!) : null, OtlpSpanNative.ReadReportedContextWindow(attributes));
    }

    /// <summary>A tool call that repeats the attribute has no size: only a model call fills a window.</summary>
    [Fact]
    public void Telemetry_StoresNoSizeOnAToolCall()
    {
        OtlpSpan model = ModelSpan("opencode", ("opencode.model.context_limit", 400_000L));
        OtlpSpan tool = model with
        {
            Attributes = new Dictionary<string, JsonElement>(model.Attributes, StringComparer.Ordinal)
            {
                ["gen_ai.tool.name"] = JsonSerializer.SerializeToElement("read_file"),
            },
        };

        CollectedRecord record = new OpenCodeSpanMapper().MapSpan(tool);

        Assert.Equal(RecordOp.ToolInvoke, record.Op);
        Assert.Null(record.Signals.ReportedContextWindow);
    }

    private static CollectedContextWindow Size(long tokens, string source) => new(tokens, source);

    private static IEnumerable<CollectedContextWindow?> ModelTurnSizes(CollectedBatch batch) =>
        batch.Records.Where(static record => record.Op == RecordOp.LlmInvoke).Select(static record => record.Signals.ReportedContextWindow);

    private static CollectedBatch MapVscode(string selected, string modelId, string configuration)
    {
        string snapshot = """
            {"kind":0,"v":{"version":3,"sessionId":"vs-1","inputState":{"selectedModel":{"identifier":"SELECTED","metadata":{"maxInputTokens":935793}}},"requests":[{"requestId":"r1","timestamp":1780157114000,"modelId":"MODEL"CONFIGURATION,"message":{"text":"Explain this"},"result":{"metadata":{"promptTokens":120,"outputTokens":25}}}]}}
            """
            .Replace("SELECTED", selected, StringComparison.Ordinal)
            .Replace("MODEL", modelId, StringComparison.Ordinal)
            .Replace("CONFIGURATION", configuration, StringComparison.Ordinal);
        return new CopilotVscodeMapper().Map(Unit("copilot-vscode", "/fake/chatSessions/vs-1.jsonl", "copilot-vscode-jsonl", snapshot), ImportedAtUtc);
    }

    private static OtlpSpan ModelSpan(string service, (string Key, long Value) size) => new(
        TraceId: "0102030405060708090a0b0c0d0e0f10",
        SpanId: "aabbccddeeff0011",
        ParentSpanId: null,
        Name: "chat",
        Kind: "client",
        StartTimeUnixNano: "1767092400000000000",
        EndTimeUnixNano: "1767092401000000000",
        Timestamp: "2026-12-30T11:00:00.000Z",
        DurationMs: 1000,
        Status: new OtlpStatus("ok"),
        Attributes: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            ["gen_ai.operation.name"] = JsonSerializer.SerializeToElement("chat"),
            ["gen_ai.request.model"] = JsonSerializer.SerializeToElement("claude-sonnet-5"),
            ["gen_ai.usage.input_tokens"] = JsonSerializer.SerializeToElement(100),
            ["gen_ai.usage.output_tokens"] = JsonSerializer.SerializeToElement(30),
            [size.Key] = JsonSerializer.SerializeToElement(size.Value),
        },
        Resource: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            ["service.name"] = JsonSerializer.SerializeToElement(service),
        },
        Scope: new OtlpScope(service, "1.0.0"));

    private static NativeSourceUnit Unit(string harnessId, string path, string format, string rawText)
    {
        long bytes = Encoding.UTF8.GetByteCount(rawText);
        SourceUnit unit = new(
            HarnessId: harnessId,
            SourceKey: path,
            ProviderId: harnessId,
            ParserId: harnessId,
            ParserContractVersion: "1",
            Format: format,
            SourceRootLabel: "fake",
            RevisionToken: "rev-1",
            LastWriteUtc: ImportedAtUtc,
            SizeBytes: bytes,
            Kind: SourceKind.File);
        return new NativeSourceUnit(unit, rawText, bytes, ImportedAtUtc);
    }
}
