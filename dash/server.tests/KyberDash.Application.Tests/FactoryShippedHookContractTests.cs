using KyberDash.Application.Capture.Factory;
using Xunit;

namespace KyberDash.Application.Tests;

/// <summary>
/// Pins that the embedded Factory hook runner is the shipped source. Behaviour is proved by
/// the native Node test of that same file, not by duplicating the runner in C#.
/// </summary>
public sealed class FactoryShippedHookContractTests
{
    [Fact]
    public void EmbeddedRunnerIsTheShippedFactoryHookSource()
    {
        string script = FactoryPluginBundle.HookRunnerSource();

        Assert.StartsWith("// kyberdash-factory-plugin v1", script, StringComparison.Ordinal);
        Assert.Contains("export { runHook };", script, StringComparison.Ordinal);
        Assert.DoesNotContain("writeFileAtomic(consentPath", script, StringComparison.Ordinal);
        Assert.Contains("SessionStart", FactoryPluginBundle.CurrentFiles()["kyberdash-factory/hooks/hooks.json"], StringComparison.Ordinal);
        Assert.Contains("UserPromptSubmit", FactoryPluginBundle.CurrentFiles()["kyberdash-factory/hooks/hooks.json"], StringComparison.Ordinal);
        Assert.Contains("PreToolUse", FactoryPluginBundle.CurrentFiles()["kyberdash-factory/hooks/hooks.json"], StringComparison.Ordinal);
        Assert.Contains("PostToolUse", FactoryPluginBundle.CurrentFiles()["kyberdash-factory/hooks/hooks.json"], StringComparison.Ordinal);
        Assert.Contains("Stop", FactoryPluginBundle.CurrentFiles()["kyberdash-factory/hooks/hooks.json"], StringComparison.Ordinal);
        Assert.Contains("SessionEnd", FactoryPluginBundle.CurrentFiles()["kyberdash-factory/hooks/hooks.json"], StringComparison.Ordinal);
    }
}
