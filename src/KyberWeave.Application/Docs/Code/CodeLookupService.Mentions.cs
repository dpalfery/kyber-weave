using System.Globalization;

namespace KyberWeave.Core.Docs.Code;

/// <summary>The lookup that shows every line with a name, also the ones the caller list leaves out.</summary>
public sealed partial class CodeLookupService
{
    private const int MentionsShownOfAKind = 60;

    private static readonly string[] WholeWord = ["-w"];

    /// <summary>Every line in the checkout that holds a name, sorted by what the line does with it.</summary>
    /// <param name="name">A symbol, or any other text on one line, such as a setting or a route.</param>
    /// <param name="charBudget">The most characters the whole response may contain; clamped to 1000-20000.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The provenance line, the lines by kind, and how many there are of each.</returns>
    public async Task<string> MentionsAsync(string name, int charBudget, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        int budget = ClampBudget(charBudget);
        string provenance = await _query.ProvenanceAsync(cancellationToken).ConfigureAwait(false);
        if (name.Contains('\n', StringComparison.Ordinal))
            return provenance + "\nThe name must be on one line.";

        // A qualified symbol is written by its last part in source. A setting or a route is searched as it is.
        string simple = MemberWriteScanner.SimpleTypeName(name.Trim());
        bool isSymbol = SymbolMentionScanner.IsIdentifier(simple);
        string wanted = isSymbol ? simple : name.Trim();
        Task<CallersAnswer?> callers = isSymbol ? EveryCallerAsync(wanted, cancellationToken) : Task.FromResult<CallersAnswer?>(null);
        Task<GitGrepOutput> search = GitGrepAsync(
            ["--untracked", "-n", "-z", "-I", .. isSymbol ? WholeWord : [], "-F", "-e", wanted], cancellationToken);
        await Task.WhenAll(callers, search).ConfigureAwait(false);
        CallersAnswer? index = await callers.ConfigureAwait(false);
        GitGrepOutput grep = await search.ConfigureAwait(false);
        if (grep.Failure is { } failure)
            return provenance + "\n" + $"The text search failed, so nothing is known about '{Clip(wanted, MaxSummaryNameLength)}': {Clip(failure, MaxSummaryDetailLength)}.";

        IReadOnlyList<(SymbolMention Mention, MentionKind Kind)> all;
        try
        {
            all = SymbolMentionScanner.Sort(
                wanted,
                SymbolMentionScanner.Parse(grep.Text),
                index is null ? new HashSet<SourceLocation>() : [.. index.LinkedLines()],
                index?.Definitions.Select(one => new SourceLocation(one.FilePath, one.StartLine)) ?? []);
        }
        catch (Exception exception) when (exception is FormatException or TimeoutException)
        {
            return provenance + "\n" + $"The lines that name '{Clip(wanted, MaxSummaryNameLength)}' could not be sorted: {OneLine(exception.Message)}.";
        }

        if (all.Count == 0)
            return provenance + "\n" + $"No line in any text file, tracked or new, holds '{Clip(wanted, MaxSummaryNameLength)}'. Binary files and files that git ignores were not searched.";

        // A document or a setting is never linked by the index, so it must not look like a use that the index missed.
        HashSet<string> languages = new(SymbolMentionScanner.Extensions(index?.Definitions.Select(one => one.FilePath) ?? []), StringComparer.OrdinalIgnoreCase);
        ILookup<string, SymbolMention> groups = all.ToLookup(
            one => one.Kind switch
            {
                _ when languages.Count > 0 && !languages.Contains(Path.GetExtension(one.Mention.Location.FilePath)) => "in files of another kind, such as documents and settings",
                _ when one.Mention.Location.FilePath.EndsWith(".md", StringComparison.OrdinalIgnoreCase) => "in documents",
                MentionKind.Linked => "linked by the index, as code_list_callers_of_symbol lists them",
                MentionKind.Definition => "where it is declared",
                MentionKind.Comment => "only in a comment, left out of code_list_callers_of_symbol",
                _ => index is null ? "in code or settings" : "in code, and not linked by the index"
            },
            one => one.Mention);

        List<string> lines = [];
        foreach (IGrouping<string, SymbolMention> group in groups.OrderBy(group => group.Key.StartsWith("linked", StringComparison.Ordinal)).ThenBy(group => group.Count()))
        {
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"{group.Count()} {group.Key}:"));
            lines.AddRange(group.OrderBy(one => IsTestPath(one.Location.FilePath)).Take(MentionsShownOfAKind).Select(one =>
                string.Create(CultureInfo.InvariantCulture, $"  {one.Location.FilePath}:{one.Location.Line}  {Clip(one.Source, MaxMentionSourceLength)}")));
            if (group.Count() > MentionsShownOfAKind)
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"  … {group.Count() - MentionsShownOfAKind} more of these."));
        }

        string indexed = isSymbol && index is null ? " The code index gave no answer for it, so no line is marked as linked." : string.Empty;
        string total = string.Create(
            CultureInfo.InvariantCulture,
            $"{all.Count} line(s) in {all.Select(one => one.Mention.Location.FilePath).Distinct(StringComparer.Ordinal).Count()} file(s) hold '{Clip(wanted, MaxSummaryNameLength)}': ");
        return FitWithTail(provenance, lines, $"{total}{string.Join("; ", groups.Select(group => $"{group.Count()} {group.Key}"))}.{indexed}", budget);
    }
}
