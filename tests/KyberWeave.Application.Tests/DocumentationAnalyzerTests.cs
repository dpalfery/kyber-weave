using System.Collections.ObjectModel;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.Docs.Analysis;
using KyberWeave.Core.Docs.Analysis.Candidates;
using KyberWeave.Core.Docs.Analysis.Claims;
using KyberWeave.Core.Docs.Analysis.Embeddings;
using KyberWeave.Core.Docs.Analysis.Model;
using KyberWeave.Core.Docs.Analysis.Persistence;
using KyberWeave.Core.Docs.Graph;
using KyberWeave.Core.Docs.Model;
using KyberWeave.Core.Review;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// Defines the analysis engine contract independently of its CLI, MCP, persistence, and
/// embedding adapters. These tests intentionally use in-memory ports so candidate
/// generation and classification remain cheap and deterministic.
/// </summary>
public sealed class DocumentationAnalyzerTests
{
    [Fact]
    public async Task AnalyzeFiltersConfiguredStatusesAndGlossaryBeforeExtractingClaims()
    {
        DocumentSet documents = Set(
            Document("current", "docs/current.md", Status.Current, "Shared claim with enough useful words."),
            Document("draft", "docs/draft.md", Status.Draft, "Shared claim with enough useful words."),
            Document("glossary", "docs/glossary.md", Status.Current, "Shared claim with enough useful words."));
        DocsAnalysisConfig config = Config(statuses: ["current"], glossaryPath: "docs/glossary.md");

        DocumentationAnalysisResult result = await Analyzer().AnalyzeAsync(documents, Graph(documents), config);

        Assert.Equal(1, result.Metrics.ExtractedClaims);
        Assert.Empty(result.Candidates);
    }

    [Fact]
    public async Task AnalyzeDefaultResolvedGlossaryPathWithNoncanonicalIdentityExcludesGlossary()
    {
        DocumentSet documents = Set(
            Document("current", "docs/current.md", Status.Current, "One current claim with enough useful words."),
            Document("custom-terms", "docs/glossary.md", Status.Current, "Glossary prose must never become an analysis claim."));
        DocsAnalysisConfig config = KyberWeaveConfigAssembler.FromYaml("""
            ontology:
              docs-root: docs
            """).DocsAnalysis;

        DocumentationAnalysisResult result = await Analyzer().AnalyzeAsync(documents, Graph(documents), config);

        Assert.Equal(1, result.Metrics.ExtractedClaims);
    }

    [Fact]
    public async Task AnalyzeExactDuplicateClaimsAcrossUnrelatedDocumentsReturnsOneGlobalCluster()
    {
        DocumentSet documents = Set(
            Document("first", "docs/first.md", Status.Current, "The processor must retain every approved verdict."),
            Document("second", "docs/second.md", Status.Current, "THE processor must retain every approved verdict!"),
            Document("third", "docs/third.md", Status.Current, "The processor must retain every approved verdict."));

        DocumentationAnalysisResult result = await Analyzer().AnalyzeAsync(documents, Graph(documents), Config(mode: DocsAnalysisSearchMode.Graph));

        AnalysisCandidate candidate = Assert.Single(result.Candidates);
        Assert.Equal(AnalysisRuleKind.Duplicate, candidate.Kind);
        Assert.True(candidate.IsExact);
        Assert.Equal(3, candidate.Claims.Count);
        Diagnostic finding = Assert.Single(result.Diagnostics.Items, item => item.Code == DocumentationAnalyzer.DuplicateRuleCode);
        Assert.Equal(Severity.Warning, finding.Severity);
        Assert.Equal(2, finding.RelatedLocations.Count);
    }

    [Fact]
    public void GraphCandidateSourceRelatedDocumentsReturnsGraphWeightedLexicalEvidence()
    {
        DocumentSet documents = Set(
            Document("left", "docs/left.md", Status.Current, "The runner records model token usage for automation.", component: "Runtime"),
            Document("right", "docs/right.md", Status.Current, "Automation runners record model token consumption.", component: "Runtime"));
        IReadOnlyList<Claim> claims = Extract(documents);
        ClaimCandidateSourceRequest request = new ClaimCandidateSourceRequest(claims, Graph(documents), Config().Search);

        ClaimCandidateSourceResult result = new GraphClaimCandidateSource().FindCandidates(request);

        ClaimPairCandidate pair = Assert.Single(result.Pairs);
        Assert.Equal(CandidateSourceKind.Graph, pair.Source);
        Assert.Equal(1, pair.Score.Graph);
        Assert.True(pair.Score.Lexical >= Config().Search.LexicalCandidateThreshold);
        Assert.Equal(1, result.ComparisonCount);
    }

    [Fact]
    public void SparseLexicalCandidateSourceHybridSearchIsTopKBoundedWithoutAllPairs()
    {
        DocumentSet documents = Set(Enumerable.Range(0, 100)
            .Select(index => Document(
                $"doc-{index}",
                $"docs/doc-{index}.md",
                Status.Current,
                $"Shared retrieval term group {index % 10} has unique value {index}."))
            .ToArray());
        IReadOnlyList<Claim> claims = Extract(documents);
        DocsAnalysisConfig config = Config(maxNeighbors: 2, lexicalCandidateThreshold: 0.10);
        ClaimCandidateSourceRequest request = new ClaimCandidateSourceRequest(claims, Graph(documents), config.Search);

        ClaimCandidateSourceResult result = new SparseLexicalCandidateSource().FindCandidates(request);

        Assert.True(result.ComparisonCount < claims.Count * (claims.Count - 1) / 2);
        Assert.True(result.Pairs.Count <= claims.Count * config.Search.MaxNeighborsPerClaim);
        Assert.All(result.Pairs, pair => Assert.Equal(CandidateSourceKind.Lexical, pair.Source));
    }

    [Theory]
    [InlineData(DocsAnalysisSearchMode.Graph, 1, 0)]
    [InlineData(DocsAnalysisSearchMode.Hybrid, 1, 1)]
    [InlineData(DocsAnalysisSearchMode.HighRecall, 1, 1)]
    public async Task AnalyzeSearchModeSelectsGraphAndLexicalCandidateSources(
        DocsAnalysisSearchMode mode,
        int expectedGraphCalls,
        int expectedLexicalCalls)
    {
        DocumentSet documents = Set(
            Document("left", "docs/left.md", Status.Current, "The runtime wrapper measures elapsed execution time."),
            Document("right", "docs/right.md", Status.Current, "The execution wrapper measures elapsed runtime."));
        RecordingCandidateSource graph = new RecordingCandidateSource(CandidateSourceKind.Graph);
        RecordingCandidateSource lexical = new RecordingCandidateSource(CandidateSourceKind.Lexical);

        await Analyzer([graph, lexical]).AnalyzeAsync(documents, Graph(documents), Config(mode: mode));

        Assert.Equal(expectedGraphCalls, graph.CallCount);
        Assert.Equal(expectedLexicalCalls, lexical.CallCount);
        Assert.All(graph.RequestedModes, requested => Assert.Equal(mode, requested));
        Assert.All(lexical.RequestedModes, requested => Assert.Equal(mode, requested));
    }

    [Theory]
    [InlineData("The runner must emit a token report.", "The runner must not emit a token report.")]
    [InlineData("The runner must emit a token report.", "The runner may emit a token report.")]
    [InlineData("Use protocol version 1 for every request.", "Use protocol version 2 for every request.")]
    [InlineData("Send requests to /api/v1/report.", "Send requests to /api/v2/report.")]
    [InlineData("Run `dotnet test` before review.", "Run `npm test` before review.")]
    [InlineData("Set `ExecutionMode.Local` for analysis.", "Set `ExecutionMode.Remote` for analysis.")]
    public async Task AnalyzeGraphRelatedClaimsWithConflictSignalsReturnsPendingConflict(
        string leftText,
        string rightText)
    {
        DocumentSet documents = Set(
            Document("left", "docs/left.md", Status.Current, leftText, component: "Runtime"),
            Document("right", "docs/right.md", Status.Current, rightText, component: "Runtime"));
        FirstPairCandidateSource source = new FirstPairCandidateSource(CandidateSourceKind.Graph, lexical: 0.60, graph: 1);

        DocumentationAnalysisResult result = await Analyzer([source]).AnalyzeAsync(documents, Graph(documents), Config());

        AnalysisCandidate conflict = Assert.Single(result.Candidates, candidate => candidate.Kind == AnalysisRuleKind.Conflict);
        Assert.False(conflict.IsExact);
        Diagnostic finding = Assert.Single(result.Diagnostics.Items, item => item.Code == DocumentationAnalyzer.ConflictRuleCode);
        Assert.Equal(Severity.Info, finding.Severity);
    }

