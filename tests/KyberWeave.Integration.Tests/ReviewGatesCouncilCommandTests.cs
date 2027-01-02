using System.Text.Json;
using KyberWeave.Core.Review;
using Spectre.Console.Cli;
using Xunit;
using Xunit.Sdk;

namespace KyberWeave.Integration.Tests;

/// <summary>
///     Pins how <c>kyber-weave review gates</c> without <c>--agent</c> selects the repository-wide council gates
///     by their <c>include</c> and <c>os</c> keys, how <c>--all</c> and <c>--gate</c> select which gates a run
///     executes, and how it reports a changed set it cannot determine. Driven
///     through a real <see cref="CommandApp" /> against a temporary git repository with its own
///     <c>.kyber-weave/kyber-weave.yml</c>.
/// </summary>
/// <remarks>
///     The only program any gate runs is <c>git</c>, or a program the test names on purpose to be missing, so the
///     same assertions hold on macOS and Linux. Assertions read the boundary a caller sees: the exit code, the rule
///     identifiers rendered to the console, and the gate report written by <c>--out</c>. A gate that must not start
///     proves it by leaving no mark in the repository's own git configuration, which the test reads back.
/// </remarks>
public sealed class ReviewGatesCouncilCommandTests : ReviewGatesCommandTestBase
{
    private const string GateSkipped = "KW-REVIEW-026";
    private const string InvalidInput = "KW-REVIEW-028";
    private const string GateFailed = "KW-REVIEW-022";
    private const string GateNotStarted = "KW-REVIEW-033";
    private const string ChangedSetUnknown = "KW-REVIEW-034";
    private const string ExplicitPathsExecuteNoGates = "KW-REVIEW-066";
    private const string StartedMarkerKey = "council.started";
    private const string OtherStartedMarkerKey = "council.other-started";
    private const string MissingProgram = "kw-task3-no-such-program";
    public ReviewGatesCouncilCommandTests()
        : base(TestGitRepositoryTemplate.CreateReviewGatesCouncilRepository)
    {
    }

    // -----------------------------------------------------------------------------------------
    // Configuration fixtures and harness.
    // -----------------------------------------------------------------------------------------

    /// <summary>A probe that must never start; starting it sets a marker that the test reads back.</summary>
    private static string MustNotRunConfiguration => $"""
                                                      review:
                                                        gates:
                                                          - id: must-not-run
                                                            include: ["**/*.cs"]
                                                            run: [git, config, --local, {StartedMarkerKey}, yes]
                                                      """;

    /// <summary>The repository-wide <c>review.gates</c> list, with one ungated probe.</summary>
    private static string RepositoryGateConfiguration => """
                                                         review:
                                                           gates:
                                                             - id: repository-wide
                                                               run: [git, --version]
                                                         """;

    private static string OtherOs => OperatingSystem.IsWindows() ? "unix" : "windows";

    // -----------------------------------------------------------------------------------------
    // Include-based selection: a council gate runs when its include matches the changed set.
    // -----------------------------------------------------------------------------------------

    [Fact]
    public void AGateWhoseIncludeMatchesNoChangedFileIsSkippedAndNotReportedPassed()
    {
        // Without this skip, every council gate runs on every change, however small.
        WriteConfiguration("""
                           review:
                             gates:
                               - id: markdown-lint
                                 include: ["**/*.md"]
                                 run: [git, --version]
                           """);
        ChangeTracked("src/a.cs");

        CliRun run = Cli(GatesCommand("--base", "HEAD", "--format", "json"));

        AssertExitCode(0, run);
        AssertDiagnostic(run.Output, GateSkipped, "INFO");
        using JsonDocument report = ReadReport();
        AssertSkipped(run, report, "markdown-lint");
    }

