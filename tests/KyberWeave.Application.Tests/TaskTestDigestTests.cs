using KyberWeave.Core.Review;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// The short form of a task gate's run: a worker reads pass or fail, the totals and each failing test with its first
/// error line, never the raw output, which a harness spills to a file once it passes about 20 KB.
/// </summary>
public sealed class TaskTestDigestTests
{
    private const string Log = ".agent_scratchpad/t1/logs/tests.log";

    private static string VsTestSummary(int failed, int passed) =>
        $"Failed!  - Failed:    {failed}, Passed:    {passed}, Skipped:     0, Total:    {failed + passed}, Duration: 1 s - Acme.Tests.dll (net10.0)";

    [Fact]
    public void AFailingRunNamesEachFailingTestWithTheFirstLineOfItsError()
    {
        string output = string.Join('\n',
            "[xUnit.net 00:00:00.41]     Acme.Tests.OrdersTests.Total_WhenTwoLines_IsTheirSum [FAIL]",
            TestRunnerOutputSamples.VsTestFailure("Acme.Tests.OrdersTests.Total_WhenTwoLines_IsTheirSum", "Assert.Equal() Failure: Values differ"),
            TestRunnerOutputSamples.VsTestFailure("Acme.Tests.OrdersTests.Cancel_WhenShipped_Throws", "Assert.Throws() Failure: No exception was thrown"),
            VsTestSummary(2, 7));

        IReadOnlyList<string> lines = TaskTestDigest.Lines("tests", passed: false, output, Log);

        Assert.Equal(
            [
                "tests: FAIL — tests: total=9 failed=2 passed=7",
                "  Acme.Tests.OrdersTests.Total_WhenTwoLines_IsTheirSum — Assert.Equal() Failure: Values differ",
                "  Acme.Tests.OrdersTests.Cancel_WhenShipped_Throws — Assert.Throws() Failure: No exception was thrown",
                "  full output: " + Log,
            ],
            lines);
    }

    [Fact]
    public void TheTestingPlatformsAssemblyLineUnderAFailedTestIsSkippedForItsAssertion()
    {
        string output = string.Join('\n',
            "failed Acme.Tests.OrdersTests.Total_IsTheSum (0ms)",
            "  from /repo/artifacts/bin/Acme.Tests/release/Acme.Tests.dll (net10.0|arm64)",
            "  Assert.Equal() Failure: Collections differ at index 0",
            "    at Acme.Tests.OrdersTests.Total_IsTheSum() in /repo/tests/OrdersTests.cs:51",
            "Test run summary: Failed!",
            "  total: 5",
            "  failed: 1",
            "  succeeded: 4");

        IReadOnlyList<string> lines = TaskTestDigest.Lines("tests", passed: false, output, null);

        Assert.Equal(
            ["tests: FAIL — tests: total=5 failed=1 passed=4", "  Acme.Tests.OrdersTests.Total_IsTheSum — Assert.Equal() Failure: Collections differ at index 0"],
            lines);
    }

    [Fact]
    public void AFilterThatMatchedNoTestIsNeverReportedAsAPass()
    {
        IReadOnlyList<string> lines = TaskTestDigest.Lines("tests", passed: true, "No test matches the given testcase filter `FullyQualifiedName~Nope`", null);

        Assert.StartsWith("tests: NO TESTS RAN", Assert.Single(lines), StringComparison.Ordinal);
    }

    [Fact]
    public void ATestWhoseNameStartsAnotherTestsNameGetsItsOwnError()
    {
        string[] output =
        [
            "  Failed Acme.Tests.OrdersTests.Total_WhenEmpty [1 ms]",
            "  Error Message:",
            "   the longer test's error",
            "  Failed Acme.Tests.OrdersTests.Total [1 ms]",
            "  Error Message:",
            "   the shorter test's error",
        ];

        Assert.Equal("the shorter test's error", TaskTestDigest.FirstErrorLine(output, "Acme.Tests.OrdersTests.Total"));
    }

