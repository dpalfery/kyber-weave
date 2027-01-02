using System.Globalization;
using KyberWeave.Application.Review.Rules;
using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Review.Evidence;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Evidence;

/// <summary>Reads the changed product code and finds its methods.</summary>
/// <param name="files">Reads the code.</param>
/// <param name="index">Says where methods are in the languages without a parser here.</param>
public sealed class ChangedSourceReader(IFileSystem files, ISourceIndex index)
{
    /// <summary>The changed files that hold product code and have new lines. A link has none.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="change">The change.</param>
    /// <param name="notes">Receives the files whose methods nobody knows.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<IReadOnlyList<ChangedSource>> ReadAsync(string root, ReviewedChange change, List<string> notes, CancellationToken cancellationToken)
    {
        ReviewChangedFile[] code =
        [
            .. change.Files.Where(file => file.Kind != ReviewChangeKind.Deleted && file.AddedLines.Any() && !TestFiles.Holds(file.Path) && !ChangeExcerpts.IsText(file.Path))
        ];
        IReadOnlyDictionary<string, IndexedSource> indexed = code.All(file => MethodReader.Parses(file.Path))
            ? new Dictionary<string, IndexedSource>(StringComparer.Ordinal)
            : (await index.ReadAsync(root, cancellationToken).ConfigureAwait(false)).Files;

        List<ChangedSource> sources = [];
        List<string> unknown = [];
        List<string> unread = [];
        foreach (ReviewChangedFile file in code)
        {
            string full = Path.Combine(root, file.Path);
            string? language = SourceLanguage.Of(file.Path);
            _ = indexed.TryGetValue(file.Path, out IndexedSource? source);
            if (language is null && source is null)
                continue;

            if (Read(full) is not ({ } bytes, { } text))
            {
                unread.Add(file.Path);
                continue;
            }

            bool isKnown = MethodReader.Parses(file.Path) || (source is not null && IndexedOutline.IsCurrent(bytes, source));
            if (!isKnown && language is not null)
                unknown.Add(file.Path);
            sources.Add(Read(file, language, text.ReplaceLineEndings("\n"), isKnown, source?.Methods ?? []));
        }

        if (unread.Count > 0)
            notes.Add($"{FileNames.Short(unread)} could not be read, so the checks of single methods left it out.");
        if (unknown.Count > 0)
        {
            notes.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"The code index does not have {FileNames.Short(unknown)} as it is now, so the checks of single methods left it out. Run `codegraph sync`."));
        }

        return sources;
    }

    private (byte[]? Bytes, string? Text) Read(string path)
    {
        try
        {
            return (files.ReadAllBytes(path), files.ReadAllText(path));
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            return (null, null);
        }
    }

    private static ChangedSource Read(ReviewChangedFile file, string? language, string text, bool isKnown, IReadOnlyList<SourceSpan> spans)
    {
        string[] lines = text.Split('\n');
        HashSet<int> tests = language == SourceLanguage.Rust ? [.. IndexedOutline.RustTestLines(lines)] : [];
        return new ChangedSource(file, text)
        {
            Language = language,
            Lines = lines,
            Code = IndexedOutline.CodeOnly(file.Path, text).Split('\n'),
            Added = file.AddedLines.Where(line => line <= lines.Length && !tests.Contains(line)).ToHashSet(),
            TouchesOwnTests = file.AddedLines.Any(tests.Contains),
            Methods = isKnown ? MethodReader.Read(file.Path, text, spans) : []
        };
    }
}
