using System.Reflection;
using System.Text;
using System.Text.Json;

namespace KyberDash.Application.Capture.Factory;

/// <summary>The bytes of the Kyber-owned Factory marketplace tree.</summary>
internal static class FactoryPluginBundle
{
    /// <summary>Marketplace directory basename; Droid registers this name.</summary>
    public const string MarketplaceName = "kyberdash";

    /// <summary>Plugin directory name inside the marketplace tree.</summary>
    public const string PluginName = "kyberdash-factory";

    /// <summary>Plugin identity Droid installs: <c>kyberdash-factory@kyberdash</c>.</summary>
    public const string PluginIdentity = PluginName + "@" + MarketplaceName;

    /// <summary>Receipt file name under the KyberDash state directory.</summary>
    public const string ReceiptFileName = "factory-plugin-receipt.json";

    /// <summary>Staging receipt written before a tree write so a partial install stays recoverable.</summary>
    public const string StagingReceiptFileName = "factory-plugin-receipt.writing.json";

    /// <summary>Consent file name. Install never writes this file.</summary>
    public const string ConsentFileName = "factory-plugin.json";

    /// <summary>Relative paths of every file KyberDash owns in the marketplace tree.</summary>
    public static IReadOnlyList<string> OwnedRelativePaths { get; } =
    [
        ".factory-plugin/marketplace.json",
        PluginName + "/.factory-plugin/plugin.json",
        PluginName + "/hooks/hooks.json",
        PluginName + "/hooks/kyberdash-factory.mjs",
    ];

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Returns the current bundle keyed by path relative to the marketplace root.</summary>
    public static IReadOnlyDictionary<string, string> CurrentFiles()
    {
        Dictionary<string, string> files = new(StringComparer.Ordinal)
        {
            [".factory-plugin/marketplace.json"] = MarketplaceManifest(),
            [PluginName + "/.factory-plugin/plugin.json"] = PluginManifest(),
            [PluginName + "/hooks/hooks.json"] = HooksFile(),
            [PluginName + "/hooks/kyberdash-factory.mjs"] = HookRunnerSource(),
        };
        return files;
    }

    /// <summary>Reads the embedded hook runner source.</summary>
    public static string HookRunnerSource()
    {
        Assembly assembly = typeof(FactoryPluginBundle).Assembly;
        using Stream stream = assembly.GetManifestResourceStream("KyberDash.Application.Capture.Factory.kyberdash-factory.mjs")
            ?? throw new InvalidOperationException("The Factory hook runner resource is missing.");
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static string MarketplaceManifest() =>
        JsonSerializer.Serialize(
            new
            {
                name = MarketplaceName,
                description = "KyberDash capture plugins for Factory (Droid).",
                plugins = new[] { new { name = PluginName, source = "./" + PluginName } },
            },
            JsonOptions) + "\n";

    private static string PluginManifest() =>
        JsonSerializer.Serialize(
            new
            {
                name = PluginName,
                version = "1.0.0",
                description = "KyberDash capture plugin for Factory (Droid): reports session, turn and tool spans to the local KyberDash receiver.",
            },
            JsonOptions) + "\n";

    private static string HooksFile()
    {
        string command = "node ${DROID_PLUGIN_ROOT}/hooks/kyberdash-factory.mjs";
        object hook = new[] { new { hooks = new[] { new { type = "command", command } } } };
        Dictionary<string, object> events = new(StringComparer.Ordinal)
        {
            ["SessionStart"] = hook,
            ["UserPromptSubmit"] = hook,
            ["PreToolUse"] = hook,
            ["PostToolUse"] = hook,
            ["Stop"] = hook,
            ["SessionEnd"] = hook,
        };
        return JsonSerializer.Serialize(events, JsonOptions) + "\n";
    }
}
