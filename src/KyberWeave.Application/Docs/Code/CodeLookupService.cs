using System.Globalization;
using System.Text;
using System.Text.Json;
using KyberWeave.Contracts.Docs;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Arbiter;
using KyberWeave.Domain.Docs;
using KyberWeave.Domain.Processes;

namespace KyberWeave.Core.Docs.Code;

/// <summary>
/// Answers narrow code questions over the <c>codegraph</c> command line, in a form and size a model
/// can act on: which symbol is where, who calls it, and its source.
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
public sealed partial class CodeLookupService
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

    // Every caller is asked for, whatever the caller's limit, so a linked line past the limit is not
    // mistaken for one the index missed. Only when that fails are as many as the limit read.
    private const string AllCallers = "100000";

    private const int MaxMentionSourceLength = 160;

    private const int MaxOtherMentionLines = 10;

    private const int MaxSummaryNameLength = 80;

    private const int MaxSummaryDetailLength = 300;

    private const string NotInIndexHint = " Try code_find_symbol_definition to check the name.";

    private const string LocationPrefix = "**Location:**";

    private const string OtherWorktreeWarning =
        "\nThis comes from another worktree's index and may differ from this checkout; run: kyber-weave doctor --ensure . to index this one.";

    private const string Repair =
        "fix: run: kyber-weave doctor --ensure . to repair the code index, then retry.";

    private static readonly TimeSpan GitGrepTimeout = TimeSpan.FromSeconds(30);

    private const string DefinitionQueryLimit = "200";

    // A member name shared by many types matches thousands of files in a large repository. The
    // caps bound the reads a single query can trigger; what they skip is reported, never dropped.
    private const int MaxCandidateFiles = 400;

    private const long MaxCandidateFileBytes = 1_048_576;

    // CodeGraph indexes properties and fields separately; a repository may name the member either
    // way, and more than fifty properties can share a name, so the query asks for one kind at a time.
    private static readonly string[] MemberQueryKinds = ["property", "field"];

    private static readonly string[] SourceGlobs =
        ["*.cs", "*.ts", "*.tsx", "*.js", "*.py", "*.go", "*.java"];

    private readonly string _repositoryRoot;
    private readonly IDocsQueryService _query;
    private readonly ICodeGraphCli _cli;
    private readonly IFileSystem _files;
    private readonly IProcessRunner _processRunner;

    /// <summary>Answers for one checkout.</summary>
    /// <param name="repositoryRoot">The checkout whose index answers; the working directory of every query.</param>
    /// <param name="query">Supplies the provenance line every response leads with, and the documents that cite a symbol.</param>
    /// <param name="cli">Runs the narrow <c>codegraph</c> queries.</param>
    /// <param name="files">Reads a candidate file when a write is derived from text.</param>
    /// <param name="processRunner">Runs the <c>git grep</c> fallback that finds candidate files when CodeGraph names none.</param>
    public CodeLookupService(
        string repositoryRoot,
        IDocsQueryService query,
        ICodeGraphCli cli,
        IFileSystem files,
        IProcessRunner processRunner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        _repositoryRoot = repositoryRoot;
        _query = query ?? throw new ArgumentNullException(nameof(query));
        _cli = cli ?? throw new ArgumentNullException(nameof(cli));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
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
        if (name.StartsWith('-')) return provenance + "\n" + RejectedName("symbol");

        List<string> arguments = ["query", "-j", "-l", ClampLimit(limit).ToString(CultureInfo.InvariantCulture)];
        if (!string.IsNullOrWhiteSpace(kind))
        {
            arguments.Add("-k");
            arguments.Add(kind);
        }

        arguments.Add("--");
        arguments.Add(name);

        CliRun run = await RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        if (run.Result is null) return StartFailureResponse(provenance, run.StartFailure);
        CodeGraphCliResult result = run.Result;
        string? narrower = Pass(string.IsNullOrWhiteSpace(kind) ? "kind" : null, ClampLimit(limit) > 1 ? "a smaller limit" : null);
        if (Failure(result, narrower) is { } failure) return provenance + "\n" + failure;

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
        return Fit(provenance, lines, budget, narrower);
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
        if (symbol.StartsWith('-')) return provenance + "\n" + RejectedName("symbol");

        string? path = IndexPath(file);
        int shown = ClampLimit(limit);
        Task<CliRun> ListAsync(string most) => RunAsync(
            ["callers", "-j", "-l", most, .. path is null ? Array.Empty<string>() : ["-f", path], "--", symbol],
            cancellationToken);

        CliRun run = await ListAsync(AllCallers).ConfigureAwait(false);

        // For a symbol with thousands of callers, listing them all can take too long or return too much. The ones to
        // show can still be listed.
        bool tooMany = run.Result is { OutputLimitExceeded: true } or { TimedOut: true };
        if (tooMany) run = await ListAsync(shown.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        if (run.Result is null) return StartFailureResponse(provenance, run.StartFailure);
        CodeGraphCliResult result = run.Result;
        string? Narrower(bool severalFiles, bool severalNames) => Pass(
            path is null && severalFiles ? "file" : null,
            !IsQualified(symbol) && severalNames ? "a qualified name" : null,
            shown > 1 ? "a smaller limit" : null);
        if (Failure(result, Narrower(severalFiles: true, severalNames: true)) is { } failure) return provenance + "\n" + failure;
        if (LooksNotFound(result.StandardOutput)) return NotInIndex(provenance, symbol);

        CallersAnswer answer;
        try
        {
            answer = ParseCallers(result.StandardOutput, path);
        }
        catch (Exception exception) when (IsUnparsable(exception))
        {
            return Unparsable(provenance);
        }

        if (answer.Definitions.Count == 0) return NotInIndex(provenance, symbol);

        UnlinkedUses unlinked = await UnlinkedUsesAsync(
            symbol,
            answer.Definitions.Select(definition => new SourceLocation(definition.FilePath, definition.StartLine)),
            answer.LinkedLines(),
            linkedIsPartial: tooMany && answer.Definitions.Any(definition => definition.Total > definition.Callers.Count),
            path is not null,
            shown,
            "callers",
            cancellationToken).ConfigureAwait(false);
        string[] note = answer.InFile ? [] : [NotInFile(symbol, file)];
        string? narrower = Narrower(
            Several(answer.Definitions.Select(definition => definition.FilePath)),
            Several(answer.Definitions.Select(definition => definition.QualifiedName)));
        string countLines = answer.CountLines(shown);
        string tail = countLines.Length == 0 ? unlinked.Summary : countLines + "\n" + unlinked.Summary;
        return FitWithTail(provenance, [.. note, .. answer.Lines(symbol, shown), .. unlinked.Lines], tail, budget, narrower);
    }

    /// <summary>One symbol's location and line-numbered source, with the follow-on trail removed.</summary>
    /// <param name="symbol">The symbol to read.</param>
    /// <param name="file">Disambiguates the symbol to one file, or null.</param>
    /// <param name="charBudget">The most characters the whole response may contain; clamped to 1000-20000.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>
    /// The provenance line, the location line and a fenced, line-numbered source block; or, for a type with members
    /// whose source does not fit the budget or cannot be read, its member list and how to read one member.
    /// </returns>
    public async Task<string> ReadSymbolAsync(
        string symbol,
        string? file,
        int charBudget,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);
        int budget = ClampBudget(charBudget);
        string provenance = await _query.ProvenanceAsync(cancellationToken).ConfigureAwait(false);
        if (symbol.StartsWith('-')) return provenance + "\n" + RejectedName("symbol");

        List<string> arguments = ["node"];
        string? given = file;
        file = IndexPath(file);
        if (file is not null)
        {
            NodeFile narrowed = await NodeFileAsync(symbol, file, cancellationToken).ConfigureAwait(false);
            if (narrowed.Ambiguous.Count > 1)
            {
                return provenance + "\n"
                    + $"ambiguous: more than one file named '{file}' defines '{symbol}'; pass the path to choose one: "
                    + string.Join(", ", narrowed.Ambiguous);
            }

            file = narrowed.Path;
            arguments.Add("-f");
            arguments.Add(file);
        }

        arguments.Add("--");
        arguments.Add(symbol);

        CliRun run = await RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        if (run.Result is null) return StartFailureResponse(provenance, run.StartFailure);
        CodeGraphCliResult result = run.Result;
        string? narrower = Pass(file is null ? "file" : null);
        if (Failure(result, narrower) is { } failure) return provenance + "\n" + failure;
        if (LooksNotFound(result.StandardOutput)) return NotInIndex(provenance, symbol);
        if (IsOtherWorktreeNotice(result.StandardOutput) && LooksNotFound(result.StandardOutput.Split('\n', 2)[^1]))
            return NotInIndex(provenance, symbol) + OtherWorktreeWarning;

        NodeAnswer? answer = ParseNode(result.StandardOutput, file);
        if (StaleFile(result.StandardOutput, file) is not null
            && await SyncIndexAsync(cancellationToken).ConfigureAwait(false))
        {
            // CodeGraph omits the body of a symbol whose file changed after indexing, or prints the whole file when
            // it is small. One sync picks the change up.
            CliRun retry = await RunAsync(arguments, cancellationToken).ConfigureAwait(false);
            if (retry.Result is null) return StartFailureResponse(provenance, retry.StartFailure);
            if (Failure(retry.Result, narrower) is { } retryFailure) return provenance + "\n" + retryFailure;

            result = retry.Result;
            if (LooksNotFound(result.StandardOutput)) return NotInIndex(provenance, symbol);
            answer = ParseNode(result.StandardOutput, file);
        }

        // Anything but source CodeGraph printed in full would be read from the file by the indexed line numbers.
        if ((answer is null || answer.Members.Count > 0 || answer.Cut) && StaleFile(result.StandardOutput, file) is { } stale)
        {
            return provenance + "\n"
                + $"{stale} changed after it was indexed, so the lines indexed for '{symbol}' may now hold other code, "
                + "and a sync did not refresh it. Run: kyber-weave doctor --ensure . to repair the code index, then retry.";
        }

        if (answer is null)
        {
            return provenance + "\n" + Block(
                $"codegraph node returned neither the source nor the members of '{symbol}', so its answer could not be read.");
        }

        if (file is not null && PathRank(answer.FilePath, file) == 0)
        {
            answer = answer with
            {
                Location = answer.Location + $"\nNo definition of '{symbol}' is in '{given}', so this is one in another file.",
            };
        }

        return await FitNodeAsync(provenance, symbol, answer, budget, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Fits the symbol's whole source into the budget. CodeGraph answers a type with its member list instead of
    /// its source, and cuts any answer over 15,000 characters; the source is then read from the file. A type with
    /// members that still does not fit is answered by its member list, which says more than its first lines would.
    /// </summary>
    private async Task<string> FitNodeAsync(
        string provenance,
        string symbol,
        NodeAnswer answer,
        int budget,
        CancellationToken cancellationToken)
    {
        bool outlined = answer.Members.Count > 0;
        NodeAnswer? whole = outlined || answer.Cut
            ? await SourceFromFileAsync(symbol, answer, cancellationToken).ConfigureAwait(false)
            : answer;

        // A same-named definition inside a type is its constructor. Without the source, the type reaches at least its
        // last member. CodeGraph cuts only the end of its output, so a cut list is never followed by another definition.
        int lastLine = outlined && whole is null ? LastMemberLine(answer) : answer.Line + (whole ?? answer).Source.Count - 1;
        string location = answer.Location + OtherDefinitions(answer, lastLine);
        if (answer.FromAnotherWorktree) location += OtherWorktreeWarning;

        if (!outlined)
        {
            if (whole is null)
            {
                location += string.Create(
                    CultureInfo.InvariantCulture,
                    $"\nCodeGraph cut this source; read {answer.FilePath} from line {lastLine + 1} for the rest.");
            }

            return FitSource(provenance, (whole ?? answer) with { Location = location }, budget);
        }

        string reason = $"The source could not be read from {answer.FilePath}:";
        if (whole is not null)
        {
            string source = FitSource(provenance, whole with { Location = location }, int.MaxValue);
            if (source.Length <= budget) return source;

            int roomy = Math.Min(((source.Length / 500) + 1) * 500, MaxCharBudget);
            reason = source.Length > MaxCharBudget
                ? string.Create(CultureInfo.InvariantCulture, $"The source is {whole.Source.Count} lines, more than the largest charBudget holds:")
                : string.Create(CultureInfo.InvariantCulture, $"The source is {whole.Source.Count} lines: pass charBudget {roomy} for all of it, or");
        }

        return FitWithTail(
            provenance,
            [location, string.Empty, .. answer.Members],
            $"{reason} read one member, for example symbol '{symbol}.{ExampleMember(answer)}'.",
            budget);
    }

    /// <summary>The symbol's source read from its file, or null when the index or the file does not give it.</summary>
    private async Task<NodeAnswer?> SourceFromFileAsync(
        string symbol,
        NodeAnswer answer,
        CancellationToken cancellationToken)
    {
        // Another worktree's line numbers do not describe this checkout's file.
        if (answer.FromAnotherWorktree || answer.Kind.Length == 0) return null;

        CliRun lookup = await RunAsync(
            ["query", "-j", "-l", DefinitionQueryLimit, "-k", answer.Kind, "--", symbol],
            cancellationToken).ConfigureAwait(false);
        if (lookup.Result is not { ExitCode: 0, TimedOut: false } result) return null;

        try
        {
            if (ParseSourceRange(result.StandardOutput, answer) is not { } range
                || !TryResolveContainedFile(answer.FilePath, out string fullPath)
                || _files.GetLength(fullPath) > MaxCandidateFileBytes)
            {
                return null;
            }

            // CodeGraph counts lines by '\n' alone, so any other separator must not shift the numbers.
            string[] lines = _files.ReadAllText(fullPath).Split('\n');
            if (answer.Line < 1 || range.EndLine < answer.Line || range.EndLine > lines.Length) return null;

            return answer with
            {
                OpeningFence = "```" + range.Language,
                Source = [.. lines[(answer.Line - 1)..range.EndLine].Select((line, index) =>
                    string.Create(CultureInfo.InvariantCulture, $"{answer.Line + index}\t{line.TrimEnd('\r')}"))]
            };
        }
        catch (Exception exception) when (IsUnparsable(exception)
                                              || exception is IOException or UnauthorizedAccessException
                                                  or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// The lines naming a symbol's other definitions, or nothing when the answer shows the only one. Passing a file
    /// answers with the first definition in it, so it reaches a definition for certain only when that is the one
    /// definition in a file other than the one already shown.
    /// </summary>
    private static string OtherDefinitions(NodeAnswer answer, int lastLine)
    {
        bool IsShownFile(string path) => string.Equals(path, answer.FilePath, StringComparison.Ordinal);

        ILookup<bool, string> others = answer.Others
            .Distinct()
            .Where(other => !IsShownFile(other.FilePath) || other.Line < answer.Line || other.Line > lastLine)
            .GroupBy(other => other.FilePath, StringComparer.Ordinal)
            .SelectMany(file => file.Select(other => (
                FileReachesIt: !IsShownFile(file.Key) && file.Count() == 1,
                Position: string.Create(CultureInfo.InvariantCulture, $"{other.FilePath}:{other.Line}"))))
            .ToLookup(other => other.FileReachesIt, other => other.Position);

        string text = string.Empty;
        if (others[true].Any())
            text += $"\nAlso defined at {FirstFew([.. others[true]])}; pass file to read one in another file.";
        if (others[false].Any())
        {
            text += $"\nAlso defined at {FirstFew([.. others[false]])}; "
                + "file cannot choose between definitions in one file, so read the file from the line you need.";
        }

        return text;
    }

    /// <summary>The last line a listed member starts on, or the type's own line when none has one.</summary>
    private static int LastMemberLine(NodeAnswer answer) =>
        answer.Members.Select(line => ParsePosition(line).Line).Append(answer.Line).Max();

    /// <summary>A member to show in the hint: the first that is not the type's constructor.</summary>
    private static string ExampleMember(NodeAnswer answer)
    {
        string[] names = [.. answer.Members
            .Where(line => line.StartsWith("- ", StringComparison.Ordinal) && line.Contains(" (", StringComparison.Ordinal))
            .Select(line => line[2..line.IndexOf(" (", StringComparison.Ordinal)])];
        return names.FirstOrDefault(name => !string.Equals(name, answer.Name, StringComparison.Ordinal))
            ?? names.FirstOrDefault()
            ?? "<member>";
    }

    /// <summary>
    /// The file a <c>codegraph node</c> answer says changed on disk after indexing, or null when it says none did.
    /// Only one definition is answered, so a change to another definition's file is not reported.
    /// </summary>
    private static string? StaleFile(string output, string? file)
    {
        string[] lines = output.ReplaceLineEndings("\n").Split('\n');
        foreach (string line in lines[AnsweredDefinition(lines, file)])
        {
            // The notice is a quote; source that happens to contain the phrase is numbered.
            if (!line.StartsWith("> ", StringComparison.Ordinal)) continue;

            int marker = line.IndexOf("changed on disk after it was last indexed", StringComparison.Ordinal);
            if (marker < 0) continue;

            int open = line.IndexOf('`', StringComparison.Ordinal);
            int close = open < 0 ? -1 : line.IndexOf('`', open + 1);
            return open >= 0 && close > open && close < marker ? line[(open + 1)..close] : "a file";
        }

        return null;
    }

    /// <summary>Brings the index up to date with the checkout once: <c>codegraph sync -q &lt;root&gt;</c>.</summary>
    private async Task<bool> SyncIndexAsync(CancellationToken cancellationToken)
    {
        try
        {
            ProcessRunResult result = await _processRunner.RunAsync(
                new ProcessRunRequest
                {
                    Program = "codegraph",
                    Arguments = ["sync", "-q", _repositoryRoot],
                    WorkingDirectory = _repositoryRoot,
                    Timeout = GitGrepTimeout,
                },
                cancellationToken).ConfigureAwait(false);
            return !result.TimedOut && result.ExitCode == 0;
        }
        catch (Exception exception) when (exception is IOException or System.ComponentModel.Win32Exception
                                              or InvalidOperationException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>What breaks if a symbol changes: its dependents, the tests among them, and the documents that cite it.</summary>
    /// <param name="symbol">The symbol to change.</param>
    /// <param name="file">Narrows the definitions to one file path or suffix, or null for all of them.</param>
    /// <param name="depth">How many caller hops to follow; clamped to 1-3.</param>
    /// <param name="charBudget">The most characters the whole response may contain; clamped to 1000-20000.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The provenance line, then the dependent and document sections.</returns>
    public async Task<string> ImpactAsync(
        string symbol,
        string? file,
        int depth,
        int charBudget,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);
        int budget = ClampBudget(charBudget);
        string provenance = await _query.ProvenanceAsync(cancellationToken).ConfigureAwait(false);
        if (symbol.StartsWith('-')) return provenance + "\n" + RejectedName("symbol");

        string? path = IndexPath(file);
        List<string> arguments = ["impact", "-j"];
        if (path is not null)
        {
            arguments.Add("-f");
            arguments.Add(path);
        }

        int hops = Math.Clamp(depth, 1, 3);
        arguments.Add("-d");
        arguments.Add(hops.ToString(CultureInfo.InvariantCulture));
        arguments.Add("--");
        arguments.Add(symbol);

        CliRun run = await RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        if (run.Result is null) return StartFailureResponse(provenance, run.StartFailure);
        CodeGraphCliResult result = run.Result;
        string? Narrower(bool severalFiles) => Pass(
            path is null && severalFiles ? "file" : null,
            hops > 1 ? "a smaller depth" : null);
        if (Failure(result, Narrower(severalFiles: true)) is { } failure) return provenance + "\n" + failure;
        if (LooksNotFound(result.StandardOutput)) return NotInIndex(provenance, symbol);

        ImpactAnswer answer;
        try
        {
            answer = ParseImpact(result.StandardOutput, path);
        }
        catch (Exception exception) when (IsUnparsable(exception))
        {
            return Unparsable(provenance);
        }

        if (!answer.Found) return NotInIndex(provenance, symbol);

        List<string> lines = answer.InFile ? [] : [NotInFile(symbol, file)];
        Dependent[] production = [.. answer.Dependents.Where(dependent => !IsTestPath(dependent.FilePath))];
        Dependent[] tests = [.. answer.Dependents.Where(dependent => IsTestPath(dependent.FilePath))];

        if (production.Length == 0)
        {
            lines.Add((tests.Length > 0 ? "production dependents" : "dependents") + ": none linked by the index");
        }
        else
        {
            lines.Add("dependents:");
            lines.AddRange(production.Select(Format));
        }

        if (tests.Length > 0)
        {
            lines.Add("tests:");
            lines.AddRange(tests.Select(Format));
        }

        lines.Add("documents:");
        IReadOnlyList<string> documents = await CitingDocumentsAsync(symbol, cancellationToken).ConfigureAwait(false);
        lines.AddRange(documents.Count == 0 ? ["none"] : documents);

        UnlinkedUses unlinked = await UnlinkedUsesAsync(
            symbol,
            answer.Definitions,
            answer.LinkedLines,
            linkedIsPartial: false,
            path is not null,
            DefaultLimit,
            "dependents",
            cancellationToken).ConfigureAwait(false);
        return FitWithTail(provenance, [.. lines, .. unlinked.Lines], unlinked.Summary, budget, Narrower(Several(answer.Definitions.Select(definition => definition.FilePath))));
    }

    /// <summary>
    /// The source lines that name <paramref name="symbol"/> and are missing from the list the index
    /// gave, with a summary that always says what the text search did or could not do.
    /// </summary>
    private async Task<UnlinkedUses> UnlinkedUsesAsync(
        string symbol,
        IEnumerable<SourceLocation> definitions,
        IEnumerable<SourceLocation> linked,
        bool linkedIsPartial,
        bool narrowed,
        int fileLimit,
        string listName,
        CancellationToken cancellationToken)
    {
        string name = MemberWriteScanner.SimpleTypeName(symbol);
        string shownName = Clip(name, MaxSummaryNameLength);
        if (!SymbolMentionScanner.IsIdentifier(name))
            return new UnlinkedUses([], $"Uses the index did not link were not searched: '{shownName}' is not a plain identifier.");

        List<SourceLocation> defining = [.. definitions];
        IReadOnlyList<string> extensions = SymbolMentionScanner.Extensions(defining.Select(definition => definition.FilePath));
        if (extensions.Count == 0)
        {
            return new UnlinkedUses(
                [],
                $"Uses the index did not link were not searched: no file that defines '{shownName}' has an extension to search by.");
        }

        // A line linked to a same-named symbol elsewhere is known, so it is not a missing use. A file or a
        // qualified name leaves those symbols out of the first answer, so they are asked for here, unless the
        // callers of fewer symbols were already too many to list.
        bool othersLeftOut = !linkedIsPartial && (narrowed || IsQualified(symbol));
        Task<CallersAnswer?> everyCaller = othersLeftOut
            ? EveryCallerAsync(name, cancellationToken)
            : Task.FromResult<CallersAnswer?>(null);
        Task<GitGrepOutput> search = GitGrepAsync(
            ["--untracked", "-n", "-z", "-I", "-w", "-F", "-e", name, "--", .. extensions.Select(extension => ":(icase)*" + extension)],
            cancellationToken);
        await Task.WhenAll(everyCaller, search).ConfigureAwait(false);
        CallersAnswer? everywhere = await everyCaller.ConfigureAwait(false);
        GitGrepOutput grep = await search.ConfigureAwait(false);
        if (grep.Failure is { } failure)
        {
            return new UnlinkedUses(
                [],
                $"Uses the index did not link are missing from this answer: {Clip(failure, MaxSummaryDetailLength)}.");
        }

        HashSet<SourceLocation> known = [.. linked];
        if (everywhere is not null)
        {
            known.UnionWith(everywhere.LinkedLines());
            defining.AddRange(everywhere.Definitions.Select(definition =>
                new SourceLocation(definition.FilePath, definition.StartLine)));
        }

        IReadOnlyList<SymbolMention> mentions;
        try
        {
            mentions = SymbolMentionScanner.Unlinked(name, SymbolMentionScanner.Parse(grep.Text), known, defining);
        }
        catch (Exception exception) when (exception is FormatException or TimeoutException)
        {
            string reason = exception is TimeoutException ? $"a line that names '{shownName}' took too long to check" : exception.Message;
            return new UnlinkedUses([], $"Uses the index did not link are missing from this answer: {reason}.");
        }

        // Another language can define the same name, so the answer covers only the files that were searched.
        string searched = $"Text search of {string.Join(", ", extensions)} files:";
        if (mentions.Count == 0)
            return new UnlinkedUses([], $"{searched} no other source line names '{shownName}'.");

        IGrouping<string, SymbolMention>[] files =
        [
            .. mentions
                .GroupBy(mention => mention.Location.FilePath, StringComparer.Ordinal)
                .OrderBy(group => IsTestPath(group.Key))
        ];
        List<string> lines = [$"not in the list above, found by text search for '{shownName}':"];
        lines.AddRange(files.Take(fileLimit).Select(Format));
        if (files.Length > fileLimit)
        {
            lines.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"… {files.Length - fileLimit} more files."));
        }

        return new UnlinkedUses(
            lines,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{searched} {mentions.Count} more line(s) in {files.Length} file(s) name '{shownName}' and are not among the {listName} above. Another symbol can share the name: read them before calling '{shownName}' unused.")
            + (linkedIsPartial
                ? " codegraph could not list every caller, so lines of the callers left out can be included."
                : string.Empty)
            + (othersLeftOut && everywhere is null
                ? " codegraph could not list the callers of every symbol with this name, so their lines can be included."
                : string.Empty));
    }

    private async Task<CallersAnswer?> EveryCallerAsync(string name, CancellationToken cancellationToken)
    {
        CliRun run = await RunAsync(["callers", "-j", "-l", AllCallers, "--", name], cancellationToken).ConfigureAwait(false);
        if (run.Result is not { } result || Failure(result) is not null) return null;
        try
        {
            return ParseCallers(result.StandardOutput);
        }
        catch (Exception exception) when (IsUnparsable(exception))
        {
            return null;
        }
    }

    private static string Format(IGrouping<string, SymbolMention> file)
    {
        SymbolMention first = file.First();
        string source = Clip(first.Source, MaxMentionSourceLength);
        int[] rest = [.. file.Skip(1).Select(mention => mention.Location.Line)];
        if (rest.Length == 0)
            return string.Create(CultureInfo.InvariantCulture, $"{file.Key}:{first.Location.Line}  {source}");

        string others = string.Join(
            ", ",
            rest.Take(MaxOtherMentionLines).Select(line => line.ToString(CultureInfo.InvariantCulture)));
        string extra = rest.Length > MaxOtherMentionLines
            ? string.Create(CultureInfo.InvariantCulture, $" and {rest.Length - MaxOtherMentionLines} more")
            : string.Empty;
        return string.Create(CultureInfo.InvariantCulture, $"{file.Key}:{first.Location.Line}  {source}  (also lines {others}{extra})");
    }

    /// <summary>The call path among two to four named symbols, without their source.</summary>
    /// <param name="symbols">The two to four symbols to connect; any other count is refused.</param>
    /// <param name="charBudget">The most characters the whole response may contain; clamped to 1000-20000.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The provenance line, then the flow, or each symbol's location when no path exists.</returns>
    public async Task<string> TraceCallPathAsync(
        IReadOnlyList<string> symbols,
        int charBudget,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        int budget = ClampBudget(charBudget);
        string provenance = await _query.ProvenanceAsync(cancellationToken).ConfigureAwait(false);

        if (symbols.Count is < 2 or > 4 || symbols.Any(string.IsNullOrWhiteSpace))
        {
            return provenance
                + $"\nGive two to four symbol names to trace a call path between; got {symbols.Count.ToString(CultureInfo.InvariantCulture)}.";
        }

        if (symbols.Any(symbol => symbol.StartsWith('-')))
            return provenance + "\n" + RejectedName("symbol");

        string[] named = [.. symbols];
        CliRun run = await RunAsync(["explore", "--max-files", "3", "--", .. named], cancellationToken).ConfigureAwait(false);
        if (run.Result is null) return StartFailureResponse(provenance, run.StartFailure);
        CodeGraphCliResult result = run.Result;
        string? narrower = named.Length > 2 ? "name fewer symbols" : null;
        if (Failure(result, narrower) is { } failure) return provenance + "\n" + failure;

        if (FlowLines(result.StandardOutput) is { } flow) return Fit(provenance, flow, budget, narrower);

        List<string> locations = ["No call path found between these symbols in the code index."];
        foreach (string symbol in named)
        {
            CliRun lookup = await RunAsync(["query", "-j", "-l", "1", "--", symbol], cancellationToken).ConfigureAwait(false);
            if (lookup.Result is null) return StartFailureResponse(provenance, lookup.StartFailure);
            if (Failure(lookup.Result) is { } lookupFailure) return provenance + "\n" + lookupFailure;

            List<string> found;
            try
            {
                found = ParseQuery(lookup.Result.StandardOutput);
            }
            catch (Exception exception) when (IsUnparsable(exception))
            {
                return Unparsable(provenance);
            }

            locations.Add(found.Count == 0 ? $"{symbol}: not in the code index." : $"{symbol}: {found[0]}");
        }

        return Fit(provenance, locations, budget, narrower);
    }

    /// <summary>Where a field or property is assigned, derived by text because CodeGraph has no write index.</summary>
    /// <param name="member">The member name to look for.</param>
    /// <param name="type">Narrows the writes to those whose receiver or initialiser names this type, or null.</param>
    /// <param name="charBudget">The most characters the whole response may contain; clamped to 1000-20000.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The provenance line, then one line per write and the limit line.</returns>
    public async Task<string> WritesAsync(
        string member,
        string? type,
        int charBudget,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(member);
        int budget = ClampBudget(charBudget);
        string provenance = await _query.ProvenanceAsync(cancellationToken).ConfigureAwait(false);
        if (member.StartsWith('-')) return provenance + "\n" + RejectedName("member");

        List<LocatedSymbol> definitions = [];
        foreach (string kind in MemberQueryKinds)
        {
            CliRun run = await RunAsync(["query", "-j", "-l", DefinitionQueryLimit, "-k", kind, "--", member], cancellationToken)
                .ConfigureAwait(false);
            if (run.Result is null) return StartFailureResponse(provenance, run.StartFailure);
            if (Failure(run.Result) is { } failure) return provenance + "\n" + failure;

            List<LocatedSymbol> found;
            try
            {
                found = ParseLocatedSymbols(run.Result.StandardOutput);
            }
            catch (Exception exception) when (IsUnparsable(exception))
            {
                return Unparsable(provenance);
            }

            definitions = [.. found.Where(definition => definition.Kind is "property" or "field" or "variable")];
            if (definitions.Count > 0) break;
        }

        if (!string.IsNullOrWhiteSpace(type))
        {
            definitions = [.. definitions.Where(definition => TypeSegmentMatches(definition.QualifiedName, member, type))];
        }

        List<string> candidateFiles = [.. definitions.Select(definition => definition.FilePath)];

        CliRun callersRun = await RunAsync(["callers", "-j", "--", member], cancellationToken).ConfigureAwait(false);
        if (callersRun.Result is { } callersResult && Failure(callersResult) is null)
        {
            try
            {
                candidateFiles.AddRange(ParseCallers(callersResult.StandardOutput)
                    .Definitions
                    .SelectMany(definition => definition.Callers)
                    .Select(caller => caller.FilePath));
            }
            // slopwatch-ignore: SW003 unparsable caller list adds no candidates; definition files still answer
            catch (Exception exception) when (IsUnparsable(exception))
            {
                // The definition files still answer; a caller list that cannot be read adds none.
            }
        }

        // CodeGraph indexes property definitions but not property reads or writes, so a file that
        // writes the member need not appear in its callers. Every tracked file that mentions the
        // name is therefore a candidate, not only a fallback.
        GitGrepResult gitGrep = await GitGrepFilesAsync(member, cancellationToken).ConfigureAwait(false);
        candidateFiles.AddRange(gitGrep.Files);

        string[] allFiles = [.. candidateFiles.Where(path => path.Length > 0).Distinct(StringComparer.Ordinal)];
        int overFileCap = Math.Max(0, allFiles.Length - MaxCandidateFiles);
        string[] files = allFiles.Length > MaxCandidateFiles ? allFiles[..MaxCandidateFiles] : allFiles;

        List<string> hits = [];
        List<string> uncontained = [];
        List<string> unreadable = [];
        List<string> tooLarge = [];
        List<string> tooSlow = [];
        foreach (string file in files.OrderBy(file => IsTestPath(file)))
        {
            string fullPath;
            try
            {
                if (!TryResolveContainedFile(file, out fullPath))
                {
                    uncontained.Add(file);
                    continue;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                                  or ArgumentException or NotSupportedException)
            {
                // A path the index or git grep names but this process cannot canonicalise or resolve
                // (an illegal character, a parent that denies metadata) is unreadable, not absent.
                unreadable.Add(file);
                continue;
            }

            string text;
            try
            {
                if (_files.GetLength(fullPath) > MaxCandidateFileBytes)
                {
                    tooLarge.Add(file);
                    continue;
                }

                text = _files.ReadAllText(fullPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                unreadable.Add(file);
                continue;
            }

            try
            {
                hits.AddRange(MemberWriteScanner.Scan(member, text, type).Select(write => string.Create(
                    CultureInfo.InvariantCulture,
                    $"{file}:{write.Line}  {write.Source}")));
            }
            catch (TimeoutException)
            {
                tooSlow.Add(file);
            }
        }

        // These say where a write can be missing, so they are kept when the budget cuts the writes.
        List<string> limits = [LimitLine(member, type)];
        if (hits.Count == 0) limits.Insert(0, $"no write to '{member}' found in the files that reference it.");
        if (unreadable.Count > 0)
        {
            limits.Add(
                $"could not read {unreadable.Count.ToString(CultureInfo.InvariantCulture)} file(s): "
                + FirstFew(unreadable)
                + "; a write in one of them would be missed.");
        }

        if (tooSlow.Count > 0)
        {
            limits.Add(
                $"{tooSlow.Count.ToString(CultureInfo.InvariantCulture)} file(s) took too long to scan: "
                + FirstFew(tooSlow)
                + "; a write in one of them would be missed.");
        }

        if (gitGrep.Failure is { } gitGrepFailure)
        {
            limits.Add($"git grep failed: {gitGrepFailure}; only files the index names were scanned.");
        }

        if (overFileCap > 0)
        {
            limits.Add(
                $"skipped {overFileCap.ToString(CultureInfo.InvariantCulture)} file(s) over the "
                + $"{MaxCandidateFiles.ToString(CultureInfo.InvariantCulture)}-file cap.");
        }

        if (tooLarge.Count > 0)
        {
            limits.Add(
                $"skipped {tooLarge.Count.ToString(CultureInfo.InvariantCulture)} file(s) larger than 1 MB: "
                + FirstFew(tooLarge));
        }

        if (uncontained.Count > 0)
        {
            limits.Add(
                $"skipped {uncontained.Count.ToString(CultureInfo.InvariantCulture)} file(s) outside the repository: "
                + FirstFew(uncontained));
        }

        return FitWithTail(provenance, hits, string.Join('\n', limits), budget);
    }

    /// <summary>
    /// Resolves <paramref name="file"/> against the repository root and reports whether it stays
    /// inside it, both lexically and after following a symbolic link.
    /// </summary>
    /// <remarks>
    /// CodeGraph and <c>git grep</c> both hand back file paths taken from an index or a worktree
    /// that could have been tampered with. A rooted path outside the checkout, a <c>..</c> that
    /// leaves it, or a link that points out of it is skipped rather than read, so a query cannot
    /// disclose another checkout's files.
    /// </remarks>
    private bool TryResolveContainedFile(string file, out string fullPath)
    {
        fullPath = string.Empty;
        string root = Path.GetFullPath(_repositoryRoot);
        string candidate = Path.IsPathRooted(file) ? file : Path.Combine(root, file);
        string resolved = Path.GetFullPath(candidate);
        if (!IsWithin(root, resolved)) return false;

        string? linkTarget = _files.GetFinalLinkTarget(resolved);
        if (linkTarget is not null && !IsWithin(root, Path.GetFullPath(linkTarget))) return false;

        fullPath = resolved;
        return true;
    }

    private static bool IsWithin(string root, string path)
    {
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (string.Equals(root, path, comparison)) return true;

        string prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, comparison);
    }

    private static string FirstFew(IReadOnlyCollection<string> paths) =>
        string.Join(", ", paths.Take(3)) + (paths.Count > 3 ? ", …" : string.Empty);

    private async Task<GitGrepResult> GitGrepFilesAsync(string member, CancellationToken cancellationToken)
    {
        GitGrepOutput grep = await GitGrepAsync(["-l", "-w", "-e", member, "--", .. SourceGlobs], cancellationToken)
            .ConfigureAwait(false);
        return new GitGrepResult(
            [.. grep.Text
                .ReplaceLineEndings("\n")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
            grep.Failure);
    }

    private async Task<GitGrepOutput> GitGrepAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        try
        {
            ProcessRunResult result = await _processRunner.RunAsync(
                new ProcessRunRequest
                {
                    Program = "git",
                    Arguments = ["grep", .. arguments],
                    WorkingDirectory = _repositoryRoot,
                    Timeout = GitGrepTimeout,
                    MaxOutputBytes = ProcessRunRequest.DefaultMaxOutputBytes,
                },
                cancellationToken).ConfigureAwait(false);

            if (result.TimedOut)
                return new GitGrepOutput(string.Empty, "git grep did not finish in its time limit");

            // git grep exits 1 when nothing matched, which is a measured zero rather than a failure.
            if (result.ExitCode is not (0 or 1))
            {
                string detail = OneLine(string.IsNullOrWhiteSpace(result.StandardError)
                    ? result.StandardOutput
                    : result.StandardError);
                return new GitGrepOutput(
                    string.Empty,
                    detail.Length == 0
                        ? $"git grep exited with code {result.ExitCode.ToString(CultureInfo.InvariantCulture)}"
                        : $"git grep exited with code {result.ExitCode.ToString(CultureInfo.InvariantCulture)}: {detail}");
            }

            return new GitGrepOutput(result.StandardOutput, null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new GitGrepOutput(string.Empty, "git grep did not run to the end: " + OneLine(exception.Message));
        }
    }

    /// <summary>Whether the type segment that contains a member is the requested type.</summary>
    private static bool TypeSegmentMatches(string qualifiedName, string member, string type)
    {
        string qualified = qualifiedName;
        if (qualified.EndsWith("::" + member, StringComparison.OrdinalIgnoreCase))
            qualified = qualified[..^(member.Length + 2)];
        else if (qualified.EndsWith("." + member, StringComparison.OrdinalIgnoreCase))
            qualified = qualified[..^(member.Length + 1)];
        else
            return false;

        int separator = Math.Max(qualified.LastIndexOf("::", StringComparison.Ordinal), qualified.LastIndexOf('.'));
        string segment = separator < 0
            ? qualified
            : qualified[(separator + (qualified[separator] == '.' ? 1 : 2))..];
        return string.Equals(segment, MemberWriteScanner.SimpleTypeName(type), StringComparison.OrdinalIgnoreCase);
    }

    private async Task<IReadOnlyList<string>> CitingDocumentsAsync(string symbol, CancellationToken cancellationToken)
    {
        string answer = await _query.ForSymbolAsync(symbol, cancellationToken).ConfigureAwait(false);
        if (answer.Contains(ReturnStatus.ToolFailureLine, StringComparison.Ordinal)) return [];

        List<string> documents = [];
        string? title = null;
        foreach (string line in answer.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                title = line[4..].Trim();
            }
            else if (title is not null && line.StartsWith("path: ", StringComparison.Ordinal))
            {
                documents.Add($"{title} — {line["path: ".Length..].Trim()}");
                title = null;
            }
        }

        return documents;
    }

    private static string LimitLine(string member, string? type) =>
        string.IsNullOrWhiteSpace(type)
            ? $"Text match over the files that reference '{member}'; same-named members of other types can appear: pass type to narrow."
            : $"Text match over the files that reference '{member}', narrowed by receiver name and initialiser type: a write through a receiver named differently is missed.";

    /// <summary>
    ///     The file filter for <c>codegraph node</c>. A bare file name is resolved to the indexed path of the
    ///     definition whose file has exactly that name. A path with a folder, or a name the index does not hold, is
    ///     passed unchanged.
    /// </summary>
    private async Task<NodeFile> NodeFileAsync(string symbol, string file, CancellationToken cancellationToken)
    {
        if (file.Contains('/', StringComparison.Ordinal)) return new NodeFile(file, []);

        CliRun lookup = await RunAsync(["query", "-j", "-l", DefinitionQueryLimit, "--", symbol], cancellationToken)
            .ConfigureAwait(false);
        if (lookup.Result is not { ExitCode: 0 } result) return new NodeFile(file, []);

        try
        {
            string[] matches = [.. ParseLocatedSymbols(result.StandardOutput)
                .Select(located => located.FilePath)
                .Where(path => string.Equals(Path.GetFileName(path), file, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.Ordinal)];
            // A file at the repository root has its bare name as its path, so that name chooses it over the others.
            string[] best = [.. matches.GroupBy(path => PathRank(path, file)).MaxBy(rank => rank.Key) ?? Enumerable.Empty<string>()];
            return best.Length == 0 ? new NodeFile(file, []) : new NodeFile(best[0], best);
        }
        catch (Exception exception) when (IsUnparsable(exception))
        {
            return new NodeFile(file, []);
        }
    }

    /// <summary>The file filter a read passes to <c>codegraph node</c>, and every indexed path that matched a bare name.</summary>
    private sealed record NodeFile(string Path, IReadOnlyList<string> Ambiguous);

    /// <summary>
    /// A file as the index spells it, or null when none is given: <c>/</c> between folders, and no <c>./</c> or
    /// checkout root in front, because CodeGraph matches none of the other spellings.
    /// </summary>
    private string? IndexPath(string? file)
    {
        if (string.IsNullOrWhiteSpace(file)) return null;

        string path = file.Trim().Replace('\\', '/');
        string root = _repositoryRoot.Replace('\\', '/').TrimEnd('/') + "/";
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (path.StartsWith(root, comparison)) path = path[root.Length..];
        return path.StartsWith("./", StringComparison.Ordinal) ? path[2..] : path;
    }

    private static string NotInFile(string symbol, string? file) =>
        $"No definition of '{symbol}' is in '{file}', so this is about definitions in other files. Omit file to cover all of them.";

    /// <summary>
    /// The definitions in the file given, or every one listed and false when none is in it. CodeGraph matches a file
    /// by any ending of its path, so its answer for <c>A.cs</c> can hold <c>BarA.cs</c>, and it lists every definition
    /// when nothing matches.
    /// </summary>
    private static (IReadOnlyList<JsonElement> Definitions, bool InFile) DefinitionsIn(string? path, JsonElement definitions)
    {
        JsonElement[] listed = [.. definitions.EnumerateArray()];
        if (path is null) return (listed, true);

        ILookup<int, JsonElement> ranked = listed.ToLookup(entry =>
            PathRank(entry.GetProperty("definition").GetProperty("filePath").GetString() ?? string.Empty, path));
        int best = ranked.Select(rank => rank.Key).DefaultIfEmpty().Max();
        return ([.. ranked[best]], best > 0);
    }

    private static string RejectedName(string kind) =>
        $"The {kind} name must not start with '-'; pass it without the dash.";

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

    private static bool IsQualified(string symbol) =>
        !MemberWriteScanner.SimpleTypeName(symbol).Equals(symbol.Trim(), StringComparison.Ordinal);

    private static bool Several(IEnumerable<string> values) => values.Distinct(StringComparer.Ordinal).Skip(1).Any();

    /// <summary>The advice to pass what is left to narrow by, or null when the caller has used all of it.</summary>
    private static string? Pass(params string?[] left)
    {
        string[] options = [.. left.OfType<string>()];
        return options.Length switch
        {
            0 => null,
            1 => "pass " + options[0],
            _ => $"pass {string.Join(", ", options[..^1])} or {options[^1]}",
        };
    }

    /// <param name="result">The run to check.</param>
    /// <param name="narrower">How this tool's caller can ask CodeGraph for a smaller answer, or null when it cannot.</param>
    private static string? Failure(CodeGraphCliResult result, string? narrower = null)
    {
        if (result.TimedOut)
        {
            return Block(
                "codegraph did not finish in its time limit",
                narrower is null ? Repair : $"{Repair} If it times out again, {narrower}.");
        }

        if (result.OutputLimitExceeded)
        {
            return Block(
                "codegraph returned a larger answer than this tool reads",
                "fix: " + (narrower is null ? string.Empty : narrower + ", or ") + "search the source for the name instead.");
        }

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

    private static string Block(string reason, string fix = Repair) =>
        string.Join(
            '\n',
            ReturnStatus.ToolFailureLine,
            "tool: codegraph",
            "reason: " + OneLine(reason),
            fix);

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

    /// <summary>Whether a <c>codegraph node</c> line says the answer comes from another worktree, because this one has no index.</summary>
    private static bool IsOtherWorktreeNotice(string line) =>
        line.StartsWith("⚠ CodeGraph results below come from a different git worktree", StringComparison.Ordinal);

    private static int ClampBudget(int charBudget) => Math.Clamp(charBudget, MinCharBudget, MaxCharBudget);

    private static int ClampLimit(int limit) => Math.Clamp(limit, 1, MaxLimit);

    private static string OneLine(string text) =>
        string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static string Clip(string text, int length) =>
        text.Length <= length ? text : text[..length] + "…";

    /// <param name="remaining">How many lines were left out.</param>
    /// <param name="budget">The budget they did not fit; the largest one cannot be raised.</param>
    /// <param name="narrower">How this tool's caller can ask for a shorter list, or null when it cannot.</param>
    private static string MoreLine(int remaining, int budget, string? narrower)
    {
        string advice = string.Join(
            ", or ",
            new[] { budget < MaxCharBudget ? "raise charBudget" : null, narrower }.OfType<string>());
        return string.Create(CultureInfo.InvariantCulture, $"… {remaining} more{(advice.Length == 0 ? string.Empty : "; ")}{advice}.");
    }

    /// <summary>The most lines, short of all of them, that are within the budget on their own.</summary>
    /// <remarks>A search for what fits starts here. From the end of a list that is far too long it would compose thousands of answers.</remarks>
    private static int MostThatCouldFit(IReadOnlyList<string> lines, int budget)
    {
        int most = 0;
        for (int used = 0; most < lines.Count - 1; most++)
        {
            used += lines[most].Length + 1;
            if (used > budget) break;
        }

        return most;
    }

    /// <summary>Fits as many whole lines as the budget allows, then names how many were dropped.</summary>
    private static string Fit(string provenance, IReadOnlyList<string> lines, int budget, string? narrower)
    {
        string full = provenance + "\n" + string.Join('\n', lines);
        if (full.Length <= budget) return full;

        for (int shown = MostThatCouldFit(lines, budget); shown > 0; shown--)
        {
            string candidate = provenance
                + "\n"
                + string.Join('\n', lines.Take(shown))
                + "\n"
                + MoreLine(lines.Count - shown, budget, narrower);
            if (candidate.Length <= budget) return candidate;
        }

        // Not even one line plus the note fits: answer with the note alone rather than a cut line.
        string onlyNote = provenance + "\n" + MoreLine(lines.Count, budget, narrower);
        return onlyNote.Length <= budget ? onlyNote : provenance;
    }

    /// <summary>
    /// Fits whole body lines into the budget while always keeping <paramref name="tail"/> last. A tail that is too
    /// long by itself has its longest lines cut, because each of its lines says something else. A provenance line,
    /// which holds the repository's path, then gets at most half the budget.
    /// </summary>
    private static string FitWithTail(
        string provenance,
        IReadOnlyList<string> lines,
        string tail,
        int budget,
        string? narrower = null)
    {
        string Compose(string provenance, IReadOnlyList<string> lines, string tail, int shown)
        {
            StringBuilder text = new(provenance);
            if (shown > 0) text.Append('\n').AppendJoin('\n', lines.Take(shown));
            if (shown < lines.Count) text.Append('\n').Append(MoreLine(lines.Count - shown, budget, narrower));

            text.Append('\n').Append(tail);
            return text.ToString();
        }

        string full = Compose(provenance, lines, tail, lines.Count);
        if (full.Length <= budget) return full;

        for (int shown = MostThatCouldFit(lines, budget); shown >= 0 && tail.Length < budget; shown--)
        {
            string candidate = Compose(provenance, lines, tail, shown);
            if (candidate.Length <= budget) return candidate;
        }

        string head = Clip(provenance, budget / 2);
        string[] said = tail.Split('\n');
        string CutTo(int length) => Compose(head, lines, string.Join('\n', said.Select(line => Clip(line, length))), shown: 0);

        // A longer cut never gives a shorter answer, so the longest that fits is found by halving.
        int fits = 1;
        int tooLong = budget;
        while (tooLong - fits > 1)
        {
            int length = (fits + tooLong) / 2;
            if (CutTo(length).Length <= budget) fits = length;
            else tooLong = length;
        }

        return Clip(CutTo(fits), budget - 1);
    }

    /// <summary>Fits whole source lines into the budget and says how many were left out.</summary>
    private static string FitSource(string provenance, NodeAnswer answer, int budget)
    {
        // At the largest budget there is no more to ask for, so the note names the line to continue from.
        string Compose(string provenance, NodeAnswer answer, int shown)
        {
            StringBuilder text = new(provenance);
            text.Append('\n').Append(answer.Location).Append('\n').Append('\n').Append(answer.OpeningFence);
            for (int index = 0; index < shown; index++)
                text.Append('\n').Append(answer.Source[index]);
            text.Append('\n').Append("```");
            if (shown < answer.Source.Count)
            {
                string next = budget < MaxCharBudget
                    ? "raise charBudget."
                    : $"read {answer.FilePath} from line {answer.Source[shown].Split('\t', 2)[0]} for the rest.";
                text.Append(CultureInfo.InvariantCulture, $"\n… {answer.Source.Count - shown} more lines left out; {next}");
            }

            return text.ToString();
        }

        string full = Compose(provenance, answer, answer.Source.Count);
        if (full.Length <= budget) return full;

        for (int shown = MostThatCouldFit(answer.Source, budget); shown >= 0; shown--)
        {
            string candidate = Compose(provenance, answer, shown);
            if (candidate.Length <= budget) return candidate;
        }

        return provenance;
    }

    private static List<string> ParseQuery(string json) =>
        [.. ParseLocatedSymbols(json).Select(Format)];

    private static string Format(LocatedSymbol symbol) =>
        $"{symbol.Kind} {symbol.QualifiedName} — {symbol.FilePath}:{symbol.StartLine.ToString(CultureInfo.InvariantCulture)}";

    private static List<LocatedSymbol> ParseLocatedSymbols(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException("a symbol query returns an array");

        List<LocatedSymbol> symbols = [];
        HashSet<(string, string, int)> seen = [];
        foreach (JsonElement entry in document.RootElement.EnumerateArray())
        {
            JsonElement node = entry.GetProperty("node");
            string kind = node.GetProperty("kind").GetString() ?? string.Empty;
            string qualifiedName = node.GetProperty("qualifiedName").GetString() ?? string.Empty;
            string filePath = node.GetProperty("filePath").GetString() ?? string.Empty;
            int startLine = node.GetProperty("startLine").GetInt32();
            if (!seen.Add((qualifiedName, filePath, startLine))) continue;
            symbols.Add(new LocatedSymbol(kind, qualifiedName, filePath, startLine));
        }

        return symbols;
    }

    private static ImpactAnswer ParseImpact(string json, string? file)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("an impact query returns an object");

        HashSet<string> targets = [];
        List<SourceLocation> definitions = [];
        HashSet<SourceLocation> linked = [];
        List<Dependent> dependents = [];
        HashSet<(string, string, int)> seen = [];
        (IReadOnlyList<JsonElement> answered, bool inFile) = DefinitionsIn(file, root.GetProperty("definitions"));
        foreach (JsonElement definition in answered)
        {
            JsonElement target = definition.GetProperty("definition");
            targets.Add(target.GetProperty("id").GetString() ?? string.Empty);
            definitions.Add(new SourceLocation(
                target.GetProperty("filePath").GetString() ?? string.Empty,
                target.GetProperty("startLine").GetInt32()));
        }

        foreach (JsonElement definition in answered)
        {
            linked.UnionWith(LinkedLines(definition, "affected", targets));
            foreach (JsonElement affected in definition.GetProperty("affected").EnumerateArray())
            {
                if (targets.Contains(affected.GetProperty("id").GetString() ?? string.Empty)) continue;

                string kind = affected.GetProperty("kind").GetString() ?? string.Empty;
                string name = affected.TryGetProperty("qualifiedName", out JsonElement qualified)
                    ? qualified.GetString() ?? string.Empty
                    : affected.GetProperty("name").GetString() ?? string.Empty;
                string filePath = affected.GetProperty("filePath").GetString() ?? string.Empty;
                int startLine = affected.GetProperty("startLine").GetInt32();
                if (!seen.Add((name, filePath, startLine))) continue;
                dependents.Add(new Dependent(kind, name, filePath, startLine));
            }
        }

        return new ImpactAnswer(definitions, linked, dependents, inFile);
    }

    /// <summary>
    /// The lines the index links to a definition, read from the answer's <c>edges</c>. An entry that cannot
    /// be read is skipped: it only means its line can be listed a second time.
    /// </summary>
    /// <param name="definition">One definition's part of a callers or impact answer.</param>
    /// <param name="sources">The property that lists the symbols the links start from.</param>
    /// <param name="targets">The symbols a link must end on, or null when every link counts.</param>
    private static IEnumerable<SourceLocation> LinkedLines(
        JsonElement definition,
        string sources,
        HashSet<string>? targets)
    {
        if (!definition.TryGetProperty("edges", out JsonElement edges) || edges.ValueKind != JsonValueKind.Array
            || !definition.TryGetProperty(sources, out JsonElement symbols) || symbols.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        Dictionary<string, string> files = [];
        foreach (JsonElement symbol in symbols.EnumerateArray())
        {
            if (TextOf(symbol, "id") is { } id && TextOf(symbol, "filePath") is { } path) files[id] = path;
        }

        foreach (JsonElement edge in edges.EnumerateArray())
        {
            if (TextOf(edge, "source") is { } source
                && files.TryGetValue(source, out string? file)
                && (targets is null || (TextOf(edge, "target") is { } target && targets.Contains(target)))
                && edge.TryGetProperty("line", out JsonElement line)
                && line.ValueKind == JsonValueKind.Number
                && line.TryGetInt32(out int number))
            {
                yield return new SourceLocation(file, number);
            }
        }
    }

    private static string? TextOf(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out JsonElement value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static List<string>? FlowLines(string text)
    {
        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        int start = Array.FindIndex(lines, line => line.StartsWith("**Flow", StringComparison.Ordinal));
        if (start < 0) return null;

        List<string> flow = [lines[start].TrimEnd()];
        bool sawStep = false;
        for (int index = start + 1; index < lines.Length; index++)
        {
            string line = lines[index].TrimEnd();
            if (line.Length == 0)
            {
                if (sawStep) break;
                continue;
            }

            if (char.IsAsciiDigit(line[0]) && line.Contains(". ", StringComparison.Ordinal))
            {
                flow.Add(line);
                sawStep = true;
            }
            else if (line.TrimStart().StartsWith('↓'))
            {
                flow.Add(line);
            }
            else if (sawStep)
            {
                // The flow block ends at the blank line after its last step; anything else is not flow.
                break;
            }
        }

        return flow;
    }

    private static string Format(Dependent dependent) =>
        $"{dependent.Kind} {dependent.Name} — {dependent.FilePath}:{dependent.StartLine.ToString(CultureInfo.InvariantCulture)}";

    private static CallersAnswer ParseCallers(string json, string? file = null)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        bool ambiguous = root.TryGetProperty("ambiguous", out JsonElement ambiguousValue)
            && ambiguousValue.ValueKind == JsonValueKind.True;

        List<CallersDefinition> definitions = [];
        bool inFile = true;
        if (root.TryGetProperty("definitions", out JsonElement definitionsValue)
            && definitionsValue.ValueKind == JsonValueKind.Array)
        {
            (IReadOnlyList<JsonElement> answered, inFile) = DefinitionsIn(file, definitionsValue);
            foreach (JsonElement entry in answered)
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

                int total = entry.TryGetProperty("total", out JsonElement totalValue)
                    && totalValue.ValueKind == JsonValueKind.Number
                    && totalValue.TryGetInt32(out int counted)
                    ? counted
                    : callers.Count;
                definitions.Add(new CallersDefinition(
                    qualifiedName, filePath, startLine, callers, total, [.. LinkedLines(entry, "callers", targets: null)]));
            }
        }

        return new CallersAnswer(ambiguous && definitions.Count > 1, definitions, inFile);
    }

    /// <summary>
    /// The lines of the one definition to answer with, from its location to the next definition's. Each definition of
    /// a name has its own location: a class and its constructor are two. CodeGraph matches a file by any part of its
    /// path, so the best match for the file given is chosen.
    /// </summary>
    private static Range AnsweredDefinition(string[] lines, string? file)
    {
        int[] locations = [.. Enumerable.Range(0, lines.Length)
            .Where(index => lines[index].StartsWith(LocationPrefix, StringComparison.Ordinal))];
        if (locations.Length == 0) return 0..0;

        int chosen = file is null
            ? 0
            : Enumerable.Range(0, locations.Length)
                .MaxBy(index => PathRank(ParsePosition(lines[locations[index]][LocationPrefix.Length..]).FilePath, file));
        return locations[chosen]..(chosen + 1 < locations.Length ? locations[chosen + 1] : lines.Length);
    }

    /// <summary>
    /// How well an indexed path matches the one given: 3 for exactly that path, 2 for it in another letter case, 1 when
    /// the indexed path holds it as whole names, and 0 when it does not.
    /// </summary>
    private static int PathRank(string indexed, string path)
    {
        if (string.Equals(indexed, path, StringComparison.Ordinal)) return 3;
        if (string.Equals(indexed, path, StringComparison.OrdinalIgnoreCase)) return 2;
        return $"/{indexed}/".Contains($"/{path.Trim('/')}/", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    private static NodeAnswer? ParseNode(string text, string? file)
    {
        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        Range definition = AnsweredDefinition(lines, file);
        string[] own = lines[definition];
        if (own.Length == 0) return null;

        int location = definition.Start.Value;
        int opening = Array.FindIndex(own, line => line.StartsWith("```", StringComparison.Ordinal));
        int members = Array.FindIndex(own, line => line.StartsWith("**Members (", StringComparison.Ordinal));
        int cut = Array.FindIndex(own, line => line.StartsWith("... (output truncated)", StringComparison.Ordinal));

        (string filePath, int line) = ParsePosition(lines[location][LocationPrefix.Length..]);
        (string name, string kind) = ParseHeading(
            lines[..location].LastOrDefault(line => line.StartsWith("**", StringComparison.Ordinal)) ?? string.Empty);
        NodeAnswer answer = new(lines[location], string.Empty, [])
        {
            Name = name,
            Kind = kind,
            FilePath = filePath,
            Line = line,
            Cut = cut >= 0,
            FromAnotherWorktree = lines[..location].Any(IsOtherWorktreeNotice),
            Others = [.. lines
                .Where((_, index) => index != location)
                .Where(line => line.StartsWith(LocationPrefix, StringComparison.Ordinal)
                    || line.StartsWith("- `", StringComparison.Ordinal))
                .Select(line => ParsePosition(line.StartsWith('-')
                    ? line[(line.LastIndexOf(" — ", StringComparison.Ordinal) + 3)..]
                    : line[LocationPrefix.Length..]))
                .Where(position => position.Line > 0)]
        };

        if (members >= 0)
        {
            int note = Array.FindIndex(own, members, line => line.StartsWith("> Structural outline only", StringComparison.Ordinal));
            bool listCut = note < 0 && cut >= 0;
            int end = note >= 0 ? note : listCut ? cut : own.Length;
            string[] listed = [.. own[members..end].Where(line => !string.IsNullOrWhiteSpace(line))];
            return answer with { Members = listCut ? [.. listed, "… CodeGraph cut the list here."] : listed };
        }

        if (opening < 0) return null;

        int closing = Array.FindIndex(own, opening + 1, line => line.StartsWith("```", StringComparison.Ordinal));
        if (closing >= 0) return answer with { OpeningFence = own[opening], Source = own[(opening + 1)..closing], Cut = false };
        if (cut < 0) return null;

        // The last line CodeGraph printed before it stopped may be only part of a line.
        string[] printed = [.. own[(opening + 1)..cut].Where(line => line.Length > 0)];
        return answer with { OpeningFence = own[opening], Source = printed[..Math.Max(0, printed.Length - 1)] };
    }

    /// <summary>Splits <c>**Name** (kind)</c>; both parts are empty when the line has another shape.</summary>
    private static (string Name, string Kind) ParseHeading(string line)
    {
        int split = line.LastIndexOf("** (", StringComparison.Ordinal);
        return split < 2 || !line.EndsWith(')')
            ? (string.Empty, string.Empty)
            : (line[2..split], line[(split + 4)..^1]);
    }

    /// <summary>Splits <c>path:line</c>, ignoring a note after it; the line is 0 when there is none.</summary>
    private static (string FilePath, int Line) ParsePosition(string text)
    {
        string position = text.Split(" — ", 2)[0].Trim();
        int colon = position.LastIndexOf(':');
        return colon > 0 && int.TryParse(position[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int line)
            ? (position[..colon], line)
            : (position, 0);
    }

    /// <summary>The last line and the language of the symbol an answer located, or null when the query does not list it.</summary>
    private static (int EndLine, string Language)? ParseSourceRange(string json, NodeAnswer answer)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        foreach (JsonElement entry in document.RootElement.EnumerateArray())
        {
            JsonElement node = entry.GetProperty("node");
            if (string.Equals(node.GetProperty("name").GetString(), answer.Name, StringComparison.Ordinal)
                && string.Equals(node.GetProperty("filePath").GetString(), answer.FilePath, StringComparison.Ordinal)
                && node.GetProperty("startLine").GetInt32() == answer.Line)
            {
                return (
                    node.GetProperty("endLine").GetInt32(),
                    node.GetProperty("language").GetString() ?? string.Empty);
            }
        }

        return null;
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

    private sealed record Dependent(string Kind, string Name, string FilePath, int StartLine);

    private sealed record ImpactAnswer(
        IReadOnlyList<SourceLocation> Definitions,
        IReadOnlySet<SourceLocation> LinkedLines,
        IReadOnlyList<Dependent> Dependents,
        bool InFile)
    {
        public bool Found => Definitions.Count > 0;
    }

    private sealed record UnlinkedUses(IReadOnlyList<string> Lines, string Summary);

    private sealed record LocatedSymbol(string Kind, string QualifiedName, string FilePath, int StartLine);

    private sealed record CliRun(CodeGraphCliResult? Result, string? StartFailure);

    private sealed record GitGrepResult(IReadOnlyList<string> Files, string? Failure);

    private sealed record GitGrepOutput(string Text, string? Failure);

    private sealed record CallersDefinition(
        string QualifiedName,
        string FilePath,
        int StartLine,
        IReadOnlyList<Caller> Callers,
        int Total,
        IReadOnlyList<SourceLocation> LinkedLines);

    private sealed record CallersAnswer(bool Ambiguous, IReadOnlyList<CallersDefinition> Definitions, bool InFile)
    {
        public IEnumerable<SourceLocation> LinkedLines() =>
            Definitions.SelectMany(definition => definition.LinkedLines);

        public List<string> Lines(string symbol, int limit)
        {
            List<string> lines = [];
            if (Ambiguous)
            {
                // CodeGraph lists the overloads of one type in one file as one definition, so any two listed here
                // differ in qualified name or in file.
                lines.Add(
                    $"ambiguous: more than one definition matches '{symbol}'; pass one of the qualified names below, or file if those are the same.");
            }

            foreach (CallersDefinition definition in Definitions)
            {
                lines.Add(
                    $"definition: {definition.QualifiedName} — {definition.FilePath}:{definition.StartLine.ToString(CultureInfo.InvariantCulture)}");

                if (definition.Callers.Count == 0)
                {
                    lines.Add("callers: none linked by the index");
                    continue;
                }

                Caller[] shown = [.. definition.Callers.OrderBy(caller => IsTestPath(caller.FilePath)).Take(limit)];
                lines.AddRange(shown.Where(caller => !IsTestPath(caller.FilePath)).Select(Format));

                Caller[] tests = [.. shown.Where(caller => IsTestPath(caller.FilePath))];
                if (tests.Length > 0)
                {
                    lines.Add("tests:");
                    lines.AddRange(tests.Select(Format));
                }
            }

            return lines;
        }

        public string CountLines(int limit) => string.Join(
            '\n',
            Definitions
                .Where(definition => definition.Total > limit)
                .Select(definition => string.Create(
                    CultureInfo.InvariantCulture,
                    $"{definition.QualifiedName}: {definition.Total} linked callers; at most {limit} are listed above, {definition.Total - limit} more past limit; {(limit < MaxLimit ? "raise limit" : $"{MaxLimit} is the most this tool lists")}.")));

        private static string Format(Caller caller) =>
            $"{caller.Kind} {caller.Name} — {caller.FilePath}:{caller.StartLine.ToString(CultureInfo.InvariantCulture)}";
    }

    private sealed record NodeAnswer(string Location, string OpeningFence, IReadOnlyList<string> Source)
    {
        public string Name { get; init; } = string.Empty;

        public string Kind { get; init; } = string.Empty;

        public string FilePath { get; init; } = string.Empty;

        public int Line { get; init; }

        /// <summary>The member list CodeGraph gave in place of the source, or empty when it gave the source.</summary>
        public IReadOnlyList<string> Members { get; init; } = [];

        /// <summary>Whether CodeGraph stopped at its output limit before the end of this definition.</summary>
        public bool Cut { get; init; }

        /// <summary>Whether the answer describes another worktree's files, because this one has no index.</summary>
        public bool FromAnotherWorktree { get; init; }

        /// <summary>Where the name's other definitions are.</summary>
        public IReadOnlyList<(string FilePath, int Line)> Others { get; init; } = [];
    }
}
