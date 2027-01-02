using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Tools;

/// <summary>Reads what an analysis tool wrote in SARIF 2.1.0, the common format for such results.</summary>
internal static partial class SarifReader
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

        if (logs.Any(log => log!.Runs!.Any(run => run is null || run.Results?.Contains(null) == true || run.Invocations?.Contains(null) == true)))
            return (null, "its report has an empty entry");

        SarifRun[] runs = [.. logs.SelectMany(log => log!.Runs!).OfType<SarifRun>()];
        if (runs.Length == 0)
            return (null, "its report holds no run of a tool");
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
        foreach (SarifResult result in (run.Results ?? []).OfType<SarifResult>().Where(Counts))
        {
            SarifPhysicalLocation? place = result.Locations is [{ } first, ..] ? first.PhysicalLocation : null;
            if (PathOf(run, place?.ArtifactLocation, copy) is not { } path)
                continue;

            (string rule, string said) = Describe(result, run.Tool?.Driver);
            string message = pathInCopy.Replace(said.Replace('\\', '/'), string.Empty);
            yield return new ToolResult(path, Math.Max(0, place?.Region?.StartLine ?? 0), rule, string.Join(' ', message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        }
    }

    /// <summary>Whether the tool stands by a result. Without a kind, it is a failure. The other kinds say that a rule was met, or did not apply.</summary>
    private static bool Counts(SarifResult result)
    {
        bool isSuppressed = result.Suppressions is { Count: > 0 } asked && asked.All(one => one is { Status: null or "accepted" });
        return !isSuppressed && result.Kind is (null or "fail");
    }

    private static (string Rule, string Message) Describe(SarifResult result, SarifDriver? driver)
    {
        string? named = result.RuleId ?? result.Rule?.Id;
        SarifRule? known = driver?.Rules?.ElementAtOrDefault(result.RuleIndex ?? result.Rule?.Index ?? -1)
            ?? (named is null ? null : driver?.Rules?.FirstOrDefault(one => one?.Id == named));
        return (named ?? known?.Id ?? "without a name", TextOf(result.Message, known, driver));
    }

    private static string TextOf(SarifMessage? message, SarifRule? rule, SarifDriver? driver)
    {
        if (message is not { Text: null, Id: { } id })
            return message?.Text ?? string.Empty;

        string text = (rule?.MessageStrings?.GetValueOrDefault(id) ?? driver?.GlobalMessageStrings?.GetValueOrDefault(id))?.Text ?? id;
        IReadOnlyList<string> arguments = message.Arguments ?? [];
        return Place().Replace(text, place => int.TryParse(place.Groups[1].Value, CultureInfo.InvariantCulture, out int at) ? arguments.ElementAtOrDefault(at) ?? place.Value : place.Value);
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
            // A base without an address only leads on to the next one, or says that nobody knows where it is.
            if (folder.Uri?.TrimEnd('/') is { Length: > 0 } start)
                address = $"{start}/{address}";
            name = folder.UriBaseId;
        }

        bool isAbsolute = Uri.TryCreate(address, UriKind.Absolute, out Uri? whole);
        if (isAbsolute && !whole!.IsFile)
            return null;

        // A system can spell the way to its temporary folder in two ways, so only the end of it is compared.
        string path = $"/{(isAbsolute ? whole!.LocalPath : Uri.UnescapeDataString(address)).Replace('\\', '/')}";
        string inCopy = $"/{copy}/";
        int at = path.IndexOf(inCopy, StringComparison.Ordinal);
        return at >= 0 ? WithoutDots(path[(at + inCopy.Length)..]) : isAbsolute ? null : WithoutDots(path);
    }

    /// <summary>The path without <c>.</c> and <c>..</c>, or null when it leads out of the copy.</summary>
    private static string? WithoutDots(string path)
    {
        List<string> parts = [];
        foreach (string part in path.Split('/').Where(part => part is not ("" or ".")))
        {
            if (part != "..")
                parts.Add(part);
            else if (parts.Count == 0)
                return null;
            else
                parts.RemoveAt(parts.Count - 1);
        }

        return string.Join('/', parts);
    }

    [GeneratedRegex(@"\{(\d+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex Place();

    private static bool IsAbsolute(string address) => Uri.TryCreate(address, UriKind.Absolute, out _);
}
