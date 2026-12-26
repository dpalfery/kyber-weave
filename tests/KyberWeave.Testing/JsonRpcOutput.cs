using System.Text.Json;

namespace KyberWeave.Tests;

/// <summary>Reads what an MCP server wrote to its standard output, one JSON-RPC message a line.</summary>
internal static class JsonRpcOutput
{
    /// <summary>The ids of the requests that were answered with a result, in the order written.</summary>
    /// <param name="written">Everything the server wrote.</param>
    /// <returns>The ids.</returns>
    internal static List<long> AnsweredIds(string written)
    {
        List<long> ids = [];
        foreach (string line in written.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            using JsonDocument message = JsonDocument.Parse(line);
            JsonElement root = message.RootElement;
            if (root.TryGetProperty("result", out _) && root.TryGetProperty("id", out JsonElement id))
            {
                ids.Add(id.GetInt64());
            }
        }

        return ids;
    }
}
