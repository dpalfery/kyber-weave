using System.ComponentModel;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Arbiter.Credentials;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Arbiter;

namespace KyberWeave.Arbiter.Mcp;

/// <summary>Builds the serve context over the hook's own engine, the host configuration and the user's credential stores.</summary>
public sealed class ArbiterServeContextFactory(
    ArbiterRootResolver roots,
    IContextualHookDecisionEngine engine,
    IArbiterHostConfig hostConfig,
    IArbiterUserSettings userSettings,
    ICredentialStore credentials,
    IProcessEnvironment process) : IArbiterServeContextFactory
{
    /// <inheritdoc/>
    public IArbiterServeContext Create(IReadOnlyList<string> args, TextWriter log)
    {
        string repoRoot = roots.Resolve(
            args,
            process.CurrentDirectory,
            process.GetVariable(ArbiterRootResolver.EnvironmentVariable));
        return new ArbiterServeContext(
            repoRoot,
            engine,
            log,
            root => hostConfig.Load(root),
            KeyResolvedAsync,
            EffectiveProvider);
    }

    // Presence only: the key is read from the store or the environment and discarded here.
    // Status reports the answer, never the value.
    private ArbiterProviderConfig EffectiveProvider(KyberWeaveConfig config) =>
        userSettings.ApplyTo(config.Arbiter.Provider, process.HomeDirectory);

    private async Task<bool> KeyResolvedAsync(KyberWeaveConfig config, CancellationToken cancellationToken)
    {
        try
        {
            ArbiterUserProviderResolution effective =
                userSettings.Resolve(config.Arbiter.Provider, process.HomeDirectory);
            string? key = await ArbiterKeyResolver.ResolveAsync(
                effective.Provider.Endpoint, credentials, process.GetVariable, effective.OverrideEndpoint, cancellationToken).ConfigureAwait(false);
            return key is not null;
        }
        catch (Exception ex) when (FileFailure.Is(ex)
            || ex is YamlDotNet.Core.YamlException or InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }
}
