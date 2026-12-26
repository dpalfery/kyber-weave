using KyberWeave.Arbiter.Hooks;
using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Arbiter.Facts;
using Microsoft.Extensions.DependencyInjection;

namespace KyberWeave.Tests.Arbiter;

/// <summary>Builds the hook's git facts from whichever container a test host composed its ports in.</summary>
internal static class HookGitFactsComposition
{
    /// <summary>The git facts for <paramref name="workingDirectory"/> over the ports registered in <paramref name="services"/>.</summary>
    internal static HookGitFacts HookGitFacts(
        this IServiceProvider services,
        string workingDirectory,
        string? homeDirectory = null,
        string? arbiterDirectory = null) =>
        new(
            services.GetRequiredService<IGitRepositoryFacts>(),
            services.GetRequiredService<IPlanFileResolver>(),
            services.GetRequiredService<IHookSnapshotStore>(),
            services.GetRequiredService<IHookFileWindowReader>(),
            services.GetRequiredService<IRunCheckout>(),
            services.GetRequiredService<IRunStateStore>(),
            services.GetRequiredService<IProcessEnvironment>(),
            services.GetRequiredService<IPathResolver>(),
            services.GetRequiredService<TimeProvider>(),
            workingDirectory,
            homeDirectory,
            arbiterDirectory);
}
