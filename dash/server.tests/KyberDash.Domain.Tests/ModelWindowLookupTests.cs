using System.Text.Json;
using Xunit;

namespace KyberDash.Domain.Tests;

/// <summary>A size is looked up for the service a tool runs through, and is unknown rather than guessed.</summary>
public class ModelWindowLookupTests
{
    private static readonly ModelWindowLookup Windows = new(
    [
        new ModelWindowEntry("claude-opus-5-5", "anthropic", 1_000_000),
        new ModelWindowEntry("claude-haiku-5-5", "anthropic", 200_000),
        new ModelWindowEntry("github_copilot/claude-opus-5.5", "github_copilot", 936_000),
        new ModelWindowEntry("github_copilot/gemini-4-neon", "github_copilot", 200_000),
        new ModelWindowEntry("gemini/gemini-4-neon", "gemini", 1_048_576),
        new ModelWindowEntry("gpt-6-sol", "openai", 922_000),
        new ModelWindowEntry("chatgpt/gpt-6-sol", "chatgpt", 922_000),
        new ModelWindowEntry("gpt-5.1-codex-max", "openai", 400_000),
        new ModelWindowEntry("chatgpt/gpt-5.1-codex-max", "chatgpt", 272_000),
        new ModelWindowEntry("gpt-5.2-solo", "openai", 300_000),
        new ModelWindowEntry("chatgpt/gpt-5.2-plan", "chatgpt", 300_000),
        new ModelWindowEntry("only-host/rare-model", "only-host", 131_072),
        new ModelWindowEntry("eu/claude-same-1", "anthropic", 500_000),
        new ModelWindowEntry("us/claude-same-1", "anthropic", 500_000),
        new ModelWindowEntry("eu/claude-split-1", "anthropic", 500_000),
        new ModelWindowEntry("us/claude-split-1", "anthropic", 600_000),
        new ModelWindowEntry("az/claude-split-1", "anthropic", 500_000),
        new ModelWindowEntry("claude-cased-1", "Anthropic", 700_000),
        new ModelWindowEntry("claude-zero-1", "anthropic", 0),
        new ModelWindowEntry("claude-negative-1", "anthropic", -1),
        new ModelWindowEntry("claude-huge-1", "anthropic", ModelWindowList.LargestWindow + 1),
        new ModelWindowEntry("claude-half-1", "anthropic", 0),
        new ModelWindowEntry("eu/claude-half-1", "anthropic", 800_000),
    ]);

    /// <summary>The same model has the size of the service each tool uses, whatever way its name is written.</summary>
    [Theory]
    [InlineData("claude-code", "claude-opus-5-5", 1_000_000)]
    [InlineData("claude-desktop", "claude-opus-5-5", 1_000_000)]
    [InlineData("claude-code", "Claude-Opus-5.5", 1_000_000)]
    [InlineData("claude-code", "anthropic/claude-haiku-5-5", 200_000)]
    [InlineData("claude-code", "claude-same-1", 500_000)]
    [InlineData("claude-code", "claude-cased-1", 700_000)]
    [InlineData("claude-code", "claude-half-1", 800_000)]
    [InlineData("codex", "gpt-6-sol", 922_000)]
    [InlineData("codex", "openai/gpt-6-sol", 922_000)]
    [InlineData("codex", "ChatGPT/gpt-6-sol", 922_000)]
    public void SizeOf_UsesTheServiceOfTheTool(string harness, string model, int expected) =>
        Assert.Equal(expected, Windows.SizeOf(harness, model));

