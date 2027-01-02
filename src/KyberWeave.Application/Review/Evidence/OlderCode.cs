using System.Text.RegularExpressions;
using KyberWeave.Application.Review.Rules;
using KyberWeave.Contracts.Services;
using KyberWeave.Domain.Review.Evidence;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Evidence;

/// <summary>Finds a method as it was before the change, also when the change moved or renamed it. Each older file is read once.</summary>
/// <param name="changes">Reads the code at a commit.</param>
/// <param name="root">The repository root.</param>
/// <param name="change">The change.</param>
internal sealed class OlderCode(IReviewChangeReader changes, string root, ReviewedChange change)
{
    private const string AsyncEnding = "Async";

    private readonly Dictionary<string, OlderFile?> _files = new(StringComparer.Ordinal);

    /// <summary>The method before the change, or null when nobody finds it.</summary>
    /// <param name="source">The file it is in now.</param>
    /// <param name="now">The method.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<MethodSize?> FindAsync(ChangedSource source, MethodSize now, CancellationToken cancellationToken)
    {
        string name = Plain(now);
        string word = name[(name.IndexOf(' ', StringComparison.Ordinal) + 1)..];
        Regex declared = Declared(word);
        List<MethodSize> sameName = [];
        foreach (ReviewChangedFile file in change.Files
            .Where(file => file.Kind != ReviewChangeKind.Added && SourceLanguage.Of(file.Path) == source.Language
                && (file.Path == source.Path || file.Hunks.Any(hunk => hunk.Removed.Any(line => line.Contains(word, StringComparison.Ordinal) && declared.IsMatch(line)))))
            .OrderByDescending(file => file.Path == source.Path))
        {
            if (await ReadAsync(file.OldPath ?? file.Path, cancellationToken).ConfigureAwait(false) is not { } older)
                continue;

            MethodSize[] named = [.. older.Named(name)];
            MethodSize[] exact = [.. named.Where(one => OwnerOf(one) == OwnerOf(now))];
            if (exact.Length > 0 && (file.Path == source.Path || source.Language == SourceLanguage.CSharp))
                return Closest(exact, now);
            sameName.AddRange(named);
        }

        // In another type the name alone says little, so the size has to fit as well.
        MethodSize[] moved = [.. sameName.Where(one => one.Lines * 2 >= now.Lines)];
        return moved.Length == 0 ? null : Closest(moved, now);
    }

    private async Task<OlderFile?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (!_files.TryGetValue(path, out OlderFile? file))
        {
            string? text = await changes.ReadAtAsync(root, change.BaseCommit, path, cancellationToken).ConfigureAwait(false);
            _files[path] = file = text is null ? null : new OlderFile(path, text.ReplaceLineEndings("\n"));
        }

        return file;
    }

    // Overloads share a name and differ in their parameters. A body says less, because a change can move it out.
    private static MethodSize Closest(MethodSize[] same, MethodSize now) =>
        same.OrderBy(one => Math.Abs(one.Parameters - now.Parameters)).ThenBy(one => Math.Abs(one.Lines - now.Lines)).First();

    private static string OwnerOf(MethodSize method) => method.Name[..(method.Name.LastIndexOf('.') + 1)];

    // A call has no type in front of it, and there are far more calls than declarations to look through.
    private static Regex Declared(string name) => new(
        $@"(?:[\w>\]?)]\s+|^\s*)(?<!\b(?:await|return|new|throw|else|in|is|not|and|or|case|when|yield)\s+){Regex.Escape(name)}(?:{AsyncEnding})?\s*[(<=]",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static string Plain(MethodSize method)
    {
        string name = method.Name[(method.Name.LastIndexOf('.') + 1)..];
        return name.EndsWith(AsyncEnding, StringComparison.Ordinal) && name.Length > AsyncEnding.Length ? name[..^AsyncEnding.Length] : name;
    }

    private sealed class OlderFile(string path, string text)
    {
        private readonly ILookup<string, MethodSize>? _methods = SourceLanguage.Of(path) == SourceLanguage.CSharp
            ? MethodSizes.InCSharp(text).ToLookup(Plain, StringComparer.Ordinal)
            : null;

        private readonly string[] _code = IndexedOutline.CodeOnly(path, text).Split('\n');

        internal IEnumerable<MethodSize> Named(string name) => _methods is null ? MethodSizes.Declared(_code, name) : _methods[name];
    }
}
