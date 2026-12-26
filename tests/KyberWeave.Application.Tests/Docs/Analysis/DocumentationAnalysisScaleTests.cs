using System.Diagnostics.CodeAnalysis;
using System.Collections.ObjectModel;
using System.Diagnostics;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Docs.Analysis;
using KyberWeave.Core.Docs.Analysis.Candidates;
using KyberWeave.Core.Docs.Analysis.Claims;
using KyberWeave.Core.Docs.Analysis.Model;
using KyberWeave.Core.Docs.Graph;
using KyberWeave.Core.Docs.Model;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// Guards the documented default-analysis scale envelope with deterministic data. The
/// algorithmic assertions are the primary regression signal; elapsed time and allocation
/// ceilings are Release-only acceptance checks so debug instrumentation does not make the
/// ordinary inner loop flaky.
/// </summary>
[Collection(ScaleAcceptanceCollection.Name)]
public sealed class DocumentationAnalysisScaleTests(ITestOutputHelper output)
{
    private const int DocumentCount = 1_000;
    private const int ClaimsPerDocument = 10;
    private const int ClaimCount = DocumentCount * ClaimsPerDocument;
    private const int MaximumReviewCandidates = 500;

    [Fact]
    [Trait("Category", "Scale")]
    public async Task AnalyzeDefaultHybridTenThousandClaimsRemainsBoundedAndWithinReleaseEnvelope()
    {
        DocumentSet documents = ScaleCorpus.Create(DocumentCount, ClaimsPerDocument);
        DocGraphProjection graph = DocGraphProjectionBuilder.Build(documents, FakeCodeGraphResolver.WithSymbols());
        DocsAnalysisConfig config = DefaultHybridConfig();
        RecordingCandidateSource graphSource = new RecordingCandidateSource(new GraphClaimCandidateSource());
        RecordingCandidateSource lexicalSource = new RecordingCandidateSource(new SparseLexicalCandidateSource());
        DocumentationAnalyzer analyzer = new DocumentationAnalyzer(
            new ClaimExtractor(),
            [graphSource, lexicalSource],
            embeddingResolver: null,
            persistence: null);

        WarmCandidateGeneration();
        Measurement<DocumentationAnalysisResult> measurement = await MeasureAsync(() => analyzer.AnalyzeAsync(documents, graph, config));
        DocumentationAnalysisResult result = measurement.Value;
        long allPairs = (long)ClaimCount * (ClaimCount - 1) / 2;
        long configuredBound = (long)ClaimCount * config.Search.MaxNeighborsPerClaim;

        long workingSetDelta = measurement.PeakWorkingSetBytes - measurement.BaselineWorkingSetBytes;
        output.WriteLine(
            "Hybrid scale: {0} claims, {1} graph comparisons, {2} lexical comparisons, " +
            "{3} candidates, {4:F3}s, {5:F1} MiB working-set delta (baseline {6:F1} MiB), {7:F1} MiB allocated.",
            result.Metrics.ExtractedClaims,
            result.Metrics.GraphComparisons,
            result.Metrics.LexicalComparisons,
            result.Candidates.Count,
            measurement.Elapsed.TotalSeconds,
            workingSetDelta / 1024d / 1024d,
            measurement.BaselineWorkingSetBytes / 1024d / 1024d,
            measurement.AllocatedBytes / 1024d / 1024d);

        Assert.Equal(ClaimCount, result.Metrics.ExtractedClaims);
        Assert.Equal(DocsAnalysisEmbeddingMode.Off, config.Embeddings.Mode);
        Assert.Equal(0, result.Metrics.EmbeddingComparisons);
        Assert.Equal(0, result.Metrics.EmbeddingCandidates);

        Assert.NotNull(graphSource.LastResult);
        Assert.NotNull(lexicalSource.LastResult);
        Assert.Equal(graphSource.LastResult.ComparisonCount, result.Metrics.GraphComparisons);
        Assert.Equal(lexicalSource.LastResult.ComparisonCount, result.Metrics.LexicalComparisons);
        Assert.Equal(graphSource.LastResult.Pairs.Count, result.Metrics.GraphCandidates);
        Assert.Equal(lexicalSource.LastResult.Pairs.Count, result.Metrics.LexicalCandidates);

        Assert.True(
            result.Metrics.GraphComparisons <= configuredBound,
            $"Graph source performed {result.Metrics.GraphComparisons:N0} comparisons; " +
            $"the configured top-k bound is {configuredBound:N0}.");
        Assert.True(
            result.Metrics.LexicalComparisons <= configuredBound,
            $"Lexical source performed {result.Metrics.LexicalComparisons:N0} comparisons; " +
            $"the deterministic sparse-neighborhood bound is {configuredBound:N0}.");
        Assert.True(
            (long)result.Metrics.GraphComparisons + result.Metrics.LexicalComparisons < allPairs,
            $"Default hybrid analysis approached the {allPairs:N0}-pair all-pairs space.");
        Assert.Equal(MaximumReviewCandidates, result.Candidates.Count);
        Assert.True(graphSource.LastResult.Pairs.Count <= MaximumReviewCandidates);
        Assert.True(lexicalSource.LastResult.Pairs.Count <= MaximumReviewCandidates);
        Assert.True(
            result.Metrics.Truncated,
            "The bounded sources discarded eligible pairs at the 500-candidate review cap, " +
            "so the reported truncation metric must not claim the result was complete.");

#if !DEBUG
        Assert.True(
            measurement.Elapsed < TimeSpan.FromSeconds(10),
            $"Default hybrid analysis took {measurement.Elapsed.TotalSeconds:F3}s; the Release target is under 10s.");
        Assert.True(
            workingSetDelta < 512L * 1024 * 1024,
            $"Default hybrid analysis used {workingSetDelta / 1024d / 1024d:F1} MiB working-set delta; " +
            "the Release target is under 512 MiB.");
#endif
    }

