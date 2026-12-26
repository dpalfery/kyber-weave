using KyberWeave.Arbiter.Hooks;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;

namespace KyberWeave.Tests.Arbiter;

/// <summary>The project-scope configuration comes from a test's loader; every other answer is the wrapped one's.</summary>
/// <param name="loader">Loads the project configuration.</param>
/// <param name="real">The configuration of the host under test.</param>
internal sealed class DelegateHostConfig(Func<string, KyberWeaveConfig> loader, IArbiterHostConfig real) : IArbiterHostConfig
{
    public KyberWeaveConfig Load(string repoRoot, HookScope scope = HookScope.Project, string? homeDirectory = null) =>
        scope == HookScope.Project ? loader(repoRoot) : real.Load(repoRoot, scope, homeDirectory);

    public KyberWeaveConfig? LoadProject(string repoRoot) => real.LoadProject(repoRoot);

    public string ResolveHomeDirectory(string? homeDirectory) => real.ResolveHomeDirectory(homeDirectory);
}