    [Fact]
    public void AGateWhoseIncludeMatchesAChangedFileRuns()
    {
        WriteConfiguration("""
                           review:
                             gates:
                               - id: csharp-lint
                                 include: ["**/*.cs"]
                                 run: [git, --version]
                           """);
        ChangeTracked("src/a.cs");

        CliRun run = Cli(GatesCommand("--base", "HEAD"));

        AssertExitCode(0, run);
        Assert.DoesNotContain(GateSkipped, run.Output, StringComparison.Ordinal);
        using JsonDocument report = ReadReport();
        Assert.Equal(["csharp-lint"], GateIds(report));
        Assert.True(GatePassed(report, "csharp-lint"));
    }

    [Fact]
    public void AGateWithNoIncludeRunsEvenWhenNothingChanged()
    {
        // A gate with no include is not scoped by the changed set, so it runs on every change.
        WriteConfiguration("""
                           review:
                             gates:
                               - id: always-on
                                 run: [git, --version]
                           """);

        CliRun run = Cli(GatesCommand());

        AssertExitCode(0, run);
        using JsonDocument report = ReadReport();
        Assert.Equal(["always-on"], GateIds(report));
        Assert.True(GatePassed(report, "always-on"));
    }

    [Fact]
    public void AGateForAnotherOperatingSystemIsSkippedAndNotReportedPassed()
    {
        WriteConfiguration($"""
                            review:
                              gates:
                                - id: other-os-probe
                                  os: {OtherOs}
                                  run: [git, --version]
                            """);

        CliRun run = Cli(GatesCommand("--format", "json"));

        AssertExitCode(0, run);
        AssertDiagnostic(run.Output, GateSkipped, "INFO");
        using JsonDocument report = ReadReport();
        AssertSkipped(run, report, "other-os-probe");
    }

    // -----------------------------------------------------------------------------------------
    // Unknown changed set: an unresolvable base runs every include gate and says why.
    // -----------------------------------------------------------------------------------------

    [Fact]
    public void AnUnresolvableBaseRunsEveryIncludeGateAndSaysWhyNoneWasSkipped()
    {
        // Fail closed: a gate dropped on a guess would hide the evidence it exists to give.
        WriteConfiguration("""
                           review:
                             gates:
                               - id: markdown-lint
                                 include: ["**/*.md"]
                                 run: [git, --version]
                           """);
        ChangeTracked("src/a.cs");

        CliRun run = Cli(GatesCommand("--base", "no-such-ref", "--format", "json"));

        AssertExitCode(0, run);
        AssertDiagnostic(run.Output, ChangedSetUnknown, "INFO");
        AssertRendered(run, "gates with include ran unscoped");
        Assert.DoesNotContain(GateSkipped, run.Output, StringComparison.Ordinal);
        using JsonDocument report = ReadReport();
        Assert.Equal(["markdown-lint"], GateIds(report));
        Assert.True(GatePassed(report, "markdown-lint"));
    }

    // -----------------------------------------------------------------------------------------
    // Agent-only options: --paths and --base scope council gates; --task and --fix still need --agent.
    // -----------------------------------------------------------------------------------------

    [Fact]
    public void PathsAreAcceptedWithoutAgentAndScopeTheRun()
    {
        WriteConfiguration("""
                           review:
                             gates:
                               - id: csharp-lint
                                 include: ["**/*.cs"]
                                 run: [git, --version]
                               - id: markdown-lint
                                 include: ["**/*.md"]
                                 run: [git, --version]
                           """);

        CliRun run = Cli(GatesCommand("--paths", "src/a.cs", "--format", "json"));

        AssertExitCode(0, run);
        AssertDiagnostic(run.Output, GateSkipped, "INFO");
        using JsonDocument report = ReadReport();
        Assert.Equal(["csharp-lint"], GateIds(report));
    }

    [Theory]
    [InlineData("--task=t2r")]
    [InlineData("--fix")]
    public void TaskAndFixStillRequireAgent(string flag)
    {
        AssertRefusedWithoutAgent(flag, RepositoryGateConfiguration);
    }

