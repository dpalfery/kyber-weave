using System.Text;

namespace KyberDash.Domain;

/// <summary>
/// Looks up the largest input a model accepts on the service a tool runs through. It answers only when the tool's
/// service is known and the list gives one size for the model there; anything else is unknown, never a guess.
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
            (string Service, string Model) key = (entry.Service, NormalizeModel(entry.ListKey[(entry.ListKey.LastIndexOf('/') + 1)..]));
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

        int? size = null;
        foreach (string service in ServicesOf(harness))
        {
            string name = model.StartsWith(service + "/", StringComparison.OrdinalIgnoreCase) ? model[(service.Length + 1)..] : model;
            if (!sizes.TryGetValue((service, NormalizeModel(name)), out int? found))
                continue;

            if (found is null || (size is not null && size != found))
                return null;

            size = found;
        }

        return size;
    }

    /// <summary>
    /// Names the services a tool runs its models through, as the list spells them. A tool that can use any service,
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
