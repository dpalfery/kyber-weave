using KyberWeave.Application.Squad.Packaging;
using KyberWeave.Application.Squad.Release;
using KyberWeave.Application.Update;
using KyberWeave.Contracts.Host;
using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.FileSystem;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Model;
using KyberWeave.Core.Squad.Packaging;
using KyberWeave.Core.Squad.Parsing;
using KyberWeave.Core.Squad.Release;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Data.Host;
using KyberWeave.Data.Squad.Release;
using KyberWeave.Domain.CopilotPrompt;
using KyberWeave.Domain.Update;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace KyberWeave.Application.Squad;

/// <summary>Registers the Squad use cases.</summary>
public static class SquadServiceCollectionExtensions
{
    /// <summary>Registers the Squad lifecycle and instance services over the Squad ports.</summary>
    /// <param name="services">The collection to populate.</param>
    /// <returns>The same collection, for chaining.</returns>
    /// <remarks>
    /// The host registers <see cref="ISquadRenderer"/>: which renderers exist is the host's choice. Where a release
    /// comes from defaults to the GitHub release origin, and to a local checkout for the instance service.
    /// The host registers a <c>Func&lt;SelfUpdateHost&gt;</c>, <see cref="IArbiterHookRefresherFactory"/> and <see cref="IArbiterRefreshTargets"/>
    /// for <see cref="ISelfUpdateService"/>. Every registration uses <c>TryAdd</c>, so a host or test that registers its own implementation first keeps it.
    /// </remarks>
    public static IServiceCollection AddWeaveSquadApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        RegisterReleaseServices(services);
        RegisterStateServices(services);
        RegisterPackagingServices(services);
        RegisterInstanceServices(services);
        RegisterSourceServices(services);
        RegisterDeploymentServices(services);

