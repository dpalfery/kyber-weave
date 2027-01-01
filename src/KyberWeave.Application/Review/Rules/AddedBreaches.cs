using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Tells the breaches a change adds from the ones that were there before.</summary>
internal static class AddedBreaches
{
    /// <summary>The breaches the change adds.</summary>
    /// <param name="breaches">Every breach in the repository.</param>
    /// <param name="change">The change.</param>
    internal static IEnumerable<ReviewRuleBreach> Of(IEnumerable<ReviewRuleBreach> breaches, ReviewedChange change)
    {
        Dictionary<string, (ReviewChangedFile File, HashSet<int> Lines)> changed = change.Files
            .Where(file => file.Kind != ReviewChangeKind.Deleted)
            .ToDictionary(file => file.Path, file => (file, file.AddedLines.ToHashSet()), StringComparer.Ordinal);
        return breaches.Where(breach => changed.TryGetValue(breach.Path, out (ReviewChangedFile File, HashSet<int> Lines) one)
            && IsNew(breach, one.File, one.Lines));
    }

    private static bool IsNew(ReviewRuleBreach breach, ReviewChangedFile file, HashSet<int> addedLines) => file.Kind switch
    {
        ReviewChangeKind.Added => true,

        // Moving a file to a place where a rule covers it is what breaks that rule, whatever the lines say.
        ReviewChangeKind.Moved when file.OldPath is { } old && !ReviewRuleChecker.Covers(breach.Rule, old) => true,
        ReviewChangeKind.Moved when breach.IsWholeFile => true,
        _ => !breach.IsWholeFile && addedLines.Contains(breach.Line)
    };
}
