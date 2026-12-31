using System.Globalization;
using System.Text.Json;
using KyberDash.Data.Collector;
using KyberDash.Data.Collector.Sources;

namespace KyberDash.Data.Harnesses.Devin;

/// <summary>
/// Reads the Devin CLI <c>sessions.db</c> for <see cref="SqliteHarnessSourceReader"/>: one unit per session
/// that holds at least one message node (hidden sessions included), exported as the D10 Devin document that
/// <see cref="DevinMapper"/> maps.
/// </summary>
/// <remarks>
/// A session with no nodes has nothing to map, so it is not listed; the inner join keeps it out of the
/// unit list rather than an in-memory filter. Hidden sessions are kept because the owner's hidden flag marks a
/// session the CLI does not show, not one whose conversation is absent. Devin stores its dates as
/// whole Unix seconds; the export writes them as ISO-8601 text in UTC, and text that is already stored passes
/// through. A session whose <c>last_activity_at</c> is not a date is skipped with a recorded problem, because a
/// silent default would move the session's time window.
/// </remarks>
public class DevinSqliteConversationSource : ISqliteConversationSource
{
    private const string SessionProblemCode = "DEVIN_SESSION_UNREADABLE";

    /// <inheritdoc />
    public IReadOnlyDictionary<string, IReadOnlyList<string>> RequiredColumns { get; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["sessions"] = ["id", "working_directory", "model", "title", "created_at", "last_activity_at", "metadata"],
            ["message_nodes"] = ["row_id", "session_id", "node_id", "parent_node_id", "chat_message", "created_at"],
        };

    /// <inheritdoc />
    public IEnumerable<SqliteConversation> ListConversations(SqliteConversationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        foreach (IReadOnlyDictionary<string, object?> row in context.Database.Query(
                     new DevinConversations()))
        {
            string? id = Text(row["id"]);
            if (string.IsNullOrEmpty(id))
            {
                RecordProblem(context, "no-id", "Skipping a Devin session with no id.");
                continue;
            }

            string activityText = DateText(row["last_activity_at"]) ?? string.Empty;
            if (!TryParseActivity(activityText, out DateTimeOffset? lastActivity))
            {
                RecordProblem(
                    context,
                    id,
                    $"Skipping Devin session '{id}': last_activity_at is not a date: '{activityText}'.");
                continue;
            }

            if (context.SinceUtc is { } since && lastActivity is { } activity && activity < since)
            {
                continue;
            }

            long nodeCount;
            try
            {
                nodeCount = Convert.ToInt64(row["node_count"], CultureInfo.InvariantCulture);
            }
            catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
            {
                RecordProblem(context, id, $"Skipping Devin session '{id}': node_count is not an integer ({ex.Message}).");
                continue;
            }

            yield return new SqliteConversation(id, $"{activityText}-{nodeCount}", lastActivity, CompanionKey: null);
        }
    }

    /// <inheritdoc />
    /// <exception cref="InvalidDataException">The session no longer exists.</exception>
    public void WriteExport(IHarnessSqliteDatabase database, string conversationId, Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(writer);

        IReadOnlyDictionary<string, object?> session = database
            .Query(new DevinSession { SessionId = conversationId })
            .FirstOrDefault()
            ?? throw new InvalidDataException($"Devin session '{conversationId}' no longer exists.");

        writer.WriteStartObject();
        SqliteHarnessSourceReader.WriteJsonString(writer, "session_id", conversationId);
        WriteText(writer, "model", session["model"]);
        WriteText(writer, "title", session["title"]);
        WriteText(writer, "working_directory", session["working_directory"]);
        WriteText(writer, "created_at", DateText(session["created_at"]));
        WriteText(writer, "last_activity_at", DateText(session["last_activity_at"]));
        SqliteHarnessSourceReader.WriteJsonColumn(writer, "session_metadata", session["metadata"]);

        writer.WriteStartArray("message_nodes");
        foreach (IReadOnlyDictionary<string, object?> node in database.Query(
                     new DevinMessageNodes { SessionId = conversationId }))
        {
            writer.WriteStartObject();
            WriteText(writer, "node_id", node["node_id"]);
            WriteText(writer, "parent_node_id", node["parent_node_id"]);
            WriteText(writer, "created_at", DateText(node["created_at"]));
            SqliteHarnessSourceReader.WriteJsonColumn(writer, "chat_message", node["chat_message"]);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>
    /// A stored date as text: whole Unix seconds become ISO-8601 in UTC. A number no date can hold, such as
    /// milliseconds, stays as it is; <see cref="ListConversations"/> reports it for <c>last_activity_at</c>.
    /// </summary>
    private static string? DateText(object? value) =>
        value is long seconds
        && seconds >= DateTimeOffset.MinValue.ToUnixTimeSeconds()
        && seconds <= DateTimeOffset.MaxValue.ToUnixTimeSeconds()
            ? DateTimeOffset.FromUnixTimeSeconds(seconds).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)
            : Text(value);

    private static bool TryParseActivity(string text, out DateTimeOffset? parsed)
    {
        parsed = null;
        if (text.Length == 0)
        {
            return true;
        }

        if (!DateTimeOffset.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset value))
        {
            return false;
        }

        parsed = value;
        return true;
    }

    private static void RecordProblem(SqliteConversationContext context, string session, string message) =>
        context.Problems.Add(new CollectedProblem(
            ProblemKey: $"devin-session:{context.DatabasePath}:{session}",
            Severity: "warning",
            Code: SessionProblemCode,
            Message: message,
            Location: context.DatabasePath,
            HarnessId: context.HarnessId));

    /// <summary>Writes a text column as a JSON string, or null when the column is NULL. Never parses it as JSON.</summary>
    private static void WriteText(Utf8JsonWriter writer, string propertyName, object? value)
    {
        if (value is null)
        {
            writer.WriteNull(propertyName);
        }
        else
        {
            SqliteHarnessSourceReader.WriteJsonString(writer, propertyName, Convert.ToString(value, CultureInfo.InvariantCulture));
        }
    }

    private static string? Text(object? value) =>
        value is null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
}
