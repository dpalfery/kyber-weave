using System.Text.Json;
using System.Text.RegularExpressions;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Tools;

/// <summary>Reads what an analysis tool wrote in SARIF 2.1.0, the common format for such results.</summary>
internal static class SarifReader
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>Whether a report is written to its end. A file that is still being written is not valid JSON yet.</summary>
    /// <param name="text">The text of the report so far.</param>
    internal static bool IsComplete(string text) => TryParse(text) is not null;

    /// <summary>Joins the reports of one run of a tool.</summary>
    /// <param name="reports">The texts of the reports.</param>
    /// <param name="copy">The end of the path of the copy the tool ran in, such as <c>kw-tool-1a2b/after</c>.</param>
    /// <returns>The results, or why the reports say nothing about the code.</returns>
    internal static (ToolReading? Reading, string? Problem) Read(IReadOnlyList<string> reports, string copy)
    {
        SarifLog?[] logs = [.. reports.Select(TryParse)];
        if (logs.Any(log => log is null))
            return (null, "its report is not complete");
        if (logs.Any(log => log!.Version?.StartsWith("2.", StringComparison.Ordinal) != true || log.Runs is null))
            return (null, "its report is not in SARIF 2.1.0");

        SarifRun[] runs = [.. logs.SelectMany(log => log!.Runs!).OfType<SarifRun>()];
        if (runs.Length == 0)
            return (null, "its report holds no run of a tool");
        if (runs.Any(run => run.Results?.Contains(null) == true || run.Invocations?.Contains(null) == true))
            return (null, "its report has an empty entry");
        if (runs.Any(run => run.Invocations?.Any(one => one!.ExecutionSuccessful == false) == true))
            return (null, "it says in its report that it did not run to the end");

        SarifDriver? driver = runs.Select(run => run.Tool?.Driver).FirstOrDefault(one => one is not null);

        // A project that is built for several targets reports the same result once for each.
        ToolResult[] results = [.. runs.SelectMany(run => ResultsOf(run, copy)).Distinct()];
        return (new ToolReading($"{driver?.Name} {driver?.SemanticVersion ?? driver?.Version}".Trim(), results), null);
    }

    private static SarifLog? TryParse(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<SarifLog>(text, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IEnumerable<ToolResult> ResultsOf(SarifRun run, string copy)
    {
        // The message can name a file, and the two copies have different paths.
        Regex pathInCopy = new($@"\S*{Regex.Escape(copy)}/", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
        foreach (SarifResult result in (run.Results ?? []).OfType<SarifResult>())
        {
            // Without a kind, a result is a failure. The other kinds say that a rule was met, or did not apply.
            bool isSuppressed = result.Suppressions is { Count: > 0 } asked && asked.All(one => one?.Status is null or "accepted");
            if (isSuppressed || result.Kind is not (null or "fail"))
                continue;

            SarifPhysicalLocation? place = result.Locations is [{ } first, ..] ? first.PhysicalLocation : null;
            if (PathOf(run, place?.ArtifactLocation, copy) is not { } path)
                continue;

            string rule = result.RuleId ?? result.Rule?.Id ?? run.Tool?.Driver?.Rules?.ElementAtOrDefault(result.RuleIndex ?? -1)?.Id ?? "without a name";
            string message = pathInCopy.Replace((result.Message?.Text ?? string.Empty).Replace('\\', '/'), string.Empty);
            yield return new ToolResult(path, Math.Max(0, place?.Region?.StartLine ?? 0), rule, string.Join(' ', message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        }
    }

    /// <summary>The path from the root of the copy: empty for a result without a file, null for a file outside the copy.</summary>
    private static string? PathOf(SarifRun run, SarifFile? file, string copy)
    {
        if (file is { Uri: null, Index: { } index })
            file = run.Artifacts?.ElementAtOrDefault(index)?.Location;
        if (file?.Uri is not { } address)
            return string.Empty;

        // A base can stand on another base. Four of them are more than any tool writes, and a circle ends here too.
        string? name = file.UriBaseId;
        for (int step = 0; step < 4 && name is not null && run.OriginalUriBaseIds?.GetValueOrDefault(name) is { } folder && !IsAbsolute(address); step++)
        {
            address = $"{folder.Uri?.TrimEnd('/')}/{address}";
            name = folder.UriBaseId;
        }

        bool isAbsolute = Uri.TryCreate(address, UriKind.Absolute, out Uri? whole);
        if (isAbsolute && !whole!.IsFile)
            return null;

        // A system can spell the way to its temporary folder in two ways, so only the end of it is compared.
        string path = $"/{(isAbsolute ? whole!.LocalPath : Uri.UnescapeDataString(address)).Replace('\\', '/')}";
        string inCopy = $"/{copy}/";
        int start = path.IndexOf(inCopy, StringComparison.Ordinal);
        return start >= 0 ? path[(start + inCopy.Length)..]
            : isAbsolute ? null
            : path.StartsWith("/./", StringComparison.Ordinal) ? path[3..] : path.TrimStart('/');
    }

    private static bool IsAbsolute(string address) => Uri.TryCreate(address, UriKind.Absolute, out _);
}