    [Fact]
    public async Task AnalyzeFencedCodeClaimsWithDifferentCommandsReturnsPendingConflict()
    {
        DocumentSet documents = Set(
            Document("left", "docs/left.md", Status.Current, "```sh\ndotnet test\n```", component: "Runtime"),
            Document("right", "docs/right.md", Status.Current, "```sh\nnpm test\n```", component: "Runtime"));
        FirstPairCandidateSource source = new FirstPairCandidateSource(CandidateSourceKind.Graph, lexical: 0.50, graph: 1);

        DocumentationAnalysisResult result = await Analyzer([source]).AnalyzeAsync(documents, Graph(documents), Config(minClaimTokens: 1));

        AnalysisCandidate conflict = Assert.Single(result.Candidates, candidate => candidate.Kind == AnalysisRuleKind.Conflict);
        Assert.All(conflict.Claims, claim => Assert.Equal(ClaimKind.CodeBlock, claim.Kind));
    }

    [Fact]
    public async Task AnalyzeInformativeTermInDivergentDocumentContextsReturnsTerminologyCandidate()
    {
        DocumentSet documents = Set(
            Document(
                "gameplay-loop",
                "docs/gameplay.md",
                Status.Current,
                "The gameplay loop wraps the live-test executable and measures runtime.",
                component: "Gameplay",
                section: "Live testing"),
            Document(
                "codex-loop",
                "docs/codex.md",
                Status.Current,
                "The Codex loop repeatedly churns autonomous tasks and consumes model tokens.",
                component: "Automation",
                section: "Agent execution"));
        FirstPairCandidateSource source = new FirstPairCandidateSource(CandidateSourceKind.Lexical, lexical: 0.20, graph: 0);

        DocumentationAnalysisResult result = await Analyzer([source]).AnalyzeAsync(documents, Graph(documents), Config());

        AnalysisCandidate terminology = Assert.Single(result.Candidates, candidate => candidate.Kind == AnalysisRuleKind.Terminology);
        Assert.Equal("loop", terminology.Term);
        Assert.Equal(2, terminology.Claims.Count);
        Assert.Contains(
            result.Diagnostics.Items,
            item => item is { Code: DocumentationAnalyzer.TerminologyRuleCode, Severity: Severity.Warning });
    }

    [Fact]
    public async Task AnalyzeHighConfidenceDuplicateVerdictPromotesNearDuplicateToWarning()
    {
        DocumentSet documents = NearDuplicateDocuments();
        FirstPairCandidateSource source = new FirstPairCandidateSource(CandidateSourceKind.Graph, lexical: 0.95, graph: 1);
        DocumentationAnalysisResult pending = await Analyzer([source]).AnalyzeAsync(documents, Graph(documents), Config());
        AnalysisCandidate candidate = Assert.Single(pending.Candidates, item => item.Kind == AnalysisRuleKind.Duplicate);
        StubPersistence persistence = new StubPersistence(new AnalysisVerdict(
            candidate.Id,
            AnalysisVerdictLabel.Duplicate,
            0.90,
            "Both claims impose the same requirement."));

        DocumentationAnalysisResult reviewed = await Analyzer([source], persistence).AnalyzeAsync(documents, Graph(documents), Config());

        Diagnostic finding = Assert.Single(reviewed.Diagnostics.Items, item => item.Code == DocumentationAnalyzer.DuplicateRuleCode);
        Assert.Equal(Severity.Warning, finding.Severity);
    }

    [Fact]
    public async Task AnalyzeHighConfidenceConflictVerdictPromotesConflictToError()
    {
        DocumentSet documents = Set(
            Document("left", "docs/left.md", Status.Current, "The runner must emit token usage.", component: "Runtime"),
            Document("right", "docs/right.md", Status.Current, "The runner must not emit token usage.", component: "Runtime"));
        FirstPairCandidateSource source = new FirstPairCandidateSource(CandidateSourceKind.Graph, lexical: 0.70, graph: 1);
        DocumentationAnalysisResult pending = await Analyzer([source]).AnalyzeAsync(documents, Graph(documents), Config());
        AnalysisCandidate candidate = Assert.Single(pending.Candidates, item => item.Kind == AnalysisRuleKind.Conflict);
        StubPersistence persistence = new StubPersistence(new AnalysisVerdict(
            candidate.Id,
            AnalysisVerdictLabel.Conflict,
            0.90,
            "The obligations cannot both hold in the same runtime scope."));

        DocumentationAnalysisResult reviewed = await Analyzer([source], persistence).AnalyzeAsync(documents, Graph(documents), Config());

        Diagnostic finding = Assert.Single(reviewed.Diagnostics.Items, item => item.Code == DocumentationAnalyzer.ConflictRuleCode);
        Assert.Equal(Severity.Error, finding.Severity);
    }

    [Theory]
    [InlineData(AnalysisVerdictLabel.Benign, 0.90, 0)]
    [InlineData(AnalysisVerdictLabel.Benign, 0.79, 1)]
    [InlineData(AnalysisVerdictLabel.Uncertain, 0.95, 1)]
    public async Task AnalyzeVerdictLabelAndConfidenceControlCandidateSuppression(
        AnalysisVerdictLabel label,
        double confidence,
        int expectedCandidates)
    {
        DocumentSet documents = NearDuplicateDocuments();
        FirstPairCandidateSource source = new FirstPairCandidateSource(CandidateSourceKind.Graph, lexical: 0.95, graph: 1);
        DocumentationAnalysisResult pending = await Analyzer([source]).AnalyzeAsync(documents, Graph(documents), Config());
        AnalysisCandidate candidate = Assert.Single(pending.Candidates, item => item.Kind == AnalysisRuleKind.Duplicate);
        StubPersistence persistence = new StubPersistence(new AnalysisVerdict(
            candidate.Id,
            label,
            confidence,
            "Review disposition."));

        DocumentationAnalysisResult reviewed = await Analyzer([source], persistence).AnalyzeAsync(documents, Graph(documents), Config());

        Assert.Equal(expectedCandidates, reviewed.Candidates.Count);
    }

    [Fact]
    public async Task AnalyzeApprovedScopedGlossarySensesCoverEveryOccurrenceSuppressesTerminologyWarning()
    {
        DocumentSet documents = Set(
            Document("gameplay", "docs/gameplay.md", Status.Current, "The gameplay loop measures live-test runtime.", component: "Gameplay"),
            Document("automation", "docs/automation.md", Status.Current, "The Codex loop consumes model tokens.", component: "Automation"));
        FirstPairCandidateSource source = new FirstPairCandidateSource(CandidateSourceKind.Lexical, lexical: 0.10, graph: 0);
        AnalysisGlossary glossary = new AnalysisGlossary(
        [
            new ApprovedGlossarySense(
                "loop-gameplay",
                "loop",
                "The gameplay live-test wrapper.",
                ["component:Gameplay"],
                ["gameplay loop"]),
            new ApprovedGlossarySense(
                "loop-codex",
                "loop",
                "The autonomous Codex churn cycle.",
                ["component:Automation"],
                ["Codex loop"])
        ]);

        DocumentationAnalysisResult result = await Analyzer([source]).AnalyzeAsync(documents, Graph(documents), Config(), glossary);

        Assert.DoesNotContain(result.Candidates, candidate => candidate.Kind == AnalysisRuleKind.Terminology);
        Assert.DoesNotContain(result.Diagnostics.Items, item => item.Code == DocumentationAnalyzer.TerminologyRuleCode);
    }

    [Fact]
    public async Task AnalyzeApprovedComponentScopeIgnoresCaseSuppressesTerminologyWarning()
    {
        DocumentSet documents = Set(
            Document("gameplay", "docs/gameplay.md", Status.Current, "The gameplay loop measures live-test runtime.", component: "Gameplay"),
            Document("live-test", "docs/live-test.md", Status.Current, "The loop records live-test runtime samples.", component: "Gameplay"));
        FirstPairCandidateSource source = new FirstPairCandidateSource(CandidateSourceKind.Lexical, lexical: 0.10, graph: 0);
        AnalysisGlossary glossary = new AnalysisGlossary(
        [
            new ApprovedGlossarySense(
                "loop-gameplay",
                "loop",
                "The gameplay live-test wrapper.",
                ["component:gameplay"],
                ["gameplay loop"])
        ]);

        DocumentationAnalysisResult result = await Analyzer([source]).AnalyzeAsync(documents, Graph(documents), Config(), glossary);

        Assert.DoesNotContain(
            result.Candidates,
            candidate => candidate.Kind == AnalysisRuleKind.Terminology
                && StringComparer.OrdinalIgnoreCase.Equals(candidate.Term, "loop"));
    }

