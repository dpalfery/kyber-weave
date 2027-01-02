using System.Globalization;
using System.Text.RegularExpressions;
using KyberWeave.Application.Review.Rules;
using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Review.Evidence;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Evidence;

/// <summary>Chooses the questions that fit each changed method, by what the method uses.</summary>
/// <param name="files">Reads the code.</param>
/// <param name="index">Says where methods are in the languages without a parser here.</param>
/// <param name="recordings">Compares the JSON fields that the code reads.</param>
/// <remarks>
/// A reader who is asked "are there bugs?" stops at the first good one. In the trials most of the missed bugs were an
/// unusual input to a method that the reader had read, so each method comes with the unusual inputs that fit it.
/// </remarks>
public sealed partial class MethodQuestionFinder(IFileSystem files, ISourceIndex index, RecordedFieldCheck recordings)
{
    // Every question costs an answer, and the methods with the most questions come first.
    private const int Most = 100;
    private const int ShortestMethod = 4;
    private const int EnoughWaysOut = 3;

    /// <summary>The questions about a change.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="listed">The repository's files.</param>
    /// <param name="change">The change.</param>
    /// <param name="notes">Receives what was not asked.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<IReadOnlyList<MethodQuestions>> FindAsync(
        string root, IReadOnlyList<string> listed, ReviewedChange change, List<string> notes, CancellationToken cancellationToken)
    {
        ReviewChangedFile[] code =
        [
            .. change.Files.Where(file => file.Kind != ReviewChangeKind.Deleted && file.AddedLines.Any() && !TestFiles.Holds(file.Path) && !ChangeExcerpts.IsText(file.Path))
        ];
        IReadOnlyDictionary<string, IndexedSource> indexed = code.All(file => MethodReader.Parses(file.Path))
            ? new Dictionary<string, IndexedSource>(StringComparer.Ordinal)
            : (await index.ReadAsync(root, cancellationToken).ConfigureAwait(false)).Files;
        MethodQuestions[] all = [.. code.SelectMany(file => Of(root, listed, file, indexed, notes))];

        List<MethodQuestions> asked = [];
        foreach (MethodQuestions one in all.OrderByDescending(one => one.Letters.Length))
        {
            if (asked.Sum(other => other.Letters.Length) + one.Letters.Length <= Most)
                asked.Add(one);
        }

        if (asked.Count < all.Length)
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"{all.Length - asked.Count} of {all.Length} changed methods came without questions of their own, because the change has too many."));
        return [.. all.Where(asked.Contains)];
    }

    private IEnumerable<MethodQuestions> Of(
        string root, IReadOnlyList<string> listed, ReviewChangedFile file, IReadOnlyDictionary<string, IndexedSource> indexed, List<string> notes)
    {
        if (Read(Path.Combine(root, file.Path)) is not ({ } bytes, { } text))
        {
            notes.Add($"`{file.Path}` could not be read, so nobody was asked about its methods.");
            yield break;
        }

        IReadOnlyList<SourceSpan> spans = [];
        if (!MethodReader.Parses(file.Path))
        {
            if (!indexed.TryGetValue(file.Path, out IndexedSource? source) || !IndexedOutline.IsCurrent(bytes, source))
                yield break;
            spans = source.Methods;
        }

        string[] lines = IndexedOutline.CodeOnly(file.Path, text.ReplaceLineEndings("\n")).Split('\n');
        IReadOnlyList<SourceName> unrecorded = recordings.Compare(root, RecordedFieldCheck.FieldsIn(text), listed.Where(RecordedFieldCheck.IsRecording), isChosen: false)?.NeverRecorded ?? [];
        foreach (MethodFacts method in MethodReader.Read(file.Path, text, spans))
        {
            if (method.EndLine - method.Line + 1 < ShortestMethod || !file.AddedLines.Any(line => line >= method.Line && line <= method.EndLine))
                continue;

            string body = string.Join('\n', lines[(method.Line - 1)..method.EndLine]);
            SourceName[] fields = [.. unrecorded.Where(field => field.Line >= method.Line && field.Line <= method.EndLine)];
            bool hasPromise = method.Promise is not null && method.WaysOut.Count >= EnoughWaysOut;
            string letters = string.Concat(
                Broken().IsMatch(body) ? "a" : string.Empty,
                Nothing().IsMatch(body) ? "b" : string.Empty,
                Limit().IsMatch(body) ? "c" : string.Empty,
                method.Caught.Count > 0 || Outside().IsMatch(body) ? "d" : string.Empty,
                Slow().Count(body) > 1 || SlowInLoop().IsMatch(body) ? "e" : string.Empty,
                Same().IsMatch(body) ? "f" : string.Empty,
                fields.Length > 0 ? "g" : string.Empty,
                hasPromise ? "h" : string.Empty);
            if (letters.Length > 0)
            {
                yield return new MethodQuestions(file.Path, method.Name, method.Line, method.EndLine, letters,
                [
                    .. fields.Select(field => string.Create(CultureInfo.InvariantCulture, $"no recording holds `{field.Text}`, read on line {field.Line}")),
                    .. hasPromise ? new[] { $"it ends on the lines {string.Join(", ", method.WaysOut.Select(way => way.Line).Distinct().Select(line => line.ToString(CultureInfo.InvariantCulture)))}" } : []
                ]);
            }
        }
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

    // It takes something apart: JSON, a number in a text, a line with separators.
    [GeneratedRegex(@"\b(?:GetProperty|EnumerateArray|EnumerateObject|Deserialize\w*|ParseExact|Parse|GetString|GetInt32|Split|from_str|unwrap|expect|json|split)(?:<[^>]*>)?\(|\.Groups\[", RegexOptions.CultureInvariant)]
    private static partial Regex Broken();

    // It takes one of several, or the part of a text that may not be there.
    [GeneratedRegex(@"\b(?:First|Last|Single|Max|Min|MaxBy|MinBy|Aggregate|Average|GetExtension|GetFileName|IsNullOrEmpty|IsNullOrWhiteSpace|is_empty|first|last|pop)(?:OrDefault)?(?:<[^>]*>)?\(|\[\^?\d\]|\b(?:Count|Length|length)\s*(?:==|===|>|<|is)\s*[01]\b|\?\?", RegexOptions.CultureInvariant)]
    private static partial Regex Nothing();

    [GeneratedRegex(@"\b(?:Take|Clamp|Substring|Truncate|Chunk|slice|take|truncate|clamp)\(|\b\w*(?:[lL]imit|[bB]udget|[mM]ost|[mM]aximum|MAX_\w+)\w*\b", RegexOptions.CultureInvariant)]
    private static partial Regex Limit();

    [GeneratedRegex(@"\bthrow\b|\b(?:File|Directory|Process|Http\w*|fs|std::fs|Command)(?:\.|::)|\bfetch\(", RegexOptions.CultureInvariant)]
    private static partial Regex Outside();

    [GeneratedRegex(@"\bawait\b", RegexOptions.CultureInvariant)]
    private static partial Regex Slow();

    [GeneratedRegex(@"\b(?:for|foreach|while)\b[^\n]*\n(?:[^\n]*\n){0,12}?[^\n]*\bawait\b", RegexOptions.CultureInvariant)]
    private static partial Regex SlowInLoop();

    [GeneratedRegex(@"\b(?:Equals|StartsWith|EndsWith|Contains|IndexOf|HashSet|ToHashSet|Distinct|DistinctBy|ToLookup|ToDictionary|GroupBy|GetExtension|includes|startsWith|endsWith|starts_with|ends_with|contains|Set|Map)\b(?:<[^(]*>)?\(", RegexOptions.CultureInvariant)]
    private static partial Regex Same();
}
