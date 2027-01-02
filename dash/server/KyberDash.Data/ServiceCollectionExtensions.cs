using KyberDash.Contracts.Repositories;
using KyberDash.Contracts.Services;
using KyberDash.Core.Resilience;
using KyberDash.Data.Capture;
using KyberDash.Data.Collector.Sources;
using KyberDash.Data.Harnesses.Antigravity;
using KyberDash.Data.Harnesses.Claude;
using KyberDash.Data.Harnesses.Cline;
using KyberDash.Data.Harnesses.Codex;
using KyberDash.Data.Harnesses.CommandCode;
using KyberDash.Data.Harnesses.CopilotCli;
using KyberDash.Data.Harnesses.CopilotVscode;
using KyberDash.Data.Harnesses.Cursor;
using KyberDash.Data.Harnesses.Devin;
using KyberDash.Data.Harnesses.Droid;
using KyberDash.Data.Harnesses.Kilo;
using KyberDash.Data.Harnesses.KimiCode;
using KyberDash.Data.Harnesses.Otlp;
using KyberDash.Data.Harnesses.Pi;
using KyberDash.Data.Harnesses.RooCode;
using KyberDash.Data.Harnesses.Warp;
using KyberDash.Data.LocalModels;
using KyberDash.Data.Pricing;
using KyberDash.Data.Repositories;
using KyberDash.Data.Tokenization;
using KyberDash.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace KyberDash.Data;

