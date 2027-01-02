using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Tokenization;
using KyberDash.Domain;
using KyberDash.Domain.Schema;
using Xunit;

namespace KyberDash.Data.Tests.Collector;

/// <summary>
/// Unit tests for <see cref="JsonDocumentText"/>, <see cref="ToolContentMeasurer"/>, and
/// <see cref="DefinedFieldList"/>.
/// </summary>
public class ToolContentMeasurerTests
{
    private static readonly WordCountTokenizer Words = new();

    /// <summary>
    /// The default overload counts with the shared local tokenizer under the record's model and
    /// names that tokenizer on the measurement, never a characters / 4 figure.
    /// </summary>
    [Fact]
    public void Measure_DefaultCountsWithTheSharedLocalTokenizerAndLabelsIt()
    {
        const string text = "The quick brown fox jumps over the lazy dog, again and again.";

        ToolContentMeasurement measurement = ToolContentMeasurer.Measure(text, model: "gpt-4o");

        TokenCount expected = LocalTextTokenizer.Shared.Count(text, "gpt-4o");
        Assert.Equal(expected.Count, measurement.MeasuredTokens);
        Assert.Equal(expected.Tokenizer, measurement.MeasuredTokenizer);
        Assert.NotEqual((text.Length + 3L) / 4L, measurement.MeasuredTokens);
    }

    /// <summary>The model reaches the tokenizer, so each record counts under its own model.</summary>
    [Fact]
    public void Measure_PassesTheRecordModelToTheTokenizer()
    {
        RecordingTokenizer recording = new();

        _ = ToolContentMeasurer.Measure("alpha beta", recording, "model-alpha");
        _ = ToolContentMeasurer.Measure("gamma", recording, "model-beta");

        Assert.Equal(["model-alpha", "model-beta"], recording.Models);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("{\"a\":1}")]
    [InlineData("  \n\t{ \"nested\": { \"b\": [1, true, null, \"ok\"] } } \r\n")]
    [InlineData("  [1, \"two\", {\"three\": 3}]  ")]
    public void IsDocument_ReturnsTrue_ForValidJsonObjectOrArray(string input)
    {
        Assert.True(JsonDocumentText.IsDocument(input));
    }

    [Theory]
    [InlineData("42")]
    [InlineData("-3.14")]
    [InlineData("true")]
    [InlineData("false")]
    [InlineData("null")]
    [InlineData("\"x\"")]
    [InlineData("\"{\\\"a\\\":1}\"")]
    [InlineData("")]
    [InlineData("   \t\r\n  ")]
    [InlineData("Plain prose mentioning {\"a\":1} inline")]
    [InlineData("Prefix [1, 2, 3]")]
    [InlineData("{\"a\":1} trailing")]
    [InlineData("{\"a\":1}{\"b\":2}")]
    [InlineData("[1,2] extra")]
    [InlineData("{not json}")]
    [InlineData("[1, 2,")]
    [InlineData("{\"a\":1,}")]
    public void IsDocument_ReturnsFalse_ForScalarsBlankProseAndMalformedOrTrailingJson(string input)
    {
        Assert.False(JsonDocumentText.IsDocument(input));
    }

    [Fact]
    public void IsDocument_ReturnsFalse_ForNull()
    {
        Assert.False(JsonDocumentText.IsDocument(null));
    }

