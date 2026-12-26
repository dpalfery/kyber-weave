using System.Text;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Tests.Fixtures;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>What every harness that loads the Arbiter as an owned TypeScript file owes, whatever that harness's plugin API is.</summary>
public abstract class ArbiterShimRenderingTestBase : ArbiterRenderingTestBase
{
    /// <summary>The hook timeout every rendered wiring carries.</summary>
    private protected const int HookTimeoutSeconds = 30;

    /// <summary>Where the harness loads the shim from, relative to its root.</summary>
    private protected string ShimPath { get; }

    private protected ArbiterShimRenderingTestBase(ISquadRenderer renderer, SquadTarget target, string shimPath)
        : base(renderer, target) => ShimPath = shimPath;

    /// <summary>With the Arbiter off, the shim is the only file the wiring adds.</summary>
    [Fact]
    public async Task RenderAsync_DisabledArbiter_RendersTheDispatchShimAndNothingElse()
    {
        // Prompt insertion runs with the Arbiter off, so the plugin shim that calls the hook is installed. Every
        // other file is byte for byte as before.
        SquadRenderResult omitted = await RenderAsync(null, SquadDeploymentScope.Project);
        SquadRenderResult disabled = await RenderAsync(
            new SquadArbiterWiring(Enabled: false, HookTimeoutSeconds: HookTimeoutSeconds),
            SquadDeploymentScope.Project);

        SquadDeploymentFile shim = Assert.Single(
            disabled.Files,
            file => file.RelativePath.EndsWith("kyber-arbiter.ts", StringComparison.Ordinal));
        string shimText = Encoding.UTF8.GetString(shim.Content.Span);
        Assert.Contains("kyber-weave-arbiter", shimText, StringComparison.Ordinal);
        Assert.Contains("\"hook\"", shimText, StringComparison.Ordinal);
        Assert.Equal(
            omitted.Files.Select(f => (f.Target, f.RelativePath)).Order().ToList(),
            disabled.Files
                .Where(file => file.RelativePath != shim.RelativePath)
                .Select(f => (f.Target, f.RelativePath))
                .Order()
                .ToList());
        foreach (SquadDeploymentFile file in disabled.Files.Where(file => file.RelativePath != shim.RelativePath))
        {
            SquadDeploymentFile expected = Assert.Single(
                omitted.Files,
                candidate => candidate.Target == file.Target && candidate.RelativePath == file.RelativePath);
            Assert.True(
                expected.Content.Span.SequenceEqual(file.Content.Span),
                $"Rendered bytes differ for {file.Target}/{file.RelativePath} when the Arbiter wiring is disabled.");
        }
    }

    /// <summary>The shim rendered at project scope with the Arbiter on.</summary>
    private protected async Task<string> ShimContentAsync()
    {
        SquadRenderResult result = await RenderAsync(
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: HookTimeoutSeconds),
            SquadDeploymentScope.Project);
        SquadDeploymentFile shim = Assert.Single(result.Files, f => f.RelativePath == ShimPath);
        return Encoding.UTF8.GetString(shim.Content.Span);
    }
}
