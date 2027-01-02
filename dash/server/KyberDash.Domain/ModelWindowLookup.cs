using System.Text;

namespace KyberDash.Domain;

/// <summary>
/// Looks up the largest input a model accepts on the service a tool runs through. It answers only when the tool's
/// services are known and the list gives the model one size on all of them; anything else is unknown, never a guess.
/// </summary>
public class ModelWindowLookup
{
    private readonly Dictionary<(string Service, string Model), int?> sizes = [];

    /// <summary>Initializes a lookup over the rows of a model list.</summary>
    /// <param name="entries">Rows of the list.</param>
    public ModelWindowLookup(IEnumerable<ModelWindowEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        foreach (ModelWindowEntry entry in entries)
        {
            (string Service, string Model) key = KeyOf(entry.Service, entry.ListKey[(entry.ListKey.LastIndexOf('/') + 1)..]);
            if (entry.MaxInputTokens is <= 0 or > ModelWindowList.LargestWindow || key.Service.Length == 0 || key.Model.Length == 0)
                continue;

            sizes[key] = sizes.TryGetValue(key, out int? known) && known != entry.MaxInputTokens
                ? null
                : entry.MaxInputTokens;
        }
    }

    /// <summary>A lookup that knows no model.</summary>
    public static ModelWindowLookup Empty { get; } = new([]);

    /// <summary>Returns the size of <paramref name="model"/> on the service <paramref name="harness"/> runs through.</summary>
    /// <param name="harness">Tool that ran the model.</param>
    /// <param name="model">Model name as the tool wrote it.</param>
    /// <returns>The size in tokens, or <see langword="null"/> when it is unknown.</returns>
    public int? SizeOf(string harness, string model)
    {
        ArgumentNullException.ThrowIfNull(harness);
        ArgumentNullException.ThrowIfNull(model);

        string name = model.Trim();
        string[] services = ServicesOf(harness);
        if (services.FirstOrDefault(service => name.StartsWith(service + "/", StringComparison.OrdinalIgnoreCase)) is { } named)
            name = name[(named.Length + 1)..];

        int?[] found = [.. services.Select(service => SizeOn(service, name)).Distinct()];
        return found is [{ } size] ? size : null;
    }

    private int? SizeOn(string service, string model) => sizes.GetValueOrDefault(KeyOf(service, model));

    /// <summary>
    /// Names the services a tool runs its models through, as the list spells them. A tool with two does not say for
    /// certain which one ran a turn, so both must give the same size. A tool that can use any service,
    /// or a model on the local machine, has none: its model names do not say where the model ran. Copilot has none
    /// either: it reports its own size, which can differ from the listed one.
    /// </summary>
    private static string[] ServicesOf(string harness) =>
        CanonPricing.NormalizeHarnessName(harness) switch
        {
            "claude-code" or "claude-cli" or "claude-unclassified" => ["anthropic"],
            "codex" or "codex-cli" or "codex-desktop" or "codex-unclassified" => ["openai", "chatgpt"],
            _ => [],
        };

    private static (string Service, string Model) KeyOf(string service, string model) =>
        (service.Trim().ToUpperInvariant(), NormalizeModel(model));

    /// <summary>Gives <c>Claude-Opus-5.5</c> and <c>claude-opus-5-5</c> one spelling.</summary>
    private static string NormalizeModel(string model)
    {
        StringBuilder name = new(model.Trim().ToUpperInvariant());
        for (int i = 1; i < name.Length - 1; i++)
        {
            if (name[i] == '.' && char.IsAsciiDigit(name[i - 1]) && char.IsAsciiDigit(name[i + 1]))
                name[i] = '-';
        }

        return name.ToString();
    }
}
