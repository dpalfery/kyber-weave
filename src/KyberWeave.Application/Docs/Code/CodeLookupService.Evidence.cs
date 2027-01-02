using System.Globalization;
using System.Text.Json;
using KyberWeave.Application.Review.Evidence;
using KyberWeave.Core.FileSystem;
using KyberWeave.Domain.Review.Evidence;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Core.Docs.Code;

/// <summary>The lookups that hold code against what it promises and against what was recorded.</summary>
public sealed partial class CodeLookupService
{
    private const int MostOverloads = 6;

    /// <summary>Every place where a method can end, with the conditions around it, next to what its comment promises.</summary>
    /// <param name="symbol">The method.</param>
    /// <param name="file">The file it is in, or null to look it up.</param>
    /// <param name="charBudget">The most characters the whole response may contain; clamped to 1000-20000.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The provenance line, then each method with its promise and its numbered ways out.</returns>
    public async Task<string> WaysOutAsync(string symbol, string? file, int charBudget, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);
        int budget = ClampBudget(charBudget);
        string provenance = await _query.ProvenanceAsync(cancellationToken).ConfigureAwait(false);
        if (symbol.StartsWith('-')) return provenance + "\n" + RejectedName("symbol");

        string name = MemberWriteScanner.SimpleTypeName(symbol.Trim());
        string? path = IndexPath(file);
        ILookup<string, SourceSpan> places;
        if (path is not null && MethodReader.Parses(path) && TryResolveContainedFile(path, out string given) && _files.FileExists(given))
        {
            places = new[] { path }.ToLookup(one => one, _ => new SourceSpan(name, 1, int.MaxValue), StringComparer.Ordinal);
        }
        else
        {
            CliRun run = await RunAsync(["query", "-j", "-l", DefinitionQueryLimit, "--", symbol], cancellationToken).ConfigureAwait(false);
            if (run.Result is not { } result) return StartFailureResponse(provenance, run.StartFailure);
            if (Failure(result) is { } failure) return provenance + "\n" + failure;
            try
            {
                places = ParseMethods(result.StandardOutput, name, symbol.Trim(), path);
            }
            catch (Exception exception) when (IsUnparsable(exception))
            {
                return Unparsable(provenance);
            }
        }

        List<string> lines = [];
        int found = 0;
        foreach (IGrouping<string, SourceSpan> one in places.OrderBy(one => IsTestPath(one.Key)))
        {
            if (!TryResolveContainedFile(one.Key, out string full) || TryRead(full) is not { } text)
                continue;

            // The index can be older than the file, so a place without the name is not shown as the method.
            string[] source = text.ReplaceLineEndings("\n").Split('\n');
            foreach (MethodFacts method in MethodReader.Read(one.Key, text, [.. one])
                .Where(method => method.Name == name && one.Any(span => span.First <= method.EndLine && method.Line <= span.Last))
                .Where(method => source.Skip(method.Line - 1).Take(method.EndLine - method.Line + 1).Any(line => line.Contains(name, StringComparison.Ordinal))))
            {
                if (found++ < MostOverloads)
                    lines.AddRange(Describe(one.Key, method));
            }
        }

        if (found == 0) return provenance + $"\nNo method named '{symbol}' with a body was found{(file is null ? string.Empty : $" in '{file}'")}." + NotInIndexHint;
        if (found > MostOverloads) lines.Add(string.Create(CultureInfo.InvariantCulture, $"… {found - MostOverloads} more methods have this name; pass file to choose."));

