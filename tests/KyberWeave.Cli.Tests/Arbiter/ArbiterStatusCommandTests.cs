using KyberWeave.Cli.Commands.Arbiter;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Arbiter.Credentials;
using Xunit;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// Contract: <c>arbiter status</c> reports both global and project scope, brands the
/// project override, and enumerates the per-harness gap tiers.
/// </summary>
public sealed class ArbiterStatusCommandTests : IDisposable
{
    private readonly InMemoryArbiterHost _host = InMemoryArbiterHost.Create();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Status_ReportsGlobalAndProjectScope_WithProjectOverride()
    {
        _host.Get<IUserHostConfigStore>().WriteGlobalTargets(_host.HomeDirectory, ["warp", "opencode", "pi", "copilot", "commandcode"]);
        WriteProjectConfig(
            """
            arbiter:
              enabled: true
              global:
                targets:
                  - warp
              provider:
                kind: none
            """);

        ArbiterCommandRun execution = await _host.RunAsync(token => _host.Command<ArbiterStatusCommand>().ExecuteAsync(
            null!,
            new ArbiterSettings { Path = _host.WorkingDirectory },
            token));

        Assert.Equal(0, execution.ExitCode);
        Assert.Contains("GLOBAL scope", execution.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PROJECT scope", execution.Output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("project overrides global", execution.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Warp", execution.Output, StringComparison.Ordinal);
        Assert.Contains("fallback-only", execution.Output, StringComparison.Ordinal);
        Assert.Contains("Pi", execution.Output, StringComparison.Ordinal);
        Assert.Contains("partial", execution.Output, StringComparison.Ordinal);
        Assert.Contains("OpenCode", execution.Output, StringComparison.Ordinal);
        Assert.Contains("dispatch-unconfirmed", execution.Output, StringComparison.Ordinal);
        ArbiterCommandRuns.AssertHarnessLine(execution.Output, "Pi", "ungated", "kyber-weave arbiter install --project --target pi");
        ArbiterCommandRuns.AssertHarnessLine(execution.Output, "OpenCode", "ungated", "kyber-weave arbiter install --project --target opencode");

        // Command Code enforces through its mod, so the global tier reports the enforced
        // classification rather than the dispatch-unconfirmed one.
        ArbiterCommandRuns.AssertHarnessLine(execution.Output, "CommandCode", "enforced-global");
    }

    [Theory]
    [InlineData("https://api.typesafe.ai/v1", "provider:\n  endpoint: https://openrouter.ai/api/v1\n", true)]
    [InlineData("https://openrouter.ai/api/v1", "provider:\n  endpoint: https://openrouter.ai/api/v1\n", true)]
    [InlineData("https://openrouter.ai/api/v1", "provider:\n  model: nimble\n", false)]
    [InlineData("https://openrouter.ai/api/v1", null, false)]
    public async Task Status_FindsTheEnvironmentKeyOnlyForAnEndpointTheUserNamed(
        string repositoryEndpoint, string? userOverride, bool found)
    {
        _host.SetVariable(ArbiterKeyResolver.EnvVarName, "env-key");
        WriteProjectConfig(
            $"""
            arbiter:
              enabled: true
              provider:
                kind: systemone
                endpoint: {repositoryEndpoint}
            """);
        if (userOverride is not null)
        {
            _ = _host.Write(ArbiterUserSettings.GetPath(_host.HomeDirectory), userOverride);
        }

        ArbiterCommandRun execution = await _host.RunAsync(token => _host.Command<ArbiterStatusCommand>().ExecuteAsync(
            null!,
            new ArbiterSettings { Path = _host.WorkingDirectory },
            token));

        Assert.Equal(0, execution.ExitCode);
        Assert.Contains("Origin: https://openrouter.ai", execution.Output, StringComparison.Ordinal);
        Assert.Contains(found ? "Key: found." : "Key: missing.", execution.Output, StringComparison.Ordinal);
        Assert.Equal(!found, execution.Output.Contains(ArbiterKeyResolver.MissingKeyCode, StringComparison.Ordinal));
    }

    private void WriteProjectConfig(string yaml)
    {
        _ = _host.Write(_host.InWork(".kyber-weave", "kyber-weave.yml"), yaml);
    }
}
