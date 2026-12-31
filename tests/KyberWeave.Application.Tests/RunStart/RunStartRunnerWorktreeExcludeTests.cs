using System.Text.Json.Nodes;
using KyberWeave.Application.RunStart;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.RunStart;
using KyberWeave.Domain.Doctor;
using KyberWeave.Domain.Processes;
using KyberWeave.Domain.RunStart;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace KyberWeave.Application.Tests.RunStart;

/// <summary>
///     The local exclude that keeps the worktree folder out of the checkout's status, and the order
///     <see cref="RunStartService" /> writes it in, over the in-memory file system and a scripted git.
/// </summary>
public sealed class RunStartRunnerWorktreeExcludeTests
{
    private const string ExcludeLine = ".agent_worktrees/";
    private const string ExcludeAnswer = ".git/info/exclude";

    private readonly InMemoryFileSystem _files = new();

    private string Repository => Path.Combine(_files.Root, "repo");

    private string ExcludePath => Path.Combine(Repository, ".git", "info", "exclude");

    /// <summary>Writes an exclude file as an existing checkout has one: inside its info folder, which git creates.</summary>
    private void SeedExclude(string contents)
    {
        _files.CreateDirectory(Path.GetDirectoryName(ExcludePath)!);
        _files.WriteAllText(ExcludePath, contents);
    }

    /// <summary>An exclude file that does not exist yet is created holding the line.</summary>
    /// <returns>The completed test.</returns>
    [Fact]
    public async Task AnAbsentExcludeFileIsCreatedWithTheLine()
    {
        RunStartRunner runner = Runner(ExcludeAnswer);

        GitOutcome outcome = await runner.EnsureWorktreeFolderExcludedAsync(TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded, outcome.FirstErrorLine);
        Assert.Equal(ExcludeLine + "\n", _files.ReadAllText(ExcludePath));
    }

    /// <summary>An absolute answer, as a linked worktree gets, is written where git named it.</summary>
    /// <returns>The completed test.</returns>
    [Fact]
    public async Task AnAbsoluteAnswerFromALinkedWorktreeIsUsedAsGiven()
    {
        string common = Path.Combine(_files.Root, "main", ".git", "info", "exclude");
        RunStartRunner runner = Runner(common);

        GitOutcome outcome = await runner.EnsureWorktreeFolderExcludedAsync(TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded, outcome.FirstErrorLine);
        Assert.Equal(ExcludeLine + "\n", _files.ReadAllText(common));
        Assert.False(_files.FileExists(ExcludePath));
    }

    /// <summary>An existing file keeps its content and gains the line after it.</summary>
    /// <returns>The completed test.</returns>
    [Fact]
    public async Task AFileWithoutTheLineGetsTheLineAppendedAfterItsContent()
    {
        SeedExclude("*.log\n");

        GitOutcome outcome = await Runner(ExcludeAnswer)
            .EnsureWorktreeFolderExcludedAsync(TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded, outcome.FirstErrorLine);
        Assert.Equal("*.log\n" + ExcludeLine + "\n", _files.ReadAllText(ExcludePath));
    }

    /// <summary>A file that ends without a newline gets one before the appended line.</summary>
    /// <returns>The completed test.</returns>
    [Fact]
    public async Task AFileNotEndingInANewlineGetsOneBeforeTheLine()
    {
        SeedExclude("*.log");

        GitOutcome outcome = await Runner(ExcludeAnswer)
            .EnsureWorktreeFolderExcludedAsync(TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded, outcome.FirstErrorLine);
        Assert.Equal("*.log\n" + ExcludeLine + "\n", _files.ReadAllText(ExcludePath));
    }

    /// <summary>A line already present, even with surrounding spaces, is left exactly as it is.</summary>
    /// <returns>The completed test.</returns>
    [Fact]
    public async Task AFileAlreadyHoldingTheLineWithSurroundingSpacesIsUnchanged()
    {
        const string original = "*.log\n  .agent_worktrees/  \n";
        SeedExclude(original);

        GitOutcome outcome = await Runner(ExcludeAnswer)
            .EnsureWorktreeFolderExcludedAsync(TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded, outcome.FirstErrorLine);
        Assert.Equal(original, _files.ReadAllText(ExcludePath));
    }