    [Fact]
    public void Measure_WithholdsJsonObjectAndComputesCanonicalSortedMinifiedSha256()
    {
        string unformatted = """
            {
              "z": 1,
              "a": {
                "d": [3, 2, 1],
                "b": "hello"
              }
            }
            """;
        string equivalentReordered = "{\"a\":{\"b\":\"hello\",\"d\":[3,2,1]},\"z\":1}";

        ToolContentMeasurement first = ToolContentMeasurer.Measure(unformatted, Words, model: null);
        ToolContentMeasurement second = ToolContentMeasurer.Measure(equivalentReordered, Words, model: null);

        Assert.True(first.IsDocument);
        Assert.Null(first.PlainText);
        Assert.Null(first.OriginalUtf8BytesWhenTruncated);
        Assert.Equal(Encoding.UTF8.GetByteCount(unformatted), first.Utf8Bytes);
        Assert.Equal(unformatted.Length, first.Characters);
        Assert.Equal(13, first.MeasuredTokens);
        Assert.Equal(WordCountTokenizer.Name, first.MeasuredTokenizer);

        string expectedSha256 = Sha256Hex(equivalentReordered);
        Assert.Equal(expectedSha256, first.Sha256Fingerprint);
        Assert.Equal(first.Sha256Fingerprint, second.Sha256Fingerprint);

        CollectedToolContent toolContent = first.ToToolContent();
        Assert.Null(toolContent.PlainText);
        Assert.Equal(first.Utf8Bytes, toolContent.Utf8Bytes);
        Assert.Equal(first.Characters, toolContent.Characters);
        Assert.Equal(expectedSha256, toolContent.Sha256Fingerprint);
        Assert.Null(toolContent.OriginalUtf8BytesWhenTruncated);

        CollectedWithheldText withheld = first.ToWithheldText();
        Assert.Equal(first.Utf8Bytes, withheld.Utf8Bytes);
        Assert.Equal(first.Characters, withheld.Characters);
        Assert.Equal(first.MeasuredTokens, withheld.MeasuredTokens);
    }

    [Fact]
    public void Measure_WithholdsJsonArrayAndPreservesArrayOrderInSha256()
    {
        string arrayForward = "[{\"b\":2,\"a\":1},{\"d\":4,\"c\":3}]";
        string arrayReversed = "[{\"c\":3,\"d\":4},{\"a\":1,\"b\":2}]";

        ToolContentMeasurement forward = ToolContentMeasurer.Measure(arrayForward);
        ToolContentMeasurement reversed = ToolContentMeasurer.Measure(arrayReversed);

        Assert.True(forward.IsDocument);
        Assert.Null(forward.PlainText);
        Assert.Equal(Sha256Hex("[{\"a\":1,\"b\":2},{\"c\":3,\"d\":4}]"), forward.Sha256Fingerprint);
        Assert.NotEqual(forward.Sha256Fingerprint, reversed.Sha256Fingerprint);
    }

    [Theory]
    [InlineData("\"{\\\"b\\\":1,\\\"a\\\":2}\"", "{\"a\":2,\"b\":1}")]
    [InlineData("\"  [ 10 , 20 ]  \"", "[10,20]")]
    [InlineData("\"\\\"{\\\\\\\"b\\\\\\\":1,\\\\\\\"a\\\\\\\":2}\\\"\"", "{\"a\":2,\"b\":1}")]
    public void Measure_WithholdsNestedJsonStringThatParsesAsObjectOrArray(string nestedJsonString, string expectedCanonicalJson)
    {
        ToolContentMeasurement measurement = ToolContentMeasurer.Measure(nestedJsonString, Words, model: null);

        Assert.True(measurement.IsDocument);
        Assert.Null(measurement.PlainText);
        Assert.Null(measurement.OriginalUtf8BytesWhenTruncated);
        Assert.Equal(Encoding.UTF8.GetByteCount(nestedJsonString), measurement.Utf8Bytes);
        Assert.Equal(nestedJsonString.Length, measurement.Characters);
        Assert.Equal(WordCountTokenizer.WordsIn(nestedJsonString), measurement.MeasuredTokens);
        Assert.Equal(Sha256Hex(expectedCanonicalJson), measurement.Sha256Fingerprint);
    }