        return services;
    }

    private static void RegisterReleaseServices(IServiceCollection services)
    {
        services.TryAddSingleton<ISquadReleaseSource>(sp => new GitHubSquadReleaseSource(
            sp.GetRequiredService<ISquadReleaseHttpHandlers>().Create(),
            ReleaseOrigin.Resolve(sp.GetRequiredService<IProcessEnvironment>().GetVariable).ApiRoot,
            sp.GetRequiredService<IWritableFileSystem>(),
            sp.GetRequiredService<IPathResolver>(),
            sp.GetRequiredService<IProcessEnvironment>(),
            sp.GetRequiredService<IIdGenerator>()));
        services.TryAddSingleton<ISquadInstanceReleaseSource>(sp => new InstanceReleaseSource(
            FindLocalProductSquadRoot(sp.GetRequiredService<ISquadFileAccess>()) is { } local
                ? new LocalCheckoutSquadReleaseSource(local, sp.GetRequiredService<ISquadCompanionSkills>())
                : sp.GetRequiredService<ISquadReleaseSource>()));
    }

    private static void RegisterStateServices(IServiceCollection services)
    {
        services.TryAddSingleton<ISquadStateStore>(sp => new SquadStateStore(
            sp.GetRequiredService<ISquadUserPaths>(),
            sp.GetRequiredService<IWritableFileSystem>(),
            sp.GetRequiredService<IFileSystemPathSemantics>(),
            sp.GetRequiredService<IPathResolver>(),
            sp.GetRequiredService<IProcessEnvironment>(),
            sp.GetRequiredService<ILease>()));
        services.TryAddSingleton<ISquadStateMigration>(sp => new SquadStateMigration(
            sp.GetRequiredService<ISquadStateStore>(),
            sp.GetRequiredService<ISquadUserPaths>(),
            sp.GetRequiredService<IWritableFileSystem>(),
            sp.GetRequiredService<IFileSystemPathSemantics>(),
            sp.GetRequiredService<ILease>(),
            sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<ISquadModelPresetSelectionStore>(sp => new SquadModelPresetSelectionStore(
            sp.GetRequiredService<ISquadUserPaths>(),
            sp.GetRequiredService<IWritableFileSystem>(),
            sp.GetRequiredService<IFileSystemPathSemantics>()));
    }

    private static void RegisterPackagingServices(IServiceCollection services)
    {
        services.TryAddSingleton<ISquadPackService, SquadPackService>();
        services.TryAddSingleton<ISquadArchiveWriter>(sp => new SquadPacker(
            sp.GetRequiredService<IWritableFileSystem>(),
            sp.GetRequiredService<ISquadCompanionSkills>()));
        services.TryAddSingleton<IArbiterRefreshTargets, CliArbiterRefreshTargets>();
        services.TryAddSingleton<IArbiterHookRefresherFactory, ArbiterHookRefresherFactory>();
        services.TryAddSingleton<IEmbeddedResources>(_ => new AssemblyEmbeddedResources(typeof(CopilotPromptFile).Assembly));
        services.TryAddSingleton<CopilotPromptRefresher>(sp => new CopilotPromptRefresher(
            sp.GetRequiredService<IWritableFileSystem>(),
            sp.GetRequiredService<IEmbeddedResources>()));
        services.TryAddSingleton<ISelfUpdateService>(sp => new SelfUpdateService(
            sp.GetRequiredService<Func<SelfUpdateHost>>(),
            sp.GetRequiredService<IProcessEnvironment>(),
            sp.GetRequiredService<IWritableFileSystem>(),
            sp.GetRequiredService<IPathResolver>(),
            sp.GetRequiredService<ISelfUpdateSystem>(),
            sp.GetRequiredService<IArbiterHookRefresherFactory>(),
            sp.GetRequiredService<IArbiterRefreshTargets>(),
            sp.GetRequiredService<CopilotPromptRefresher>(),
            sp.GetService<HttpMessageHandler>()));
        services.TryAddSingleton<ISquadLifecycleService>(sp => CreateLifecycle(sp, sp.GetRequiredService<ISquadReleaseSource>()));
    }

    private static void RegisterInstanceServices(IServiceCollection services)
    {
        services.TryAddSingleton<ISquadInstanceService>(sp => new SquadInstanceService(
            CreateLifecycle(sp, sp.GetService<ISquadInstanceReleaseSource>() ?? sp.GetRequiredService<ISquadReleaseSource>()),
            sp.GetRequiredService<ISquadModelPresetStore>(),
            sp.GetRequiredService<ISquadLinkFileSystem>(),
            sp.GetRequiredService<ISquadGlobalRootResolver>(),
            sp.GetRequiredService<ISquadInstanceLinkSync>(),
            sp.GetRequiredService<ISquadFileAccess>(),
            sp.GetRequiredService<IPathResolver>(),
            sp.GetRequiredService<IProcessEnvironment>(),
            sp.GetRequiredService<ISquadStateStore>()));
        services.TryAddSingleton<ISquadGlobalRootResolver>(sp => EnvironmentSquadGlobalRoots.Create(
            sp.GetRequiredService<IProcessEnvironment>(),
            sp.GetRequiredService<ISquadFileAccess>()));
        services.TryAddSingleton<ISquadModelPresetStore>(sp => new SquadModelPresetStore(sp.GetRequiredService<ISquadUserPaths>(), sp.GetRequiredService<IWritableFileSystem>()));
        services.TryAddSingleton<ISquadInstanceLinkSync>(sp => new SquadInstanceLinkSync(
            sp.GetRequiredService<IWritableFileSystem>(),
            sp.GetRequiredService<IPathResolver>(),
            sp.GetRequiredService<ILease>(),
            sp.GetRequiredService<IProcessEnvironment>()));
    }

    private static void RegisterSourceServices(IServiceCollection services)
    {
        services.TryAddSingleton<ISquadSourceLoader>(sp => new SquadSourceLoader(
            sp.GetRequiredService<IFileSystem>(),
            sp.GetRequiredService<IPathResolver>(),
            sp.GetRequiredService<IProcessEnvironment>()));
        services.TryAddSingleton<ICopilotMcpServerProbe>(sp => new CopilotMcpServerProbe(sp.GetRequiredService<IFileSystem>()));
        services.TryAddSingleton<ISquadOperatorChannelOverlayFile>(sp => new SquadOperatorChannelOverlayFile(sp.GetRequiredService<IFileSystem>()));
        services.TryAddSingleton<ISquadWorkerBaselineFile>(sp => new SquadWorkerBaselineFile(
            sp.GetRequiredService<IFileSystem>(),
            sp.GetRequiredService<IPathResolver>(),
            sp.GetRequiredService<IProcessEnvironment>()));
        services.TryAddSingleton<ISquadRenderInputReader>(sp => new FileSquadRenderInputReader(
            sp.GetRequiredService<ISquadSourceLoader>(),
            sp.GetRequiredService<ICopilotMcpServerProbe>(),
            sp.GetRequiredService<ISquadOperatorChannelOverlayFile>(),
            sp.GetRequiredService<ISquadWorkerBaselineFile>(),
            sp.GetRequiredService<IFileSystem>(),
            sp.GetRequiredService<IProcessEnvironment>()));
    }

    private static void RegisterDeploymentServices(IServiceCollection services)
    {
        services.TryAddSingleton<ISquadModelPresetValidator>(sp => new SquadModelPresetValidator(sp.GetRequiredService<IFileSystem>()));
        services.TryAddSingleton<ISquadDeploymentPlanner>(sp => new SquadDeploymentPlanner(
            sp.GetRequiredService<IFileSystem>(),
            sp.GetRequiredService<IFileSystemPathSemantics>(),
            sp.GetRequiredService<IPathResolver>()));
        services.TryAddSingleton<ISquadTransactionFactory>(sp => new SquadTransactionFactory(
            sp.GetRequiredService<ISquadStateStore>(),
            sp.GetRequiredService<IWritableFileSystem>(),
            sp.GetRequiredService<IFileSystemPathSemantics>(),
            sp.GetRequiredService<ILease>(),
            sp.GetRequiredService<IIdGenerator>(),
            sp.GetRequiredService<ISquadGlobalRootResolver>()));
        services.TryAddSingleton<ISquadResponseGuidanceStore>(sp => new SquadResponseGuidanceReader(
            sp.GetRequiredService<IFileSystem>(),
            sp.GetRequiredService<IWritableFileSystem>(),
            sp.GetRequiredService<IFileSystemPathSemantics>(),
            sp.GetRequiredService<IIdGenerator>()));
        services.TryAddSingleton<ISquadSkillShadowing>(sp => new SquadSkillShadowing(
            sp.GetRequiredService<IFileSystem>(),
            sp.GetRequiredService<IPathResolver>(),
            sp.GetRequiredService<IProcessEnvironment>()));
        services.TryAddSingleton<ISquadHookJsonFile>(sp => new SquadHookJsonFile(
            sp.GetRequiredService<IWritableFileSystem>(),
            sp.GetRequiredService<IProcessEnvironment>()));
        services.TryAddSingleton<ISquadTargetResolver>(sp => new SquadTargetResolver(
            sp.GetRequiredService<IFileSystem>(),
            sp.GetRequiredService<IPathResolver>(),
            sp.GetRequiredService<IProcessEnvironment>()));
    }

    private static string? FindLocalProductSquadRoot(ISquadFileAccess files)
    {
        try
        {
            return files.FindCheckoutSquadSourceRoot();
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            return null;
        }
    }

    /// <summary>The instance service's release source: a local checkout when one is found, otherwise the download.</summary>
    private sealed class InstanceReleaseSource(ISquadReleaseSource inner) : ISquadInstanceReleaseSource
    {
        public Task<SquadReleaseResult> DownloadAndExtractAsync(SquadReleaseRequest request, CancellationToken cancellationToken) =>
            inner.DownloadAndExtractAsync(request, cancellationToken);

        public void Dispose() => inner.Dispose();
    }

    internal static SquadLifecycleService CreateLifecycle(IServiceProvider sp, ISquadReleaseSource releaseSource) =>
        new(
            releaseSource,
            sp.GetRequiredService<ISquadRenderer>(),
            sp.GetRequiredService<ISquadStateStore>(),
            sp.GetRequiredService<ISquadModelPresetStore>(),
            sp.GetRequiredService<ISquadModelPresetSelectionStore>(),
            sp.GetRequiredService<ISquadSourceLoader>(),
            sp.GetRequiredService<ISquadModelPresetValidator>(),
            sp.GetRequiredService<ISquadDeploymentPlanner>(),
            sp.GetRequiredService<ISquadTransactionFactory>(),
            sp.GetRequiredService<ISquadResponseGuidanceStore>(),
            sp.GetRequiredService<ISquadFactoryHooksShadowing>(),
            sp.GetRequiredService<ISquadCanonicalProfileStore>(),
            sp.GetRequiredService<ISquadFileAccess>(),
            sp.GetRequiredService<IFileSystemPathSemantics>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<ISquadTransactionObserver>(),
            sp.GetRequiredService<ISquadGlobalRootResolver>(),
            sp.GetRequiredService<IProcessEnvironment>().GetVariable,
            sp.GetRequiredService<IProcessRunner>().FindOnPath);
}

/// <summary>Resolves each target's global root from the process environment.</summary>
internal static class EnvironmentSquadGlobalRoots
{
    /// <summary>Builds the resolver over the environment and the file probes.</summary>
    /// <param name="environment">The process environment.</param>
    /// <param name="files">Reads the one config file a global root can be set in.</param>
    /// <returns>The resolver.</returns>
    public static ISquadGlobalRootResolver Create(IProcessEnvironment environment, ISquadFileAccess files)
    {
        string? home = environment.GetVariable("HOME");
        if (string.IsNullOrWhiteSpace(home)) home = environment.GetVariable("USERPROFILE");
        if (string.IsNullOrWhiteSpace(home)) home = environment.HomeDirectory;
        if (string.IsNullOrWhiteSpace(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        return new SquadGlobalRoots(
            environment.GetVariable,
            home ?? string.Empty,
            path =>
            {
                try
                {
                    return files.FileExists(path) ? files.ReadAllText(path) : null;
                }
                catch (Exception ex) when (FileFailure.Is(ex))
                {
                    return null;
                }
            });
    }
}
