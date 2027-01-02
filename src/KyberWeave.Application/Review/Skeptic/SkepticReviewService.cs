using KyberWeave.Application.Review.Rules;
using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Runs a review in steps, so that whoever starts the workers decides nothing.</summary>
/// <param name="starter">Prepares a review.</param>
/// <param name="steps">Goes on with one.</param>
/// <param name="folder">Finds the review that a folder belongs to.</param>
/// <param name="fingerprints">Says whether the code is still the same.</param>
/// <param name="lister">Lists the repository's files.</param>
/// <param name="files">Probes the repository path.</param>
/// <param name="paths">Resolves the path the caller spelled.</param>
/// <param name="environment">Names the working directory a relative path resolves against.</param>
public sealed class SkepticReviewService(
    SkepticStarter starter,
    SkepticSteps steps,
    SkepticWorkFolder folder,
    ICodeFingerprinter fingerprints,
    IRepositoryFileLister lister,
    IFileSystem files,
    IPathResolver paths,
    IProcessEnvironment environment) : ISkepticReviewService
{
    /// <inheritdoc />
    public async Task<ReviewCommandResult> StartAsync(SkepticStartRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ReviewRequestRoot.TryResolve(request.Review.Path, files, paths, environment, out string root, out ReviewCommandResult? refused)
            ? await starter.StartAsync(root, request, cancellationToken).ConfigureAwait(false)
            : refused;
    }

    /// <inheritdoc />
    public async Task<ReviewCommandResult> NextAsync(string work, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(work);
        if (!ReviewRequestRoot.TryResolve(work, files, paths, environment, out string full, out ReviewCommandResult? refused))
            return refused;
        if (folder.Load(full) is not { } state)
            return SkepticStarter.Blocked($"'{full}' is not the folder of a review that was started on this machine, or its saved state is damaged. Start the review again.");

        // What the workers read and what the report says must be the same code.
        CodeFingerprint now = await fingerprints.ReadAsync(state.Root, cancellationToken).ConfigureAwait(false);
        if (state.Stage != SkepticStage.Done && now.Id != state.Code)
            return SkepticStarter.Blocked("The code changed while it was under review. Start the review again.");

        IReadOnlyList<string> listed = await lister.ListAsync(state.Root, cancellationToken).ConfigureAwait(false);
        return await steps.NextAsync(full, state, listed, cancellationToken).ConfigureAwait(false);
    }
}
