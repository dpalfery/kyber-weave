using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KyberDash.Contracts.Services;

namespace KyberDash.Application.Capture.Factory;

/// <summary>
/// Publishes the Kyber-owned Factory marketplace tree and asks Droid to install it.
/// Never reads or writes the owner's Factory settings files.
/// </summary>
internal sealed class FactoryPluginInstaller
{
    private const int WriteAttempts = 2;

    private static readonly JsonSerializerOptions ReceiptJson = new() { WriteIndented = true };

    private readonly ICaptureFileSystem files;
    private readonly IDroidPluginCli droid;

    /// <summary>Initializes a new installer.</summary>
    /// <param name="files">Writable capture file-system seam.</param>
    /// <param name="droid">Droid plugin CLI seam.</param>
    public FactoryPluginInstaller(ICaptureFileSystem files, IDroidPluginCli droid)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(droid);
        this.files = files;
        this.droid = droid;
    }

    /// <summary>Installs or refreshes the Factory capture plugin.</summary>
    /// <param name="stateDir">KyberDash state directory that holds the marketplace tree and receipt.</param>
    /// <param name="ifInstalled">When <see langword="true"/>, skip unless the harness registry holds the plugin.</param>
    /// <param name="preserve">When <see langword="true"/>, keep a foreign or edited tree and exit 0.</param>
    /// <param name="cancellationToken">Cancels Droid commands.</param>
    public async Task<(int ExitCode, string Output)> InstallAsync(
        string stateDir,
        bool ifInstalled,
        bool preserve,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateDir);

        string marketplaceRoot = Path.Combine(stateDir, "marketplaces", FactoryPluginBundle.MarketplaceName);
        string receiptPath = Path.Combine(stateDir, FactoryPluginBundle.ReceiptFileName);
        string stagingPath = Path.Combine(stateDir, FactoryPluginBundle.StagingReceiptFileName);

        if (!await droid.IsAvailableAsync(cancellationToken).ConfigureAwait(false))
        {
            return (1, "factory plugin: droid executable not found; install Factory Droid and retry.");
        }

        DroidCliResult pluginList = await droid.ListPluginsAsync(cancellationToken).ConfigureAwait(false);
        if (pluginList.ExitCode != 0)
        {
            return (1, Failure("could not read the Droid plugin registry", pluginList));
        }

        bool pluginInstalled = RegistryContains(pluginList.StandardOutput, FactoryPluginBundle.PluginIdentity);
        if (ifInstalled && !pluginInstalled)
        {
            return (0, $"factory plugin: skipped-not-installed {marketplaceRoot}");
        }

        TreeKind kind = Classify(marketplaceRoot, receiptPath, stagingPath);
        if (kind == TreeKind.Owned && files.FileExists(stagingPath))
            files.DeleteFile(stagingPath);

        if (TryRefuseProtectedTree(kind, preserve, marketplaceRoot, out (int ExitCode, string Output) refused))
            return refused;

        IReadOnlyDictionary<string, string> bundle = FactoryPluginBundle.CurrentFiles();
        bool treeCurrent = kind == TreeKind.Owned && TreeMatches(marketplaceRoot, bundle);
        DroidCliResult marketplaceList = await droid.ListMarketplacesAsync(cancellationToken).ConfigureAwait(false);
        if (marketplaceList.ExitCode != 0)
        {
            return (1, Failure("could not read the Droid marketplace registry", marketplaceList));
        }

        bool marketplaceRegistered = RegistryContains(marketplaceList.StandardOutput, FactoryPluginBundle.MarketplaceName);

        if (treeCurrent && pluginInstalled && marketplaceRegistered)
        {
            return (0, $"factory plugin: unchanged {marketplaceRoot}");
        }

        if (!treeCurrent
            && !TryEnsureOwnedTree(kind, preserve, marketplaceRoot, receiptPath, stagingPath, bundle, out (int ExitCode, string Output) writeFailure))
        {
            return writeFailure;
        }

        if (!marketplaceRegistered)
        {
            DroidCliResult added = await droid.AddMarketplaceAsync(marketplaceRoot, cancellationToken).ConfigureAwait(false);
            if (added.ExitCode != 0)
            {
                return (1, Failure("droid plugin marketplace add failed", added));
            }
        }

        if (!pluginInstalled)
        {
            DroidCliResult installed = await droid.InstallPluginAsync(cancellationToken).ConfigureAwait(false);
            if (installed.ExitCode != 0)
            {
                return (1, Failure("droid plugin install failed", installed));
            }

            return (0, $"factory plugin: wrote {marketplaceRoot}");
        }

        if (!treeCurrent || !marketplaceRegistered)
        {
            DroidCliResult updated = await droid.UpdatePluginAsync(cancellationToken).ConfigureAwait(false);
            if (updated.ExitCode != 0)
            {
                return (1, Failure("droid plugin update failed", updated));
            }

            return (0, $"factory plugin: upgraded {marketplaceRoot}");
        }

        return (0, $"factory plugin: wrote {marketplaceRoot}");
    }

    /// <summary>Returns <see langword="true"/> when the harness registry reports the plugin installed.</summary>
    /// <param name="cancellationToken">Cancels the registry read.</param>
    public async Task<bool> IsPluginInstalledAsync(CancellationToken cancellationToken = default)
    {
        if (!await droid.IsAvailableAsync(cancellationToken).ConfigureAwait(false))
            return false;

        DroidCliResult pluginList = await droid.ListPluginsAsync(cancellationToken).ConfigureAwait(false);
        return pluginList.ExitCode == 0
            && RegistryContains(pluginList.StandardOutput, FactoryPluginBundle.PluginIdentity);
    }

    private static bool TryRefuseProtectedTree(
        TreeKind kind,
        bool preserve,
        string marketplaceRoot,
        out (int ExitCode, string Output) result)
    {
        result = default;
        if (kind is not (TreeKind.Foreign or TreeKind.Edited or TreeKind.Unreadable))
            return false;

        string kindName = kind switch
        {
            TreeKind.Foreign => "foreign",
            TreeKind.Edited => "edited",
            _ => "unreadable",
        };
        result = preserve
            ? (0, $"factory plugin: kept-{kindName} {marketplaceRoot}")
            : (1, $"factory plugin: refused {kindName} tree {marketplaceRoot}; KyberDash will not overwrite it.");
        return true;
    }

    private bool TryEnsureOwnedTree(
        TreeKind kind,
        bool preserve,
        string marketplaceRoot,
        string receiptPath,
        string stagingPath,
        IReadOnlyDictionary<string, string> bundle,
        out (int ExitCode, string Output) failure)
    {
        failure = default;
        if (kind == TreeKind.Incomplete
            && !IncompleteFilesAreRecoverable(marketplaceRoot, stagingPath, bundle))
        {
            failure = preserve
                ? (0, $"factory plugin: kept-edited {marketplaceRoot}")
                : (1, $"factory plugin: refused edited tree {marketplaceRoot}; KyberDash will not overwrite it.");
            return false;
        }

        if (!TryWriteOwnedTree(marketplaceRoot, receiptPath, stagingPath, bundle, out string writeError))
        {
            failure = (1, writeError);
            return false;
        }

        return true;
    }

    private TreeKind Classify(string marketplaceRoot, string receiptPath, string stagingPath)
    {
        bool treeExists = files.DirectoryExists(marketplaceRoot)
            || FactoryPluginBundle.OwnedRelativePaths.Any(relative => files.FileExists(Combine(marketplaceRoot, relative)));
        bool stagingPresent = files.FileExists(stagingPath);
        if (!treeExists && !stagingPresent && !files.FileExists(receiptPath))
            return TreeKind.Absent;

        if (files.FileExists(receiptPath))
        {
            if (!files.TryReadAllText(receiptPath, out string receiptText))
                return TreeKind.Unreadable;

            Receipt? receipt = ParseReceipt(receiptText);
            if (receipt is null || receipt.Files is null || receipt.Files.Length == 0)
                return TreeKind.Foreign;

            if (!string.Equals(receipt.Marketplace, FactoryPluginBundle.MarketplaceName, StringComparison.Ordinal)
                || !string.Equals(receipt.Plugin, FactoryPluginBundle.PluginIdentity, StringComparison.Ordinal))
            {
                return TreeKind.Foreign;
            }

            foreach (ReceiptFile recorded in receipt.Files)
            {
                if (string.IsNullOrWhiteSpace(recorded.Path) || string.IsNullOrWhiteSpace(recorded.Sha256))
                    return TreeKind.Foreign;

                string path = Combine(marketplaceRoot, recorded.Path);
                if (!files.FileExists(path))
                    return TreeKind.Edited;
                if (!files.TryReadAllText(path, out string content))
                    return TreeKind.Unreadable;
                if (!string.Equals(Sha256Hex(content), recorded.Sha256, StringComparison.OrdinalIgnoreCase))
                    return TreeKind.Edited;
            }

            return TreeKind.Owned;
        }

        if (stagingPresent && IsKyberStagingReceipt(stagingPath))
            return TreeKind.Incomplete;

        return treeExists ? TreeKind.Foreign : TreeKind.Absent;
    }

    private bool IncompleteFilesAreRecoverable(
        string marketplaceRoot,
        string stagingPath,
        IReadOnlyDictionary<string, string> bundle)
    {
        if (!files.TryReadAllText(stagingPath, out string stagingText))
            return false;

        Receipt? staging = ParseReceipt(stagingText);
        if (staging is null)
            return false;

        Dictionary<string, string> prior = IndexHashes(staging.Prior);
        Dictionary<string, string> expected = IndexHashes(staging.Expected);
        if (expected.Count == 0)
        {
            foreach ((string relative, string content) in bundle)
                expected[relative] = Sha256Hex(content);
        }

        foreach (string relative in FactoryPluginBundle.OwnedRelativePaths)
        {
            string path = Combine(marketplaceRoot, relative);
            if (!files.FileExists(path))
                continue;
            if (!files.TryReadAllText(path, out string content))
                return false;

            string hash = Sha256Hex(content);
            bool matchesPrior = prior.TryGetValue(relative, out string? priorHash)
                && string.Equals(hash, priorHash, StringComparison.OrdinalIgnoreCase);
            bool matchesExpected = expected.TryGetValue(relative, out string? expectedHash)
                && string.Equals(hash, expectedHash, StringComparison.OrdinalIgnoreCase);
            if (!matchesPrior && !matchesExpected)
                return false;
        }

        return true;
    }

    private static Dictionary<string, string> IndexHashes(ReceiptFile[]? files)
    {
        Dictionary<string, string> index = new(StringComparer.Ordinal);
        if (files is null)
            return index;

        foreach (ReceiptFile file in files)
        {
            if (!string.IsNullOrWhiteSpace(file.Path) && !string.IsNullOrWhiteSpace(file.Sha256))
                index[file.Path] = file.Sha256;
        }

        return index;
    }

    private bool TreeMatches(string marketplaceRoot, IReadOnlyDictionary<string, string> bundle)
    {
        foreach ((string relative, string content) in bundle)
        {
            string path = Combine(marketplaceRoot, relative);
            if (!files.FileExists(path) || !files.TryReadAllText(path, out string actual))
                return false;
            if (!string.Equals(actual, content, StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    private bool TryWriteOwnedTree(
        string marketplaceRoot,
        string receiptPath,
        string stagingPath,
        IReadOnlyDictionary<string, string> bundle,
        out string error)
    {
        error = string.Empty;
        for (int attempt = 1; attempt <= WriteAttempts; attempt++)
        {
            try
            {
                WriteStagingReceipt(stagingPath, marketplaceRoot, bundle);
                WriteTree(marketplaceRoot, bundle);
                WriteReceipt(receiptPath, marketplaceRoot, bundle);
                files.DeleteFile(stagingPath);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                error = $"factory plugin: failed to write {marketplaceRoot}: {ex.Message}";
                if (attempt == WriteAttempts)
                    return false;
            }
        }

        return false;
    }

    private void WriteTree(string marketplaceRoot, IReadOnlyDictionary<string, string> bundle)
    {
        files.CreateDirectory(marketplaceRoot);
        foreach ((string relative, string content) in bundle)
            files.WriteAllText(Combine(marketplaceRoot, relative), content);
    }

    private void WriteStagingReceipt(
        string stagingPath,
        string marketplaceRoot,
        IReadOnlyDictionary<string, string> bundle)
    {
        ReceiptFile[] prior;
        ReceiptFile[] expected;
        if (files.FileExists(stagingPath)
            && files.TryReadAllText(stagingPath, out string existingText)
            && ParseReceipt(existingText) is { State: "writing" } existing
            && existing.Prior is not null
            && existing.Expected is { Length: > 0 })
        {
            prior = existing.Prior;
            expected = existing.Expected;
        }
        else
        {
            List<ReceiptFile> snapshot = [];
            foreach (string relative in FactoryPluginBundle.OwnedRelativePaths)
            {
                string path = Combine(marketplaceRoot, relative);
                if (files.FileExists(path) && files.TryReadAllText(path, out string content))
                    snapshot.Add(new ReceiptFile(relative, Sha256Hex(content)));
            }

            prior = [.. snapshot];
            expected = [.. bundle.Select(pair => new ReceiptFile(pair.Key, Sha256Hex(pair.Value)))];
        }

        Receipt receipt = new(
            1,
            FactoryPluginBundle.MarketplaceName,
            FactoryPluginBundle.PluginIdentity,
            marketplaceRoot,
            [],
            "writing",
            prior,
            expected);
        files.WriteAllText(stagingPath, JsonSerializer.Serialize(receipt, ReceiptJson) + "\n");
    }

    private void WriteReceipt(string receiptPath, string marketplaceRoot, IReadOnlyDictionary<string, string> bundle)
    {
        Receipt receipt = new(
            1,
            FactoryPluginBundle.MarketplaceName,
            FactoryPluginBundle.PluginIdentity,
            marketplaceRoot,
            [.. bundle.Select(pair => new ReceiptFile(pair.Key, Sha256Hex(pair.Value)))],
            "ready");
        files.WriteAllText(receiptPath, JsonSerializer.Serialize(receipt, ReceiptJson) + "\n");
    }

    private bool IsKyberStagingReceipt(string stagingPath)
    {
        if (!files.TryReadAllText(stagingPath, out string text))
            return false;

        Receipt? receipt = ParseReceipt(text);
        return receipt is not null
            && string.Equals(receipt.State, "writing", StringComparison.Ordinal)
            && string.Equals(receipt.Marketplace, FactoryPluginBundle.MarketplaceName, StringComparison.Ordinal)
            && string.Equals(receipt.Plugin, FactoryPluginBundle.PluginIdentity, StringComparison.Ordinal);
    }

    private static Receipt? ParseReceipt(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<Receipt>(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool RegistryContains(string output, string token) =>
        output.Contains(token, StringComparison.Ordinal);

    private static string Combine(string root, string relative) =>
        Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));

    private static string Sha256Hex(string content) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    private static string Failure(string prefix, DroidCliResult result)
    {
        string detail = string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError;
        if (result.ExitCode == 124)
        {
            return string.IsNullOrWhiteSpace(detail)
                ? $"factory plugin: {prefix}: droid command timed out"
                : $"factory plugin: {prefix}: droid command timed out: {detail.Trim()}";
        }

        return string.IsNullOrWhiteSpace(detail)
            ? $"factory plugin: {prefix} (exit {result.ExitCode})"
            : $"factory plugin: {prefix}: {detail.Trim()}";
    }

    private enum TreeKind
    {
        Absent,
        Owned,
        Incomplete,
        Foreign,
        Edited,
        Unreadable,
    }

    private sealed record Receipt(
        int Version,
        string Marketplace,
        string Plugin,
        string Root,
        ReceiptFile[]? Files,
        string? State = null,
        ReceiptFile[]? Prior = null,
        ReceiptFile[]? Expected = null);

    private sealed record ReceiptFile(string Path, string Sha256);
}
