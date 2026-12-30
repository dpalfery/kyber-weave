using System.ComponentModel;
using System.Diagnostics;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.CodeGraph;
using KyberWeave.Core.Processes;
using KyberWeave.Data.CodeGraph;
using KyberWeave.Domain.Processes;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>The CodeGraph reader over an in-memory checkout and a scripted <c>sqlite3</c>; the real executable is proven by the integration tests.</summary>
public sealed class CodeGraphResolverAdapterSeamTests
{
    private const char Sep = '\u001f';

    private readonly InMemoryFileSystem _files = new();

    private string WorkingDirectory => Path.Combine(_files.Root, "work");

    private string Root => Path.Combine(WorkingDirectory, "repo");

    private string Database => Path.Combine(Root, ".codegraph", "codegraph.db");

    [Fact]
    public async Task AnIndexThatIsThereIsReadOnceAndAnswersSymbolRouteAndPathQueries()
    {
        Index();
        ScriptedProcessExecutor sqlite = new(_ => Output(
            Line("node", "n1", "class", "Widget", "Shop.Widget", "src/Widget.cs", "csharp", "3", "9"),
            Line("node", "n2", "route", "GET /api/widgets", "", "src/Api.cs", "csharp", "5", "5"),
            Line("edge", "n2", "n1", "calls", "", "", "", "", "")));

        CodeGraphResolverAdapter graph = await OpenAsync(sqlite, Database);

        Assert.True(graph.IsAvailable);
        Assert.Equal("Widget", Assert.Single(graph.ResolveSymbol("Shop.Widget")).Name);
        Assert.Equal("n2", Assert.Single(graph.ResolveRoute("GET /api/widgets")).Id);
        Assert.True(graph.HasFilesUnder("src"));
        Assert.False(graph.HasFilesUnder("docs"));
        Assert.Single(graph.GetEdges(["n1", "n2"], maxDegree: 5));
        ProcessStartInfo call = Assert.Single(sqlite.CallsTo("sqlite3"));
        Assert.Contains(Database, call.ArgumentList);
        Assert.Equal(TimeSpan.FromSeconds(60), Assert.Single(sqlite.Timeouts));
    }

    [Fact]
    public async Task TheIndexIsReadWithACapSizedForAWholeIndexDump()
    {
        // The dump carries every node and every approved edge; it is tens of megabytes on a real
        // repository, so the shared 4 MB default would reject it before the adapter saw a line.
        Index();
        ScriptedProcessRunner sqlite = new();
        _ = sqlite.Script("sqlite3", OutputRun(
            Line("node", "n1", "class", "Widget", "Shop.Widget", "src/Widget.cs", "csharp", "3", "9")));

        _ = await OpenAsync(sqlite, Database);

        ProcessRunRequest request = Assert.Single(sqlite.Calls);
        Assert.Equal(512L * 1024 * 1024, request.MaxOutputBytes);
    }

