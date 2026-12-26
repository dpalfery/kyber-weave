using System.Reflection;
using System.Reflection.Emit;
using KyberWeave.Cli;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// Verifies the versions the CLI reads from its assembly's version attributes.
/// </summary>
public class CliAssemblyVersionAttributeTests
{
    [Fact]
    public void TheCliReportsItsConfiguredVersionWithoutBuildMetadata()
    {
        string version = CliApplication.GetVersion();

        Assert.StartsWith("0.1.0", version, StringComparison.Ordinal);
        Assert.DoesNotContain("+", version, StringComparison.Ordinal);
    }

    [Fact]
    public void InformationalPrefersTheInformationalVersionOverTheAssemblyVersion()
    {
        Assembly assembly = typeof(CliApplication).Assembly;
        string? expected = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        Assert.NotNull(expected);
        Assert.NotEqual(assembly.GetName().Version?.ToString(), expected);
        Assert.Equal(expected, CliAssemblyVersion.Informational(assembly));
    }

    [Fact]
    public void InformationalFallsBackToTheAssemblyVersionWhenThereIsNoInformationalVersion()
    {
        AssemblyName name = new("NoInformationalVersion") { Version = new Version(3, 2, 1, 0) };
        Assembly assembly = AssemblyBuilder.DefineDynamicAssembly(name, AssemblyBuilderAccess.Run);

        Assert.Equal("3.2.1.0", CliAssemblyVersion.Informational(assembly));
    }
}
