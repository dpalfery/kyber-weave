using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Testing.Squad;
using KyberWeave.Tests.Fixtures;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// What every harness whose hook file belongs to the user owes: the render returns the hook as an owned block, never as a
/// whole file that would replace the user's, and changes no other rendered file.
/// </summary>
public abstract class ArbiterBlockRenderingTestBase : ArbiterRenderingTestBase
{
    private const int HookTimeoutSeconds = 30;

    private readonly string _token;
    private readonly string _blockPath;

    private protected ArbiterBlockRenderingTestBase(
        ISquadRenderer renderer,
        SquadTarget target,
        string token,
        string blockPath)
        : base(renderer, target)
    {
        _token = token;
        _blockPath = blockPath;
    }

    /// <summary>The hook file is not among the rendered files, so an install never overwrites the user's own.</summary>
    [Fact]
    public async Task RenderAsync_EnabledAtProjectScope_EmitsNoWholeFile()
    {
        SquadRenderResult result = await RenderAsync(
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: HookTimeoutSeconds),
            SquadDeploymentScope.Project);

        ArbiterRenderAssertions.HookIsABlockAndNotAFile(result, _blockPath);
    }

    /// <summary>Turning the Arbiter on adds the model targets table and leaves every other file as it was.</summary>
    [Fact]
    public async Task RenderAsync_EnabledArbiter_LeavesFilesByteForByte()
    {
        SquadRenderResult omitted = await RenderAsync(null, SquadDeploymentScope.Project);
        SquadRenderResult enabled = await RenderAsync(
            new SquadArbiterWiring(Enabled: true, HookTimeoutSeconds: HookTimeoutSeconds),
            SquadDeploymentScope.Project);

        // The Arbiter adds exactly one file: its model targets table.
        ArbiterRenderAssertions.OnlyFileAdded(omitted, enabled, _token, $"artifacts/arbiter/model-targets.{_token}.json");
    }
}
