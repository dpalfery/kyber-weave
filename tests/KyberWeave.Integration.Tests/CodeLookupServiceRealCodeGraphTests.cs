using KyberWeave.Contracts.Services;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Docs.Code;
using KyberWeave.Data.CodeGraph;
using KyberWeave.Domain.Processes;
using Xunit;

namespace KyberWeave.Integration.Tests;

/// <summary>
/// All six narrow code tools against a real <c>codegraph</c> command line, over a small fixture
/// indexed for the test. It proves the argv a caller actually has on PATH answers find, callers,
/// read, impact, trace and writes in the documented budget, which a scripted child cannot show.
/// </summary>
/// <remarks>
/// The fixture is built in the test's own temp root, so it runs in CI where the checkout has no
/// <c>.codegraph/</c> index. It is skipped only when <c>codegraph</c> is not on PATH and
/// <c>KW_REQUIRE_CODEGRAPH</c> is not <c>1</c>; CI sets that variable, so a missing CLI fails
/// instead of quietly turning the test green. Unit tests cover the parsing over fixtures; this
/// covers the real CLI's output shape.
/// </remarks>
public sealed class CodeLookupServiceRealCodeGraphTests
{
    private const string RequiredVariable = "KW_REQUIRE_CODEGRAPH";

    /// <summary>The definition of <c>SetStatus</c> in the fixture.</summary>
    private const string SetStatusDefinition = "src/JobService.cs:3";

    /// <summary>The <c>Run</c> caller of <c>SetStatus</c> in the fixture.</summary>
    private const string SetStatusCaller = "src/JobService.cs:9";

    /// <summary>The definition of the private <c>Broadcast</c> the traced call path ends on.</summary>
    private const string BroadcastDefinition = "src/JobService.cs:11";

    /// <summary>The line that writes <c>Status</c> through a receiver naming <c>Job</c>.</summary>
    private const string StatusWrite = "src/JobService.cs:5";

    /// <summary>The line that names <c>JobService</c> only as a type argument, which CodeGraph does not link.</summary>
    private const string Registration = "src/Startup.cs:3  public void Add(Services services) => services.AddSingleton<IJobService, JobService>();";

    /// <summary>Both <c>Job</c> classes, which exercise an ambiguous name.</summary>
    private const string FirstJobDefinition = "src/Job.cs:1";

    private const string SecondJobDefinition = "other/Job.cs:1";

    [Fact]
    public async Task AllSixCodeToolsAnswerFromAFreshlyIndexedFixture()
    {
        using TempDirectory temp = new();
        await RequireCodeGraphAsync(temp.Path);
        string repositoryRoot = await CreateIndexedFixtureAsync(temp.Path);

        CodeLookupService service = new(
            repositoryRoot,
            new StubQueryService(repositoryRoot),
            new CodeGraphCliAdapter(DocsPorts.Process),
            DocsPorts.Disk,
            DocsPorts.Process);

        string find = await service.FindSymbolAsync(
            "Job", kind: null, limit: 20, charBudget: CodeLookupService.DefaultCharBudget);
        AssertAnswer("find", find, FirstJobDefinition);
        Assert.Contains(SecondJobDefinition, find, StringComparison.Ordinal);

        string callers = await service.CallersAsync(
            "SetStatus", file: null, limit: 20, charBudget: CodeLookupService.DefaultCharBudget);
        AssertAnswer("callers", callers, SetStatusCaller);

        string registered = await service.CallersAsync(
            "JobService", file: null, limit: 20, charBudget: CodeLookupService.DefaultCharBudget);
        AssertAnswer("callers of a type only named as a type argument", registered, Registration);
        Assert.Contains("callers: none linked by the index", registered, StringComparison.Ordinal);
        Assert.Contains("not in the list above, found by text search for 'JobService':", registered, StringComparison.Ordinal);

        // SetStatus is called on a line the index links, so the text search must not list that line again.
        Assert.DoesNotContain("src/JobService.cs:9  ", callers, StringComparison.Ordinal);

        string bareNameRead = await service.ReadSymbolAsync(
            "SetStatus", file: "JobService.cs", charBudget: CodeLookupService.DefaultCharBudget);
        AssertAnswer("read by bare file name", bareNameRead, SetStatusDefinition);

        string pathRead = await service.ReadSymbolAsync(
            "SetStatus", file: "src/JobService.cs", charBudget: CodeLookupService.DefaultCharBudget);
        AssertAnswer("read by path", pathRead, SetStatusDefinition);

        string impact = await service.ImpactAsync(
            "Job", file: null, depth: 2, charBudget: CodeLookupService.DefaultCharBudget);
        AssertAnswer("impact", impact, SetStatusDefinition);
        Assert.Contains("documents:\nnone", impact, StringComparison.Ordinal);

        string trace = await service.TraceCallPathAsync(
            ["SetStatus", "Broadcast"], charBudget: CodeLookupService.DefaultCharBudget);
        AssertAnswer("trace", trace, BroadcastDefinition);

        string writes = await service.WritesAsync(
            "Status", type: "Job", charBudget: CodeLookupService.DefaultCharBudget);
        AssertAnswer("writes", writes, StatusWrite);
    }

