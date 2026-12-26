using System.Text.Json;

namespace KyberWeave.Tests;

/// <summary>Reads the records of an exported documentation graph.</summary>
internal static class GraphExportRecords
{
    /// <summary>Whether a record is the edge with this label between these two nodes.</summary>
    internal static bool IsEdge(JsonElement edge, string label, string from, string to) =>
        edge.GetProperty("type").GetString() == "edge"
        && edge.GetProperty("label").GetString() == label
        && edge.GetProperty("from").GetString() == from
        && edge.GetProperty("to").GetString() == to;
}