    [Fact]
    public async Task AnIndexDumpOverTheReadCapMakesTheIndexUnavailableAndNamesTheCap()
    {
        Index();
        ScriptedProcessRunner sqlite = new();
        _ = sqlite.Throws("sqlite3", new OutputLimitExceededException("The process output exceeded the limit."));

        CodeGraphResolverAdapter graph = await OpenAsync(sqlite, Database);

        Assert.False(graph.IsAvailable);
        Assert.Contains("536870912", graph.UnavailableReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingIndexIsUnavailableAndSqliteIsNeverStarted()
    {
        ScriptedProcessExecutor sqlite = new(_ => Output());

        CodeGraphResolverAdapter graph = await OpenAsync(sqlite, Database);

        Assert.False(graph.IsAvailable);
        Assert.Contains(Database, graph.UnavailableReason, StringComparison.Ordinal);
        Assert.Empty(sqlite.Calls);
        Assert.Empty(graph.ResolveSymbol("Widget"));
    }

    [Fact]
    public async Task ARelativeIndexPathIsResolvedAgainstTheWorkingDirectory()
    {
        Index();
        ScriptedProcessExecutor sqlite = new(_ => Output());

        CodeGraphResolverAdapter graph = await OpenAsync(
            sqlite,
            ".codegraph/codegraph.db",
            currentDirectory: Root);

        Assert.Equal(Database, graph.DatabasePath);
        Assert.True(graph.IsAvailable);
    }

    [Fact]
    public async Task ASqliteThatFailsMakesTheIndexUnavailableAndSaysWhy()
    {
        Index();
        ScriptedProcessExecutor sqlite = new(_ => new ProcessResult(1, "", "no such table: nodes"));

        CodeGraphResolverAdapter graph = await OpenAsync(sqlite, Database);

        Assert.False(graph.IsAvailable);
        Assert.Contains("exit 1", graph.UnavailableReason, StringComparison.Ordinal);
        Assert.Contains("no such table: nodes", graph.UnavailableReason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(typeof(Win32Exception))]
    [InlineData(typeof(TimeoutException))]
    public async Task ASqliteThatCannotRunOrHangsMakesTheIndexUnavailable(Type failure)
    {
        Index();
        ScriptedProcessExecutor sqlite = new(_ => throw (Exception)Activator.CreateInstance(failure)!);

        CodeGraphResolverAdapter graph = await OpenAsync(sqlite, Database);

        Assert.False(graph.IsAvailable);
        Assert.NotNull(graph.UnavailableReason);
    }

    [Fact]
    public async Task TheRecordedCommitAndPerFileStateComeFromASeparateRead()
    {
        Index();
        ScriptedProcessExecutor sqlite = new(call => call.ArgumentList[^1].Contains("project_metadata", StringComparison.Ordinal)
            ? Output(Line("file", "src/A.cs", "1700", "4"), Line("meta", "indexed_at_commit", "abc123", ""))
            : Output());
        CodeGraphResolverAdapter graph = await OpenAsync(sqlite, Database);

        (string? commit, IReadOnlyDictionary<string, (long ModifiedMilliseconds, int NodeCount)> files) = await graph.ReadStalenessFactsAsync(CancellationToken.None);

        Assert.Equal("abc123", commit);
        Assert.Equal((1700L, 4), files["src/A.cs"]);
        Assert.Equal(2, sqlite.CallsTo("sqlite3").Count());
    }

    [Fact]
    public async Task CreateAsyncReadsTheIndexWithoutBlocking()
    {
        Index();
        ScriptedProcessRunner sqlite = new();
        _ = sqlite.Script("sqlite3", OutputRun(
            Line("node", "n1", "class", "Widget", "Shop.Widget", "src/Widget.cs", "csharp", "3", "9"),
            Line("edge", "n1", "n1", "calls", "", "", "", "", "")));

        CodeGraphResolverAdapter graph = await OpenAsync(sqlite, Database);

        Assert.True(graph.IsAvailable);
        Assert.Equal("Widget", Assert.Single(graph.ResolveSymbol("Shop.Widget")).Name);
        Assert.Single(sqlite.Calls);
    }

    [Fact]
    public async Task ThePortsFactoryReadsTheIndexWithoutBlocking()
    {
        Index();
        ScriptedProcessRunner sqlite = new();
        _ = sqlite.Script("sqlite3", OutputRun(Line("node", "n1", "class", "Widget", "Shop.Widget", "src/Widget.cs", "csharp", "3", "9")));
        FakePathResolver paths = new(_files);
        CodeGraphPortsFactory factory = new(
            _files,
            paths,
            new FakeProcessEnvironment(currentDirectory: WorkingDirectory),
            sqlite,
            new CodeGraphIndexStaleness(_files, sqlite));

        ICodeGraphPorts ports = await factory.ForRepositoryAsync(Root, CancellationToken.None);

        Assert.True(((CodeGraphResolverAdapter)ports.Resolver).IsAvailable);
        Assert.Equal("Widget", Assert.Single(ports.Resolver.ResolveSymbol("Shop.Widget")).Name);
    }

    private void Index()
    {
        _files.CreateDirectory(Path.Combine(Root, ".codegraph"));
        _files.WriteAllText(Database, "index");
    }

    private CodeGraphResolverAdapter Open(ScriptedProcessExecutor sqlite, string path, string? currentDirectory = null)
    {
        FakePathResolver paths = new(_files);
        return new CodeGraphResolverAdapter(
            path,
            _files,
            paths,
            new FakeProcessEnvironment(currentDirectory: currentDirectory ?? WorkingDirectory),
            sqlite,
            new CodeGraphIndexStaleness(_files, new ScriptedProcessRunner()));
    }

    private async Task<CodeGraphResolverAdapter> OpenAsync(
        IProcessRunner sqlite,
        string path,
        string? currentDirectory = null)
    {
        FakePathResolver paths = new(_files);
        return await CodeGraphResolverAdapter.CreateAsync(
            path,
            _files,
            paths,
            new FakeProcessEnvironment(currentDirectory: currentDirectory ?? WorkingDirectory),
            sqlite,
            new CodeGraphIndexStaleness(_files, sqlite),
            CancellationToken.None);
    }

    private static ProcessResult Output(params string[] lines) => new(0, string.Join('\n', lines), string.Empty);

    private static ProcessRunResult OutputRun(params string[] lines) =>
        new(0, string.Join('\n', lines), TimedOut: false)
        {
            StandardOutput = string.Join('\n', lines),
            StandardError = string.Empty
        };

    private static string Line(params string[] fields) => string.Join(Sep, fields);
}
