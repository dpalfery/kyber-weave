using KyberDash.Api;
using KyberDash.Core.Exceptions;
using Xunit;

namespace KyberDash.Presentation.Tests;

/// <summary>Verifies the LM Studio address: its default, an override, and a refusal that repeats nothing.</summary>
public class LmStudioAddressTests
{
    [Theory]
    [InlineData(null, "http://localhost:1234/")]
    [InlineData("  ", "http://localhost:1234/")]
    [InlineData("http://studio.test:4321", "http://studio.test:4321/")]
    public void Address_ReachesTheApplicationOptions(string? raw, string expected)
    {
        DashRuntimeSettings settings = new() { LmStudioAddress = DashRuntimeSettings.ParseLmStudioAddress(raw) };

        Assert.Equal(expected, settings.ToDashOptions().LmStudioAddress.AbsoluteUri);
    }

    [Theory]
    [InlineData("studio-secret")]
    [InlineData("file:///studio-secret")]
    [InlineData("http://user:studio-secret@localhost:1234")]
    public void UnusableAddress_IsRefusedWithoutRepeatingIt(string raw)
    {
        DashValidationException refusal = Assert.Throws<DashValidationException>(() => DashRuntimeSettings.ParseLmStudioAddress(raw));

        Assert.Equal("INVALID_LM_STUDIO_URL", refusal.Code);
        Assert.DoesNotContain("studio-secret", refusal.Message, StringComparison.Ordinal);
    }
}
