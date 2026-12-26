using KyberWeave.Arbiter.Hooks;
using KyberWeave.Core.Arbiter.Providers;

namespace KyberWeave.Tests.Arbiter;

/// <summary>Builds the engine for tests that send several of a plan's tasks out at once.</summary>
internal static class DispatchedTaskEngine
{
    /// <summary>A fresh engine over the host's state, asking <paramref name="provider"/> about a <see cref="DispatchedTaskPlan"/>.</summary>
    internal static ArbiterHookDecisionEngine Create(InMemoryArbiterHost host, IArbiterProvider provider) => host.Engine(
        providerFactory: _ => provider,
        gitFactsFactory: _ => new ArbiterEvaluatorFixtures.PassThroughGitFacts(),
        planReaderFactory: _ => new DispatchedTaskPlan(),
        homeDirectory: () => host.RepoRoot);
}
