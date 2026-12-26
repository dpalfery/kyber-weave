using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.Docs.Analysis;
using KyberWeave.Core.Docs.Analysis.Candidates;
using KyberWeave.Core.Docs.Analysis.Claims;
using KyberWeave.Core.Docs.Analysis.Glossary;
using KyberWeave.Core.Docs.Analysis.Model;
using KyberWeave.Core.Docs.Model;
using KyberWeave.Core.Docs.Search;
using KyberWeave.Mcp;
using KyberWeave.Tests;
using KyberWeave.Tests.Fakes;
using ModelContextProtocol.Server;
using Xunit;

namespace KyberWeave.Mcp.Tests;

/// <summary>
/// T14 RED — MCP analysis tools are capped, stable, conversational reads over the
/// repository's current configured corpus and never expose a write capability.
/// </summary>
public sealed class McpAnalysisToolsTests
{
    private readonly MemoryDocsHost _host = new();

    [Fact]
    public async Task AnalysisCandidatesKindFilterAndCursorPageStableOrderedCandidates()
    {
        StubAnalysisReader reader = new StubAnalysisReader(
            Result(
                Candidate("candidate-c", AnalysisRuleKind.Conflict),
                Candidate("candidate-b", AnalysisRuleKind.Duplicate),
                Candidate("candidate-a", AnalysisRuleKind.Duplicate)));
        DocsTools tools = Tools(reader);

        string first = await tools.AnalysisCandidatesAsync(
            kind: "duplicate",
            cursor: null,
            limit: 1,
            charBudget: 4_000);
        string second = await tools.AnalysisCandidatesAsync(
            kind: "duplicate",
            cursor: "candidate-a",
            limit: 1,
            charBudget: 4_000);

        Assert.Contains("candidate: candidate-a", first, StringComparison.Ordinal);
        Assert.Contains("next cursor: candidate-a", first, StringComparison.Ordinal);
        Assert.DoesNotContain("candidate-b", first, StringComparison.Ordinal);
        Assert.DoesNotContain("candidate-c", first, StringComparison.Ordinal);
        Assert.Contains("candidate: candidate-b", second, StringComparison.Ordinal);
        Assert.DoesNotContain("candidate-a", second, StringComparison.Ordinal);
        Assert.DoesNotContain("candidate-c", second, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnalysisCandidatesExcessiveLimitAndBudgetEnforcesHardConversationalCaps()
    {
        AnalysisCandidate[] candidates = Enumerable.Range(0, 40)
            .Select(index => Candidate($"candidate-{index:D2}", AnalysisRuleKind.Duplicate))
            .ToArray();
        DocsTools tools = Tools(new StubAnalysisReader(Result(candidates)));

        string response = await tools.AnalysisCandidatesAsync(
            kind: null,
            cursor: null,
            limit: int.MaxValue,
            charBudget: int.MaxValue);

        Assert.True(response.Length <= 12_000, $"MCP response contained {response.Length} characters.");
        Assert.InRange(Occurrences(response, "candidate: "), 1, 20);
        Assert.Contains("next cursor:", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnalysisCandidatesSmallBudgetKeepsMetricsAndLineEvidenceInsideBudget()
    {
        AnalysisCandidate candidate = Candidate(
            "candidate-budget",
            AnalysisRuleKind.Terminology,
            term: "loop",
            claimText: new string('x', 2_000));
        DocsTools tools = Tools(new StubAnalysisReader(Result(candidate)));

        string response = await tools.AnalysisCandidatesAsync(
            kind: "terminology",
            cursor: null,
            limit: 20,
            charBudget: 600);

        Assert.True(response.Length <= 600, $"MCP response contained {response.Length} characters.");
        Assert.Contains("metrics:", response, StringComparison.Ordinal);
        Assert.Contains("extracted claims: 2", response, StringComparison.Ordinal);
        Assert.Contains("candidate: candidate-budget", response, StringComparison.Ordinal);
        Assert.Contains("docs/left.md:10-10", response, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('x', 1_000), response, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("99")]
    [InlineData("duplicate, conflict")]
    public async Task AnalysisCandidatesNumericOrCompositeKindReturnsUnknownKind(string kind)
    {
        DocsTools tools = Tools(new StubAnalysisReader(Result(Candidate("candidate-a", AnalysisRuleKind.Duplicate))));

        string response = await tools.AnalysisCandidatesAsync(kind: kind, cursor: null, limit: 20, charBudget: 4_000);

        Assert.Contains($"Unknown documentation-analysis kind '{kind}'", response, StringComparison.Ordinal);
        Assert.DoesNotContain("No 99 candidates", response, StringComparison.Ordinal);
        Assert.DoesNotContain("candidate-a", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GlossaryKnownAndUnknownTermsReturnConversationalReadOnlyResults()
    {
        StubAnalysisReader reader = new StubAnalysisReader(
            Result(),
            new Dictionary<string, GlossaryLookupResult>(StringComparer.OrdinalIgnoreCase)
            {
                ["loop"] = new GlossaryLookupResult(
                    "loop",
                    [new GlossarySense(
                        "loop-gameplay",
                        GlossarySenseStatus.Approved,
                        "The gameplay update cycle.",
                        ["component:Gameplay"],
                        ["gameplay loop"],
                        ["claim-gameplay"])])
            });
        DocsTools tools = Tools(reader);

        string known = await tools.GlossaryAsync("LOOP");
        string unknown = await tools.GlossaryAsync("missing-term");

        Assert.Contains("loop-gameplay", known, StringComparison.Ordinal);
        Assert.Contains("approved", known, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("The gameplay update cycle.", known, StringComparison.Ordinal);
        Assert.Contains("component:Gameplay", known, StringComparison.Ordinal);
        Assert.Contains("gameplay loop", known, StringComparison.Ordinal);
        Assert.Contains("No glossary senses", unknown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("error", unknown, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GlossaryTermWithNewlinesDoesNotInjectResponseLines()
    {
        StubAnalysisReader reader = new StubAnalysisReader(
            Result(),
            new Dictionary<string, GlossaryLookupResult>(StringComparer.OrdinalIgnoreCase)
            {
                ["loop"] = new GlossaryLookupResult(
                    "loop\nstatus: injected",
                    [new GlossarySense(
                        "loop-gameplay",
                        GlossarySenseStatus.Approved,
                        "The gameplay update cycle.",
                        ["component:Gameplay"],
                        ["gameplay loop"])])
            });
        DocsTools tools = Tools(reader);

        string response = await tools.GlossaryAsync("loop");

        Assert.Contains("glossary sense for 'loop status: injected'", response, StringComparison.Ordinal);
        Assert.DoesNotContain("\nstatus: injected", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnalysisCandidatesTermWithNewlinesDoesNotInjectResponseLines()
    {
        DocsTools tools = Tools(new StubAnalysisReader(Result(
            Candidate("candidate-a", AnalysisRuleKind.Terminology, term: "loop\ncandidate: forged"))));

        string response = await tools.AnalysisCandidatesAsync(kind: "terminology", cursor: null, limit: 20, charBudget: 4_000);

        Assert.Contains("term: loop candidate: forged", response, StringComparison.Ordinal);
        Assert.DoesNotContain("\ncandidate: forged", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GlossaryLongUnknownTermEnforcesHardConversationalCap()
    {
        DocsTools tools = Tools(new StubAnalysisReader(Result()));
        string term = new string('x', 20_000);

        string response = await tools.GlossaryAsync(term);

        Assert.True(response.Length <= 12_000, $"MCP response contained {response.Length} characters.");
        Assert.Contains("No glossary senses", response, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void McpAnalysisToolsExposeOnlyThePinnedReadParameters()
    {
        MethodInfo? candidates = typeof(DocsTools).GetMethod(nameof(DocsTools.AnalysisCandidatesAsync));
        MethodInfo? glossary = typeof(DocsTools).GetMethod(nameof(DocsTools.GlossaryAsync));

        Assert.NotNull(candidates);
        Assert.Equal(typeof(Task<string>), candidates.ReturnType);
        Assert.Equal(
            ["kind", "cursor", "limit", "charBudget", "projectPath", "cancellationToken"],
            candidates.GetParameters().Select(parameter => parameter.Name));
        Assert.Equal(20, candidates.GetParameters()[2].DefaultValue);
        Assert.Equal(12_000, candidates.GetParameters()[3].DefaultValue);
        Assert.Equal("docs_find_duplicates_conflicts_ambiguous_terms", McpToolName(candidates));

        Assert.NotNull(glossary);
        Assert.Equal(typeof(Task<string>), glossary.ReturnType);
        Assert.Equal(["term", "projectPath", "cancellationToken"], glossary.GetParameters().Select(parameter => parameter.Name));
        Assert.Equal("docs_look_up_glossary_term_definition", McpToolName(glossary));
        // code_find_writes_to_member reads the tree to report assignments; its name is the only
        // reason it contains "Write", and it is a read-only lookup rather than an analysis write path.
        Assert.DoesNotContain(
            typeof(DocsTools).GetMethods(
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public),
            method => ToolName(method) != "code_find_writes_to_member"
                && (method.Name.Contains("Write", StringComparison.OrdinalIgnoreCase)
                    || method.GetParameters().Any(parameter =>
                        parameter.Name?.Contains("write", StringComparison.OrdinalIgnoreCase) == true)));
    }

    [Fact]
    public async Task RepositoryAnalysisReaderUsesConfiguredRootAndDoesNotCreateUnsafeCacheState()
    {
        Write(".kyber-weave/kyber-weave.yml", """
            ontology:
              docs-root: [knowledge]
            docs-analysis:
              statuses: [current]
              glossary-path: knowledge/terms.md
            """);
        Write("knowledge/first.md", Document("reference/first", "current"));
        Write("knowledge/second.md", Document("reference/second", "current"));
        Write("knowledge/draft.md", Document("reference/draft", "draft"));
        Write("knowledge/terms.md", GlossaryMarkdown());
        RepositoryDocsAnalysisReader reader = DocsToolsComposition.AnalysisReader(_host.Services(), _host.Repo);

        DocumentationAnalysisResult analysis = await reader.AnalyzeAsync();
        GlossaryLookupResult glossary = reader.LookupGlossary("loop");

        Assert.Equal(2, analysis.Metrics.ExtractedClaims);
        Assert.Single(analysis.Candidates, candidate => candidate.IsExact);
        Assert.Equal("loop", glossary.Term);
        Assert.Single(glossary.Senses);
        Assert.False(_host.Files.DirectoryExists(Path.Combine(_host.Repo, ".kyber-weave", "cache")));
    }

    [Fact]
    public async Task RepositoryAnalysisReaderUnavailableCodeGraphReportsOneDegradedWarning()
    {
        Write(".kyber-weave/kyber-weave.yml", """
            ontology:
              docs-root: [knowledge]
            docs-analysis:
              statuses: [current]
            """);
        Write("knowledge/first.md", Document("reference/first", "current"));
        RepositoryDocsAnalysisReader reader = DocsToolsComposition.AnalysisReader(_host.Services(), _host.Repo);

        DocumentationAnalysisResult analysis = await reader.AnalyzeAsync();

        Diagnostic warning = Assert.Single(analysis.Diagnostics.Items, finding =>
            finding.Code == DocumentationAnalyzer.CodeGraphUnavailableRuleCode);
        Assert.Equal(Severity.Warning, warning.Severity);
        Assert.Contains("bounded lexical search", warning.Hint, StringComparison.Ordinal);
    }

    private DocsTools Tools(IDocsAnalysisReader reader)
    {
        DocumentIndexHost host = new DocumentIndexHost(
            _host.Repo,
            () => FakeCodeGraphResolver.WithSymbols(),
            () => new DocumentSet { Documents = [] },
            _host.Store,
            _host.Paths,
            _host.Environment,
            "docs");
        return DocsToolsComposition.Create(host, reader);
    }

    private static DocumentationAnalysisResult Result(params AnalysisCandidate[] candidates) =>
        new(
            candidates,
            new DiagnosticReport(),
            new AnalysisMetrics(
                ExtractedClaims: 2,
                GraphComparisons: 3,
                LexicalComparisons: 4,
                EmbeddingComparisons: 0,
                GraphCandidates: 1,
                LexicalCandidates: 2,
                EmbeddingCandidates: 0,
                Truncated: false));

    private static AnalysisCandidate Candidate(
        string id,
        AnalysisRuleKind kind,
        string? term = null,
        string claimText = "The runtime retains reviewed documentation evidence for later analysis.") =>
        new(
            id,
            kind,
            [
                Claim("left", "docs/left.md", 10, claimText),
                Claim("right", "docs/right.md", 20, claimText + " Additional context.")
            ],
            new CandidateScore(0.75, 0.88, 1),
            Term: term,
            Sources: [CandidateSourceKind.Graph, CandidateSourceKind.Lexical]);

    private static Claim Claim(string id, string path, int line, string text) => new(
        ClaimKind.Paragraph,
        text,
        "Behavior\n" + text,
        "content-" + id,
        "context-" + id,
        "reference/" + id,
        "Runtime",
        "Behavior",
        path,
        line,
        line,
        IgnoreRule.None);

    private static string ToolName(MethodInfo? method) =>
        method?.GetCustomAttribute<McpServerToolAttribute>()?.Name ?? string.Empty;

    private static string McpToolName(MethodInfo method) =>
        method.CustomAttributes
            .Single(attribute => attribute.AttributeType.Name == "McpServerToolAttribute")
            .NamedArguments
            .Single(argument => argument.MemberName == "Name")
            .TypedValue.Value?.ToString() ?? string.Empty;

    private static int Occurrences(string text, string value)
    {
        int count = 0;
        int start = 0;
        while ((start = text.IndexOf(value, start, StringComparison.Ordinal)) >= 0)
        {
            count++;
            start += value.Length;
        }
        return count;
    }

    private void Write(string relativePath, string content)
    {
        _host.WriteInRepo(relativePath, content);
    }

    private static string Document(string id, string status) => $$"""
        ---
        id: {{id}}
        title: {{id}}
        doc-type: reference
        status: {{status}}
        owner: Maintainers
        last-reviewed: 2026-08-12
        ---

        # Reference

        ## Behavior

        The runtime retains reviewed documentation evidence for later analysis.
        """;

    private static string GlossaryMarkdown() => """
        ---
        id: reference/glossary
        title: Glossary
        doc-type: reference
        status: needs-review
        owner: Maintainers
        last-reviewed: 2026-08-12
        ---

        # Glossary

        ## loop

        | Sense ID | Status | Definition | Scope | Aliases |
        |---|---|---|---|---|
        | loop-proposed | proposed |  | component:Gameplay | gameplay loop |
        """;

    private sealed class StubAnalysisReader(
        DocumentationAnalysisResult result,
        IReadOnlyDictionary<string, GlossaryLookupResult>? glossary = null) : IDocsAnalysisReader
    {
        public Task<DocumentationAnalysisResult> AnalyzeAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(result);

        // slopwatch-ignore: SW002 CA1308 suppressed because the fake lowercases glossary terms, mirroring the production normalization under test
        [SuppressMessage(
            "Globalization",
            "CA1308:Normalize strings to uppercase",
            Justification = "Glossary terms are matched and returned case-insensitively in "
                + "lowercase; this fake mirrors the production normalization it stands in for.")]
        public GlossaryLookupResult LookupGlossary(string term) =>
            glossary?.GetValueOrDefault(term)
            ?? new GlossaryLookupResult(term.Trim().ToLowerInvariant(), []);
    }
}
