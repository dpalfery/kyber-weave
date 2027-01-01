using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Tests.Review.Skeptic;

/// <summary>Short ways to describe a change.</summary>
internal static class SkepticTestData
{
    /// <summary>A change that adds lines to files that were there before.</summary>
    /// <param name="files">Each file with the first and last line it adds.</param>
    internal static ReviewedChange Adding(params (string Path, int First, int Last)[] files) => new(
        "base123",
        [
            .. files.Select(file => new ReviewChangedFile(
                file.Path,
                null,
                ReviewChangeKind.Modified,
                [new ReviewChangeHunk(file.First, file.First, [], [.. Enumerable.Repeat("added", file.Last - file.First + 1)])]))
        ]);
}
