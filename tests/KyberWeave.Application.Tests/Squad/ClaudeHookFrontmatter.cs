using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Tests.Fakes;
using Xunit;
using YamlDotNet.RepresentationModel;

namespace KyberWeave.Tests;

/// <summary>Assertions on the <c>hooks</c> frontmatter of rendered Claude files.</summary>
internal static class ClaudeHookFrontmatter
{
    /// <summary>Asserts that a Claude render at project scope without an active Arbiter wiring declares no hook.</summary>
    /// <param name="render">Renders the caller's source with a wiring.</param>
    /// <param name="mode">How the Arbiter is wired: <c>disabled</c>, or anything else for no wiring at all.</param>
    internal static async Task AssertNoneWhenNotRenderedAsync(
        Func<SquadArbiterWiring?, Task<SquadRenderResult>> render,
        string mode)
    {
        SquadArbiterWiring? wiring = mode switch
        {
            "disabled" => new SquadArbiterWiring(Enabled: false, HookTimeoutSeconds: 5),
            _ => null
        };

        AssertNone(await render(wiring), mode);
    }

    /// <summary>Asserts the render succeeded and none of its Markdown files declares a hook.</summary>
    /// <param name="result">The render to check.</param>
    /// <param name="mode">How the Arbiter was wired, named in a failure.</param>
    private static void AssertNone(SquadRenderResult result, string mode)
    {
        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.NotEmpty(result.Files);

        foreach (SquadDeploymentFile file in result.Files.Where(f => f.RelativePath.EndsWith(".md", StringComparison.Ordinal)))
        {
            Assert.False(
                SquadRenderedOutput.ReadFrontmatter(file).Children.ContainsKey(new YamlScalarNode("hooks")),
                $"File '{file.RelativePath}' must not carry hooks when Arbiter is {mode}.");
        }
    }
}
