using System.Diagnostics.CodeAnalysis;
using KyberWeave.Application.Squad;
using KyberWeave.Application.Squad.Release;
using KyberWeave.Application.Update;
using KyberWeave.Cli.Commands.Squad;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Model;
using KyberWeave.Core.Squad.Release;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Data.Hooks;
using KyberWeave.Data.Host;
using KyberWeave.Data.Paths;
using KyberWeave.Data.Squad.Release;
using KyberWeave.Testing.Squad;

namespace KyberWeave.Tests.Fakes;

/// <summary>
/// Builds the concrete Squad collaborators over the physical adapters for the tests that name each collaborator they
/// replace. No product code calls it: the Squad commands take theirs from the container.
/// </summary>
internal static class SquadHostDefaults
{
    /// <summary>Resolves user paths from environment variables (HOME / USERPROFILE / APPDATA) or system folders.</summary>
    public static ISquadUserPaths ResolveUserPaths(
        ISquadUserPaths? userPaths = null,
        Func<string, string?>? environmentReader = null)
    {
        if (userPaths is not null) return userPaths;

        Func<string, string?> reader = environmentReader ?? Environment.GetEnvironmentVariable;
        string? home = reader("HOME");
        if (string.IsNullOrWhiteSpace(home)) home = reader("USERPROFILE");
        if (string.IsNullOrWhiteSpace(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        string? appData = reader("APPDATA");
        if (string.IsNullOrWhiteSpace(appData))
            appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        if (string.IsNullOrWhiteSpace(appData) && !string.IsNullOrWhiteSpace(home))
            appData = Path.Combine(home, ".config");

        return new CliSquadUserPaths(home ?? string.Empty, appData ?? string.Empty);
    }

    /// <summary>Creates a state store over the resolved user paths.</summary>
    public static SquadStateStore ResolveStateStore(
        ISquadUserPaths? userPaths = null,
        Func<string, string?>? environmentReader = null) =>
        new(
            userPaths ?? ResolveUserPaths(null, environmentReader),
            new PhysicalFileSystem(),
            SquadFileSystemPathSemantics.Instance,
            new PhysicalPathResolver(new PhysicalFileSystem()),
            new ProcessEnvironment(),
            new MutexLease());

    /// <summary>Creates the per-target global root resolver over the environment.</summary>
    public static ISquadGlobalRootResolver ResolveGlobalRoots(Func<string, string?>? environmentReader = null)
    {
        Func<string, string?> reader = environmentReader ?? Environment.GetEnvironmentVariable;
        string? home = reader("HOME");
        if (string.IsNullOrWhiteSpace(home)) home = reader("USERPROFILE");
        if (string.IsNullOrWhiteSpace(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        return new SquadGlobalRoots(reader, home ?? string.Empty, ReadFileTextOrNull);
    }

    /// <summary>Creates the registry over one instance of every shipped renderer.</summary>
    public static ISquadRenderer ResolveRenderer() => new SquadRendererRegistry(CreateRenderers(), RealSquadServices.RenderInputReader());

    /// <summary>Creates one instance of every shipped harness renderer.</summary>
    public static IReadOnlyList<ISquadRenderer> CreateRenderers() => SquadRendererSet.Create();

    /// <summary>Creates the platform link file system.</summary>
    public static ISquadLinkFileSystem ResolveLinkFileSystem(ISquadLinkFileSystem? customFileSystem = null) =>
        customFileSystem ?? (OperatingSystem.IsWindows()
            ? new WindowsSquadLinkFileSystem()
            : new UnixSquadLinkFileSystem());

    /// <summary>Creates a deployment transaction over the state store.</summary>
    public static SquadTransaction ResolveTransaction(
        SquadStateStore? stateStore = null,
        ISquadUserPaths? userPaths = null,
        ISquadTransactionObserver? observer = null,
        ISquadGlobalRootResolver? globalRoots = null) =>
        RealSquadDeployment.Transaction(stateStore ?? ResolveStateStore(userPaths), observer, globalRoots);

    /// <summary>
    /// Creates a lifecycle service over the physical adapters, replacing whichever collaborators are given.
    /// </summary>
    /// <remarks>
    /// The returned service is disposable: disposing it disposes a release source this method created. A
    /// caller-supplied <paramref name="releaseSource"/> stays the caller's to dispose.
    /// </remarks>
    // slopwatch-ignore: SW002 CA2000 suppressed because the internally created source transfers to the returned OwnedLifecycleService, which disposes it on Dispose; the analyzer cannot see the transfer through the intermediate CreateLifecycleService call
    [SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "The internally created source transfers to the returned OwnedLifecycleService, which disposes it on Dispose; the analyzer cannot see the transfer through the intermediate CreateLifecycleService call.")]
    public static OwnedLifecycleService CreateLifecycleService(
        ISquadUserPaths? userPaths = null,
        SquadStateStore? stateStore = null,
        ISquadReleaseSource? releaseSource = null,
        ISquadRenderer? renderer = null,
        ISquadTransactionObserver? observer = null,
        TimeProvider? timeProvider = null,
        ISquadGlobalRootResolver? globalRoots = null,
        Func<string, string?>? environmentReader = null)
    {
        SquadStateStore store = stateStore ?? ResolveStateStore(userPaths, environmentReader);
        ISquadReleaseSource source = releaseSource
                                     ?? CreateGitHubReleaseSource(environmentReader ?? Environment.GetEnvironmentVariable);
        SquadLifecycleService service = CreateLifecycleService(
            source,
            renderer ?? ResolveRenderer(),
            store,
            timeProvider,
            observer,
            globalRoots ?? ResolveGlobalRoots(environmentReader),
            presetStore: null,
            selectionStore: null,
            environmentReader);
        return new OwnedLifecycleService(service, releaseSource is null ? source : null);
    }

    /// <summary>Creates a lifecycle service from explicit collaborators over the physical adapters.</summary>
    public static SquadLifecycleService CreateLifecycleService(
        ISquadReleaseSource releaseSource,
        ISquadRenderer renderer,
        SquadStateStore stateStore,
        TimeProvider? timeProvider = null,
        ISquadTransactionObserver? observer = null,
        ISquadGlobalRootResolver? globalRoots = null,
        SquadModelPresetStore? presetStore = null,
        SquadModelPresetSelectionStore? selectionStore = null,
        Func<string, string?>? environmentReader = null,
        IFileSystemPathSemantics? pathSemantics = null) =>
        new(
            releaseSource,
            renderer,
            stateStore,
            presetStore ?? new SquadModelPresetStore(stateStore.UserPaths, new PhysicalFileSystem()),
            selectionStore ?? new SquadModelPresetSelectionStore(stateStore.UserPaths, new PhysicalFileSystem(), SquadFileSystemPathSemantics.Instance),
            RealSquadServices.SourceLoader(),
            RealSquadServices.PresetValidator(),
            RealSquadDeployment.Planner,
            RealSquadDeployment.TransactionFactory(stateStore, globalRoots),
            new SquadResponseGuidanceReader(new PhysicalFileSystem()),
            new FactoryHooksShadowing(new PhysicalFileSystem()),
            new SquadCanonicalProfileStore(stateStore.UserPaths, new PhysicalFileSystem()),
            new PhysicalSquadFileAccess(),
            pathSemantics ?? SquadFileSystemPathSemantics.Instance,
            timeProvider,
            observer,
            globalRoots,
            environmentReader);

    /// <summary>
    /// Creates an instance service over the physical adapters, installing from a local checkout when one is found.
    /// </summary>
    /// <remarks>Disposing the returned service disposes the release source this method created.</remarks>
    // slopwatch-ignore: SW002 CA2000 suppressed because the source created here transfers to the returned OwnedInstanceService, which disposes it on Dispose; the analyzer cannot see the transfer through the intermediate CreateLifecycleService call
    [SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "The source created here transfers to the returned OwnedInstanceService, which disposes it on Dispose; the analyzer cannot see the transfer through the intermediate CreateLifecycleService call.")]
    public static OwnedInstanceService CreateInstanceService(ISquadUserPaths? userPaths = null)
    {
        ISquadUserPaths resolvedPaths = userPaths ?? ResolveUserPaths();
        SquadStateStore stateStore = ResolveStateStore(resolvedPaths);
        string? local = new PhysicalSquadFileAccess().FindCheckoutSquadSourceRoot();
        ISquadReleaseSource releaseSource = local is not null
            ? SquadReleaseSources.LocalCheckout(local, RealSquadServices.CompanionSkills())
            : CreateGitHubReleaseSource(Environment.GetEnvironmentVariable);
        ISquadLifecycleService lifecycleService = CreateLifecycleService(resolvedPaths, stateStore, releaseSource);
        SquadInstanceService service = new(
            lifecycleService,
            new SquadModelPresetStore(resolvedPaths, new PhysicalFileSystem()),
            ResolveLinkFileSystem(),
            ResolveGlobalRoots(),
            RealSquadServices.InstanceLinkSync(),
            new PhysicalSquadFileAccess(),
            new PhysicalPathResolver(new PhysicalFileSystem()),
            new ProcessEnvironment(),
            stateStore);
        return new OwnedInstanceService(service, releaseSource);
    }

    private static ISquadReleaseSource CreateGitHubReleaseSource(Func<string, string?> readEnvironment)
    {
        PhysicalFileSystem files = new();
        return new GitHubSquadReleaseSource(
            new SocketSquadReleaseHttpHandlers().Create(),
            ReleaseOrigin.Resolve(readEnvironment).ApiRoot,
            files,
            new PhysicalPathResolver(files),
            new ProcessEnvironment(),
            new SystemIdGenerator());
    }

    private static string? ReadFileTextOrNull(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// A lifecycle service that owns the release source its factory created. <see cref="SquadLifecycleService"/>
    /// is not disposable and never disposes the source it holds, so the factory returns this wrapper instead:
    /// disposing it disposes the owned source. A caller-supplied source is passed as null and stays the
    /// caller's to dispose.
    /// </summary>
    internal sealed class OwnedLifecycleService(
        SquadLifecycleService inner,
        ISquadReleaseSource? ownedReleaseSource) : ISquadLifecycleService, IDisposable
    {
        private bool _disposed;

        /// <inheritdoc />
        public ISquadStateStore StateStore => inner.StateStore;

        /// <inheritdoc />
        public IReadOnlyList<SquadTarget> EffectiveInstallTargets(SquadInstallRequest request) =>
            inner.EffectiveInstallTargets(request);

        /// <inheritdoc />
        public Task<SquadLifecycleResult> InstallAsync(SquadInstallRequest request, CancellationToken cancellationToken = default) =>
            inner.InstallAsync(request, cancellationToken);

        /// <inheritdoc />
        public Task<SquadLifecycleResult> UpdateAsync(SquadUpdateRequest request, CancellationToken cancellationToken = default) =>
            inner.UpdateAsync(request, cancellationToken);

        /// <inheritdoc />
        public Task<SquadLifecycleResult> UninstallAsync(SquadUninstallRequest request, CancellationToken cancellationToken = default) =>
            inner.UninstallAsync(request, cancellationToken);

        /// <summary>Disposes the release source this factory created, if any.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ownedReleaseSource?.Dispose();
        }
    }

    /// <summary>
    /// An instance service that owns the release source its factory created, whether that source came from a
    /// local checkout or from GitHub. Disposing it disposes that source; <see cref="SquadLifecycleService"/>
    /// is not disposable and never disposes the source it holds.
    /// </summary>
    internal sealed class OwnedInstanceService(
        SquadInstanceService inner,
        ISquadReleaseSource ownedReleaseSource) : ISquadInstanceService, IDisposable
    {
        private bool _disposed;

        /// <inheritdoc />
        public Task<SquadInstanceEnsureResult> EnsureAsync(SquadTarget target, string presetName, CancellationToken cancellationToken = default) =>
            inner.EnsureAsync(target, presetName, cancellationToken);

        /// <inheritdoc />
        public Task RemoveAsync(SquadTarget target, string presetName, CancellationToken cancellationToken = default) =>
            inner.RemoveAsync(target, presetName, cancellationToken);

        /// <inheritdoc />
        public Task RefreshAllAsync(CancellationToken cancellationToken = default) =>
            inner.RefreshAllAsync(cancellationToken);

        /// <summary>Disposes the release source this factory created.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ownedReleaseSource.Dispose();
        }
    }

    /// <summary>The home and application-data directories taken from the environment.</summary>
    internal sealed class CliSquadUserPaths(string homeDirectory, string applicationDataDirectory) : ISquadUserPaths
    {
        public string ApplicationDataDirectory { get; } = applicationDataDirectory;

        public string HomeDirectory { get; } = homeDirectory;
    }
}
