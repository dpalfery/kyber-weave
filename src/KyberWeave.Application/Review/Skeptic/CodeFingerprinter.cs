using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Fingerprints the files of a repository, so that a test result can name the code it is about.</summary>
/// <param name="lister">Lists the files git does not ignore.</param>
/// <param name="files">Reads them.</param>
/// <remarks>
/// A commit id would not do: most reviews are of changes nobody committed yet, and committing them must not make the
/// proof worthless.
/// </remarks>
public sealed class CodeFingerprinter(IRepositoryFileLister lister, IFileSystem files) : ICodeFingerprinter
{
    // A review writes these itself, and no test reads them.
    private static readonly string[] WrittenByReview = [ReviewRuleSet.GeneratedFile, UserStatePaths.AnalysisCacheRelativeDirectory + "/"];

    private const string Unreadable = "unreadable";

    /// <inheritdoc />
    public async Task<CodeFingerprint> ReadAsync(string root, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        IReadOnlyList<string> listed = await lister.ListAsync(root, cancellationToken).ConfigureAwait(false);

        ConcurrentDictionary<string, string> found = new(StringComparer.Ordinal);
        ParallelOptions options = new() { CancellationToken = cancellationToken };
        _ = Parallel.ForEach(
            listed.Where(path => !WrittenByReview.Any(written => path.StartsWith(written, StringComparison.Ordinal))),
            options,
            path => found[path] = HashOf(Path.Combine(root, path)));

        // A file name can hold a line break, and never a zero.
        StringBuilder all = new();
        foreach ((string path, string hash) in found.OrderBy(one => one.Key, StringComparer.Ordinal))
            all.Append(hash).Append(' ').Append(path).Append('\0');
        return new CodeFingerprint(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(all.ToString()))), found);
    }

    private string HashOf(string path)
    {
        try
        {
            using Stream content = files.OpenRead(path);
            return Convert.ToHexStringLower(SHA256.HashData(content));
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            // The tests run as the same user, so they cannot read it either.
            return Unreadable;
        }
    }
}
