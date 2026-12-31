using KyberWeave.Application.Review;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Processes;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Application.Tests.Review;

/// <summary>
/// The suppression scan and the command over it resolve the repository path through the path seam: a relative
/// spelling is judged against the injected working directory, never the process's own.
/// </summary>
public sealed class SuppressionSeamTests
{
    private static readonly string[] DiffArgv =
        ["diff", "--no-color", "--no-ext-diff", "-U0", "-M", "--relative", "--diff-filter=ACMRT", "origin/main", "--"];

    private static readonly string[] UntrackedArgv =
        ["ls-files", "-z", "--others", "--exclude-standard", "--"];

    private static readonly string[] ConfigArgv =
        [
            "diff", "--name-only", "-z", "--no-ext-diff", "--no-renames", "--relative", "origin/main", "--",
            ":(glob)**/.slopwatch/**", ":(glob)**/slop-scan.config.json",
            ":(glob)**/slop-scan.baseline.json", ":(glob)**/.slopconfig.yaml",
        ];

    private readonly InMemoryFileSystem _files = new();

    private readonly FakeProcessEnvironment _environment = new(currentDirectory: "/work");

    private SuppressionScanService Scanner(ScriptedProcessRunner programs) =>
        new(programs, _files, new NoFileReader(), new FakePathResolver(_files), _environment);

