using System.Reflection;
using KyberDash.Api;
using KyberDash.Core.Exceptions;
using Xunit;

namespace KyberDash.Presentation.Tests;

/// <summary>Verifies the LM Studio address: its default, an override, and a refusal that repeats nothing.</summary>
public class LmStudioAddressTests
{
    private const string Variable = "KYBERDASH_LM_STUDIO_URL";

    [Theory]
    [InlineData(null, "http://localhost:1234/")]
    [InlineData("  ", "http://localhost:1234/")]
    [InlineData("http://studio.test:4321", "http://studio.test:4321/")]
    [InlineData(" https://studio.test/ ", "https://studio.test/")]
    [InlineData("http://[::1]:1234", "http://[::1]:1234/")]
    public void Address_ReachesTheApplicationOptions(string? raw, string expected)
    {
        DashRuntimeSettings settings = new() { LmStudioAddress = DashRuntimeSettings.ParseLmStudioAddress(raw) };

        Assert.Equal(expected, settings.ToDashOptions().LmStudioAddress.AbsoluteUri);
    }

    /// <summary>Anything but a scheme, a host and a port is refused, because the reader would drop it.</summary>
    [Theory]
    [InlineData("studio-secret")]
    [InlineData("file:///studio-secret")]
    [InlineData("http://user:studio-secret@localhost:1234")]
    [InlineData("http://studio-secret@localhost:1234")]
    [InlineData("http:studio-secret:1234")]
    [InlineData("http:///studio-secret:1234")]
    [InlineData("http://studio-secret:0")]
    [InlineData("http://studio-secret:99999")]
    [InlineData("http://localhost:1234/studio-secret")]
    [InlineData("http://localhost:1234?token=studio-secret")]
    [InlineData("http://localhost:1234#studio-secret")]
    public void UnusableAddress_IsRefusedWithoutRepeatingIt(string raw)
    {
        DashValidationException refusal = Assert.Throws<DashValidationException>(() => DashRuntimeSettings.ParseLmStudioAddress(raw));

        Assert.Equal("INVALID_LM_STUDIO_URL", refusal.Code);
        Assert.DoesNotContain("studio-secret", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CommandLine_ReadsTheAddressFromTheEnvironment()
    {
        string? previous = Environment.GetEnvironmentVariable(Variable);
        try
        {
            Environment.SetEnvironmentVariable(Variable, "http://studio.test:4321");

            DashRuntimeSettings settings = Assert.IsType<DashRuntimeSettings>(CallCommandLine("Parse", new List<string>()));

            Assert.Equal(new Uri("http://studio.test:4321"), settings.LmStudioAddress);
        }
        finally
        {
            Environment.SetEnvironmentVariable(Variable, previous);
        }
    }

    [Fact]
    public void Help_NamesTheVariable()
    {
        using StringWriter help = new();

        _ = CallCommandLine("WriteHelp", help);

        Assert.Contains(Variable, help.ToString(), StringComparison.Ordinal);
    }

    /// <summary>The command line is internal to the API, which grants this project no access, so it is reached through reflection.</summary>
    private static object? CallCommandLine(string method, object argument) =>
        typeof(DashRuntimeSettings).Assembly
            .GetType("KyberDash.Api.DashCommandLine", throwOnError: true)!
            .GetMethod(method, BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, [argument]);
}
