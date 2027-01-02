using System.Globalization;
using KyberDash.Contracts.Repositories;
using KyberDash.Data.Pricing;
using KyberDash.Domain;

namespace KyberDash.Data.Repositories;

/// <summary>Keeps the downloaded model list in the store, next to the copy that ships with KyberDash.</summary>
public class ModelWindowRepository : IModelWindowRepository
{
    /// <summary>Embedded resource name of the shipped copy.</summary>
    public const string BundledResourceName = "KyberDash.Data.Pricing.litellm-model-windows.json";

    /// <summary>When the shipped copy was downloaded. Change it together with the copy.</summary>
    public static readonly DateTimeOffset BundledAt = new(2027, 1, 1, 3, 11, 52, TimeSpan.Zero);

    private static readonly Lazy<IReadOnlyList<ModelWindowEntry>> Bundled = new(LoadBundled);

    private readonly IOperationalStore store;

    /// <summary>Creates the repository.</summary>
    /// <param name="store">Store the downloaded list is kept in.</param>
    public ModelWindowRepository(IOperationalStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        this.store = store;
    }

    /// <inheritdoc />
    public ModelWindowCatalog Load()
    {
        StoredModelCatalogSnapshot stored = store.GetModelContextWindowCatalog();
        DateTimeOffset? refreshedAt = stored.Vendors
            .Where(static vendor => string.Equals(vendor.Vendor, ModelWindowList.Name, StringComparison.Ordinal))
            .Select(static vendor => ReadTime(vendor.LastRefreshAtUtc))
            .FirstOrDefault();
        bool isStoredNewer = refreshedAt > BundledAt && stored.Entries.Count > 0;
        IReadOnlyList<ModelWindowEntry> entries = isStoredNewer
            ? [.. stored.Entries.Select(static entry => new ModelWindowEntry(entry.LookupId, entry.Vendor, entry.ContextWindow))]
            : Bundled.Value;
        return new ModelWindowCatalog(new ModelWindowLookup(entries), entries.Count, isStoredNewer ? refreshedAt : null);
    }

    /// <inheritdoc />
    public void Save(IReadOnlyList<ModelWindowEntry> entries, DateTimeOffset retrievedAt)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentOutOfRangeException.ThrowIfZero(entries.Count);
        string at = retrievedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
        store.ReplaceModelContextWindowCatalog(new StoredModelCatalogSnapshot(
            "refreshed",
            [new StoredModelCatalogVendorStatus(ModelWindowList.Name, "ok", at)],
            [
                .. entries.Select(entry => new StoredModelContextWindowEntry(
                    entry.ListKey,
                    entry.ListKey,
                    entry.MaxInputTokens,
                    entry.Service,
                    LiteLlmModelWindowSource.ListAddress,
                    at)),
            ]));
    }

    private static DateTimeOffset? ReadTime(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset time)
            ? time
            : null;

    private static IReadOnlyList<ModelWindowEntry> LoadBundled()
    {
        using Stream stream = typeof(ModelWindowRepository).Assembly.GetManifestResourceStream(BundledResourceName)
            ?? throw new InvalidOperationException($"Missing embedded model list '{BundledResourceName}'.");
        using MemoryStream document = new();
        stream.CopyTo(document);
        return ModelWindowList.Parse(document.ToArray())
            ?? throw new InvalidOperationException($"The embedded model list '{BundledResourceName}' is not usable.");
    }
}