    /// <summary>
    /// No entry for the service, an entry for only one of two services, services or rows that disagree, a size no list may
    /// have, or a tool with no known service gives no size.
    /// </summary>
    [Theory]
    [InlineData("claude-code", "gemini-4-neon")]
    [InlineData("claude-code", "claude-opus-5")]
    [InlineData("claude-code", "github_copilot/claude-opus-5.5")]
    [InlineData("claude-code", "claude-split-1")]
    [InlineData("claude-code", "claude-zero-1")]
    [InlineData("claude-code", "claude-negative-1")]
    [InlineData("claude-code", "claude-huge-1")]
    [InlineData("codex", "gpt-5.1-codex-max")]
    [InlineData("codex", "gpt-5.2-solo")]
    [InlineData("codex", "gpt-5.2-plan")]
    [InlineData("codex", "openai/gpt-5.1-codex-max")]
    [InlineData("codex", "chatgpt/gpt-5.1-codex-max")]
    [InlineData("codex", "openai/gpt-5.2-solo")]
    [InlineData("opencode", "rare-model")]
    [InlineData("opencode", "only-host/rare-model")]
    [InlineData("antigravity", "Gemini 4 Neon (High)")]
    [InlineData("copilot", "claude-opus-5.5")]
    [InlineData("copilot-cli", "github_copilot/claude-opus-5.5")]
    [InlineData("copilot-vscode", "gemini-4-neon")]
    [InlineData("claude-code", "")]
    public void SizeOf_IsUnknownRatherThanAGuess(string harness, string model) =>
        Assert.Null(Windows.SizeOf(harness, model));

    /// <summary>A looked-up size comes last in the order and carries its own source.</summary>
    [Fact]
    public void Session_LooksUpOnlyWhatTheToolDidNotSay()
    {
        CanonicalRecord silent = Turn("claude-opus-5-5");
        CanonicalRecord declared = Turn("claude-opus-5-5", (CanonPricing.DeclaredContextLimitKey, 300_000));
        CanonicalRecord reported = Turn("claude-opus-5-5", ("model_context_window", 250_000));

        Assert.Equal(new ContextWindowResult(1_000_000, "catalog"), SessionOf(silent));
        Assert.Equal(new ContextWindowResult(300_000, "declared"), SessionOf(silent, declared));
        Assert.Equal(new ContextWindowResult(250_000, "reported"), SessionOf(silent, declared, reported));
        Assert.Equal("default", CanonPricing.ContextLimitOf([silent]).ContextLimitSource);
    }

    /// <summary>Each turn is compared with the size of its own model, and the session takes the fullest turn's.</summary>
    [Fact]
    public void SizeOf_IsPerTurnWhenModelsDiffer()
    {
        CanonicalRecord large = Turn("claude-opus-5-5", input: 300_000);
        CanonicalRecord small = Turn("claude-haiku-5-5", input: 150_000);
        SessionContextWindows windows = new([large, small], Windows);

        Assert.Equal(1_000_000, windows.SizeOf(large));
        Assert.Equal(200_000, windows.SizeOf(small));
        Assert.Equal(new ContextWindowResult(200_000, "catalog"), windows.Session);
    }

    /// <summary>
    /// The fullest turn is found by the input the charts show, not by a larger total the tool reported, in the session's
    /// size and in the warning alike.
    /// </summary>
    [Fact]
    public void Session_ComparesTurnsByTheInputTheChartsShow()
    {
        CanonicalRecord large = Turn("claude-opus-5-5", input: 100_000, reportedInput: 990_000);
        CanonicalRecord small = Turn("claude-haiku-5-5", input: 190_000, span: "full");

        Finding finding = Assert.Single(CanonFindings.DetectCompactionHazard(
            new CompactionHazardInput(SessionId: "session", Records: [large, small], ModelWindows: Windows)));

        Assert.Equal(new ContextWindowResult(200_000, "catalog"), SessionOf(large, small));
        Assert.Equal(200_000L, finding.Payload?["contextLimit"]);
    }

    /// <summary>A turn whose tool gave only a total is compared by that total.</summary>
    [Fact]
    public void Session_CountsATurnThatGaveOnlyATotal()
    {
        CanonicalRecord total = Turn("claude-haiku-5-5", input: 0, reportedInput: 150_000);

        Assert.Equal(new ContextWindowResult(200_000, "catalog"), SessionOf(Turn("claude-opus-5-5"), total));
    }

