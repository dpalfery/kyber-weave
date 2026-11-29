using System.Globalization;
using System.Text;
using System.Text.Json;
using KyberWeave.Contracts.Docs;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Arbiter;

namespace KyberWeave.Core.Docs.Code;

/// <summary>
/// Answers the three narrow code-location questions over the <c>codegraph</c> command line, in a
/// form and size a model can act on: which symbol is where, who calls it, and its source.
/// </summary>
/// <remarks>
/// <para>
/// The CodeGraph MCP explore tool returns tens of thousands of characters per call, so a narrow
/// question was cheaper to answer with repeated text searches than with the index. These three
/// tools ask the command line instead, parse its JSON in memory and print one line per answer.
/// </para>
/// <para>
/// A response leads with the shared provenance line, never exceeds the caller's character budget,
/// and names what it left out. A list stops between lines; the read tool stops between source lines
/// and says how many it dropped, so nothing cut is mistaken for the end of the symbol.
/// </para>
/// </remarks>
public sealed class CodeLookupService
{
    /// <summary>The character budget a caller gets when it names none.</summary>
    public const int DefaultCharBudget = 4_000;

    /// <summary>The smallest budget a caller can ask for; a smaller value is clamped up to this.</summary>
    public const int MinCharBudget = 1_000;

    /// <summary>The largest budget a caller can ask for; a larger value is clamped down to this.</summary>
    public const int MaxCharBudget = 20_000;

    /// <summary>How many matches a caller gets when it names no limit.</summary>
    public const int DefaultLimit = 20;

    private const int MaxLimit = 100;

    private const string NotInIndexHint = " Try docs_find_code_symbol to check the name.";

    private const string Repair =
        "fix: run: kyber-weave doctor --ensure . to repair the code index, then retry.";

    private readonly string _repositoryRoot;
    private readonly IDocsQueryService _query;
    private readonly ICodeGraphCli _cli;

