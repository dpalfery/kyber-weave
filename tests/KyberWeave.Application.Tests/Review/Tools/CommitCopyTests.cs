using KyberWeave.Application.Review.Tools;
using KyberWeave.Domain.Processes;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Tools;

/// <summary>The copy of a commit holds the same kinds of files as the copy of the changed code, or a tool would report the difference as new.</summary>
public sealed class CommitCopyTests : IDisposable
{
    private readonly InMemoryReviewServices _services = new();

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task LinksAreLeftOutAndWhatTheyLeadToStays()
    {
        string folder = Path.Combine(_services.Root, "before");
        _services.Write("outside/Kept.cs", "class Kept;");
        string outside = Path.Combine(_services.Root, "outside");
        _services.Processes
            .Script("git", new ProcessRunResult(0, "/repo/.git\n", false), "rev-parse", "--absolute-git-dir")
            .Script("git", new ProcessRunResult(0, string.Empty, false), "read-tree", "base123:./")
            .Script(
                "git",
                _ =>
                {
                    _services.Files.CreateDirectory(Path.Combine(folder, "src"));
                    _services.Files.WriteAllText(Path.Combine(folder, "src", "A.cs"), "class A;");
                    _services.Files.CreateFileLink(Path.Combine(folder, "src", "Link.cs"), Path.Combine(outside, "Kept.cs"));
                    _services.Files.CreateDirectoryLink(Path.Combine(folder, "linked"), outside);
                    return new ProcessRunResult(0, string.Empty, false);
                },
                "checkout-index",
                "--all",
                "--quiet");

        Assert.Null(await _services.Get<CommitCopy>().MakeAsync(_services.Root, "base123", folder, TestContext.Current.CancellationToken));

        Assert.Equal(["src"], _services.Files.EnumerateEntries(folder).Select(entry => Path.GetFileName(entry.Path)));
        Assert.Equal(["A.cs"], _services.Files.EnumerateEntries(Path.Combine(folder, "src")).Select(entry => Path.GetFileName(entry.Path)));
        Assert.True(_services.Files.FileExists(Path.Combine(outside, "Kept.cs")));
    }
}
