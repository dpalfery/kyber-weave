using System.Globalization;
using System.Text.Json;
using KyberDash.Data.Collector;
using KyberDash.Data.Collector.Sources;
using KyberDash.Data.Harnesses.Cursor;
using Xunit;

namespace KyberDash.Data.Tests.Harnesses;

/// <summary>
/// Pins which model and which context size a Cursor turn gets. The rows are made up in the shape of a real
/// store: the model is on the user's message, an answer names none, and a size is a reading of Cursor's
/// context meter that the next message or the conversation holds.
/// </summary>
public class CursorTurnModelAndSizeTests
{
    private const string UnknownModel = "cursor-auto";
    private const string MessageSize = "contextWindowStatusAtCreation.tokenLimit";
    private const string ConversationSize = "contextTokenLimit";

    private static readonly DateTimeOffset StartUtc = new(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Map_TakesTheModelFromTheUsersMessage()
    {
        CollectedBatch batch = Map(Message("model-a"), Answer(), Message("model-b"), Answer());

        Assert.Equal(["model-a", "model-b"], Models(batch));
        Assert.Equal(["cursor:model-a", "cursor:model-b"], batch.Records.Select(static record => record.Name));
    }

    /// <summary>Cursor writes <c>default</c> when the user left the choice of model to Cursor, so the model is not known.</summary>
    [Fact]
    public void Map_AutomaticChoice_LeavesModelAndSizeUnknown()
    {
        CollectedBatch batch = Map(Conversation(256_000, 900), Message("default"), Answer());

        Assert.Equal([UnknownModel], Models(batch));
        Assert.Equal([null], Sizes(batch));
    }

    /// <summary>A message Cursor sends itself, such as the end of a background task, names no model: the chosen one stays in use.</summary>
    [Fact]
    public void Map_MessageCursorSentItself_KeepsTheModelInUse()
    {
        CollectedBatch batch = Map(
            Message("model-a"), Answer(), Message(null, simulated: true), Answer(), Message("default"), Message(null, simulated: true));

        Assert.Equal(["model-a", "model-a", UnknownModel, UnknownModel], Models(batch));
    }

    [Fact]
    public void Map_MessageCursorSentItselfThatNamesAModel_TakesThatModel()
    {
        CollectedBatch batch = Map(Message("model-a"), Message("model-b", simulated: true), Message(null, simulated: true));

        Assert.Equal(["model-a", "model-b", "model-b"], Models(batch));
    }

    /// <summary>The user may have switched models before a message that names none, so the earlier model is not assumed.</summary>
    [Fact]
    public void Map_UsersMessageWithoutAModel_IsNotGivenTheEarlierOne()
    {
        CollectedBatch batch = Map(Message("model-a"), Answer(), Message(null), Answer(), Message(null, simulated: true));

        Assert.Equal(["model-a", UnknownModel, UnknownModel], Models(batch));
    }

    /// <summary>
    /// No message of a subagent names a model; the conversation keeps the one it was started with. A later
    /// message that resumes the subagent can use another, which Cursor does not write down.
    /// </summary>
    [Fact]
    public void Map_Subagent_StartsWithTheConversationsModelUntilItIsResumed()
    {
        CollectedBatch batch = Map(
            new ConversationFacts { SubagentModel = "model-s" },
            Message(null), Answer(), Message(null, simulated: true), Answer(), Message(null), Answer());

        Assert.Equal(["model-s", "model-s", UnknownModel], Models(batch));
    }

    [Fact]
    public void Map_SubagentStartedOnTheAutomaticChoice_LeavesTheModelUnknown()
    {
        CollectedBatch batch = Map(new ConversationFacts { SubagentModel = "default" }, Message(null), Answer());

        Assert.Equal([UnknownModel], Models(batch));
    }

    /// <summary>
    /// A message holds the meter as it stood when the message was sent, so its size belongs to the turn before.
    /// After a switch from a 256,000 model to a 1,048,576 one, the first message of the new model still holds 256,000.
    /// </summary>
    [Fact]
    public void Map_GivesAMessagesSizeToTheTurnBeforeIt()
    {
        CollectedBatch batch = Map(
            Conversation(200_000, 900),
            Message("model-a"), Answer(),
            Message("model-b", 256_000, 500), Answer(),
            Message("model-c", 1_048_576, 700), Answer());

        Assert.Equal(
            [Size(256_000, MessageSize), Size(1_048_576, MessageSize), Size(200_000, ConversationSize)],
            Sizes(batch));
    }

    /// <summary>A turn that stopped before the meter moved leaves the reading of the model before it.</summary>
    [Fact]
    public void Map_MeterThatDidNotMoveDuringTheTurn_LeavesTheSizeUnknown()
    {
        CollectedBatch batch = Map(
            Conversation(1_048_576, 700),
            Message("model-a"), Answer(),
            Message("model-b", 256_000, 500), Answer(),
            Message("model-b", 256_000, 500), Answer());

        Assert.Equal([Size(256_000, MessageSize), null, Size(1_048_576, ConversationSize)], Sizes(batch));
    }

    /// <summary>A meter moved when either of its two numbers changed.</summary>
    /// <param name="limit">Size the meter shows after the turn; it was 256,000 before.</param>
    /// <param name="used">Tokens in use the meter shows after the turn; it was 500 before.</param>
    [Theory]
    [InlineData(256_000L, 900L)]
    [InlineData(300_000L, 500L)]
    public void Map_MeterOfWhichOneNumberMoved_GivesTheSize(long limit, long used)
    {
        CollectedBatch batch = Map(Conversation(limit, used), Message("model-a", 256_000, 500), Answer());

        Assert.Equal([Size(limit, ConversationSize)], Sizes(batch));
    }

    /// <summary>The first message names no model here, but its reading still says where the meter stood.</summary>
    [Fact]
    public void Map_SubagentWhoseMeterDidNotMoveSinceItsFirstMessage_LeavesTheSizeUnknown()
    {
        CollectedBatch batch = Map(
            new ConversationFacts { SubagentModel = "model-s", Limit = 200_000, Used = 500 },
            Message(null, 200_000, 500), Answer());

        Assert.Equal(["model-s"], Models(batch));
        Assert.Equal([null], Sizes(batch));
    }

    /// <summary>The meter moved after the model was chosen, so a reading on a message in between does not undo that.</summary>
    [Fact]
    public void Map_MeterThatMovedBeforeAMessageCursorSentItself_StillGivesTheSize()
    {
        CollectedBatch batch = Map(
            Conversation(300_000, 900),
            Message("model-a", 256_000, 500), Answer(),
            Message(null, 300_000, 900, simulated: true), Answer());

        Assert.Equal([Size(300_000, ConversationSize), Size(300_000, ConversationSize)], Sizes(batch));
    }

    [Fact]
    public void Map_LastTurnWhoseMeterDidNotMove_LeavesTheSizeUnknown()
    {
        CollectedBatch batch = Map(Conversation(256_000, 500), Message("model-a"), Message("model-b", 256_000, 500));

        Assert.Equal([Size(256_000, MessageSize), null], Sizes(batch));
    }

    /// <summary>Messages Cursor sends itself hold no reading, and the model cannot change between them.</summary>
    [Fact]
    public void Map_ReadingAfterMessagesCursorSentItself_IsTheSizeOfEveryTurnSinceTheModelWasChosen()
    {
        CollectedBatch batch = Map(
            Message("model-a"), Answer(), Message(null, simulated: true), Answer(),
            Message("model-b", 300_000, 500), Answer());

        Assert.Equal([Size(300_000, MessageSize), Size(300_000, MessageSize), null], Sizes(batch));
    }

    [Fact]
    public void Map_NextMessageWithoutAReading_LeavesTheSizeUnknown()
    {
        CollectedBatch batch = Map(Conversation(256_000, 900), Message("model-a"), Message("model-b"));

        Assert.Equal([null, Size(256_000, ConversationSize)], Sizes(batch));
    }

    [Fact]
    public void Map_TurnOfAnUnknownModel_HasNoSize()
    {
        CollectedBatch batch = Map(Conversation(256_000, 900), Message(null), Answer(), Message(null, limit: 300_000, used: 500));

        Assert.Equal([null, null], Sizes(batch));
    }

    /// <summary>A size that is not positive is no size.</summary>
    /// <param name="limit">Size Cursor wrote.</param>
    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void Map_SizeThatIsNotPositive_IsNotStored(long limit)
    {
        CollectedBatch batch = Map(Conversation(limit, 900), Message("model-a"), Message("model-a", limit, 500));

        Assert.Equal([null, null], Sizes(batch));
    }

    /// <summary>An older store names the model on the answer. It still gives the turn its model, but no size is tied to it.</summary>
    [Fact]
    public void Map_ModelOnlyOnTheAnswer_IsTheTurnsModelWithoutASize()
    {
        CollectedBatch batch = Map(Conversation(256_000, 900), Message(null), Answer("model-a"), Answer("model-b"));

        Assert.Equal(["model-a"], Models(batch));
        Assert.Equal([null], Sizes(batch));
    }

    [Fact]
    public void Map_TwoConversationsInOneExport_DoNotShareAModelOrASize()
    {
        CollectedBatch batch = Map(
            Message("model-a") with { Conversation = "c1" },
            Message(null, limit: 256_000, used: 500, simulated: true) with { Conversation = "c2" });

        Assert.Equal(["model-a", UnknownModel], Models(batch));
        Assert.Equal([null, null], Sizes(batch));
    }

    private static ConversationFacts Conversation(long limit, long used) => new() { Limit = limit, Used = used };

    private static Row Message(string? model, long? limit = null, long? used = null, bool simulated = false) =>
        new(1, model) { OpeningLimit = limit, OpeningUsed = used, Simulated = simulated };

    private static Row Answer(string? model = null) => new(2, model);

    private static CollectedContextWindow Size(long tokens, string source) => new(tokens, source);

    private static IEnumerable<string?> Models(CollectedBatch batch) => batch.Records.Select(static record => record.Model);

    private static IEnumerable<CollectedContextWindow?> Sizes(CollectedBatch batch) =>
        batch.Records.Select(static record => record.Signals.ReportedContextWindow);

    private static CollectedBatch Map(params Row[] rows) => Map(new ConversationFacts(), rows);

    private static CollectedBatch Map(ConversationFacts conversation, params Row[] rows)
    {
        string json = JsonSerializer.Serialize(rows.Select((row, index) => new Dictionary<string, object?>
        {
            ["bubble_key"] = string.Create(CultureInfo.InvariantCulture, $"bubbleId:{row.Conversation}:b{index}"),
            ["input_tokens"] = 0,
            ["output_tokens"] = 0,
            ["model"] = row.Model,
            ["created_at"] = StartUtc.AddMinutes(index).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
            ["user_text"] = "made-up text",
            ["text_length"] = 12,
            ["bubble_type"] = row.Type,
            ["simulated"] = row.Simulated ? 1 : null,
            ["opening_context_limit"] = row.OpeningLimit,
            ["opening_context_used"] = row.OpeningUsed,
            ["subagent_model"] = conversation.SubagentModel,
            ["conversation_context_limit"] = conversation.Limit,
            ["conversation_context_used"] = conversation.Used,
        }));
        SourceUnit unit = new("cursor", "/fake/state.vscdb#c1", "cursor", "cursor-vscdb-reader", "5", "cursor-vscdb", "state.vscdb", "1-1", StartUtc, json.Length);

        CollectedBatch batch = new CursorMapper().Map(new NativeSourceUnit(unit, json, json.Length, StartUtc), StartUtc);

        Assert.Empty(batch.Problems);
        return batch;
    }

    private sealed record ConversationFacts
    {
        public string? SubagentModel { get; init; }

        public long? Limit { get; init; }

        public long? Used { get; init; }
    }

    private sealed record Row(int Type, string? Model)
    {
        public string Conversation { get; init; } = "c1";

        public bool Simulated { get; init; }

        public long? OpeningLimit { get; init; }

        public long? OpeningUsed { get; init; }
    }
}
