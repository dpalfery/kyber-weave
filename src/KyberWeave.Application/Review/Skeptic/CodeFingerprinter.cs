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
            path => found[path] = Convert.ToHexStringLower(SHA256.HashData(files.ReadAllBytes(Path.Combine(root, path)))));

        StringBuilder all = new();
        foreach ((string path, string hash) in found.OrderBy(one => one.Key, StringComparer.Ordinal))
            all.Append(hash).Append(' ').Append(path).Append('\n');
        return new CodeFingerprint(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(all.ToString()))), found);
    }
}
