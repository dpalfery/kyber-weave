using System.Reflection;
using System.Text.Json;
using KyberDash.Contracts.Repositories;
using KyberDash.Domain;

namespace KyberDash.Data.Repositories;

/// <summary>
/// Loads the bundled model rate tables (<c>litellm-snapshot.json</c> plus
/// <c>pricing-fallback.json</c>) and exposes them to <see cref="CanonPricing"/>, so cost accounting
/// never re-reads embedded resources per call.
/// </summary>
public class PricingRepository : IPricingRepository
{
    /// <summary>Embedded resource name of the LiteLLM published rate snapshot.</summary>
    public const string SnapshotResourceName = "KyberDash.Data.Pricing.litellm-snapshot.json";

    /// <summary>Embedded resource name of the curated fallback rates.</summary>
    public const string FallbackResourceName = "KyberDash.Data.Pricing.pricing-fallback.json";

    private readonly Lock gate = new();
    private PricingTables? tables;

    /// <summary>
    /// Initializes a repository and registers it as the process-wide pricing provider.
    /// </summary>
    public PricingRepository()
    {
        CanonPricing.ConfigurePricingProvider(LoadPricingTables);
    }

    /// <inheritdoc />
    public PricingTables LoadPricingTables()
    {
        lock (gate)
        {
            return tables ??= Load();
        }
    }

    /// <summary>Reads both embedded resource streams and builds the indexed tables exactly once.</summary>
    private static PricingTables Load()
    {
        Assembly assembly = typeof(PricingRepository).Assembly;
        Dictionary<string, ModelCosts> snapshot = LoadTupleDictionary(assembly, SnapshotResourceName);
        Dictionary<string, ModelCosts> fallback = LoadTupleDictionary(assembly, FallbackResourceName);
        return CanonPricing.BuildPricingTables(snapshot, fallback);
    }

    private static Dictionary<string, ModelCosts> LoadTupleDictionary(Assembly assembly, string resourceName)
    {
        using Stream stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded pricing resource '{resourceName}'.");
        using JsonDocument doc = JsonDocument.Parse(stream);

        Dictionary<string, ModelCosts> map = new(StringComparer.Ordinal);
        foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.Array || prop.Value.GetArrayLength() < 2)
            {
                continue;
            }

            double input = prop.Value[0].GetDouble();
            double output = prop.Value[1].GetDouble();
            double? cacheWrite = OptionalNumber(prop.Value, 2);
            double? cacheRead = OptionalNumber(prop.Value, 3);
            double? fast = OptionalNumber(prop.Value, 4);

            map[prop.Name] = new ModelCosts(
                InputCostPerToken: input,
                OutputCostPerToken: output,
                CacheWriteCostPerToken: cacheWrite ?? (input * 1.25),
                CacheReadCostPerToken: cacheRead ?? (input * 0.1),
                WebSearchCostPerRequest: CanonPricing.WebSearchCost,
                FastMultiplier: fast ?? 1.0,
                CacheWriteCostIsExplicit: cacheWrite.HasValue);
        }

        return map;
    }

    private static double? OptionalNumber(JsonElement tuple, int index) =>
        tuple.GetArrayLength() > index && tuple[index].ValueKind == JsonValueKind.Number
            ? tuple[index].GetDouble()
            : null;
}