    /// <summary>A write that fails reports the failure and leaves the file as it was.</summary>
    /// <returns>The completed test.</returns>
    [Fact]
    public async Task AWriteFailureReturnsTheFailure()
    {
        SeedExclude("*.log\n");
        _files.FailWhen(operation => operation.Name == "WriteAllTextAtomic", new IOException("disk full"));

        GitOutcome outcome = await Runner(ExcludeAnswer)
            .EnsureWorktreeFolderExcludedAsync(TestContext.Current.CancellationToken);

        Assert.False(outcome.Succeeded);
        Assert.Contains("disk full", outcome.FirstErrorLine, StringComparison.Ordinal);
        Assert.Equal("*.log\n", _files.ReadAllText(ExcludePath));
    }

    /// <summary>A write the file system refuses reports the refusal and leaves the file as it was.</summary>
    /// <returns>The completed test.</returns>
    [Fact]
    public async Task AnUnauthorizedWriteReturnsTheFailure()
    {
        SeedExclude("*.log\n");
        _files.FailWhen(operation => operation.Name == "WriteAllTextAtomic", new UnauthorizedAccessException("denied"));

        GitOutcome outcome = await Runner(ExcludeAnswer)
            .EnsureWorktreeFolderExcludedAsync(TestContext.Current.CancellationToken);

        Assert.False(outcome.Succeeded);
        Assert.Contains("denied", outcome.FirstErrorLine, StringComparison.Ordinal);
        Assert.Equal("*.log\n", _files.ReadAllText(ExcludePath));
    }

    /// <summary>A git that cannot name the exclude file hands back its own failure.</summary>
    /// <returns>The completed test.</returns>
    [Fact]
    public async Task AGitFailureToNameTheExcludeFileReturnsGitsOutcome()
    {
        RunStartRunner runner = Runner((_, _) => new GitOutcome(128, string.Empty, "fatal: not a git repository"));

        GitOutcome outcome = await runner.EnsureWorktreeFolderExcludedAsync(TestContext.Current.CancellationToken);

        Assert.False(outcome.Succeeded);
        Assert.Contains("fatal", outcome.FirstErrorLine, StringComparison.Ordinal);
    }

    /// <summary>The service writes the exclude before it names the worktree folder.</summary>
    /// <returns>The completed test.</returns>
    [Fact]
    public async Task TheServiceWritesTheExcludeBeforeItNamesTheWorktreeFolder()
    {
        OrderRunner runner = new(Repository) { Dirty = true };

        RunStartOutcome outcome = await Service(runner).StartAsync(Request());

        Assert.Equal(RunStartStatus.ToolFailure, outcome.Status);
        int exclude = runner.Calls.IndexOf("EnsureWorktreeFolderExcluded");
        int folder = runner.Calls.IndexOf("WorktreePathFor");
        Assert.True(exclude >= 0, "the exclude is written on a run that creates a worktree folder");
        Assert.True(folder > exclude, "the folder is named only after the exclude is written");
    }

    /// <summary>A failed exclude stops the run with the remedy and creates no worktree.</summary>
    /// <returns>The completed test.</returns>
    [Fact]
    public async Task AFailedExcludeStopsTheRunWithTheRemedyAndCreatesNoWorktree()
    {
        OrderRunner runner = new(Repository)
        {
            Dirty = true,
            ExcludeResult = new GitOutcome(1, string.Empty, "fatal: cannot write"),
        };

        RunStartOutcome outcome = await Service(runner).StartAsync(Request());

        Assert.Equal(RunStartStatus.ToolFailure, outcome.Status);
        Assert.Contains(
            outcome.Messages,
            message => message.Kind == RunStartMessageKind.Remedy
                && message.Text.Contains(ExcludeLine, StringComparison.Ordinal)
                && message.Text.Contains(".git/info/exclude", StringComparison.Ordinal));
        Assert.DoesNotContain("WorktreePathFor", runner.Calls);
        Assert.DoesNotContain("CreateBranchInWorktree", runner.Calls);
    }