    [Fact]
    public void APassingRunIsOneLineWithItsTotals()
    {
        IReadOnlyList<string> lines = TaskTestDigest.Lines(
            "tests", passed: true, "Passed!  - Failed:     0, Passed:    41, Skipped:     0, Total:    41, Duration: 2 s", Log);

        Assert.Equal(["tests: PASS — tests: total=41 failed=0 passed=41", "  full output: " + Log], lines);
    }

    [Fact]
    public void ACompileFailureIsAFailingRunThatListsTheCompilerErrors()
    {
        string output = string.Join('\n',
            "/repo/tests/Acme.Tests/OrdersTests.cs(12,17): error CS0246: The type or namespace name 'OrderTotals' could not be found [/repo/tests/Acme.Tests/Acme.Tests.csproj]",
            "/repo/tests/Acme.Tests/OrdersTests.cs(20,9): error CS0103: The name 'Cancel' does not exist in the current context [/repo/tests/Acme.Tests/Acme.Tests.csproj]",
            "Build FAILED.");

        IReadOnlyList<string> lines = TaskTestDigest.Lines("dotnet-build", passed: false, output, null);

        Assert.Equal("dotnet-build: FAIL — the build failed with 2 compile errors, so no test ran", lines[0]);
        Assert.Contains("  /repo/tests/Acme.Tests/OrdersTests.cs: CS0246 The type or namespace name 'OrderTotals' could not be found", lines);
        Assert.Equal(3, lines.Count);
    }

    [Fact]
    public void TheOutputIsBoundedHoweverManyTestsFailAndHoweverLongTheirErrorsAre()
    {
        string longAssertion = "Assert.Equal() Failure: " + new string('x', 5000);
        string output = string.Join('\n', Enumerable.Range(0, 400)
            .Select(index => TestRunnerOutputSamples.VsTestFailure($"Acme.Tests.OrdersTests.Case{index}", longAssertion))
            .Append(VsTestSummary(400, 0)));

        IReadOnlyList<string> lines = TaskTestDigest.Lines("tests", passed: false, output, Log);

        Assert.True(output.Length > 2_000_000);
        Assert.Equal(TaskTestDigest.MaxItems + 3, lines.Count);
        Assert.All(lines, line => Assert.True(line.Length <= TaskTestDigest.MaxLineLength, line));
        Assert.Contains("  and 390 more", lines);
        Assert.True(string.Join('\n', lines).Length < 4_000);
    }

    [Fact]
    public void AFailureWithNoTestSummaryOrCompileErrorShowsItsLastLines()
    {
        IReadOnlyList<string> lines = TaskTestDigest.Lines("format-style", passed: false, "one\ntwo\nthree\nfour\n", null);

        Assert.Equal(["format-style: FAIL — no test summary or compile error in its output; its last lines:", "  two", "  three", "  four"], lines);
    }

    /// <summary>A scanner prints advice after each finding, so its last lines alone would not say which line to fix.</summary>
    [Fact]
    public void AScannerFailureNamesEachFileAndLine()
    {
        string root = "/" + new string('r', 150);
        string output = $"""
            {root}/src/Seed.cs(7,9): error SW003: Empty catch block swallows exceptions without handling
                Code: catch {"{ }"}
                Fix: Add proper exception handling

            tests/SeedTests.cs(4,6): warning SW004: Test uses Task.Delay(1000)
                Fix: Replace Task.Delay

            Scan complete: 2 issue(s) found
            """;

        IReadOnlyList<string> lines = TaskTestDigest.Lines("slopwatch", passed: false, output, null);

        Assert.Equal("slopwatch: FAIL — 2 findings:", lines[0]);
        Assert.EndsWith("/src/Seed.cs(7,9): error SW003: Empty catch block swallows exceptions without handling", lines[1], StringComparison.Ordinal);
        Assert.Equal("  tests/SeedTests.cs(4,6): warning SW004: Test uses Task.Delay(1000)", lines[2]);
        Assert.Contains("/src/Seed.cs(7,9): error SW003", TaskTestDigest.FailingSummary(output), StringComparison.Ordinal);
    }

