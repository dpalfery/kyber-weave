using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Tests.Fakes;
using Xunit;
using YamlDotNet.RepresentationModel;

namespace KyberWeave.Tests;

/// <summary>Assertions on the <c>hooks</c> frontmatter of rendered Claude files.</summary>
internal static class ClaudeHookFrontmatter
{
    /// <summary>Asserts the render succeeded and none of its Markdown files declares a hook.</summary>
    /// <param name="result">The render to check.</param>
    /// <param name="mode">How the Arbiter was wired, named in a failure.</param>
    internal static void AssertNone(SquadRenderResult result, string mode)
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
