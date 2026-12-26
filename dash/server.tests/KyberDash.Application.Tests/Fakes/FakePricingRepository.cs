using System.Text.Json;
using KyberDash.Contracts.Repositories;
using KyberDash.Domain;

namespace KyberDash.Application.Tests.Fakes;

/// <summary>In-memory <see cref="IPricingRepository"/> holding a hand-built rate table.</summary>
public class FakePricingRepository : IPricingRepository
{
    private readonly PricingTables tables;
    private readonly JsonElement catalog;

    /// <summary>Initializes a repository over the table built by <see cref="CanonPricing.BuildPricingTables"/>.</summary>
    /// <param name="snapshot">Published model rates.</param>
    /// <param name="fallback">Fallback model rates.</param>
    public FakePricingRepository(
        IReadOnlyDictionary<string, ModelCosts>? snapshot = null,
        IReadOnlyDictionary<string, ModelCosts>? fallback = null)
    {
        tables = CanonPricing.BuildPricingTables(
            snapshot ?? new Dictionary<string, ModelCosts>(StringComparer.Ordinal),
            fallback ?? new Dictionary<string, ModelCosts>(StringComparer.Ordinal));
        catalog = JsonSerializer.SerializeToElement(new { source = "fake", models = tables.SortedKeys.Count });
    }

    /// <summary>Number of times the tables were asked for.</summary>
    public int LoadCalls { get; private set; }

    /// <inheritdoc />
    public PricingTables LoadPricingTables()
    {
        LoadCalls++;
        return tables;
    }

    /// <inheritdoc />
    public JsonElement GetModelCatalogSnapshot() => catalog;
}
