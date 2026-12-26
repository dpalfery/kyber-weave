using KyberWeave.Arbiter.Hooks;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Configuration;
using Xunit;

namespace KyberWeave.Tests.Arbiter;

/// <summary>Runs the hook command for one harness event and captures what it wrote.</summary>
internal static class HarnessHookRun
{
    /// <summary>A configuration whose only setting is that the Arbiter is on.</summary>
    internal static KyberWeaveConfig EnabledConfig() =>
        new() { Arbiter = new ArbiterConfig { Enabled = true } };

    /// <summary>Runs one event through the adapters in <paramref name="registry"/>.</summary>
    /// <param name="harness">The harness token the hook is invoked with.</param>
    /// <param name="registry">The adapters the command looks the harness up in.</param>
    /// <param name="caller">The dispatching agent the hook is invoked with, or null for none.</param>
    /// <param name="stdin">The event payload.</param>
    /// <param name="loader">Loads the project configuration; <see cref="EnabledConfig"/> when null.</param>
    internal static async Task<(int Exit, string Stdout, string Log)> RunAsync(
        string harness,
        HarnessAdapterRegistry registry,
        string? caller,
        string stdin,
        Func<string, KyberWeaveConfig>? loader = null)
    {
        HookCommand command = ArbiterTestServices.Command(
            registry,
            loader ?? (_ => EnabledConfig()),
            () => "decision-test-1");
        using StringWriter stdout = new();
        using StringWriter log = new();
        int exit = await command.RunAsync(harness, caller, stdin, stdout, log);
        return (exit, stdout.ToString(), log.ToString());
    }

    /// <summary>Asserts ADR 0072's answer to a fault: the hook allows silently and logs the fail-closed code.</summary>
    /// <param name="run">What the hook run returned.</param>
    internal static void AssertFaultAllowedAndLogged((int Exit, string Stdout, string Log) run)
    {
        Assert.Equal(0, run.Exit);
        Assert.Equal(string.Empty, run.Stdout);
        Assert.Contains(HookCommand.FailClosedCode, run.Log, StringComparison.Ordinal);
    }
}