    [Theory]
    [InlineData("--paths=../outside.cs")]
    [InlineData("--paths=-rf")]
    [InlineData("--base=--output=x")]
    public async Task AnUnsafeInputIsRefusedBeforeAnyCouncilGateStarts(string unsafeOption)
    {
        // Refused input reports KW-REVIEW-028 and exits 1, the same as with --agent; no gate may start.
        WriteConfiguration(MustNotRunConfiguration);

        CliRun run = Cli(GatesCommand(unsafeOption));

        AssertExitCode(1, run);
        AssertRendered(run, InvalidInput);
        Assert.NotEqual(0, (await Git("config", "--local", "--get", StartedMarkerKey)).ExitCode);
    }

    // -----------------------------------------------------------------------------------------
    // A gate whose program does not exist: reported as not started, distinct from a failed check.
    // -----------------------------------------------------------------------------------------

    [Fact]
    public void AGateWhoseProgramIsMissingIsReportedAsNotStartedNotAsFailed()
    {
        WriteConfiguration($"""
                            review:
                              gates:
                                - id: missing-tool
                                  blocking: true
                                  run: [{MissingProgram}]
                            """);

        CliRun run = Cli(GatesCommand("--format", "json"));

        AssertExitCode(1, run);
        AssertDiagnostic(run.Output, GateNotStarted, "ERROR");
        AssertRendered(run, MissingProgram);
        Assert.DoesNotContain(GateFailed, run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void AMissingProgramInANonBlockingGateIsAWarningAndDoesNotFailTheRun()
    {
        WriteConfiguration($"""
                            review:
                              gates:
                                - id: missing-tool
                                  blocking: false
                                  run: [{MissingProgram}]
                            """);

        CliRun run = Cli(GatesCommand("--format", "json"));

        AssertExitCode(0, run);
        AssertDiagnostic(run.Output, GateNotStarted, "WARNING");
        Assert.DoesNotContain(GateFailed, run.Output, StringComparison.Ordinal);
    }

    /// <summary>
    /// A full-suite gate refused for a run with no <c>--council</c> never started, so it is reported as
    /// <c>KW-REVIEW-033</c> at Error and never as <c>KW-REVIEW-022</c>. The other gates still run.
    /// </summary>
    /// <remarks>
    /// Regression guard: the refusal used to reuse the failed-check id, which told a reader that the suite ran and failed.
    /// The refusal applies only when stdin is redirected, which is how a dev agent's shell runs. From an interactive
    /// terminal the operator may run anything, so the test is skipped there rather than asserting a refusal that cannot happen.
    /// </remarks>
    [Fact]
    public async Task ARefusedFullSuiteGateIsReportedAsNotStartedNotAsFailedAndTheOtherGatesStillRun()
    {
        if (!Console.IsInputRedirected)
            throw SkipException.ForSkip("stdin is an interactive terminal, so a full-suite gate is not refused here.");

        WriteConfiguration($"""
                            review:
                              gates:
                                - id: test
                                  full-suite: true
                                  run: [git, config, --local, {StartedMarkerKey}, yes]
                                - id: repository-wide
                                  run: [git, --version]
                            """);

        CliRun run = Cli(GatesCommand("--format", "json"));

        AssertExitCode(1, run);
        AssertRendered(run, "test: refused");
        AssertDiagnostic(run.Output, GateNotStarted, "ERROR");
        Assert.DoesNotContain(GateFailed, run.Output, StringComparison.Ordinal);
        Assert.NotEqual(0, (await Git("config", "--local", "--get", StartedMarkerKey)).ExitCode);
        using JsonDocument report = ReadReport();
        Assert.True(GatePassed(report, "repository-wide"));
    }

    // -----------------------------------------------------------------------------------------
    // --all flag and clean tree selection contracts.
    // -----------------------------------------------------------------------------------------

    [Fact]
    public void ReviewGates_WithCleanTree_SkipsIncludeGatesWithKWREVIEW026()
    {
        WriteConfiguration("""
                           review:
                             gates:
                               - id: scoped-gate
                                 include: ["src/**"]
                                 run: [git, --version]
                               - id: unscoped-gate
                                 run: [git, --version]
                           """);

        CliRun run = Cli(GatesCommand("--base", "HEAD", "--format", "json"));

        AssertExitCode(0, run);
        AssertDiagnostic(run.Output, GateSkipped, "INFO");
        using JsonDocument report = ReadReport();
        Assert.Equal(["unscoped-gate"], GateIds(report));
        Assert.True(GatePassed(report, "unscoped-gate"));
        AssertSkipped(run, report, "scoped-gate");
    }

    [Fact]
    public async Task ReviewGates_WithAllFlag_RunsAllGatesEvenWhenDiffMatchesSubset()
    {
        WriteConfiguration("""
                           review:
                             gates:
                               - id: dotnet-build
                                 include: ["src/**"]
                                 run: [git, --version]
                               - id: dash-lint
                                 include: ["dash/**"]
                                 run: [git, --version]
                           """);
        WriteRepositoryFile("dash/index.ts", "// ts\n");
        await MustGit("add", "dash/index.ts");
        await Commit("add dash");
        ChangeTracked("dash/index.ts");

        CliRun run = Cli(GatesCommand("--all", "--format", "json"));

        AssertExitCode(0, run);
        Assert.DoesNotContain(GateSkipped, run.Output, StringComparison.Ordinal);
        using JsonDocument report = ReadReport();
        Assert.Equal(["dotnet-build", "dash-lint"], GateIds(report));
        Assert.True(GatePassed(report, "dotnet-build"));
        Assert.True(GatePassed(report, "dash-lint"));
    }

    [Theory]
    [InlineData("--agent", "csharp-dev")]
    [InlineData("--base", "HEAD")]
    [InlineData("--paths", "dash/foo.ts")]
    public void ReviewGates_WithAllAndContradictoryFlag_ExitsWithClientInputError(string flag, string value)
    {
        WriteConfiguration(RepositoryGateConfiguration);

        CliRun run = Cli(GatesCommand("--all", flag, value));

        AssertExitCode(ClientInputExitCode, run);
        AssertRendered(run, InvalidInput);
    }

    // -----------------------------------------------------------------------------------------
    // --all stops the run at a refused full-suite gate; a scoped run keeps the other gates.
    // -----------------------------------------------------------------------------------------

    /// <summary>
    /// Under <c>--all</c>, a refused full-suite gate stops the run before any gate starts, and the command exits 1.
    /// </summary>
    /// <remarks>
    /// <c>--all</c> is the shape a caller uses to run the whole declared suite at once. Refusing one gate and then
    /// running the other fifteen would spend the run on a suite the caller was just told it may not have, and the
    /// report would read as a review that ran. Both probe gates only write a marker into the repository's git
    /// configuration, so "did not start" is a fact the test reads back rather than an absent log line.
    /// </remarks>
    [Fact]
    public async Task ReviewGates_WithAllAndARefusedFullSuiteGate_StopsBeforeAnyGateStarts()
    {
        if (!Console.IsInputRedirected)
            throw SkipException.ForSkip("stdin is an interactive terminal, so a full-suite gate is not refused here.");

        WriteConfiguration($"""
                            review:
                              gates:
                                - id: test
                                  full-suite: true
                                  run: [git, config, --local, {StartedMarkerKey}, yes]
                                - id: repository-wide
                                  run: [git, config, --local, {OtherStartedMarkerKey}, yes]
                            """);

        CliRun run = Cli(GatesCommand("--all", "--format", "json"));

        AssertExitCode(1, run);
        AssertRendered(run, "test: refused");
        AssertDiagnostic(run.Output, GateNotStarted, "ERROR");
        Assert.DoesNotContain(GateFailed, run.Output, StringComparison.Ordinal);
        Assert.NotEqual(0, (await Git("config", "--local", "--get", StartedMarkerKey)).ExitCode);
        Assert.NotEqual(
            0,
            (await Git("config", "--local", "--get", OtherStartedMarkerKey)).ExitCode);
    }

    /// <summary>
    /// A scoped run without <c>--council</c> keeps today's behaviour: the refused gate is reported and the other
    /// gates still run.
    /// </summary>
    /// <remarks>
    /// The pre-push self-review depends on the other gates running: it runs the declared suite without
    /// <c>--council</c>, and the refusal of the full-suite gate is one line in its report, not the end of its evidence.
    /// Scoping by <c>--paths</c> is the shape a task gate and the self-review use.
    /// </remarks>
    [Fact]
    public async Task ReviewGates_ScopedWithoutCouncil_StillRunsTheOtherGatesAfterARefusal()
    {
        if (!Console.IsInputRedirected)
            throw SkipException.ForSkip("stdin is an interactive terminal, so a full-suite gate is not refused here.");

        WriteConfiguration($"""
                            review:
                              gates:
                                - id: test
                                  full-suite: true
                                  run: [git, config, --local, {StartedMarkerKey}, yes]
                                - id: csharp-lint
                                  include: ["**/*.cs"]
                                  run: [git, --version]
                            """);
        ChangeTracked("src/a.cs");

        CliRun run = Cli(GatesCommand("--paths", "src/a.cs", "--format", "json"));

        AssertExitCode(1, run);
        AssertRendered(run, "test: refused");
        AssertDiagnostic(run.Output, GateNotStarted, "ERROR");
        Assert.NotEqual(0, (await Git("config", "--local", "--get", StartedMarkerKey)).ExitCode);
        using JsonDocument report = ReadReport();
        Assert.True(
            GatePassed(report, "csharp-lint"),
            $"The scoped run must still execute the gates it may run; the report holds '{string.Join(", ", GateIds(report))}'.");
    }

    // -----------------------------------------------------------------------------------------
    // --gate runs exactly the gate or gates it names.
    // -----------------------------------------------------------------------------------------

    /// <summary>
    /// <c>--gate</c> runs the one gate it names and no other, so a reviewer re-checks a single gate without
    /// paying for the whole suite again.
    /// </summary>
    /// <remarks>
    /// The gate named is the first, and the second gate is a marker write, so a run that quietly executes the whole
    /// list is caught by the marker rather than only by the report.
    /// </remarks>
    [Fact]
    public async Task ReviewGates_WithGateOption_RunsOnlyTheNamedGate()
    {
        WriteConfiguration($"""
                            review:
                              gates:
                                - id: first-gate
                                  run: [git, --version]
                                - id: second-gate
                                  run: [git, config, --local, {StartedMarkerKey}, yes]
                            """);

        CliRun run = Cli(GatesCommand("--gate", "first-gate", "--format", "json"));

        AssertExitCode(0, run);
        using JsonDocument report = ReadReport();
        Assert.Equal(["first-gate"], GateIds(report));
        Assert.NotEqual(0, (await Git("config", "--local", "--get", StartedMarkerKey)).ExitCode);
    }

    /// <summary>
    /// <c>--gate</c> is repeatable: each named gate runs, in declaration order, and the gate nobody named does not.
    /// </summary>
    [Fact]
    public async Task ReviewGates_WithRepeatedGateOption_RunsEachNamedGateAndNoOther()
    {
        WriteConfiguration($"""
                            review:
                              gates:
                                - id: first-gate
                                  run: [git, --version]
                                - id: unnamed-gate
                                  run: [git, config, --local, {StartedMarkerKey}, yes]
                                - id: last-gate
                                  run: [git, --version]
                            """);

        CliRun run = Cli(GatesCommand("--gate", "first-gate", "--gate", "last-gate", "--format", "json"));

        AssertExitCode(0, run);
        using JsonDocument report = ReadReport();
        Assert.Equal(["first-gate", "last-gate"], GateIds(report));
        Assert.NotEqual(0, (await Git("config", "--local", "--get", StartedMarkerKey)).ExitCode);
    }

    /// <summary>
    /// Naming a full-suite gate with <c>--gate</c> and no <c>--council</c> is refused exactly as it is anywhere
    /// else: the gate never starts, the refusal is <c>KW-REVIEW-033</c> at Error, and the run exits 1.
    /// </summary>
    [Fact]
    public async Task ReviewGates_WithGateNamingAFullSuiteGateWithoutCouncil_IsRefusedTheSameWay()
    {
        if (!Console.IsInputRedirected)
            throw SkipException.ForSkip("stdin is an interactive terminal, so a full-suite gate is not refused here.");

        WriteConfiguration($"""
                            review:
                              gates:
                                - id: test
                                  full-suite: true
                                  run: [git, config, --local, {StartedMarkerKey}, yes]
                            """);

        CliRun run = Cli(GatesCommand("--gate", "test", "--format", "json"));

        AssertExitCode(1, run);
        AssertRendered(run, "test: refused");
        AssertDiagnostic(run.Output, GateNotStarted, "ERROR");
        Assert.DoesNotContain(GateFailed, run.Output, StringComparison.Ordinal);
        Assert.NotEqual(0, (await Git("config", "--local", "--get", StartedMarkerKey)).ExitCode);
    }

    [Fact]
    public void ExplicitPathsThatMatchNoAppliesWhenAreRefusedBeforeAnyGateRuns()
    {
        WriteConfiguration("""
                           review:
                             gates:
                               - id: dash-only
                                 applies-when:
                                   paths: ["dash/**"]
                                 run: [git, --version]
                           """);

        CliRun run = Cli(GatesCommand("--paths", "src/a.cs", "--format", "json"));

        AssertExitCode(1, run);
        AssertRendered(run, ExplicitPathsExecuteNoGates);
    }

    [Fact]
    public void ExplicitPathsWithNoGatesDeclaredExitOne()
    {
        WriteConfiguration("review:\n  gates: []\n");

        CliRun run = Cli(GatesCommand("--paths", "src/a.cs", "--format", "json"));

        AssertExitCode(1, run);
        AssertRendered(run, ExplicitPathsExecuteNoGates);
    }

    [Fact]
    public void ARefusedSingleGateRecheckStripsOnlyTheRequestedGateAndClearsTrustAfterRewrite()
    {
        WriteConfiguration("""
                           review:
                             gates:
                               - id: csharp-lint
                                 include: ["**/*.cs"]
                                 run: [git, --version]
                               - id: markdown-lint
                                 include: ["**/*.md"]
                                 run: [git, --version]
                           """);
        File.WriteAllText(
            ReportPath,
            ReviewJson.Write(new GateReport(
                GateReport.CurrentSchema,
                [
                    new GateResult("csharp-lint", true, 0, "ok"),
                    new GateResult("markdown-lint", true, 0, "ok"),
                ])));

        CliRun run = Cli(GatesCommand("--gate", "markdown-lint", "--paths", "src/a.cs", "--format", "json"));

        AssertExitCode(1, run);
        AssertRendered(run, ExplicitPathsExecuteNoGates);
        using JsonDocument report = ReadReport();
        Assert.Equal(["csharp-lint"], GateIds(report));
        Assert.True(GatePassed(report, "csharp-lint"));
        Assert.False(File.Exists(ReportPath + ".trust.json"));
    }

    /// <summary>
    ///     The gate must be explicitly reported skipped (a KW-REVIEW-026 diagnostic naming it), so a gate that
    ///     vanished from the plan cannot pass as skipped; it must also never read as passed.
    /// </summary>
    private static void AssertSkipped(CliRun run, JsonDocument report, string id)
    {
        AssertRendered(run, $"{id}: skipped,");
        if (GateIds(report).Contains(id))
            Assert.False(GatePassed(report, id), $"Gate '{id}' was reported passed, but it should have been skipped.");
    }
}
