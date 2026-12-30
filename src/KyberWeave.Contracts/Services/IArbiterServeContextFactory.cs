using KyberWeave.Arbiter.Hooks;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Configuration;

namespace KyberWeave.Contracts.Services;

/// <summary>Everything the Arbiter's MCP tools need to answer for one repository.</summary>
public interface IArbiterServeContext
{
    /// <summary>The repository the server answers for.</summary>
    string RepoRoot { get; }

    /// <summary>Decides dispatch events.</summary>
    IContextualHookDecisionEngine Engine { get; }

    /// <summary>Where diagnostics go.</summary>
    TextWriter Log { get; }

    /// <summary>Loads a repository's configuration.</summary>
    Func<string, KyberWeaveConfig> LoadConfig { get; }

    /// <summary>Whether the configured provider's key resolves.</summary>
    Func<KyberWeaveConfig, CancellationToken, Task<bool>> KeyResolvedAsync { get; }

    /// <summary>The provider in effect after user settings, or null to use the configuration's.</summary>
    Func<KyberWeaveConfig, ArbiterProviderConfig>? EffectiveProvider { get; }
}

/// <summary>Builds what one <c>serve</c> process answers with: the root it serves, the hook's own decision engine and the readiness checks.</summary>
public interface IArbiterServeContextFactory
{
    /// <summary>Resolves the root from the arguments, the environment and the working directory, and builds the context for it.</summary>
    /// <param name="args">The serve process's arguments, which may carry <c>--repo-root</c>.</param>
    /// <param name="log">Diagnostics sink: stderr in production, never stdout.</param>
    /// <returns>The context.</returns>
    /// <exception cref="ArgumentException">A <c>--repo-root</c> flag carries no path.</exception>
    /// <exception cref="InvalidOperationException">The resolved root is not a directory.</exception>
    IArbiterServeContext Create(IReadOnlyList<string> args, TextWriter log);
}
