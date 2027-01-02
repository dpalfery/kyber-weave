using System.Globalization;
using KyberWeave.Application.Review.Tools;
using KyberWeave.Core.Configuration;
using KyberWeave.Data.Hooks;
using KyberWeave.Domain.Processes;
using KyberWeave.Domain.Review.Skeptic;
using KyberWeave.Tests.Processes;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace KyberWeave.Integration.Tests;

/// <summary>Git hands out the code of a commit without touching the repository, and a real program that never ends does not block a review.</summary>
public sealed class AnalysisToolTests : IDisposable
{
    private const string Report =
        """{"version":"2.1.0","runs":[{"tool":{"driver":{"name":"Lint"}},"results":[{"ruleId":"R","message":{"text":"bad"}}]}]}""";

    private readonly string _root = Directory.CreateTempSubdirectory("kw-analysis-tool-").FullName;
    private readonly PhysicalFileSystem _disk = new();
    private readonly KernelProcessRunner _programs = new();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("", "src/a.cs")]
    [InlineData("src", "a.cs")]
    public async Task ACommitIsCopiedWithoutTouchingTheRepository(string folder, string file)
    {
        string repository = Path.Combine(_root, "repository");
        TestGitRepositoryTemplate.CreateReviewGatesAgentRepository(repository);
        string changed = Path.Combine(repository, "src", "a.cs");
        byte[] committed = await File.ReadAllBytesAsync(changed, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(changed, "changed", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(repository, "src", "new.cs"), "new", TestContext.Current.CancellationToken);
        await GitAsync(repository, "add", "src/new.cs");
        string before = await GitAsync(repository, "status", "--porcelain");
        string copy = Path.Combine(_root, "copy");

        string? problem = await new CommitCopy(_disk, _programs).MakeAsync(Path.Combine(repository, folder), "HEAD", copy, TestContext.Current.CancellationToken);

        Assert.Null(problem);
        Assert.Equal(committed, await File.ReadAllBytesAsync(Path.Combine(copy, file), TestContext.Current.CancellationToken));
        Assert.Empty(Directory.EnumerateFiles(copy, "new.cs", SearchOption.AllDirectories));
        Assert.Equal(before, await GitAsync(repository, "status", "--porcelain"));
        Assert.Equal("changed", await File.ReadAllTextAsync(changed, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ACommitThatIsNotThereIsAProblem()
    {
        string repository = Path.Combine(_root, "repository");
        TestGitRepositoryTemplate.CreateReviewGatesAgentRepository(repository);

        string? problem = await new CommitCopy(_disk, _programs).MakeAsync(repository, "nowhere", Path.Combine(_root, "copy"), TestContext.Current.CancellationToken);

        Assert.StartsWith("git could not copy the files of the commit (fatal:", problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Report, 300, true)]
    [InlineData("{", 3, false)]
    public async Task AProgramThatNeverEndsIsStoppedAndCountsOnlyWithACompleteReport(string report, int limit, bool counts)
    {
        string copy = Path.Combine(_root, "after");
        Directory.CreateDirectory(copy);
        FakeTimeProvider time = new();
        ReviewTool tool = new("lint", ["dotnet", ProcessProbeProgram.AssemblyPath, ProcessProbeProgram.Stay, "{report}", report]) { TimeoutSeconds = limit };

        Task<ToolRun> run = new AnalysisToolRunner(_disk, _programs, time).RunAsync(tool, copy, TestContext.Current.CancellationToken);
        while (!run.IsCompleted)
        {
            // The program is real and the clock is not, so the ten seconds of waiting pass at once.
            time.Advance(TimeSpan.FromSeconds(1));
            // slopwatch-ignore: SW004 the real program needs some real time between two steps of the clock that is not real
            await Task.WhenAny(run, Task.Delay(20, TestContext.Current.CancellationToken));
        }

        ToolRun ended = await run;
        Assert.Equal((counts, counts), (ended.WasStopped, ended.Reading?.Results.Count == 1));
        Assert.Equal(counts ? null : "it was not done after 3 seconds", ended.Problem);

        // On a busy machine the three seconds can be over before the program has named itself.
        string named = Path.Combine(_root, "after-report", "report.sarif.pid");
        Assert.True(File.Exists(named) || !counts);
        if (File.Exists(named) && await File.ReadAllTextAsync(named, TestContext.Current.CancellationToken) is { Length: > 0 } id)
            Assert.False(_programs.IsAlive(int.Parse(id, CultureInfo.InvariantCulture)));
    }

    private async Task<string> GitAsync(string folder, params string[] arguments)
    {
        ProcessRunResult result = await _programs.RunAsync(
            new ProcessRunRequest { Program = "git", Arguments = arguments, WorkingDirectory = folder }, TestContext.Current.CancellationToken);
        Assert.Equal(0, result.ExitCode);
        return result.StandardOutput;
    }
}
