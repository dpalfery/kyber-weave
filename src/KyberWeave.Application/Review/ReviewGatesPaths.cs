namespace KyberWeave.Core.Review;

/// <summary>Parses <c>review gates --paths</c> the same way repeated targets are parsed elsewhere.</summary>
public static class ReviewGatesPaths
{
    /// <summary>
    ///     Expands repeated <c>--paths</c> values and comma-separated segments into a first-seen ordered list.
    ///     Empty tokens and empty comma segments are reported through <paramref name="refusals"/>. A comma always
    ///     separates, so a path that holds one cannot be named.
    /// </summary>
    public static IReadOnlyList<string> Parse(IEnumerable<string> values, ICollection<string> refusals)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(refusals);

        List<string> parsed = new List<string>();
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string? value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                refusals.Add("--paths was given an empty value. Name a path, or leave the option out.");
                continue;
            }

            foreach (string segment in value.Split(',', StringSplitOptions.TrimEntries))
            {
                if (segment.Length == 0)
                {
                    refusals.Add(
                        "--paths has a comma with no path before or after it. Remove the extra comma.");
                    continue;
                }

                if (seen.Add(segment))
                    parsed.Add(segment);
            }
        }

        return parsed;
    }
}