    /// <summary>An in-place run never writes the exclude, because no worktree folder is made.</summary>
    /// <returns>The completed test.</returns>
    [Fact]
    public async Task AnInPlaceRunNeverWritesTheExclude()
    {
        OrderRunner runner = new(Repository)
        {
            Dirty = false,
            CreateInPlaceResult = new GitOutcome(1, string.Empty, "stop after the branch decision"),
        };

        await Service(runner).StartAsync(Request());

        Assert.Contains("CreateBranchInPlace", runner.Calls);
        Assert.DoesNotContain("EnsureWorktreeFolderExcluded", runner.Calls);
    }

    /// <summary>The index run goes through the executor the caller hands in, not the service's own.</summary>
    /// <returns>The completed test.</returns>
    [Fact]
    public async Task TheIndexRunGoesThroughTheExecutorTheCallerHandsIn()
    {
        ScriptedProcessRunner own = IndexProcesses();
        ScriptedProcessRunner handedIn = IndexProcesses();

        await Service(new OrderRunner(Repository), own, new RunningIndexGuard()).StartAsync(Request(), handedIn);

        Assert.Empty(own.Calls);
        Assert.Equal("codegraph", Assert.Single(handedIn.Calls).Program);
    }

    /// <summary>An origin URL may name the port it dials.</summary>
    /// <returns>The completed test.</returns>
    [Theory]
    [InlineData("ssh://git@github.com:22/acme/project.git")]
    [InlineData("https://github.com:443/acme/project.git")]
    public async Task ANumberedResumeReadsAGitHubOriginThatNamesItsPort(string origin)
    {
        ScriptedProcessRunner processes = new ScriptedProcessRunner()
            .Script("gh", new ProcessRunResult(1, "no pull request found", false));
        ScriptedGitCommandRunner git = new((_, args) => args[0] switch
        {
            "remote" => new(0, origin, ""),
            "rev-parse" when args[1] == "--abbrev-ref" => new(0, "origin/main", ""),
            "rev-parse" when args[^1] is "refs/heads/42" or "refs/remotes/origin/42" => new(1, "", ""),
            _ => new(0, "abc123", ""),
        });

        await Service(ScriptedRunner(git), processes).StartAsync(Request() with { Resume = "42" });

        ProcessRunRequest lookup = Assert.Single(processes.Calls);
        Assert.Contains("github.com/acme/project", lookup.Arguments);
    }

