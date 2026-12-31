using KyberWeave.Core.Configuration;

namespace KyberWeave.Domain.Mcp;

/// <summary>The outcome of loading the MCP declaration from a repository.</summary>
/// <param name="Success">Whether the configuration loaded.</param>
/// <param name="Mcp">The declaration, when it loaded.</param>
/// <param name="Error">Why it did not load, when it did not.</param>
public sealed record McpDeclarationLoad(bool Success, McpConfig? Mcp, string? Error);
