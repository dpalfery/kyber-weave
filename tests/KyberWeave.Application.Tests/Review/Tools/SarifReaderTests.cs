using KyberWeave.Application.Review.Tools;
using KyberWeave.Domain.Review.Skeptic;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Tools;

/// <summary>Tools write the same format in different ways, and a report that says nothing about the code is never read as a clean one.</summary>
public sealed class SarifReaderTests
{
    private const string Copy = "kw-tool-1/after";

    [Theory]
    [InlineData("""{"uri":"src/A.cs"}""", "src/A.cs")]
    [InlineData("""{"uri":"./src/A%20B.cs"}""", "src/A B.cs")]
    [InlineData("""{"uri":"file:///private/var/kw-tool-1/after/src/A%20B.cs"}""", "src/A B.cs")]
    [InlineData("""{"uri":"file:///var/kw-tool-1/after/src/A.cs"}""", "src/A.cs")]
    [InlineData("""{"uri":"A.cs","uriBaseId":"solutionDir"}""", "dash/server/A.cs")]
    [InlineData("""{"uri":"../A.cs","uriBaseId":"solutionDir"}""", "dash/A.cs")]
    [InlineData("""{"uri":"A.cs","uriBaseId":"nested"}""", "dash/server/deep/A.cs")]
    [InlineData("""{"uri":"src/A.cs","uriBaseId":"unknown"}""", "src/A.cs")]
    [InlineData("""{"index":0}""", "src/Listed.cs")]
    [InlineData("""{"uri":"src/./lib/../A.cs"}""", "src/A.cs")]
    [InlineData("""{"uri":"src/A.cs","uriBaseId":"somewhere"}""", "src/A.cs")]
    [InlineData("""{"uri":"A.cs","uriBaseId":"alias"}""", "dash/server/A.cs")]
    [InlineData("""{"uri":"A.cs","uriBaseId":"empty"}""", "dash/server/A.cs")]
    [InlineData("""{"uri":"A.cs","uriBaseId":"slash"}""", "dash/server/A.cs")]
    [InlineData("""{"uri":"file:///var/kw-tool-1/src/../after/src/A.cs"}""", "src/A.cs")]
    public void AFileIsNamedFromTheRootOfTheRepository(string file, string path) =>
        Assert.Equal(path, Assert.Single(Read(Result($$$"""{"artifactLocation":{{{file}}},"region":{"startLine":3}}""")).Results).Path);

    [Theory]
    [InlineData("file:///usr/lib/sdk/Generated.cs")]
    [InlineData("https://example.com/a.js")]
    [InlineData("https://example.com/kw-tool-1/after/src/A.cs")]
    [InlineData("file:///var/other-kw-tool-1/after/src/A.cs")]
    [InlineData("src/../../A.cs")]
    public void AFileOutsideTheCopyIsLeftOut(string address) =>
        Assert.Empty(Read(Result($$$"""{"artifactLocation":{"uri":"{{{address}}}"}}""")).Results);

    [Theory]
    [InlineData("""{"ruleId":"R1","message":{"text":"bad"}}""", "R1")]
    [InlineData("""{"ruleIndex":1,"message":{"text":"bad"}}""", "Second")]
    [InlineData("""{"rule":{"id":"R2"},"message":{"text":"bad"}}""", "R2")]
    [InlineData("""{"rule":{"index":1},"message":{"text":"bad"}}""", "Second")]
    [InlineData("""{"message":{"text":"bad"}}""", "without a name")]
    public void ARuleIsNamedDirectlyOrByItsPlace(string result, string rule) =>
        Assert.Equal(new ToolResult(string.Empty, 0, rule, "bad"), Assert.Single(Read(result).Results));

    [Theory]
    [InlineData("""{"ruleIndex":1,"message":{"id":"own","arguments":["A","B"]}}""", "A hides B")]
    [InlineData("""{"ruleId":"Second","message":{"id":"own","arguments":["A","B"]}}""", "A hides B")]
    [InlineData("""{"rule":{"index":1},"message":{"id":"own","arguments":["A","B"]}}""", "A hides B")]
    [InlineData("""{"message":{"id":"own"}}""", "own")]
    [InlineData("""{"ruleId":"First","message":{"id":"shared"}}""", "too long")]
    [InlineData("""{"ruleId":"First","message":{"id":"unknown"}}""", "unknown")]
    [InlineData("""{"ruleId":"First"}""", "")]
    public void AMessageCanBeNamedByItsId(string result, string message) => Assert.Equal(message, Assert.Single(Read(result).Results).Message);

