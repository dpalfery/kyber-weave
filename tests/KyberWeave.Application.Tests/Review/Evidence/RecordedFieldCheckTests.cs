using KyberWeave.Application.Review.Evidence;
using KyberWeave.Domain.Review.Evidence;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Evidence;

/// <summary>A field that code reads and the real program never sent is named, and JSON of something else is no proof.</summary>
public sealed class RecordedFieldCheckTests : IDisposable
{
    private readonly InMemoryReviewServices _services = new();

    public void Dispose() => _services.Dispose();

    [Fact]
    public void AFieldThatNoRecordingHoldsIsNamed()
    {
        _services.Write("tests/Fixtures/one.json", """{ "file": "b", "edges": [ { "name": "a", "line": 3 } ] }""");
        _services.Write("tests/Fixtures/two.jsonl", "{ \"edges\": [] }\n{ \"kind\": \"call\" }\n");
        _services.Write("tests/Fixtures/broken.json", """{ "lines": """);
        _services.Write("tests/Other/settings.json", """{ "lines": 1, "theme": "dark" }""");

        RecordedFields compared = Compare(
            "a.GetProperty(\"edges\"); a.GetProperty(\"name\");\na.TryGetProperty(\"lines\", out b); a[\"file\"]; a[\"kind\"] = 1;",
            "tests/Fixtures/one.json", "tests/Fixtures/two.jsonl", "tests/Fixtures/broken.json", "tests/Other/settings.json")!;

        Assert.Equal(["tests/Fixtures/one.json", "tests/Fixtures/two.jsonl"], compared.Recordings);
        Assert.Equal(new SourceName("lines", 2), Assert.Single(compared.NeverRecorded));
        Assert.Equal(["kind", "line"], compared.NeverRead);
        Assert.Equal(4, compared.Read);
    }

    [Theory]
    [InlineData("a.GetProperty(\"edges\"); a.GetProperty(\"name\");")]
    [InlineData("a.GetProperty(\"edges\"); a.GetProperty(\"x\"); a.GetProperty(\"y\");")]
    public void TooLittleInCommonProvesNothing(string code)
    {
        _services.Write("tests/Fixtures/one.json", """{ "edges": [ { "name": "a" } ] }""");

        Assert.Null(Compare(code, "tests/Fixtures/one.json"));
    }

    [Theory]
    [InlineData("#[serde(rename = \"firstLine\")]", "firstLine")]
    [InlineData("case first = \"first_line\"", "first_line")]
    [InlineData("[JsonPropertyName(\"first\")]", "first")]
    [InlineData("row.get(\"first\")", "first")]
    [InlineData("// a.GetProperty(\"first\")", "")]
    [InlineData("headers[\"first\"] = value;", "")]
    public void AFieldIsReadTheWayEachLanguageNamesIt(string line, string expected) =>
        Assert.Equal(expected, string.Join(',', RecordedFieldCheck.FieldsIn(line).Select(one => one.Text)));

    [Theory]
    [InlineData("tests/Shop.Tests/Fixtures/a.json", true)]
    [InlineData("src/fixtures/a.jsonl", true)]
    [InlineData("src/appsettings.json", false)]
    [InlineData("tests/Shop.Tests/a.cs", false)]
    public void OnlyJsonThatTestsKeepIsARecording(string path, bool expected) => Assert.Equal(expected, RecordedFieldCheck.IsRecording(path));

    private RecordedFields? Compare(string code, params string[] recordings) =>
        _services.Get<RecordedFieldCheck>().Compare(_services.Root, RecordedFieldCheck.FieldsIn(code), recordings, isChosen: false);
}
