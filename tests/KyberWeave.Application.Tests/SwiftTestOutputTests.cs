using System.Text.RegularExpressions;
using KyberWeave.Core.Review;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>What <c>swift test</c> and the Swift compiler print, copied from real runs of Swift 6.4.</summary>
public sealed class SwiftTestOutputTests
{
    private const string BothKindsFailed =
        """
        Test Case '-[HoursCoreTests.OldTests testFine]' passed (0.000 seconds).
        /work/Tests/HoursCoreTests/Planted.swift:4: error: -[HoursCoreTests.OldTests testOld] : XCTAssertEqual failed: ("1") is not equal to ("2")
        Test Case '-[HoursCoreTests.OldTests testOld]' failed (0.065 seconds).
        Test Suite 'OldTests' failed at 2027-01-01 18:18:13.676.
        	 Executed 2 tests, with 1 failure (0 unexpected) in 0.065 (0.066) seconds
        Test Suite 'HoursCoreTests.xctest' failed at 2027-01-01 18:18:13.677.
        	 Executed 2 tests, with 1 failure (0 unexpected) in 0.065 (0.066) seconds
        ✘ Test plantedFailure() recorded an issue at Planted.swift:3:31: Expectation failed: 1 + 1 == 3
        ✘ Test plantedFailure() failed after 0.001 seconds with 1 issue.
        ✔ Test isInside() passed after 0.005 seconds.
        ✘ Test run with 22 tests in 3 suites failed after 0.006 seconds with 1 issue.
        """;

    private static readonly RedLanguage Swift = RedLanguages.All.Single(language => language.Name == "Swift");

    [Fact]
    public void TheTestsOfBothKindsAreCountedTogether()
    {
        Assert.Equal(new TestRunSummary(24, 2), Swift.ReadTests(BothKindsFailed));
        Assert.Equal(["HoursCoreTests.OldTests testOld", "plantedFailure()"], Swift.FailedTests(BothKindsFailed));
        Assert.Equal("XCTAssertEqual failed: (\"1\") is not equal to (\"2\")", Swift.Assertion(BothKindsFailed));
    }

    [Theory]
    [InlineData("✔ Test run with 21 tests in 3 suites passed after 0.006 seconds.", 21)]
    [InlineData("\t Executed 1 test, with 0 failures (0 unexpected) in 0.000 (0.001) seconds", 1)]
    [InlineData("\t Executed 5 tests, with 2 tests skipped and 0 failures (0 unexpected) in 0.000 (0.001) seconds", 5)]
    public void ARunThatPassedHasNoFailure(string output, int total)
    {
        Assert.Equal(new TestRunSummary(total, 0), Swift.ReadTests(output));
        Assert.False(Swift.ZeroTests(0, output));
    }

    [Fact]
    public void ABuildAloneIsNoRunAndAnEmptyRunHasNoTests()
    {
        Assert.Null(Swift.ReadTests("Build complete! (19.03s)"));
        Assert.True(Swift.ZeroTests(0, "\t Executed 0 tests, with 0 failures (0 unexpected) in 0.000 (0.000) seconds"));
        Assert.DoesNotContain(RedLanguages.All, language => language.Name != "Swift" && language.ReadTests(BothKindsFailed) is not null);
    }

    [Theory]
    [InlineData("\u001b[1;31merror: \u001b[1;39mcannot find 'undefinedThing' in scope\u001b[0;0m", "cannot find", "undefinedThing", "")]
    [InlineData("error: cannot find type 'NoType' in scope", "cannot find", "NoType", "")]
    [InlineData("\u001b[1;31merror: \u001b[1;39mvalue of type 'String' has no member 'noMember'\u001b[0;0m", "has no member", "noMember", "String")]
    public void AMissingNameIsReadFromTheCompiler(string error, string code, string symbol, string owner)
    {
        Match found = Swift.Diagnostic.Match($"/work/Tests/Planted.swift:1:12: {error}");

        Assert.Equal("/work/Tests/Planted.swift", found.Groups["file"].Value);
        Assert.Equal(code, found.Groups["code"].Value);
        Match name = Swift.MissingSymbolCodes[code].Match(found.Groups["message"].Value);
        Assert.Equal((symbol, owner), (name.Groups["symbol"].Value, name.Groups["owner"].Value));
    }

    [Fact]
    public void AnotherCompilerErrorIsNoMissingName()
    {
        Match found = Swift.Diagnostic.Match("/work/A.swift:1:12: error: missing return in a function");

        Assert.Equal((string.Empty, "missing return in a function"), (found.Groups["code"].Value, found.Groups["message"].Value));
    }
}
