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

    private async Task<ReviewChangedFile> ReadAsync(string text)
    {
        _services.Write("new.txt", text);
        _services.ScriptPatch(string.Empty, "new.txt");
        ReviewedChange change = await _services.Get<IReviewChangeReader>().ReadAsync(_services.Root, "origin/HEAD", TestContext.Current.CancellationToken);
        return Assert.Single(change.Files);
    }
}