    [Fact]
    [Trait("Category", "Scale")]
    public void HighRecallReportsItsExplicitQuadraticFirstPassAndIsOutsideDefaultSla()
    {
        const int documentsCount = 160;
        DocumentSet documents = ScaleCorpus.Create(documentsCount, claimsPerDocument: 1);
        IReadOnlyList<Claim> claims = Extract(documents);
        DocGraphProjection graph = DocGraphProjectionBuilder.Build(documents, FakeCodeGraphResolver.WithSymbols());
        SparseLexicalCandidateSource source = new SparseLexicalCandidateSource();
        ClaimCandidateSourceRequest hybridRequest = new ClaimCandidateSourceRequest(
            claims,
            graph,
            Search(DocsAnalysisSearchMode.Hybrid));
        ClaimCandidateSourceRequest highRecallRequest = new ClaimCandidateSourceRequest(
            claims,
            graph,
            Search(DocsAnalysisSearchMode.HighRecall));

        ClaimCandidateSourceResult hybrid = source.FindCandidates(hybridRequest);
        ClaimCandidateSourceResult highRecall = source.FindCandidates(highRecallRequest);
        int quadraticFirstPass = documentsCount * (documentsCount - 1) / 2;

        output.WriteLine(
            "High-recall first pass: {0:N0} comparisons versus {1:N0} for hybrid; " +
            "the quadratic pass is intentionally outside the default SLA.",
            highRecall.ComparisonCount,
            hybrid.ComparisonCount);

        Assert.Equal(quadraticFirstPass, highRecall.ComparisonCount);
        Assert.True(highRecall.ComparisonCount > hybrid.ComparisonCount);
        Assert.True(highRecall.Pairs.Count <= highRecallRequest.Search.MaxCandidates);
        Assert.True(
            highRecall.Pairs.Count
            <= claims.Count * highRecallRequest.Search.MaxNeighborsPerClaim);
    }

    private static DocsAnalysisConfig DefaultHybridConfig() => new()
    {
        Statuses = ["current"],
        Search = Search(DocsAnalysisSearchMode.Hybrid),
        Embeddings = DocsAnalysisEmbeddingConfig.ProductDefaults
    };

    private static DocsAnalysisSearchConfig Search(DocsAnalysisSearchMode mode) => new()
    {
        Mode = mode,
        MinClaimTokens = 5,
        LexicalCandidateThreshold = 0.45,
        LexicalDuplicateThreshold = 0.90,
        SemanticCandidateThreshold = 0.78,
        SemanticDuplicateThreshold = 0.92,
        TerminologyContextThreshold = 0.30,
        MaxNeighborsPerClaim = 10,
        MaxCodeNeighbors = 50,
        MaxCandidates = MaximumReviewCandidates
    };

    private static IReadOnlyList<Claim> Extract(DocumentSet documents)
    {
        ClaimExtractor extractor = new ClaimExtractor();
        return documents.Documents
            .SelectMany(document => extractor.Extract(document).Claims)
            .ToArray();
    }

    private static void WarmCandidateGeneration()
    {
        DocumentSet documents = ScaleCorpus.Create(documentCount: 2, claimsPerDocument: 2);
        DocGraphProjection graph = DocGraphProjectionBuilder.Build(documents, FakeCodeGraphResolver.WithSymbols());
        IReadOnlyList<Claim> claims = Extract(documents);
        ClaimCandidateSourceRequest request = new ClaimCandidateSourceRequest(
            claims,
            graph,
            Search(DocsAnalysisSearchMode.Hybrid));
        _ = new GraphClaimCandidateSource().FindCandidates(request);
        _ = new SparseLexicalCandidateSource().FindCandidates(request);
    }

