using KyberWeave.Application.Doctor;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Domain.Doctor;
using KyberWeave.Domain.Host;
using KyberWeave.Domain.Processes;
using KyberWeave.Tests;
using KyberWeave.Tests.Doctor;
using Xunit;

namespace KyberWeave.Application.Tests.Doctor;

/// <summary>
/// Pins the advisory doctor check for the programs the repository's review gates start: it names what this machine
/// lacks and the fix, says nothing when all are present, and never fails.
/// </summary>
public sealed class GateProgramsDoctorTests
{
    private const string Manifest =
        """{"version":1,"isRoot":true,"tools":{"slopwatch.cmd":{"version":"0.5.0","commands":["slopwatch"]}}}""";

    private readonly InMemoryDoctorWorld _world = new();

    private static GateCommand Gate(string id, params string[] run) => new(id, null, run);

    private Task<IReadOnlyList<DoctorCheck>> Run(
        IReadOnlyList<GateCommand> gates,
        Func<string, bool> found,
        Func<ProcessRunResult>? tool = null,
        OperatingSystemKind os = OperatingSystemKind.Unknown) =>
        GateProgramsProbe.RunAsync(
            _world.Root, gates, os, _world.DoctorFiles, new Programs(found, tool is null ? null : _ => tool()), CancellationToken.None);

    private void WriteManifest()
    {
        _world.Files.CreateDirectory(Path.Combine(_world.Root, ".config"));
        _world.Files.WriteAllText(Path.Combine(_world.Root, ".config", "dotnet-tools.json"), Manifest);
    }

