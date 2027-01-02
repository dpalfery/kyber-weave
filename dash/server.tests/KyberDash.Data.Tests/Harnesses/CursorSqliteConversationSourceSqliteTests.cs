using System.Text;
using System.Text.Json;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Data.Collector;
using KyberDash.Data.Collector.Sources;
using KyberDash.Data.Harnesses.Cursor;
using KyberDash.Data.Tests.Collector;
using Xunit;

namespace KyberDash.Data.Tests.Harnesses;

/// <summary>
/// Real-file tests for <see cref="CursorSqliteConversationSource"/>: a <c>state.vscdb</c>-shaped SQLite file
/// is written with <see cref="SqliteFixtureDatabase"/> and read through the Microsoft.Data.Sqlite adapter, so
/// the key range, the JSON projection and the 500-character cut are proved by SQLite itself.
/// </summary>
public sealed class CursorSqliteConversationSourceSqliteTests : IDisposable
{
    private const string Ddl = "CREATE TABLE cursorDiskKV (key TEXT UNIQUE, value BLOB);";
    private static readonly DateTimeOffset BaselineUtc = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);

    private readonly TempDirectory directory = new();

    /// <summary>Deletes the scratch directory when disposing.</summary>
    public void Dispose()
    {
        directory.Dispose();
    }

    [Fact]
    public void ListConversations_OneUnitPerComposerFromBubbleKeysIgnoringOtherKeys()
    {
        // rowid 1: composerData for composer-1; 2-3: composer-1 bubbles; 4: composer-2 bubble with no composerData row.
        string path = CreateDatabase(
            Statement("composerData:composer-1", "{}"),
            Statement("bubbleId:composer-1:b1", Bubble(1, 10, 5)),
            Statement("bubbleId:composer-1:b2", Bubble(2, 20, 8)),
            Statement("bubbleId:composer-2:b1", Bubble(1, 30, 9)),
            Statement("checkpointId:composer-1", "{}"),
            Statement("bubbleId:", "{}"));

        List<SqliteConversation> conversations = ListConversations(path);

        Assert.Equal(2, conversations.Count);
        Assert.Equal("composer-1", conversations[0].Id);
        Assert.Equal("2-3", conversations[0].RevisionToken);
        Assert.Equal("composer-2", conversations[1].Id);
        Assert.Equal("1-4", conversations[1].RevisionToken);
    }

    [Fact]
    public void WriteExport_RowsWithCutTextAndNullsForMissingValues()
    {
        string longText = new('a', 600);
        string path = CreateDatabase(
            Statement("bubbleId:composer-1:b1", Bubble(1, 10, 5, text: longText, model: "claude-sonnet-4-5")),
            Statement("bubbleId:composer-1:b2", "{\"type\":2,\"text\":\"reply\",\"createdAt\":\"2026-09-22T10:02:00.000Z\"}"),
            Statement("bubbleId:composer-2:b1", Bubble(1, 1, 1)));

        string json = Export(path, "composer-1");

        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement[] bubbles = document.RootElement.EnumerateArray().ToArray();
        Assert.Equal(2, bubbles.Length);

        Assert.Equal("bubbleId:composer-1:b1", bubbles[0].GetProperty("bubble_key").GetString());
        Assert.Equal(10, bubbles[0].GetProperty("input_tokens").GetInt64());
        Assert.Equal(5, bubbles[0].GetProperty("output_tokens").GetInt64());
        Assert.Equal("claude-sonnet-4-5", bubbles[0].GetProperty("model").GetString());
        Assert.Equal(500, bubbles[0].GetProperty("user_text").GetString()!.Length);
        Assert.Equal(600, bubbles[0].GetProperty("text_length").GetInt64());

        Assert.Equal("bubbleId:composer-1:b2", bubbles[1].GetProperty("bubble_key").GetString());
        Assert.Equal(JsonValueKind.Null, bubbles[1].GetProperty("input_tokens").ValueKind);
        Assert.Equal(JsonValueKind.Null, bubbles[1].GetProperty("output_tokens").ValueKind);
        Assert.Equal(JsonValueKind.Null, bubbles[1].GetProperty("model").ValueKind);
    }

    /// <summary>Cursor writes an empty <c>codeBlocks</c> list on most answers, and the answer must still be read.</summary>
    [Fact]
    public void WriteExport_IsReadByTheMapperWithoutAProblem()
    {
        string path = CreateDatabase(
            Statement("bubbleId:composer-1:b1", """{"type":1,"text":"ask","createdAt":"2026-09-22T10:01:00.000Z"}"""),
            Statement("bubbleId:composer-1:b2", """{"type":2,"text":"reply","createdAt":"2026-09-22T10:02:00.000Z","codeBlocks":[]}"""),
            Statement("bubbleId:composer-1:b3", """{"type":2,"text":"code","createdAt":"2026-09-22T10:03:00.000Z","codeBlocks":[{"language":"csharp"}]}"""));

        CursorBubbleDocument document = CursorBubbleDocument.Parse(Export(path, "composer-1"));

        Assert.Empty(document.ParseProblems);
        Assert.Equal(["ask", "reply", "code"], document.Rows.Select(static row => row.UserText));
    }

    /// <summary>Cursor writes a message again under a new rowid, so only its time says where it belongs.</summary>
    [Fact]
    public void WriteExport_OrdersMessagesByTimeNotByRowid()
    {
        string path = CreateDatabase(
            Statement("bubbleId:composer-1:answer", """{"type":2,"text":"reply","createdAt":"2026-09-22T10:02:00.000Z"}"""),
            Statement("bubbleId:composer-1:message", """{"type":1,"text":"ask","createdAt":"2026-09-22T10:01:00.000Z"}"""),
            Statement("bubbleId:composer-1:same-time", """{"type":2,"text":"more","createdAt":"2026-09-22T10:02:00.000Z"}"""));

        using JsonDocument document = JsonDocument.Parse(Export(path, "composer-1"));

        Assert.Equal(
            ["bubbleId:composer-1:message", "bubbleId:composer-1:answer", "bubbleId:composer-1:same-time"],
            document.RootElement.EnumerateArray().Select(static bubble => bubble.GetProperty("bubble_key").GetString()));
    }

    [Fact]
    public void WriteExport_ReadsTheModelAndTheSizesFromTheMessageAndItsConversation()
    {
        string path = CreateDatabase(
            Statement("composerData:composer-1", """{"modelConfig":{"modelName":"model-s"},"subagentInfo":{"subagentTypeName":"x"},"contextTokenLimit":256000,"contextTokensUsed":41000}"""),
            Statement("composerData:composer-2", """{"modelConfig":{"modelName":"model-m"},"contextTokenLimit":1}"""),
            Statement("bubbleId:composer-1:b1", """{"type":1,"text":"ask","createdAt":"2026-09-22T10:01:00.000Z","modelInfo":{"modelName":"model-a"},"contextWindowStatusAtCreation":{"tokenLimit":300000,"tokensUsed":900}}"""),
            Statement("bubbleId:composer-1:b2", """{"type":1,"text":"done","createdAt":"2026-09-22T10:02:00.000Z","isSimulatedMsg":true}"""),
            Statement("bubbleId:composer-2:b1", """{"type":1,"text":"ask","createdAt":"2026-09-22T10:01:00.000Z"}"""),
            Statement("bubbleId:composer-3:b1", """{"type":1,"text":"ask","createdAt":"2026-09-22T10:01:00.000Z"}"""));

        CursorBubbleRow[] rows = [.. Rows("composer-1"), .. Rows("composer-2"), .. Rows("composer-3")];

        Assert.Equal(4, rows.Length);
        Assert.Equal(("model-a", null, 300_000L, 900d), (rows[0].Model, rows[0].Simulated, rows[0].OpeningContextLimit, rows[0].OpeningContextUsed));
        Assert.Equal((null, 1L, null, null), (rows[1].Model, rows[1].Simulated, rows[1].OpeningContextLimit, rows[1].OpeningContextUsed));
        Assert.All(rows[..2], static row => Assert.Equal(("model-s", 256_000L, 41_000d), (row.SubagentModel, row.ConversationContextLimit, row.ConversationContextUsed)));

        // A conversation a person started can name a model that was only chosen for the next message.
        Assert.Equal((null, 1L, null), (rows[2].SubagentModel, rows[2].ConversationContextLimit, rows[2].ConversationContextUsed));
        Assert.Equal((null, null, null), (rows[3].SubagentModel, rows[3].ConversationContextLimit, rows[3].ConversationContextUsed));

        IReadOnlyList<CursorBubbleRow> Rows(string composerId) => CursorBubbleDocument.Parse(Export(path, composerId)).Rows;
    }

    [Fact]
    public void ListConversations_ReadsTheContextMeterAndListsAConversationWhoseDataIsUnreadable()
    {
        string path = CreateDatabase(
            Statement("composerData:composer-1", """{"contextTokenLimit":256000,"contextTokensUsed":41000}"""),
            Statement("composerData:composer-2", "{not json"),
            Statement("bubbleId:composer-1:b1", Bubble(1, 1, 1)),
            Statement("bubbleId:composer-2:b1", Bubble(1, 1, 1)));

        Assert.Equal(["1-3-256000-41000", "1-4"], ListConversations(path).Select(static conversation => conversation.RevisionToken));
    }

    /// <summary>A meter with only one of its numbers still has to change the revision when that number changes.</summary>
    /// <param name="conversation">The conversation row.</param>
    /// <param name="expected">The expected revision.</param>
    [Theory]
    [InlineData("""{"contextTokenLimit":256000}""", "1-2-256000-")]
    [InlineData("""{"contextTokensUsed":41000}""", "1-2--41000")]
    [InlineData("{}", "1-2")]
    public void ListConversations_PutsAHalfWrittenContextMeterInTheRevision(string conversation, string expected)
    {
        string path = CreateDatabase(
            Statement("composerData:composer-1", conversation),
            Statement("bubbleId:composer-1:b1", Bubble(1, 1, 1)));

        Assert.Equal(expected, Assert.Single(ListConversations(path)).RevisionToken);
    }

    [Fact]
    public void WriteExport_ExportRoundTripsThroughCursorMapperToReportedTokens()
    {
        string path = CreateDatabase(
            Statement("bubbleId:composer-1:11111111", Bubble(1, 60, 0, text: "summarize this file", model: null)),
            Statement("bubbleId:composer-1:22222222", Bubble(2, 120, 45, text: "Here is the summary.", model: "claude-sonnet-4-5")));

        string json = Export(path, "composer-1");
        NativeSourceUnit unit = new(
            Unit: new SourceUnit(
                HarnessId: "cursor",
                SourceKey: path,
                ProviderId: "cursor",
                ParserId: "cursor-vscdb-reader",
                ParserContractVersion: "1",
                Format: "cursor-vscdb",
                SourceRootLabel: "cursor",
                RevisionToken: "2-3",
                LastWriteUtc: BaselineUtc,
                SizeBytes: Encoding.UTF8.GetByteCount(json)),
            RawText: json,
            SizeBytes: Encoding.UTF8.GetByteCount(json),
            LastWriteUtc: BaselineUtc);

        CollectedBatch batch = new CursorMapper().Map(unit, BaselineUtc);

        Assert.Empty(batch.Problems);
        CollectedRecord turn = Assert.Single(batch.Records);
        Assert.Equal(180, turn.ReportedInputTokens);
        Assert.Equal(45, turn.ReportedOutputTokens);
    }

    [Fact]
    public void WriteExport_ComposerWithNoRowsThrowsInvalidData()
    {
        string path = CreateDatabase(Statement("bubbleId:composer-1:b1", Bubble(1, 1, 1)));

        Assert.Throws<InvalidDataException>(() => Export(path, "composer-gone"));
    }

    private string CreateDatabase(params SqliteFixtureStatement[] statements) =>
        SqliteFixtureDatabase.Create(Path.Combine(directory.Path, "state.vscdb"), Ddl, statements);

    private static SqliteFixtureStatement Statement(string key, string value) =>
        new("INSERT INTO cursorDiskKV (key, value) VALUES (?1, ?2);", [key, value]);

    private static string Bubble(long type, long inputTokens, long outputTokens, string text = "hi", string? model = null) =>
        "{\"type\":" + type
        + ",\"text\":" + System.Text.Json.JsonSerializer.Serialize(text)
        + ",\"createdAt\":\"2026-09-22T10:01:00.000Z\""
        + ",\"tokenCount\":{\"inputTokens\":" + inputTokens + ",\"outputTokens\":" + outputTokens + "}"
        + ",\"modelInfo\":" + (model is null ? "{}" : "{\"modelName\":" + System.Text.Json.JsonSerializer.Serialize(model) + "}")
        + "}";

    private List<SqliteConversation> ListConversations(string path)
    {
        using OpenedSource opened = Open(path);
        return new CursorSqliteConversationSource().ListConversations(opened.Context).ToList();
    }

    private string Export(string path, string composerId)
    {
        using OpenedSource opened = Open(path);
        return SqliteConversationExport.ReadText(new CursorSqliteConversationSource(), opened.Context.Database, composerId);
    }

    private OpenedSource Open(string path)
    {
        MicrosoftDataSqliteHarnessSource sqlite = new(new HarnessSqliteLimits(), Path.Combine(directory.Path, "cache"));
        return new OpenedSource(sqlite, path);
    }

    /// <summary>Holds an open adapter database and the context a conversation source reads it through.</summary>
    private sealed class OpenedSource : IDisposable
    {
        private readonly IHarnessSqliteDatabase database;

        public OpenedSource(IHarnessSqliteSource sqlite, string path)
        {
            database = sqlite.Open(path);
            Context = new SqliteConversationContext(
                Database: database,
                DatabasePath: path,
                HarnessId: "cursor",
                SinceUtc: null,
                HomeDirectory: Path.GetDirectoryName(path) ?? string.Empty,
                FileSystem: new FakeHarnessFileSystem(),
                Sqlite: sqlite,
                Problems: new List<CollectedProblem>());
        }

        public SqliteConversationContext Context { get; }

        public void Dispose() => database.Dispose();
    }
}
