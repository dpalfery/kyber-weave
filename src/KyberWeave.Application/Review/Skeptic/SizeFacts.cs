using System.Globalization;
using KyberWeave.Application.Review.Evidence;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Review.Evidence;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Finds long parameter lists that got longer, and new methods that are too large to read at once.</summary>
/// <param name="changes">Reads the code as it was before the change.</param>
public sealed class SizeFacts(IReviewChangeReader changes)
{
    private const int ManyParameters = 8;
    private const int ManyLines = 100;
    private const int ManyBranches = 10;

    // Below this share the change only touched a method that nobody finds in the older code, most often because it has a new name.
    private const double NewShare = 0.6;

    /// <summary>At most one finding about parameters and one about size, each with a list.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="change">The change.</param>
    /// <param name="sources">The changed code.</param>
    /// <param name="notes">Receives the older methods that grew and are too large now.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<IReadOnlyList<SkepticFinding>> FindAsync(
        string root, ReviewedChange change, IReadOnlyList<ChangedSource> sources, List<string> notes, CancellationToken cancellationToken)
    {
        List<Place> longer = [];
        List<Place> large = [];
        List<string> grown = [];
        OlderCode older = new(changes, root, change);
        foreach (ChangedSource source in sources.Where(one => one.Language is not null))
        {
            foreach (MethodSize now in MethodSizes.Now(source).Where(one => source.IsTouched(one.Line, one.EndLine) && (one.Parameters >= ManyParameters || IsLarge(one))))
            {
                MethodSize? before = await older.FindAsync(source, now, cancellationToken).ConfigureAwait(false);
                if (before is null && !IsMostlyNew(source, now))
                    continue;

                if (now.Parameters >= ManyParameters && now.Parameters > (before?.Parameters ?? 0))
                    longer.Add(new Place(source.Path, now, before));

                if (IsLarge(now) && before is null)
                    large.Add(new Place(source.Path, now, before));
                else if (IsLarge(now) && (now.Lines > before!.Lines || now.Branches > before.Branches))
                    grown.Add($"`{now.Name}` in `{source.Path}` ({Describe(before)}, now {Describe(now)})");
            }
        }

        if (grown.Count > 0)
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"These methods grew and have more than {ManyLines} lines of code or {ManyBranches} branches: {string.Join("; ", grown)}."));

        // A function inside a large one is part of the same problem.
        Place[] outer = [.. large.Where(one => !large.Any(other => other != one && other.Path == one.Path && other.Now.Line <= one.Now.Line && one.Now.EndLine <= other.Now.EndLine))];
        return
        [
            .. Finding(longer, "parameter lists of eight or more got longer", "pass what belongs together as one object, or split what it does", DescribeParameters),
            .. Finding(
                outer,
                string.Create(CultureInfo.InvariantCulture, $"new methods have more than {ManyLines} lines of code or {ManyBranches} branches"),
                "move each part that deserves a name into a method of its own",
                DescribeSize)
        ];
    }

    private static bool IsLarge(MethodSize one) => one.Lines > ManyLines || one.Branches > ManyBranches;

    private static bool IsMostlyNew(ChangedSource source, MethodSize one) =>
        source.Added.Count(line => line >= one.Line && line <= one.EndLine) >= NewShare * (one.EndLine - one.Line + 1);

    private static IEnumerable<SkepticFinding> Finding(IReadOnlyList<Place> places, string several, string fix, Func<Place, string> describe)
    {
        if (places.Count == 0)
            yield break;

        Place first = places[0];
        yield return new SkepticFinding(
            ReviewFixLevel.Minor,
            SkepticKind.Clarity,
            string.Create(CultureInfo.InvariantCulture, $"{first.Path}:{first.Now.Line}"),
            places.Count == 1 ? $"{describe(first)}." : string.Create(CultureInfo.InvariantCulture, $"{places.Count} {several}."))
        {
            Proof = "counted in the code before and after the change",
            Fix = fix,
            Details = places.Count == 1 ? [] : [.. places.Select(place => string.Create(CultureInfo.InvariantCulture, $"`{place.Path}:{place.Now.Line}`: {describe(place)}"))]
        };
    }

    private static string DescribeParameters(Place place) => string.Create(
        CultureInfo.InvariantCulture,
        $"`{place.Now.Name}` takes {place.Now.Parameters} parameters{(place.Before is null ? " and is new" : $", and {place.Before.Parameters} before this change")}");

    private static string DescribeSize(Place place) =>
        $"`{place.Now.Name}` is new and has {Describe(place.Now)}";

    private static string Describe(MethodSize size) => size.Branches is { } branches
        ? string.Create(CultureInfo.InvariantCulture, $"{size.Lines} lines of code and {branches} branches")
        : string.Create(CultureInfo.InvariantCulture, $"{size.Lines} lines of code");

    private sealed record Place(string Path, MethodSize Now, MethodSize? Before);
}
