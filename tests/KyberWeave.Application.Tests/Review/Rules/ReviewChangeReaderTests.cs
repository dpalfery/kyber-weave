using KyberWeave.Contracts.Services;
using KyberWeave.Domain.Processes;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Rules;

/// <summary>A file git does not know yet is part of the change, and only text of a sensible size is read from it.</summary>
public sealed class ReviewChangeReaderTests : IDisposable
{
    private const int Most = 2 * 1024 * 1024;

    private readonly InMemoryReviewServices _services = new();

    public void Dispose() => _services.Dispose();

    [Theory]
    [InlineData("one\r\ntwo\n\n", 2)]
    [InlineData("", 0)]
    [InlineData("PNG\0one\ntwo", 0)]
    public async Task OnlyTextIsRead(string text, int lines)
    {
        ReviewChangedFile file = await ReadAsync(text);

        Assert.Equal(ReviewChangeKind.Added, file.Kind);
        Assert.Equal(Enumerable.Range(1, lines), file.AddedLines);
    }

    [Theory]
    [InlineData(Most, 1)]
    [InlineData(Most + 1, 0)]
    public async Task AFileOverTheLimitIsNamedButNotRead(int length, int lines) =>
        Assert.Equal(lines, (await ReadAsync(new string('a', length))).AddedLines.Count());

    [Fact]
    public async Task ABranchWithoutACommonCommitIsRefused()
    {
        _services.Processes.Script("git", new ProcessRunResult(0, string.Empty, false), "merge-base", "origin/HEAD", "HEAD");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _services.Get<IReviewChangeReader>().ReadAsync(_services.Root, "origin/HEAD", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(true, "new.cs,old.cs")]
    [InlineData(false, "new.cs")]
    public async Task ANewFileWhereAMovedOneStoodIsPartOfTheChange(bool isThere, string expected)
    {
        _services.Write("new.cs", "class A;\nclass B;\n");
        if (isThere)
            _services.Write("old.cs", "class C;\n");
        _services.ScriptPatch("diff --git a/old.cs b/new.cs\nsimilarity index 90%\nrename from old.cs\nrename to new.cs\n--- a/old.cs\n+++ b/new.cs\n@@ -1,0 +2 @@\n+class B;\n", "old.cs");

        ReviewedChange change = await _services.Get<IReviewChangeReader>().ReadAsync(_services.Root, "origin/HEAD", TestContext.Current.CancellationToken);

        Assert.Equal(expected.Split(','), change.Files.Select(file => file.Path));
    }

    /// <summary>A link can lead out of the repository, so a changed one is named and nothing behind it is read.</summary>
    [Fact]
    public async Task AChangedLinkIsNamedWithoutLines()
    {
        _services.Files.CreateFileLink(Path.Combine(_services.Root, "link.cs"), "/etc/hosts");
        _services.ScriptPatch("diff --git a/link.cs b/link.cs\nindex 1..2 120000\n--- a/link.cs\n+++ b/link.cs\n@@ -1 +1 @@\n-a.cs\n+/etc/hosts\n", []);

        ReviewedChange change = await _services.Get<IReviewChangeReader>().ReadAsync(_services.Root, "origin/HEAD", TestContext.Current.CancellationToken);

        ReviewChangedFile link = Assert.Single(change.Files);
        Assert.Equal("link.cs", link.Path);
        Assert.Empty(link.Hunks);
    }

    private async Task<ReviewChangedFile> ReadAsync(string text)
    {
        _services.Write("new.txt", text);
        _services.ScriptPatch(string.Empty, "new.txt");
        ReviewedChange change = await _services.Get<IReviewChangeReader>().ReadAsync(_services.Root, "origin/HEAD", TestContext.Current.CancellationToken);
        return Assert.Single(change.Files);
    }
}