    [Fact]
    public async Task TheScanAsyncReportsARelativeDirectoryThatDoesNotExistUnderTheInjectedWorkingDirectory()
    {
        SuppressionScanResult result = await Scanner(new ScriptedProcessRunner()).ScanAsync("repo", "origin/main", CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains("/work/repo", result.Failure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheScanAsyncRunsGitInTheDirectoryARelativeSpellingResolvesTo()
    {
        _files.CreateDirectory("/work/repo");
        ScriptedProcessRunner programs = new ScriptedProcessRunner()
            .Script("git", new ProcessRunResult(0, string.Empty, false), DiffArgv)
            .Script("git", new ProcessRunResult(0, string.Empty, false), ConfigArgv)
            .Script("git", new ProcessRunResult(0, string.Empty, false), UntrackedArgv);

        SuppressionScanResult result = await Scanner(programs).ScanAsync("repo", "origin/main", CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Findings);
        Assert.All(programs.Calls, call => Assert.Equal("/work/repo", call.WorkingDirectory));
        // The path lists grow with the change, so they are read under the same budget as the diff.
        Assert.All(programs.Calls, call => Assert.Equal(SuppressionScan.MaxDiffBytes, call.MaxOutputBytes));
    }

    /// <summary>A change that only deletes lines, or the file, adds nothing to the diff scan, so git names it separately.</summary>
    [Fact]
    public async Task AChangedScannerConfigurationIsListedFromGitsPathList()
    {
        _files.CreateDirectory("/work/repo");
        ScriptedProcessRunner programs = new ScriptedProcessRunner()
            .Script("git", new ProcessRunResult(0, string.Empty, false), DiffArgv)
            .Script("git", new ProcessRunResult(0, ".slopwatch/baseline.json\0", false) { StandardOutput = ".slopwatch/baseline.json\0" }, ConfigArgv)
            .Script("git", new ProcessRunResult(0, string.Empty, false), UntrackedArgv);

        SuppressionScanResult result = await Scanner(programs).ScanAsync("repo", "origin/main", CancellationToken.None);

        Assert.Equal([".slopwatch/baseline.json"], result.ScannerConfigChanges);
    }

    [Fact]
    public async Task AScannerConfigurationListThatGitCannotProduceFailsTheScan()
    {
        _files.CreateDirectory("/work/repo");
        ScriptedProcessRunner programs = new ScriptedProcessRunner()
            .Script("git", new ProcessRunResult(0, string.Empty, false), DiffArgv)
            .Script("git", new ProcessRunResult(128, "fatal: bad pathspec", false) { StandardError = "fatal: bad pathspec" }, ConfigArgv);

        SuppressionScanResult result = await Scanner(programs).ScanAsync("repo", "origin/main", CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains("the changed scanner configuration could not be listed", result.Failure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAddedIgnoreAndAnUntrackedScannerConfigurationReachTheResult()
    {
        const string diff = "diff --git a/src/A.cs b/src/A.cs\n--- a/src/A.cs\n+++ b/src/A.cs\n@@ -0,0 +7 @@\n+// slopwatch-ignore: SW003 why\n";
        _files.CreateDirectory("/work/repo");
        ScriptedProcessRunner programs = new ScriptedProcessRunner()
            .Script("git", new ProcessRunResult(0, diff, false), DiffArgv)
            .Script("git", new ProcessRunResult(0, string.Empty, false), ConfigArgv)
            .Script("git", new ProcessRunResult(0, ".slopwatch/baseline.json\0", false), UntrackedArgv);
        SuppressionScanService scanner = new(programs, _files, new EmptyFileReader(), new FakePathResolver(_files), _environment);

        SuppressionScanResult result = await scanner.ScanAsync("repo", "origin/main", CancellationToken.None);

        Assert.Equal(("src/A.cs", 7), Assert.Single(result.ScannerIgnores.Select(ignore => (ignore.Path, ignore.Line))));
        Assert.Equal([".slopwatch/baseline.json"], result.ScannerConfigChanges);
    }

    [Fact]
    public async Task ScannerIgnoresAndConfigurationEditsAreWarningsThatDoNotFailTheCommand()
    {
        _files.CreateDirectory("/work/repo");
        RecordingScanner scanner = new()
        {
            Result = new SuppressionScanResult([], null)
            {
                ScannerIgnores = [new SuppressionFinding("src/A.cs", 7, "slopwatch-ignore comment", "// slopwatch-ignore: SW003 why")],
                ScannerConfigChanges = ["dash/.slopconfig.yaml"],
            },
        };
        ReviewSuppressionsService service = new(scanner, _files, new FakePathResolver(_files), _environment);

        ReviewCommandResult result = await service.RunAsync(new ReviewSuppressionsRequest("repo", "origin/main"), CancellationToken.None);

        Assert.Equal(0, result.ExitCode);
        Assert.NotNull(result.Report);
        Assert.Equal(["src/A.cs", "dash/.slopconfig.yaml"], result.Report.Items.Select(item => item.FilePath));
        Assert.All(result.Report.Items, item => Assert.Equal(("KW-REVIEW-064", Severity.Warning), (item.Code, item.Severity)));
    }

    /// <summary>An over-budget or unopenable file reads as nothing; a listed path that no longer exists is not one.</summary>
    [Fact]
    public async Task AnUntrackedFileThatExistsButCannotBeReadIsNamedAsNotScanned()
    {
        _files.CreateDirectory("/work/repo");
        _files.WriteAllText("/work/repo/big.cs", "x");
        ScriptedProcessRunner programs = new ScriptedProcessRunner()
            .Script("git", new ProcessRunResult(0, string.Empty, false), DiffArgv)
            .Script("git", new ProcessRunResult(0, string.Empty, false), ConfigArgv)
            .Script("git", new ProcessRunResult(0, "big.cs\0gone.cs\0", false), UntrackedArgv);
        SuppressionScanService scanner = new(programs, _files, new UnreadableFileReader(), new FakePathResolver(_files), _environment);
        ReviewSuppressionsService service = new(scanner, _files, new FakePathResolver(_files), _environment);

        ReviewCommandResult result = await service.RunAsync(new ReviewSuppressionsRequest("repo", "origin/main"), CancellationToken.None);

        Assert.Equal(0, result.ExitCode);
        Assert.NotNull(result.Report);
        Diagnostic warning = Assert.Single(result.Report.Items);
        Assert.Equal(("KW-REVIEW-065", Severity.Warning, "big.cs"), (warning.Code, warning.Severity, warning.FilePath));
    }

    [Fact]
    public async Task TheCommandAsyncRefusesARelativePathThatResolvesToNoDirectory()
    {
        ReviewSuppressionsService service = new(
            new RecordingScanner(), _files, new FakePathResolver(_files), _environment);

        ReviewCommandResult result = await service.RunAsync(new ReviewSuppressionsRequest("repo", null), CancellationToken.None);

        Assert.Equal(ReviewCommandResult.ClientInputExitCode, result.ExitCode);
        Assert.Contains("/work/repo", result.ClientError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCommandAsyncHandsTheScannerTheDirectoryARelativeSpellingResolvesTo()
    {
        _files.CreateDirectory("/work/repo");
        RecordingScanner scanner = new();
        ReviewSuppressionsService service = new(
            scanner, _files, new FakePathResolver(_files), _environment);

        ReviewCommandResult result = await service.RunAsync(
            new ReviewSuppressionsRequest("repo", "origin/main"), CancellationToken.None);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("/work/repo", scanner.ScannedDirectory);
        Assert.Equal("origin/main", scanner.BaseRef);
    }

    /// <summary>A bounded reader the scan never reaches, because every scripted change adds no untracked file.</summary>
    private sealed class NoFileReader : IBoundedFileReader
    {
        public byte[]? ReadBytes(string path, int maxBytes) => throw new InvalidOperationException("unexpected read");
    }

    /// <summary>A bounded reader that finds every file empty.</summary>
    private sealed class EmptyFileReader : IBoundedFileReader
    {
        public byte[]? ReadBytes(string path, int maxBytes) => [];
    }

    /// <summary>A bounded reader that can open no file.</summary>
    private sealed class UnreadableFileReader : IBoundedFileReader
    {
        public byte[]? ReadBytes(string path, int maxBytes) => null;
    }

    /// <summary>A scan that records what it was asked and reports a change that adds no suppression.</summary>
    private sealed class RecordingScanner : ISuppressionScanService
    {
        public string? ScannedDirectory { get; private set; }

        public string? BaseRef { get; private set; }

        public SuppressionScanResult Result { get; init; } = new([], null);

        public Task<SuppressionScanResult> ScanAsync(
            string workingDirectory,
            string baseRef,
            CancellationToken cancellationToken = default)
        {
            ScannedDirectory = workingDirectory;
            BaseRef = baseRef;
            return Task.FromResult(Result);
        }
    }
}