    [Fact]
    public async Task AnalyzeApprovedCodeRefScopedSensesCoverEveryOccurrenceSuppressesTerminologyWarning()
    {
        DocumentSet documents = Set(
            Document(
                "gameplay",
                "docs/gameplay.md",
                Status.Current,
                "The gameplay loop measures live-test runtime.",
                component: "Runtime",
                codeRefs: ["Game.Run"]),
            Document(
                "automation",
                "docs/automation.md",
                Status.Current,
                "The Codex loop consumes model tokens.",
                component: "Runtime",
                codeRefs: ["Agent.Run"]));
        FirstPairCandidateSource source = new FirstPairCandidateSource(CandidateSourceKind.Lexical, lexical: 0.10, graph: 0);
        AnalysisGlossary glossary = new AnalysisGlossary(
        [
            new ApprovedGlossarySense(
                "loop-gameplay",
                "loop",
                "The gameplay live-test wrapper.",
                ["code-ref:Game.Run"],
                ["gameplay loop"]),
            new ApprovedGlossarySense(
                "loop-codex",
                "loop",
                "The autonomous Codex churn cycle.",
                ["code-ref:Agent.Run"],
                ["Codex loop"])
        ]);

        DocumentationAnalysisResult result = await Analyzer([source]).AnalyzeAsync(documents, Graph(documents), Config(), glossary);

        Assert.DoesNotContain(result.Candidates, candidate => candidate.Kind == AnalysisRuleKind.Terminology);
        Assert.DoesNotContain(result.Diagnostics.Items, item => item.Code == DocumentationAnalyzer.TerminologyRuleCode);
    }

    [Fact]
    public void CandidateIdUsesKindTermSortedContentHashesAndAnalyzerRubricVersions()
    {
        string first = AnalysisCandidateId.Compute(
            AnalysisRuleKind.Terminology,
            "loop",
            ["hash-b", "hash-a"],
            "analyzer/v1",
            "rubric/v1");
        string reordered = AnalysisCandidateId.Compute(
            AnalysisRuleKind.Terminology,
            "loop",
            ["hash-a", "hash-b"],
            "analyzer/v1",
            "rubric/v1");

        Assert.Equal(first, reordered);
        Assert.Matches("^[a-f0-9]{64}$", first);
        Assert.NotEqual(first, AnalysisCandidateId.Compute(
            AnalysisRuleKind.Terminology,
            "cycle",
            ["hash-a", "hash-b"],
            "analyzer/v1",
            "rubric/v1"));
        Assert.NotEqual(first, AnalysisCandidateId.Compute(
            AnalysisRuleKind.Terminology,
            "loop",
            ["hash-a", "hash-b"],
            "analyzer/v2",
            "rubric/v1"));
        Assert.NotEqual(first, AnalysisCandidateId.Compute(
            AnalysisRuleKind.Terminology,
            "loop",
            ["hash-a", "hash-b"],
            "analyzer/v1",
            "rubric/v2"));
    }

    [Fact]
    public async Task AnalyzeInvalidIgnoreMarkupPropagatesOperationalRule004()
    {
        DocumentSet documents = Set(Document(
            "invalid",
            "docs/invalid.md",
            Status.Current,
            "<kyber-ignore rule=\"unknown\">Claim text.</kyber-ignore>"));

        DocumentationAnalysisResult result = await Analyzer().AnalyzeAsync(documents, Graph(documents), Config());

        Assert.Contains(
            result.Diagnostics.Items,
            item => item is { Code: DocumentationAnalyzer.IgnoreMarkupRuleCode, Severity: Severity.Error });
    }

    [Fact]
    public void DocumentationAnalyzerReservesPermanentAnalysisRuleIds()
    {
        Assert.Equal("KW-DOC-ANALYSIS-001", DocumentationAnalyzer.DuplicateRuleCode);
        Assert.Equal("KW-DOC-ANALYSIS-002", DocumentationAnalyzer.ConflictRuleCode);
        Assert.Equal("KW-DOC-ANALYSIS-003", DocumentationAnalyzer.TerminologyRuleCode);
        Assert.Equal("KW-DOC-ANALYSIS-004", DocumentationAnalyzer.IgnoreMarkupRuleCode);
        Assert.Equal("KW-DOC-ANALYSIS-005", DocumentationAnalyzer.CodeGraphUnavailableRuleCode);
        Assert.Equal("KW-DOC-ANALYSIS-006", DocumentationAnalyzer.EmbeddingUnavailableRuleCode);
    }

    [Fact]
    public async Task AnalyzeReportsCandidateSourceMetricsAndAppliesGlobalCandidateCap()
    {
        DocumentSet documents = Set(Enumerable.Range(0, 6)
            .Select(index => Document(
                $"doc-{index}",
                $"docs/doc-{index}.md",
                Status.Current,
                $"The runner records token usage for execution variant {index}."))
            .ToArray());
        AdjacentPairCandidateSource graph = new AdjacentPairCandidateSource(CandidateSourceKind.Graph, comparisonCount: 5);
        AdjacentPairCandidateSource lexical = new AdjacentPairCandidateSource(CandidateSourceKind.Lexical, comparisonCount: 7);

        DocumentationAnalysisResult result = await Analyzer([graph, lexical]).AnalyzeAsync(
            documents,
            Graph(documents),
            Config(maxCandidates: 2, lexicalDuplicateThreshold: 0.90));

        Assert.Equal(2, result.Candidates.Count);
        Assert.True(result.Metrics.Truncated);
        Assert.Equal(6, result.Metrics.ExtractedClaims);
        Assert.Equal(5, result.Metrics.GraphComparisons);
        Assert.Equal(7, result.Metrics.LexicalComparisons);
        Assert.True(result.Metrics.GraphCandidates > 0);
        Assert.True(result.Metrics.LexicalCandidates > 0);
        Assert.Equal(0, result.Metrics.EmbeddingComparisons);
        Assert.Equal(0, result.Metrics.EmbeddingCandidates);
    }

    [Fact]
    public async Task AnalyzeWhenEmbeddingsAreEnabledGeneratesCachesAndSuppliesSemanticCandidates()
    {
        DocumentSet documents = Set(
            Document(
                "first",
                "docs/first.md",
                Status.Current,
                "Operators archive accepted adjudications for later use."),
            Document(
                "second",
                "docs/second.md",
                Status.Current,
                "The service retains approved review verdicts durably."));
        FirstPairCandidateSource lexical = new FirstPairCandidateSource(
            CandidateSourceKind.Lexical,
            lexical: 0.10,
            graph: 0);
        SemanticMatchGenerator generator = new SemanticMatchGenerator();
        EmbeddingPersistence persistence = new EmbeddingPersistence();

        DocumentationAnalysisResult result = await Analyzer([lexical], persistence, generator).AnalyzeAsync(
            documents,
            Graph(documents),
            Config(embeddings: new DocsAnalysisEmbeddingConfig
            {
                Mode = DocsAnalysisEmbeddingMode.Prefer,
                Endpoint = new Uri("http://127.0.0.1:1234/v1/embeddings"),
                Model = "semantic-test",
                Dimensions = 2
            }));

        AnalysisCandidate candidate = Assert.Single(
            result.Candidates,
            item => item is { Kind: AnalysisRuleKind.Duplicate, IsExact: false });
        Assert.Contains(CandidateSourceKind.Embedding, candidate.Sources);
        Assert.Equal(1, result.Metrics.EmbeddingComparisons);
        Assert.Equal(1, result.Metrics.EmbeddingCandidates);
        Assert.Equal(1, generator.CallCount);
        Assert.Equal(2, persistence.SavedEmbeddings.Count);
        Assert.DoesNotContain(
            result.Diagnostics.Items,
            item => item.Code == DocumentationAnalyzer.EmbeddingUnavailableRuleCode);
    }

