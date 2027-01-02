using KyberDash.Contracts.Repositories;
using KyberDash.Contracts.Services;
using KyberDash.Core;
using KyberDash.Data.Collector.Sources;
using KyberDash.Data.Harnesses.Antigravity;
using KyberDash.Data.Harnesses.Cline;
using KyberDash.Data.Harnesses.Kilo;
using KyberDash.Data.Repositories;
using KyberDash.Data.Tokenization;
using KyberDash.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace KyberDash.Application;

/// <summary>
/// Composition root for the KyberDash application layer.
/// </summary>
/// <remarks>
/// This is the one place in the layer allowed to name <see cref="KyberDash.Data"/>: it delegates
/// repository registration there, then registers the engines and services that sit on top.
/// Registrations use <c>TryAdd</c>, so a host or test that registers its own implementation
/// before calling this keeps it. The three harness-mapper aliases are the exception: they use
/// plain <c>AddSingleton</c>, because <c>TryAddEnumerable</c> would dedupe them by shared wrapper type.
/// </remarks>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the data layer and every application engine and service.
    /// </summary>
    /// <param name="services">Service collection to populate.</param>
    /// <param name="options">Composition options; defaults are used when omitted.</param>
    /// <returns>The same collection, for chaining.</returns>
    public static IServiceCollection AddDashApplication(this IServiceCollection services, DashOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        DashOptions resolvedOptions = options ?? new DashOptions();
        services.TryAddSingleton(resolvedOptions);
        services.TryAddSingleton<TimeProvider>(_ => TimeProvider.System);

        _ = Data.ServiceCollectionExtensions.AddDashDataServices(services, resolvedOptions);

        RegisterHarnessMapperAliases(services);
        RegisterEngines(services, resolvedOptions);
        RegisterServices(services);

        return services;
    }

    /// <summary>Registers the domain-facing engines and support components.</summary>
    /// <param name="services">Service collection to populate.</param>
    /// <param name="options">Composition options.</param>
    private static void RegisterEngines(IServiceCollection services, DashOptions options)
    {
        services.TryAddSingleton(provider =>
        {
            IPricingRepository pricing = provider.GetRequiredService<IPricingRepository>();
            _ = pricing.LoadPricingTables();
            return pricing;
        });
        services.TryAddSingleton<ITextTokenizer>(_ => LocalTextTokenizer.Shared);
        services.TryAddSingleton(provider => new CanonSessionProjectorEngine(
            provider.GetRequiredService<IRelationalStoreReader>(),
            provider.GetRequiredService<IProjectionStore>(),
            provider.GetRequiredService<IOperationalStore>(),
            provider.GetRequiredService<IPricingRepository>(),
            provider.GetRequiredService<ITextTokenizer>(),
            provider.GetRequiredService<IRelationalStoreWriter>(),
            time: provider.GetRequiredService<TimeProvider>(),
            modelWindows: provider.GetRequiredService<IModelWindowRepository>()));

        services.TryAddSingleton(provider => new CanonRollupsEngine(
            provider.GetRequiredService<IRelationalStoreReader>(),
            provider.GetRequiredService<IProjectionStore>(),
            provider.GetRequiredService<IOperationalStore>(),
            provider.GetRequiredService<IPricingRepository>()));

        services.TryAddSingleton(provider => new CanonRefreshEngine(
            provider.GetRequiredService<IRelationalStoreWriter>(),
            provider.GetRequiredService<IRelationalStoreReader>(),
            provider.GetRequiredService<IOperationalStore>(),
            provider.GetRequiredService<IHarnessSourceRegistry>(),
            provider.GetRequiredService<IHarnessFileSystem>(),
            DiscoveryRoot(provider),
            provider.GetRequiredService<TimeProvider>(),
            mappers: [.. provider.GetServices<IHarnessMapper>()],
            projector: provider.GetRequiredService<CanonSessionProjectorEngine>(),
            rollups: provider.GetRequiredService<CanonRollupsEngine>(),
            options: provider.GetService<DashOptions>(),
            stateDirectory: StateDirectory(provider)));

        services.TryAddSingleton<IOtlpListenerState, OtlpListenerState>();

        services.TryAddSingleton(provider => new KyberBridgeEngine(
            provider.GetRequiredService<IRelationalStoreReader>(),
            provider.GetRequiredService<IProjectionStore>(),
            provider.GetRequiredService<IOperationalStore>(),
            provider.GetRequiredService<IPricingRepository>(),
            provider.GetRequiredService<CanonSessionProjectorEngine>(),
            provider.GetRequiredService<CanonRollupsEngine>(),
            string.IsNullOrWhiteSpace(options.Version) ? DashVersion.Current : options.Version,
            storePath: options.DatabasePath,
            options: provider.GetRequiredService<DashOptions>(),
            collector: provider.GetService<IOtlpCollectorService>(),
            listener: provider.GetService<IOtlpListenerState>()));
    }

    /// <summary>
    /// Registers the harness-family alias mappers the engines' <see cref="IHarnessMapper.HarnessId"/>-keyed
    /// lookup needs on top of the base mapper registrations the data-layer composition already made.
    /// </summary>
    /// <remarks>
    /// <see cref="AddDashApplication"/> always calls <see cref="Data.ServiceCollectionExtensions.AddDashDataServices"/>
    /// first, and that registers every mapper implementation (span mappers before transcript
    /// mappers, so the transcript mappers own the shared local-file harness ids under the
    /// engines' last-wins lookup). The family mappers it registers also map their family
    /// members' units inside <c>Map</c>, but the lookup keys on HarnessId alone, so the
    /// evidenced member ids (antigravity-cli, cline-cli, kilo-vscode-legacy) resolve through
    /// alias registrations pointing at the family mapper. Plain <c>AddSingleton</c>:
    /// <c>TryAddEnumerable</c> would dedupe the three alias instances by their shared wrapper type.
    /// </remarks>
    /// <param name="services">Service collection to populate.</param>
    private static void RegisterHarnessMapperAliases(IServiceCollection services)
    {
        _ = services.AddSingleton<IHarnessMapper>(new HarnessMapperAlias(new AntigravityTranscriptMapper(), AntigravityTranscriptMapper.AntigravityCliHarnessId));
        _ = services.AddSingleton<IHarnessMapper>(new HarnessMapperAlias(new ClineMapper(), ClineMapper.ClineCliHarnessId));
        _ = services.AddSingleton<IHarnessMapper>(new HarnessMapperAlias(new KiloMapper(), KiloMapper.KiloVscodeLegacyHarnessId));
    }

    /// <summary>Registers every <c>KyberDash.Contracts.Services</c> implementation.</summary>
    /// <param name="services">Service collection to populate.</param>
    private static void RegisterServices(IServiceCollection services)
    {
        RegisterProjectionServices(services);
        RegisterIngestionServices(services);
        RegisterQueryServices(services);
        RegisterOperatorServices(services);
        RegisterDoctorService(services);
    }

    /// <summary>Registers projection, harness-source, and file-system support.</summary>
    /// <param name="services">Service collection to populate.</param>
    private static void RegisterProjectionServices(IServiceCollection services)
    {

        services.TryAddSingleton<CanonProjectionService>(provider => new CanonProjectionService(
            provider.GetRequiredService<IRelationalStoreReader>(),
            provider.GetRequiredService<IProjectionStore>(),
            provider.GetRequiredService<IOperationalStore>(),
            provider.GetRequiredService<CanonSessionProjectorEngine>(),
            provider.GetRequiredService<CanonRollupsEngine>()));
        services.TryAddSingleton<ICanonProjectionService>(provider => provider.GetRequiredService<CanonProjectionService>());
    }

    /// <summary>Registers transcript ingestion and the live collector.</summary>
    /// <param name="services">Service collection to populate.</param>
    private static void RegisterIngestionServices(IServiceCollection services)
    {
        services.TryAddSingleton<TranscriptIngestionService>(provider => new TranscriptIngestionService(
            provider.GetRequiredService<IRelationalStoreWriter>(),
            provider.GetRequiredService<IOperationalStore>(),
            provider.GetRequiredService<ITextRetentionStore>(),
            provider.GetRequiredService<IHarnessSourceRegistry>(),
            provider.GetRequiredService<IHarnessFileSystem>(),
            DiscoveryRoot(provider),
            provider.GetRequiredService<TimeProvider>(),
            mappers: [.. provider.GetServices<IHarnessMapper>()],
            options: provider.GetService<DashOptions>(),
            stateDirectory: StateDirectory(provider),
            loadedModels: provider.GetRequiredService<ILoadedModelSizes>()));
        services.TryAddSingleton<ITranscriptIngestionService>(provider => provider.GetRequiredService<TranscriptIngestionService>());

        services.TryAddSingleton<IBoundedIngestWriter>(provider =>
        {
            DashOptions? current = provider.GetService<DashOptions>();
            long maxBodyBytes = current is { MaxOtlpBodyBytes: > 0 }
                ? current.MaxOtlpBodyBytes
                : OtlpCollector.DefaultMaxBodyBytes;
            long maxPendingBytes = current is { MaxPendingBytes: > 0 }
                ? current.MaxPendingBytes
                : BoundedIngestWriter.DefaultMaxPendingBytes;
            return new BoundedIngestWriter(
                maxBodyBytes: maxBodyBytes,
                maxPendingBytes: maxPendingBytes,
                ingestion: provider.GetRequiredService<ITranscriptIngestionService>(),
                time: provider.GetRequiredService<TimeProvider>(),
                requestContent: provider.GetService<IRequestContentStore>());
        });
        services.TryAddSingleton<IOtlpCollectorService>(provider => new OtlpCollectorService(
            provider.GetRequiredService<IRelationalStoreWriter>(),
            provider.GetRequiredService<IOperationalStore>(),
            provider.GetRequiredService<IBoundedIngestWriter>(),
            provider.GetRequiredService<DashOptions>(),
            provider.GetRequiredService<TimeProvider>()));
    }

    /// <summary>Registers the query, analytics, and clean services.</summary>
    /// <param name="services">Service collection to populate.</param>
    private static void RegisterQueryServices(IServiceCollection services)
    {
        services.TryAddSingleton<IDashboardQueryService>(provider =>
            new DashboardQueryService(provider.GetRequiredService<KyberBridgeEngine>()));

        services.TryAddSingleton<IAnalyticsService>(provider =>
            new AnalyticsService(provider.GetRequiredService<KyberBridgeEngine>()));

        services.TryAddSingleton<ICleanService>(provider => new CleanService(
            provider.GetRequiredService<IRelationalStoreReader>(),
            provider.GetRequiredService<IRelationalStoreWriter>(),
            provider.GetRequiredService<IProjectionStore>(),
            provider.GetRequiredService<IOperationalStore>(),
            provider.GetRequiredService<ICanonProjectionService>(),
            provider.GetRequiredService<ITranscriptIngestionService>()));

        services.TryAddSingleton<IModelWindowService, ModelWindowService>();
    }

    /// <summary>Registers settings, capture, scheduling, diagnostics, and operational services.</summary>
    /// <param name="services">Service collection to populate.</param>
    private static void RegisterOperatorServices(IServiceCollection services)
    {
        services.TryAddSingleton<ISettingsService>(provider =>
            new SettingsService(provider.GetRequiredService<ISettingsRepository>()));

        services.TryAddSingleton<ICaptureService>(provider =>
        {
            string homeDirectory = DiscoveryRoot(provider);
            return new CaptureService(
                provider.GetRequiredService<ISettingsRepository>(),
                provider.GetRequiredService<IOperationalStore>(),
                provider.GetRequiredService<IServerStateRepository>(),
                provider.GetRequiredService<IHarnessFileSystem>(),
                () => homeDirectory,
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ICaptureFileSystem>(),
                provider.GetRequiredService<IDroidPluginCli>(),
                () => FactoryDirectory(homeDirectory));
        });

        services.TryAddSingleton<IJobSchedulerService>(provider => new JobSchedulerService(
            provider.GetRequiredService<IRelationalStoreReader>(),
            provider.GetRequiredService<IOperationalStore>(),
            provider.GetRequiredService<ICanonProjectionService>(),
            provider.GetRequiredService<ITranscriptIngestionService>(),
            provider.GetRequiredService<ISettingsRepository>(),
            provider.GetRequiredService<IServerStateRepository>(),
            provider.GetRequiredService<DashOptions>(),
            maintenance: provider.GetService<IStoreMaintenance>()));

        services.TryAddSingleton<IReportService>(provider => new ReportService(
            provider.GetRequiredService<IDashboardQueryService>(),
            provider.GetRequiredService<IProjectionStore>()));

        services.TryAddSingleton<IMenubarService>(provider =>
            new MenubarService(provider.GetRequiredService<IServerStateRepository>()));

        services.TryAddSingleton<IEngineLifecycleService>(provider => new EngineLifecycleService(
            provider.GetRequiredService<IServerStateRepository>(),
            provider.GetRequiredService<DashOptions>()));

        services.TryAddSingleton<IE2eSeederService>(provider => new E2eSeederService(
            provider.GetRequiredService<IRelationalStoreWriter>(),
            provider.GetRequiredService<IProjectionStore>(),
            provider.GetRequiredService<IOperationalStore>(),
            provider.GetRequiredService<ITranscriptIngestionService>(),
            provider.GetRequiredService<ICanonProjectionService>()));

        services.TryAddSingleton<IWebAssetService>(provider => new WebAssetService(
            provider.GetRequiredService<IWebAssetRepository>(),
            provider.GetRequiredService<DashOptions>()));
    }

    /// <summary>Registers the doctor, which reports on the built-in store's file only when that store is in use.</summary>
    /// <param name="services">Service collection to populate.</param>
    private static void RegisterDoctorService(IServiceCollection services) =>
        services.TryAddSingleton<IDoctorService>(provider => new DoctorService(
            provider.GetRequiredService<IRelationalStoreReader>(),
            provider.GetRequiredService<KyberDash.Core.Resilience.ICircuitBreaker>(),
            provider.GetService<IStoreMaintenance>()));

    private static string StateDirectory(IServiceProvider provider) =>
        ServerStateRepository.ResolveStateDirectory(provider.GetService<DashOptions>()?.StateDirectory);

    private static string DiscoveryRoot(IServiceProvider provider) =>
        ServerStateRepository.DiscoveryRoot(ServerStateRepository.ResolveHomeDirectory(), StateDirectory(provider));

    private static string FactoryDirectory(string homeDirectory) =>
        Environment.GetEnvironmentVariable("FACTORY_DIR") is { Length: > 0 } explicitDir
            ? explicitDir
            : Path.Combine(homeDirectory, ".factory");
}
