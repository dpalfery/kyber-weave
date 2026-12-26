using System.Reflection;
using KyberWeave.Cli.Commands.Agents;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// Verifies version retrieval from the CLI assembly's version attributes.
/// </summary>
public class CliAssemblyVersionAttributeTests
{
    [Fact]
    public void CliAssemblyVersionRetrievalReturnsConfiguredVersion()
    {
        // Arrange
        Assembly assembly = typeof(AgentCatalogCommand).Assembly;

        // Act
        string version = AssemblyVersionReader.Read(assembly);

        // Assert
        Assert.NotNull(version);
        Assert.NotEmpty(version);
        Assert.StartsWith("0.1.0", version, StringComparison.Ordinal);
    }

    [Fact]
    public void GetVersionFromAssemblyPrefersInformationalVersionOverAssemblyVersion()
    {
        // Arrange
        Assembly assembly = typeof(AgentCatalogCommand).Assembly;
        string? expectedInformationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        // Act
        string version = AssemblyVersionReader.Read(assembly);

        // Assert
        Assert.Equal(expectedInformationalVersion, version);
    }

    [Fact]
    public void GetVersionFromAssemblyReturnsFallbackWhenNoVersionAttributesPresent()
    {
        // Arrange: string assembly (System.Private.CoreLib) may or may not have InformationalVersion,
        // but we test our helper with a custom resolution path.
        string dummyVersion = AssemblyVersionReader.Read(null);

        // Assert
        Assert.Equal("0.0.0", dummyVersion);
    }
}
