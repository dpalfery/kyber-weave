using System.Globalization;
using System.Text.Json;
using KyberDash.Data.Collector;
using KyberDash.Data.Collector.Sources;

namespace KyberDash.Data.Harnesses.Cursor;

/// <summary>
/// Reads Cursor's <c>cursorDiskKV</c> bubble rows from <c>state.vscdb</c> as one conversation per composer.
/// </summary>
/// <remarks>
/// A composer is found from its bubble keys (<c>bubbleId:&lt;composerId&gt;:&lt;bubbleId&gt;</c>) by a key-only
/// range scan over the unique key index, so discovery never reads a bubble value, and a composer whose
/// <c>composerData:</c> row is missing is still listed. There is no time filter, because the table has no
/// activity column. The revision token is the bubble count, the largest rowid and, when the composer has one, its
/// context meter: Cursor can move the meter after the last message, and that is the size of the last turn. A
/// subagent's model is left out on purpose: only its first turns take it, and a later change cannot have affected
/// them. The export is the D10 array that <see cref="CursorMapper"/> reads; a bubble without a value is written as JSON
/// <c>null</c>, never a default (D9).
/// </remarks>
public class CursorSqliteConversationSource : ISqliteConversationSource
{
    private const string WorkspaceStorageFolder = "workspaceStorage";
    private const string WorkspaceDatabaseName = "state.vscdb";
    private const string WorkspaceFileName = "workspace.json";
    private const string WorkspaceProblemCode = "CURSOR_WORKSPACE_UNREADABLE";
    private const string ComposerProblemCode = "CURSOR_COMPOSER_UNREADABLE";

    /// <inheritdoc />
    public IReadOnlyDictionary<string, IReadOnlyList<string>> RequiredColumns { get; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["cursorDiskKV"] = ["key", "value"],
        };

    /// <inheritdoc />
    /// <remarks>
    /// The composer id is the text between the first and second <c>:</c> of a bubble key, so a key with no
    /// second colon, or an empty composer id, is not a composer and is left out of the scan.
    /// </remarks>
    public IEnumerable<SqliteConversation> ListConversations(SqliteConversationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Dictionary<string, string> workspaceByComposer = BuildWorkspaceMap(context);
        List<SqliteConversation> conversations = [];
        int rowNumber = 0;
        foreach (IReadOnlyDictionary<string, object?> row in context.Database.Query(new CursorComposers()))
        {
            rowNumber++;
            try
            {
                string composerId = ReadText(row, "composer_id");
                long bubbleCount = ReadInteger(row, "bubble_count");
                long maxRowId = ReadInteger(row, "max_rowid");
                string contextReading = row["context_reading"] is string reading ? $"-{reading}" : string.Empty;
                conversations.Add(new SqliteConversation(
                    Id: composerId,
                    RevisionToken: string.Create(CultureInfo.InvariantCulture, $"{bubbleCount}-{maxRowId}{contextReading}"),
                    LastActivityUtc: null,
                    CompanionKey: workspaceByComposer.GetValueOrDefault(composerId)));
            }
            catch (InvalidDataException ex)
            {
                // One unreadable composer row must not hide the others: record it and carry on.
                context.Problems.Add(new CollectedProblem(
                    ProblemKey: string.Create(CultureInfo.InvariantCulture, $"cursor-composer:{context.DatabasePath}:row-{rowNumber}"),
                    Severity: "warning",
                    Code: ComposerProblemCode,
                    Message: string.Create(CultureInfo.InvariantCulture, $"Skipping Cursor composer row {rowNumber}: {ex.Message}"),
                    Location: context.DatabasePath,
                    HarnessId: context.HarnessId));
            }
        }

        return conversations;
    }

    /// <summary>
    /// Maps each composer id to the <c>workspace.json</c> of the workspace that claims it (D14). The map is
    /// built once per listing from every <c>Cursor/User/workspaceStorage/&lt;hash&gt;/state.vscdb</c>, whose
    /// <c>ItemTable</c> row <c>composer.composerData</c> lists <c>allComposers[].composerId</c>. A workspace
    /// database that cannot be opened or holds malformed JSON adds one warning and is skipped. A database with no
    /// such row never used chat, so it holds no composers and adds no problem.
    /// </summary>
    private static Dictionary<string, string> BuildWorkspaceMap(SqliteConversationContext context)
    {
        Dictionary<string, string> map = new(StringComparer.Ordinal);
        string? userDirectory = Path.GetDirectoryName(Path.GetDirectoryName(context.DatabasePath));
        if (string.IsNullOrEmpty(userDirectory))
        {
            return map;
        }

        string storageRoot = Path.Combine(userDirectory, WorkspaceStorageFolder);
        if (!context.FileSystem.DirectoryExists(storageRoot))
        {
            return map;
        }

        foreach (string hashDirectory in context.FileSystem.EnumerateDirectories(storageRoot).Order(StringComparer.Ordinal))
        {
            string databasePath = Path.Combine(hashDirectory, WorkspaceDatabaseName);
            if (!context.FileSystem.FileExists(databasePath))
            {
                continue;
            }

            string workspaceFile = Path.Combine(hashDirectory, WorkspaceFileName);
            string? companionKey = context.FileSystem.FileExists(workspaceFile) ? workspaceFile : null;
            try
            {
                IReadOnlyList<string> composerIds = ReadWorkspaceComposerIds(context.Sqlite, databasePath);
                context.ListedDatabases?.Add(new ListedDatabase(context.HarnessId, databasePath));
                if (companionKey is null)
                {
                    continue;
                }

                foreach (string composerId in composerIds)
                {
                    // The first workspace to claim a composer keeps it, so a map is stable across runs.
                    map.TryAdd(composerId, companionKey);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or InvalidOperationException)
            {
                context.Problems.Add(new CollectedProblem(
                    ProblemKey: $"cursor-workspace:{databasePath}",
                    Severity: "warning",
                    Code: WorkspaceProblemCode,
                    Message: $"Skipping Cursor workspace database {databasePath}: {ex.Message}",
                    Location: databasePath,
                    HarnessId: context.HarnessId));
            }
        }

        return map;
    }

    private static List<string> ReadWorkspaceComposerIds(IHarnessSqliteSource sqlite, string databasePath)
    {
        using IHarnessSqliteDatabase database = sqlite.Open(databasePath);
        string? value = null;
        foreach (IReadOnlyDictionary<string, object?> row in database.Query(new CursorWorkspaceComposers()))
        {
            value = row["value"] as string;
            break;
        }

        // A workspace with no composer.composerData row never used chat: it holds no composers, and that is not a fault (D14).
        if (value is null)
        {
            return [];
        }

        using JsonDocument document = JsonDocument.Parse(value);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("allComposers", out JsonElement composers)
            || composers.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("composer.composerData has no allComposers array.");
        }

        List<string> ids = [];
        foreach (JsonElement composer in composers.EnumerateArray())
        {
            if (composer.ValueKind == JsonValueKind.Object
                && composer.TryGetProperty("composerId", out JsonElement id)
                && id.ValueKind == JsonValueKind.String
                && id.GetString() is { Length: > 0 } composerId)
            {
                ids.Add(composerId);
            }
        }

        return ids;
    }

