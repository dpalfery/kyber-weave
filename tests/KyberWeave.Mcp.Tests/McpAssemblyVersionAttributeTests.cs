using Xunit;

namespace KyberWeave.Mcp.Tests;

/// <summary>
/// Verifies version retrieval from the MCP assembly's version attributes.
/// </summary>
public class McpAssemblyVersionAttributeTests
{
    [Fact]
    public void McpAssemblyVersionRetrievalReturnsConfiguredVersion()
    {
        string version = McpHostStartup.GetVersion();

        Assert.StartsWith("0.1.0", version, StringComparison.Ordinal);
    }
}
