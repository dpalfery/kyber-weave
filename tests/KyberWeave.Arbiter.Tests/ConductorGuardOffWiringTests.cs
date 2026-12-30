using System.Text.Json;
using KyberWeave.Arbiter;
using KyberWeave.Contracts.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// The <c>guard</c> verb answers most events without a container, so it has its own path to "is the Arbiter off
/// here": it builds one only to ask that, once it has something to say.
/// </summary>
public sealed class ConductorGuardOffWiringTests
{
    private static readonly string Edit = JsonSerializer.Serialize(new
    {
        cwd = "/repo",
        sessionId = "s-1",
        timestamp = 1,
        toolName = "edit",
        toolArgs = new { path = "src/a.cs" },
    });

    [Fact]
    public async Task GuardVerb_SaysNothingWhereTheHostSaysTheArbiterIsOff()
    {
        using InMemoryArbiterHost host = InMemoryArbiterHost.Create();
        host.Write(host.InHome(".kyber-weave", "kyber-weave.yml"), "arbiter:\n  disabled-targets: [copilot]\n");
        using StringReader stdin = new(Edit);
        using StringWriter stdout = new();

        int exit = await Composition.DispatchAsync(
            ["guard"], stdin, stdout, TextWriter.Null, commandFactory: null,
            services: () => new ServiceCollection().AddSingleton(host.Get<IConductorGuard>()).BuildServiceProvider());

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, stdout.ToString());
    }

    [Fact]
    public async Task GuardVerb_KeepsItsAnswerAndSaysWhyWhenTheHostCannotBeAsked()
    {
        using StringReader stdin = new(Edit);
        using StringWriter stdout = new();
        using StringWriter stderr = new();

        await Composition.DispatchAsync(
            ["guard"], stdin, stdout, stderr, commandFactory: null,
            services: () => throw new InvalidOperationException("no container"));

        Assert.Contains("\"deny\"", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("could not ask whether the Arbiter is off", stderr.ToString(), StringComparison.Ordinal);
    }
}