    /// <summary>A numbered resume places the pull request's own branch, or refuses and says why.</summary>
    /// <returns>The completed test.</returns>
    [Theory]
    [InlineData("42", false, false, null, null)]
    [InlineData("42", true, false, null, null)]
    [InlineData("42", false, false, "local at head", null)]
    [InlineData("42", true, false, "local at head", null)]
    [InlineData("42", false, true, null, null)]
    [InlineData("42", false, false, "404", "exit code 1: no pull request found")]
    [InlineData("42", false, false, "timeout", "timed out")]
    [InlineData("42", false, false, "fork", "in a fork")]
    [InlineData("42", false, false, "stale origin", "does not match the pull request head")]
    [InlineData("42", false, false, "conflicting local", "points elsewhere")]
    [InlineData("42", false, false, "invalid head", "invalid branch name")]
    [InlineData("42", false, false, "malformed", "unusable data")]
    [InlineData("42", false, false, "other number", "answered for pull request #7")]
    [InlineData("42", false, false, "no number", "'number' is missing")]
    [InlineData("42", false, false, "no fork field", "'isCrossRepository' is missing")]
    [InlineData("42", false, false, "numeric head", "'headRefOid' is not a string")]
    [InlineData("42", false, false, "text fork", "'isCrossRepository' is not true or false")]
    [InlineData("feature", false, true, null, null)]
    [InlineData("origin/42", false, true, null, null)]
    public async Task ResumePlacesOnlyTheNamedBranch(string resume, bool dirty, bool branchExists, string? scenario, string? refusal)
    {
        const string branch = "codex/fix/feature";
        const string head = "0123456789abcdef0123456789abcdef01234567";
        string requestedBranch = resume.Replace("origin/", string.Empty, StringComparison.Ordinal);
        JsonObject answer = new()
        {
            ["number"] = scenario == "other number" ? 7 : 42,
            ["headRefName"] = scenario == "invalid head" ? "bad..branch" : branch,
            ["headRefOid"] = scenario == "numeric head" ? 1 : head,
            ["isCrossRepository"] = scenario == "text fork" ? "false" : scenario == "fork",
        };
        if (scenario == "no number")
            answer.Remove("number");
        if (scenario == "no fork field")
            answer.Remove("isCrossRepository");
        string json = scenario == "malformed" ? "{" : answer.ToJsonString();
        ProcessRunResult said = scenario switch
        {
            "404" => new(1, "no pull request found", false),
            "timeout" => new(-1, string.Empty, TimedOut: true),
            _ => new(0, json, false),
        };
        ScriptedProcessRunner processes = new ScriptedProcessRunner()
            .Script("gh", said, "pr", "view", "42",
                "--repo", "github.com/acme/project", "--json", "number,headRefName,headRefOid,isCrossRepository");
        bool placedBranch = false;
        GitOutcome Place()
        {
            placedBranch = true;
            return new(0, "", "");
        }

        ScriptedGitCommandRunner git = new((_, args) => args[0] switch
        {
            "rev-parse" when args[1] == "--abbrev-ref" => new(0, "origin/main", ""),
            "remote" => new(0, "git@github.com:acme/project.git", ""),
            "check-ref-format" => scenario == "invalid head" ? new(1, "", "") : new(0, args[^1], ""),
            "status" => new(0, dirty ? " M README.md" : "", ""),
            "worktree" when args[1] == "list" => new(0, $"worktree {Repository}\n", ""),
            "rev-list" => new(0, "0\t0", ""),
            "rev-parse" when args[1] == "--git-path" => new(0, ExcludeAnswer, ""),
            "switch" => Place(),
            "worktree" => Place(),
            "rev-parse" when args[^1] == $"refs/heads/{branch}" => scenario switch
            {
                "conflicting local" => new(0, "local-tip", ""),
                "local at head" => new(0, head, ""),
                _ => new(placedBranch ? 0 : 1, head, ""),
            },
            "rev-parse" when args[^1] == $"refs/remotes/origin/{branch}" => new(0, scenario == "stale origin" ? "other-tip" : head, ""),
            "rev-parse" when args[^1] == $"refs/heads/{requestedBranch}" || args[^1] == $"refs/remotes/origin/{requestedBranch}" =>
                new(branchExists ? 0 : 1, head, ""),
            _ => new(0, head, ""),
        });

        RunStartOutcome outcome = await Service(ScriptedRunner(git), processes).StartAsync(Request() with { Resume = resume });

        if (refusal is not null)
        {
            Assert.Equal(RunStartStatus.RefusedInput, outcome.Status);
            Assert.Contains(outcome.Messages, m => m.Text.Contains("#42", StringComparison.Ordinal)
                && m.Text.Contains(refusal, StringComparison.Ordinal));
            Assert.DoesNotContain(git.Calls, call => call.Arguments[0] is "switch" or "worktree");
            return;
        }

        Assert.Equal(RunStartStatus.Started, outcome.Status);
        Assert.Equal(branchExists ? requestedBranch : branch, outcome.Facts!.Branch);
        if (branchExists)
        {
            Assert.Empty(processes.Calls);
            Assert.True(git.Called("switch", requestedBranch));
            return;
        }

        Assert.Single(processes.Calls);
        IReadOnlyList<string> placed = Assert.Single(git.Calls, call => call.Arguments[0] == (dirty ? "worktree" : "switch")
            && call.Arguments[1] != "list").Arguments;
        if (scenario == "local at head")
        {
            Assert.Equal(branch, placed[^1]);
            Assert.DoesNotContain("--track", placed);
            return;
        }

        Assert.Equal(head, placed[^1]);
        Assert.True(git.Called("branch", "--set-upstream-to=refs/remotes/origin/" + branch, branch));
    }