    [Theory]
    [InlineData("42")]
    [InlineData("true")]
    [InlineData("\"x\"")]
    [InlineData("Here is a JSON snippet: {\"a\":1}")]
    public void Measure_PreservesJsonScalarsAndProseAsPlainText(string input)
    {
        ToolContentMeasurement measurement = ToolContentMeasurer.Measure(input, Words, model: null);

        Assert.False(measurement.IsDocument);
        Assert.Equal(input, measurement.PlainText);
        Assert.Null(measurement.OriginalUtf8BytesWhenTruncated);
        Assert.Equal(Encoding.UTF8.GetByteCount(input), measurement.Utf8Bytes);
        Assert.Equal(input.Length, measurement.Characters);
        Assert.Equal(WordCountTokenizer.WordsIn(input), measurement.MeasuredTokens);
        Assert.Equal(Sha256Hex(input), measurement.Sha256Fingerprint);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \t ")]
    public void Measure_PreservesEmptyAndBlankInput(string input)
    {
        ToolContentMeasurement measurement = ToolContentMeasurer.Measure(input, Words, model: null);

        Assert.False(measurement.IsDocument);
        Assert.Equal(input, measurement.PlainText);
        Assert.Null(measurement.OriginalUtf8BytesWhenTruncated);
        Assert.Equal(Encoding.UTF8.GetByteCount(input), measurement.Utf8Bytes);
        Assert.Equal(input.Length, measurement.Characters);
        Assert.Equal(0, measurement.MeasuredTokens);
        Assert.Equal(Sha256Hex(input), measurement.Sha256Fingerprint);
    }

    [Fact]
    public void Measure_TruncatesOversizedPlainTextAndRecordsOriginalUtf8Bytes()
    {
        string prefix = new('x', CanonSynth.MaxToolResultBytes - 2);
        string oversized = prefix + "😀tail";
        int originalBytes = Encoding.UTF8.GetByteCount(oversized);
        Assert.True(originalBytes > CanonSynth.MaxToolResultBytes);

        ToolContentMeasurement measurement = ToolContentMeasurer.Measure(oversized, Words, model: null);

        Assert.False(measurement.IsDocument);
        Assert.NotNull(measurement.PlainText);
        Assert.Equal(CanonValidation.TruncateContentPartUtf8(oversized, CanonSynth.MaxToolResultBytes), measurement.PlainText);
        Assert.True(Encoding.UTF8.GetByteCount(measurement.PlainText!) <= CanonSynth.MaxToolResultBytes);
        Assert.Equal(originalBytes, measurement.OriginalUtf8BytesWhenTruncated);
        Assert.Equal(originalBytes, measurement.Utf8Bytes);
        Assert.Equal(oversized.Length, measurement.Characters);
        Assert.Equal(1, measurement.MeasuredTokens);
        Assert.Equal(Sha256Hex(oversized), measurement.Sha256Fingerprint);
    }

    [Fact]
    public void Measure_DoesNotRecordTruncation_WhenOversizedJsonDocumentIsWithheld()
    {
        string largePayload = "{\"payload\":\"" + new string('a', CanonSynth.MaxToolResultBytes + 100) + "\"}";

        ToolContentMeasurement measurement = ToolContentMeasurer.Measure(largePayload);

        Assert.True(measurement.IsDocument);
        Assert.Null(measurement.PlainText);
        Assert.Null(measurement.OriginalUtf8BytesWhenTruncated);
        Assert.True(measurement.Utf8Bytes > CanonSynth.MaxToolResultBytes);
        Assert.Equal(Sha256Hex(largePayload), measurement.Sha256Fingerprint);
    }

    [Fact]
    public void Measure_JsonElementOverload_HandlesDocumentsNestedStringsAndScalars()
    {
        using JsonDocument doc = JsonDocument.Parse("""{"obj":{"b":1,"a":2},"nested":"{\"y\":2,\"x\":1}","plain":"hello","num":42}""");
        JsonElement root = doc.RootElement;

        ToolContentMeasurement objResult = ToolContentMeasurer.Measure(root.GetProperty("obj"));
        ToolContentMeasurement nestedResult = ToolContentMeasurer.Measure(root.GetProperty("nested"));
        ToolContentMeasurement plainResult = ToolContentMeasurer.Measure(root.GetProperty("plain"));
        ToolContentMeasurement numResult = ToolContentMeasurer.Measure(root.GetProperty("num"));

        Assert.True(objResult.IsDocument);
        Assert.Null(objResult.PlainText);
        Assert.Equal(Sha256Hex("{\"a\":2,\"b\":1}"), objResult.Sha256Fingerprint);

        Assert.True(nestedResult.IsDocument);
        Assert.Null(nestedResult.PlainText);
        Assert.Equal(Sha256Hex("{\"x\":1,\"y\":2}"), nestedResult.Sha256Fingerprint);

        Assert.False(plainResult.IsDocument);
        Assert.Equal("hello", plainResult.PlainText);

        Assert.False(numResult.IsDocument);
        Assert.Equal("42", numResult.PlainText);
    }

    [Fact]
    public void DefinedFieldList_EnforcesExactSixteenNumberedEntriesAndReportedTotals()
    {
        Assert.Equal(16, DefinedFieldList.NumberedEntries.Count);
        Assert.Equal(17, DefinedFieldList.Entries.Count);

        for (int i = 0; i < 15; i++)
        {
            Assert.Equal(i + 1, DefinedFieldList.NumberedEntries[i].Number);
        }

        Assert.Null(DefinedFieldList.ReportedTotals.Number);
        Assert.Equal(DefinedFieldId.ReportedTotals, DefinedFieldList.ReportedTotals.Id);

        AssertColumns(DefinedFieldId.SkillName, ("record_skill_invocation", "skill_name"));
        AssertColumns(DefinedFieldId.ToolInputSize, ("tool_call_input_size", "utf8_bytes"), ("tool_call_input_size", "characters"));
        AssertColumns(DefinedFieldId.ToolInputFingerprint, ("tool_call_input_fingerprint", "sha256"));
        AssertColumns(DefinedFieldId.ToolInputText, ("tool_call_input_text", "text"));
        AssertColumns(DefinedFieldId.ToolResultSize, ("tool_call_result_size", "utf8_bytes"), ("tool_call_result_size", "characters"));
        AssertColumns(DefinedFieldId.ToolResultText, ("tool_call_result_text", "text"), ("tool_call_result_truncation", "original_utf8_bytes"));
        AssertColumns(DefinedFieldId.ToolExitCode, ("tool_call_exit_code", "exit_code"));
        AssertColumns(
            DefinedFieldId.ToolDefinitions,
            ("tool_definition", "position"),
            ("tool_definition", "tool_name"),
            ("tool_definition", "schema_tokens"),
            ("tool_definition_server", "server_name"));
        AssertColumns(
            DefinedFieldId.ContentPartWithheld,
            ("content_part_withheld", "utf8_bytes"),
            ("content_part_withheld", "characters"),
            ("content_part_withheld", "measured_tokens"));
        AssertColumns(
            DefinedFieldId.ContentPartMetadata,
            ("content_part_reported_tokens", "token_count"),
            ("content_part_server", "server_name"),
            ("content_part_role", "role_name"),
            ("content_part_residency", "is_resident"),
            ("content_part_truncation", "original_utf8_bytes"));
        AssertColumns(DefinedFieldId.RecordError, ("record_error", "message"));
        AssertColumns(DefinedFieldId.EditFailures, ("record_edit_failure", "failure_count"));
        AssertColumns(DefinedFieldId.Correction, ("record_correction", "span_id"), ("record_correction_rule", "correction_rule"));
        AssertColumns(DefinedFieldId.UserMessage, ("content_part", "bucket"));
        Assert.Equal("user_message", DefinedFieldList.Get(DefinedFieldId.UserMessage).RequiredBucketLiteral);
        AssertColumns(DefinedFieldId.DeclaredContextWindow, ("record_declared_context_window", "declared_context_window"));
        AssertColumns(DefinedFieldId.ReportedContextWindow, ("record_reported_context_window", "context_window"), ("record_reported_context_window", "window_source"));
        AssertColumns(DefinedFieldId.ReportedTotals, ("record_reported_total", "direction"), ("record_reported_total", "token_count"));
    }

    [Fact]
    public void DefinedFieldList_VerifiesEveryEntryAgainstRelationalSchemaCatalog()
    {
        DefinedFieldList.VerifyAgainstCatalog();

        foreach (DefinedFieldEntry entry in DefinedFieldList.Entries)
        {
            Assert.NotEmpty(entry.Columns);
            foreach (DefinedFieldColumn column in entry.Columns)
            {
                TableDefinition table = RelationalSchemaCatalog.GetTable(column.TableName);
                ColumnDefinition? matched = table.Columns.FirstOrDefault(
                    c => string.Equals(c.Name, column.ColumnName, StringComparison.Ordinal));
                Assert.NotNull(matched);

                if (entry.RequiredBucketLiteral is not null)
                {
                    Assert.Contains($"'{entry.RequiredBucketLiteral}'", matched!.CheckConstraint ?? string.Empty, StringComparison.Ordinal);
                }
            }
        }
    }

    [Fact]
    public void DefinedFieldList_RejectsUndefinedFieldIds()
    {
        DefinedFieldId invalid = (DefinedFieldId)999;

        Assert.False(DefinedFieldList.IsDefined(DefinedFieldId.None));
        Assert.Throws<ArgumentOutOfRangeException>(() => DefinedFieldList.Get(DefinedFieldId.None));
        Assert.False(DefinedFieldList.IsDefined(invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => DefinedFieldList.Get(invalid));
    }

    [Fact]
    public void BuildContentPart_PlainTextWithinCap_CarriesPositionBucketAndRole()
    {
        CollectedContentPart part = ToolContentMeasurer.BuildContentPart(3, ContentBucket.ToolResultContent, "plain result", "assistant");

        Assert.Equal(3, part.Position);
        Assert.Equal(ContentBucket.ToolResultContent, part.Bucket);
        Assert.Equal("plain result", part.PlainText);
        Assert.Null(part.Withheld);
        Assert.Null(part.ReportedTokens);
        Assert.Null(part.Server);
        Assert.Equal("assistant", part.Role);
        Assert.Null(part.Resident);
        Assert.Null(part.OriginalUtf8BytesWhenTruncated);
    }

    [Fact]
    public void BuildContentPart_Document_WithholdsTextAndOmitsOriginalBytes()
    {
        CollectedContentPart part = ToolContentMeasurer.BuildContentPart(0, ContentBucket.ToolResultContent, "{\"a\":1}", "user");

        Assert.Null(part.PlainText);
        Assert.NotNull(part.Withheld);
        Assert.Equal(Encoding.UTF8.GetByteCount("{\"a\":1}"), part.Withheld!.Utf8Bytes);
        Assert.Null(part.OriginalUtf8BytesWhenTruncated);
    }

    [Fact]
    public void BuildContentPart_PlainTextOverCap_TruncatesAndReportsOriginalUtf8Bytes()
    {
        string raw = new string('x', CanonSynth.MaxToolResultBytes + 10);

        CollectedContentPart part = ToolContentMeasurer.BuildContentPart(0, ContentBucket.ToolResultContent, raw, "user");

        Assert.True(part.PlainText!.Length < raw.Length);
        Assert.Null(part.Withheld);
        Assert.Equal(Encoding.UTF8.GetByteCount(raw), part.OriginalUtf8BytesWhenTruncated);
    }

    private static void AssertColumns(DefinedFieldId id, params (string TableName, string ColumnName)[] expected)
    {
        DefinedFieldEntry entry = DefinedFieldList.Get(id);
        Assert.Equal(expected.Length, entry.Columns.Count);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].TableName, entry.Columns[i].TableName);
            Assert.Equal(expected[i].ColumnName, entry.Columns[i].ColumnName);
        }
    }

    /// <summary>Test tokenizer: one token per whitespace-separated word, labelled <see cref="Name"/>.</summary>
    private sealed class WordCountTokenizer : ITextTokenizer
    {
        public const string Name = "word_fake";

        public static long WordsIn(string text) =>
            text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).LongLength;

        public TokenCount Count(string text, string? model) => new(WordsIn(text), Name, false);
    }

    /// <summary>Test tokenizer that records the model of every count.</summary>
    private sealed class RecordingTokenizer : ITextTokenizer
    {
        public List<string?> Models { get; } = [];

        public TokenCount Count(string text, string? model)
        {
            Models.Add(model);
            return new TokenCount(WordCountTokenizer.WordsIn(text), WordCountTokenizer.Name, false);
        }
    }

    private static string Sha256Hex(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