    /// <summary>Answers for one checkout.</summary>
    /// <param name="repositoryRoot">The checkout whose index answers; the working directory of every query.</param>
    /// <param name="query">Supplies the provenance line every response leads with.</param>
    /// <param name="cli">Runs the narrow <c>codegraph</c> queries.</param>
    public CodeLookupService(string repositoryRoot, IDocsQueryService query, ICodeGraphCli cli)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        _repositoryRoot = repositoryRoot;
        _query = query ?? throw new ArgumentNullException(nameof(query));
        _cli = cli ?? throw new ArgumentNullException(nameof(cli));
    }

    /// <summary>Where a symbol is defined: one line per match with kind, qualified name and file:line.</summary>
    /// <param name="name">The symbol name to search for.</param>
    /// <param name="kind">Narrows the matches to one node kind, or null for every kind.</param>
    /// <param name="limit">The most matches to ask the index for; clamped to 1-100.</param>
    /// <param name="charBudget">The most characters the whole response may contain; clamped to 1000-20000.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The provenance line, then the matching definitions.</returns>
    public async Task<string> FindSymbolAsync(
        string name,
        string? kind,
        int limit,
        int charBudget,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        int budget = ClampBudget(charBudget);
        string provenance = await _query.ProvenanceAsync(cancellationToken).ConfigureAwait(false);

        List<string> arguments = ["query", name, "-j", "-l", ClampLimit(limit).ToString(CultureInfo.InvariantCulture)];
        if (!string.IsNullOrWhiteSpace(kind))
        {
            arguments.Add("-k");
            arguments.Add(kind);
        }

        CliRun run = await RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        if (run.Result is null) return StartFailureResponse(provenance, run.StartFailure);
        CodeGraphCliResult result = run.Result;
        if (Failure(result) is { } failure) return provenance + "\n" + failure;

        List<string> lines;
        try
        {
            lines = ParseQuery(result.StandardOutput);
        }
        catch (Exception exception) when (IsUnparsable(exception))
        {
            return Unparsable(provenance);
        }

        if (lines.Count == 0) return NotInIndex(provenance, name);
        return Fit(provenance, lines, budget, MoreLine);
    }

    /// <summary>Who calls a symbol: its definitions, then production callers before test callers.</summary>
    /// <param name="symbol">The symbol to find callers of.</param>
    /// <param name="file">Narrows the definitions to one file path or suffix, or null for all of them.</param>
    /// <param name="limit">The most callers per definition; clamped to 1-100.</param>
    /// <param name="charBudget">The most characters the whole response may contain; clamped to 1000-20000.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The provenance line, then the definition blocks and their callers.</returns>
    public async Task<string> CallersAsync(
        string symbol,
        string? file,
        int limit,
        int charBudget,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);
        int budget = ClampBudget(charBudget);
        string provenance = await _query.ProvenanceAsync(cancellationToken).ConfigureAwait(false);

        List<string> arguments = ["callers", symbol, "-j", "-l", ClampLimit(limit).ToString(CultureInfo.InvariantCulture)];
        if (!string.IsNullOrWhiteSpace(file))
        {
            arguments.Add("-f");
            arguments.Add(file);
        }

        CliRun run = await RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        if (run.Result is null) return StartFailureResponse(provenance, run.StartFailure);
        CodeGraphCliResult result = run.Result;
        if (Failure(result) is { } failure) return provenance + "\n" + failure;
        if (LooksNotFound(result.StandardOutput)) return NotInIndex(provenance, symbol);

        CallersAnswer answer;
        try
        {
            answer = ParseCallers(result.StandardOutput);
        }
        catch (Exception exception) when (IsUnparsable(exception))
        {
            return Unparsable(provenance);
        }

        if (answer.Definitions.Count == 0) return NotInIndex(provenance, symbol);
        return Fit(provenance, answer.Lines(symbol), budget, MoreLine);
    }

    /// <summary>One symbol's location and line-numbered source, with the follow-on trail removed.</summary>
    /// <param name="symbol">The symbol to read.</param>
    /// <param name="file">Disambiguates the symbol to one file, or null.</param>
    /// <param name="charBudget">The most characters the whole response may contain; clamped to 1000-20000.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The provenance line, the location line and a fenced, line-numbered source block.</returns>
    public async Task<string> ReadSymbolAsync(
        string symbol,
        string? file,
        int charBudget,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);
        int budget = ClampBudget(charBudget);
        string provenance = await _query.ProvenanceAsync(cancellationToken).ConfigureAwait(false);

        List<string> arguments = ["node", symbol];
        if (!string.IsNullOrWhiteSpace(file))
        {
            arguments.Add("-f");
            arguments.Add(file);
        }

        CliRun run = await RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        if (run.Result is null) return StartFailureResponse(provenance, run.StartFailure);
        CodeGraphCliResult result = run.Result;
        if (Failure(result) is { } failure) return provenance + "\n" + failure;
        if (LooksNotFound(result.StandardOutput)) return NotInIndex(provenance, symbol);

        NodeAnswer? answer = ParseNode(result.StandardOutput);
        if (answer is null) return Unparsable(provenance);
        return FitSource(provenance, answer, budget);
    }

    private async Task<CliRun> RunAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        try
        {
            return new CliRun(
                await _cli.RunAsync(_repositoryRoot, arguments, cancellationToken).ConfigureAwait(false),
                null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The port reports a failed start as a result; a host that throws instead is still
            // answered with the same tool-failure shape rather than a broken tool call.
            return new CliRun(null, OneLine(exception.Message));
        }
    }

    private static string? Failure(CodeGraphCliResult result)
    {
        if (result.TimedOut)
            return Block("codegraph did not finish in its time limit");

        if (result.ExitCode != 0)
        {
            string detail = OneLine(string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError);
            return Block(detail.Length == 0
                ? $"codegraph exited with code {result.ExitCode.ToString(CultureInfo.InvariantCulture)}"
                : $"codegraph exited with code {result.ExitCode.ToString(CultureInfo.InvariantCulture)}: {detail}");
        }

        return null;
    }

    private static string StartFailureResponse(string provenance, string? startFailure) =>
        provenance + "\n" + Block("codegraph could not be started: " + (string.IsNullOrWhiteSpace(startFailure) ? "unknown error" : startFailure));

    private static string Block(string reason) =>
        string.Join(
            '\n',
            ReturnStatus.ToolFailureLine,
            "tool: codegraph",
            "reason: " + OneLine(reason),
            Repair);

    private string NotInIndex(string provenance, string name) =>
        provenance
        + "\nNo symbol named '"
        + name
        + "' in the code index."
        + NotInIndexHint;

    private static string Unparsable(string provenance) =>
        provenance
        + "\n"
        + Block("codegraph returned output that could not be read as JSON.");

    private static bool IsUnparsable(Exception exception) =>
        exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException;

    private static bool LooksNotFound(string output)
    {
        // Both the callers and the node command answer an unknown name with a plain first line
        // beginning `Symbol "…"` (callers prefixes a marker) and ending "not found". Reading only
        // that first line keeps a source file that happens to contain the phrase from being
        // mistaken for a missing symbol.
        string firstLine = output.TrimStart().Split('\n', 2)[0].TrimEnd('\r');
        bool namesMissingSymbol = firstLine.StartsWith("Symbol \"", StringComparison.Ordinal)
            || firstLine.StartsWith("ℹ Symbol \"", StringComparison.Ordinal);
        return namesMissingSymbol && firstLine.Contains("not found", StringComparison.Ordinal);
    }

    private static int ClampBudget(int charBudget) => Math.Clamp(charBudget, MinCharBudget, MaxCharBudget);

    private static int ClampLimit(int limit) => Math.Clamp(limit, 1, MaxLimit);

    private static string OneLine(string text) =>
        string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static string MoreLine(int remaining) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"… {remaining} more; raise charBudget or narrow with file/limit.");

    /// <summary>Fits as many whole lines as the budget allows, then names how many were dropped.</summary>
    private static string Fit(string provenance, IReadOnlyList<string> lines, int budget, Func<int, string> more)
    {
        string full = provenance + "\n" + string.Join('\n', lines);
        if (full.Length <= budget) return full;

        for (int shown = lines.Count - 1; shown > 0; shown--)
        {
            string candidate = provenance
                + "\n"
                + string.Join('\n', lines.Take(shown))
                + "\n"
                + more(lines.Count - shown);
            if (candidate.Length <= budget) return candidate;
        }

        // Not even one line plus the note fits: answer with the note alone rather than a cut line.
        string onlyNote = provenance + "\n" + more(lines.Count);
        return onlyNote.Length <= budget ? onlyNote : provenance;
    }

    /// <summary>Fits whole source lines into the budget and says how many were left out.</summary>
    private static string FitSource(string provenance, NodeAnswer answer, int budget)
    {
        static string Compose(string provenance, NodeAnswer answer, int shown)
        {
            StringBuilder text = new(provenance);
            text.Append('\n').Append(answer.Location).Append('\n').Append('\n').Append(answer.OpeningFence);
            for (int index = 0; index < shown; index++)
                text.Append('\n').Append(answer.Source[index]);
            text.Append('\n').Append("```");
            if (shown < answer.Source.Count)
            {
                text.Append(CultureInfo.InvariantCulture, $"\n… {answer.Source.Count - shown} more lines left out; raise charBudget.");
            }

            return text.ToString();
        }

        string full = Compose(provenance, answer, answer.Source.Count);
        if (full.Length <= budget) return full;

        for (int shown = answer.Source.Count - 1; shown >= 0; shown--)
        {
            string candidate = Compose(provenance, answer, shown);
            if (candidate.Length <= budget) return candidate;
        }

        return provenance;
    }

    private static List<string> ParseQuery(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException("a symbol query returns an array");

        List<string> lines = [];
        HashSet<(string, string, int)> seen = [];
        foreach (JsonElement entry in document.RootElement.EnumerateArray())
        {
            JsonElement node = entry.GetProperty("node");
            string kind = node.GetProperty("kind").GetString() ?? string.Empty;
            string qualifiedName = node.GetProperty("qualifiedName").GetString() ?? string.Empty;
            string filePath = node.GetProperty("filePath").GetString() ?? string.Empty;
            int startLine = node.GetProperty("startLine").GetInt32();
            if (!seen.Add((qualifiedName, filePath, startLine))) continue;
            lines.Add($"{kind} {qualifiedName} — {filePath}:{startLine.ToString(CultureInfo.InvariantCulture)}");
        }

        return lines;
    }

    private static CallersAnswer ParseCallers(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        bool ambiguous = root.TryGetProperty("ambiguous", out JsonElement ambiguousValue)
            && ambiguousValue.ValueKind == JsonValueKind.True;

        List<CallersDefinition> definitions = [];
        if (root.TryGetProperty("definitions", out JsonElement definitionsValue)
            && definitionsValue.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement entry in definitionsValue.EnumerateArray())
            {
                JsonElement definition = entry.GetProperty("definition");
                string qualifiedName = definition.GetProperty("qualifiedName").GetString() ?? string.Empty;
                string filePath = definition.GetProperty("filePath").GetString() ?? string.Empty;
                int startLine = definition.GetProperty("startLine").GetInt32();

                List<Caller> callers = [];
                if (entry.TryGetProperty("callers", out JsonElement callersValue)
                    && callersValue.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement caller in callersValue.EnumerateArray())
                    {
                        callers.Add(new Caller(
                            caller.GetProperty("kind").GetString() ?? string.Empty,
                            caller.GetProperty("name").GetString() ?? string.Empty,
                            caller.GetProperty("filePath").GetString() ?? string.Empty,
                            caller.GetProperty("startLine").GetInt32()));
                    }
                }

                definitions.Add(new CallersDefinition(qualifiedName, filePath, startLine, callers));
            }
        }

        return new CallersAnswer(ambiguous, definitions);
    }

    private static NodeAnswer? ParseNode(string text)
    {
        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        int location = Array.FindIndex(lines, line => line.StartsWith("**Location:**", StringComparison.Ordinal));
        int opening = Array.FindIndex(lines, line => line.StartsWith("```", StringComparison.Ordinal));
        if (location < 0 || opening < 0) return null;

        int closing = Array.FindIndex(lines, opening + 1, line => line.StartsWith("```", StringComparison.Ordinal));
        if (closing < 0) return null;

        return new NodeAnswer(
            lines[location],
            lines[opening],
            [.. lines[(opening + 1)..closing]]);
    }

    private static bool IsTestPath(string path)
    {
        string[] segments = path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(segment => segment.Equals("tests", StringComparison.OrdinalIgnoreCase)
            || segment.Equals("test", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return path.EndsWith("Tests.cs", StringComparison.Ordinal)
            || path.EndsWith(".test.ts", StringComparison.Ordinal)
            || path.EndsWith(".spec.ts", StringComparison.Ordinal);
    }

    private sealed record Caller(string Kind, string Name, string FilePath, int StartLine);

    private sealed record CliRun(CodeGraphCliResult? Result, string? StartFailure);

    private sealed record CallersDefinition(
        string QualifiedName,
        string FilePath,
        int StartLine,
        IReadOnlyList<Caller> Callers);

    private sealed record CallersAnswer(bool Ambiguous, IReadOnlyList<CallersDefinition> Definitions)
    {
        public List<string> Lines(string symbol)
        {
            List<string> lines = [];
            if (Ambiguous)
            {
                lines.Add(
                    $"ambiguous: more than one definition matches '{symbol}'; pass file to choose one.");
            }

            foreach (CallersDefinition definition in Definitions)
            {
                lines.Add(
                    $"definition: {definition.QualifiedName} — {definition.FilePath}:{definition.StartLine.ToString(CultureInfo.InvariantCulture)}");

                foreach (Caller caller in definition.Callers.Where(caller => !IsTestPath(caller.FilePath)))
                    lines.Add(Format(caller));

                Caller[] tests = [.. definition.Callers.Where(caller => IsTestPath(caller.FilePath))];
                if (tests.Length > 0)
                {
                    lines.Add("tests:");
                    foreach (Caller caller in tests) lines.Add(Format(caller));
                }
            }

            return lines;
        }

        private static string Format(Caller caller) =>
            $"{caller.Kind} {caller.Name} — {caller.FilePath}:{caller.StartLine.ToString(CultureInfo.InvariantCulture)}";
    }

    private sealed record NodeAnswer(string Location, string OpeningFence, IReadOnlyList<string> Source);
}
