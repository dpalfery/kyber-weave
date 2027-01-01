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
        new ModelWindowEntry("only-host/rare-model", "only-host", 131_072),
    ]);

    /// <summary>The same model has the size of the service each tool uses, whatever way its name is written.</summary>
    [Theory]
    [InlineData("claude-code", "claude-opus-5-5", 1_000_000)]
    [InlineData("claude-desktop", "claude-opus-5-5", 1_000_000)]
    [InlineData("copilot", "claude-opus-5-5", 936_000)]
    [InlineData("copilot", "claude-opus-5.5", 936_000)]
    [InlineData("copilot-cli", "Claude-Opus-5.5", 936_000)]
    [InlineData("copilot-vscode", "github_copilot/gemini-4-neon", 200_000)]
    [InlineData("codex", "gpt-6-sol", 922_000)]
    public void SizeOf_UsesTheServiceOfTheTool(string harness, string model, int expected) =>
        Assert.Equal(expected, Windows.SizeOf(harness, model));

    /// <summary>No entry for the service, services that disagree, or a tool with no known service gives no size.</summary>
    [Theory]
    [InlineData("claude-code", "gemini-4-neon")]
    [InlineData("claude-code", "claude-opus-5")]
    [InlineData("claude-code", "github_copilot/claude-opus-5.5")]
    [InlineData("codex", "gpt-5.1-codex-max")]
    [InlineData("opencode", "rare-model")]
    [InlineData("opencode", "only-host/rare-model")]
    [InlineData("antigravity", "Gemini 4 Neon (High)")]
    [InlineData("copilot", "")]
    public void SizeOf_IsUnknownRatherThanAGuess(string harness, string model) =>
        Assert.Null(Windows.SizeOf(harness, model));

    /// <summary>A looked-up size comes last in the order and carries its own source.</summary>
    [Fact]
    public void ContextLimitOf_LooksUpOnlyWhatTheToolDidNotSay()
    {
        CanonicalRecord silent = Turn("claude-opus-5-5");
        CanonicalRecord declared = Turn("claude-opus-5-5", (CanonPricing.DeclaredContextLimitKey, 300_000));
        CanonicalRecord reported = Turn("claude-opus-5-5", ("model_context_window", 250_000));

        Assert.Equal(new ContextWindowResult(1_000_000, "catalog"), CanonPricing.ContextLimitOf([silent], Windows));
        Assert.Equal(new ContextWindowResult(300_000, "declared"), CanonPricing.ContextLimitOf([silent, declared], Windows));
        Assert.Equal(new ContextWindowResult(250_000, "reported"), CanonPricing.ContextLimitOf([silent, declared, reported], Windows));
        Assert.Equal("default", CanonPricing.ContextLimitOf([Turn("unlisted")], Windows).ContextLimitSource);
        Assert.Equal("default", CanonPricing.ContextLimitOf([silent]).ContextLimitSource);
    }

    /// <summary>Turns on models of different sizes, or on an unlisted model, leave the whole session unknown.</summary>
    [Theory]
    [InlineData("claude-haiku-5-5")]
    [InlineData("unlisted")]
    [InlineData(null)]
    public void WindowOf_IsUnknownWhenTheTurnsDoNotAgree(string? other) =>
        Assert.Null(Windows.WindowOf([Turn("claude-opus-5-5"), Turn(other)]));

    /// <summary>A record that sent no input, such as a synthetic error turn, has no say.</summary>
    [Fact]
    public void WindowOf_IgnoresARecordWithoutInput()
    {
        CanonicalRecord synthetic = Turn("<synthetic>") with { Tokens = new TokenUsage(0, 0, 0, 0, 0, 0) };

        Assert.Equal(1_000_000, Windows.WindowOf([Turn("claude-opus-5-5"), synthetic])?.ContextLimit);
        Assert.Null(Windows.WindowOf([synthetic]));
    }

    private static CanonicalRecord Turn(string? model, (string Key, int Value)? window = null)
    {
        Dictionary<string, JsonElement> raw = new(StringComparer.Ordinal);
        if (model is not null)
            raw["gen_ai.response.model"] = JsonSerializer.SerializeToElement(model);
        if (window is { } given)
            raw[given.Key] = JsonSerializer.SerializeToElement(given.Value);

        return new CanonicalRecord
        {
            SpanId = "span",
            Source = "test",
            Harness = "claude-code",
            SessionId = "session",
            Name = "turn",
            Op = "llm.invoke",
            Kind = "client",
            Timestamp = "2027-01-01T00:00:00Z",
            DurationMs = 1,
            Status = "ok",
            Tokens = new TokenUsage(1_000, 0, 0, 10, 1_000, 10),
            Content = new Dictionary<string, string>(StringComparer.Ordinal),
            Cost = new CostBlock(CostBasis.Published, CostStatus.NoRate),
            Raw = raw,
        };
    }
}