    /// <inheritdoc />
    /// <exception cref="InvalidDataException">The composer has no bubble rows; it no longer exists.</exception>
    /// <remarks>
    /// The bubble values are read with <c>json_extract</c> in SQL, so the reader never parses a whole bubble.
    /// The user text is cut to 500 characters in SQL, and <c>text_length</c> keeps the full length.
    /// </remarks>
    public void WriteExport(IHarnessSqliteDatabase database, string conversationId, Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        ArgumentNullException.ThrowIfNull(writer);

        // The first row is read before the array opens, so a composer that has vanished writes nothing.
        using IEnumerator<IReadOnlyDictionary<string, object?>> rows =
            database.Query(new CursorBubbles { ComposerId = conversationId }).GetEnumerator();
        if (!rows.MoveNext())
        {
            throw new InvalidDataException(
                string.Create(CultureInfo.InvariantCulture, $"Cursor composer {conversationId} has no bubble rows; it no longer exists."));
        }

        writer.WriteStartArray();
        do
        {
            WriteBubble(writer, rows.Current);
        }
        while (rows.MoveNext());
        writer.WriteEndArray();
    }

    private static void WriteBubble(Utf8JsonWriter writer, IReadOnlyDictionary<string, object?> row)
    {
        writer.WriteStartObject();
        WriteText(writer, "bubble_key", row["bubble_key"]);
        SqliteHarnessSourceReader.WriteJsonColumn(writer, "input_tokens", row["input_tokens"]);
        SqliteHarnessSourceReader.WriteJsonColumn(writer, "output_tokens", row["output_tokens"]);
        WriteText(writer, "model", row["model"]);
        WriteText(writer, "created_at", row["created_at"]);
        WriteText(writer, "request_id", row["request_id"]);
        WriteText(writer, "user_text", row["user_text"]);
        SqliteHarnessSourceReader.WriteJsonColumn(writer, "text_length", row["text_length"]);
        SqliteHarnessSourceReader.WriteJsonColumn(writer, "bubble_type", row["bubble_type"]);
        SqliteHarnessSourceReader.WriteJsonColumn(writer, "simulated", row["simulated"]);
        SqliteHarnessSourceReader.WriteJsonColumn(writer, "opening_context_limit", row["opening_context_limit"]);
        SqliteHarnessSourceReader.WriteJsonColumn(writer, "opening_context_used", row["opening_context_used"]);
        WriteText(writer, "subagent_model", row["subagent_model"]);
        SqliteHarnessSourceReader.WriteJsonColumn(writer, "conversation_context_limit", row["conversation_context_limit"]);
        SqliteHarnessSourceReader.WriteJsonColumn(writer, "conversation_context_used", row["conversation_context_used"]);
        writer.WriteEndObject();
    }

    // Text goes out as a JSON string even when it looks like JSON: user_text is prose, and the generic
    // writer would otherwise turn a bubble whose text is "[1, 2]" into an array. Non-text falls back to the generic writer.
    private static void WriteText(Utf8JsonWriter writer, string propertyName, object? value)
    {
        if (value is string text)
        {
            SqliteHarnessSourceReader.WriteJsonString(writer, propertyName, text);
            return;
        }

        SqliteHarnessSourceReader.WriteJsonColumn(writer, propertyName, value);
    }

    private static string ReadText(IReadOnlyDictionary<string, object?> row, string column) =>
        row[column] as string
        ?? throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"Cursor composer query returned no text in '{column}'."));

    private static long ReadInteger(IReadOnlyDictionary<string, object?> row, string column) =>
        row[column] switch
        {
            long value => value,
            int value => value,
            _ => throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"Cursor composer query returned no integer in '{column}'.")),
        };
}
