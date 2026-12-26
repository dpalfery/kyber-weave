using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.Fixtures;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>Renders the Arbiter fixture for one harness, so each harness's suite states only what that harness renders.</summary>
public abstract class ArbiterRenderingTestBase : IDisposable
{
    private readonly ISquadRenderer _renderer;
    private readonly SquadTarget _target;

    private protected ArbiterRenderingTestBase(ISquadRenderer renderer, SquadTarget target)
    {
        _renderer = renderer;
        _target = target;
        Fixture = ArbiterSquadFixture.CreateInMemory(new InMemoryFileSystem());
    }

    private protected ArbiterSquadFixture Fixture { get; }

    /// <inheritdoc/>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases the fixture.</summary>
    /// <param name="disposing">Whether the call comes from <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            Fixture.Dispose();
        }
    }

    private protected async Task<SquadRenderResult> RenderAsync(SquadArbiterWiring? arbiter, SquadDeploymentScope scope)
    {
        SquadRendererRegistry registry = Fixture.Registry([_renderer]);
        SquadRenderResult result = await registry.RenderAsync(new SquadRenderRequest(
            SourceDirectory: Fixture.Path,
            Targets: [_target],
            Scope: scope,
            Arbiter: arbiter).Prepared(Fixture));
        Assert.True(result.Success, string.Join("; ", result.Errors));
        return result;
    }
}
