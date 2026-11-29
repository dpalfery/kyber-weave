using System.Globalization;
using System.Text;
using KyberWeave.Contracts.Docs;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Docs.Code;
using Xunit;

namespace KyberWeave.Application.Tests.Docs.Code;

/// <summary>
/// Pins the three narrow code lookups over the CodeGraph command line: one line per answer, a
/// production-before-tests caller list, and a response that never exceeds the caller's budget.
/// </summary>
/// <remarks>
/// Every case runs over recorded CodeGraph 1.6.2 output through a fake <see cref="ICodeGraphCli"/>,
/// so no test starts a process or reads a real index.
/// </remarks>
public sealed class CodeLookupServiceTests
{
    private const string Provenance = "provenance: root=/repo branch=main rev=abc1234 dirty=no documents=12";

    [Fact]
    public async Task FindReturnsOneLinePerMatchWithFileAndLine()
    {
        CodeLookupService service = Service(Fake(query: Fixture("query.json")));

        string response = await service.FindSymbolAsync("DocumentIndexHost", null, 5, 4_000);

        Assert.StartsWith(Provenance, response, StringComparison.Ordinal);
        Assert.Contains(
            "method KyberWeave.Core.Docs.Search::DocumentIndexHost::DocumentIndexHost — src/KyberWeave.Application/Docs/Search/DocumentIndexHost.cs:50",
            response,
            StringComparison.Ordinal);
        Assert.Contains(
            "class KyberWeave.Core.Docs.Search::DocumentIndexHost — src/KyberWeave.Application/Docs/Search/DocumentIndexHost.cs:35",
            response,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task FindRemovesDuplicateQualifiedNameFileAndLine()
    {
        const string json = """
            [
              { "node": { "kind": "class", "qualifiedName": "A::B", "filePath": "src/B.cs", "startLine": 4 } },
              { "node": { "kind": "class", "qualifiedName": "A::B", "filePath": "src/B.cs", "startLine": 4 } },
              { "node": { "kind": "class", "qualifiedName": "A::C", "filePath": "src/C.cs", "startLine": 8 } }
            ]
            """;
        CodeLookupService service = Service(Fake(query: json));

        string response = await service.FindSymbolAsync("B", null, 10, 4_000);

        Assert.Equal(1, Occurrences(response, "class A::B — src/B.cs:4"));
        Assert.Contains("class A::C — src/C.cs:8", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FindPassesTheKindAndLimitAsArguments()
    {
        FakeCodeGraphCli cli = Fake(query: Fixture("query.json"));
        CodeLookupService service = Service(cli);

        _ = await service.FindSymbolAsync("DocumentIndexHost", "class", 5, 4_000);

        Assert.Equal(["query", "DocumentIndexHost", "-j", "-l", "5", "-k", "class"], cli.Arguments);
    }

    [Fact]
    public async Task CallersListsProductionBeforeTests()
    {
        CodeLookupService service = Service(Fake(callers: Fixture("callers-many.json")));

        string response = await service.CallersAsync("ExploreAnswer", null, 20, 4_000);

        int definition = response.IndexOf("definition: KyberWeave.Core.Docs.Search::ExploreAnswer", StringComparison.Ordinal);
        int production = response.IndexOf("method BuildFirstAnswer", StringComparison.Ordinal);
        int testsHeading = response.IndexOf("tests:", StringComparison.Ordinal);
        int test = response.IndexOf("method ALongSectionReturnsItsBestWindowAsACompleteAnswerWithACursorForTheRest", StringComparison.Ordinal);

        Assert.True(definition >= 0, response);
        Assert.True(production > definition, response);
        Assert.True(testsHeading > production, response);
        Assert.True(test > testsHeading, response);
        Assert.Contains("— src/KyberWeave.Application/Docs/Search/DocumentIndex.Explore.cs:79", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CallersAmbiguousResultTellsTheCallerToPassFile()
    {
        string ambiguous = Fixture("callers.json").Replace("\"ambiguous\": false", "\"ambiguous\": true", StringComparison.Ordinal);
        CodeLookupService service = Service(Fake(callers: ambiguous));

        string response = await service.CallersAsync("ComputeTopicConfidence", null, 20, 4_000);

        Assert.Contains("ambiguous", response, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("file", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CallersUnknownSymbolGivesTheNotFoundLine()
    {
        CodeLookupService service = Service(Fake(callers: Fixture("callers-missing.json")));

        string response = await service.CallersAsync("NoSuchSymbolXyz", null, 20, 4_000);

        Assert.Contains("No symbol named 'NoSuchSymbolXyz' in the code index.", response, StringComparison.Ordinal);
        Assert.Contains("docs_find_code_symbol", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadStripsTheTrailAndKeepsTheLineNumberedSource()
    {
        CodeLookupService service = Service(Fake(node: Fixture("node.txt")));

        string response = await service.ReadSymbolAsync("ComputeTopicConfidence", null, 4_000);

        Assert.Contains("**Location:** src/KyberWeave.Application/Docs/Search/DocumentIndex.Explore.cs:957", response, StringComparison.Ordinal);
        Assert.Contains("957\t    private static double ComputeTopicConfidence", response, StringComparison.Ordinal);
        Assert.DoesNotContain("Trail", response, StringComparison.Ordinal);
        Assert.DoesNotContain("Called by", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadCutsAtAWholeLineAndCountsWhatWasLeftOut()
    {
        CodeLookupService service = Service(Fake(node: LongNode(300)));

        string response = await service.ReadSymbolAsync("Big", null, 1_000);

        Assert.True(response.Length <= 1_000, $"response was {response.Length} characters");
        Assert.Contains("more lines left out", response, StringComparison.Ordinal);
        Assert.Contains("1\tline 1 ", response, StringComparison.Ordinal);
        Assert.EndsWith("raise charBudget.", response, StringComparison.Ordinal);
        // Every source line that survived is whole: the cut fell between lines, never inside one.
        Assert.All(
            response.Split('\n').Where(line => line.Length > 0 && char.IsDigit(line[0])),
            line => Assert.EndsWith(" end", line, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1_000)]
    [InlineData(4_000)]
    public async Task EveryFindResponseFitsTheBudgetAndSaysWhatItLeftOut(int charBudget)
    {
        CodeLookupService service = Service(Fake(query: ManyNodes(200)));

        string response = await service.FindSymbolAsync("Widget", null, 200, charBudget);

        Assert.True(response.Length <= charBudget, $"response was {response.Length} characters for a budget of {charBudget}");
        Assert.Contains("more; raise charBudget or narrow with file/limit.", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryResponseIncludesTheProvenanceLineInsideTheBudget()
    {
        CodeLookupService service = Service(Fake(callers: Fixture("callers-many.json")));

        string response = await service.CallersAsync("ExploreAnswer", null, 20, 1_000);

        Assert.StartsWith(Provenance, response, StringComparison.Ordinal);
        Assert.True(response.Length <= 1_000, $"response was {response.Length} characters");
    }

    [Fact]
    public async Task ABudgetBelowTheFloorIsClampedRatherThanReturningNothing()
    {
        CodeLookupService service = Service(Fake(query: Fixture("query.json")));

        string response = await service.FindSymbolAsync("DocumentIndexHost", null, 5, 10);

        Assert.True(response.Length <= CodeLookupService.MinCharBudget, $"response was {response.Length} characters");
        Assert.Contains("DocumentIndexHost", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FindAnEmptyResultSaysTheSymbolIsNotInTheIndex()
    {
        CodeLookupService service = Service(Fake(query: "[]"));

        string response = await service.FindSymbolAsync("NoSuchSymbolXyz", null, 5, 4_000);

        Assert.Contains("No symbol named 'NoSuchSymbolXyz' in the code index.", response, StringComparison.Ordinal);
        Assert.Contains("docs_find_code_symbol", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadASymbolThatIsNotInTheIndexSaysSo()
    {
        CodeLookupService service = Service(Fake(node: "Symbol \"NoSuchSymbolXyz\" not found in the codebase"));

        string response = await service.ReadSymbolAsync("NoSuchSymbolXyz", null, 4_000);

        Assert.Contains("No symbol named 'NoSuchSymbolXyz' in the code index.", response, StringComparison.Ordinal);
        Assert.Contains("docs_find_code_symbol", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ANonZeroExitIsReportedAsAToolFailure()
    {
        CodeLookupService service = Service(Fake(query: "", exitCode: 2, error: "index is locked"));

        string response = await service.FindSymbolAsync("DocumentIndexHost", null, 5, 4_000);

        AssertToolFailure(response);
        Assert.Contains("index is locked", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATimeoutIsReportedAsAToolFailure()
    {
        CodeLookupService service = Service(Fake(query: "", timedOut: true));

        string response = await service.FindSymbolAsync("DocumentIndexHost", null, 5, 4_000);

        AssertToolFailure(response);
        Assert.Contains("did not finish", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnparsableJsonIsReportedAsAToolFailure()
    {
        CodeLookupService service = Service(Fake(query: "this is not json"));

        string response = await service.FindSymbolAsync("DocumentIndexHost", null, 5, 4_000);

        AssertToolFailure(response);
        Assert.Contains("could not be read as JSON", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingCodeGraphCliIsReportedAsAToolFailure()
    {
        CodeLookupService service = Service(Fake(query: "", exitCode: 127, error: "command not found: codegraph"));

        string response = await service.FindSymbolAsync("DocumentIndexHost", null, 5, 4_000);

        AssertToolFailure(response);
        Assert.Contains("command not found: codegraph", response, StringComparison.Ordinal);
    }

    private static void AssertToolFailure(string response)
    {
        Assert.StartsWith(Provenance, response, StringComparison.Ordinal);
        Assert.Contains("STATUS: TOOL_FAILURE", response, StringComparison.Ordinal);
        Assert.Contains("tool: codegraph", response, StringComparison.Ordinal);
        Assert.Contains("reason:", response, StringComparison.Ordinal);
        Assert.Contains("fix:", response, StringComparison.Ordinal);
    }

    private static CodeLookupService Service(ICodeGraphCli cli) => new("/repo", new StubQuery(), cli);

    private static FakeCodeGraphCli Fake(
        string query = "",
        string callers = "",
        string node = "",
        int exitCode = 0,
        bool timedOut = false,
        string error = "") =>
        new(new CodeGraphCliResult(exitCode, query + callers + node, error, timedOut));

    private static string Fixture(string name)
    {
        using Stream stream = typeof(CodeLookupServiceTests).Assembly.GetManifestResourceStream("fixtures/code/" + name)
            ?? throw new InvalidOperationException($"No embedded fixture named '{name}'.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }

    private static string ManyNodes(int count)
    {
        StringBuilder json = new();
        json.Append('[');
        for (int index = 0; index < count; index++)
        {
            if (index > 0) json.Append(',');
            json.Append(CultureInfo.InvariantCulture, $$"""
                { "node": { "kind": "method", "qualifiedName": "KyberWeave.Core.Widgets::WidgetFactory::CreateWidgetNumber{{index}}", "filePath": "src/KyberWeave.Core/Widgets/WidgetFactory.cs", "startLine": {{index + 1}} } }
                """);
        }

        json.Append(']');
        return json.ToString();
    }

    private static string LongNode(int lineCount)
    {
        StringBuilder text = new();
        text.AppendLine("**Big** (method)").AppendLine();
        text.AppendLine("**Location:** src/Big.cs:1").AppendLine();
        text.AppendLine("```csharp");
        for (int line = 1; line <= lineCount; line++)
            text.Append(CultureInfo.InvariantCulture, $"{line}\tline {line} of a deliberately long source file end").Append('\n');
        text.AppendLine("```");
        text.AppendLine("**Trail — codegraph_node any of these to follow it (no Read needed)**");
        text.AppendLine("**Called by ←** SomeCaller (src/Big.cs:2)");
        return text.ToString();
    }

    private static int Occurrences(string text, string value)
    {
        int count = 0;
        for (int index = text.IndexOf(value, StringComparison.Ordinal); index >= 0;
             index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private sealed class StubQuery : IDocsQueryService
    {
        public Task<string> ProvenanceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Provenance);

        public Task<string> ExploreAsync(string query, string? cursor, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> ForSymbolAsync(string symbol, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> AnalysisCandidatesAsync(string? kind, string? cursor, int limit, int charBudget, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> GlossaryAsync(string term, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> DocsValidateAsync(bool mergeReady, string baseRef, int charBudget, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> DocsDriftAsync(int charBudget, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> DocsStatusAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> AgentCodingStandardsAsync(string technology, string? topic, int charBudget, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> LoadSkillAsync(string name, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeCodeGraphCli(CodeGraphCliResult result) : ICodeGraphCli
    {
        public IReadOnlyList<string> Arguments { get; private set; } = [];

        public Task<CodeGraphCliResult> RunAsync(
            string projectRoot,
            IReadOnlyList<string> arguments,
            CancellationToken cancellationToken = default)
        {
            Arguments = arguments;
            return Task.FromResult(result);
        }
    }
}