    /// <summary>One turn on a model the list does not know leaves the session unknown, not measured against another model.</summary>
    [Theory]
    [InlineData("unlisted")]
    [InlineData(null)]
    public void Session_IsUnknownWhenTheListMissesATurn(string? other)
    {
        CanonicalRecord listed = Turn("claude-opus-5-5");
        SessionContextWindows windows = new([listed, Turn(other)], Windows);

        Assert.Equal("default", windows.Session.ContextLimitSource);
        Assert.Null(windows.SizeOf(listed));
    }

    /// <summary>A session in which the tool reported some sizes is never topped up from the list.</summary>
    [Fact]
    public void SizeOf_DoesNotMixReportedAndLookedUp()
    {
        CanonicalRecord silent = Turn("claude-haiku-5-5");
        SessionContextWindows windows = new([silent, Turn("claude-opus-5-5", ("model_context_window", 250_000))], Windows);

        Assert.Equal("reported", windows.Session.ContextLimitSource);
        Assert.Null(windows.SizeOf(silent));
    }

    /// <summary>A record that sent no input, such as a synthetic error turn, has no say.</summary>
    [Fact]
    public void Session_IgnoresARecordWithoutInput()
    {
        CanonicalRecord synthetic = Turn("<synthetic>", input: 0);

        Assert.Equal(1_000_000, SessionOf(Turn("claude-opus-5-5"), synthetic).ContextLimit);
        Assert.Equal("default", SessionOf(synthetic).ContextLimitSource);
    }

    /// <summary>A warning from a looked-up size says so and is inferred, and uses the size of the fullest turn.</summary>
    [Fact]
    public void Warning_SaysTheSizeWasLookedUp()
    {
        CompactionHazardInput input = new(
            SessionId: "session",
            Records: [Turn("claude-opus-5-5", input: 300_000), Turn("claude-haiku-5-5", input: 190_000, span: "full")],
            ModelWindows: Windows);

        Finding finding = Assert.Single(CanonFindings.DetectCompactionHazard(input));

        Assert.Equal("inferred", finding.MeasurementClass);
        Assert.Contains("looked up in the public model list", finding.Mechanism, StringComparison.Ordinal);
        Assert.Equal(200_000L, finding.Payload?["contextLimit"]);
        Assert.Equal("catalog", finding.Payload?["contextLimitSource"]);
        Assert.Empty(CanonFindings.DetectCompactionHazard(input with { ModelWindows = null }));
    }

    private static ContextWindowResult SessionOf(params CanonicalRecord[] records) =>
        new SessionContextWindows(records, Windows).Session;

    private static CanonicalRecord Turn(
        string? model,
        (string Key, int Value)? window = null,
        long input = 1_000,
        string span = "span",
        long? reportedInput = null)
    {
        Dictionary<string, JsonElement> raw = new(StringComparer.Ordinal);
        if (model is not null)
            raw["gen_ai.response.model"] = JsonSerializer.SerializeToElement(model);
        if (window is { } given)
            raw[given.Key] = JsonSerializer.SerializeToElement(given.Value);

        return new CanonicalRecord
        {
            SpanId = span,
            Source = "test",
            Harness = "claude-code",
            SessionId = "session",
            Name = "turn",
            Op = "llm.invoke",
            Kind = "client",
            Timestamp = "2027-01-01T00:00:00Z",
            DurationMs = 1,
            Status = "ok",
            Tokens = new TokenUsage(input, 0, 0, 10, reportedInput ?? input, 10),
            Content = new Dictionary<string, string>(StringComparer.Ordinal),
            Cost = new CostBlock(CostBasis.Published, CostStatus.NoRate),
            Raw = raw,
        };
    }
}
