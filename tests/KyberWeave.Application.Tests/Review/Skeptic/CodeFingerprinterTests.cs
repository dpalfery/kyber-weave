using KyberWeave.Contracts.Services;
using KyberWeave.Domain.Review.Skeptic;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Skeptic;

/// <summary>Another code has another fingerprint, whatever its files are called.</summary>
public sealed class CodeFingerprinterTests : IDisposable
{
    private readonly InMemoryReviewServices _services = new();

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task ALineBreakInANameDoesNotMakeTwoFilesLookLikeOne()
    {
        _services.Write("a", "one");
        _services.Write("b", "two");
        CodeFingerprint two = await ReadAsync();

        _services.Files.DeleteFile(Path.Combine(_services.Root, "a"));
        _services.Files.DeleteFile(Path.Combine(_services.Root, "b"));
        _services.Write($"a\n{two.Files["b"]} b", "one");

        Assert.NotEqual(two.Id, (await ReadAsync()).Id);
    }

    [Fact]
    public async Task AFileThatCannotBeReadIsPartOfTheFingerprint()
    {
        _services.Write("a", "one");
        CodeFingerprint readable = await ReadAsync();
        _services.Files.FailWhen(operation => operation.Path?.EndsWith($"{Path.DirectorySeparatorChar}a", StringComparison.Ordinal) == true && operation.Name == "OpenRead", new UnauthorizedAccessException());

        CodeFingerprint closed = await ReadAsync();

        Assert.NotEqual(readable.Id, closed.Id);
        Assert.True(closed.Files.ContainsKey("a"));
    }

    private Task<CodeFingerprint> ReadAsync()
    {
        _services.ScriptPatch(string.Empty);
        return _services.Get<ICodeFingerprinter>().ReadAsync(_services.Root, TestContext.Current.CancellationToken);
    }
}
