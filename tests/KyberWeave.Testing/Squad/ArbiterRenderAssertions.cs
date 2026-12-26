using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Rendering;
using Xunit;

namespace KyberWeave.Testing.Squad;

/// <summary>Assertions on what turning the Arbiter on adds to a harness whose hook file belongs to the user.</summary>
internal static class ArbiterRenderAssertions
{
    /// <summary>Asserts the render returns the hook as an owned block and not also as a whole file at <paramref name="blockPath"/>.</summary>
    internal static void HookIsABlockAndNotAFile(SquadRenderResult result, string blockPath)
    {
        Assert.NotNull(result.Blocks);
        Assert.NotEmpty(result.Blocks);
        Assert.DoesNotContain(result.Files, f => f.RelativePath == blockPath);
    }

    /// <summary>Asserts <paramref name="enabled"/> holds the files of <paramref name="omitted"/> byte for byte, plus <paramref name="addedPath"/>.</summary>
    /// <param name="omitted">The render without Arbiter wiring.</param>
    /// <param name="enabled">The render with the Arbiter on.</param>
    /// <param name="target">The harness token the added file is recorded under.</param>
    /// <param name="addedPath">The one file the Arbiter adds.</param>
    internal static void OnlyFileAdded(SquadRenderResult omitted, SquadRenderResult enabled, string target, string addedPath)
    {
        Assert.Equal(
            omitted.Files.Select(f => (f.Target, f.RelativePath)).Append((target, addedPath)).Order().ToList(),
            enabled.Files.Select(f => (f.Target, f.RelativePath)).Order().ToList());
        foreach ((SquadDeploymentFile expected, SquadDeploymentFile actual) in omitted.Files
            .OrderBy(f => f.Target, StringComparer.Ordinal)
            .ThenBy(f => f.RelativePath, StringComparer.Ordinal)
            .Zip(enabled.Files.Where(f => f.RelativePath != addedPath)
                .OrderBy(f => f.Target, StringComparer.Ordinal)
                .ThenBy(f => f.RelativePath, StringComparer.Ordinal)))
        {
            Assert.True(
                expected.Content.Span.SequenceEqual(actual.Content.Span),
                $"Rendered bytes differ for {actual.Target}/{actual.RelativePath} when the Arbiter block is added.");
        }
    }
}