/// <summary>Composition of the KyberDash data-access layer.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the data-access repositories and every harness mapper. Every registration except
    /// <see cref="IStoreDatabase"/> uses <c>TryAdd</c>, so a host or a test that registers its own implementation before calling
    /// this method keeps it.
    /// </summary>
    /// <param name="services">Service collection to populate.</param>
    /// <param name="options">Composition options; defaults are used when omitted.</param>
    /// <returns>The same collection, for chaining.</returns>
    public static IServiceCollection AddDashDataServices(this IServiceCollection services, DashOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        DashOptions resolved = options ?? new DashOptions();
        services.TryAddSingleton(resolved);

        services.TryAddSingleton<ICircuitBreaker>(provider =>
            new SqliteCircuitBreaker(
                provider.GetService<DashOptions>()?.CircuitBreaker ?? resolved.CircuitBreaker));

        services.TryAddSingleton<IRelationalStoreFileSystem>(_ => PhysicalRelationalStoreFileSystem.Instance);

        RegisterStoreCore(services);
        RegisterStoreReaders(services);

        services.TryAddSingleton<IHarnessFileSystem>(_ => PhysicalHarnessFileSystem.Instance);
        services.TryAddSingleton<ICaptureFileSystem>(_ => PhysicalCaptureFileSystem.Instance);
        services.TryAddSingleton<IDroidPluginCli>(_ => ProcessDroidPluginCli.Instance);
        services.TryAddSingleton<IHarnessSqliteSource>(provider => HarnessSourceRegistry.CreateSqliteSource(
            ServerStateRepository.ResolveStateDirectory(provider.GetService<DashOptions>()?.StateDirectory)));
        services.TryAddSingleton<IHarnessSourceRegistry>(provider => new HarnessSourceRegistry(
            provider.GetRequiredService<IHarnessSqliteSource>()));

        services.TryAddSingleton<ITranscriptReaderRepository>(provider =>
        {
            string stateDirectory = ServerStateRepository.ResolveStateDirectory(
                provider.GetService<DashOptions>()?.StateDirectory);
            return new TranscriptReaderRepository(
                provider.GetRequiredService<IHarnessSourceRegistry>(),
                ServerStateRepository.DiscoveryRoot(ServerStateRepository.ResolveHomeDirectory(), stateDirectory),
                provider.GetRequiredService<IHarnessFileSystem>(),
                stateDirectory);
        });

        services.TryAddSingleton<IPricingRepository, PricingRepository>();
        services.TryAddSingleton<IModelWindowRepository, ModelWindowRepository>();
        services.TryAddSingleton<IModelWindowSource>(static provider =>
            new LiteLlmModelWindowSource(provider.GetService<TimeProvider>() ?? TimeProvider.System));

        services.TryAddSingleton<ISettingsRepository>(provider =>
            new SettingsRepository(provider.GetRequiredService<IOperationalStore>()));

        services.TryAddSingleton<IServerStateRepository>(provider =>
            new ServerStateRepository(provider.GetService<DashOptions>()?.StateDirectory));

        services.TryAddSingleton<IWebAssetRepository>(provider =>
            new WebAssetRepository(provider.GetService<DashOptions>()?.DashboardDir));

        services.TryAddSingleton<ILoadedModelSizes>(provider => new LmStudioLoadedModels(
            provider.GetRequiredService<DashOptions>().LmStudioAddress,
            provider.GetService<TimeProvider>() ?? TimeProvider.System));

        services.TryAddSingleton<ITextTokenizer>(_ => LocalTextTokenizer.Shared);

        RegisterHarnessMappers(services);

        return services;
    }

    /// <summary>
    /// Registers the store's database, the lifecycle that owns it, and the contracts that write to it.
    /// Resolving any of them opens the store, creating or rebuilding its file when needed.
    /// </summary>
    /// <remarks>
    /// <see cref="IStoreMaintenance"/> describes the built-in store's file, so it stays unregistered when the
    /// host brought its own <see cref="IOperationalStore"/>: asking for it would otherwise open a file the
    /// host never uses. A host therefore registers its own store before calling
    /// <see cref="AddDashDataServices"/>. <see cref="IStoreDatabase"/> is not a host override: it always
    /// resolves to the database the lifecycle opened.
    /// </remarks>
    /// <param name="services">Service collection to populate.</param>
    private static void RegisterStoreCore(IServiceCollection services)
    {
        services.TryAddSingleton<StoreDatabaseFactory>(static _ => static (path, circuitBreaker, fileSystem) =>
            new SqliteStoreDatabase(path, circuitBreaker, fileSystem));
        services.TryAddSingleton(provider =>
        {
            IRelationalStoreFileSystem fileSystem = provider.GetRequiredService<IRelationalStoreFileSystem>();
            StoreLifecycle lifecycle = new(
                provider.GetRequiredService<StoreDatabaseFactory>()(
                    CanonDbPath.Resolve(provider.GetService<DashOptions>()?.DatabasePath, null, null),
                    provider.GetRequiredService<ICircuitBreaker>(),
                    fileSystem),
                fileSystem);
            lifecycle.EnsureInitialized();
            return lifecycle;
        });
        services.AddSingleton(provider => provider.GetRequiredService<StoreLifecycle>().Database);
        services.TryAddSingleton<IStoreTransactions>(provider => provider.GetRequiredService<StoreLifecycle>());
        if (!services.Any(static service => service.ServiceType == typeof(IOperationalStore)))
        {
            services.TryAddSingleton<IStoreMaintenance>(provider => provider.GetRequiredService<StoreLifecycle>());
        }

        services.TryAddSingleton<IRelationalStoreWriter, RecordWriter>();
        services.TryAddSingleton<IRequestContentStore, RequestContentStore>();
        services.TryAddSingleton<ISessionProjectionReads, SessionProjectionReader>();
        services.TryAddSingleton<IProjectionStore, ProjectionStore>();
        services.TryAddSingleton<IOperationalStore, OperationalStore>();
        services.TryAddSingleton<ITextRetentionStore, TextRetentionStore>();
    }

    /// <summary>Registers each reader of the store, and the wide contract that combines them.</summary>
    /// <remarks>
    /// A host that registered its own <see cref="IRelationalStoreReader"/> first gets it from each of the seven
    /// narrow contracts too, unless it registered that one itself, so no narrow read opens the built-in store.
    /// </remarks>
    /// <param name="services">Service collection to populate.</param>
    private static void RegisterStoreReaders(IServiceCollection services)
    {
        if (services.Any(static service => service.ServiceType == typeof(IRelationalStoreReader)))
        {
            services.TryAddSingleton<ISessionRecordReader>(static provider => provider.GetRequiredService<IRelationalStoreReader>());
            services.TryAddSingleton<IRecordDetailReader>(static provider => provider.GetRequiredService<IRelationalStoreReader>());
            services.TryAddSingleton<IStoredFieldsReader>(static provider => provider.GetRequiredService<IRelationalStoreReader>());
            services.TryAddSingleton<ISessionSectionReader>(static provider => provider.GetRequiredService<IRelationalStoreReader>());
            services.TryAddSingleton<ISessionToolReader>(static provider => provider.GetRequiredService<IRelationalStoreReader>());
            services.TryAddSingleton<ISessionFigureReader>(static provider => provider.GetRequiredService<IRelationalStoreReader>());
            services.TryAddSingleton<IModelUsageReader>(static provider => provider.GetRequiredService<IRelationalStoreReader>());
        }

        services.TryAddSingleton<SessionRecordReader>();
        services.TryAddSingleton<ISessionRecordReader>(provider => provider.GetRequiredService<SessionRecordReader>());
        services.TryAddSingleton<ISessionRecordBatches>(provider => provider.GetRequiredService<SessionRecordReader>());
        services.TryAddSingleton<IRecordDetailReader, RecordDetailReader>();
        services.TryAddSingleton<IStoredFieldsReader, StoredFieldsReader>();
        services.TryAddSingleton<ISessionSectionReader, SessionSectionReader>();
        services.TryAddSingleton<ISessionToolReader, SessionToolReader>();
        services.TryAddSingleton<ISessionFigureReader, SessionFigureReader>();
        services.TryAddSingleton<IModelUsageReader, ModelUsageReader>();
        services.TryAddSingleton<IRelationalStoreReader, RelationalStoreReader>();
    }

    /// <summary>
    /// Registers every <see cref="IHarnessMapper"/> so the engines resolve mapper coverage for each
    /// evidenced harness through the contract. Each registration uses <c>TryAddEnumerable</c>, so a
    /// host that registers its own mapper for a harness keeps it alongside the built-ins.
    /// </summary>
    /// <remarks>
    /// The engines build their mapper lookup keyed on <see cref="IHarnessMapper.HarnessId"/>,
    /// letting later registrations overwrite earlier ones, so the OTLP span mappers register
    /// first and the local transcript mappers last: the ids the two families share (claude-code,
    /// codex-cli, antigravity, droid, pi) must stay owned by the transcript mappers, or a
    /// transcript unit reaching a span mapper would map to nothing.
    /// </remarks>
    /// <param name="services">Service collection to populate.</param>
    private static void RegisterHarnessMappers(IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, AntigravitySpanMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, ClaudeSpanMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, CodexSpanMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, CopilotSpanMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, DroidSpanMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, OpenCodeSpanMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, PiSpanMapper>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, AntigravityTranscriptMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, ClaudeTranscriptMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, ClineMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, CodexRolloutMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, CommandCodeMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, CopilotCliMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, CopilotVscodeMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, CursorMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, DevinMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, DroidSessionMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, KiloMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, KimiCodeMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, PiMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, RooCodeMapper>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHarnessMapper, WarpMapper>());
    }
}
