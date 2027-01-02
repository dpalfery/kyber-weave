using System.Globalization;
using System.Text.RegularExpressions;
using KyberWeave.Domain.Review.Evidence;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Evidence;

/// <summary>Chooses the questions that fit each changed method, by what the method uses.</summary>
/// <param name="recordings">Compares the JSON fields that the code reads.</param>
/// <remarks>
/// A reader who is asked "are there bugs?" stops at the first good one. In the trials most of the missed bugs were an
/// unusual input to a method that the reader had read, so each method comes with the unusual inputs that fit it. A
/// method that nothing fits is asked about too: code that only connects other code fits nothing, and breaks what it connects.
/// </remarks>
public sealed partial class MethodQuestionFinder(RecordedFieldCheck recordings)
{
    // Every question costs an answer, and the methods with the most questions come first, then the longest.
    private const int Most = 100;
    private const int ShortestMethod = 4;
    private const int EnoughWaysOut = 3;

    // Not "l", which reads like the 1 of the number before it.
    private const string Otherwise = "m";

    /// <summary>The questions about a change.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="listed">The repository's files.</param>
    /// <param name="sources">The changed code.</param>
    /// <param name="notes">Receives what was not asked.</param>
    internal IReadOnlyList<MethodQuestions> Find(string root, IReadOnlyList<string> listed, IReadOnlyList<ChangedSource> sources, List<string> notes)
    {
        MethodQuestions[] all = [.. sources.SelectMany(source => Of(root, listed, source, Suspicions.In(source)))];

        List<MethodQuestions> asked = [];
        foreach (MethodQuestions one in all.OrderByDescending(one => one.Letters.Any(IsSuspicion))
            .ThenByDescending(one => one.Letters == Otherwise ? 0 : one.Letters.Length)
            .ThenByDescending(one => one.Last - one.First))
        {
            if (asked.Sum(other => other.Letters.Length) + one.Letters.Length <= Most)
                asked.Add(one);
        }

        if (asked.Count < all.Length)
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"{all.Length - asked.Count} of {all.Length} changed methods came without questions of their own, because the change has too many."));
        return [.. all.Where(asked.Contains)];
    }

    /// <summary>Only the questions that code which looks wrong raises. They are worth reading without a worker to answer them.</summary>
    /// <param name="sources">The changed code.</param>
    internal static IReadOnlyList<MethodQuestions> FindSuspicious(IReadOnlyList<ChangedSource> sources) =>
        [.. sources.SelectMany(source => Suspicions.In(source).GroupBy(one => source.MethodAt(one.Line)).Select(method => About(source, method.Key, string.Empty, [], [.. method])))];

    private static bool IsSuspicion(char letter) => letter is Suspicions.Dropped or Suspicions.Fixed or Suspicions.Twice;

    private static MethodQuestions About(ChangedSource source, MethodFacts? method, string letters, IEnumerable<string> hints, IReadOnlyList<Suspicion> suspicions) => new(
        source.Path,
        method?.Name ?? Path.GetFileName(source.Path),
        method?.Line ?? suspicions[0].Line,
        method?.EndLine ?? suspicions[^1].Line,
        string.Concat(letters, string.Concat(suspicions.Select(one => one.Letter).Distinct().Order())),
        [.. hints, .. suspicions.Select(one => one.What)]);

    private IEnumerable<MethodQuestions> Of(string root, IReadOnlyList<string> listed, ChangedSource source, IReadOnlyList<Suspicion> suspicions)
    {
        ILookup<MethodFacts?, Suspicion> suspicious = suspicions.ToLookup(one => source.MethodAt(one.Line));
        if (suspicious[null].Any())
            yield return About(source, null, string.Empty, [], [.. suspicious[null]]);

        IReadOnlyList<SourceName> unrecorded = recordings.Compare(root, RecordedFieldCheck.FieldsIn(source.Text), listed.Where(RecordedFieldCheck.IsRecording), isChosen: false)?.NeverRecorded ?? [];
        foreach (MethodFacts method in source.Methods.Where(method => source.IsTouched(method.Line, method.EndLine)))
        {
            SourceName[] fields = [.. unrecorded.Where(field => field.Line >= method.Line && field.Line <= method.EndLine)];
            bool hasPromise = method.Promise is not null && method.WaysOut.Count >= EnoughWaysOut;
            string letters = method.EndLine - method.Line + 1 < ShortestMethod ? string.Empty : LettersFor(method, string.Join('\n', source.Code[(method.Line - 1)..method.EndLine]), fields.Length > 0, hasPromise);
            if (letters.Length == 0 && !suspicious[method].Any())
                letters = Otherwise;

            yield return About(source, method, letters,
            [
                .. letters.Contains('g', StringComparison.Ordinal) ? fields.Select(field => string.Create(CultureInfo.InvariantCulture, $"no recording holds `{field.Text}`, read on line {field.Line}")) : [],
                .. letters.Contains('h', StringComparison.Ordinal) ? new[] { $"it ends on the lines {string.Join(", ", method.WaysOut.Select(way => way.Line).Distinct().Select(line => line.ToString(CultureInfo.InvariantCulture)))}" } : []
            ], [.. suspicious[method]]);
        }
    }

    private static string LettersFor(MethodFacts method, string body, bool hasUnrecorded, bool hasPromise) => string.Concat(
        Broken().IsMatch(body) ? "a" : string.Empty,
        Nothing().IsMatch(body) ? "b" : string.Empty,
        Limit().IsMatch(body) ? "c" : string.Empty,
        method.Caught.Count > 0 || Outside().IsMatch(body) ? "d" : string.Empty,
        Slow().Count(body) > 1 || SlowInLoop().IsMatch(body) ? "e" : string.Empty,
        Same().IsMatch(body) ? "f" : string.Empty,
        hasUnrecorded ? "g" : string.Empty,
        hasPromise ? "h" : string.Empty);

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