    /// <summary>A branch that moves between the check and the placement is reported, never started.</summary>
    /// <returns>The completed test.</returns>
    [Fact]
    public async Task ABranchThatMovesWhileItIsPlacedDoesNotStartTheRun()
    {
        const string branch = "codex/fix/feature";
        const string head = "0123456789abcdef0123456789abcdef01234567";
        string json = $$"""{"number":42,"headRefName":"{{branch}}","headRefOid":"{{head}}","isCrossRepository":false}""";
        ScriptedProcessRunner processes = new ScriptedProcessRunner().Script("gh", new ProcessRunResult(0, json, false));
        bool switched = false;
        GitOutcome Switch()
        {
            switched = true;
            return new(0, "", "");
        }

        ScriptedGitCommandRunner git = new((_, args) => args[0] switch
        {
            "switch" => Switch(),
            "remote" => new(0, "git@github.com:acme/project.git", ""),
            "check-ref-format" => new(0, args[^1], ""),
            "status" => new(0, "", ""),
            "worktree" => new(0, $"worktree {Repository}\n", ""),
            "rev-list" => new(0, "0\t0", ""),
            "rev-parse" when args[1] == "--abbrev-ref" => new(0, "origin/main", ""),
            "rev-parse" when args[^1] is "refs/heads/42" or "refs/remotes/origin/42" => new(1, "", ""),
            "rev-parse" when args[^1] == $"refs/heads/{branch}" => new(0, switched ? "moved-tip" : head, ""),
            _ => new(0, head, ""),
        });

        RunStartOutcome outcome = await Service(ScriptedRunner(git), processes).StartAsync(Request() with { Resume = "42" });

        Assert.Equal(RunStartStatus.ToolFailure, outcome.Status);
        Assert.Contains(outcome.Messages, m => m.Text.Contains("moved while it was being placed", StringComparison.Ordinal));
    }

    /// <summary>The real runner over a scripted git, with CodeGraph on the path so the start reaches the branch.</summary>
    private RunStartRunner ScriptedRunner(IGitCommandRunner git)
    {
        _files.WriteAllText(Path.Combine(_files.Root, "codegraph"), string.Empty);
        _files.WriteAllText(Path.Combine(_files.Root, "codegraph.EXE"), string.Empty);
        return new RunStartRunner(git, _files,
            new FakeProcessEnvironment(readVariable: key => key == "PATH" ? _files.Root : null),
            new FakePathResolver(_files), Repository);
    }

    private RunStartRunner Runner(string answer) => Runner((_, _) => new GitOutcome(0, answer + "\n", string.Empty));

    private RunStartRunner Runner(Func<string, IReadOnlyList<string>, GitOutcome> git) =>
        new(
            new ScriptedGit(git),
            _files,
            new FakeProcessEnvironment(currentDirectory: _files.Root),
            new FakePathResolver(_files),
            Repository);

    private static ScriptedProcessRunner IndexProcesses() =>
        new ScriptedProcessRunner().Script("codegraph", new ProcessRunResult(0, string.Empty, false));

    private RunStartService Service(
        IRunStartRunner runner,
        IProcessRunner? processes = null,
        IWorktreeIndexGuard? index = null) =>
        new(
            new StubRunners(runner),
            index ?? new NoIndexGuard(processes is not null),
            new FakeRunStateStore(),
            _files,
            new FakeProcessEnvironment(currentDirectory: _files.Root),
            new FakeGitRepositoryFacts(),
            processes ?? new NoProcesses(),
            new FakeTimeProvider());

    private RunStartRequest Request() =>
        new(Repository, "claude/fix/x", null, KyberWeaveConfigDefaults.Product, null, null);

    /// <summary>A git runner that answers each invocation from the script the test supplies.</summary>
    private sealed class ScriptedGit(Func<string, IReadOnlyList<string>, GitOutcome> run) : IGitCommandRunner
    {
        public GitOutcome Run(string workingDirectory, IReadOnlyList<string> arguments) => run(workingDirectory, arguments);

