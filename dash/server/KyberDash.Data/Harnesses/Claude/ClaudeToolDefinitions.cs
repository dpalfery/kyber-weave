using KyberDash.Data.Collector;
using KyberDash.Domain;

namespace KyberDash.Data.Harnesses.Claude;

/// <summary>
/// Builds measured <see cref="CollectedToolDefinition"/> entries from Claude Code tool schemas,
/// shared by the transcript mapper and the API request-body parser.
/// </summary>
public static class ClaudeToolDefinitions
{
    /// <summary>
    /// Measures one tool schema from its own JSON text with an explicit MCP server name.
    /// </summary>
    /// <param name="position">Zero-based position in the record's tool-definition list.</param>
    /// <param name="toolName">The tool name as the sender advertised it.</param>
    /// <param name="schemaText">The tool's whole schema object as JSON text.</param>
    /// <param name="server">MCP server name the sender attributed, or <see langword="null"/>.</param>
    /// <param name="model">Model the schema was sent to; the tokenizer counts it under that model.</param>
    /// <returns>The measured definition.</returns>
    public static CollectedToolDefinition Measure(
        int position,
        string toolName,
        string schemaText,
        string? server,
        string? model)
    {
        ToolContentMeasurement measurement = ToolContentMeasurer.Measure(schemaText, model: model);
        return new CollectedToolDefinition(
            Position: position,
            ToolName: toolName,
            Server: server,
            SchemaTokens: measurement.MeasuredTokens,
            Tokenizer: measurement.MeasuredTokenizer,
            TokenizerIsModelOwn: measurement.MeasuredTokenizerIsModelOwn);
    }
}