    [Fact]
    public void AnalyzerPortsArePublicAndInfrastructureNeutral()
    {
        Assert.True(typeof(IClaimCandidateSource).IsInterface);
        Assert.True(typeof(IEmbeddingGenerator).IsInterface);
        Assert.True(typeof(IAnalysisPersistence).IsInterface);
        Assert.DoesNotContain(
            typeof(IAnalysisPersistence).GetMethods(),
            method => method.ReturnType.FullName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) == true);
    }

    [Fact]
    public async Task AnalyzeDefaultSourcesSurfaceDivergentTerminologyBelowDuplicateCandidateThreshold()
    {
        DocumentSet documents = Set(
            Document(
                "gameplay",
                "docs/gameplay.md",
                Status.Current,
                "The gameplay loop wraps live testing and reports elapsed runtime.",
                section: "Gameplay testing"),
            Document(
                "automation",
                "docs/automation.md",
                Status.Current,
                "The Codex loop churns autonomous tasks and consumes model tokens.",
                section: "Agent automation"));

        DocumentationAnalysisResult result = await Analyzer().AnalyzeAsync(
            documents,
            Graph(documents),
            Config(lexicalCandidateThreshold: 0.80));

        AnalysisCandidate terminology = Assert.Single(
            result.Candidates,
            candidate => candidate.Kind == AnalysisRuleKind.Terminology);
        Assert.Equal("loop", terminology.Term);
    }

    [Fact]
    public void DocGraphProjectionExposesIndexedRelatedDocumentNeighborhoods()
    {
        DocGraphProjection projection = DocGraphProjectionBuilder.Build(
            Set(Document("doc1", "docs/doc1.md", Status.Current, "content")),
            new FakeCodeGraphResolver());

        IReadOnlyCollection<string> related = projection.GetRelatedDocumentIds("doc1");
        Assert.NotNull(related);
    }

    [Fact]
    public void GraphCandidateSourceScoresEveryIndexedNeighborThenSelectsHighestTopK()
    {
        DocumentSet documents = Set(
            Document("left", "docs/left.md", Status.Current, "Alpha beta gamma delta epsilon requirement.", component: "Runtime"),
            Document("early", "docs/early.md", Status.Current, "Alpha beta unrelated early candidate text.", component: "Runtime"),
            Document("middle", "docs/middle.md", Status.Current, "Alpha beta another candidate with noise.", component: "Runtime"),
            Document("best", "docs/best.md", Status.Current, "Alpha beta gamma delta epsilon guarantee.", component: "Runtime"));
        IReadOnlyList<Claim> claims = Extract(documents);
        ClaimCandidateSourceRequest request = new ClaimCandidateSourceRequest(
            claims,
            Graph(documents),
            Config(maxNeighbors: 1, lexicalCandidateThreshold: 0.10).Search);

        ClaimCandidateSourceResult result = new GraphClaimCandidateSource().FindCandidates(request);

        Assert.True(result.ComparisonCount <= claims.Count);
        Assert.Contains(result.Pairs, pair =>
            PairIdentities(pair).SetEquals(["left", "best"]));
    }

    [Fact]
    public async Task AnalyzeInlineCodeLiteralDifferencesRemainDetectableConflictEvidence()
    {
        DocumentSet documents = Set(
            Document("local", "docs/local.md", Status.Current, "The analysis mode is `ExecutionMode.Local` for requests.", component: "Runtime"),
            Document("remote", "docs/remote.md", Status.Current, "The analysis mode is `ExecutionMode.Remote` for requests.", component: "Runtime"));
        IReadOnlyList<Claim> claims = Extract(documents);
        FirstPairCandidateSource source = new FirstPairCandidateSource(CandidateSourceKind.Graph, lexical: 0.70, graph: 1);

        DocumentationAnalysisResult result = await Analyzer([source]).AnalyzeAsync(documents, Graph(documents), Config());

        Assert.Contains("ExecutionMode.Local", claims[0].Text, StringComparison.Ordinal);
        Assert.Contains("ExecutionMode.Remote", claims[1].ContextualText, StringComparison.Ordinal);
        Assert.Contains(result.Candidates, candidate => candidate.Kind == AnalysisRuleKind.Conflict);
    }

    [Fact]
    public async Task AnalyzeWithAChangeScopeReportsOnlyARepeatOnAChangedLineAndNamesThatLineFirst()
    {
        DocumentSet documents = Set(
            Document("a-old", "docs/a-old.md", Status.Current, "The processor must retain every approved verdict."),
            Document("b-new", "docs/b-new.md", Status.Current, "The processor must retain every approved verdict."),
            Document("c-old", "docs/c-old.md", Status.Current, "The scheduler never starts two jobs at once."),
            Document("d-old", "docs/d-old.md", Status.Current, "The scheduler never starts two jobs at once."));
        int line = Extract(documents).Single(claim => claim.DocumentIdentity == "b-new").StartLine;

        DocumentationAnalysisResult result = await Analyzer().AnalyzeAsync(
            documents, Graph(documents), Config(), scope: Scope(("docs/b-new.md", line)));

        AnalysisCandidate repeat = Assert.Single(result.Candidates);
        Assert.Equal("b-new", repeat.Claims[0].DocumentIdentity);
        Assert.Equal("/repo/docs/b-new.md", Assert.Single(result.Diagnostics.Items).FilePath);
    }

    [Fact]
    public async Task AnalyzeWithAChangeScopeFindsANewRepeatThatTheCandidateLimitWouldCut()
    {
        DocumentSet documents = Set(
        [
            .. Enumerable.Range(0, 12).SelectMany(pair => new[]
            {
                Document($"left-{pair}", $"docs/left-{pair}.md", Status.Current, $"Rule {pair} keeps every approved verdict in place."),
                Document($"right-{pair}", $"docs/right-{pair}.md", Status.Current, $"Rule {pair} keeps every approved verdict in place.")
            })
        ]);
        IReadOnlyList<Claim> claims = Extract(documents);

        foreach (int pair in Enumerable.Range(0, 12))
        {
            int line = claims.Single(claim => claim.DocumentIdentity == $"left-{pair}").StartLine;
            DocumentationAnalysisResult result = await Analyzer().AnalyzeAsync(
                documents, Graph(documents), Config(maxCandidates: 1), scope: Scope(($"docs/left-{pair}.md", line)));

            Assert.Equal($"left-{pair}", Assert.Single(result.Candidates).Claims[0].DocumentIdentity);
        }
    }

    [Fact]
    public async Task AnalyzeWithAChangeScopeLeavesOutARepeatWhenOnlyAnotherLineOfTheFileChanged()
    {
        DocumentSet documents = Set(
            Document("first", "docs/first.md", Status.Current, "The processor must retain every approved verdict."),
            Document("second", "docs/second.md", Status.Current, "The processor must retain every approved verdict."));

        DocumentationAnalysisResult result = await Analyzer().AnalyzeAsync(
            documents, Graph(documents), Config(), scope: Scope(("docs/first.md", 500)));

        Assert.Empty(result.Candidates);
    }

    [Fact]
    public async Task AnalyzeWithAChangeScopeReportsARepeatThatRemovingALineCreated()
    {
        DocumentSet documents = Set(
            Document("whole", "docs/whole.md", Status.Current, "The processor must retain every approved verdict."),
            Document("trimmed", "docs/trimmed.md", Status.Current, "The processor must retain every approved verdict."));
        int line = Extract(documents).Single(claim => claim.DocumentIdentity == "trimmed").EndLine;

        DocumentationAnalysisResult result = await Analyzer().AnalyzeAsync(
            documents,
            Graph(documents),
            Config(),
            scope: ChangedLineScope.FromPatch(
                "/repo",
                $"+++ b/docs/trimmed.md\n@@ -{line + 1} +{line},0 @@\n-It answers after that.\n",
                [new ChangedPath("docs/trimmed.md", ChangeKind.Modified)]));

        Assert.Equal("trimmed", Assert.Single(result.Candidates).Claims[0].DocumentIdentity);
    }

    /// <summary>
    /// Text with no blank line above it can belong to the block above: under a table it is one more row. Removing that
    /// block makes it a claim, so the change created the repeat. Where it was a claim before, the repeat is an old one.
    /// </summary>
    [Theory]
    [InlineData("| a | b |\n|---|---|\n| 1 | 2 |", false)]
    [InlineData("| a | b |\n|---|---|\n| 1 | 2 |\n", true)]
    [InlineData("<div>note</div>", false)]
    [InlineData("Its first words", false)]
    [InlineData("```\ncode\n```", true)]
    [InlineData("A heading\n---", true)]
    public void RemovingTheBlockAboveTouchesOnlyTextThatWasNotAClaimBefore(string above, bool wasAClaim)
    {
        const string text = "The processor must retain every approved verdict.";
        DocumentModel before = Document("cut", "docs/cut.md", Status.Current, $"{above}\n{text}");
        Claim after = Assert.Single(Extract(Set(Document("cut", "docs/cut.md", Status.Current, text))));
        string[] removed = above.Split('\n');

        ChangedLineScope scope = ChangedLineScope.FromPatch(
            "/repo",
            $"+++ b/docs/cut.md\n@@ -{after.StartLine},{removed.Length} +{after.StartLine - 1},0 @@\n-{string.Join("\n-", removed)}\n",
            [new ChangedPath("docs/cut.md", ChangeKind.Modified)]);

        Assert.Equal(wasAClaim, Extract(Set(before)).Any(claim => claim.Text == after.Text));
        Assert.Equal(!wasAClaim, scope.Touches(after));
    }

    [Fact]
    public async Task AnalyzeWithAChangeScopeLeavesOutTerminology()
    {
        DocumentSet documents = Set(
            Document("gameplay", "docs/gameplay.md", Status.Current, "The gameplay loop measures live-test runtime.", component: "Gameplay"),
            Document("automation", "docs/automation.md", Status.Current, "The Codex loop consumes model tokens.", component: "Automation"));
        FirstPairCandidateSource source = new FirstPairCandidateSource(CandidateSourceKind.Graph, lexical: 0.10, graph: 1);
        ChangedLineScope everything = ChangedLineScope.FromPatch("/repo", string.Empty, [new ChangedPath("docs/gameplay.md", ChangeKind.Untracked)]);

        DocumentationAnalysisResult whole = await Analyzer([source]).AnalyzeAsync(documents, Graph(documents), Config());
        DocumentationAnalysisResult scoped = await Analyzer([source]).AnalyzeAsync(documents, Graph(documents), Config(), scope: everything);

        Assert.Contains(whole.Candidates, candidate => candidate.Kind == AnalysisRuleKind.Terminology);
        Assert.Empty(scoped.Candidates);
    }

    private static ChangedLineScope Scope(params (string Path, int Line)[] changed) => ChangedLineScope.FromPatch(
        "/repo",
        string.Concat(changed.Select(item => $"+++ b/{item.Path}\n@@ -{item.Line} +{item.Line} @@\n-old\n+new\n")),
        [.. changed.Select(item => new ChangedPath(item.Path, ChangeKind.Modified))]);

    [Fact]
    public async Task AnalyzeSameContentPairAcrossLocationsMergesEveryDistinctEvidenceClaim()
    {
        DocumentSet documents = Set(
            Document("left-one", "docs/left-one.md", Status.Current, "The processor retains every imported approved verdict."),
            Document("left-two", "docs/left-two.md", Status.Current, "The processor retains every imported approved verdict."),
            Document("right-one", "docs/right-one.md", Status.Current, "The processor must retain all approved imported verdicts."),
            Document("right-two", "docs/right-two.md", Status.Current, "The processor must retain all approved imported verdicts."));
        AllPairCandidateSource source = new AllPairCandidateSource(CandidateSourceKind.Graph, lexical: 0.95, graph: 1);

        DocumentationAnalysisResult result = await Analyzer([source]).AnalyzeAsync(documents, Graph(documents), Config());

        AnalysisCandidate nearDuplicate = Assert.Single(
            result.Candidates,
            candidate => candidate is { Kind: AnalysisRuleKind.Duplicate, IsExact: false });
        Assert.Equal(4, nearDuplicate.Claims.Count);
        Assert.Equal(4, nearDuplicate.Claims.Select(claim => claim.FilePath).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void SparseLexicalCandidateSourceHighRecallBroadensHybridPoolAndReportsComparisons()
    {
        DocumentSet documents = Set(Enumerable.Range(0, 20)
            .Select(index => Document(
                $"doc-{index}",
                $"docs/doc-{index}.md",
                Status.Current,
                index is 0 or 19
                    ? $"Alpha beta gamma critical-token-{index} governs runtime behavior."
                    : $"Alpha beta gamma filler-token-{index} documents unrelated behavior."))
            .ToArray());
        IReadOnlyList<Claim> claims = Extract(documents);
        SparseLexicalCandidateSource source = new SparseLexicalCandidateSource();
        ClaimCandidateSourceResult hybrid = source.FindCandidates(new ClaimCandidateSourceRequest(
            claims,
            Graph(documents),
            Config(
                mode: DocsAnalysisSearchMode.Hybrid,
                maxNeighbors: 1,
                lexicalCandidateThreshold: 0.40).Search));
        ClaimCandidateSourceResult highRecall = source.FindCandidates(new ClaimCandidateSourceRequest(
            claims,
            Graph(documents),
            Config(
                mode: DocsAnalysisSearchMode.HighRecall,
                maxNeighbors: 1,
                lexicalCandidateThreshold: 0.40).Search));

        Assert.True(highRecall.ComparisonCount > hybrid.ComparisonCount);
        Assert.Contains(highRecall.Pairs, pair => PairIdentities(pair).SetEquals(["doc-0", "doc-19"]));
    }

    [Fact]
    public async Task AnalyzeTerminologyClustersOneInformativeTermAcrossAllDivergentContexts()
    {
        DocumentSet documents = Set(
            Document("gameplay", "docs/gameplay.md", Status.Current, "The gameplay loop wraps live testing documentation.", section: "Gameplay"),
            Document("automation", "docs/automation.md", Status.Current, "The autonomous loop churns agent tasks documentation.", section: "Automation"),
            Document("desktop", "docs/desktop.md", Status.Current, "The event loop schedules UI callbacks documentation.", section: "Desktop"));
        AllPairCandidateSource source = new AllPairCandidateSource(CandidateSourceKind.Lexical, lexical: 0.10, graph: 0);

        DocumentationAnalysisResult result = await Analyzer([source]).AnalyzeAsync(documents, Graph(documents), Config());

        AnalysisCandidate terminology = Assert.Single(
            result.Candidates,
            candidate => candidate.Kind == AnalysisRuleKind.Terminology);
        Assert.Equal("loop", terminology.Term);
        Assert.Equal(3, terminology.Claims.Count);
    }

    [Fact]
    public void SparseLexicalCandidateSourceAppliesGlobalCandidateCapDuringGeneration()
    {
        DocumentSet documents = Set(Enumerable.Range(0, 12)
            .Select(index => Document(
                $"doc-{index}",
                $"docs/doc-{index}.md",
                Status.Current,
                $"Shared analysis runtime behavior variant {index} is documented here."))
            .ToArray());
        ClaimCandidateSourceRequest request = new ClaimCandidateSourceRequest(
            Extract(documents),
            Graph(documents),
            Config(
                lexicalCandidateThreshold: 0.10,
                maxNeighbors: 10,
                maxCandidates: 3).Search);

        ClaimCandidateSourceResult result = new SparseLexicalCandidateSource().FindCandidates(request);

        Assert.True(result.Pairs.Count <= request.Search.MaxCandidates);
    }

    [Fact]
    public void SparseLexicalCandidateSourceGlobalCandidateCapKeepsHighestScoringPairs()
    {
        DocumentSet documents = Set(
            Document("low-a", "docs/00-low-a.md", Status.Current, "unrelated copper material"),
            Document("low-b", "docs/01-low-b.md", Status.Current, "distinct silver mineral"),
            Document("high-a", "docs/02-high-a.md", Status.Current, "shared analysis runtime behavior is documented here"),
            Document("high-b", "docs/03-high-b.md", Status.Current, "shared analysis runtime behavior is documented there"));
        ClaimCandidateSourceRequest request = new ClaimCandidateSourceRequest(
            Extract(documents),
            Graph(documents),
            Config(
                mode: DocsAnalysisSearchMode.HighRecall,
                lexicalCandidateThreshold: 0.10,
                maxNeighbors: 10,
                maxCandidates: 1).Search);

        ClaimCandidateSourceResult result = new SparseLexicalCandidateSource().FindCandidates(request);

        ClaimPairCandidate pair = Assert.Single(result.Pairs);
        Assert.True(PairIdentities(pair).SetEquals(["high-a", "high-b"]));
    }

    [Theory]
    [InlineData(DocsAnalysisSearchMode.HighRecall)]
    [InlineData(DocsAnalysisSearchMode.Hybrid)]
    public void EmbeddingCandidateCapKeepsHighestScoringPairs(DocsAnalysisSearchMode mode)
    {
        IReadOnlyList<Claim> claims = Extract(Set(
            Document("low-a", "docs/00-low-a.md", Status.Current, "The first claim is about one thing."),
            Document("low-b", "docs/01-low-b.md", Status.Current, "The second claim is about another thing."),
            Document("high-a", "docs/02-high-a.md", Status.Current, "The third claim is about a shared subject."),
            Document("high-b", "docs/03-high-b.md", Status.Current, "The fourth claim is about that shared subject.")));
        float[][] vectors = [[1f, 0f, 0f], [0.5f, 0.9f, 0f], [0f, 0f, 1f], [0f, 0.1f, 1f]];
        StoredEmbedding[] embeddings =
        [
            .. vectors.Select((vector, index) => new StoredEmbedding(new EmbeddingCacheKey(claims[index].ContextualHash, "test", "test", 3, "f32"), vector))
        ];
        ClaimPairCandidate[] seeds =
        [
            new(claims[0], claims[1], CandidateSourceKind.Lexical, new CandidateScore(0.1, null, 0)),
            new(claims[2], claims[3], CandidateSourceKind.Lexical, new CandidateScore(0.1, null, 0))
        ];

        ClaimCandidateSourceResult result = EmbeddingCandidateBuilder.Build(
            claims, embeddings, seeds, Config(mode: mode, maxCandidates: 1).Search);

        Assert.True(result.Truncated);
        Assert.True(PairIdentities(Assert.Single(result.Pairs)).SetEquals(["high-a", "high-b"]));
    }

    [Fact]
    public void GraphCandidateSourceIdLessDocumentsStillFindSharedComponentPairs()
    {
        DocumentSet documents = Set(
            Document("", "docs/left.md", Status.Current, "The runner records model token usage for automation.", component: "Runtime"),
            Document("", "docs/right.md", Status.Current, "Automation runners record model token consumption.", component: "Runtime"));
        IReadOnlyList<Claim> claims = Extract(documents);
        ClaimCandidateSourceRequest request = new ClaimCandidateSourceRequest(claims, Graph(documents), Config().Search);

        ClaimCandidateSourceResult result = new GraphClaimCandidateSource().FindCandidates(request);

        ClaimPairCandidate pair = Assert.Single(result.Pairs);
        Assert.Equal(CandidateSourceKind.Graph, pair.Source);
        Assert.Equal(1, pair.Score.Graph);
        Assert.True(pair.Score.Lexical >= Config().Search.LexicalCandidateThreshold);
    }

    [Fact]
    public async Task AnalyzeNonidenticalCodeBlocksWithoutSubstantiveDisagreementAreNotConflicts()
    {
        DocumentSet documents = Set(
            Document("debug", "docs/debug.md", Status.Current, "```csharp\nlogger.Debug(message);\n```", component: "Runtime"),
            Document("info", "docs/info.md", Status.Current, "```csharp\nlogger.Info(message);\n```", component: "Runtime"));
        FirstPairCandidateSource source = new FirstPairCandidateSource(CandidateSourceKind.Graph, lexical: 0.50, graph: 1);

        DocumentationAnalysisResult result = await Analyzer([source]).AnalyzeAsync(
            documents,
            Graph(documents),
            Config(minClaimTokens: 1));

        Assert.DoesNotContain(result.Candidates, candidate => candidate.Kind == AnalysisRuleKind.Conflict);
    }

    [Fact]
    public void GraphCandidateSourceDenseGraphBoundsScoringBeforeSelectingCorrectPerClaimTopK()
    {
        const int documentCount = 40;
        const int maximumNeighbors = 2;
        DocumentSet documents = Set(Enumerable.Range(0, documentCount)
            .Select(index => Document(
                $"dense-{index}",
                $"docs/dense-{index}.md",
                Status.Current,
                index switch
                {
                    0 => "Anchor alpha beta gamma delta epsilon omega governs processing.",
                    documentCount - 1 => "Anchor alpha beta gamma delta epsilon omega governs execution.",
                    _ => $"Filler topic-{index} records unrelated operational material."
                },
                component: "DenseRuntime"))
            .ToArray());
        IReadOnlyList<Claim> claims = Extract(documents);
        ClaimCandidateSourceRequest request = new ClaimCandidateSourceRequest(
            claims,
            Graph(documents),
            Config(
                maxNeighbors: maximumNeighbors,
                lexicalCandidateThreshold: 0.10).Search);

        ClaimCandidateSourceResult result = new GraphClaimCandidateSource().FindCandidates(request);

        Assert.True(
            result.ComparisonCount <= claims.Count * maximumNeighbors,
            $"Dense graph scoring performed {result.ComparisonCount} comparisons for {claims.Count} claims at top-{maximumNeighbors}.");
        Assert.Contains(result.Pairs, pair =>
            PairIdentities(pair).SetEquals(["dense-0", $"dense-{documentCount - 1}"]));
        Assert.All(
            claims,
            claim => Assert.True(
                result.Pairs.Count(pair => pair.Left == claim || pair.Right == claim) <= maximumNeighbors));
    }

    [Fact]
    public async Task AnalyzeLexicalCandidateThresholdGatesDuplicateAndConflictButNotTerminologyDivergence()
    {
        DocumentSet ordinaryDocuments = Set(
            Document("duplicate-a", "docs/duplicate-a.md", Status.Current, "The processor securely retains approved imported verdict records."),
            Document("duplicate-b", "docs/duplicate-b.md", Status.Current, "The service safely preserves reviewed verdict records from imports."),
            Document("conflict-a", "docs/conflict-a.md", Status.Current, "The runtime runner must emit token usage reports.", component: "Runtime"),
            Document("conflict-b", "docs/conflict-b.md", Status.Current, "The runtime exporter must not publish model accounting summaries.", component: "Runtime"));
        DocumentSet terminologyDocuments = Set(
            Document("gameplay", "docs/gameplay.md", Status.Current, "Gameplay loop wraps live testing while measuring elapsed duration.", section: "Gameplay"),
            Document("automation", "docs/automation.md", Status.Current, "Autonomous Codex loop churns agent tasks while consuming model tokens.", section: "Automation"));
        DocsAnalysisConfig config = Config(
            lexicalCandidateThreshold: 0.80,
            lexicalDuplicateThreshold: 0.30);

        DocumentationAnalysisResult ordinary = await Analyzer().AnalyzeAsync(ordinaryDocuments, Graph(ordinaryDocuments), config);
        DocumentationAnalysisResult terminology = await Analyzer().AnalyzeAsync(terminologyDocuments, Graph(terminologyDocuments), config);

        Assert.DoesNotContain(ordinary.Candidates, candidate => candidate.Kind == AnalysisRuleKind.Duplicate);
        Assert.DoesNotContain(ordinary.Candidates, candidate => candidate.Kind == AnalysisRuleKind.Conflict);
        Assert.Contains(
            terminology.Candidates,
            candidate => candidate is { Kind: AnalysisRuleKind.Terminology, Term: "loop" });
    }

    [Fact]
    public void ClaimExtractorFencedCodeRetainsLanguageAndInfoOnClaimMetadata()
    {
        DocumentModel document = Document(
            "shell",
            "docs/shell.md",
            Status.Current,
            "```bash title=\"verification\"\ndotnet test\n```");

        Claim claim = Assert.Single(Extract(Set(document)));
        Assert.Equal("bash title=\"verification\"", claim.FenceInfo);
    }

    [Theory]
    [InlineData("yaml", "mode: local", "mode: remote")]
    [InlineData("", "plain documentation example", "another documentation example")]
    public async Task AnalyzeNonShellFencedBlocksAreNotShellCommandConflicts(
        string fenceInfo,
        string leftText,
        string rightText)
    {
        DocumentSet documents = Set(
            Document("left", "docs/left.md", Status.Current, Fence(fenceInfo, leftText), component: "Runtime"),
            Document("right", "docs/right.md", Status.Current, Fence(fenceInfo, rightText), component: "Runtime"));
        FirstPairCandidateSource source = new FirstPairCandidateSource(CandidateSourceKind.Graph, lexical: 0.50, graph: 1);

        DocumentationAnalysisResult result = await Analyzer([source]).AnalyzeAsync(
            documents,
            Graph(documents),
            Config(minClaimTokens: 1));

        Assert.DoesNotContain(result.Candidates, candidate => candidate.Kind == AnalysisRuleKind.Conflict);
    }

    [Theory]
    [InlineData("bash", "MODE=local dotnet test", "MODE=remote dotnet test")]
    [InlineData("sh", "dotnet test && echo local", "dotnet test && echo remote")]
    [InlineData("bash", "cp /src/v1/report /dest", "cp /src/v2/report /dest")]
    public async Task AnalyzeShellFencesRecognizeAssignmentsAndCompoundCommandsAsConflictEligible(
        string fenceInfo,
        string leftCommand,
        string rightCommand)
    {
        DocumentSet documents = Set(
            Document("left", "docs/left.md", Status.Current, Fence(fenceInfo, leftCommand), component: "Runtime"),
            Document("right", "docs/right.md", Status.Current, Fence(fenceInfo, rightCommand), component: "Runtime"));
        FirstPairCandidateSource source = new FirstPairCandidateSource(CandidateSourceKind.Graph, lexical: 0.50, graph: 1);

        DocumentationAnalysisResult result = await Analyzer([source]).AnalyzeAsync(
            documents,
            Graph(documents),
            Config(minClaimTokens: 1));

        Assert.Contains(result.Candidates, candidate => candidate.Kind == AnalysisRuleKind.Conflict);
    }

    [Fact]
    public void GraphCandidateSourceDenseSmallCorpusStillBoundsScoringToClaimsTimesTopK()
    {
        const int documentCount = 8;
        const int maximumNeighbors = 2;
        DocumentSet documents = Set(Enumerable.Range(0, documentCount)
            .Select(index => Document(
                $"small-dense-{index}",
                $"docs/small-dense-{index}.md",
                Status.Current,
                $"Shared dense runtime behavior has variant {index} documentation.",
                component: "DenseRuntime"))
            .ToArray());
        IReadOnlyList<Claim> claims = Extract(documents);

        ClaimCandidateSourceResult result = new GraphClaimCandidateSource().FindCandidates(new ClaimCandidateSourceRequest(
            claims,
            Graph(documents),
            Config(maxNeighbors: maximumNeighbors, lexicalCandidateThreshold: 0.10).Search));

        Assert.True(
            result.ComparisonCount <= claims.Count * maximumNeighbors,
            $"Dense graph scoring performed {result.ComparisonCount} comparisons for {claims.Count} claims at top-{maximumNeighbors}.");
    }

    [Fact]
    public void GraphCandidateSourceSparseRankingKeepsShortPerfectLexicalMatch()
    {
        DocumentSet documents = Set(
            Document("short", "docs/00-short.md", Status.Current, "alpha beta", component: "Runtime", section: "Short"),
            Document("short-decoy", "docs/01-short-decoy.md", Status.Current, "alpha beta theta", component: "Runtime", section: "Decoy"),
            Document("filler-a", "docs/02-filler.md", Status.Current, "unrelated copper material", component: "Runtime", section: "Filler"),
            Document("filler-b", "docs/03-filler.md", Status.Current, "unrelated silver material", component: "Runtime", section: "Filler"),
            Document("long-decoy", "docs/04-long-decoy.md", Status.Current, "alpha beta gamma delta copper silver bronze quartz", component: "Runtime", section: "Long"),
            Document("anchor", "docs/05-anchor.md", Status.Current, "alpha beta gamma delta epsilon zeta", component: "Runtime", section: "Short"));
        IReadOnlyList<Claim> claims = Extract(documents);

        ClaimCandidateSourceResult result = new GraphClaimCandidateSource().FindCandidates(new ClaimCandidateSourceRequest(
            claims,
            Graph(documents),
            Config(maxNeighbors: 1, lexicalCandidateThreshold: 0.10).Search));

        Assert.Contains(result.Pairs, pair => PairIdentities(pair).SetEquals(["short", "anchor"]));
        Assert.True(result.ComparisonCount <= claims.Count);
    }

    [Theory]
    [InlineData("yaml", "version: 1", "version: 2")]
    [InlineData("text", "Endpoint is /api/v1/report", "Endpoint is /api/v2/report")]
    public async Task AnalyzeNonShellFencesRemainEligibleForSubstantiveValueConflicts(
        string fenceInfo,
        string leftValue,
        string rightValue)
    {
        DocumentSet documents = Set(
            Document("left", "docs/left.md", Status.Current, Fence(fenceInfo, leftValue), component: "Runtime"),
            Document("right", "docs/right.md", Status.Current, Fence(fenceInfo, rightValue), component: "Runtime"));
        FirstPairCandidateSource source = new FirstPairCandidateSource(CandidateSourceKind.Graph, lexical: 0.50, graph: 1);

        DocumentationAnalysisResult result = await Analyzer([source]).AnalyzeAsync(
            documents,
            Graph(documents),
            Config(minClaimTokens: 1));

        Assert.Contains(result.Candidates, candidate => candidate.Kind == AnalysisRuleKind.Conflict);
    }

    [Fact]
    public async Task AnalyzeShellFencesCompareMeaningfulCommandsBeyondComments()
    {
        DocumentSet differingAssignments = Set(
            Document("local", "docs/local.md", Status.Current, Fence("bash", "# shared setup\nMODE=local dotnet test"), component: "Runtime"),
            Document("remote", "docs/remote.md", Status.Current, Fence("bash", "# shared setup\nMODE=remote dotnet test"), component: "Runtime"));
        DocumentSet commentsOnly = Set(
            Document("comment-a", "docs/comment-a.md", Status.Current, Fence("bash", "# local note\ndotnet test"), component: "Runtime"),
            Document("comment-b", "docs/comment-b.md", Status.Current, Fence("bash", "# remote note\ndotnet test"), component: "Runtime"));
        FirstPairCandidateSource source = new FirstPairCandidateSource(CandidateSourceKind.Graph, lexical: 0.50, graph: 1);

        DocumentationAnalysisResult assignmentsResult = await Analyzer([source]).AnalyzeAsync(
            differingAssignments,
            Graph(differingAssignments),
            Config(minClaimTokens: 1));
        DocumentationAnalysisResult commentsResult = await Analyzer([source]).AnalyzeAsync(
            commentsOnly,
            Graph(commentsOnly),
            Config(minClaimTokens: 1));

        Assert.Contains(assignmentsResult.Candidates, candidate => candidate.Kind == AnalysisRuleKind.Conflict);
        Assert.DoesNotContain(commentsResult.Candidates, candidate => candidate.Kind == AnalysisRuleKind.Conflict);
    }

    [Theory]
    [InlineData("bash", "# ")]
    [InlineData("powershell", "# ")]
    [InlineData("cmd", "REM ")]
    [InlineData("bat", "::")]
    public async Task AnalyzeRecognizedShellFenceIgnoresNumericAndNegationDifferencesInComments(
        string fenceInfo,
        string commentPrefix)
    {
        DocumentSet documents = Set(
            Document(
                "left",
                "docs/left.md",
                Status.Current,
                Fence(fenceInfo, $"{commentPrefix}do not use version 1\ndotnet test"),
                component: "Runtime"),
            Document(
                "right",
                "docs/right.md",
                Status.Current,
                Fence(fenceInfo, $"{commentPrefix}use version 2\ndotnet test"),
                component: "Runtime"));
        FirstPairCandidateSource source = new FirstPairCandidateSource(CandidateSourceKind.Graph, lexical: 0.50, graph: 1);

        DocumentationAnalysisResult result = await Analyzer([source]).AnalyzeAsync(
            documents,
            Graph(documents),
            Config(minClaimTokens: 1));

        Assert.DoesNotContain(result.Candidates, candidate => candidate.Kind == AnalysisRuleKind.Conflict);
    }

    private static DocumentationAnalyzer Analyzer(
        IReadOnlyList<IClaimCandidateSource>? sources = null,
        IAnalysisPersistence? persistence = null,
        IEmbeddingGenerator? embeddingGenerator = null) =>
        new(
            new ClaimExtractor(),
            sources ?? [new GraphClaimCandidateSource(), new SparseLexicalCandidateSource()],
            embeddingGenerator is null || persistence is null
                ? null
                : new EmbeddingCoordinator(embeddingGenerator, persistence),
            persistence);

    private static DocumentSet NearDuplicateDocuments() =>
        Set(
            Document("left", "docs/left.md", Status.Current, "The processor retains every imported approved verdict.", component: "Runtime"),
            Document("right", "docs/right.md", Status.Current, "The processor must retain all approved imported verdicts.", component: "Runtime"));

    private static IReadOnlyList<Claim> Extract(DocumentSet documents) =>
        documents.Documents.SelectMany(document => new ClaimExtractor().Extract(document).Claims).ToArray();

    private static DocGraphProjection Graph(DocumentSet documents) =>
        DocGraphProjectionBuilder.Build(documents, FakeCodeGraphResolver.WithSymbols());

    private static DocumentSet Set(params DocumentModel[] documents) => new() { Documents = documents };

    private static DocumentModel Document(
        string id,
        string path,
        Status status,
        string claim,
        string? component = null,
        string section = "Behavior",
        IReadOnlyList<string>? codeRefs = null)
    {
        string body = $"## {section}\n\n{claim}\n";
        return new DocumentModel
        {
            RelativePath = path,
            FilePath = "/repo/" + path,
            HasFrontmatter = true,
            Frontmatter = new DocumentFrontmatter
            {
                Id = id,
                Title = id,
                DocType = "reference",
                Status = status.Value,
                Component = component,
                CodeRefs = codeRefs is null ? null : new Collection<string>(codeRefs.ToList())
            },
            DocType = DocType.Reference,
            Status = status.Model,
            Body = body,
            RawMarkdown = body,
            BodyStartLine = 1
        };
    }

    private static DocsAnalysisConfig Config(
        IReadOnlyList<string>? statuses = null,
        string? glossaryPath = null,
        DocsAnalysisSearchMode mode = DocsAnalysisSearchMode.Hybrid,
        int minClaimTokens = 5,
        double lexicalCandidateThreshold = 0.45,
        double lexicalDuplicateThreshold = 0.90,
        int maxNeighbors = 10,
        int maxCandidates = 500,
        DocsAnalysisEmbeddingConfig? embeddings = null) =>
        new()
        {
            Statuses = statuses ?? ["current"],
            GlossaryPath = glossaryPath,
            Search = new DocsAnalysisSearchConfig
            {
                Mode = mode,
                MinClaimTokens = minClaimTokens,
                LexicalCandidateThreshold = lexicalCandidateThreshold,
                LexicalDuplicateThreshold = lexicalDuplicateThreshold,
                SemanticCandidateThreshold = 0.78,
                SemanticDuplicateThreshold = 0.92,
                TerminologyContextThreshold = 0.30,
                MaxNeighborsPerClaim = maxNeighbors,
                MaxCodeNeighbors = 50,
                MaxCandidates = maxCandidates
            },
            Embeddings = embeddings ?? DocsAnalysisEmbeddingConfig.ProductDefaults
        };

    private static HashSet<string> PairIdentities(ClaimPairCandidate pair) =>
        new([pair.Left.DocumentIdentity, pair.Right.DocumentIdentity], StringComparer.Ordinal);

    private static string Fence(string info, string content) => $"```{info}\n{content}\n```";

    private sealed class RecordingCandidateSource(CandidateSourceKind kind) : IClaimCandidateSource
    {
        public CandidateSourceKind Kind { get; } = kind;
        public int CallCount { get; private set; }
        public List<DocsAnalysisSearchMode> RequestedModes { get; } = [];

        public ClaimCandidateSourceResult FindCandidates(ClaimCandidateSourceRequest request)
        {
            CallCount++;
            RequestedModes.Add(request.Search.Mode);
            return new ClaimCandidateSourceResult([], 0);
        }
    }

    private sealed class FirstPairCandidateSource(
        CandidateSourceKind kind,
        double lexical,
        double graph) : IClaimCandidateSource
    {
        public CandidateSourceKind Kind { get; } = kind;

        public ClaimCandidateSourceResult FindCandidates(ClaimCandidateSourceRequest request)
        {
            Assert.True(request.Claims.Count >= 2);
            return new ClaimCandidateSourceResult(
            [
                new ClaimPairCandidate(
                    request.Claims[0],
                    request.Claims[1],
                    Kind,
                    new CandidateScore(lexical, null, graph))
            ], 1);
        }
    }

    private sealed class AdjacentPairCandidateSource(
        CandidateSourceKind kind,
        int comparisonCount) : IClaimCandidateSource
    {
        public CandidateSourceKind Kind { get; } = kind;

        public ClaimCandidateSourceResult FindCandidates(ClaimCandidateSourceRequest request)
        {
            ClaimPairCandidate[] pairs = request.Claims.Zip(request.Claims.Skip(1))
                .Select(pair => new ClaimPairCandidate(
                    pair.First,
                    pair.Second,
                    Kind,
                    new CandidateScore(0.95, null, Kind == CandidateSourceKind.Graph ? 1 : 0)))
                .ToArray();
            return new ClaimCandidateSourceResult(pairs, comparisonCount);
        }
    }

    private sealed class AllPairCandidateSource(
        CandidateSourceKind kind,
        double lexical,
        double graph) : IClaimCandidateSource
    {
        public CandidateSourceKind Kind { get; } = kind;

        public ClaimCandidateSourceResult FindCandidates(ClaimCandidateSourceRequest request)
        {
            List<ClaimPairCandidate> pairs = new List<ClaimPairCandidate>();
            for (int left = 0; left < request.Claims.Count; left++)
            {
                for (int right = left + 1; right < request.Claims.Count; right++)
                {
                    pairs.Add(new ClaimPairCandidate(
                        request.Claims[left],
                        request.Claims[right],
                        Kind,
                        new CandidateScore(lexical, null, graph)));
                }
            }

            return new ClaimCandidateSourceResult(pairs, pairs.Count);
        }
    }

    private sealed class StubPersistence(params AnalysisVerdict[] verdicts) : IAnalysisPersistence
    {
        private readonly IReadOnlyDictionary<string, AnalysisVerdict> _verdicts =
            verdicts.ToDictionary(verdict => verdict.CandidateId, StringComparer.Ordinal);

        public bool IsAvailable => true;

        public IReadOnlyDictionary<string, AnalysisVerdict> LoadVerdicts(
            IReadOnlyCollection<string> candidateIds) =>
            _verdicts
                .Where(pair => candidateIds.Contains(pair.Key, StringComparer.Ordinal))
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

        public IReadOnlyDictionary<EmbeddingCacheKey, StoredEmbedding> LoadEmbeddings(
            IReadOnlyCollection<EmbeddingCacheKey> keys) =>
            new Dictionary<EmbeddingCacheKey, StoredEmbedding>();

        public void SaveEmbeddings(IReadOnlyCollection<StoredEmbedding> embeddings)
        {
        }

        /// <inheritdoc />
        public IReadOnlyDictionary<string, PersistedCandidateFingerprint> LoadCandidateFingerprints(
            IReadOnlyCollection<string> candidateIds) =>
            new Dictionary<string, PersistedCandidateFingerprint>(StringComparer.Ordinal);

        /// <inheritdoc />
        public IReadOnlyDictionary<string, PersistedClaim> LoadClaims(IReadOnlyCollection<string> claimIds) =>
            new Dictionary<string, PersistedClaim>(StringComparer.Ordinal);

        /// <inheritdoc />
        public void SaveCandidateFingerprints(IReadOnlyCollection<PersistedCandidateFingerprint> candidates) =>
            throw new InvalidOperationException("This analysis persistence provider does not store candidate fingerprints.");

        /// <inheritdoc />
        public void SaveClaims(IReadOnlyCollection<PersistedClaim> claims) =>
            throw new InvalidOperationException("This analysis persistence provider does not store claims.");

        /// <inheritdoc />
        public void SaveReviewImport(
            IReadOnlyCollection<PersistedClaim> claims,
            IReadOnlyCollection<PersistedCandidateFingerprint> candidates,
            IReadOnlyCollection<AnalysisVerdict> verdicts) => SaveVerdicts(verdicts);

        /// <inheritdoc />
        public void SaveVerdicts(IReadOnlyCollection<AnalysisVerdict> verdicts) =>
            throw new InvalidOperationException("This analysis persistence provider is read-only for verdicts.");
    }

    private sealed class SemanticMatchGenerator : IEmbeddingGenerator
    {
        public int CallCount { get; private set; }

        public string GetProviderFingerprint(DocsAnalysisEmbeddingConfig config) => "semantic-provider";

        public Task<EmbeddingGenerationResult> GenerateAsync(
            IReadOnlyCollection<EmbeddingCacheKey> keys,
            IReadOnlyCollection<string> inputs,
            DocsAnalysisEmbeddingConfig config,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            Assert.Equal(keys.Count, inputs.Count);
            return Task.FromResult(new EmbeddingGenerationResult(
                keys.Select(key => new StoredEmbedding(key, [1f, 0f])).ToArray(),
                EmbeddingUsage.None));
        }
    }

    private sealed class EmbeddingPersistence : IAnalysisPersistence
    {
        private readonly Dictionary<EmbeddingCacheKey, StoredEmbedding> _embeddings = [];

        public bool IsAvailable => true;
        public List<StoredEmbedding> SavedEmbeddings { get; } = [];

        public IReadOnlyDictionary<string, AnalysisVerdict> LoadVerdicts(
            IReadOnlyCollection<string> candidateIds) =>
            new Dictionary<string, AnalysisVerdict>(StringComparer.Ordinal);

        public IReadOnlyDictionary<EmbeddingCacheKey, StoredEmbedding> LoadEmbeddings(
            IReadOnlyCollection<EmbeddingCacheKey> keys) =>
            keys.Where(_embeddings.ContainsKey).ToDictionary(key => key, key => _embeddings[key]);

        public void SaveEmbeddings(IReadOnlyCollection<StoredEmbedding> embeddings)
        {
            foreach (StoredEmbedding embedding in embeddings)
            {
                SavedEmbeddings.Add(embedding);
                _embeddings[embedding.Key] = embedding;
            }
        }

        /// <inheritdoc />
        public IReadOnlyDictionary<string, PersistedCandidateFingerprint> LoadCandidateFingerprints(
            IReadOnlyCollection<string> candidateIds) =>
            new Dictionary<string, PersistedCandidateFingerprint>(StringComparer.Ordinal);

        /// <inheritdoc />
        public IReadOnlyDictionary<string, PersistedClaim> LoadClaims(IReadOnlyCollection<string> claimIds) =>
            new Dictionary<string, PersistedClaim>(StringComparer.Ordinal);

        /// <inheritdoc />
        public void SaveCandidateFingerprints(IReadOnlyCollection<PersistedCandidateFingerprint> candidates) =>
            throw new InvalidOperationException("This analysis persistence provider does not store candidate fingerprints.");

        /// <inheritdoc />
        public void SaveClaims(IReadOnlyCollection<PersistedClaim> claims) =>
            throw new InvalidOperationException("This analysis persistence provider does not store claims.");

        /// <inheritdoc />
        public void SaveReviewImport(
            IReadOnlyCollection<PersistedClaim> claims,
            IReadOnlyCollection<PersistedCandidateFingerprint> candidates,
            IReadOnlyCollection<AnalysisVerdict> verdicts) => SaveVerdicts(verdicts);

        /// <inheritdoc />
        public void SaveVerdicts(IReadOnlyCollection<AnalysisVerdict> verdicts) =>
            throw new InvalidOperationException("This analysis persistence provider is read-only for verdicts.");
    }

    private sealed record Status(string Value, DocStatus Model)
    {
        public static Status Current { get; } = new("current", DocStatus.Current);
        public static Status Draft { get; } = new("draft", DocStatus.Draft);
    }
}
