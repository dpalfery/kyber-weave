using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Docs.Code;
using KyberWeave.Data.CodeGraph;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Integration.Tests;

/// <summary>
/// The narrow code tools against this repository's own real CodeGraph index. It proves the command line a caller
/// actually has on PATH answers the find and callers questions in the documented budget and names the file the
/// symbol lives in, which a scripted child cannot show.
/// </summary>
/// <remarks>
/// Skipped, never weakened, when <c>codegraph</c> is not on PATH or this checkout has no <c>.codegraph/</c>.
/// Unit tests cover the parsing over fixtures; this covers the real CLI's output shape.
/// </remarks>
public sealed class CodeLookupServiceRealCodeGraphTests
{
    private const string Symbol = "ComputeTopicConfidence";
    private const string SourceFile = "DocumentIndex.Explore.cs";

    [Fact]
    public async Task FindAndCallersAnswerFromThisRepositorysIndexWithinTheDefaultBudget()
    {
        string root = KyberWeaveTestPaths.ToolRoot;
        if (!Directory.Exists(Path.Combine(root, ".codegraph")))
            Assert.Skip("This checkout has no .codegraph/ index; run kyber-weave doctor --ensure . first.");

        if (!await CodeGraphRunsAsync(root))
            Assert.Skip("The codegraph CLI is not on PATH, so the real command line cannot be exercised.");

        CodeLookupService service = new(
            root,
            new ProvenanceOnlyQuery(root),
            new CodeGraphCliAdapter(DocsPorts.Process),
            DocsPorts.Disk,
            DocsPorts.Process);

        string find = await service.FindSymbolAsync(Symbol, kind: null, limit: 20, charBudget: CodeLookupService.DefaultCharBudget);
        string callers = await service.CallersAsync(Symbol, file: null, limit: 20, charBudget: CodeLookupService.DefaultCharBudget);

        Assert.True(find.Length < 4000, $"the find answer was {find.Length} characters");
        Assert.True(callers.Length < 4000, $"the callers answer was {callers.Length} characters");
        Assert.Contains(SourceFile, find, StringComparison.Ordinal);
        Assert.Contains(SourceFile, callers, StringComparison.Ordinal);
    }

    private static async Task<bool> CodeGraphRunsAsync(string root)
    {
        try
        {
            ProcessRunResult result = await DocsPorts.Process.RunAsync(
                new ProcessRunRequest
                {
                    Program = "codegraph",
                    Arguments = ["--version"],
                    WorkingDirectory = root,
                    Timeout = TimeSpan.FromSeconds(30)
                });
            return result.ExitCode == 0;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>The provenance line the tools lead with; the real corpus index is irrelevant to a code lookup test.</summary>
    private sealed class ProvenanceOnlyQuery(string root) : IDocsQueryService
    {
        public Task<string> ProvenanceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult($"provenance: root={root}");

        public Task<string> ExploreAsync(string query, string? cursor, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> ForSymbolAsync(string symbol, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> AnalysisCandidatesAsync(
            string? kind,
            string? cursor,
            int limit,
            int charBudget,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> GlossaryAsync(string term, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> DocsValidateAsync(
            bool mergeReady,
            string baseRef,
            int charBudget,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> DocsDriftAsync(int charBudget, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> DocsStatusAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> AgentCodingStandardsAsync(
            string technology,
            string? topic,
            int charBudget,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> LoadSkillAsync(string name, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
