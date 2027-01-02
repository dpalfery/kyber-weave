using System.Text;
using System.Text.Json;
using Xunit;

namespace KyberDash.Domain.Tests;

/// <summary>A public model list is read row by row, and refused as a whole when it is not a usable list.</summary>
public class ModelWindowListTests
{
    private const int Enough = 1_000;

    /// <summary>Each usable row gives its key, its service and its largest input.</summary>
    [Fact]
    public void Parse_ReadsTheServiceAndTheLargestInput()
    {
        IReadOnlyList<ModelWindowEntry>? entries = ModelWindowList.Parse(Document(("copilot/m-1", "copilot", "936000")));

        Assert.NotNull(entries);
        Assert.Contains(new ModelWindowEntry("copilot/m-1", "copilot", 936000), entries);
    }

    /// <summary>A row without a usable size, service or name is left out, and the others stay.</summary>
    [Theory]
    [InlineData("bad", "svc", "0")]
    [InlineData("bad", "svc", "-5")]
    [InlineData("bad", "svc", "1.5")]
    [InlineData("bad", "svc", "100000001")]
    [InlineData("bad", "svc", "99999999999")]
    [InlineData("bad", "svc", "\"set to max input tokens\"")]
    [InlineData("bad", "svc", "null")]
    [InlineData("bad", "", "1000")]
    [InlineData("bad <b>name</b>", "svc", "1000")]
    [InlineData("bad", "svc\\nINJECTED", "1000")]
    public void Parse_SkipsARowItCannotUse(string key, string service, string size)
    {
        IReadOnlyList<ModelWindowEntry>? entries = ModelWindowList.Parse(Document((key, service, size)));

        Assert.NotNull(entries);
        Assert.Equal(Enough, entries.Count);
    }

    /// <summary>A row of another shape, without a service, or with a name that is too long is left out, and the others stay.</summary>
    [Theory]
    [InlineData("\"bad\":1000")]
    [InlineData("\"bad\":null")]
    [InlineData("\"bad\":[1000]")]
    [InlineData("\"bad\":{\"max_input_tokens\":1000}")]
    [InlineData("\"bad\":{\"litellm_provider\":5,\"max_input_tokens\":1000}")]
    [InlineData("\"bad\":{\"litellm_provider\":null,\"max_input_tokens\":1000}")]
    [InlineData("\"bad\":{\"litellm_provider\":\"  \",\"max_input_tokens\":1000}")]
    [InlineData("\"bad\":{\"litellm_provider\":\"svc\"}")]
    public void Parse_SkipsARowOfAnotherShape(string row)
    {
        IReadOnlyList<ModelWindowEntry>? entries = ModelWindowList.Parse(
            Encoding.UTF8.GetBytes($"{Encoding.UTF8.GetString(Document())[..^1]},{row}}}"));

        Assert.NotNull(entries);
        Assert.Equal(Enough, entries.Count);
    }

    /// <summary>The longest name accepted has 200 characters.</summary>
    [Theory]
    [InlineData(200, 1)]
    [InlineData(201, 0)]
    public void Parse_LimitsTheLengthOfAName(int length, int expected)
    {
        IReadOnlyList<ModelWindowEntry>? entries = ModelWindowList.Parse(Document((new string('n', length), "svc", "1000")));

        Assert.NotNull(entries);
        Assert.Equal(Enough + expected, entries.Count);
    }

    /// <summary>A name given twice counts once, with its last size, as JSON readers commonly do.</summary>
    [Fact]
    public void Parse_KeepsTheLastOfARepeatedName()
    {
        IReadOnlyList<ModelWindowEntry>? entries = ModelWindowList.Parse(Document(("m", "svc", "1"), ("m", "svc", "2")));

        Assert.NotNull(entries);
        Assert.Equal(2, Assert.Single(entries, static entry => entry.ListKey == "m").MaxInputTokens);
    }

    /// <summary>A list of 1,000 to 50,000 sizes is accepted; fewer or more is not the list.</summary>
    [Theory]
    [InlineData(Enough, true)]
    [InlineData(Enough - 1, false)]
    [InlineData(50_000, true)]
    [InlineData(50_001, false)]
    public void Parse_NeedsEnoughSizes(int rows, bool isAccepted) =>
        Assert.Equal(isAccepted, ModelWindowList.Parse(Document(rows)) is not null);

    /// <summary>Text that is not JSON, not an object, or holds too few sizes is refused as a whole.</summary>
    [Theory]
    [InlineData("<html>not found</html>")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"m\":{\"litellm_provider\":\"svc\",\"max_input_tokens\":1000}}")]
    [InlineData("")]
    public void Parse_RefusesADocumentThatIsNotAList(string text) =>
        Assert.Null(ModelWindowList.Parse(Encoding.UTF8.GetBytes(text)));

    private static byte[] Document(params (string Key, string Service, string Size)[] rows) => Document(Enough, rows);

    private static byte[] Document(int fillers, params (string Key, string Service, string Size)[] rows)
    {
        IEnumerable<string> filler = Enumerable.Range(0, fillers)
            .Select(static i => $"\"filler-{i}\":{{\"litellm_provider\":\"filler\",\"max_input_tokens\":1000}}");
        IEnumerable<string> given = rows.Select(static row =>
            $"{JsonSerializer.Serialize(row.Key)}:{{\"litellm_provider\":\"{row.Service}\",\"max_input_tokens\":{row.Size}}}");
        return Encoding.UTF8.GetBytes($"{{{string.Join(',', filler.Concat(given))}}}");
    }
}