    private static void AssertAnswer(string tool, string answer, string expected)
    {
        Assert.True(
            answer.Length <= CodeLookupService.DefaultCharBudget,
            $"the {tool} answer was {answer.Length} characters");
        Assert.DoesNotContain(ReturnStatus.ToolFailureLine, answer, StringComparison.Ordinal);
        Assert.Contains(expected, answer, StringComparison.Ordinal);
    }

    /// <summary>
    /// Skips when the CLI is absent, unless the run requires it: then a missing CLI is a failure, so
    /// CI cannot report a green test that ran no real command.
    /// </summary>
    private static async Task RequireCodeGraphAsync(string workingDirectory)
    {
        bool runs;
        try
        {
            ProcessRunResult result = await DocsPorts.Process.RunAsync(
                new ProcessRunRequest
                {
                    Program = "codegraph",
                    Arguments = ["--version"],
                    WorkingDirectory = workingDirectory,
                    Timeout = TimeSpan.FromSeconds(30)
                });
            runs = result.ExitCode == 0;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            runs = false;
        }

        if (runs) return;

        if (string.Equals(
                Environment.GetEnvironmentVariable(RequiredVariable), "1", StringComparison.Ordinal))
        {
            Assert.Fail(
                $"The codegraph CLI is not on PATH, but {RequiredVariable}=1 requires this test to run " +
                "the real command line. Install it with: npm install --global @colbymchenry/codegraph@1.6.7");
        }

        Assert.Skip("The codegraph CLI is not on PATH, so the real command line cannot be exercised.");
    }

    /// <summary>
    /// Builds a tiny C# checkout and indexes it: two files that declare <c>Job</c> (an ambiguous
    /// name), an interface, and a service whose method writes <c>Job.Status</c> and calls a private
    /// method, with a second method calling it.
    /// </summary>
    private static async Task<string> CreateIndexedFixtureAsync(string parent)
    {
        string repositoryRoot = Path.Combine(parent, "fixture");
        Directory.CreateDirectory(Path.Combine(repositoryRoot, "src"));
        Directory.CreateDirectory(Path.Combine(repositoryRoot, "other"));

        await File.WriteAllTextAsync(
            Path.Combine(repositoryRoot, "src", "Job.cs"),
            "public class Job { public int Status { get; set; } }\n");
        await File.WriteAllTextAsync(
            Path.Combine(repositoryRoot, "src", "IJobService.cs"),
            "public interface IJobService { void SetStatus(Job job); }\n");
        await File.WriteAllTextAsync(
            Path.Combine(repositoryRoot, "src", "JobService.cs"),
            "public class JobService : IJobService\n"
            + "{\n"
            + "    public void SetStatus(Job job)\n"
            + "    {\n"
            + "        job.Status = 2;\n"
            + "        Broadcast();\n"
            + "    }\n"
            + "\n"
            + "    public void Run(Job job) => SetStatus(job);\n"
            + "\n"
            + "    private void Broadcast() { }\n"
            + "}\n");
        await File.WriteAllTextAsync(
            Path.Combine(repositoryRoot, "src", "Startup.cs"),
            "public class Startup\n"
            + "{\n"
            + "    public void Add(Services services) => services.AddSingleton<IJobService, JobService>();\n"
            + "}\n");
        await File.WriteAllTextAsync(
            Path.Combine(repositoryRoot, "other", "Job.cs"),
            "public class Job { public string Name { get; set; } }\n");

        await RunAsync(repositoryRoot, "git", "init", "-q", "-b", "main");
        // Staged files are tracked, so the writes tool's git grep fallback can see them.
        await RunAsync(repositoryRoot, "git", "add", "-A");
        await RunAsync(repositoryRoot, "codegraph", "init", ".");
        return repositoryRoot;
    }

    private static async Task RunAsync(string workingDirectory, string program, params string[] arguments)
    {
        ProcessRunResult result = await DocsPorts.Process.RunAsync(
            new ProcessRunRequest
            {
                Program = program,
                Arguments = arguments,
                WorkingDirectory = workingDirectory,
                Timeout = TimeSpan.FromSeconds(120)
            });
        Assert.True(
            result.ExitCode == 0,
            $"{program} {string.Join(' ', arguments)} exited with code {result.ExitCode}: " +
            $"{result.StandardError}{result.StandardOutput}");
    }

    /// <summary>
    /// The provenance line every response leads with, and an empty document join for impact: the
    /// documents half is not what this test exercises.
    /// </summary>
    private sealed class StubQueryService(string root) : IDocsQueryService
    {
        public Task<string> ProvenanceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult($"provenance: root={root}");

        public Task<string> ForSymbolAsync(string symbol, CancellationToken cancellationToken = default) =>
            Task.FromResult($"No documents cite '{symbol}'.");

        public Task<string> ExploreAsync(string query, string? cursor, CancellationToken cancellationToken = default) =>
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
