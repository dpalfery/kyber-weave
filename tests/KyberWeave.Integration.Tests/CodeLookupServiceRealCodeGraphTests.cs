using System.Globalization;
using System.Text.RegularExpressions;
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

    private const string FirstJobSource = "public class Job { public int Status { get; set; } }\n";

    private const string SecondJobSource = "public class Job { public string Name { get; set; } }\n";

    private const string JobServiceContractSource = "public interface IJobService { void SetStatus(Job job); }\n";

    private const string JobServiceSource =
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
        + "}\n";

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
        AssertAnswer(
            "callers of a type only named as a type argument",
            registered,
            "\ncallers: none linked by the index\nnot in the list above, found by text search for 'JobService':\n"
            + Registration
            + "\nText search of .cs, .razor, .cshtml, .xaml, .axaml files: 1 more line(s) in 1 file(s) name 'JobService'");
        Assert.Single(Regex.Matches(registered, Regex.Escape(Registration)));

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

    /// <summary>
    /// CodeGraph answers a type with its member list and cuts an answer over 15,000 characters. Neither may
    /// reach a caller as a tool failure, or as source that stops early without saying so.
    /// </summary>
    [Fact]
    public async Task ReadGivesTheWholeSourceOfATypeAndOfALongMethod()
    {
        using TempDirectory temp = new();
        await RequireCodeGraphAsync(temp.Path);
        string repositoryRoot = await CreateIndexedFixtureAsync(temp.Path);
        string generated = "public class Generated\n{\n    public void Fill()\n    {\n"
            + string.Concat(Enumerable.Range(1, 380).Select(index =>
                string.Create(CultureInfo.InvariantCulture, $"        System.Console.WriteLine({index:D5});\n")))
            + "    }\n}\n";
        await File.WriteAllTextAsync(Path.Combine(repositoryRoot, "src", "Generated.cs"), generated);
        await RunAsync(repositoryRoot, "codegraph", "sync", "-q", repositoryRoot);

        CodeLookupService service = new(
            repositoryRoot,
            new StubQueryService(repositoryRoot),
            new CodeGraphCliAdapter(DocsPorts.Process),
            DocsPorts.Disk,
            DocsPorts.Process);

        string type = await service.ReadSymbolAsync("JobService", file: null, CodeLookupService.DefaultCharBudget);
        AssertAnswer("read a class", type, "**Location:** src/JobService.cs:1\n\n" + Fenced(JobServiceSource));

        string contract = await service.ReadSymbolAsync("IJobService", file: null, CodeLookupService.DefaultCharBudget);
        AssertAnswer("read an interface", contract, "**Location:** src/IJobService.cs:1\n\n" + Fenced(JobServiceContractSource));

        // CodeGraph chooses which of the two to answer with; the source must be the one of the file it names.
        string ambiguous = await service.ReadSymbolAsync("Job", file: null, CodeLookupService.DefaultCharBudget);
        (string shown, string other, string source) = ambiguous.Contains($"**Location:** {FirstJobDefinition}\n", StringComparison.Ordinal)
            ? (FirstJobDefinition, SecondJobDefinition, FirstJobSource)
            : (SecondJobDefinition, FirstJobDefinition, SecondJobSource);
        AssertAnswer(
            "read one of two classes",
            ambiguous,
            $"**Location:** {shown}\nAlso defined at {other}; pass file to read one in another file.\n\n{Fenced(source)}");

        string method = await service.ReadSymbolAsync("Generated.Fill", file: null, CodeLookupService.MaxCharBudget);
        AssertAnswer("read a long method", method, Fenced(generated, firstLine: 3, lastLine: 385), CodeLookupService.MaxCharBudget);

        string large = await service.ReadSymbolAsync("Generated", file: null, CodeLookupService.DefaultCharBudget);
        AssertAnswer("read a class over the budget", large, "- Fill (method):3");
        Match hint = Regex.Match(large, "pass charBudget (?<budget>[0-9]+) for all of it, or read one member, for example symbol '(?<symbol>[^']+)'");
        Assert.True(hint.Success, large);

        string member = await service.ReadSymbolAsync(
            hint.Groups["symbol"].Value, file: null, CodeLookupService.DefaultCharBudget);
        AssertAnswer("read the member the hint names", member, "3\t    public void Fill()");

        int hinted = int.Parse(hint.Groups["budget"].Value, CultureInfo.InvariantCulture);
        string whole = await service.ReadSymbolAsync("Generated", file: null, hinted);
        AssertAnswer("read the whole class at the budget the hint names", whole, Fenced(generated), hinted);
    }

    /// <summary>
    /// The callers hint says a qualified name chooses between definitions in one file. That holds only while
    /// CodeGraph lists the overloads of one type in one file as one definition.
    /// </summary>
    [Fact]
    public async Task CallersOfAnAmbiguousNameCanBeNarrowedToEachDefinitionByItsQualifiedName()
    {
        using TempDirectory temp = new();
        await RequireCodeGraphAsync(temp.Path);
        string repositoryRoot = await CreateIndexedFixtureAsync(temp.Path);
        await File.WriteAllTextAsync(
            Path.Combine(repositoryRoot, "src", "Gates.cs"),
            "public class FirstGate\n{\n    public void Open() { }\n    public void Open(int count) { }\n"
            + "    public void UseFirstGate()\n    {\n        Open();\n    }\n}\n"
            + "public class SecondGate\n{\n    public void Open() { }\n"
            + "    public void UseSecondGate()\n    {\n        Open();\n    }\n}\n");
        await RunAsync(repositoryRoot, "codegraph", "sync", "-q", repositoryRoot);

        CodeLookupService service = new(
            repositoryRoot,
            new StubQueryService(repositoryRoot),
            new CodeGraphCliAdapter(DocsPorts.Process),
            DocsPorts.Disk,
            DocsPorts.Process);

        string both = await service.CallersAsync("Open", file: null, limit: 20, CodeLookupService.DefaultCharBudget);
        AssertAnswer("callers of an ambiguous name", both, "pass one of the qualified names below");
        string[] names = [.. Regex.Matches(both, "^definition: (?<name>\\S+)", RegexOptions.Multiline).Select(match => match.Groups["name"].Value)];
        Assert.Equal(["FirstGate::Open", "SecondGate::Open"], names);

        foreach (string name in names)
        {
            string one = await service.CallersAsync(name, file: null, limit: 20, CodeLookupService.DefaultCharBudget);
            AssertAnswer("callers of a qualified name", one, $"definition: {name} ");
            Assert.DoesNotContain("ambiguous", one, StringComparison.Ordinal);
            string gate = name.Split("::")[0];
            Assert.Equal([gate, $"Use{gate}"], Regex.Matches(one, "(Use)?(First|Second)Gate").Select(match => match.Value));
        }
    }

    /// <summary>
    /// CodeGraph matches a file by any ending of its path, so the name of a file at the repository root also matches
    /// a file of that name in a folder and a file whose name ends with it.
    /// </summary>
    [Fact]
    public async Task CallersAndImpactCanBeNarrowedToAFileAtTheRepositoryRoot()
    {
        using TempDirectory temp = new();
        await RequireCodeGraphAsync(temp.Path);
        string repositoryRoot = await CreateIndexedFixtureAsync(temp.Path);
        foreach ((string file, string type) in new[] { ("Gate.cs", "RootGate"), ("src/Gate.cs", "NestedGate"), ("src/BigGate.cs", "BigGate") })
        {
            await File.WriteAllTextAsync(
                Path.Combine(repositoryRoot, file),
                $"public class {type}\n{{\n    public void Open() {{ }}\n    public void Use{type}()\n    {{\n        Open();\n    }}\n}}\n");
        }

        await RunAsync(repositoryRoot, "codegraph", "sync", "-q", repositoryRoot);

        CodeLookupService service = new(
            repositoryRoot,
            new StubQueryService(repositoryRoot),
            new CodeGraphCliAdapter(DocsPorts.Process),
            DocsPorts.Disk,
            DocsPorts.Process);

        foreach ((string file, string used) in new[] { ("Gate.cs", "UseRootGate"), ("src/Gate.cs", "UseNestedGate") })
        {
            string callers = await service.CallersAsync("Open", file, limit: 20, CodeLookupService.DefaultCharBudget);
            string impact = await service.ImpactAsync("Open", file, depth: 1, CodeLookupService.DefaultCharBudget);

            foreach ((string tool, string answer) in new[] { ("callers", callers), ("impact", impact) })
            {
                AssertAnswer($"{tool} in {file}", answer, $"method {used} — {file}:4");
                Assert.Equal([used], Regex.Matches(answer, "Use(Root|Nested|Big)Gate").Select(match => match.Value));
            }
        }
    }

    /// <summary>The source as the read tool answers it: the numbered lines of a file, all of them unless bounded.</summary>
    private static string Fenced(string file, int firstLine = 1, int? lastLine = null)
    {
        string[] lines = file.TrimEnd('\n').Split('\n')[(firstLine - 1)..(lastLine ?? ^0)];
        return "```csharp\n"
            + string.Concat(lines.Select((line, index) => string.Create(CultureInfo.InvariantCulture, $"{firstLine + index}\t{line}\n")))
            + "```";
    }

    private static void AssertAnswer(
        string tool,
        string answer,
        string expected,
        int charBudget = CodeLookupService.DefaultCharBudget)
    {
        Assert.True(
            answer.Length <= charBudget,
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

        await File.WriteAllTextAsync(Path.Combine(repositoryRoot, "src", "Job.cs"), FirstJobSource);
        await File.WriteAllTextAsync(Path.Combine(repositoryRoot, "src", "IJobService.cs"), JobServiceContractSource);
        await File.WriteAllTextAsync(Path.Combine(repositoryRoot, "src", "JobService.cs"), JobServiceSource);
        await File.WriteAllTextAsync(
            Path.Combine(repositoryRoot, "src", "Startup.cs"),
            "public class Startup\n"
            + "{\n"
            + "    public void Add(Services services) => services.AddSingleton<IJobService, JobService>();\n"
            + "}\n");
        await File.WriteAllTextAsync(Path.Combine(repositoryRoot, "other", "Job.cs"), SecondJobSource);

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
