using System.Text.Json;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Resilience;
using KyberDash.Data.Repositories;
using KyberDash.Domain;
using Xunit;

namespace KyberDash.Data.Tests.Repositories;

/// <summary>The shipped list works without a download, and the newer list is the one in use.</summary>
public class ModelWindowRepositoryTests
{
    private const int ShippedRows = 5_518;
    private const string ShippedListResource = "KyberDash.Data.Pricing.litellm-model-windows.json";
    private static readonly IReadOnlyList<ModelWindowEntry> Downloaded = [new ModelWindowEntry("claude-opus-5-5", "anthropic", 123_456)];

    [Fact]
    public void Load_BeforeAnyDownload_UsesTheShippedList()
    {
        ModelWindowCatalog catalog = new ModelWindowRepository(new InMemoryRelationalStore()).Load();

        Assert.Equal(ShippedRows, catalog.RowCount);
        Assert.Null(catalog.LastRefreshAt);
        Assert.NotNull(catalog.Lookup.SizeOf("claude-code", "claude-opus-5-5"));
    }

    [Fact]
    public void ShippedFile_HasNoRowThatIsNotUsed()
    {
        using Stream file = Assert.IsType<Stream>(typeof(ModelWindowRepository).Assembly.GetManifestResourceStream(ShippedListResource), exactMatch: false);
        using JsonDocument document = JsonDocument.Parse(file);

        Assert.Equal(ShippedRows, document.RootElement.EnumerateObject().Count());
    }

    [Fact]
    public void Save_ReplacesTheListInUse()
    {
        using TempDirectory directory = new();
        TestStore store = new(Path.Combine(directory.Path, "models.db"), new SqliteCircuitBreaker(), PhysicalRelationalStoreFileSystem.Instance);
        DateTimeOffset at = ModelWindowRepository.BundledAt.AddDays(1);

        new ModelWindowRepository(store).Save(Downloaded, at);
        ModelWindowCatalog catalog = new ModelWindowRepository(store).Load();

        Assert.Equal(1, catalog.RowCount);
        Assert.Equal(at, catalog.LastRefreshAt);
        Assert.Equal(123_456, catalog.Lookup.SizeOf("claude-code", "claude-opus-5-5"));
    }

    [Fact]
    public void Save_RefusesAnEmptyList()
    {
        InMemoryRelationalStore store = new();
        ModelWindowRepository repository = new(store);
        repository.Save(Downloaded, ModelWindowRepository.BundledAt.AddDays(1));

        _ = Assert.Throws<ArgumentOutOfRangeException>(() => repository.Save([], ModelWindowRepository.BundledAt.AddDays(2)));

        Assert.Equal(1, repository.Load().RowCount);
    }

    [Fact]
    public void Load_AfterAnUpgrade_PrefersTheNewerShippedList()
    {
        InMemoryRelationalStore store = new();
        DateTimeOffset at = ModelWindowRepository.BundledAt.AddDays(-1);

        new ModelWindowRepository(store).Save(Downloaded, at);
        ModelWindowCatalog catalog = new ModelWindowRepository(store).Load();

        Assert.Equal(ShippedRows, catalog.RowCount);
        Assert.Null(catalog.LastRefreshAt);
    }
}