    [Fact]
    public async Task AMissingProgramIsNamedOnceWithItsGatesAndStillPasses()
    {
        DoctorCheck check = Assert.Single(await Run([Gate("a", "uvx", "x"), Gate("b", "uvx", "y"), Gate("c", "node", "z")], name => name == "node"));

        Assert.Equal("review.gate-programs", check.Id);
        Assert.True(check.Passed);
        Assert.StartsWith("warning: ", check.Reason, StringComparison.Ordinal);
        Assert.Contains("'uvx' (a, b)", check.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("node", check.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryProgramPresentReportsNothing() =>
        Assert.Empty(await Run([Gate("a", "node", "x")], _ => true));

    [Fact]
    public async Task AGateForAnotherOperatingSystemIsNotChecked() =>
        Assert.Empty(await Run([new GateCommand("a", "windows", ["pwsh"])], _ => false, os: OperatingSystemKind.MacOS));

    [Fact]
    public async Task AScriptInTheRepositoryIsFoundThere()
    {
        _world.Files.CreateDirectory(Path.Combine(_world.Root, "scripts"));
        string script = Path.GetFullPath(Path.Combine(_world.Root, "scripts/check.sh"));
        _world.Files.WriteAllText(script, string.Empty);

        Assert.Empty(await Run([Gate("a", "scripts/check.sh")], program => program == script));
    }

    /// <summary>The path lookup refuses a file without execute permission, as starting it would.</summary>
    [Fact]
    public async Task AScriptThatCannotBeStartedIsReportedEvenThoughTheFileExists()
    {
        _world.Files.CreateDirectory(Path.Combine(_world.Root, "scripts"));
        _world.Files.WriteAllText(Path.Combine(_world.Root, "scripts/check.sh"), string.Empty);

        DoctorCheck check = Assert.Single(await Run([Gate("a", "scripts/check.sh")], _ => false));

        Assert.Contains("'scripts/check.sh' (a)", check.Reason, StringComparison.Ordinal);
        Assert.Contains("on Unix, make the file executable", check.Reason, StringComparison.Ordinal);
    }

    /// <summary>A gate starts a relative path from its working directory, so the same words can be present for one gate and not another.</summary>
    [Fact]
    public async Task ARelativeProgramIsLookedUpFromEachGatesWorkingDirectory()
    {
        string inWeb = Path.GetFullPath(Path.Combine(_world.Root, "web", "check.sh"));

        DoctorCheck check = Assert.Single(await Run(
            [
                new GateCommand("root", null, ["./check.sh"]),
                new GateCommand("web", null, ["./check.sh"], "web"),
                new GateCommand("api", null, ["./check.sh"], "api"),
            ],
            program => program == inWeb));

        Assert.Contains("'./check.sh' (root), './check.sh' from 'api' (api)", check.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("(web)", check.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProgramGivenAsAFullPathIsNamedOnceWhateverDirectoryItsGatesUse()
    {
        DoctorCheck check = Assert.Single(await Run(
            [new GateCommand("web", null, ["/opt/check"], "web"), new GateCommand("api", null, ["/opt/check"], "api")],
            _ => false));

        Assert.Contains("'/opt/check' (web, api)", check.Reason, StringComparison.Ordinal);
    }

    /// <summary>A bare name is the same program wherever a gate starts, so it is one thing to install.</summary>
    [Fact]
    public async Task ABareProgramMissingInTwoWorkingDirectoriesIsNamedOnce()
    {
        DoctorCheck check = Assert.Single(await Run(
            [new GateCommand("web", null, ["uvx"], "web"), new GateCommand("api", null, ["uvx"], "api")],
            _ => false));

        Assert.Contains("have: 'uvx' (web, api); install", check.Reason, StringComparison.Ordinal);
    }

    /// <summary>Installing a program on the path cannot supply a file a gate names by path.</summary>
    [Theory]
    [InlineData("./check.sh")]
    [InlineData("/opt/check")]
    public async Task AMissingFileNamedByPathIsNotToldToGoOnThePath(string program)
    {
        DoctorCheck check = Assert.Single(await Run([Gate("a", program)], _ => false));

        Assert.Contains($"'{program}' (a)", check.Reason, StringComparison.Ordinal);
        Assert.Contains("write a relative one from the gate's working-directory", check.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("PATH", check.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingProgramAndAMissingFileEachGetTheirOwnAdvice()
    {
        DoctorCheck check = Assert.Single(await Run([Gate("a", "uvx"), Gate("b", "./check.sh")], _ => false));

        string[] problems = check.Reason!.Split(". ");
        Assert.Equal(2, problems.Length);
        Assert.Contains("'uvx' (a); install each and put it on PATH", problems[0], StringComparison.Ordinal);
        Assert.DoesNotContain("check.sh", problems[0], StringComparison.Ordinal);
        Assert.Contains("'./check.sh' (b); correct each path", problems[1], StringComparison.Ordinal);
        Assert.DoesNotContain("uvx", problems[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProgramPathThatCannotBeResolvedIsReportedMissingInsteadOfThrowing()
    {
        DoctorCheck check = Assert.Single(await Run([Gate("a", "./a\0b")], _ => true));

        Assert.Contains("(a)", check.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALookupThatFailsReportsTheProgramMissingInsteadOfThrowing()
    {
        DoctorCheck check = Assert.Single(await Run([Gate("a", "node")], _ => throw new FileNotFoundException("removed while probed")));

        Assert.Contains("'node' (a)", check.Reason, StringComparison.Ordinal);
    }

    /// <summary>dotnet reads the tool manifest from the directory a gate starts in upwards, so each directory is probed on its own.</summary>
    [Fact]
    public async Task APinnedToolIsCheckedInEachGatesWorkingDirectory()
    {
        WriteManifest();
        _world.Files.CreateDirectory(Path.Combine(_world.Root, "web", ".config"));
        _world.Files.WriteAllText(
            Path.Combine(_world.Root, "web", ".config", "dotnet-tools.json"),
            """{"version":1,"tools":{"webtool":{"version":"1.0.0","commands":["webtool"]}}}""");
        List<(string? Directory, string Tool)> started = [];
        Programs programs = new(_ => true, request =>
        {
            started.Add((request.WorkingDirectory, request.Arguments[2]));
            return request.WorkingDirectory == _world.Root
                ? new ProcessRunResult(0, string.Empty, false)
                : new ProcessRunResult(1, "Run \"dotnet tool restore\" to make the command available.", false);
        });

        DoctorCheck check = Assert.Single(await GateProgramsProbe.RunAsync(
            _world.Root,
            [
                Gate("root", "dotnet", "slopwatch"),
                new GateCommand("nested", null, ["dotnet", "slopwatch"], "web"),
                new GateCommand("own", null, ["dotnet", "webtool"], "web"),
            ],
            OperatingSystemKind.Unknown, _world.DoctorFiles, programs, CancellationToken.None));

        string web = Path.Combine(_world.Root, "web");
        Assert.Equal([(_world.Root, "slopwatch"), (web, "slopwatch"), (web, "webtool")], started);
        Assert.Contains("'dotnet slopwatch' (nested), 'dotnet webtool' (own); from 'web', run: dotnet tool restore", check.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("(root)", check.Reason, StringComparison.Ordinal);
        // Run from the root, the command would not reach web's manifest, so no one-line fix is offered.
        Assert.Null(check.Fix);
    }

    /// <summary>dotnet searches upwards from the gate's directory and stops at a manifest marked as the root.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task EveryDirectoryUpToARootManifestIsSearched(bool middleIsRoot, bool rootToolIsSeen)
    {
        WriteManifest();
        _world.Files.CreateDirectory(Path.Combine(_world.Root, "web", ".config"));
        _world.Files.WriteAllText(
            Path.Combine(_world.Root, "web", ".config", "dotnet-tools.json"),
            """{"version":1,"isRoot":MIDDLE,"tools":{"webtool":{"version":"1.0.0","commands":["webtool"]}}}"""
                .Replace("MIDDLE", middleIsRoot ? "true" : "false", StringComparison.Ordinal));

        DoctorCheck check = Assert.Single(await Run(
            [
                new GateCommand("middle", null, ["dotnet", "webtool"], "web/sub"),
                new GateCommand("top", null, ["dotnet", "slopwatch"], "web/sub"),
            ],
            _ => true,
            () => new ProcessRunResult(1, "Run \"dotnet tool restore\" to make the command available.", false)));

        Assert.Contains("'dotnet webtool' (middle)", check.Reason, StringComparison.Ordinal);
        Assert.Equal(rootToolIsSeen, check.Reason!.Contains("(top)", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("dotnet", "slopwatch", "analyze")]
    [InlineData("dotnet", "tool", "run", "slopwatch")]
    [InlineData("dotnet.exe", "slopwatch", "analyze")]
    [InlineData("DotNet.EXE", "tool", "run", "slopwatch")]
    [InlineData("/usr/share/dotnet/dotnet", "slopwatch", "analyze")]
    public async Task APinnedDotnetToolThatIsNotRestoredNamesTheRestoreCommand(params string[] run)
    {
        WriteManifest();

        DoctorCheck check = Assert.Single(await Run(
            [Gate("slopwatch", run)],
            _ => true,
            () => new ProcessRunResult(1, "Run \"dotnet tool restore\" to make the \"slopwatch\" command available.", false)));

        Assert.True(check.Passed);
        Assert.Contains("'dotnet slopwatch' (slopwatch)", check.Reason, StringComparison.Ordinal);
        Assert.Contains("run: dotnet tool restore", check.Reason, StringComparison.Ordinal);
        Assert.Equal("dotnet tool restore", check.Fix);
    }

    /// <summary>Only dotnet reads the tool manifest: another launcher given the same tool name starts its own copy.</summary>
    [Fact]
    public async Task AToolNameGivenToAnotherLauncherGetsNoRestoreAdvice()
    {
        WriteManifest();

        Assert.Empty(await Run(
            [Gate("slopwatch", "npx", "slopwatch")],
            _ => true,
            () => new ProcessRunResult(1, "Run \"dotnet tool restore\" to make the command available.", false)));
    }

    /// <summary>dotnet matches a tool command without regard to case, so the gate's spelling need not be the manifest's.</summary>
    [Fact]
    public async Task APinnedToolSpelledInAnotherCaseIsStillChecked()
    {
        WriteManifest();

        DoctorCheck check = Assert.Single(await Run(
            [Gate("slopwatch", "dotnet", "SlopWatch")],
            _ => true,
            () => new ProcessRunResult(1, "Run \"dotnet tool restore\" to make the command available.", false)));

        Assert.Contains("'dotnet SlopWatch' (slopwatch)", check.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARestoredDotnetToolReportsNothingWhateverItsVersionOptionReturns()
    {
        WriteManifest();

        Assert.Empty(await Run([Gate("slopwatch", "dotnet", "slopwatch")], _ => true, () => new ProcessRunResult(2, "unknown option", false)));
    }

    [Fact]
    public async Task ADotnetToolThatDoesNotAnswerIsReportedWithoutTheRestoreCommand()
    {
        WriteManifest();

        DoctorCheck timedOut = Assert.Single(await Run([Gate("slopwatch", "dotnet", "slopwatch")], _ => true, () => new ProcessRunResult(-1, string.Empty, true)));
        DoctorCheck unstartable = Assert.Single(await Run([Gate("slopwatch", "dotnet", "slopwatch")], _ => true, () => throw new IOException("denied")));

        Assert.All([timedOut, unstartable], check =>
        {
            Assert.Contains("could not be checked: 'dotnet slopwatch' (slopwatch)", check.Reason, StringComparison.Ordinal);
            Assert.DoesNotContain(GateProgramsProbe.RestoreCommand, check.Reason, StringComparison.Ordinal);
            Assert.Null(check.Fix);
        });
    }

    /// <summary>The .NET 10 SDK writes the manifest at the root, and <c>dotnet stryker</c> starts a command named <c>dotnet-stryker</c>.</summary>
    [Fact]
    public async Task ARootManifestAndAPrefixedCommandAreChecked()
    {
        _world.Files.CreateDirectory(_world.Root);
        _world.Files.WriteAllText(
            Path.Combine(_world.Root, "dotnet-tools.json"),
            """{"version":1,"isRoot":true,"tools":{"dotnet-stryker":{"version":"4.8.1","commands":["dotnet-stryker"]}}}""");

        DoctorCheck check = Assert.Single(await Run(
            [Gate("mutation", "dotnet", "stryker")],
            _ => true,
            () => new ProcessRunResult(1, "Run \"dotnet tool restore\" to make the \"dotnet-stryker\" command available.", false)));

        Assert.Contains("'dotnet dotnet-stryker' (mutation)", check.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{"tools":[]}""")]
    public async Task AnUnreadableToolManifestReportsNothing(string manifest)
    {
        WriteManifest();
        _world.Files.WriteAllText(Path.Combine(_world.Root, ".config", "dotnet-tools.json"), manifest);

        Assert.Empty(await Run([Gate("build", "dotnet", "build")], _ => true));
    }

    [Fact]
    public async Task TheDoctorReadsTheGatesFromTheConfigurationAndKeepsItsExitCode()
    {
        _world.WriteGoverned(
            """
            review:
              gates:
                - id: council
                  run: [absent-council, x]
              task-gates:
                dev-easy:
                  - id: finish
                    include: ["**/*.cs"]
                    run: [absent-finish, x]
            """);
        _world.HealthyMcp(_world.Root);

        DoctorReport report = await _world.Doctor.RunAsync(
            _world.Root, DoctorMode.Provision, DoctorHarness.Options("kyber-weave-mcp"), DoctorHarness.Executor(_world.Root), _ => null, _world.Locks);

        DoctorCheck check = DoctorHarness.CheckNamed(report, "review.gate-programs");
        Assert.Contains("'absent-council' (council)", check.Reason, StringComparison.Ordinal);
        Assert.Contains("'absent-finish' (finish)", check.Reason, StringComparison.Ordinal);
        Assert.Equal(0, report.ExitCode);
    }

    /// <summary>A process seam whose path holds the programs a test names; a started tool answers with the scripted result.</summary>
    private sealed class Programs(Func<string, bool> found, Func<ProcessRunRequest, ProcessRunResult>? tool) : IProcessRunner
    {
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult((tool ?? throw new InvalidOperationException("unexpected start"))(request));

        public bool IsAlive(int processId) => false;

        public string? FindOnPath(string program) => found(program) ? "/bin/" + program : null;
    }
}
