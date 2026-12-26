using System.Text.Json;
using KyberWeave.Arbiter.Hooks;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Arbiter.ModelTargets;
using KyberWeave.Core.Configuration;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// The model targeting the delivery and resolver tests share: easy, standard and hard work each go to a tier of their
/// own, and Claude's dispatch tool takes the tier's model alias.
/// </summary>
internal static class ClaudeModelTargeting
{
    private static readonly ModelOverrideCapability ClaudeOverride = new(
        true,
        "model",
        new HashSet<string>(StringComparer.Ordinal) { "sonnet", "opus", "haiku", "fable" },
        "https://code.claude.com/docs/en/sub-agents");

    /// <summary>The targeting section in the given mode.</summary>
    internal static ArbiterModelTargetingConfig Section(string mode) => new(
        mode,
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["easy"] = "fast",
            ["standard"] = "general",
            ["hard"] = "dev-hard",
        },
        ["fast", "general", "dev-hard"]);

    /// <summary>The shipped Arbiter configuration, enabled, with <paramref name="targeting"/> as its targeting section.</summary>
    internal static KyberWeaveConfig Config(ArbiterModelTargetingConfig targeting) => new()
    {
        Arbiter = ArbiterConfigDefaults.Product with { Enabled = true, ModelTargeting = targeting },
        Ontology = OntologyConfig.ProductDefaults.WithDocsRoot("docs"),
    };

    /// <summary>The hook context of a Claude dispatch in the host's repository.</summary>
    internal static HookContext Context(InMemoryArbiterHost host) => new(
        host.RepoRoot,
        () => "decision-27",
        TextWriter.Null,
        ModelOverride: ClaudeOverride);

    /// <summary>Writes the model-targets table the resolver reads.</summary>
    /// <param name="host">The host whose Arbiter directory holds the table.</param>
    /// <param name="deepToken">The model of the tier hard work goes to.</param>
    internal static void WriteTable(InMemoryArbiterHost host, string deepToken = "opus")
    {
        ArbiterModelTargets table = new(
            ArbiterModelTargets.SchemaName,
            "claude",
            new ArbiterModelTargetsPreset("work", "d"),
            "b",
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["fast"] = "haiku",
                ["general"] = "sonnet",
                ["dev-hard"] = deepToken,
            },
            new Dictionary<string, ArbiterModelTargetsAgent>(StringComparer.Ordinal)
            {
                ["dev-medium"] = new("general", "sonnet"),
            });
        _ = host.Write(
            Path.Combine(host.ArbiterDirectory, "model-targets.claude.json"),
            JsonSerializer.Serialize(table));
    }
}