    /// <summary>The count is only useful when it is complete: analyzer codes differ in case, and a project error has no line.</summary>
    [Fact]
    public void AnAnalyzerFailureCountsEveryCodeAndErrorsWithoutALine()
    {
        const string output = """
            src/A.cs(3,5): error CA1822: Member can be marked static
            tests/ATests.cs(9,9): error xUnit2013: Do not use Assert.Equal() to check for collection size
            src/A.csproj : error NU1101: Unable to find package Nope
            """;

        IReadOnlyList<string> lines = TaskTestDigest.Lines("dotnet-build", passed: false, output, null);

        Assert.Equal(
            [
                "dotnet-build: FAIL — 3 findings:",
                "  src/A.cs(3,5): error CA1822: Member can be marked static",
                "  tests/ATests.cs(9,9): error xUnit2013: Do not use Assert.Equal() to check for collection size",
                "  src/A.csproj : error NU1101: Unable to find package Nope",
            ],
            lines);
    }

    /// <summary>A warning may have nothing to do with the failure, so it must not replace the lines that explain it.</summary>
    [Fact]
    public void WarningsAloneKeepTheLastLines()
    {
        IReadOnlyList<string> lines = TaskTestDigest.Lines(
            "publish", passed: false, "src/A.cs(3,5): warning CA1822: Member can be marked static\nThe disk is full", null);

        Assert.Equal(["publish: FAIL — 1 finding:", "  src/A.cs(3,5): warning CA1822: Member can be marked static", "  The disk is full"], lines);
    }

    [Fact]
    public void ErrorsAreListedBeforeWarnings()
    {
        IReadOnlyList<string> lines = TaskTestDigest.Lines(
            "scan", passed: false, "a.cs(1,1): warning SW004: Delay\nb.cs(2,2): error SW003: Empty catch", null);

        Assert.Equal(["scan: FAIL — 2 findings:", "  b.cs(2,2): error SW003: Empty catch", "  a.cs(1,1): warning SW004: Delay"], lines);
    }

    /// <summary>The severity is the word before the code, not any mention of an error in the message.</summary>
    [Fact]
    public void AWarningWhoseMessageMentionsAnErrorIsStillAWarning()
    {
        IReadOnlyList<string> lines = TaskTestDigest.Lines(
            "publish", passed: false, "src/A.cs(3,5): warning CA1: Logs 'failed: error 5'\nThe disk is full", null);

        Assert.Equal(["publish: FAIL — 1 finding:", "  src/A.cs(3,5): warning CA1: Logs 'failed: error 5'", "  The disk is full"], lines);
    }

    [Fact]
    public void APassingRunDoesNotReportItsWarnings()
    {
        Assert.Equal(["build: PASS"], TaskTestDigest.Lines("build", passed: true, "src/A.cs(3,5): warning CA1822: Static", null));
    }

    [Fact]
    public void TwoLongPathsThatShortenAlikeAreStillTwoFindings()
    {
        string tail = new string('d', 100) + "/A.cs(1,1): error SW003: Empty catch";

        IReadOnlyList<string> lines = TaskTestDigest.Lines("scan", passed: false, $"/one/{tail}\n/two/{tail}", null);

        Assert.Equal("scan: FAIL — 2 findings:", lines[0]);
        Assert.Equal(3, lines.Count);
    }

    [Fact]
    public void ARepeatedFindingCountsOnceAndTheRestAreCounted()
    {
        IEnumerable<string> findings = Enumerable.Range(1, TaskTestDigest.MaxItems + 2).Select(line => $"a.cs({line},1): error SW003: Empty catch");
        string output = string.Join('\n', findings.Concat(findings));

        IReadOnlyList<string> lines = TaskTestDigest.Lines("scan", passed: false, output, null);

        Assert.Equal($"scan: FAIL — {TaskTestDigest.MaxItems + 2} findings:", lines[0]);
        Assert.Equal(TaskTestDigest.MaxItems + 2, lines.Count);
        Assert.Equal("  and 2 more", lines[^1]);
    }
}