        public Task<GitOutcome> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default) =>
            Task.FromResult(run(workingDirectory, arguments));
    }

    private sealed class StubRunners(IRunStartRunner runner) : IRunStartRunnerFactory
    {
        public IRunStartRunner Open(string repositoryRoot) => runner;
    }

    private sealed class NoIndexGuard(bool ready) : IWorktreeIndexGuard
    {
        public Task<WorktreeIndexOutcome> EnsureAsync(
            string root,
            DoctorOptions options,
            IProcessRunner executor,
            string lockDirectory,
            CodeGraphRestore restore = CodeGraphRestore.AllWrittenFiles,
            CancellationToken cancellationToken = default) =>
            ready ? Task.FromResult(new WorktreeIndexOutcome(WorktreeIndexStatus.Ready, false, false, [])) : throw new NotSupportedException();
    }

    /// <summary>A guard that runs one index child through the executor it is given.</summary>
    private sealed class RunningIndexGuard : IWorktreeIndexGuard
    {
        public async Task<WorktreeIndexOutcome> EnsureAsync(
            string root,
            DoctorOptions options,
            IProcessRunner executor,
            string lockDirectory,
            CodeGraphRestore restore = CodeGraphRestore.AllWrittenFiles,
            CancellationToken cancellationToken = default)
        {
            await executor.RunAsync(new ProcessRunRequest { Program = "codegraph" }, cancellationToken);
            return new WorktreeIndexOutcome(WorktreeIndexStatus.Ready, false, false, []);
        }
    }

    private sealed class NoProcesses : IProcessRunner
    {
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public bool IsAlive(int processId) => false;

        public string? FindOnPath(string program) => null;
    }

    /// <summary>A runner that answers the calls Start makes before the folder step, and records the order of the folder steps.</summary>
    private sealed class OrderRunner(string root) : IRunStartRunner
    {
        public List<string> Calls { get; } = [];

        public bool Dirty { get; init; }

        public GitOutcome ExcludeResult { get; init; } = new(0, string.Empty, string.Empty);

        public GitOutcome CreateInPlaceResult { get; init; } = new(0, string.Empty, string.Empty);

        public string RepositoryRoot => root;

        public Task<GitOutcome> GitAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GitOutcome(0, string.Empty, string.Empty));

        public Task<string?> DetectRepositoryRootAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(root);

        public Task<GitOutcome> CheckoutStatusAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new GitOutcome(0, Dirty ? " M README.md\n" : string.Empty, string.Empty));

        public Task<bool?> CheckoutIsCleanAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<bool?>(!Dirty);

        public Task<GitOutcome> WorktreeListAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new GitOutcome(0, "worktree " + root + "\n", string.Empty));

        public Task<bool?> AnotherWorktreeIsAttachedAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<bool?>(false);

        public Task<string?> OriginHeadSymbolicRefAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        public Task<string?> ResolveRevisionAsync(string revision, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>("abc123");

        public Task<bool> HasLocalBranchAsync(string branch, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<bool> HasRemoteBranchAsync(string branch, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<string?> DescribeAsync(string revision, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>("v1");

        public Task<(int? Ahead, int? Behind)> DivergenceAsync(
            string left, string right, CancellationToken cancellationToken = default) =>
            Task.FromResult<(int? Ahead, int? Behind)>((0, 0));

        public Task<GitOutcome> CommitMessagesAsync(
            string baseRef, string tip, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string?> OriginAddressAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        public bool CodeGraphBinaryIsAvailable() => true;

        public Task<GitOutcome> FetchAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new GitOutcome(0, string.Empty, string.Empty));

        public Task<GitOutcome> CreateBranchInPlaceAsync(
            string branch, string startRef, CancellationToken cancellationToken = default)
        {
            Calls.Add("CreateBranchInPlace");
            return Task.FromResult(CreateInPlaceResult);
        }

        public Task<GitOutcome> SwitchToBranchAsync(string branch, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public string WorktreePathFor(string branch, DateTimeOffset startedAt)
        {
            Calls.Add("WorktreePathFor");
            return Path.Combine(root, ".agent_worktrees", "folder");
        }

        public Task<GitOutcome> EnsureWorktreeFolderExcludedAsync(CancellationToken cancellationToken = default)
        {
            Calls.Add("EnsureWorktreeFolderExcluded");
            return Task.FromResult(ExcludeResult);
        }

        public void ReleaseWorktreeClaim(string worktreePath)
        {
        }

        public Task<GitOutcome> CreateBranchInWorktreeAsync(
            string branch, string startRef, string worktreePath, CancellationToken cancellationToken = default)
        {
            Calls.Add("CreateBranchInWorktree");
            return Task.FromResult(new GitOutcome(1, string.Empty, "stop after the folder decision"));
        }

        public Task<GitOutcome> AddWorktreeForBranchAsync(
            string branch, string worktreePath, string? startRef = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