    private static async Task<Measurement<T>> MeasureAsync<T>(Func<Task<T>> action)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using Process process = Process.GetCurrentProcess();
        using CancellationTokenSource samplingCancellation = new CancellationTokenSource();
        CancellationToken cancellationToken = samplingCancellation.Token;
        SamplerState samplerState = new SamplerState(process);

        Task sampler = Task.Run(async () =>
        {
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    samplerState.Sample();
                    // slopwatch-ignore: SW004 5 ms sampling cadence drives the background memory sampler whose samples the scale measurement asserts on
                    await Task.Delay(TimeSpan.FromMilliseconds(5), cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            // slopwatch-ignore: SW003 Sampler task is cancelled when the measurement completes; OperationCanceledException is normal termination
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The measurement completed normally.
            }
        }, cancellationToken);

        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        Stopwatch stopwatch = Stopwatch.StartNew();
        T value = await action();
        stopwatch.Stop();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        await samplingCancellation.CancelAsync();
        await sampler;
        samplerState.Sample();
        return new Measurement<T>(
            value,
            stopwatch.Elapsed,
            samplerState.BaselineWorkingSet,
            samplerState.PeakWorkingSet,
            allocated);
    }

    private sealed class SamplerState(Process process)
    {
        private long _peakWorkingSet = process.WorkingSet64;

        public long BaselineWorkingSet { get; } = process.WorkingSet64;

        public long PeakWorkingSet => Volatile.Read(ref _peakWorkingSet);

        public void Sample()
        {
            process.Refresh();
            InterlockedExtensions.Max(ref _peakWorkingSet, process.WorkingSet64);
        }
    }

    private sealed record Measurement<T>(
        T Value,
        TimeSpan Elapsed,
        long BaselineWorkingSetBytes,
        long PeakWorkingSetBytes,
        long AllocatedBytes);

    private static class InterlockedExtensions
    {
        public static void Max(ref long location, long candidate)
        {
            long current = Volatile.Read(ref location);
            while (candidate > current)
            {
                long observed = Interlocked.CompareExchange(ref location, candidate, current);
                if (observed == current) return;
                current = observed;
            }
        }
    }

    private sealed class RecordingCandidateSource(IClaimCandidateSource inner) : IClaimCandidateSource
    {
        public CandidateSourceKind Kind => inner.Kind;

        public ClaimCandidateSourceResult? LastResult { get; private set; }

        public ClaimCandidateSourceResult FindCandidates(ClaimCandidateSourceRequest request)
        {
            LastResult = inner.FindCandidates(request);
            return LastResult;
        }
    }

    private static class ScaleCorpus
    {
        public static DocumentSet Create(int documentCount, int claimsPerDocument) => new()
        {
            Documents = Enumerable.Range(0, documentCount)
                .Select(documentIndex => Document(documentIndex, claimsPerDocument))
                .ToArray()
        };

        private static DocumentModel Document(int documentIndex, int claimsPerDocument)
        {
            IEnumerable<string> paragraphs = Enumerable.Range(0, claimsPerDocument)
                .Select(claimIndex =>
                    $"Analyzer groupdoc{documentIndex} retains bounded evidence itemclaim{documentIndex * claimsPerDocument + claimIndex} " +
                    "while producing deterministic review candidates.");
            string body = $"## Behavior\n\n{string.Join("\n\n", paragraphs)}\n";
            return new DocumentModel
            {
                RelativePath = $"docs/scale-{documentIndex:D4}.md",
                FilePath = $"/repo/docs/scale-{documentIndex:D4}.md",
                HasFrontmatter = true,
                Frontmatter = new DocumentFrontmatter
                {
                    Id = $"scale-{documentIndex:D4}",
                    Title = $"Scale {documentIndex:D4}",
                    DocType = "reference",
                    Status = "current",
                    Component = $"ScaleComponent{documentIndex:D4}",
                    CodeRefs = new Collection<string>()
                },
                DocType = DocType.Reference,
                Status = DocStatus.Current,
                Body = body,
                RawMarkdown = body,
                BodyStartLine = 1
            };
        }
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
// slopwatch-ignore: SW002 CA1711 suppressed because xUnit CollectionDefinition classes are conventionally named with the Collection suffix
[SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification = "xUnit collection definitions are named <Name>Collection by convention; "
        + "the suffix is the framework idiom, not a claim to be a collection type.")]
public sealed class ScaleAcceptanceCollection
{
    public const string Name = "Documentation analysis scale acceptance";
}
