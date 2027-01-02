using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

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

    /// <summary>A review whose workers are reading.</summary>
    /// <param name="root">The repository root.</param>
    internal static SkepticReviewState Reading(string root) => new(
        root, new SkepticRequest(root, null, null, false), "code", new ReviewSkeptic(), SkepticStage.Reading, [new SkepticJob("code1", SkepticPart.Code, ["src/A.cs"], 1)]);
}
