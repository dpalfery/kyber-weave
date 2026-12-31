using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Contracts.Services;
using KyberDash.Data.Collector.Sources;
using KyberDash.Data.Repositories;
using KyberDash.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace KyberDash.Application.Tests.Ingest;

/// <summary>
/// State-directory precedence for <see cref="CanonRefreshEngine"/> and
/// <see cref="TranscriptIngestionService"/>: an explicit state directory wins over
/// <see cref="DashOptions.StateDirectory"/>, which wins over <c>.kyberdash</c> under the
/// home directory. The composition root resolves the explicit value through
/// <see cref="ServerStateRepository.ResolveStateDirectory"/>, so
/// <c>KYBERDASH_STATE_DIR</c> applies in production.
/// </summary>
[Collection(StateDirectoryEnvironmentStatics.Name)]
public sealed class StateDirectoryPrecedenceTests : IDisposable
{
    private readonly TempDirectory directory = new();

    /// <inheritdoc />
    public void Dispose()
    {
        directory.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void TranscriptIngestionService_ExplicitStateDirectory_WinsOverOptionsAndHome()
    {
        CapturingRegistry registry = new();
        TranscriptIngestionService service = new(
            new InMemoryRelationalStore(),
            new InMemoryRelationalStore(),
            new InMemoryRelationalStore(),
            registry,
            new FakeHarnessFileSystem(),
            directory.Combine("home"),
            new ManualTimeProvider(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero)),
            options: new DashOptions { StateDirectory = directory.Combine("options-state") },
            stateDirectory: directory.Combine("explicit-state"));

        _ = service.RefreshHarnessSources();

        Assert.Equal(Path.GetFullPath(directory.Combine("explicit-state")), registry.LastContext!.StateDirectory);
    }

    [Fact]
    public void TranscriptIngestionService_OptionsStateDirectory_WinsOverHome()
    {
        CapturingRegistry registry = new();
        TranscriptIngestionService service = new(
            new InMemoryRelationalStore(),
            new InMemoryRelationalStore(),
            new InMemoryRelationalStore(),
            registry,
            new FakeHarnessFileSystem(),
            directory.Combine("home"),
            new ManualTimeProvider(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero)),
            options: new DashOptions { StateDirectory = directory.Combine("options-state") });

        _ = service.RefreshHarnessSources();

