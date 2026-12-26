using System.Reflection;
using KyberWeave.Tests;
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
        // Arrange
        Assembly assembly = typeof(DocsTools).Assembly;

        // Act
        string version = AssemblyVersionReader.Read(assembly);

        // Assert
        Assert.NotNull(version);
        Assert.NotEmpty(version);
        Assert.StartsWith("0.1.0", version, StringComparison.Ordinal);
    }
}
