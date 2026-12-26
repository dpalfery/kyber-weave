using System.Text;
using System.Text.Json;
using KyberDash.Data.Collector.Sources;

namespace KyberDash.Data.Tests.Harnesses;

/// <summary>Reads back the JSON a SQLite conversation source exports.</summary>
internal static class SqliteConversationExport
{
    /// <summary>Exports a conversation and returns the exact text written.</summary>
    internal static string ReadText(ISqliteConversationSource source, IHarnessSqliteDatabase database, string conversationId)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream))
        {
            source.WriteExport(database, conversationId, writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Exports a conversation and returns it parsed.</summary>
    internal static JsonElement ReadJson(ISqliteConversationSource source, IHarnessSqliteDatabase database, string conversationId)
    {
        using JsonDocument document = JsonDocument.Parse(ReadText(source, database, conversationId));
        return document.RootElement.Clone();
    }
}
