using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using KyberWeave.Application.Tests.Hooks;
using KyberWeave.Contracts.Docs;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Docs.Code;
using KyberWeave.Core.Processes;
using KyberWeave.Domain.Docs;
using KyberWeave.Domain.Processes;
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

    private const string CitingAnswer = """
        provenance: root=/repo branch=main rev=abc1234 dirty=no documents=12
        2 documents declare 'ComputeTopicConfidence' in code-refs.

        ### DocumentIndex
        path: docs/search/index.md
        id: search-index
        doc-type: REFERENCE  status: current  component: KyberWeave

        code joins:
          ComputeTopicConfidence -> src/KyberWeave.Application/Docs/Search/DocumentIndex.Explore.cs:957 [method]

        ### Search architecture
        path: docs/search/architecture.md
        id: search-architecture
        doc-type: REFERENCE  status: current  component: KyberWeave
        """;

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

    [Theory]
    [InlineData("-v")]
    [InlineData("--help")]
    public async Task FindRejectsASymbolThatStartsWithADashWithoutCallingCodeGraph(string symbol)
    {
        FakeCodeGraphCli cli = Fake(query: Fixture("query.json"));

        string response = await Service(cli).FindSymbolAsync(symbol, null, 5, 4_000);

        Assert.Contains("must not start with '-'", response, StringComparison.Ordinal);
        Assert.StartsWith(Provenance, response, StringComparison.Ordinal);
        Assert.Empty(cli.Calls);
    }

    [Fact]
    public async Task FindPassesTheKindAndLimitAsArguments()
    {
        FakeCodeGraphCli cli = Fake(query: Fixture("query.json"));
        CodeLookupService service = Service(cli);

        _ = await service.FindSymbolAsync("DocumentIndexHost", "class", 5, 4_000);

        Assert.Equal(["query", "-j", "-l", "5", "-k", "class", "--", "DocumentIndexHost"], cli.Arguments);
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
    public async Task CallersAmbiguousResultTellsTheCallerHowToChooseOne()
    {
        CodeLookupService service = Service(Fake(callers: DefinedIn("callers", "src/A.cs,src/B.cs")));

        string response = await service.CallersAsync("Solo", null, 20, 4_000);

        Assert.Contains("ambiguous", response, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            "pass one of the qualified names below, or file if those are the same.", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CallersUnknownSymbolGivesTheNotFoundLine()
    {
        CodeLookupService service = Service(Fake(callers: Fixture("callers-missing.json")));

        string response = await service.CallersAsync("NoSuchSymbolXyz", null, 20, 4_000);

        Assert.Contains("No symbol named 'NoSuchSymbolXyz' in the code index.", response, StringComparison.Ordinal);
        Assert.Contains("code_find_symbol_definition", response, StringComparison.Ordinal);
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
        Assert.Contains("more; raise charBudget, or pass kind or a smaller limit.", response, StringComparison.Ordinal);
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
        Assert.Contains("code_find_symbol_definition", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadASymbolThatIsNotInTheIndexSaysSo()
    {
        CodeLookupService service = Service(Fake(node: "Symbol \"NoSuchSymbolXyz\" not found in the codebase"));

        string response = await service.ReadSymbolAsync("NoSuchSymbolXyz", null, 4_000);

        Assert.Contains("No symbol named 'NoSuchSymbolXyz' in the code index.", response, StringComparison.Ordinal);
        Assert.Contains("code_find_symbol_definition", response, StringComparison.Ordinal);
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

    [Fact]
    public async Task ImpactSeparatesDependentsFromTestsAndLeavesOutTheSymbolItself()
    {
        const string impact = """
            {
              "ambiguous": false,
              "definitions": [
                {
                  "definition": { "id": "a", "name": "Compute", "kind": "method", "qualifiedName": "NS::Index::Compute", "filePath": "src/Index.cs", "startLine": 10 },
                  "affected": [
                    { "id": "a", "name": "Compute", "kind": "method", "filePath": "src/Index.cs", "startLine": 10 },
                    { "id": "b", "name": "Build", "kind": "method", "filePath": "src/Index.cs", "startLine": 20 },
                    { "id": "c", "name": "ExploreUsesCompute", "kind": "method", "filePath": "tests/IndexTests.cs", "startLine": 5 }
                  ]
                }
              ]
            }
            """;
        CodeLookupService service = Service(FakeByCommand(impact: impact));

        string response = await service.ImpactAsync("Compute", null, 2, 4_000);

        int dependents = response.IndexOf("dependents:", StringComparison.Ordinal);
        int build = response.IndexOf("method Build — src/Index.cs:20", StringComparison.Ordinal);
        int testsHeading = response.IndexOf("tests:", StringComparison.Ordinal);
        int test = response.IndexOf("method ExploreUsesCompute — tests/IndexTests.cs:5", StringComparison.Ordinal);

        Assert.True(dependents >= 0, response);
        Assert.True(build > dependents, response);
        Assert.True(testsHeading > build, response);
        Assert.True(test > testsHeading, response);
        Assert.DoesNotContain("method Compute — src/Index.cs:10", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImpactOfASymbolNothingDependsOnSaysNoneRatherThanNotFound()
    {
        const string impact = """
            {
              "ambiguous": false,
              "definitions": [
                {
                  "definition": { "id": "a", "name": "Leaf", "kind": "method", "qualifiedName": "NS::Index::Leaf", "filePath": "src/Index.cs", "startLine": 10 },
                  "affected": [
                    { "id": "a", "name": "Leaf", "kind": "method", "filePath": "src/Index.cs", "startLine": 10 }
                  ]
                }
              ]
            }
            """;
        CodeLookupService service = Service(FakeByCommand(impact: impact), query: new StubQuery(CitingAnswer));

        string response = await service.ImpactAsync("Leaf", null, 2, 4_000);

        Assert.Contains("dependents: none", response, StringComparison.Ordinal);
        Assert.DoesNotContain("No symbol named", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImpactDocumentsSectionComesFromTheDocumentsCitingLookup()
    {
        CodeLookupService service = Service(
            FakeByCommand(impact: Fixture("impact.json")),
            query: new StubQuery(CitingAnswer));

        string response = await service.ImpactAsync("ComputeTopicConfidence", null, 2, 4_000);

        Assert.Contains("documents:", response, StringComparison.Ordinal);
        Assert.Contains("DocumentIndex — docs/search/index.md", response, StringComparison.Ordinal);
        Assert.Contains("Search architecture — docs/search/architecture.md", response, StringComparison.Ordinal);
        Assert.DoesNotContain("code-refs", response, StringComparison.Ordinal);
        Assert.Equal(1, Occurrences(response, Provenance));
    }

    [Fact]
    public async Task ImpactListsTheDependentsOfTheRealIndexOutput()
    {
        CodeLookupService service = Service(FakeByCommand(impact: Fixture("impact.json")), query: new StubQuery(CitingAnswer));

        string response = await service.ImpactAsync("ComputeTopicConfidence", null, 2, 4_000);

        Assert.Contains(
            "dependents:\nmethod BuildFirstAnswer — src/KyberWeave.Application/Docs/Search/DocumentIndex.Explore.cs:79",
            response.ReplaceLineEndings("\n"),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImpactPassesTheFileAndDepthToCodeGraph()
    {
        FakeCodeGraphCli cli = FakeByCommand(impact: Fixture("impact.json"));
        CodeLookupService service = Service(cli, query: new StubQuery(CitingAnswer));

        _ = await service.ImpactAsync("ComputeTopicConfidence", "DocumentIndex.Explore.cs", 9, 4_000);

        Assert.Equal(["impact", "-j", "-f", "DocumentIndex.Explore.cs", "-d", "3", "--", "ComputeTopicConfidence"], cli.Calls[0]);
    }

    [Fact]
    public async Task ImpactFitsTheBudgetAndSaysWhatItLeftOut()
    {
        StringBuilder affected = new();
        for (int index = 0; index < 60; index++)
        {
            if (index > 0) affected.Append(',');
            affected.Append(CultureInfo.InvariantCulture, $$"""
                { "id": "{{index}}", "name": "DependentNumber{{index}}", "kind": "method", "filePath": "src/Dependents.cs", "startLine": {{index + 1}} }
                """);
        }

        string impact = $$"""
            { "ambiguous": false, "definitions": [ { "definition": { "id": "target", "name": "Compute", "kind": "method", "qualifiedName": "NS::Index::Compute", "filePath": "src/Index.cs", "startLine": 10 }, "affected": [ {{affected}} ] } ] }
            """;
        CodeLookupService service = Service(FakeByCommand(impact: impact), query: new StubQuery(CitingAnswer));

        string response = await service.ImpactAsync("Compute", null, 2, 1_000);

        Assert.True(response.Length <= 1_000, $"response was {response.Length} characters");
        // One definition: a file would not shorten the list.
        Assert.Contains("more; raise charBudget, or pass a smaller depth.", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AListCutShortNamesOnlyWhatThatToolCanChange()
    {
        string callers = DefinedIn("callers", string.Join(',', Enumerable.Range(1, 300).Select(index =>
            string.Create(CultureInfo.InvariantCulture, $"src/A{index}.cs"))));
        string flow = "**Flow**\n\n" + string.Concat(Enumerable.Repeat("1. Explore (src/Explore.cs:1) a step of the path\n", 900));
        CodeLookupService service = Service(FakeByCommand(callers: callers, explore: flow));

        Assert.Contains(" more; raise charBudget, or pass file or a smaller limit.", await service.CallersAsync("Solo", null, 20, 4_000), StringComparison.Ordinal);
        Assert.Contains(" more; pass file or a smaller limit.", await service.CallersAsync("Solo", null, 20, 20_000), StringComparison.Ordinal);
        Assert.EndsWith(" more; raise charBudget.", await service.TraceCallPathAsync(["Explore", "Solo"], 4_000), StringComparison.Ordinal);
        Assert.EndsWith(" more.", await service.TraceCallPathAsync(["Explore", "Solo"], 20_000), StringComparison.Ordinal);
        Assert.EndsWith(" more; name fewer symbols.", await service.TraceCallPathAsync(["Explore", "Solo", "Run"], 20_000), StringComparison.Ordinal);
    }

    /// <summary>A folder and a file ending each make a path a test by itself.</summary>
    [Theory]
    [InlineData("tests/A.cs")]
    [InlineData("src/Test/A.cs")]
    [InlineData("src/ATests.cs")]
    [InlineData("src/a.test.ts")]
    [InlineData("src/a.spec.ts")]
    public async Task ImpactWithOnlyTestsSaysThatNoProductionCodeDepends(string path)
    {
        string impact = DefinedIn("affected", "src/A.cs").Replace("use/src/A.cs", path, StringComparison.Ordinal);

        string response = await Service(FakeByCommand(impact: impact)).ImpactAsync("Solo", null, 2, 4_000);

        Assert.Contains(
            $"\nproduction dependents: none linked by the index\ntests:\nmethod Uses — {path}:7\n",
            response,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task TraceKeepsOnlyTheFlowSection()
    {
        FakeCodeGraphCli cli = FakeByCommand(explore: Fixture("explore-flow.txt"));
        CodeLookupService service = Service(cli);

        string response = await service.TraceCallPathAsync(["Explore", "BuildFirstAnswer", "ComputeTopicConfidence"], 4_000);

        Assert.Contains("**Flow (call path among the symbols you queried)**", response, StringComparison.Ordinal);
        Assert.Contains("1. Explore (src/KyberWeave.Application/Docs/Search/DocumentIndex.Explore.cs:35)", response, StringComparison.Ordinal);
        Assert.Contains("   ↓ calls", response, StringComparison.Ordinal);
        Assert.Contains("3. ComputeTopicConfidence (src/KyberWeave.Application/Docs/Search/DocumentIndex.Explore.cs:957)", response, StringComparison.Ordinal);
        Assert.DoesNotContain("Blast radius", response, StringComparison.Ordinal);
        Assert.DoesNotContain("Relationships", response, StringComparison.Ordinal);
        Assert.DoesNotContain("Source Code", response, StringComparison.Ordinal);
        Assert.DoesNotContain("```", response, StringComparison.Ordinal);
        Assert.Equal(["explore", "--max-files", "3", "--", "Explore", "BuildFirstAnswer", "ComputeTopicConfidence"], cli.Arguments);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public async Task TraceRejectsASymbolCountOutsideTwoToFourInsteadOfTruncating(int count)
    {
        FakeCodeGraphCli cli = FakeByCommand(explore: Fixture("explore-flow.txt"));
        string[] symbols = [.. Enumerable.Range(0, count).Select(index => $"Symbol{index}")];

        string response = await Service(cli).TraceCallPathAsync(symbols, 4_000);

        Assert.Contains("two to four symbol names", response, StringComparison.Ordinal);
        Assert.Contains($"got {count}", response, StringComparison.Ordinal);
        Assert.Empty(cli.Calls);
    }

    [Fact]
    public async Task TraceWithNoFlowSaysSoAndListsEachLocationFromTheQuery()
    {
        CodeLookupService service = Service(
            FakeByCommand(explore: Fixture("explore-max3.txt"), query: Fixture("query.json")));

        string response = await service.TraceCallPathAsync(["SelectWindow", "BuildFirstAnswer"], 4_000);

        Assert.Contains("No call path found between these symbols in the code index.", response, StringComparison.Ordinal);
        Assert.Contains(
            "DocumentIndexHost — src/KyberWeave.Application/Docs/Search/DocumentIndexHost.cs:50",
            response,
            StringComparison.Ordinal);
        Assert.DoesNotContain("```", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TraceFitsTheBudget()
    {
        CodeLookupService service = Service(FakeByCommand(explore: Fixture("explore-flow.txt")));

        string response = await service.TraceCallPathAsync(["Explore", "BuildFirstAnswer"], 1_000);

        Assert.True(response.Length <= 1_000, $"response was {response.Length} characters");
    }

    [Fact]
    public async Task WritesAreListedProductionFirstWithTheLimitLineLast()
    {
        FakeCodeGraphCli cli = FakeByCommand(
            query: """
                [
                  { "node": { "kind": "property", "qualifiedName": "NS::Thing::Value", "filePath": "src/Thing.cs", "startLine": 3 } }
                ]
                """,
            callers: """
                {
                  "ambiguous": false,
                  "definitions": [
                    {
                      "definition": { "id": "v", "name": "Value", "kind": "property", "qualifiedName": "NS::Thing::Value", "filePath": "src/Thing.cs", "startLine": 3 },
                      "callers": [
                        { "name": "Set", "kind": "method", "filePath": "src/Thing.cs", "startLine": 5 },
                        { "name": "SetsIt", "kind": "method", "filePath": "tests/ThingTests.cs", "startLine": 7 }
                      ]
                    }
                  ]
                }
                """);
        FakeFileSystem files = new FakeFileSystem()
            .WithFile("src/Thing.cs", "    Value = 1;\n    // Value = 2;\n    if (Value == 3) { }\n")
            .WithFile("tests/ThingTests.cs", "var thing = new Thing { Value = 9 };\nValue => 1;\n");

        string response = await Service(cli, files).WritesAsync("Value", null, 4_000);

        int production = response.IndexOf("src/Thing.cs:1  Value = 1;", StringComparison.Ordinal);
        int test = response.IndexOf("tests/ThingTests.cs:1  var thing = new Thing { Value = 9 };", StringComparison.Ordinal);
        Assert.True(production >= 0, response);
        Assert.True(test > production, response);
        Assert.DoesNotContain("// Value", response, StringComparison.Ordinal);
        Assert.DoesNotContain("Value == 3", response, StringComparison.Ordinal);
        Assert.DoesNotContain("Value => 1", response, StringComparison.Ordinal);
        Assert.EndsWith(LimitLine("Value"), response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WritesFallsBackToGitGrepWhenCodeGraphYieldsNoFile()
    {
        FakeCodeGraphCli cli = FakeByCommand(
            query: "[]",
            callers: "ℹ Symbol \"_value\" not found");
        FakeFileSystem files = new FakeFileSystem().WithFile("src/Thing.cs", "    _value = 1;\n");
        FakeProcessRunner runner = ProcessRunner(gitGrep: "src/Thing.cs\n");
        CodeLookupService service = Service(cli, files, runner);

        string response = await service.WritesAsync("_value", null, 4_000);

        Assert.Contains("src/Thing.cs:1  _value = 1;", response, StringComparison.Ordinal);
        Assert.Contains(
            runner.Calls,
            call => call.Argv.SequenceEqual(
                ["git", "-c", "core.fsmonitor=false", "grep", "-l", "-w", "-e", "_value", "--", "*.cs", "*.ts", "*.tsx", "*.js", "*.py", "*.go", "*.java"]));
    }

    [Fact]
    public async Task WritesCapsTheCandidateFilesAndSaysHowManyItSkipped()
    {
        FakeFileSystem files = new FakeFileSystem();
        StringBuilder grep = new();
        for (int index = 0; index < 402; index++)
        {
            string path = FormattableString.Invariant($"src/File{index}.cs");
            files.WithFile(path, index == 0 ? "    Value = 1;\n" : "    return Value;\n");
            grep.Append(path).Append('\n');
        }

        FakeCodeGraphCli cli = FakeByCommand(query: "[]", callers: "ℹ Symbol \"Value\" not found");

        string response = await Service(cli, files, ProcessRunner(grep.ToString())).WritesAsync("Value", null, 20_000);

        Assert.Contains("skipped 2 file(s) over the 400-file cap", response, StringComparison.Ordinal);
        Assert.Contains("Value = 1;", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WritesSkipsAFileLargerThanOneMegabyteAndSaysSo()
    {
        string huge = "// " + new string('x', 1_100_000) + "\n    Value = 1;\n";
        FakeCodeGraphCli cli = FakeByCommand(
            query: """
                [
                  { "node": { "kind": "property", "qualifiedName": "NS::Thing::Value", "filePath": "src/Huge.cs", "startLine": 3 } }
                ]
                """,
            callers: "ℹ Symbol \"Value\" not found");
        FakeFileSystem files = new FakeFileSystem().WithFile("src/Huge.cs", huge);

        string response = await Service(cli, files).WritesAsync("Value", null, 4_000);

        Assert.Contains("skipped 1 file(s) larger than 1 MB", response, StringComparison.Ordinal);
        Assert.DoesNotContain("Value = 1;", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WritesReportsAFailedGitGrepInsteadOfAnEmptyCandidateList()
    {
        FakeCodeGraphCli cli = FakeByCommand(query: "[]", callers: "ℹ Symbol \"Value\" not found");
        FakeProcessRunner runner = new(new FakeClock())
        {
            Respond = argv => argv.Count > 3 && argv[0] == "git" && argv[1] == "-c" && argv[2] == "core.fsmonitor=false" && argv[3] == "grep"
                ? new ProcessRunResult(128, string.Empty, false) { StandardError = "fatal: not a git repository" }
                : new ProcessRunResult(1, string.Empty, false),
        };

        string response = await Service(cli, new FakeFileSystem(), runner).WritesAsync("Value", null, 4_000);

        Assert.Contains("git grep", response, StringComparison.Ordinal);
        Assert.Contains("fatal: not a git repository", response, StringComparison.Ordinal);
        Assert.Contains("no write to 'Value' found", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WritesReportsATimedOutGitGrep()
    {
        FakeCodeGraphCli cli = FakeByCommand(query: "[]", callers: "ℹ Symbol \"Value\" not found");
        FakeProcessRunner runner = new(new FakeClock())
        {
            Respond = argv => argv.Count > 3 && argv[0] == "git" && argv[1] == "-c" && argv[2] == "core.fsmonitor=false" && argv[3] == "grep"
                ? new ProcessRunResult(0, string.Empty, true)
                : new ProcessRunResult(1, string.Empty, false),
        };

        string response = await Service(cli, new FakeFileSystem(), runner).WritesAsync("Value", null, 4_000);

        Assert.Contains("git grep did not finish", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WritesTreatsAGitGrepExitOfOneAsNoMatchWithoutAFailureLine()
    {
        FakeCodeGraphCli cli = FakeByCommand(query: "[]", callers: "ℹ Symbol \"Value\" not found");
        FakeProcessRunner runner = ProcessRunner(gitGrep: string.Empty);

        string response = await Service(cli, new FakeFileSystem(), runner).WritesAsync("Value", null, 4_000);

        Assert.DoesNotContain("git grep", response, StringComparison.Ordinal);
        Assert.Contains("no write to 'Value' found", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WritesRejectsAMemberThatStartsWithADashWithoutRunningGitGrep()
    {
        FakeProcessRunner runner = ProcessRunner(gitGrep: "src/Thing.cs\n");

        string response = await Service(FakeByCommand(), new FakeFileSystem(), runner).WritesAsync("-v", null, 4_000);

        Assert.Contains("must not start with '-'", response, StringComparison.Ordinal);
        Assert.Contains(Provenance, response, StringComparison.Ordinal);
        Assert.Empty(runner.Calls);
        Assert.DoesNotContain("no write to", response, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("denied")]
    [InlineData("illegal")]
    public async Task WritesReportsAFileWhosePathCannotBeResolvedAsUnreadable(string failure)
    {
        string path = failure == "denied" ? "src/NoMeta/Link.cs" : "src/Bad\0Name.cs";
        FakeCodeGraphCli cli = FakeByCommand(
            query: $$"""
                [
                  { "node": { "kind": "property", "qualifiedName": "NS::Thing::Value", "filePath": "{{path.Replace("\0", "\\u0000", StringComparison.Ordinal)}}", "startLine": 3 } }
                ]
                """,
            callers: "ℹ Symbol \"Value\" not found");
        FakeFileSystem files = failure == "denied" ? new FakeFileSystem().WithLinkTargetDenied(path) : new FakeFileSystem();

        string response = await Service(cli, files).WritesAsync("Value", null, 4_000);

        Assert.Contains("could not read 1 file(s)", response, StringComparison.Ordinal);
        Assert.Contains("no write to 'Value' found", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WritesReportsAFileItCouldNotReadRatherThanCallingItAbsent()
    {
        FakeCodeGraphCli cli = FakeByCommand(
            query: """
                [
                  { "node": { "kind": "property", "qualifiedName": "NS::Thing::Value", "filePath": "src/Locked.cs", "startLine": 3 } }
                ]
                """,
            callers: "ℹ Symbol \"Value\" not found");
        FakeFileSystem files = new FakeFileSystem().WithUnreadableFile("src/Locked.cs");

        string response = await Service(cli, files).WritesAsync("Value", null, 4_000);

        Assert.Contains("could not read 1 file(s)", response, StringComparison.Ordinal);
        Assert.Contains("src/Locked.cs", response, StringComparison.Ordinal);
        Assert.Contains("no write to 'Value' found", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WritesSkipsFilesWhosePathLeavesTheRepositoryRoot()
    {
        FakeCodeGraphCli cli = FakeByCommand(
            query: """
                [
                  { "node": { "kind": "property", "qualifiedName": "NS::Thing::Value", "filePath": "/etc/passwd", "startLine": 1 } },
                  { "node": { "kind": "property", "qualifiedName": "NS::Thing::Value", "filePath": "../x", "startLine": 1 } },
                  { "node": { "kind": "property", "qualifiedName": "NS::Thing::Value", "filePath": "/repo/src/Inside.cs", "startLine": 1 } }
                ]
                """,
            callers: "ℹ Symbol \"Value\" not found");
        FakeFileSystem files = new FakeFileSystem()
            .WithFile("/etc/passwd", "Value = 666;\n")
            .WithFile("../x", "Value = 777;\n")
            .WithFile("src/Inside.cs", "    Value = 1;\n");

        string response = await Service(cli, files).WritesAsync("Value", null, 8_000);

        Assert.Contains("Value = 1;", response, StringComparison.Ordinal);
        Assert.DoesNotContain("Value = 666;", response, StringComparison.Ordinal);
        Assert.DoesNotContain("Value = 777;", response, StringComparison.Ordinal);
        Assert.Contains("outside the repository", response, StringComparison.Ordinal);
        Assert.Contains("2 file(s)", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WritesTypeNarrowingReadsOnlyTheMatchingDefinitionFiles()
    {
        FakeCodeGraphCli cli = FakeByCommand(
            query: """
                [
                  { "node": { "kind": "property", "qualifiedName": "NS::First::Value", "filePath": "src/First.cs", "startLine": 3 } },
                  { "node": { "kind": "property", "qualifiedName": "NS::Second::Value", "filePath": "src/Second.cs", "startLine": 3 } }
                ]
                """,
            callers: "ℹ Symbol \"Value\" not found");
        FakeFileSystem files = new FakeFileSystem()
            .WithFile("src/First.cs", "    first.Value = 1;\n")
            .WithFile("src/Second.cs", "    second.Value = 2;\n");

        string response = await Service(cli, files).WritesAsync("Value", "Second", 4_000);

        Assert.Contains("src/Second.cs:1  second.Value = 2;", response, StringComparison.Ordinal);
        Assert.DoesNotContain("src/First.cs", response, StringComparison.Ordinal);
        Assert.EndsWith(NarrowedLimitLine("Value"), response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WritesWithNoHitSaysSoAndStillEndsWithTheLimitLine()
    {
        FakeCodeGraphCli cli = FakeByCommand(
            query: """
                [
                  { "node": { "kind": "property", "qualifiedName": "NS::Thing::Value", "filePath": "src/Thing.cs", "startLine": 3 } }
                ]
                """,
            callers: "ℹ Symbol \"Value\" not found");
        FakeFileSystem files = new FakeFileSystem().WithFile("src/Thing.cs", "    return Value;\n");

        string response = await Service(cli, files).WritesAsync("Value", null, 4_000);

        Assert.Contains("no write to 'Value' found", response, StringComparison.Ordinal);
        Assert.EndsWith(LimitLine("Value"), response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WritesFindsTheJobWritesAndDropsOtherTypesAtTheWriteSite()
    {
        (FakeCodeGraphCli cli, FakeFileSystem files, FakeProcessRunner runner) = JobWrites();

        string response = await Service(cli, files, runner).WritesAsync("Status", "Job", 8_000);

        Assert.Contains("job.Status = JobStatus.Pending;", response, StringComparison.Ordinal);
        Assert.Contains("job.Status = status;", response, StringComparison.Ordinal);
        Assert.Contains("job.Status = JobStatus.Completed;", response, StringComparison.Ordinal);
        Assert.DoesNotContain("assignment.Status", response, StringComparison.Ordinal);
        Assert.DoesNotContain("StatusCodes.Status400BadRequest", response, StringComparison.Ordinal);
        Assert.DoesNotContain("StatusCodes.Status500InternalServerError", response, StringComparison.Ordinal);
        Assert.DoesNotContain("job.Status ==", response, StringComparison.Ordinal);
        Assert.EndsWith(NarrowedLimitLine("Status"), response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutATypeAWriteThroughAnotherReceiverIsStillReported()
    {
        (FakeCodeGraphCli cli, FakeFileSystem files, FakeProcessRunner runner) = JobWrites();

        string response = await Service(cli, files, runner).WritesAsync("Status", null, 8_000);

        Assert.Contains("job.Status = JobStatus.Pending;", response, StringComparison.Ordinal);
        Assert.Contains("assignment.Status = status;", response, StringComparison.Ordinal);
        Assert.DoesNotContain("job.Status ==", response, StringComparison.Ordinal);
        Assert.EndsWith(LimitLine("Status"), response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WritesQueriesPropertiesWithAHighLimitThenFieldsWhenNothingIsFound()
    {
        FakeCodeGraphCli cli = FakeByCommand(query: "[]", callers: "ℹ Symbol \"Status\" not found");

        _ = await Service(cli, new FakeFileSystem(), ProcessRunner(gitGrep: string.Empty))
            .WritesAsync("Status", "Job", 4_000);

        Assert.Contains(cli.Calls, call => call.SequenceEqual(["query", "-j", "-l", "200", "-k", "property", "--", "Status"]));
        Assert.Contains(cli.Calls, call => call.SequenceEqual(["query", "-j", "-l", "200", "-k", "field", "--", "Status"]));
    }

    [Fact]
    public async Task WritesScansGitGrepCandidatesEvenWhenCallersNameFiles()
    {
        FakeCodeGraphCli cli = FakeByCommand(
            query: "[]",
            callers: """
                {
                  "ambiguous": false,
                  "definitions": [
                    {
                      "definition": { "id": "v", "name": "Value", "kind": "property", "qualifiedName": "NS::Thing::Value", "filePath": "src/CallerOnly.cs", "startLine": 3 },
                      "callers": [
                        { "name": "Set", "kind": "method", "filePath": "src/CallerOnly.cs", "startLine": 5 }
                      ]
                    }
                  ]
                }
                """);
        FakeFileSystem files = new FakeFileSystem()
            .WithFile("src/CallerOnly.cs", "    Value = 1;\n")
            .WithFile("src/GitOnly.cs", "    Value = 2;\n");
        FakeProcessRunner runner = ProcessRunner(gitGrep: "src/GitOnly.cs\n");

        string response = await Service(cli, files, runner).WritesAsync("Value", null, 4_000);

        Assert.Contains("src/CallerOnly.cs:1  Value = 1;", response, StringComparison.Ordinal);
        Assert.Contains("src/GitOnly.cs:1  Value = 2;", response, StringComparison.Ordinal);
        Assert.Contains(
            runner.Calls,
            call => call.Argv.SequenceEqual(
                ["git", "-c", "core.fsmonitor=false", "grep", "-l", "-w", "-e", "Value", "--", "*.cs", "*.ts", "*.tsx", "*.js", "*.py", "*.go", "*.java"]));
    }

    [Fact]
    public async Task ReadNarrowsABareFileNameToTheIndexedPathWithThatExactName()
    {
        // `codegraph node -f` reads a leading '/' as an absolute path, so the '/name' narrowing the other
        // commands use returns no source here: the bare name is resolved to the indexed path first.
        FakeCodeGraphCli cli = FakeByCommand(
            query: """
                [
                  { "node": { "kind": "method", "qualifiedName": "NS::IJobRepository::GetJobsAsync", "filePath": "src/Contracts/IJobRepository.cs", "startLine": 15 } },
                  { "node": { "kind": "method", "qualifiedName": "NS::JobRepository::GetJobsAsync", "filePath": "src/Data/JobRepository.cs", "startLine": 31 } }
                ]
                """,
            node: Fixture("node.txt"));
        CodeLookupService service = Service(cli);

        _ = await service.ReadSymbolAsync("GetJobsAsync", "JobRepository.cs", 4_000);

        Assert.Equal(["node", "-f", "src/Data/JobRepository.cs", "--", "GetJobsAsync"], cli.Arguments);
    }

    [Fact]
    public async Task ReadReportsABareFileNameThatMatchesTwoIndexedFilesAsAmbiguous()
    {
        FakeCodeGraphCli cli = FakeByCommand(
            query: """
                [
                  { "node": { "kind": "method", "qualifiedName": "A::Foo::Run", "filePath": "src/A/Foo.cs", "startLine": 3 } },
                  { "node": { "kind": "method", "qualifiedName": "B::Foo::Run", "filePath": "src/B/Foo.cs", "startLine": 9 } }
                ]
                """,
            node: Fixture("node.txt"));
        CodeLookupService service = Service(cli);

        string response = await service.ReadSymbolAsync("Run", "Foo.cs", 4_000);

        Assert.Contains("ambiguous: more than one file named 'Foo.cs' defines 'Run'", response, StringComparison.Ordinal);
        Assert.Contains("src/A/Foo.cs, src/B/Foo.cs", response, StringComparison.Ordinal);
        Assert.DoesNotContain(cli.Calls, call => call.Count > 0 && call[0] == "node");
    }

    [Fact]
    public async Task ReadFallsBackToTheGivenFileWhenTheResolutionQueryCannotBeParsed()
    {
        FakeCodeGraphCli cli = FakeByCommand(
            query: """
                [ { "node": { "kind": "method", "qualifiedName": "A::Foo::Run", "filePath": "src/A/Foo.cs", "startLine": 9999999999 } } ]
                """,
            node: Fixture("node.txt"));
        CodeLookupService service = Service(cli);

        _ = await service.ReadSymbolAsync("Run", "Foo.cs", 4_000);

        Assert.Equal(["node", "-f", "Foo.cs", "--", "Run"], cli.Arguments);
    }

    private const string StaleNode = """
        **GetJobsAsync** (method)

        **Location:** src/Data/JobRepository.cs:31

        > ⚠ `src/Data/JobRepository.cs` changed on disk after it was last indexed — the indexed line range for this symbol no longer reliably matches, so its body is omitted rather than risk showing a different symbol's code.
        **Trail — codegraph_node any of these to follow it (no Read needed)**
        """;

    [Fact]
    public async Task ReadSyncsAStaleIndexOnceAndRetries()
    {
        int nodeCalls = 0;
        FakeCodeGraphCli cli = new(arguments => arguments[0] == "node"
            ? new CodeGraphCliResult(0, ++nodeCalls == 1 ? StaleNode : Fixture("node.txt"), string.Empty, TimedOut: false)
            : new CodeGraphCliResult(0, "[]", string.Empty, TimedOut: false));
        FakeProcessRunner runner = new(new FakeClock());

        string response = await Service(cli, runner: runner).ReadSymbolAsync("ComputeTopicConfidence", null, 4_000);

        Assert.Single(runner.Calls, call => call.Argv.SequenceEqual(["codegraph", "sync", "-q", "/repo"]));
        Assert.Equal(2, nodeCalls);
        Assert.Contains("```", response, StringComparison.Ordinal);
        Assert.DoesNotContain("STATUS: TOOL_FAILURE", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadReportsARetryThatFailsAfterTheSyncInsteadOfTheStaleMessage()
    {
        int nodeCalls = 0;
        FakeCodeGraphCli cli = new(arguments => ++nodeCalls == 1
            ? new CodeGraphCliResult(0, StaleNode, string.Empty, TimedOut: false)
            : new CodeGraphCliResult(2, string.Empty, "database is locked", TimedOut: false));
        FakeProcessRunner runner = new(new FakeClock());

        string response = await Service(cli, runner: runner).ReadSymbolAsync("GetJobsAsync", null, 4_000);

        AssertToolFailure(response);
        Assert.Contains("database is locked", response, StringComparison.Ordinal);
        Assert.DoesNotContain("changed after it was indexed", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadSaysTheFileChangedSinceIndexingWhenASyncDoesNotHelp()
    {
        FakeCodeGraphCli cli = new(arguments => new CodeGraphCliResult(0, StaleNode, string.Empty, TimedOut: false));
        FakeProcessRunner runner = new(new FakeClock());

        string response = await Service(cli, runner: runner).ReadSymbolAsync("GetJobsAsync", null, 4_000);

        Assert.Contains("src/Data/JobRepository.cs changed after it was indexed", response, StringComparison.Ordinal);
        Assert.Contains("kyber-weave doctor --ensure", response, StringComparison.Ordinal);
        Assert.DoesNotContain("could not be read as JSON", response, StringComparison.Ordinal);
    }

    private const string GateOutline = """
        **Gate** (class)

        **Location:** src/Gate.cs:3

        <summary>One gate.</summary>

        **Members (2):**

        - Include (property):5 — `IReadOnlyList<string> Include`
        - Run (method):7 — `void ()`

        > Structural outline only. Read `src/Gate.cs` or call codegraph_node on a specific member for its body.
        **Trail — codegraph_node any of these to follow it (no Read needed)**
        **Called by ←** ParseGates (src/Parser.cs:82)
        """;

    private const string GateQuery = """
        [
          { "node": { "kind": "class", "name": "GateRunner", "qualifiedName": "NS::GateRunner", "filePath": "src/Gate.cs", "language": "csharp", "startLine": 3, "endLine": 99 } },
          { "node": { "kind": "class", "name": "Gate", "qualifiedName": "Other::Gate", "filePath": "other/Gate.cs", "language": "csharp", "startLine": 3, "endLine": 4 } },
          { "node": { "kind": "class", "name": "Gate", "qualifiedName": "NS::Gate", "filePath": "src/Gate.cs", "language": "csharp", "startLine": 3, "endLine": 8 } }
        ]
        """;

    // The form feed is not a line break to CodeGraph, so it must not shift the line numbers.
    private const string GateFile =
        "namespace NS;\r\n\f\r\npublic class Gate\r\n{\r\n    public IReadOnlyList<string> Include { get; }\r\n\r\n    public void Run() { }\r\n}\r\npublic class After;\r\n";

    private const string GateSource =
        "```csharp\n3\tpublic class Gate\n4\t{\n5\t    public IReadOnlyList<string> Include { get; }\n6\t\n7\t    public void Run() { }\n8\t}\n```";

    [Fact]
    public async Task ReadReturnsTheSourceOfATypeCodeGraphOnlyOutlines()
    {
        FakeCodeGraphCli cli = FakeByCommand(query: GateQuery, node: GateOutline);

        string response = await Service(cli, new FakeFileSystem().WithFile("src/Gate.cs", GateFile))
            .ReadSymbolAsync("Gate", null, 4_000);

        Assert.Equal($"{Provenance}\n**Location:** src/Gate.cs:3\n\n{GateSource}", response);
        Assert.Equal(["query", "-j", "-l", "200", "-k", "class", "--", "Gate"], cli.Arguments);
    }

    [Fact]
    public async Task ReadListsTheMembersOfATypeThatDoesNotFitAndNamesABudgetThatDoes()
    {
        string file = "\n\npublic class Gate\n{\n" + string.Concat(Enumerable.Repeat("    // a deliberately long line of source\n", 60)) + "}\n";
        string query = GateQuery.Replace("\"endLine\": 8 ", "\"endLine\": 65 ", StringComparison.Ordinal);
        CodeLookupService service = Service(
            FakeByCommand(query: query, node: GateOutline), new FakeFileSystem().WithFile("src/Gate.cs", file));

        string response = await service.ReadSymbolAsync("Gate", null, 1_000);

        Assert.True(response.Length <= 1_000, $"response was {response.Length} characters");
        Assert.DoesNotContain("STATUS: TOOL_FAILURE", response, StringComparison.Ordinal);
        Assert.Contains("**Location:** src/Gate.cs:3", response, StringComparison.Ordinal);
        Assert.Contains("**Members (2):**\n- Include (property):5 — `IReadOnlyList<string> Include`\n- Run (method):7", response, StringComparison.Ordinal);
        Assert.Contains("read one member, for example symbol 'Gate.Include'", response, StringComparison.Ordinal);
        Assert.DoesNotContain("codegraph_node", response, StringComparison.Ordinal);
        Assert.Contains("63 lines", response, StringComparison.Ordinal);
        Assert.Contains("charBudget 3000", response, StringComparison.Ordinal);

        string whole = await service.ReadSymbolAsync("Gate", null, 3_000);

        Assert.EndsWith("65\t}\n```", whole, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadKeepsTheMemberHintWhenTheListItselfDoesNotFit()
    {
        string members = string.Concat(Enumerable.Range(1, 200).Select(index =>
            string.Create(CultureInfo.InvariantCulture, $"- Member{index} (method):{index} — `void (int value)`\n")));
        string node = $"**Gate** (class)\n\n**Location:** src/Gate.cs:3\n\n**Members (400):**\n\n{members}\n\n... (output truncated)";

        string response = await Service(FakeByCommand(query: "[]", node: node)).ReadSymbolAsync("Gate", null, 1_000);
        string largest = await Service(FakeByCommand(query: "[]", node: node)).ReadSymbolAsync("Gate", null, 20_000);

        Assert.True(response.Length <= 1_000, $"response was {response.Length} characters");
        Assert.Contains("more; raise charBudget.", response, StringComparison.Ordinal);
        Assert.Contains("for example symbol 'Gate.Member1'", response, StringComparison.Ordinal);
        Assert.Contains("- Member200 (method):200 — `void (int value)`\n… CodeGraph cut the list here.", largest, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("this is not json", "src/Gate.cs")]
    [InlineData("[]", "src/Gate.cs")]
    [InlineData(GateQuery, "src/Moved.cs")]
    public async Task ReadListsTheMembersWhenTheSourceCannotBeRead(string query, string file)
    {
        string response = await Service(
                FakeByCommand(query: query, node: GateOutline), new FakeFileSystem().WithFile(file, GateFile))
            .ReadSymbolAsync("Gate", null, 4_000);

        Assert.DoesNotContain("STATUS: TOOL_FAILURE", response, StringComparison.Ordinal);
        Assert.Contains("- Include (property):5", response, StringComparison.Ordinal);
        Assert.Contains("read one member, for example symbol 'Gate.Include'", response, StringComparison.Ordinal);
    }

    private const string StaleGateNotice =
        "> ⚠ `src/Gate.cs` changed on disk after it was last indexed, so the indexed line range for this symbol may no longer match.\n\n";

    private static string Stale(string node) =>
        node.Replace("**Members", StaleGateNotice + "**Members", StringComparison.Ordinal)
            .Replace("```csharp", StaleGateNotice + "```csharp", StringComparison.Ordinal);

    [Fact]
    public async Task ReadSyncsBeforeReadingAnOutlinedTypeFromAFileThatChanged()
    {
        FakeProcessRunner runner = new(new FakeClock());
        string Moved(string text) => runner.Calls.Count == 0
            ? text
            : text.Replace("Gate.cs:3", "Gate.cs:4", StringComparison.Ordinal)
                .Replace("\"startLine\": 3, \"endLine\": 8 ", "\"startLine\": 4, \"endLine\": 9 ", StringComparison.Ordinal);
        FakeCodeGraphCli cli = new(arguments => new CodeGraphCliResult(
            0,
            arguments[0] == "query" ? Moved(GateQuery) : runner.Calls.Count == 0 ? Stale(GateOutline) : Moved(GateOutline),
            string.Empty,
            TimedOut: false));

        string response = await Service(cli, new FakeFileSystem().WithFile("src/Gate.cs", "// added\r\n" + GateFile), runner)
            .ReadSymbolAsync("Gate", null, 4_000);

        Assert.Single(runner.Calls, call => call.Argv.SequenceEqual(["codegraph", "sync", "-q", "/repo"]));
        Assert.StartsWith($"{Provenance}\n**Location:** src/Gate.cs:4\n\n```csharp\n4\tpublic class Gate\n", response, StringComparison.Ordinal);
        Assert.EndsWith("\n9\t}\n```", response, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(GateOutline)]
    [InlineData("**Gate** (class)\n\n**Location:** src/Gate.cs:3\n\n```csharp\n1\tnamespace NS;\n2\t\n\n... (output truncated)")]
    public async Task ReadDoesNotReadAChangedFileByItsOldLineNumbersWhenASyncDoesNotHelp(string node)
    {
        string response = await Service(
                FakeByCommand(query: GateQuery, node: Stale(node)), new FakeFileSystem().WithFile("src/Gate.cs", "// added\n" + GateFile))
            .ReadSymbolAsync("Gate", null, 4_000);

        Assert.Contains("src/Gate.cs changed after it was indexed", response, StringComparison.Ordinal);
        Assert.Contains("kyber-weave doctor --ensure", response, StringComparison.Ordinal);
        Assert.DoesNotContain("```", response, StringComparison.Ordinal);
        Assert.DoesNotContain("STATUS: TOOL_FAILURE", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadKeepsTheCurrentFileCodeGraphPrintedForAChangedSymbolWhenASyncDoesNotHelp()
    {
        const string node = "**Gate** (class)\n\n**Location:** src/Gate.cs:3 — ⚠ as of the last index sync\n\n```csharp\n1\t// added\n2\tpublic class Gate;\n```";

        string response = await Service(Fake(node: Stale(node))).ReadSymbolAsync("Gate", null, 4_000);

        Assert.Equal(
            $"{Provenance}\n**Location:** src/Gate.cs:3 — ⚠ as of the last index sync\n\n```csharp\n1\t// added\n2\tpublic class Gate;\n```",
            response);
    }

    [Fact]
    public async Task ReadOfASymbolTheSyncRemovedIsNotFoundRatherThanAToolFailure()
    {
        int nodeCalls = 0;
        FakeCodeGraphCli cli = new(_ => new CodeGraphCliResult(
            0, ++nodeCalls == 1 ? Stale(GateOutline) : "Symbol \"Gate\" not found in the codebase", string.Empty, TimedOut: false));

        string response = await Service(cli, runner: new FakeProcessRunner(new FakeClock())).ReadSymbolAsync("Gate", null, 4_000);

        Assert.DoesNotContain("STATUS: TOOL_FAILURE", response, StringComparison.Ordinal);
        Assert.Contains("No symbol named 'Gate' in the code index.", response, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("**Note** (method)\n\n**Location:** src/Note.cs:3\n\n```csharp\n3\t// `a` changed on disk after it was last indexed\n```")]
    [InlineData("**Gate** (class)\n\n**Location:** src/A.cs:3\n\n```csharp\n3\tclass Gate;\n```\n\n---\n\n**Gate** (class)\n\n**Location:** src/Gate.cs:3\n\n" + StaleGateNotice)]
    public async Task ReadDoesNotSyncWhenTheAnsweredSymbolsFileHasNotChanged(string node)
    {
        FakeProcessRunner runner = new(new FakeClock());

        string response = await Service(Fake(node: node), runner: runner).ReadSymbolAsync("Gate", null, 4_000);

        Assert.Empty(runner.Calls);
        Assert.Contains("```csharp\n3\t", response, StringComparison.Ordinal);
    }

    private const string WorktreeNotice =
        "⚠ CodeGraph results below come from a different git worktree (/main), not where you're working (/repo) — they may reflect another branch.\n\n";

    private const string WorktreeWarning =
        "This comes from another worktree's index and may differ from this checkout; run: kyber-weave doctor --ensure . to index this one.";

    [Fact]
    public async Task ReadOfANameTheOtherWorktreesIndexLacksIsNotFoundRatherThanAToolFailure()
    {
        string response = await Service(Fake(node: WorktreeNotice + "Symbol \"OnlyOnThisBranch\" not found in the codebase"))
            .ReadSymbolAsync("OnlyOnThisBranch", null, 4_000);

        Assert.DoesNotContain("STATUS: TOOL_FAILURE", response, StringComparison.Ordinal);
        Assert.Contains("No symbol named 'OnlyOnThisBranch' in the code index.", response, StringComparison.Ordinal);
        Assert.EndsWith(WorktreeWarning, response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadDoesNotSayTheListWasCutWhenOnlyTheTrailWas()
    {
        string response = await Service(FakeByCommand(query: "[]", node: GateOutline + "\n\n... (output truncated)"))
            .ReadSymbolAsync("Gate", null, 4_000);

        Assert.Contains("- Run (method):7 — `void ()`\nThe source could not be read", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadDoesNotMixThisCheckoutsFileWithAnotherWorktreesIndex()
    {
        string response = await Service(
                FakeByCommand(query: GateQuery, node: WorktreeNotice + GateOutline),
                new FakeFileSystem().WithFile("src/Gate.cs", GateFile))
            .ReadSymbolAsync("Gate", null, 4_000);

        string method = await Service(Fake(node: WorktreeNotice + Fixture("node.txt"))).ReadSymbolAsync("ComputeTopicConfidence", null, 4_000);

        Assert.DoesNotContain("```", response, StringComparison.Ordinal);
        Assert.Contains("- Include (property):5", response, StringComparison.Ordinal);
        Assert.Contains($"**Location:** src/Gate.cs:3\n{WorktreeWarning}\n", response, StringComparison.Ordinal);
        Assert.Contains($"DocumentIndex.Explore.cs:957\n{WorktreeWarning}\n", method, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAtTheLargestBudgetSaysWhichLineToContinueFromInsteadOfAskingForMore()
    {
        string response = await Service(Fake(node: LongNode(600))).ReadSymbolAsync("Big", null, CodeLookupService.MaxCharBudget);

        Match note = Regex.Match(response, "more lines left out; read src/Big.cs from line (?<line>[0-9]+) for the rest\\.$");
        Assert.True(note.Success, response[^200..]);
        int next = int.Parse(note.Groups["line"].Value, CultureInfo.InvariantCulture);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"\n{next - 1}\tline {next - 1} "), response, StringComparison.Ordinal);
        Assert.DoesNotContain(string.Create(CultureInfo.InvariantCulture, $"\n{next}\t"), response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadOfATypeOverTheLargestBudgetPointsOnlyAtItsMembers()
    {
        string file = "\n\npublic class Gate\n{\n" + string.Concat(Enumerable.Repeat("    // a deliberately long line of source\n", 600)) + "}\n";
        string query = GateQuery.Replace("\"endLine\": 8 ", "\"endLine\": 605 ", StringComparison.Ordinal);

        string response = await Service(
                FakeByCommand(query: query, node: GateOutline), new FakeFileSystem().WithFile("src/Gate.cs", file))
            .ReadSymbolAsync("Gate", null, CodeLookupService.MaxCharBudget);

        Assert.EndsWith(
            "The source is 603 lines, more than the largest charBudget holds: read one member, for example symbol 'Gate.Include'.",
            response,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadDoesNotGiveAClassTheSourceOfItsConstructor()
    {
        string node = "**2 definitions named \"Gate\"**\nReturning 2 in full — pick the one you need (no Read required).\n\n"
            + GateOutline
            + "\n\n---\n\n**Gate** (method)\n\n**Location:** src/Gate.cs:6\n\n```csharp\n6\t    public Gate() { }\n```";

        string withFile = await Service(
                FakeByCommand(query: GateQuery, node: node), new FakeFileSystem().WithFile("src/Gate.cs", GateFile))
            .ReadSymbolAsync("Gate", null, 4_000);
        string withoutFile = await Service(FakeByCommand(query: GateQuery, node: node)).ReadSymbolAsync("Gate", null, 4_000);

        Assert.Equal($"{Provenance}\n**Location:** src/Gate.cs:3\n\n{GateSource}", withFile);
        Assert.DoesNotContain("public Gate()", withoutFile, StringComparison.Ordinal);
        Assert.Contains("- Include (property):5", withoutFile, StringComparison.Ordinal);
    }

    /// <summary>Without the source, the last listed member is the last line known to be inside the type.</summary>
    [Theory]
    [InlineData(6, false)]
    [InlineData(7, false)]
    [InlineData(8, true)]
    [InlineData(900, true)]
    public async Task ReadWithoutTheSourceStillNamesALaterDefinitionInTheSameFile(int line, bool named)
    {
        string node = GateOutline
            + string.Create(CultureInfo.InvariantCulture, $"\n\n---\n\n**Gate** (class)\n\n**Location:** src/Gate.cs:{line}\n\n```csharp\n{line}\tclass Gate;\n```");

        string response = await Service(FakeByCommand(query: "[]", node: node)).ReadSymbolAsync("Gate", null, 4_000);

        string other = named
            ? $"\nAlso defined at src/Gate.cs:{line}; file cannot choose between definitions in one file, so read the file from the line you need."
            : string.Empty;
        Assert.StartsWith($"{Provenance}\n**Location:** src/Gate.cs:3{other}\n\n**Members (2):**\n", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadNamesTheOtherDefinitionsOfAnAmbiguousName()
    {
        const string node = """
            **4 definitions named "Run"**
            Returning 2 in full; 2 more listed below — pick the one you need (no Read required).

            **Run** (method)

            **Location:** src/A.cs:3

            ```csharp
            3	    void Run() { }
            ```

            ---

            **Run** (method)

            **Location:** src/B.cs:9

            ```csharp
            9	    void Run() { }
            ```

            **Other definitions**
            - `Run` (method) — src/C.cs:12
            - `Run` (method) — src/D.cs:15
            """;

        string response = await Service(Fake(node: node)).ReadSymbolAsync("Run", null, 4_000);

        Assert.Contains(
            "**Location:** src/A.cs:3\nAlso defined at src/B.cs:9, src/C.cs:12, src/D.cs:15; pass file to read one in another file.\n",
            response,
            StringComparison.Ordinal);
        Assert.DoesNotContain("9\t", response, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(
        "src/A.cs:9",
        "Also defined at src/A.cs:9; file cannot choose between definitions in one file, so read the file from the line you need.")]
    [InlineData(
        "src/B.cs:9,src/B.cs:20",
        "Also defined at src/B.cs:9, src/B.cs:20; file cannot choose between definitions in one file, so read the file from the line you need.")]
    [InlineData(
        "src/A.cs:9,src/B.cs:4,src/C.cs:7,src/C.cs:8",
        "Also defined at src/B.cs:4; pass file to read one in another file.\n"
        + "Also defined at src/A.cs:9, src/C.cs:7, src/C.cs:8; file cannot choose between definitions in one file, so read the file from the line you need.")]
    public async Task ReadSaysToPassFileOnlyForADefinitionThatFileAloneReaches(string others, string expected)
    {
        string node = "**Run** (method)\n\n**Location:** src/A.cs:3\n\n```csharp\n3\t    void Run() { }\n```"
            + string.Concat(others.Split(',').Select(other => $"\n\n---\n\n**Run** (method)\n\n**Location:** {other}\n\n```csharp\n9\t    void Run(int a) {{ }}\n```"));

        string response = await Service(Fake(node: node)).ReadSymbolAsync("Run", null, 4_000);

        Assert.Equal($"{Provenance}\n**Location:** src/A.cs:3\n{expected}\n\n```csharp\n3\t    void Run() {{ }}\n```", response);
    }

    /// <summary>CodeGraph matches a file by the end of its path, so one path can select definitions in several files.</summary>
    private static string TwoFiles(string first, string second) =>
        $"**2 definitions named \"Run\"**\n\n**Run** (method)\n\n**Location:** {first}:3\n\n```csharp\n3\t    void First() {{ }}\n```"
        + $"\n\n---\n\n**Run** (method)\n\n**Location:** {second}:9\n\n```csharp\n9\t    void Second() {{ }}\n```";

    [Theory]
    [InlineData("run.cs", "ambiguous: more than one file named 'run.cs' defines 'Run'; pass the path to choose one: Run.cs, RUN.CS")]
    [InlineData("RUN.CS", "**Location:** RUN.CS:9\nAlso defined at Run.cs:3;")]
    public async Task ReadAsksWhichFileWhenTwoAtTheRootDifferOnlyInLetterCase(string file, string expected)
    {
        const string query = """
            [
              { "node": { "kind": "method", "name": "Run", "qualifiedName": "A::Run", "filePath": "Run.cs", "startLine": 3 } },
              { "node": { "kind": "method", "name": "Run", "qualifiedName": "B::Run", "filePath": "RUN.CS", "startLine": 9 } },
              { "node": { "kind": "method", "name": "Run", "qualifiedName": "C::Run", "filePath": "lib/Run.cs", "startLine": 5 } }
            ]
            """;

        string response = await Service(FakeByCommand(query: query, node: TwoFiles("Run.cs", "RUN.CS"))).ReadSymbolAsync("Run", file, 4_000);

        Assert.StartsWith($"{Provenance}\n{expected}", response, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("lib/src/A.cs", "src/A.cs")]
    [InlineData("lib/Run.cs", "Run.cs")]
    [InlineData("lib/Run.cs", "Run.cs", "run.CS")]
    public async Task ReadAnswersWithTheDefinitionInExactlyTheFileGiven(string other, string file, string? given = null)
    {
        string query = $$"""
            [
              { "node": { "kind": "method", "name": "Run", "qualifiedName": "A::Run", "filePath": "{{other}}", "startLine": 3 } },
              { "node": { "kind": "method", "name": "Run", "qualifiedName": "B::Run", "filePath": "{{file}}", "startLine": 9 } }
            ]
            """;

        string response = await Service(FakeByCommand(query: query, node: TwoFiles(other, file))).ReadSymbolAsync("Run", given ?? file, 4_000);

        Assert.Equal(
            $"{Provenance}\n**Location:** {file}:9\nAlso defined at {other}:3; pass file to read one in another file.\n\n```csharp\n9\t    void Second() {{ }}\n```",
            response);
    }

    [Fact]
    public async Task ReadSyncsWhenTheFileGivenChangedEvenIfAnotherDefinitionIsListedFirst()
    {
        string node = TwoFiles("lib/src/Gate.cs", "src/Gate.cs").Replace(":9\n\n", ":9\n\n" + StaleGateNotice, StringComparison.Ordinal);
        FakeProcessRunner given = new(new FakeClock());
        FakeProcessRunner other = new(new FakeClock());

        _ = await Service(Fake(node: node), runner: given).ReadSymbolAsync("Run", "src/Gate.cs", 4_000);
        _ = await Service(Fake(node: node), runner: other).ReadSymbolAsync("Run", "lib/src/Gate.cs", 4_000);

        Assert.Single(given.Calls);
        Assert.Empty(other.Calls);
    }

    /// <summary>A method CodeGraph stopped printing, as it does for any answer over 15,000 characters.</summary>
    private const string CutNode =
        "**Create** (method)\n\n**Location:** src/App.cs:2\n\n```csharp\n2\tvoid Create()\n3\t{\n4\t    One();\n5\t    Tw\n\n... (output truncated)";

    [Fact]
    public async Task ReadReturnsTheWholeOfASourceCodeGraphCut()
    {
        const string query = """
            [ { "node": { "kind": "method", "name": "Create", "qualifiedName": "NS::App::Create", "filePath": "src/App.cs", "language": "csharp", "startLine": 2, "endLine": 6 } } ]
            """;
        FakeFileSystem files = new FakeFileSystem()
            .WithFile("src/App.cs", "class App {\nvoid Create()\n{\n    One();\n    Two();\n}\n}\n");

        string response = await Service(FakeByCommand(query: query, node: CutNode), files)
            .ReadSymbolAsync("App.Create", null, 4_000);

        Assert.Equal(
            $"{Provenance}\n**Location:** src/App.cs:2\n\n```csharp\n2\tvoid Create()\n3\t{{\n4\t    One();\n5\t    Two();\n6\t}}\n```",
            response);
    }

    [Fact]
    public async Task ReadSaysWhereTheSourceStopsWhenCodeGraphCutItAndTheFileCannotBeRead()
    {
        string response = await Service(FakeByCommand(query: "[]", node: CutNode))
            .ReadSymbolAsync("App.Create", null, 20_000);

        Assert.DoesNotContain("STATUS: TOOL_FAILURE", response, StringComparison.Ordinal);
        Assert.Contains("CodeGraph cut this source; read src/App.cs from line 5 for the rest.", response, StringComparison.Ordinal);
        Assert.EndsWith("4\t    One();\n```", response, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("something CodeGraph never printed before")]
    [InlineData("**Gate** (class)\n\n**Location:** src/Gate.cs:3")]
    [InlineData("**Gate** (class)\n\n**Location:** src/Gate.cs:3\n\n```csharp\n3\tpublic class Gate")]
    public async Task ReadOutputWithNeitherSourceNorMembersIsAToolFailureThatDoesNotBlameJson(string node)
    {
        string response = await Service(Fake(node: node)).ReadSymbolAsync("Gate", null, 4_000);

        AssertToolFailure(response);
        Assert.Contains("codegraph node returned neither the source nor the members of 'Gate'", response, StringComparison.Ordinal);
        Assert.DoesNotContain("JSON", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadPassesAFilePathWithASlashUnchanged()
    {
        FakeCodeGraphCli cli = Fake(node: Fixture("node.txt"));
        CodeLookupService service = Service(cli);

        _ = await service.ReadSymbolAsync("ComputeTopicConfidence", "src/KyberWeave.Data/JobRepository.cs", 4_000);

        Assert.Equal(["node", "-f", "src/KyberWeave.Data/JobRepository.cs", "--", "ComputeTopicConfidence"], cli.Arguments);
    }

    [Theory]
    [InlineData("./src/A.cs")]
    [InlineData(@"src\A.cs")]
    [InlineData(@".\src\A.cs")]
    [InlineData("/repo/src/A.cs")]
    public async Task ReadPassesAFileTheWayCodeGraphSpellsIt(string file)
    {
        FakeCodeGraphCli cli = Fake(node: TwoFiles("lib/src/A.cs", "src/A.cs"));

        string response = await Service(cli).ReadSymbolAsync("Run", file, 4_000);

        Assert.Equal(["node", "-f", "src/A.cs", "--", "Run"], cli.Arguments);
        Assert.Contains("**Location:** src/A.cs:9", response, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(@"src\Nope.cs")]
    [InlineData("rc/A.cs")]
    public async Task ReadSaysWhenTheSymbolIsNotInTheFileGiven(string file)
    {
        string response = await Service(Fake(node: TwoFiles("lib/src/A.cs", "src/A.cs"))).ReadSymbolAsync("Run", file, 4_000);

        Assert.StartsWith(
            $"{Provenance}\n**Location:** lib/src/A.cs:3\nNo definition of 'Run' is in '{file}', so this is one in another file.\nAlso defined at src/A.cs:9;",
            response,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SRC/a.cs", "src/A.cs")]
    [InlineData("b/A.cs", "src/b/A.cs")]
    [InlineData("src/b", "src/b/A.cs")]
    [InlineData("LIB/SRC/a.cs", "lib/src/A.cs")]
    public async Task ReadPrefersAWholePathEndingAndAcceptsWhatCodeGraphMatches(string file, string expected)
    {
        string response = await Service(Fake(node: TwoFiles("lib/A.cs", expected))).ReadSymbolAsync("Run", file, 4_000);

        Assert.StartsWith($"{Provenance}\n**Location:** {expected}:9\nAlso defined at lib/A.cs:3;", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CallersPassesTheFileToCodeGraph()
    {
        FakeCodeGraphCli cli = Fake(callers: Fixture("callers.json"));
        CodeLookupService service = Service(cli);

        _ = await service.CallersAsync("ComputeTopicConfidence", "JobRepository.cs", 20, 4_000);

        Assert.Equal(["callers", "-j", "-l", "100000", "-f", "JobRepository.cs", "--", "ComputeTopicConfidence"], cli.Calls[0]);
    }

    /// <summary>A callers or impact answer with one definition of <c>Solo</c>, and one use of it, for each file.</summary>
    private static string DefinedIn(string uses, string files) =>
        "{ \"ambiguous\": true, \"definitions\": ["
        + string.Join(",", files.Split(',').Select((file, index) => string.Create(
            CultureInfo.InvariantCulture,
            $$"""
            {
              "definition": { "id": "d{{index}}", "qualifiedName": "NS::Solo", "filePath": "{{file}}", "startLine": 4 },
              "{{uses}}": [ { "id": "u{{index}}", "kind": "method", "name": "Uses", "filePath": "use/{{file}}", "startLine": 7 } ]
            }
            """)))
        + "] }";

    [Theory]
    [InlineData("Foo.cs", "BarFoo.cs,Foo.cs,sub/Foo.cs", "Foo.cs")]
    [InlineData("./Foo.cs", "BarFoo.cs,Foo.cs,sub/Foo.cs", "Foo.cs")]
    [InlineData("src/Foo.cs", "lib/src/Foo.cs,src/Foo.cs", "src/Foo.cs")]
    [InlineData(@"src\Foo.cs", "lib/src/Foo.cs,src/Foo.cs", "src/Foo.cs")]
    [InlineData(@".\Foo.cs", "BarFoo.cs,Foo.cs,sub/Foo.cs", "Foo.cs")]
    [InlineData("/repo/src/Foo.cs", "lib/src/Foo.cs,src/Foo.cs", "src/Foo.cs")]
    [InlineData(@"SRC\foo.cs", "lib/src/Foo.cs,src/Foo.cs", "src/Foo.cs")]
    [InlineData("src/foo.cs", "src/Foo.cs,src/foo.cs", "src/foo.cs")]
    [InlineData("B/foo.cs", "lib/Foo.cs,src/b/Foo.cs", "src/b/Foo.cs")]
    [InlineData("src/b", "lib/Foo.cs,src/b/Foo.cs", "src/b/Foo.cs")]
    [InlineData("Foo.cs", "lib/Foo.cs,src/BarFoo.cs,sub/Foo.cs", "lib/Foo.cs,sub/Foo.cs")]
    [InlineData("/Foo.cs", "sub/Foo.cs", "sub/Foo.cs")]
    public async Task CallersAndImpactAnswerOnlyForTheFileGiven(string file, string listed, string expected)
    {
        FakeCodeGraphCli cli = FakeByCommand(callers: DefinedIn("callers", listed), impact: DefinedIn("affected", listed));

        string callers = await Service(cli).CallersAsync("Solo", file, 20, 4_000);
        string impact = await Service(cli).ImpactAsync("Solo", file, 2, 4_000);

        string passed = cli.Calls[0][cli.Calls[0].ToList().IndexOf("-f") + 1];
        Assert.DoesNotContain('\\', passed);
        Assert.False(passed.StartsWith("/repo", StringComparison.Ordinal), passed);
        Assert.Equal(passed, cli.Calls.Single(call => call[0] == "impact")[3]);
        string[] files = expected.Split(',');
        Assert.Equal(files, Regex.Matches(callers, "^definition: NS::Solo — (?<file>.+):4$", RegexOptions.Multiline).Select(match => match.Groups["file"].Value));
        Assert.Equal(files, Regex.Matches(callers, "^method Uses — use/(?<file>.+):7$", RegexOptions.Multiline).Select(match => match.Groups["file"].Value));
        Assert.Equal(files, Regex.Matches(impact, "^method Uses — use/(?<file>.+):7$", RegexOptions.Multiline).Select(match => match.Groups["file"].Value));
        Assert.Equal(files.Length > 1, callers.Contains("ambiguous", StringComparison.Ordinal));
        Assert.DoesNotContain("No definition of", callers + impact, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("src/A.cs,src/B.cs")]
    [InlineData("src/BarFoo.cs")]
    public async Task CallersAndImpactSayWhenNoDefinitionIsInTheFileGiven(string listed)
    {
        const string note = "No definition of 'Solo' is in 'Foo.cs', so this is about definitions in other files. Omit file to cover all of them.\n";
        FakeCodeGraphCli cli = FakeByCommand(callers: DefinedIn("callers", listed), impact: DefinedIn("affected", listed));

        string callers = await Service(cli).CallersAsync("Solo", "Foo.cs", 20, 4_000);
        string impact = await Service(cli).ImpactAsync("Solo", "Foo.cs", 2, 4_000);

        Assert.StartsWith($"{Provenance}\n{note}", callers, StringComparison.Ordinal);
        Assert.StartsWith($"{Provenance}\n{note}dependents:\n", impact, StringComparison.Ordinal);
        Assert.All(listed.Split(','), file => Assert.Contains($"definition: NS::Solo — {file}:4", callers, StringComparison.Ordinal));
    }

    private const string UnlinkedCallers = """
        {
          "ambiguous": false,
          "definitions": [
            {
              "definition": { "id": "w", "name": "Writer", "kind": "class", "qualifiedName": "NS::Writer", "filePath": "src/Writer.cs", "startLine": 3 },
              "callers": [
                { "id": "b", "name": "Build", "kind": "method", "filePath": "src/Factory.cs", "startLine": 8 }
              ],
              "edges": [
                { "source": "b", "target": "w", "kind": "references", "line": 8 },
                { "source": "b", "target": "w", "kind": "instantiates", "line": 9 }
              ]
            }
          ]
        }
        """;

    private const string NoCallers = """
        {
          "ambiguous": false,
          "definitions": [
            { "definition": { "id": "w", "name": "Writer", "kind": "class", "qualifiedName": "NS::Writer", "filePath": "src/Writer.cs", "startLine": 3 }, "callers": [] }
          ]
        }
        """;

    private const string Searched = "Text search of .cs, .razor, .cshtml, .xaml, .axaml files: ";

    /// <summary>The query for the callers of every symbol named Writer, which a narrowed answer leaves out.</summary>
    private static readonly string[] EveryWriterCaller = ["callers", "-j", "-l", "100000", "--", "Writer"];

    private static string Mentions(params (string File, int Line, string Text)[] mentions) =>
        string.Concat(mentions.Select(mention =>
            string.Create(CultureInfo.InvariantCulture, $"{mention.File}\0{mention.Line}\0{mention.Text}\n")));

    [Fact]
    public async Task CallersListsARegistrationTheIndexDidNotLink()
    {
        FakeProcessRunner runner = ProcessRunner(Mentions(
            ("src/Writer.cs", 5, "public sealed class Writer"),
            ("src/Services.cs", 12, "    services.AddSingleton<IWriter, Writer>();"),
            ("src/Services.cs", 40, "    _ = typeof(Writer);"),
            ("tests/WriterTests.cs", 7, "    Assert.IsType<Writer>(actual);"),
            ("web/Startup.cs", 2, "    Add<Writer>();")));
        CodeLookupService service = Service(Fake(callers: NoCallers), runner: runner);

        string response = await service.CallersAsync("Writer", null, 20, 4_000);

        Assert.Contains("callers: none linked by the index", response, StringComparison.Ordinal);
        Assert.Contains(
            "src/Services.cs:12  services.AddSingleton<IWriter, Writer>();  (also lines 40)\nweb/Startup.cs:2  Add<Writer>();\ntests/WriterTests.cs:7  Assert.IsType<Writer>(actual);",
            response,
            StringComparison.Ordinal);
        Assert.Contains(Searched + "4 more line(s) in 3 file(s) name 'Writer'", response, StringComparison.Ordinal);
        Assert.DoesNotContain("src/Writer.cs:5", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CallersLeavesOutLinkedLinesAndCommentsFromTheTextSearch()
    {
        FakeProcessRunner runner = ProcessRunner(Mentions(
            ("src/Factory.cs", 8, "public Writer Build() =>"),
            ("src/Factory.cs", 9, "new Writer();"),
            ("src/Factory.cs", 2, "/// <see cref=\"Writer\"/>"),
            ("src/Writer.cs", 3, "public sealed class Writer")));

        string response = await Service(Fake(callers: UnlinkedCallers), runner: runner)
            .CallersAsync("Writer", null, 20, 4_000);

        Assert.Contains("method Build — src/Factory.cs:8", response, StringComparison.Ordinal);
        Assert.EndsWith(Searched + "no other source line names 'Writer'.", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACallerListThatIsWholeOnTheSecondTryIsNotCalledPartial()
    {
        int calls = 0;
        FakeCodeGraphCli cli = new(_ => ++calls == 1
            ? new CodeGraphCliResult(0, string.Empty, string.Empty, TimedOut: true)
            : new CodeGraphCliResult(0, UnlinkedCallers, string.Empty, TimedOut: false));
        FakeProcessRunner runner = ProcessRunner(Mentions(("src/Other.cs", 4, "new Writer();")));

        string response = await Service(cli, runner: runner).CallersAsync("Writer", "src/Writer.cs", 20, 4_000);

        Assert.Equal(EveryWriterCaller, cli.Arguments);
        Assert.Contains("src/Other.cs:4  new Writer();", response, StringComparison.Ordinal);
        Assert.EndsWith("read them before calling 'Writer' unused.", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ANameThatIsNotAnIdentifierIsNotSearchedFor()
    {
        FakeProcessRunner runner = ProcessRunner(string.Empty);

        string response = await Service(Fake(callers: NoCallers), runner: runner).CallersAsync("NS::operator +", null, 20, 4_000);

        Assert.Empty(runner.Calls);
        Assert.EndsWith(
            "\nUses the index did not link were not searched: 'operator +' is not a plain identifier.",
            response,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("NS.Writer")]
    [InlineData("NS::Writer")]
    public async Task CallersSearchesOnlyTheLanguageOfTheDefinition(string symbol)
    {
        FakeProcessRunner runner = ProcessRunner(string.Empty);

        _ = await Service(Fake(callers: NoCallers), runner: runner).CallersAsync(symbol, null, 20, 4_000);

        Assert.Equal(
            ["git", "-c", "core.fsmonitor=false", "grep", "--untracked", "-n", "-z", "-I", "-w", "-F", "-e", "Writer", "--", ":(icase)*.cs", ":(icase)*.razor", ":(icase)*.cshtml", ":(icase)*.xaml", ":(icase)*.axaml"],
            Assert.Single(runner.Calls).Argv);
    }

    [Fact]
    public async Task CallersSaysTheTextSearchFailedInsteadOfReportingNoUse()
    {
        FakeProcessRunner runner = new(new FakeClock())
        {
            Respond = _ => new ProcessRunResult(128, string.Empty, false) { StandardError = "fatal: not a git repository" },
        };

        string response = await Service(Fake(callers: NoCallers), runner: runner).CallersAsync("Writer", null, 20, 4_000);

        Assert.Contains("Uses the index did not link are missing from this answer", response, StringComparison.Ordinal);
        Assert.Contains("fatal: not a git repository", response, StringComparison.Ordinal);
        Assert.DoesNotContain("no other source line", response, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("src/Services.cs:12:text\n")]
    [InlineData("src/Services.cs\0twelve\0text\n")]
    [InlineData("src/Services.cs\00\0text\n")]
    [InlineData("\012\0text\n")]
    public async Task CallersSaysTheTextSearchCouldNotBeReadInsteadOfDroppingALine(string output)
    {
        string response = await Service(Fake(callers: NoCallers), runner: ProcessRunner(output))
            .CallersAsync("Writer", null, 20, 4_000);

        Assert.Contains("git grep returned a line that is not a path, a line number and text", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CallersNarrowedToAFileDoesNotListLinesLinkedToTheOtherDefinitions()
    {
        const string other = """
            {
              "ambiguous": false,
              "definitions": [
                {
                  "definition": { "id": "o", "name": "Writer", "kind": "class", "qualifiedName": "Other::Writer", "filePath": "other/Writer.cs", "startLine": 1 },
                  "callers": [ { "id": "u", "name": "Use", "kind": "method", "filePath": "other/Use.cs", "startLine": 4 } ],
                  "edges": [ { "source": "u", "target": "o", "kind": "instantiates", "line": 5 } ]
                }
              ]
            }
            """;
        FakeCodeGraphCli cli = new(arguments =>
            new CodeGraphCliResult(0, arguments.Contains("-f") ? NoCallers : other, string.Empty, TimedOut: false));
        FakeProcessRunner runner = ProcessRunner(Mentions(
            ("other/Writer.cs", 1, "class Writer"),
            ("other/Use.cs", 5, "new Writer();"),
            ("src/Writer.cs", 3, "class Writer"),
            ("src/Services.cs", 12, "Add<Writer>();")));

        string response = await Service(cli, runner: runner).CallersAsync("Writer", "src/Writer.cs", 20, 4_000);

        Assert.Equal(
            [["callers", "-j", "-l", "100000", "-f", "src/Writer.cs", "--", "Writer"], EveryWriterCaller],
            cli.Calls);
        Assert.Contains("src/Services.cs:12", response, StringComparison.Ordinal);
        Assert.DoesNotContain("other/", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheTextSearchSaysWhichFilesItCoveredWhenTheNameIsAlsoDefinedInAnotherLanguage()
    {
        FakeCodeGraphCli cli = new(arguments => new CodeGraphCliResult(
            0,
            arguments.Contains("-f") ? NoCallers : DefinedIn("callers", "web/writer.ts"),
            string.Empty,
            TimedOut: false));
        FakeProcessRunner runner = ProcessRunner(string.Empty);

        string response = await Service(cli, runner: runner).CallersAsync("Writer", "src/Writer.cs", 20, 4_000);

        Assert.DoesNotContain(":(icase)*.ts", Assert.Single(runner.Calls).Argv);
        Assert.EndsWith("\n" + Searched + "no other source line names 'Writer'.", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALineTooSlowToCheckCostsOnlyTheTextSearch()
    {
        string slow = "* Writer " + string.Concat(Enumerable.Repeat("a<", 200_000));
        CodeLookupService service = Service(
            FakeByCommand(callers: UnlinkedCallers, impact: DefinedIn("affected", "src/Writer.cs")),
            runner: ProcessRunner(Mentions(("src/Bundle.cs", 1, slow))));

        string callers = await service.CallersAsync("Writer", null, 20, 4_000);
        string impact = await service.ImpactAsync("Writer", null, 2, 4_000);

        Assert.Contains("method Build — src/Factory.cs:8", callers, StringComparison.Ordinal);
        Assert.Contains("method Uses — use/src/Writer.cs:7", impact, StringComparison.Ordinal);
        Assert.All(new[] { callers, impact }, answer => Assert.EndsWith(
            "\nUses the index did not link are missing from this answer: a line that names 'Writer' took too long to check.",
            answer,
            StringComparison.Ordinal));
    }

    [Fact]
    public async Task AListCutShortDoesNotNameWhatTheCallerHasUsed()
    {
        string affected = string.Join(',', Enumerable.Range(1, 900).Select(index => string.Create(
            CultureInfo.InvariantCulture,
            $$"""{ "id": "{{index}}", "name": "DependentNumber{{index}}", "kind": "method", "filePath": "src/Dependents.cs", "startLine": {{index}} }""")));
        string impact = $$"""
            { "ambiguous": false, "definitions": [ { "definition": { "id": "target", "name": "Compute", "kind": "method", "qualifiedName": "NS::Index::Compute", "filePath": "src/Index.cs", "startLine": 10 }, "affected": [ {{affected}} ] } ] }
            """;
        CodeLookupService service = Service(FakeByCommand(impact: impact), query: new StubQuery(CitingAnswer));

        Assert.Contains(" more; pass a smaller depth.\n", await service.ImpactAsync("Compute", "src/Index.cs", 2, 20_000), StringComparison.Ordinal);
        Assert.Contains(" more.\n", await service.ImpactAsync("Compute", "src/Index.cs", 1, 20_000), StringComparison.Ordinal);
        Assert.Contains(" more.\n", await service.ImpactAsync("Compute", null, 1, 20_000), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("src/A.cs,src/A.cs", "NS::Solo", " more.")]
    [InlineData("src/A.cs,src/B.cs", "NS::Solo", " more; pass file.")]
    [InlineData("src/A.cs,src/A.cs", "NS::Other::Solo", " more; pass a qualified name.")]
    [InlineData("src/A.cs,src/B.cs", "NS::Other::Solo", " more; pass file or a qualified name.")]
    public async Task ACutCallerListOffersOnlyWhatTellsItsDefinitionsApart(string files, string firstName, string expected)
    {
        string callers = DefinedIn("callers", string.Join(',', Enumerable.Repeat(files, 200)))
            .Replace("\"d0\", \"qualifiedName\": \"NS::Solo\"", $"\"d0\", \"qualifiedName\": \"{firstName}\"", StringComparison.Ordinal);

        string response = await Service(FakeByCommand(callers: callers)).CallersAsync("Solo", null, 1, 20_000);

        Assert.Contains(expected + "\n", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheLimitOfAWriteSearchStaysWhenTheFilesNotScannedDoNotFit()
    {
        string folder = "src/" + new string('d', 180) + "/";
        string query = "[" + string.Join(',', Enumerable.Range(1, 6).Select(index =>
            $$"""{ "node": { "kind": "property", "qualifiedName": "NS::Job::Value", "filePath": "{{folder}}File{{index}}.cs", "startLine": 1 } }""")) + "]";
        FakeFileSystem files = new();
        for (int index = 1; index <= 3; index++) files = files.WithFile($"{folder}File{index}.cs", new string('a', 2_000_000));

        string response = await Service(FakeByCommand(query: query), files, ProcessRunner(string.Empty)).WritesAsync("Value", "Job", 1_000);

        Assert.True(response.Length <= 1_000, $"response was {response.Length} characters");
        Assert.Contains("a write through a receiver named differently is missed.\n", response, StringComparison.Ordinal);
        Assert.Contains("could not read 3 file(s)", response, StringComparison.Ordinal);
    }

    /// <summary>Each line says something else about what was not searched, so none may be lost to a long one above it.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(950)]
    public async Task EveryKindOfFileNotScannedIsSaidWhenTogetherTheyDoNotFit(int longerRoot)
    {
        string provenance = Provenance.Replace("/repo", "/repo" + new string('r', longerRoot), StringComparison.Ordinal);
        string folder = new string('d', 180) + "/";
        string[] paths =
        [
            .. Enumerable.Range(1, 3).Select(index => $"src/{folder}Gone{index}.cs"),
            .. Enumerable.Range(1, 3).Select(index => $"src/{folder}Huge{index}.cs"),
            .. Enumerable.Range(1, 3).Select(index => $"../{folder}Out{index}.cs"),
            $"src/{folder}Slow.cs",
            .. Enumerable.Range(1, 400).Select(index => $"src/Small{index}.cs"),
        ];
        string query = "[" + string.Join(',', paths.Select(path =>
            $$"""{ "node": { "kind": "property", "qualifiedName": "NS::Job::Value", "filePath": "{{path}}", "startLine": 1 } }""")) + "]";
        FakeFileSystem files = new();
        foreach (string path in paths.Where(path => path.Contains("Huge", StringComparison.Ordinal)))
            files = files.WithFile(path, new string('a', 2_000_000));
        foreach (string path in paths.Where(path => path.Contains("Small", StringComparison.Ordinal)))
            files = files.WithFile(path, "return Value;\n");
        files = files.WithFile($"src/{folder}Slow.cs", new string('a', 1_000_000) + " Value = 1;\n");
        FakeProcessRunner failing = new(new FakeClock())
        {
            Respond = _ => new ProcessRunResult(128, string.Empty, false) { StandardError = new string('e', 2_000) },
        };

        string response = await Service(FakeByCommand(query: query), files, failing, query: new StubQuery(provenance: provenance))
            .WritesAsync("Value", "Job", 1_000);

        Assert.True(response.Length <= 1_000, $"response was {response.Length} characters");
        Assert.StartsWith(longerRoot == 0 ? Provenance + "\n" : "provenance: root=/repo", response, StringComparison.Ordinal);
        Assert.Contains("\nno write to 'Value' found in the files", response, StringComparison.Ordinal);
        Assert.Contains("\nText match over ", response, StringComparison.Ordinal);
        Assert.Contains("\ncould not read 3 file(s): src/ddd", response, StringComparison.Ordinal);
        Assert.Contains("\n1 file(s) took too long to scan: ", response, StringComparison.Ordinal);
        Assert.Contains("\ngit grep failed: ", response, StringComparison.Ordinal);
        Assert.Contains("\nskipped 10 file(s) over the 400-file cap.", response, StringComparison.Ordinal);
        Assert.Contains("\nskipped 3 file(s) larger than 1 MB: src/ddd", response, StringComparison.Ordinal);
        Assert.Contains("\nskipped 3 file(s) outside the repository: ../ddd", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhatWasNotScannedIsSaidEvenWhenTheWritesAreCut()
    {
        const string query = """
            [
              { "node": { "kind": "property", "qualifiedName": "NS::Job::Value", "filePath": "src/Blob.cs", "startLine": 1 } },
              { "node": { "kind": "property", "qualifiedName": "NS::Job::Value", "filePath": "src/Job.cs", "startLine": 1 } },
              { "node": { "kind": "property", "qualifiedName": "NS::Job::Value", "filePath": "src/Gone.cs", "startLine": 1 } }
            ]
            """;
        FakeFileSystem files = new FakeFileSystem()
            .WithFile("src/Blob.cs", new string('a', 1_000_000) + " Value = 1;\n")
            .WithFile("src/Job.cs", string.Concat(Enumerable.Repeat("job.Value = 2;\n", 400)));

        string response = await Service(FakeByCommand(query: query), files, ProcessRunner(string.Empty)).WritesAsync("Value", "Job", 1_500);

        Assert.True(response.Length <= 1_500, $"response was {response.Length} characters");
        Assert.Contains(" more; raise charBudget.\nText match over", response, StringComparison.Ordinal);
        Assert.Contains("\ncould not read 1 file(s): src/Gone.cs;", response, StringComparison.Ordinal);
        Assert.EndsWith("\n1 file(s) took too long to scan: src/Blob.cs; a write in one of them would be missed.", response, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(99, "NS::Writer: 150 linked callers; at most 99 are listed above, 51 more past limit; raise limit.")]
    [InlineData(100, "NS::Writer: 150 linked callers; at most 100 are listed above, 50 more past limit; 100 is the most this tool lists.")]
    [InlineData(500, "NS::Writer: 150 linked callers; at most 100 are listed above, 50 more past limit; 100 is the most this tool lists.")]
    public async Task CallersPastTheLargestLimitAreNotBlamedOnTheLimitGiven(int limit, string expected)
    {
        string callers = string.Join(',', Enumerable.Range(1, 150).Select(index => string.Create(
            CultureInfo.InvariantCulture,
            $$"""{ "name": "Build{{index}}", "kind": "method", "filePath": "src/Factory.cs", "startLine": {{index}} }""")));
        string json = $$"""
            { "symbol": "Writer", "ambiguous": false, "definitions": [ { "definition": { "name": "Writer", "kind": "class", "qualifiedName": "NS::Writer", "filePath": "src/Writer.cs", "startLine": 3 }, "callers": [ {{callers}} ], "total": 150, "truncated": false } ] }
            """;

        string response = await Service(FakeByCommand(callers: json)).CallersAsync("Writer", null, limit, 20_000);

        Assert.Contains("\n" + expected + "\n", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATimeoutAlsoSaysHowToAskForLess()
    {
        CodeLookupService service = Service(new FakeCodeGraphCli(_ => new CodeGraphCliResult(-1, string.Empty, string.Empty, TimedOut: true)));
        const string repair = "fix: run: kyber-weave doctor --ensure . to repair the code index, then retry.";

        Assert.EndsWith(repair + " If it times out again, pass kind or a smaller limit.", await service.FindSymbolAsync("Writer", null, 20, 4_000), StringComparison.Ordinal);
        Assert.EndsWith(repair + " If it times out again, pass a smaller limit.", await service.CallersAsync("NS::Writer", "src/Writer.cs", 20, 4_000), StringComparison.Ordinal);
        Assert.EndsWith(repair, await service.ImpactAsync("Writer", "src/Writer.cs", 1, 4_000), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFileTooSlowToScanCostsOnlyItsOwnWrites()
    {
        const string query = """
            [
              { "node": { "kind": "property", "qualifiedName": "NS::Job::Value", "filePath": "src/Blob.cs", "startLine": 1 } },
              { "node": { "kind": "property", "qualifiedName": "NS::Job::Value", "filePath": "src/Job.cs", "startLine": 1 } }
            ]
            """;
        FakeFileSystem files = new FakeFileSystem()
            .WithFile("src/Blob.cs", new string('a', 1_000_000) + " Value = 1;\n")
            .WithFile("src/Job.cs", "job.Value = 2;\n");

        string response = await Service(FakeByCommand(query: query), files, ProcessRunner(string.Empty))
            .WritesAsync("Value", "Job", 4_000);

        Assert.Contains("src/Job.cs:1  job.Value = 2;", response, StringComparison.Ordinal);
        Assert.Contains("1 file(s) took too long to scan: src/Blob.cs; a write in one of them would be missed.", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CallersPastTheLimitAreCountedAndNotReportedAsUnlinked()
    {
        const string two = """
            {
              "definitions": [
                {
                  "definition": { "id": "w", "name": "Writer", "kind": "class", "qualifiedName": "NS::Writer", "filePath": "src/Writer.cs", "startLine": 3 },
                  "callers": [
                    { "id": "t", "name": "Checks", "kind": "method", "filePath": "tests/WriterTests.cs", "startLine": 4 },
                    { "id": "b", "name": "Build", "kind": "method", "filePath": "src/Factory.cs", "startLine": 8 }
                  ],
                  "edges": [
                    { "source": "t", "target": "w", "kind": "instantiates", "line": 5 },
                    { "source": "b", "target": "w", "kind": "instantiates", "line": 9 }
                  ]
                }
              ]
            }
            """;
        FakeProcessRunner runner = ProcessRunner(Mentions(
            ("src/Factory.cs", 9, "new Writer();"),
            ("tests/WriterTests.cs", 5, "new Writer();")));

        string response = await Service(Fake(callers: two), runner: runner).CallersAsync("Writer", null, 1, 4_000);

        Assert.Contains("method Build", response, StringComparison.Ordinal);
        Assert.DoesNotContain("method Checks", response, StringComparison.Ordinal);
        Assert.Contains("NS::Writer: 2 linked callers; at most 1 are listed above, 1 more past limit; raise limit.", response, StringComparison.Ordinal);
        Assert.Contains("no other source line names 'Writer'", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CallersKeepsTheTextSearchSummaryWhenTheBudgetCutsTheList()
    {
        FakeProcessRunner runner = ProcessRunner(Mentions(
            [.. Enumerable.Range(1, 60).Select(index =>
                (FormattableString.Invariant($"src/Registration{index}.cs"), index, "services.AddSingleton<IWriter, Writer>();"))]));

        string response = await Service(Fake(callers: NoCallers), runner: runner).CallersAsync("Writer", null, 100, 1_000);

        Assert.True(response.Length <= 1_000, $"response was {response.Length} characters");
        Assert.Contains(Searched + "60 more line(s) in 60 file(s) name 'Writer'", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImpactListsUsesTheIndexDidNotLinkAndLeavesOutTheLinkedOnes()
    {
        const string impact = """
            {
              "definitions": [
                {
                  "definition": { "id": "w", "name": "IWriter", "kind": "interface", "qualifiedName": "NS::IWriter", "filePath": "src/IWriter.cs", "startLine": 1 },
                  "affected": [ { "id": "c", "name": "Writer", "kind": "class", "filePath": "src/Writer.cs", "startLine": 3 } ],
                  "edges": [
                    { "source": "c", "target": "w", "kind": "implements", "line": 3 },
                    { "source": "c", "target": "x", "kind": "calls", "line": 9 },
                    { "source": "c", "target": "w", "kind": "contains" }
                  ]
                }
              ]
            }
            """;
        FakeProcessRunner runner = ProcessRunner(Mentions(
            ("src/IWriter.cs", 1, "public interface IWriter"),
            ("src/Writer.cs", 3, "public sealed class Writer : IWriter"),
            ("src/Writer.cs", 9, "Register<IWriter>();")));

        string response = await Service(FakeByCommand(impact: impact), runner: runner).ImpactAsync("IWriter", null, 2, 4_000);

        Assert.Contains("class Writer — src/Writer.cs:3", response, StringComparison.Ordinal);
        Assert.Contains("src/Writer.cs:9  Register<IWriter>();", response, StringComparison.Ordinal);
        Assert.Contains(Searched + "1 more line(s) in 1 file(s) name 'IWriter' and are not among the dependents above.", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CallersReadsLinkedLinesFromTheRecordedAnswer()
    {
        const string file = "src/KyberWeave.Application/Docs/Search/DocumentIndex.Explore.cs";
        FakeProcessRunner runner = ProcessRunner(Mentions(
            (file, 82, "ComputeTopicConfidence(hits);"),
            (file, 277, "ComputeTopicConfidence(hits);"),
            (file, 957, "private static double ComputeTopicConfidence(")));

        string response = await Service(Fake(callers: Fixture("callers.json")), runner: runner)
            .CallersAsync("ComputeTopicConfidence", null, 20, 4_000);

        Assert.EndsWith(Searched + "no other source line names 'ComputeTopicConfidence'.", response, StringComparison.Ordinal);
    }

    private const string BadEdges = """
        "edges": [
          7,
          { "target": "w", "line": 1 },
          { "source": 5, "target": "w", "line": 2 },
          { "source": "b", "target": "w", "line": 9999999999 },
          { "source": "b", "target": "w", "line": "4" },
          { "source": "b", "target": "w", "line": 9 }
        ]
        """;

    [Fact]
    public async Task ALinkThatCannotBeReadDoesNotFailEitherAnswer()
    {
        const string definition = """
            "definition": { "id": "w", "name": "Writer", "kind": "class", "qualifiedName": "NS::Writer", "filePath": "src/Writer.cs", "startLine": 3 }
            """;
        const string build = """{ "id": "b", "name": "Build", "kind": "method", "filePath": "src/Factory.cs", "startLine": 8 }""";
        CodeLookupService service = Service(
            FakeByCommand(
                callers: $$"""{ "definitions": [ { {{definition}}, "callers": [ {{build}} ], {{BadEdges}} } ] }""",
                impact: $$"""{ "definitions": [ { {{definition}}, "affected": [ {{build}} ], {{BadEdges}} } ] }"""),
            runner: ProcessRunner(Mentions(
                ("src/Factory.cs", 1, "new Writer();"),
                ("src/Factory.cs", 2, "new Writer();"),
                ("src/Factory.cs", 4, "new Writer();"),
                ("src/Factory.cs", 9, "new Writer();"))));

        foreach (string response in new[]
                 {
                     await service.CallersAsync("Writer", null, 20, 4_000),
                     await service.ImpactAsync("Writer", null, 2, 4_000),
                 })
        {
            Assert.Contains("method Build — src/Factory.cs:8", response, StringComparison.Ordinal);
            Assert.Contains("\nsrc/Factory.cs:1  new Writer();  (also lines 2, 4)\n", response, StringComparison.Ordinal);
            Assert.Contains(Searched + "3 more line(s)", response, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AnAnswerOverTheOutputLimitSaysHowThatToolCanAskForLess()
    {
        FakeCodeGraphCli cli = new(_ =>
            new CodeGraphCliResult(-1, string.Empty, "too much", TimedOut: false) { OutputLimitExceeded = true });

        CodeLookupService service = Service(cli);

        foreach ((string response, string fix) in new[]
                 {
                     (await service.FindSymbolAsync("Writer", null, 20, 4_000), "pass kind or a smaller limit"),
                     (await service.FindSymbolAsync("Writer", "class", 20, 4_000), "pass a smaller limit"),
                     (await service.CallersAsync("Writer", null, 20, 4_000), "pass file, a qualified name or a smaller limit"),
                     (await service.CallersAsync("NS::Writer", "src/Writer.cs", 20, 4_000), "pass a smaller limit"),
                     (await service.ReadSymbolAsync("Writer", null, 4_000), "pass file"),
                     (await service.ImpactAsync("Writer", null, 2, 4_000), "pass file or a smaller depth"),
                     (await service.ImpactAsync("Writer", "src/Writer.cs", 2, 4_000), "pass a smaller depth"),
                     (await service.TraceCallPathAsync(["Writer", "Build", "Run"], 4_000), "name fewer symbols"),
                 })
        {
            AssertToolFailure(response);
            Assert.Contains("larger answer than this tool reads", response, StringComparison.Ordinal);
            Assert.EndsWith($"fix: {fix}, or search the source for the name instead.", response, StringComparison.Ordinal);
        }

        // Nothing is left to narrow, so the advice must not send the caller round again.
        foreach (string response in new[]
                 {
                     await service.FindSymbolAsync("Writer", "class", 1, 4_000),
                     await service.CallersAsync("NS::Writer", "src/Writer.cs", 1, 4_000),
                     await service.ReadSymbolAsync("Writer", "src/Writer.cs", 4_000),
                     await service.ImpactAsync("Writer", "src/Writer.cs", 1, 4_000),
                     await service.TraceCallPathAsync(["Writer", "Build"], 4_000),
                     await service.WritesAsync("Value", null, 4_000),
                 })
        {
            Assert.EndsWith("\nfix: search the source for the name instead.", response, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(false, "src/Writer.cs")]
    [InlineData(true, null)]
    [InlineData(true, "src/Writer.cs")]
    public async Task CallersTooManyToReadAreAskedForAgainAtTheLimit(bool timedOut, string? file)
    {
        string limited = UnlinkedCallers.Replace("\"edges\"", "\"total\": 90000, \"edges\"", StringComparison.Ordinal);
        FakeCodeGraphCli cli = new(arguments => arguments.Contains("100000")
            ? new CodeGraphCliResult(-1, string.Empty, "too much", timedOut) { OutputLimitExceeded = !timedOut }
            : new CodeGraphCliResult(0, limited, string.Empty, TimedOut: false));
        FakeProcessRunner runner = ProcessRunner(Mentions(("src/Other.cs", 4, "new Writer();")));

        string response = await Service(cli, runner: runner).CallersAsync("Writer", file, 1, 4_000);

        string[] narrowed = file is null ? ["--", "Writer"] : ["-f", file, "--", "Writer"];
        Assert.Equal([["callers", "-j", "-l", "100000", .. narrowed], ["callers", "-j", "-l", "1", .. narrowed]], cli.Calls);
        Assert.Contains("method Build — src/Factory.cs:8", response, StringComparison.Ordinal);
        Assert.Contains(
            "NS::Writer: 90000 linked callers; at most 1 are listed above, 89999 more past limit; raise limit.",
            response,
            StringComparison.Ordinal);
        Assert.Contains("src/Other.cs:4  new Writer();", response, StringComparison.Ordinal);
        Assert.EndsWith(
            " codegraph could not list every caller, so lines of the callers left out can be included.",
            response,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATraceLookupOverTheOutputLimitDoesNotSuggestFewerSymbols()
    {
        FakeCodeGraphCli cli = new(arguments => arguments[0] == "explore"
            ? new CodeGraphCliResult(0, "no flow here", string.Empty, TimedOut: false)
            : new CodeGraphCliResult(-1, string.Empty, "too much", TimedOut: false) { OutputLimitExceeded = true });

        string response = await Service(cli).TraceCallPathAsync(["Writer", "Build"], 4_000);

        Assert.Equal("query", cli.Arguments[0]);
        AssertToolFailure(response);
        Assert.EndsWith("fix: search the source for the name instead.", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CallersCapsTheOtherLineNumbersInOneFileSoLaterFilesStillShow()
    {
        FakeProcessRunner runner = ProcessRunner(Mentions(
            [
                .. Enumerable.Range(1, 5_000).Select(line => ("src/Big.cs", line, "new Writer();")),
                ("src/Other.cs", 1, "new Writer();"),
            ]));

        string response = await Service(Fake(callers: NoCallers), runner: runner)
            .CallersAsync("Writer", null, 20, CodeLookupService.MaxCharBudget);

        Assert.Contains("src/Big.cs:", response, StringComparison.Ordinal);
        Assert.Contains("src/Other.cs:", response, StringComparison.Ordinal);
        Assert.Contains("and 4989 more)", response, StringComparison.Ordinal);
        Assert.DoesNotContain("\n… ", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CallersKeepsTheTrueHiddenCallerCountWhenABudgetIsSmall()
    {
        string callers = string.Join(',', Enumerable.Range(1, 30).Select(index => string.Create(
            CultureInfo.InvariantCulture,
            $$"""{ "name": "Build{{index}}", "kind": "method", "filePath": "src/Factory.cs", "startLine": {{index}} }""")));
        string json = $$"""
            { "symbol": "Writer", "ambiguous": false, "definitions": [ { "definition": { "name": "Writer", "kind": "class", "qualifiedName": "NS::Writer", "filePath": "src/Writer.cs", "startLine": 3 }, "callers": [ {{callers}} ], "total": 30, "truncated": false } ] }
            """;

        string response = await Service(Fake(callers: json), runner: ProcessRunner(string.Empty))
            .CallersAsync("Writer", null, 20, CodeLookupService.MinCharBudget);

        Assert.True(response.Length <= CodeLookupService.MinCharBudget, $"response was {response.Length} characters");
        Assert.Contains("30 linked callers", response, StringComparison.Ordinal);
        Assert.Contains("10 more past limit", response, StringComparison.Ordinal);
        Assert.EndsWith(Searched + "no other source line names 'Writer'.", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CallersDoesNotEmitACountLineWhenNoCallerIsPastTheLimit()
    {
        string response = await Service(Fake(callers: UnlinkedCallers), runner: ProcessRunner(string.Empty))
            .CallersAsync("Writer", null, 20, CodeLookupService.DefaultCharBudget);

        Assert.DoesNotContain("linked caller", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheTextSearchBoundsItsOutputAndSaysSoWhenItIsExceeded()
    {
        KyberWeave.Tests.Fakes.ScriptedProcessRunner runner = new();
        ProcessRunRequest? captured = null;
        runner.Script("git", request =>
        {
            captured = request;
            throw new OutputLimitExceededException("The process output exceeded the limit.");
        });

        string response = await Service(Fake(callers: NoCallers), runner: runner).CallersAsync("Writer", null, 20, 4_000);

        Assert.Equal(ProcessRunRequest.DefaultMaxOutputBytes, captured!.MaxOutputBytes);
        Assert.Contains("missing from this answer: git grep did not run to the end: The process output exceeded the limit.", response, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Writer", "src/Writer.cs")]
    [InlineData("NS.Writer", null)]
    [InlineData("NS::Writer", null)]
    public async Task TheTextSearchStillAnswersWhenTheOtherCallersCannotBeListed(string symbol, string? file)
    {
        int calls = 0;
        FakeCodeGraphCli cli = new(_ => ++calls == 1
            ? new CodeGraphCliResult(0, NoCallers, string.Empty, TimedOut: false)
            : new CodeGraphCliResult(0, string.Empty, string.Empty, TimedOut: true));

        string response = await Service(cli, runner: ProcessRunner(Mentions(("src/Services.cs", 12, "Add<Writer>();"))))
            .CallersAsync(symbol, file, 20, 4_000);

        Assert.Equal(2, calls);
        Assert.Equal(EveryWriterCaller, cli.Arguments);
        Assert.Contains("src/Services.cs:12  Add<Writer>();", response, StringComparison.Ordinal);
        Assert.EndsWith("so their lines can be included.", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADefinitionInAFileWithoutAnExtensionIsNotSearchedForInEveryFile()
    {
        FakeProcessRunner runner = ProcessRunner(string.Empty);

        string response = await Service(
                Fake(callers: NoCallers.Replace("src/Writer.cs", "bin/writer", StringComparison.Ordinal)),
                runner: runner)
            .CallersAsync("Writer", null, 20, 4_000);

        Assert.Empty(runner.Calls);
        Assert.Contains("were not searched: no file that defines 'Writer' has an extension", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALongNameAndALongSearchErrorStayInsideTheBudget()
    {
        string name = new('W', 2_000);
        FakeProcessRunner failing = new(new FakeClock())
        {
            Respond = _ => new ProcessRunResult(128, string.Empty, false) { StandardError = new string('e', 2_000) },
        };

        string found = await Service(Fake(callers: NoCallers), runner: ProcessRunner(Mentions(("src/A.cs", 1, name))))
            .CallersAsync(name, null, 20, 1_000);
        string failed = await Service(Fake(callers: NoCallers), runner: failing).CallersAsync(name, null, 20, 1_000);

        Assert.True(found.Length <= 1_000, $"response was {found.Length} characters");
        Assert.Contains("unused.", found, StringComparison.Ordinal);
        Assert.True(failed.Length <= 1_000, $"response was {failed.Length} characters");
        Assert.Contains("git grep exited with code 128", failed, StringComparison.Ordinal);
        Assert.EndsWith("e….", failed, StringComparison.Ordinal);
    }

    private static string LimitLine(string member) =>
        $"Text match over the files that reference '{member}'; same-named members of other types can appear: pass type to narrow.";

    private static string NarrowedLimitLine(string member) =>
        $"Text match over the files that reference '{member}', narrowed by receiver name and initialiser type: a write through a receiver named differently is missed.";

    private static (FakeCodeGraphCli Cli, FakeFileSystem Files, FakeProcessRunner Runner) JobWrites()
    {
        const string jobService =
            "using N;\n"
            + "public class JobService\n"
            + "{\n"
            + "    public void Start(Job job) => job.Status = JobStatus.Pending;\n"
            + "    public void Assign(Job job, JobStatus status) => job.Status = status;\n"
            + "    public void Complete(Job job) => job.Status = JobStatus.Completed;\n"
            + "    public bool IsPending(Job job) => job.Status == JobStatus.Pending;\n"
            + "}\n";
        const string assignmentService =
            "public class JobAssignmentService\n"
            + "{\n"
            + "    public void Assign(JobAssignment assignment, JobStatus status) => assignment.Status = status;\n"
            + "}\n";
        const string apiControllerBase =
            "return new ProblemDetails\n"
            + "{\n"
            + "    Status = StatusCodes.Status400BadRequest,\n"
            + "};\n";
        const string domainExceptionHandler =
            "return new ProblemDetails { Status = StatusCodes.Status500InternalServerError };\n";

        const string query = """
            [
              { "node": { "kind": "property", "qualifiedName": "HotshotLogistics.Domain.Entities::Job::Status", "filePath": "2-Application/HotshotLogistics.Application/Services/JobService.cs", "startLine": 20 } },
              { "node": { "kind": "property", "qualifiedName": "HotshotLogistics.Domain.Entities::JobAssignment::Status", "filePath": "2-Application/HotshotLogistics.Application/Services/JobAssignmentService.cs", "startLine": 20 } },
              { "node": { "kind": "property", "qualifiedName": "Microsoft.AspNetCore.Mvc::ProblemDetails::Status", "filePath": "2-Application/HotshotLogistics.Api/ApiControllerBase.cs", "startLine": 20 } }
            ]
            """;

        FakeCodeGraphCli cli = FakeByCommand(query: query, callers: "ℹ Symbol \"Status\" not found");
        FakeFileSystem files = new FakeFileSystem()
            .WithFile("2-Application/HotshotLogistics.Application/Services/JobService.cs", jobService)
            .WithFile("2-Application/HotshotLogistics.Application/Services/JobAssignmentService.cs", assignmentService)
            .WithFile("2-Application/HotshotLogistics.Api/ApiControllerBase.cs", apiControllerBase)
            .WithFile("2-Application/HotshotLogistics.Api/DomainExceptionHandler.cs", domainExceptionHandler);
        FakeProcessRunner runner = ProcessRunner(
            gitGrep:
            "2-Application/HotshotLogistics.Application/Services/JobService.cs\n"
            + "2-Application/HotshotLogistics.Application/Services/JobAssignmentService.cs\n"
            + "2-Application/HotshotLogistics.Api/ApiControllerBase.cs\n"
            + "2-Application/HotshotLogistics.Api/DomainExceptionHandler.cs\n");
        return (cli, files, runner);
    }

    private static void AssertToolFailure(string response)
    {
        Assert.StartsWith(Provenance, response, StringComparison.Ordinal);
        Assert.Contains("STATUS: TOOL_FAILURE", response, StringComparison.Ordinal);
        Assert.Contains("tool: codegraph", response, StringComparison.Ordinal);
        Assert.Contains("reason:", response, StringComparison.Ordinal);
        Assert.Contains("fix:", response, StringComparison.Ordinal);
    }

    private static CodeLookupService Service(
        ICodeGraphCli cli,
        IFileSystem? files = null,
        IProcessRunner? runner = null,
        IDocsQueryService? query = null) =>
        new(
            "/repo",
            query ?? new StubQuery(),
            cli,
            files ?? new FakeFileSystem(),
            runner ?? new FakeProcessRunner(new FakeClock()));

    private static FakeProcessRunner ProcessRunner(string gitGrep) =>
        new(new FakeClock())
        {
            Respond = argv => argv.Count > 3 && argv[0] == "git" && argv[1] == "-c" && argv[2] == "core.fsmonitor=false" && argv[3] == "grep"
                ? new ProcessRunResult(0, gitGrep, false)
                : new ProcessRunResult(1, string.Empty, false),
        };

    private static FakeCodeGraphCli Fake(
        string query = "",
        string callers = "",
        string node = "",
        int exitCode = 0,
        bool timedOut = false,
        string error = "") =>
        new(_ => new CodeGraphCliResult(exitCode, query + callers + node, error, timedOut));

    private static FakeCodeGraphCli FakeByCommand(
        string query = "",
        string callers = "",
        string impact = "",
        string explore = "",
        string node = "") =>
        new(arguments => arguments.Count == 0
            ? new CodeGraphCliResult(1, string.Empty, "no arguments", TimedOut: false)
            : arguments[0] switch
            {
                "query" => new CodeGraphCliResult(0, query, string.Empty, TimedOut: false),
                "callers" => new CodeGraphCliResult(0, callers, string.Empty, TimedOut: false),
                "impact" => new CodeGraphCliResult(0, impact, string.Empty, TimedOut: false),
                "explore" => new CodeGraphCliResult(0, explore, string.Empty, TimedOut: false),
                "node" => new CodeGraphCliResult(0, node, string.Empty, TimedOut: false),
                _ => new CodeGraphCliResult(127, string.Empty, "command not found", TimedOut: false),
            });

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

    private sealed class StubQuery(string? citing = null, string provenance = Provenance) : IDocsQueryService
    {
        public Task<string> ProvenanceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(provenance);

        public Task<string> ExploreAsync(string query, string? cursor, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> ForSymbolAsync(string symbol, CancellationToken cancellationToken = default) =>
            Task.FromResult(citing ?? $"No document declares '{symbol}' in its code-refs frontmatter. It may be undocumented, or documented only in prose.");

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

    private sealed class FakeCodeGraphCli(Func<IReadOnlyList<string>, CodeGraphCliResult> respond) : ICodeGraphCli
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public IReadOnlyList<string> Arguments => Calls.Count == 0 ? [] : Calls[^1];

        public Task<CodeGraphCliResult> RunAsync(
            string projectRoot,
            IReadOnlyList<string> arguments,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(arguments);
            return Task.FromResult(respond(arguments));
        }
    }
}