        string tail = places.All(one => MethodReader.Parses(one.Key))
            ? "An exception that a called method throws is a way out too, and is not listed."
            : "Read by the layout of the text, not by a parser. An exception that a called method throws is a way out too, and is not listed.";
        return FitWithTail(provenance, lines, tail, budget, Pass(path is null ? "file" : null));
    }

    /// <summary>The JSON fields a file reads that no recorded JSON holds, and the recorded fields it never reads.</summary>
    /// <param name="file">The source file.</param>
    /// <param name="recordings">The folder or file with the recorded JSON, or null to find the ones that fit.</param>
    /// <param name="charBudget">The most characters the whole response may contain; clamped to 1000-20000.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The provenance line, then the fields that differ.</returns>
    public async Task<string> RecordedFieldsAsync(string file, string? recordings, int charBudget, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        int budget = ClampBudget(charBudget);
        string provenance = await _query.ProvenanceAsync(cancellationToken).ConfigureAwait(false);
        string path = IndexPath(file)!;
        if (!TryResolveContainedFile(path, out string full) || TryRead(full) is not { } text)
            return provenance + $"\n'{file}' could not be read in this checkout.";

        IReadOnlyList<SourceName> fields = RecordedFieldCheck.FieldsIn(text);
        if (fields.Count == 0)
            return provenance + $"\n'{file}' reads no JSON field by a name in quotes, so there is nothing to compare.";

        string? chosen = IndexPath(recordings)?.TrimEnd('/');
        if (chosen is null && fields.Count < RecordedFieldCheck.LeastFields)
        {
            return provenance + "\n" + string.Create(
                CultureInfo.InvariantCulture,
                $"'{file}' reads only {fields.Count} JSON field(s), too few to tell which recorded JSON belongs to it. Name that JSON with recordings to compare them: {Listed(fields)}.");
        }

        string[] where = chosen is null ? ["*.json", "*.jsonl"] : [":(literal)" + chosen];
        GitGrepOutput grep = await GitGrepAsync(
            ["--untracked", "-l", "-z", "-I", "-F", .. fields.SelectMany(field => new[] { "-e", $"\"{field.Text}\"" }), "--", .. where],
            cancellationToken).ConfigureAwait(false);
        if (grep.Failure is { } failure)
            return provenance + "\n" + $"The search for recorded JSON failed: {Clip(failure, MaxSummaryDetailLength)}.";

        string[] candidates =
        [
            .. grep.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(one => one.Trim('\n')).Where(one => chosen is not null || RecordedFieldCheck.IsRecording(one)).Where(one => TryResolveContainedFile(one, out _))
        ];
        RecordedFields? compared = new RecordedFieldCheck(_files).Compare(_repositoryRoot, fields, candidates, isChosen: chosen is not null);
        return compared is null
            ? FitWithTail(
                provenance,
                [.. fields.Select(field => NeverRecorded(path, field))],
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"'{file}' reads {fields.Count} JSON field(s), and no recorded JSON belongs to it: {(chosen is null ? "no JSON in a test folder holds most of them" : $"'{recordings}' holds none of them")}. So nothing shows that the real program sends these fields."),
                budget)
            : FitWithTail(provenance, Describe(path, compared), Summary(compared), budget);
    }

    private const int MostNeverRead = 30;

    private static string Listed(IReadOnlyList<SourceName> fields) =>
        string.Join(", ", fields.Select(field => string.Create(CultureInfo.InvariantCulture, $"{field.Text} (line {field.Line})")));

    private static string NeverRecorded(string path, SourceName field) =>
        string.Create(CultureInfo.InvariantCulture, $"read and never recorded: {field.Text} — {path}:{field.Line}");

    private static List<string> Describe(string path, RecordedFields compared) =>
    [
        $"compared with: {FirstFew(compared.Recordings)}",
        .. compared.NeverRecorded.Count == 0
            ? new[] { "Every field the code reads is in a recording." }
            : compared.NeverRecorded.Select(field => NeverRecorded(path, field)),
        .. compared.NeverRead.Count == 0 ? Array.Empty<string>() :
        [
            $"recorded and never read: {string.Join(", ", compared.NeverRead.Take(MostNeverRead))}"
                + (compared.NeverRead.Count > MostNeverRead ? string.Create(CultureInfo.InvariantCulture, $", … {compared.NeverRead.Count - MostNeverRead} more") : string.Empty)
        ]
    ];

    private static string Summary(RecordedFields compared) => string.Create(
        CultureInfo.InvariantCulture,
        $"{compared.Read - compared.NeverRecorded.Count} of {compared.Read} fields the code reads are in {compared.Recordings.Count} recording(s). Names are compared, not where in the JSON they stand.");

    private static IEnumerable<string> Describe(string path, MethodFacts method)
    {
        yield return string.Create(CultureInfo.InvariantCulture, $"{method.Name} — {path}:{method.Line}-{method.EndLine}");
        yield return $"promises: {method.Promise ?? "nothing is written above it"}";
        for (int at = 0; at < method.WaysOut.Count; at++)
        {
            WayOut way = method.WaysOut[at];
            yield return string.Create(
                CultureInfo.InvariantCulture,
                $"{at + 1}. line {way.Line}: {way.Code}{(way.When.Count == 0 ? string.Empty : $"  — when {string.Join("; and ", way.When)}")}");
        }

        if (method.WaysOut.Count == 0)
            yield return "1. it reaches its end";
        if (method.Caught.Count > 0)
            yield return $"catches: {string.Join(", ", method.Caught.Select(one => string.Create(CultureInfo.InvariantCulture, $"{one.Text} (line {one.Line})")))}";
    }

    /// <summary>The methods with this name, by file. A qualified symbol or a file leaves the others out.</summary>
    private static ILookup<string, SourceSpan> ParseMethods(string json, string name, string symbol, string? path)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        string qualified = symbol.Replace(".", "::", StringComparison.Ordinal);
        return document.RootElement.EnumerateArray()
            .Select(entry => entry.GetProperty("node"))
            .Where(node => node.GetProperty("name").GetString() == name
                && node.GetProperty("kind").GetString() is "method" or "function"
                && (symbol == name || (node.GetProperty("qualifiedName").GetString() ?? string.Empty).Replace(".", "::", StringComparison.Ordinal).EndsWith(qualified, StringComparison.Ordinal))
                && (path is null || PathRank(node.GetProperty("filePath").GetString() ?? string.Empty, path) > 0))
            .Select(node => (
                Path: node.GetProperty("filePath").GetString() ?? string.Empty,
                Span: new SourceSpan(name, node.GetProperty("startLine").GetInt32(), node.GetProperty("endLine").GetInt32())))
            .ToArray()
            .ToLookup(one => one.Path, one => one.Span, StringComparer.Ordinal);
    }

    private string? TryRead(string full)
    {
        try
        {
            return _files.FileExists(full) && _files.GetLength(full) <= MaxCandidateFileBytes ? _files.ReadAllText(full) : null;
        }
        catch (Exception exception) when (FileFailure.Is(exception))
        {
            return null;
        }
    }
}