        Assert.Equal(Path.GetFullPath(directory.Combine("options-state")), registry.LastContext!.StateDirectory);
    }

    [Fact]
    public void TranscriptIngestionService_HomeFallback_WhenNoStateDirectoryGiven()
    {
        CapturingRegistry registry = new();
        TranscriptIngestionService service = new(
            new InMemoryRelationalStore(),
            new InMemoryRelationalStore(),
            new InMemoryRelationalStore(),
            registry,
            new FakeHarnessFileSystem(),
            directory.Combine("home"),
            new ManualTimeProvider(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero)));

        _ = service.RefreshHarnessSources();

        Assert.Equal(
            Path.Combine(directory.Combine("home"), CanonDbPath.DefaultDirectoryName),
            registry.LastContext!.StateDirectory);
    }

    [Fact]
    public void CanonRefreshEngine_ExplicitStateDirectory_WinsOverOptionsAndHome()
    {
        CapturingRegistry registry = new();
        CanonRefreshEngine engine = new(
            new InMemoryRelationalStore(),
            new InMemoryRelationalStore(),
            new InMemoryRelationalStore(),
            registry,
            new FakeHarnessFileSystem(),
            directory.Combine("home"),
            new ManualTimeProvider(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero)),
            options: new DashOptions { StateDirectory = directory.Combine("options-state") },
            stateDirectory: directory.Combine("explicit-state"));

        _ = engine.FullReingest();

        Assert.Equal(Path.GetFullPath(directory.Combine("explicit-state")), registry.LastContext!.StateDirectory);
    }

    [Fact]
    public void CanonRefreshEngine_OptionsStateDirectory_WinsOverHome()
    {
        CapturingRegistry registry = new();
        CanonRefreshEngine engine = new(
            new InMemoryRelationalStore(),
            new InMemoryRelationalStore(),
            new InMemoryRelationalStore(),
            registry,
            new FakeHarnessFileSystem(),
            directory.Combine("home"),
            new ManualTimeProvider(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero)),
            options: new DashOptions { StateDirectory = directory.Combine("options-state") });

        _ = engine.FullReingest();

        Assert.Equal(Path.GetFullPath(directory.Combine("options-state")), registry.LastContext!.StateDirectory);
    }

    [Fact]
    public void CanonRefreshEngine_HomeFallback_WhenNoStateDirectoryGiven()
    {
        CapturingRegistry registry = new();
        CanonRefreshEngine engine = new(
            new InMemoryRelationalStore(),
            new InMemoryRelationalStore(),
            new InMemoryRelationalStore(),
            registry,
            new FakeHarnessFileSystem(),
            directory.Combine("home"),
            new ManualTimeProvider(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero)));

        _ = engine.FullReingest();

        Assert.Equal(
            Path.Combine(directory.Combine("home"), CanonDbPath.DefaultDirectoryName),
            registry.LastContext!.StateDirectory);
    }

    [Fact]
    public void Composition_EnvironmentStateDirectoryOverride_ReachesBothServices()
    {
        string envState = directory.Combine("env-state");
        string? previous = Environment.GetEnvironmentVariable(ServerStateRepository.StateDirectoryEnvironmentVariable);
        CapturingRegistry registry = new();
        try
        {
            Environment.SetEnvironmentVariable(ServerStateRepository.StateDirectoryEnvironmentVariable, envState);
            string databasePath = directory.Combine("canon.db");
            using ServiceProvider provider = InMemoryComposition(
                registry, new FakeHarnessFileSystem(), new DashOptions { DatabasePath = databasePath });

            _ = provider.GetRequiredService<TranscriptIngestionService>().RefreshHarnessSources();
            Assert.Equal(Path.GetFullPath(envState), registry.LastContext!.StateDirectory);

            _ = provider.GetRequiredService<CanonRefreshEngine>().FullReingest();
            Assert.Equal(Path.GetFullPath(envState), registry.LastContext!.StateDirectory);
            Assert.False(File.Exists(databasePath));
        }
        finally
        {
            Environment.SetEnvironmentVariable(ServerStateRepository.StateDirectoryEnvironmentVariable, previous);
        }
    }

    [Fact]
    public void Composition_RegisteredFileSystem_ReachesTheTranscriptReader()
    {
        CapturingRegistry registry = new();
        FakeHarnessFileSystem fileSystem = new();
        using ServiceProvider provider = InMemoryComposition(
            registry, fileSystem, new DashOptions { StateDirectory = directory.Combine("state") });

        _ = provider.GetRequiredService<ITranscriptReaderRepository>().DiscoverLocalSources();

        Assert.Same(fileSystem, registry.LastContext!.FileSystem);
    }

    private static ServiceProvider InMemoryComposition(
        IHarnessSourceRegistry registry,
        IHarnessFileSystem fileSystem,
        DashOptions options)
    {
        InMemoryRelationalStore store = new();
        ServiceCollection services = new();
        services.AddSingleton<IRelationalStoreWriter>(store);
        services.AddSingleton<IRelationalStoreReader>(store);
        services.AddSingleton<IProjectionStore>(store);
        services.AddSingleton<IOperationalStore>(store);
        services.AddSingleton<ITextRetentionStore>(store);
        services.AddSingleton<IRequestContentStore>(store);
        services.AddSingleton<IPricingRepository>(new FakePricingRepository());
        services.AddSingleton<TimeProvider>(
            new ManualTimeProvider(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero)));
        services.AddSingleton(registry);
        services.AddSingleton(fileSystem);
        _ = services.AddDashApplication(options);
        return services.BuildServiceProvider();
    }

    private sealed class CapturingRegistry : IHarnessSourceRegistry
    {
        public SourceDiscoveryContext? LastContext { get; private set; }

        public IReadOnlyList<string> LocalHarnessIds => [];

        public HarnessSourceRegistration? Resolve(string harnessId) => null;

        public IHarnessSourceReader? GetReader(string harnessId) => null;

        public SourceDiscoveryResult DiscoverAll(SourceDiscoveryContext context)
        {
            LastContext = context;
            return new SourceDiscoveryResult([], []);
        }

        public SourceDiscoveryResult DiscoverForHarness(string harnessId, SourceDiscoveryContext context) =>
            new([], []);

        public bool IsExcluded(string harnessId) => false;

        public bool IsOtlpOnly(string harnessId) => false;
    }
}

/// <summary>
/// The exclusive collection for tests that change the process-wide <c>KYBERDASH_STATE_DIR</c> variable: it
/// runs alone, so no parallel class resolves its state directory mid-change.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public static class StateDirectoryEnvironmentStatics
{
    /// <summary>The name tests use to join the exclusive collection.</summary>
    public const string Name = "state-directory-environment-statics";
}
