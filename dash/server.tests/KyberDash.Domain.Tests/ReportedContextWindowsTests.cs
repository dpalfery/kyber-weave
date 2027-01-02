using System.Text.Json;
using Xunit;

namespace KyberDash.Domain.Tests;

/// <summary>A context size counts only when it is usable, and the order is reported, declared, default.</summary>
public class ReportedContextWindowsTests
{
    /// <summary>A value that is not a size counts as none, so the next source in the order answers.</summary>
    /// <param name="value">JSON the tool wrote where a size belongs.</param>
    [Theory]
    [InlineData("0")]
    [InlineData("0.5")]
    [InlineData("-1")]
    [InlineData("1e30")]
    [InlineData("\"unknown\"")]
    [InlineData("\"\"")]
    [InlineData("null")]
    public void UnusableValue_CountsAsNone(string value)
    {
        CanonicalRecord unusable = Turn(1_000, (CanonPricing.ReportedContextLimitKey, value), (CanonPricing.DeclaredContextLimitKey, value));
        CanonicalRecord declared = Turn(1_000, (CanonPricing.DeclaredContextLimitKey, "100000"));

        Assert.Null(CanonPricing.ReportedSizeOf(unusable));
        Assert.Equal(new ContextWindowResult(100_000, "declared"), CanonPricing.ContextLimitOf([unusable, declared]));
        Assert.Equal("default", CanonPricing.ContextLimitOf([unusable]).ContextLimitSource);
    }

    /// <summary>An unusable value under one key does not hide a usable one under the next.</summary>
    [Fact]
    public void ReportedSizeOf_TakesTheFirstUsableKey() =>
        Assert.Equal(
            272_000,
            CanonPricing.ReportedSizeOf(Turn(1_000, (CanonPricing.ReportedContextLimitKey, "0"), ("model_context_window", "\"272,000\""))));

    /// <summary>A model that reported two sizes gives none to a turn without one; a model with one size does.</summary>
    [Fact]
    public void SizeOf_GivesNoGuessWhenAModelReportedTwoSizes()
    {
        CanonicalRecord silent = Turn(1_000);
        CanonicalRecord small = Turn(1_000, (CanonPricing.ReportedContextLimitKey, "200000"));
        CanonicalRecord large = Turn(1_000, (CanonPricing.ReportedContextLimitKey, "1000000"));

        Assert.Equal(200_000, new ReportedContextWindows([small, silent]).SizeOf(silent));
        Assert.Null(new ReportedContextWindows([small, large, silent]).SizeOf(silent));
        Assert.Null(new ReportedContextWindows([small, large, small, silent]).SizeOf(silent));
    }

    private static CanonicalRecord Turn(long input, params (string Key, string Json)[] attributes)
    {
        Dictionary<string, JsonElement> raw = attributes.ToDictionary(
            static attribute => attribute.Key,
            static attribute => JsonSerializer.Deserialize<JsonElement>(attribute.Json),
            StringComparer.Ordinal);
        raw["gen_ai.response.model"] = JsonSerializer.SerializeToElement("claude-sonnet-5");
        return new CanonicalRecord
        {
            SpanId = "span",
            TraceId = "trace",
            Source = "codex-cli",
            Harness = "codex-cli",
            SessionId = "session",
            Name = "llm.invoke",
            Op = "llm.invoke",
            Kind = "client",
            Timestamp = "2026-12-30T10:00:00.000Z",
            Status = "ok",
            Tokens = new TokenUsage(FreshInput: input, CacheRead: 0, CacheCreation: 0, Output: 10, ReportedInput: input, ReportedOutput: 10),
            Content = new Dictionary<string, string>(StringComparer.Ordinal),
            Cost = new CostBlock(CostBasis.Unknown, CostStatus.NoRate),
            Raw = raw,
        };
    }
}
