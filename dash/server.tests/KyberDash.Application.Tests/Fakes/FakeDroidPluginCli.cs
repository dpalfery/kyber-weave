using KyberDash.Contracts.Services;

namespace KyberDash.Application.Tests.Fakes;

/// <summary>Records Droid plugin commands and returns scripted registry output.</summary>
internal sealed class FakeDroidPluginCli : IDroidPluginCli
{
    /// <summary>When <see langword="false"/>, install must fail without writing a success line.</summary>
    public bool Available { get; set; } = true;

    /// <summary>When set, the named command returns this failure.</summary>
    public Dictionary<string, DroidCliResult> Failures { get; } = new(StringComparer.Ordinal);

    /// <summary>Plugin identities the fake registry reports.</summary>
    public HashSet<string> InstalledPlugins { get; } = new(StringComparer.Ordinal);

    /// <summary>Marketplace names the fake registry reports.</summary>
    public HashSet<string> Marketplaces { get; } = new(StringComparer.Ordinal);

    /// <summary>Argv-like command names in call order.</summary>
    public List<string> Commands { get; } = [];

    /// <inheritdoc />
    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Available);

    /// <inheritdoc />
    public Task<DroidCliResult> ListPluginsAsync(CancellationToken cancellationToken = default)
    {
        Commands.Add("plugin list --scope user");
        if (Failures.TryGetValue("list-plugins", out DroidCliResult failure))
            return Task.FromResult(failure);

        string body = InstalledPlugins.Count == 0
            ? "No plugins installed"
            : "PLUGIN STATUS SOURCE VERSION\n" + string.Join('\n', InstalledPlugins.Select(static id => $"{id} Enabled user 1"));
        return Task.FromResult(new DroidCliResult(0, body, string.Empty));
    }

    /// <inheritdoc />
    public Task<DroidCliResult> ListMarketplacesAsync(CancellationToken cancellationToken = default)
    {
        Commands.Add("plugin marketplace list");
        if (Failures.TryGetValue("list-marketplaces", out DroidCliResult failure))
            return Task.FromResult(failure);

        string body = Marketplaces.Count == 0
            ? "No marketplaces"
            : "MARKETPLACE SOURCE PLUGINS\n" + string.Join('\n', Marketplaces.Select(static name => $"{name} local 1"));
        return Task.FromResult(new DroidCliResult(0, body, string.Empty));
    }

    /// <inheritdoc />
    public Task<DroidCliResult> AddMarketplaceAsync(string marketplaceRoot, CancellationToken cancellationToken = default)
    {
        Commands.Add($"plugin marketplace add {marketplaceRoot}");
        if (Failures.TryGetValue("add", out DroidCliResult failure))
            return Task.FromResult(failure);
        _ = Marketplaces.Add("kyberdash");
        return Task.FromResult(new DroidCliResult(0, "added", string.Empty));
    }

    /// <inheritdoc />
    public Task<DroidCliResult> InstallPluginAsync(CancellationToken cancellationToken = default)
    {
        Commands.Add("plugin install kyberdash-factory@kyberdash --scope user");
        if (Failures.TryGetValue("install", out DroidCliResult failure))
            return Task.FromResult(failure);
        _ = InstalledPlugins.Add("kyberdash-factory@kyberdash");
        return Task.FromResult(new DroidCliResult(0, "installed", string.Empty));
    }

    /// <inheritdoc />
    public Task<DroidCliResult> UpdatePluginAsync(CancellationToken cancellationToken = default)
    {
        Commands.Add("plugin update kyberdash-factory@kyberdash --scope user");
        if (Failures.TryGetValue("update", out DroidCliResult failure))
            return Task.FromResult(failure);
        return Task.FromResult(new DroidCliResult(0, "updated", string.Empty));
    }
}
