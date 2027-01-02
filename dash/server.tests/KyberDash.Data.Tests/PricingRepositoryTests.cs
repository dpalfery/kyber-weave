using System.Reflection;
using KyberDash.Data.Repositories;
using KyberDash.Domain;
using Xunit;

namespace KyberDash.Data.Tests;

/// <summary>Rate-table loading and pricing-provider registration for <see cref="PricingRepository"/>.</summary>
/// <remarks>
/// This class reconfigures <see cref="CanonPricing"/>'s process-wide provider (the constructor
/// registers one, and the tests exercise registration), so it joins
/// <see cref="CanonPricingStatics"/> and restores the provider it found: leaving empty tables
/// behind once starved a parallel reader of rates for <c>claude-sonnet-4-5</c>.
/// </remarks>
[Collection(Repositories.CanonPricingStatics.Name)]
public sealed class PricingRepositoryTests : IDisposable
{
    private readonly (Func<PricingTables>? Provider, PricingTables? Cache) savedPricingProvider;

    /// <summary>Captures the process-wide pricing provider so <see cref="Dispose"/> can put it back.</summary>
    public PricingRepositoryTests()
    {
        savedPricingProvider = (
            PricingField("_pricingProvider").GetValue(null) as Func<PricingTables>,
            PricingField("_cachedTables").GetValue(null) as PricingTables);
    }

    /// <summary>Restores the process-wide pricing provider the constructor replaced when disposing.</summary>
    public void Dispose()
    {
        // Restore the process-wide provider so other tests are not left with a repository-backed
        // one (or with empty tables that would price ambient reads as having no rate).
        PricingField("_pricingProvider").SetValue(null, savedPricingProvider.Provider);
        PricingField("_cachedTables").SetValue(null, savedPricingProvider.Cache);
    }

    private static FieldInfo PricingField(string name) =>
        typeof(CanonPricing).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException($"CanonPricing.{name} is no longer a private static field.");

    [Fact]
    public void LoadPricingTables_ReadsEmbeddedSnapshotAndFallback()
    {
        PricingRepository repository = new();

        PricingTables tables = repository.LoadPricingTables();

        Assert.True(tables.PricingCache.Count > 1000);
        Assert.NotEmpty(tables.LowercaseIndex);
        Assert.NotEmpty(tables.SortedKeys);
        Assert.Contains("anthropic", tables.KnownNamespaces);
        Assert.DoesNotContain("ollama", tables.KnownNamespaces);
    }

    [Fact]
    public void LoadPricingTables_IncludesComposerOverridesAndCacheMultipliers()
    {
        PricingRepository repository = new();

        PricingTables tables = repository.LoadPricingTables();

        Assert.True(tables.PricingCache.TryGetValue("composer-2.5", out ModelCosts? composer));
        Assert.Equal(0.5e-6, composer!.InputCostPerToken);
        Assert.Equal(2.5e-6, composer.OutputCostPerToken);
        Assert.True(composer.CacheWriteCostIsExplicit);

        ModelCosts derived = tables.PricingCache.Values.First(static costs => !costs.CacheWriteCostIsExplicit && costs.InputCostPerToken > 0);
        Assert.Equal(derived.InputCostPerToken * 1.25, derived.CacheWriteCostPerToken);
        Assert.Equal(derived.InputCostPerToken * 0.1, derived.CacheReadCostPerToken);
    }

    [Fact]
    public void LoadPricingTables_IsMemoizedPerRepository()
    {
        PricingRepository repository = new();

        PricingTables first = repository.LoadPricingTables();
        PricingTables second = repository.LoadPricingTables();

        Assert.Same(first, second);
    }

    [Fact]
    public void Constructor_RegistersItselfAsTheProcessPricingProvider()
    {
        _ = new PricingRepository();
        TokenUsage tokens = new(FreshInput: 1_000_000, CacheRead: 0, CacheCreation: 0, Output: 1_000_000, ReportedInput: 1_000_000, ReportedOutput: 1_000_000);

        CostBlock published = CanonPricing.PriceTurn(tokens, "claude-opus-5", "claude-code");
        CostBlock otherHarness = CanonPricing.PriceTurn(tokens, "claude-opus-5", "codex-cli");

        Assert.Equal(CostBasis.Published, published.Basis);
        Assert.Equal(CostStatus.Priced, published.Status);
        Assert.True(published.Value > 0);
        Assert.Equal(published.Value, otherHarness.Value);
    }
}