    [Theory]
    [InlineData(""" "kind":"pass" """, 0)]
    [InlineData(""" "kind":"fail" """, 1)]
    [InlineData(""" "suppressions":[{"kind":"inSource"}] """, 0)]
    [InlineData(""" "suppressions":[] """, 1)]
    [InlineData(""" "suppressions":[null] """, 1)]
    [InlineData(""" "suppressions":[{"kind":"external","status":"accepted"}] """, 0)]
    [InlineData(""" "suppressions":[{"kind":"external","status":"rejected"}] """, 1)]
    [InlineData(""" "suppressions":[{"kind":"inSource"},{"kind":"external","status":"underReview"}] """, 1)]
    public void OnlyWhatTheToolStandsByCounts(string extra, int results) =>
        Assert.Equal(results, Read($$"""{"ruleId":"R","message":{"text":"bad"},{{extra}}}""").Results.Count);

    [Theory]
    [InlineData("""{"ruleId":"R","message":{"text":"bad"},"locations":[null]}""")]
    [InlineData("""{"ruleId":"R","message":{"text":"bad"},"locations":[{"physicalLocation":{"region":{"startLine":-3}}}]}""")]
    public void AResultWithoutAUsablePlaceIsAboutTheWholeProject(string result) =>
        Assert.Equal(new ToolResult(string.Empty, 0, "R", "bad"), Assert.Single(Read(result).Results));

    [Fact]
    public void AMessageSaysTheSameInBothCopiesAndAResultCountsOnce()
    {
        const string Said = """{"ruleId":"R","message":{"text":"see /var/kw-tool-1/after/src/A.cs\n  twice"}}""";

        ToolReading read = Read($"{Said},{Said}");

        Assert.Equal("see src/A.cs twice", Assert.Single(read.Results).Message);
        Assert.Equal("Lint 2.1", read.Tool);
    }

    [Theory]
    [InlineData("", "not complete")]
    [InlineData("""{"version":"2.1.0","runs":[{"results":[""", "not complete")]
    [InlineData("""{"version":"2.1.0","runs":{}}""", "not complete")]
    [InlineData("""{"version":"1.0.0","runs":[]}""", "not in SARIF 2.1.0")]
    [InlineData("{}", "not in SARIF 2.1.0")]
    [InlineData("""{"version":"2.1.0","runs":[]}""", "holds no run")]
    [InlineData("""{"version":"2.1.0","runs":[null]}""", "has an empty entry")]
    [InlineData("""{"version":"2.1.0","runs":[null,{"results":[]}]}""", "has an empty entry")]
    [InlineData("""{"version":"2.1.0","runs":[{"results":[null]}]}""", "has an empty entry")]
    [InlineData("""{"version":"2.1.0","runs":[{"results":[],"invocations":[null]}]}""", "has an empty entry")]
    [InlineData("""{"version":"2.1.0","runs":[{"results":[],"invocations":[{"executionSuccessful":false}]}]}""", "did not run to the end")]
    public void AReportThatSaysNothingAboutTheCodeIsRefused(string report, string why)
    {
        (ToolReading? reading, string? problem) = SarifReader.Read([report], Copy);

        Assert.Null(reading);
        Assert.Contains(why, problem, StringComparison.Ordinal);
    }

    private static string Result(string place) =>
        """{"ruleId":"R","message":{"text":"bad"},"locations":[{"physicalLocation":PLACE}]}""".Replace("PLACE", place, StringComparison.Ordinal);

    private static ToolReading Read(string results)
    {
        string report =
            """
            {"version":"2.1.0","runs":[{
              "tool":{"driver":{"name":"Lint","semanticVersion":"2.1","rules":[{"id":"First"},{"id":"Second","messageStrings":{"own":{"text":"{0} hides {1}"}}},{"messageStrings":{"own":{"text":"of a rule without a name"}}}],"globalMessageStrings":{"shared":{"text":"too long"}}}},
              "invocations":[{"executionSuccessful":true}],
              "originalUriBaseIds":{"solutionDir":{"uri":"file:///private/var/kw-tool-1/after/dash/server/"},"nested":{"uri":"deep/","uriBaseId":"solutionDir"},"somewhere":{},"alias":{"uriBaseId":"solutionDir"},"empty":{"uri":"","uriBaseId":"solutionDir"},"slash":{"uri":"/","uriBaseId":"solutionDir"}},
              "artifacts":[{"location":{"uri":"src/Listed.cs"}}],
              "results":[RESULTS]}]}
            """;
        (ToolReading? reading, string? problem) = SarifReader.Read([report.Replace("RESULTS", results, StringComparison.Ordinal)], Copy);
        Assert.Null(problem);
        return reading!;
    }
}
