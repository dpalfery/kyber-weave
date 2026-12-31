using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.FileSystem;
using KyberWeave.Core.Squad.Deployment;
using YamlDotNet.Core;

namespace KyberWeave.Application.Arbiter;

/// <summary>
/// Default arbiter uninstaller: deletes the renderers' arbiter-exclusive files and scrubs their
/// owned hook blocks beneath one deployment root. Shared files are never deleted, only scrubbed;
/// agent frontmatter, MCP grants, and every non-arbiter entry are kept. A hook file that loses an entry is rewritten
/// as JSON, so its layout may change.
/// </summary>
/// <remarks>
/// A receipt-owned hook that also inserts the task prompt is kept, because insertion is Squad's and not an Arbiter
/// action: it loses only its Arbiter-only entries. A project with no configuration keeps none, since its hook cannot insert. The target is listed in the scope's
/// <c>arbiter.disabled-targets</c>, so the kept hook inserts and evaluates nothing.
/// </remarks>
public sealed class ArbiterUninstaller : IArbiterUninstaller
{
    private static readonly IReadOnlyDictionary<SquadTarget, string[]> OwnedFiles =
        new Dictionary<SquadTarget, string[]>
        {
            [SquadTarget.Kilo] = [".kilo/plugin/kyber-arbiter.ts"],
            [SquadTarget.OpenCode] = [".opencode/plugins/kyber-arbiter.ts"],
            [SquadTarget.Pi] = [".pi/extensions/kyber-arbiter.ts"],
            [SquadTarget.Copilot] = [".github/hooks/kyber-arbiter.json"],
            [SquadTarget.CommandCode] = [".commandcode/mods/kyber-arbiter.ts"],
        };

    // The same files as they are recorded at global scope: relative to the harness's global
    // root, with the harness directory prefix dropped (see ArbiterGlobalHookPaths).
    private static readonly IReadOnlyDictionary<SquadTarget, string[]> GlobalOwnedFiles =
        new Dictionary<SquadTarget, string[]>
        {
            [SquadTarget.Kilo] = ["plugin/kyber-arbiter.ts"],
            [SquadTarget.OpenCode] = ["plugins/kyber-arbiter.ts"],
            [SquadTarget.Pi] = ["extensions/kyber-arbiter.ts"],
            [SquadTarget.Copilot] = ["hooks/kyber-arbiter.json"],
            [SquadTarget.CommandCode] = ["mods/kyber-arbiter.ts"],
        };

    private const string ArbiterShimFileName = "kyber-arbiter.ts";


    private const string ArbiterHookFileName = "kyber-arbiter.json";

    /// <summary>The folder, relative to the home, that holds the Arbiter's global model-targets files.</summary>
    private const string GlobalArbiterFolder = UserStatePaths.DirectoryName + "/arbiter";

    private static readonly IReadOnlyDictionary<SquadTarget, SquadHookBlockFormat> OwnedBlocks =
        new Dictionary<SquadTarget, SquadHookBlockFormat>
        {
            [SquadTarget.Claude] = SquadHookBlockFormat.Claude,
            [SquadTarget.Cursor] = SquadHookBlockFormat.Cursor,
            [SquadTarget.Codex] = SquadHookBlockFormat.Codex,
            [SquadTarget.Factory] = SquadHookBlockFormat.Factory,
            [SquadTarget.Devin] = SquadHookBlockFormat.Devin,
            [SquadTarget.Antigravity] = SquadHookBlockFormat.Antigravity,
        };

    private readonly ISquadStateStore _stateStore;
    private readonly ISquadGlobalRootResolver _globalRoots;
    private readonly IWritableFileSystem _files;
    private readonly IUserHostConfigStore _userConfig;
    private readonly IProcessEnvironment _environment;
    private readonly IPathResolver _paths;

    /// <summary>Creates the uninstaller over the registered Squad state, global roots, user config and file system.</summary>
    /// <param name="stateStore">Reads and writes the deployment receipts.</param>
    /// <param name="globalRoots">Resolves each harness's global root.</param>
    /// <param name="files">Probes, reads, writes and deletes the owned files.</param>
    /// <param name="userConfig">Reads the global targets the user config lists.</param>
    /// <param name="environment">Supplies the home directory.</param>
    /// <param name="paths">Turns the caller's root into a full path.</param>
    public ArbiterUninstaller(
        ISquadStateStore stateStore,
        ISquadGlobalRootResolver globalRoots,
        IWritableFileSystem files,
        IUserHostConfigStore userConfig,
        IProcessEnvironment environment,
        IPathResolver paths)
    {
        ArgumentNullException.ThrowIfNull(stateStore);
        ArgumentNullException.ThrowIfNull(globalRoots);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(userConfig);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(paths);
        _stateStore = stateStore;
        _globalRoots = globalRoots;
        _files = files;
        _userConfig = userConfig;
        _environment = environment;
        _paths = paths;
    }

    /// <inheritdoc />
    public void Uninstall(string root, SquadDeploymentScope scope, string target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        string fullRoot = _paths.GetFullPath(root, _environment.CurrentDirectory);
        if (!SquadTargetCatalog.TryResolve(target, out SquadTarget parsed))
            throw new ArgumentException($"Unknown target '{target}'.", nameof(target));

        string targetToken = SquadTargetCatalog.GetToken(parsed);

        if (scope == SquadDeploymentScope.Global)
        {
            UninstallGlobal(fullRoot, parsed, targetToken);
            return;
        }

        UninstallProject(fullRoot, parsed, targetToken);
    }

    private void UninstallGlobal(string root, SquadTarget target, string targetToken)
    {
        SquadReceipt? receipt = _stateStore.ReadReceipt(root, SquadDeploymentScope.Global);

        // Off before anything is deleted: a kept hook must never be left evaluating. The user config is created when
        // there is none, so a later install cannot turn the kept hook back on.
        ArbiterDisabledTargets.Set(
            _files, UserHostConfigPath.Of(root), targetToken, disabled: true, createIfMissing: true);

        if (receipt is not null)
        {
            List<StrippedHook> stripped = RemoveGlobalFiles(root, target, targetToken, receipt);
            Dictionary<SquadOwnedFile, string> rewritten = [];
            foreach (StrippedHook hook in stripped)
                rewritten[hook.File] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(hook.Content)));

            List<SquadOwnedBlock> keptBlocks = [];
            List<(string Path, string Content)> trimmed = [];
            foreach (SquadOwnedBlock block in receipt.Blocks)
            {
                if (!string.Equals(block.Target, targetToken, StringComparison.Ordinal))
                    continue;

                string path = ResolveGlobalBlockPath(root, target, block.RelativePath);
                if (!_files.FileExists(path))
                    continue;

                if (!KeepsBlock(target, SquadDeploymentScope.Global))
                {
                    RemoveHookBlocks(SquadHookBlockFormat.Claude, path);
                    continue;
                }

                (SquadOwnedBlock kept, string? content) = WithoutGuards(target, path, block);
                keptBlocks.Add(kept);
                if (content is not null)
                    trimmed.Add((path, content));
            }

            List<SquadOwnedFile> remainingFiles = receipt.Files
                .Where(file => !string.Equals(file.Target, targetToken, StringComparison.Ordinal)
                    || !IsArbiterOwnedFile(target, file.RelativePath)
                    || KeepsFile(target, SquadDeploymentScope.Global, file.RelativePath))
                .Select(file => rewritten.TryGetValue(file, out string? sha256) ? file with { Sha256 = sha256 } : file)
                .ToList();
            List<SquadOwnedBlock> remainingBlocks =
            [
                .. receipt.Blocks.Where(block => !string.Equals(block.Target, targetToken, StringComparison.Ordinal)),
                .. keptBlocks,
            ];

            string receiptPath = _stateStore.ResolveReceiptPath(root, SquadDeploymentScope.Global);
            if (remainingFiles.Count == 0 && remainingBlocks.Count == 0 && receipt.HomeFiles.Count == 0)
            {
                if (_files.FileExists(receiptPath))
                    _files.DeleteFile(receiptPath);
            }
            else
            {
                SquadReceipt updated = new(
                    RewrittenSchema(receipt.Scope, remainingBlocks),
                    receipt.Scope,
                    receipt.TargetRoot,
                    receipt.InstalledAtUtc,
                    receipt.Degradations,
                    remainingFiles)
                {
                    Layout = receipt.Layout,
                    Blocks = remainingBlocks,
                    HomeFiles = receipt.HomeFiles
                };
                _files.WriteAllText(receiptPath, _stateStore.SerializeReceipt(updated));
            }

            // Last, so a run that fails before this leaves the guard in the file and the next one finishes the job.
            foreach (StrippedHook hook in stripped)
                _files.WriteAllTextAtomic(hook.Path, hook.Content);
            foreach ((string path, string content) in trimmed)
                _files.WriteAllTextAtomic(path, content);

            return;
        }

        UninstallUnreceiptedGlobal(root, target);
    }

    private sealed record StrippedHook(SquadOwnedFile File, string Path, string Content);

    // Deletes the target's Arbiter files. A kept one that loses its worker guard is not written here: its new text is
    // answered, so the receipt can record it first.
    private List<StrippedHook> RemoveGlobalFiles(
        string root, SquadTarget target, string targetToken, SquadReceipt receipt)
    {
        List<StrippedHook> stripped = [];
        foreach (SquadOwnedFile file in receipt.Files)
        {
            if (!string.Equals(file.Target, targetToken, StringComparison.Ordinal)
                || !IsArbiterOwnedFile(target, file.RelativePath))
                continue;

            string path = ResolveGlobalFilePath(root, target, file.RelativePath);
            if (!_files.FileExists(path))
                continue;

            if (!KeepsFile(target, SquadDeploymentScope.Global, file.RelativePath))
                _files.DeleteFile(path);
            else if (path.EndsWith(".json", StringComparison.Ordinal) && WithoutWorkerGuard(path) is { } content)
                stripped.Add(new StrippedHook(file, path, content));
        }

        return stripped;
    }

    private void UninstallUnreceiptedGlobal(string root, SquadTarget target)
    {
        if (target == SquadTarget.Claude)
        {
            string settingsPath = ResolveGlobalBlockPath(root, SquadTarget.Claude, "settings.json");
            if (_files.FileExists(settingsPath))
                RemoveHookBlocks(SquadHookBlockFormat.Claude, settingsPath);
            return;
        }

        if (OwnedBlocks.TryGetValue(target, out SquadHookBlockFormat format))
        {
            string blockPath = ResolveGlobalBlockPath(root, target, SquadHookJsonBlock.RelativePath(format));
            if (_files.FileExists(blockPath))
                RemoveHookBlocks(format, blockPath);
            return;
        }

        if (target == SquadTarget.Copilot)
        {
            foreach (string rel in GlobalOwnedFiles[target])
            {
                string hookPath = ResolveGlobalFilePath(root, target, rel);
                if (_files.FileExists(hookPath) && WithoutWorkerGuard(hookPath) is { } content)
                    _files.WriteAllTextAtomic(hookPath, content);
            }

            return;
        }

        if (OwnedFiles.TryGetValue(target, out string[]? files))
        {
            foreach (string rel in files)
            {
                string filePath = ResolveGlobalFilePath(root, target, rel);
                if (_files.FileExists(filePath))
                    _files.DeleteFile(filePath);
            }
        }
    }

    private void UninstallProject(string root, SquadTarget target, string targetToken)
    {
        SquadReceipt? receipt = _stateStore.ReadReceipt(root, SquadDeploymentScope.Project);

        // A project hook cannot insert without a project configuration, so without one there is nothing to keep, and
        // none is written: `docs init` would then treat the repository as already set up.
        string configPath = ArbiterDisabledTargets.ProjectConfigPath(_files, root);
        bool configured = _files.FileExists(configPath);

        // Off before anything is deleted: a kept hook must never be left evaluating.
        ArbiterDisabledTargets.Set(_files, configPath, targetToken, disabled: true);
        RemoveOwnedFiles(root, target, receipt, configured);
        List<(string Path, string Content)> trimmed = [];
        IReadOnlyDictionary<SquadOwnedBlock, SquadOwnedBlock> keptBlocks =
            RemoveOwnedBlocks(root, target, receipt, configured, trimmed);

        if (receipt is not null)
        {
            List<SquadOwnedFile> remainingFiles = receipt.Files
                .Where(file => !string.Equals(file.Target, targetToken, StringComparison.Ordinal)
                    || !IsArbiterOwnedFile(target, file.RelativePath)
                    || (configured && KeepsFile(target, SquadDeploymentScope.Project, file.RelativePath)))
                .ToList();
            List<SquadOwnedBlock> remainingBlocks = receipt.Blocks
                .Where(block => !string.Equals(block.Target, targetToken, StringComparison.Ordinal)
                    || (configured && KeepsBlock(target, SquadDeploymentScope.Project)))
                .Select(block => keptBlocks.GetValueOrDefault(block, block))
                .ToList();

            string receiptPath = _stateStore.ResolveReceiptPath(root, SquadDeploymentScope.Project);
            if (remainingFiles.Count == 0 && remainingBlocks.Count == 0)
            {
                if (_files.FileExists(receiptPath))
                    _files.DeleteFile(receiptPath);
            }
            else
            {
                SquadReceipt updated = new(
                    RewrittenSchema(receipt.Scope, remainingBlocks),
                    receipt.Scope,
                    receipt.TargetRoot,
                    receipt.InstalledAtUtc,
                    receipt.Degradations,
                    remainingFiles)
                {
                    Layout = receipt.Layout,
                    Blocks = remainingBlocks,
                    HomeFiles = receipt.HomeFiles
                };
                _files.WriteAllText(receiptPath, _stateStore.SerializeReceipt(updated));
            }
        }

        // Last, as at global scope: a run that fails before this leaves the guard in the file and the next one finishes.
        foreach ((string path, string content) in trimmed)
            _files.WriteAllTextAtomic(path, content);
    }

    private string ResolveGlobalFilePath(string root, SquadTarget target, string relativePath)
    {
        string targetRoot;
        try
        {
            targetRoot = _globalRoots.ResolveGlobalRoot(target);
        }
        catch (ArgumentException)
        {
            targetRoot = root;
        }

        string token = SquadTargetCatalog.GetToken(target);
        string normalizedRel = relativePath.StartsWith("." + token + "/", StringComparison.OrdinalIgnoreCase)
            ? relativePath[(token.Length + 2)..]
            : relativePath;

        string candidate1 = Path.Combine(targetRoot, normalizedRel);
        if (_files.FileExists(candidate1))
            return candidate1;

        string candidate2 = Path.Combine(root, relativePath);
        if (_files.FileExists(candidate2))
            return candidate2;

        return candidate1;
    }

    private string ResolveGlobalBlockPath(string root, SquadTarget target, string relativePath)
    {
        string targetRoot;
        try
        {
            targetRoot = _globalRoots.ResolveGlobalRoot(target);
        }
        catch (ArgumentException)
        {
            targetRoot = root;
        }

        string candidate1 = Path.Combine(targetRoot, relativePath);
        if (_files.FileExists(candidate1))
            return candidate1;

        string candidate2 = Path.Combine(root, relativePath);
        if (_files.FileExists(candidate2))
            return candidate2;

        string token = SquadTargetCatalog.GetToken(target);
        if (relativePath.StartsWith("." + token + "/", StringComparison.OrdinalIgnoreCase))
        {
            string trimmedRel = relativePath[(token.Length + 2)..];
            string candidate3 = Path.Combine(targetRoot, trimmedRel);
            if (_files.FileExists(candidate3))
                return candidate3;
        }

        return candidate1;
    }

    /// <summary>
    /// Whether any arbiter-owned artifact for <paramref name="target"/> exists beneath
    /// <paramref name="root"/>: a receipt-owned file on disk, or a shared hook file still carrying
    /// a receipt-owned block entry. An unparsable hook file counts as present so it fails honestly
    /// in <see cref="Uninstall"/> instead of reading as "nothing to uninstall". An unreadable
    /// receipt propagates for the same reason rather than reading as absent.
    /// </summary>
    /// <inheritdoc cref="IArbiterUninstaller.HasDeployment" />
    public bool HasDeployment(string root, SquadTarget target, SquadDeploymentScope scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        string full = _paths.GetFullPath(root, _environment.CurrentDirectory);
        string token = SquadTargetCatalog.GetToken(target);

        return scope == SquadDeploymentScope.Global
            ? HasGlobalDeployment(full, target, token)
            : HasProjectDeployment(full, target, token);
    }

    private bool HasGlobalDeployment(string full, SquadTarget target, string token)
    {
        SquadReceipt? globalReceipt = _stateStore.ReadReceipt(full, SquadDeploymentScope.Global);
        if (globalReceipt is not null)
        {
            bool off = IsOff(UserHostConfigPath.Of(full), token);
            return globalReceipt.Blocks.Any(block =>
                       string.Equals(block.Target, token, StringComparison.Ordinal)
                       && !(off
                            && KeepsBlock(target, SquadDeploymentScope.Global)
                            && !BlockHoldsGuards(target, ResolveGlobalBlockPath(full, target, block.RelativePath))))
                   || globalReceipt.Files.Any(file =>
                       string.Equals(file.Target, token, StringComparison.Ordinal)
                       && IsArbiterOwnedFile(target, file.RelativePath)
                       && !(off
                            && KeepsFile(target, SquadDeploymentScope.Global, file.RelativePath)
                            && !RunsWorkerGuard(ResolveGlobalFilePath(full, target, file.RelativePath))));
        }

        if (target == SquadTarget.Claude)
        {
            string claudeRoot;
            try
            {
                claudeRoot = _globalRoots.ResolveGlobalRoot(SquadTarget.Claude);
            }
            catch (ArgumentException)
            {
                claudeRoot = Path.Combine(full, ".claude");
            }

            string settingsPath = Path.Combine(claudeRoot, "settings.json");
            if (!_files.FileExists(settingsPath))
                return false;

            try
            {
                string before = _files.ReadAllText(settingsPath);
                return !string.Equals(
                    SquadHookJsonBlock.NormalizeContent(before),
                    SquadHookJsonBlock.RemoveContent(SquadHookBlockFormat.Claude, before),
                    StringComparison.Ordinal);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
            {
                return true;
            }
        }

        if (OwnedBlocks.TryGetValue(target, out SquadHookBlockFormat format))
        {
            string targetRoot;
            try
            {
                targetRoot = _globalRoots.ResolveGlobalRoot(target);
            }
            catch (ArgumentException)
            {
                targetRoot = full;
            }

            string relativePath = SquadHookJsonBlock.RelativePath(format);
            string candidate1 = Path.Combine(targetRoot, relativePath);
            string candidate2 = Path.Combine(full, relativePath);
            string path = _files.FileExists(candidate1) ? candidate1 : candidate2;
            if (!_files.FileExists(path) && relativePath.StartsWith("." + token + "/", StringComparison.OrdinalIgnoreCase))
            {
                string candidate3 = Path.Combine(targetRoot, relativePath[(token.Length + 2)..]);
                if (_files.FileExists(candidate3))
                    path = candidate3;
            }

            if (!_files.FileExists(path))
                return false;

            try
            {
                string before = _files.ReadAllText(path);
                return !string.Equals(
                    SquadHookJsonBlock.NormalizeContent(before),
                    SquadHookJsonBlock.RemoveContent(format, before),
                    StringComparison.Ordinal);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
            {
                return true;
            }
        }

        if (target == SquadTarget.Copilot)
        {
            bool on = !IsOff(UserHostConfigPath.Of(full), token);
            return GlobalOwnedFiles[target]
                .Select(relative => ResolveGlobalFilePath(full, target, relative))
                .Any(path => _files.FileExists(path) && (on || RunsWorkerGuard(path)));
        }

        // The same resolution the unreceipted uninstall deletes through, so what is probed is what is removed.
        return OwnedFiles.TryGetValue(target, out string[]? globalFiles)
               && globalFiles.Any(relative => _files.FileExists(ResolveGlobalFilePath(full, target, relative)));
    }

    private bool HasProjectDeployment(string full, SquadTarget target, string token)
    {
        SquadReceipt? receipt = _stateStore.ReadReceipt(full, SquadDeploymentScope.Project);

        string configPath = ArbiterDisabledTargets.ProjectConfigPath(_files, full);
        bool uninstalled = IsUninstalled(configPath, token);
        bool configured = _files.FileExists(configPath);

        // An uninstall that failed while rewriting the receipt has already removed what the receipt still lists, so
        // the disk no longer shows it. Without this, running it again would report nothing to uninstall.
        if (receipt is not null
            && (uninstalled || !configured)
            && (ReceiptOwnsRemovable(receipt, target, token, configured)
                || (configured
                    && KeepsBlock(target, SquadDeploymentScope.Project)
                    && BlockHoldsGuards(
                        target, Path.Combine(full, SquadHookJsonBlock.RelativePath(OwnedBlocks[target]))))))
        {
            return true;
        }

        // Claude's hooks sit in agent frontmatter, which names no file of the Arbiter's own.
        if (target == SquadTarget.Claude
            && !uninstalled
            && receipt is not null
            && receipt.Files.Any(file => string.Equals(file.Target, token, StringComparison.Ordinal))
            && EnablesArbiter(configPath))
        {
            return true;
        }

        if (OwnedFiles.TryGetValue(target, out string[]? files)
            && files.Any(relative =>
                _files.FileExists(Path.Combine(full, relative))
                && (receipt is null
                    || (ReceiptOwnsFile(receipt, token, relative)
                        && !(uninstalled && KeepsFile(target, SquadDeploymentScope.Project, relative))))))
        {
            return true;
        }

        return HasRemovableProjectBlock(full, target, token, receipt, uninstalled);
    }

    // Whether a project uninstall would change the target's hook block file.
    private bool HasRemovableProjectBlock(
        string full, SquadTarget target, string token, SquadReceipt? receipt, bool uninstalled)
    {
        if (!OwnedBlocks.TryGetValue(target, out SquadHookBlockFormat projFormat))
            return false;

        string projRelativePath = SquadHookJsonBlock.RelativePath(projFormat);
        if (receipt is not null
            && (!ReceiptOwnsBlock(receipt, token, projRelativePath)
                || (uninstalled
                    && KeepsBlock(target, SquadDeploymentScope.Project)
                    && !BlockHoldsGuards(target, Path.Combine(full, projRelativePath)))))
        {
            return false;
        }

        string projPath = Path.Combine(full, projRelativePath);
        if (!_files.FileExists(projPath))
            return false;

        try
        {
            string before = _files.ReadAllText(projPath);
            return !string.Equals(
                SquadHookJsonBlock.NormalizeContent(before),
                SquadHookJsonBlock.RemoveContent(projFormat, before),
                StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or System.Text.Json.JsonException or InvalidOperationException)
        {
            return true;
        }
    }

    // The hooks Squad writes with the Arbiter off, because they also insert the task prompt: every hook file, plugin
    // and hook block. Claude's project hooks sit in agent files, so it has no project block to keep.
    internal static bool KeepsFile(SquadTarget target, SquadDeploymentScope scope, string relativePath)
    {
        string normalized = relativePath.Replace('\\', '/');
        if (scope == SquadDeploymentScope.Global)
        {
            return GlobalOwnedFiles.TryGetValue(target, out string[]? globalPaths)
                   && globalPaths.Any(path => normalized.EndsWith(path, StringComparison.Ordinal));
        }

        return OwnedFiles.TryGetValue(target, out string[]? paths)
               && paths.Contains(normalized, StringComparer.Ordinal);
    }

    internal static bool KeepsBlock(SquadTarget target, SquadDeploymentScope scope) =>
        OwnedBlocks.ContainsKey(target) && (scope == SquadDeploymentScope.Global || target != SquadTarget.Claude);

    // A kept block with its guard entries cut, the ownership record to match, and the file's new text, which is null
    // when it had none.
    private (SquadOwnedBlock Block, string? Content) WithoutGuards(SquadTarget target, string path, SquadOwnedBlock block)
    {
        List<(string Container, string Sha256)> removed = [];
        string content;
        try
        {
            string existing = _files.ReadAllText(path);
            content = SquadHookJsonBlock.RemoveArbiterOnlyContent(OwnedBlocks[target], existing, removed);
            if (string.Equals(existing, content, StringComparison.Ordinal))
                return (block, null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new InvalidOperationException($"Arbiter hook removal failed: '{path}' does not parse as a hook file.", ex);
        }

        return (WithoutRecords(block, removed), content);
    }

    // A record names its entry by location, "/hooks/PostToolUse/0". Two containers can hold the same entry, so a removal
    // drops one record of its own container, never every record with its digest.
    internal static SquadOwnedBlock WithoutRecords(
        SquadOwnedBlock block, IReadOnlyList<(string Container, string Sha256)> removed)
    {
        List<SquadOwnedBlockEntry> kept = [.. block.Entries];
        foreach ((string container, string sha256) in removed)
        {
            int index = kept.FindIndex(entry =>
                string.Equals(entry.Sha256, sha256, StringComparison.Ordinal)
                && entry.Container.Split('/').SkipLast(1).LastOrDefault() == container);
            if (index >= 0)
                kept.RemoveAt(index);
        }

        return block with { Entries = kept };
    }

    // Whether uninstall would still cut a guard entry from a kept block. An unreadable file is not proof it would not.
    private bool BlockHoldsGuards(SquadTarget target, string path)
    {
        if (!OwnedBlocks.TryGetValue(target, out SquadHookBlockFormat format) || !_files.FileExists(path))
            return false;

        try
        {
            string existing = _files.ReadAllText(path);
            return !string.Equals(
                existing, SquadHookJsonBlock.RemoveArbiterOnlyContent(format, existing), StringComparison.Ordinal);
        }
        catch (Exception ex) when (FileFailure.Is(ex) || ex is JsonException or InvalidOperationException)
        {
            return true;
        }
    }

    private bool IsUninstalled(string configPath, string targetToken) =>
        ArbiterDisabledTargets.Contains(ArbiterDisabledTargets.Read(_files, configPath), targetToken);

    // At user level a kept hook is the Arbiter's only while the Arbiter is on for the target; otherwise it only inserts
    // the prompt. The project probe does not ask this: the doctor reads it to find a broken prompt hook.
    private bool IsOff(string configPath, string targetToken) =>
        IsUninstalled(configPath, targetToken) || !EnablesArbiter(configPath);

    // Whether uninstall would still strip a worker guard. An unreadable file is not proof it has none.
    private bool RunsWorkerGuard(string path)
    {
        if (!path.EndsWith(".json", StringComparison.Ordinal) || !_files.FileExists(path))
            return false;

        try
        {
            string existing = _files.ReadAllText(path);
            return !string.Equals(existing, ArbiterPromptHooks.WithoutCopilotWorkerGuard(existing), StringComparison.Ordinal);
        }
        catch (Exception ex) when (FileFailure.Is(ex) || ex is JsonException)
        {
            return true;
        }
    }

    // A config that cannot be read is not proof the Arbiter is off.
    private bool EnablesArbiter(string configPath)
    {
        try
        {
            return _files.FileExists(configPath)
                   && KyberWeaveYamlParser.Parse(_files.ReadAllText(configPath)).Arbiter?.Enabled == true;
        }
        catch (Exception ex) when (FileFailure.Is(ex) || ex is YamlException or InvalidOperationException)
        {
            return true;
        }
    }

    // Returns the new text, or null when the file carried no worker guard.
    // The hook file's text without the worker guard, or null when it carries none.
    private string? WithoutWorkerGuard(string path)
    {
        string existing = _files.ReadAllText(path);
        string content;
        try
        {
            content = ArbiterPromptHooks.WithoutCopilotWorkerGuard(existing);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Arbiter hook removal failed: '{path}' does not parse as JSON.", ex);
        }

        return string.Equals(existing, content, StringComparison.Ordinal) ? null : content;
    }

    private static bool ReceiptOwnsFile(SquadReceipt receipt, string targetToken, string relativePath)
    {
        return receipt.Files.Any(file =>
            string.Equals(file.RelativePath, relativePath, StringComparison.Ordinal)
            && string.Equals(file.Target, targetToken, StringComparison.Ordinal));
    }

    // Whether the receipt lists anything a project uninstall would take out of it.
    private static bool ReceiptOwnsRemovable(SquadReceipt receipt, SquadTarget target, string token, bool configured) =>
        receipt.Files.Any(file =>
            string.Equals(file.Target, token, StringComparison.Ordinal)
            && IsArbiterOwnedFile(target, file.RelativePath)
            && !(configured && KeepsFile(target, SquadDeploymentScope.Project, file.RelativePath)))
        || (!(configured && KeepsBlock(target, SquadDeploymentScope.Project))
            && receipt.Blocks.Any(block => string.Equals(block.Target, token, StringComparison.Ordinal)));

    private static bool ReceiptOwnsBlock(SquadReceipt receipt, string targetToken, string relativePath)
    {
        return receipt.Blocks.Any(block =>
            string.Equals(block.RelativePath, relativePath, StringComparison.Ordinal)
            && string.Equals(block.Target, targetToken, StringComparison.Ordinal));
    }

    private void RemoveOwnedFiles(string root, SquadTarget target, SquadReceipt? receipt, bool configured)
    {
        if (receipt is not null)
        {
            string token = SquadTargetCatalog.GetToken(target);
            foreach (SquadOwnedFile file in receipt.Files)
            {
                if (!string.Equals(file.Target, token, StringComparison.Ordinal)
                    || !IsArbiterOwnedFile(target, file.RelativePath)
                    || (configured && KeepsFile(target, SquadDeploymentScope.Project, file.RelativePath)))
                    continue;

                string path = Path.Combine(root, file.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                if (_files.FileExists(path))
                    _files.DeleteFile(path);
            }

            return;
        }

        if (!OwnedFiles.TryGetValue(target, out string[]? files))
            return;

        foreach (string relative in files)
        {
            string path = Path.Combine(root, relative);
            if (_files.FileExists(path))
                _files.DeleteFile(path);
        }
    }

    /// <summary>
    /// The schema a rewritten receipt is validated under: v3 only while it still owns a hook block. Once the last
    /// block is gone it is a Squad receipt again, v2 at global scope and v1 at project scope, which is what the state
    /// store writes for a receipt without blocks.
    /// </summary>
    private static string RewrittenSchema(SquadDeploymentScope scope, IReadOnlyCollection<SquadOwnedBlock> blocks) =>
        blocks.Count > 0
            ? SquadStateSchemas.ReceiptSchemaV3
            : scope == SquadDeploymentScope.Global
                ? SquadStateSchemas.ReceiptSchemaV2
                : SquadStateSchemas.ReceiptSchemaV1;

    /// <summary>
    /// Whether a receipt entry with <paramref name="relativePath"/> names the Arbiter's own
    /// plugin or hook file for <paramref name="target"/>, at project or global scope. Squad's
    /// agents, skills and reference files never match, so an uninstall leaves them alone.
    /// </summary>
    private static bool IsArbiterOwnedFile(SquadTarget target, string relativePath)
    {
        string normalized = relativePath.Replace('\\', '/');

        // The Arbiter's model-targets file for this harness, at either scope.
        string token = SquadTargetCatalog.GetToken(target);
        if (string.Equals(normalized, ArbiterStateDirectory.GlobalRelativeModelTargetsPath(token), StringComparison.Ordinal)
            || string.Equals(normalized, ArbiterStateDirectory.ProjectRelativeModelTargetsPath(token), StringComparison.Ordinal))
        {
            return true;
        }

        if (OwnedFiles.TryGetValue(target, out string[]? projectPaths)
            && projectPaths.Any(path => string.Equals(path, normalized, StringComparison.Ordinal)))
        {
            return true;
        }

        if (!GlobalOwnedFiles.TryGetValue(target, out string[]? globalPaths))
            return false;

        string prefix = "." + SquadTargetCatalog.GetToken(target) + "/";
        string stripped = normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? normalized[prefix.Length..]
            : normalized;
        return globalPaths.Any(path => string.Equals(path, stripped, StringComparison.Ordinal));
    }

    /// <summary>
    /// Whether a receipt path names an Arbiter plugin or hook file of any harness. Used where the
    /// question is "did another target leave Arbiter artifacts behind", not "is this file this
    /// target's to delete", so a receipt that lists only Squad agents and skills reads as no
    /// Arbiter deployment.
    /// </summary>
    private static bool IsArbiterArtifactPath(string relativePath)
    {
        string normalized = relativePath.Replace('\\', '/');
        int slash = normalized.LastIndexOf('/');
        string name = slash < 0 ? normalized : normalized[(slash + 1)..];
        string folder = slash < 0 ? string.Empty : normalized[..slash];
        bool modelTargets = name.StartsWith("model-targets.", StringComparison.Ordinal)
            && name.EndsWith(".json", StringComparison.Ordinal)
            && (folder == ArbiterStateDirectory.ProjectRelativeDirectory
                || folder == GlobalArbiterFolder);
        return modelTargets
            || string.Equals(name, ArbiterShimFileName, StringComparison.Ordinal)
            || string.Equals(name, ArbiterHookFileName, StringComparison.Ordinal);
    }

    // A target that was uninstalled keeps only the hooks that insert the prompt, which need no key.
    private bool HasArbiterArtifacts(SquadReceipt receipt, string? excludeTargetToken, string configPath)
    {
        IReadOnlyList<string> uninstalled = ArbiterDisabledTargets.Read(_files, configPath);
        bool Counts(string target) =>
            !string.Equals(target, excludeTargetToken, StringComparison.Ordinal)
            && !ArbiterDisabledTargets.Contains(uninstalled, target);

        return receipt.Blocks.Any(block => Counts(block.Target))
               || receipt.Files.Any(file => IsArbiterArtifactPath(file.RelativePath) && Counts(file.Target));
    }

    // Deletes the target's hook block, or cuts the guard entries from one that stays. Answers the ownership records
    // that changed.
    private Dictionary<SquadOwnedBlock, SquadOwnedBlock> RemoveOwnedBlocks(
        string root,
        SquadTarget target,
        SquadReceipt? receipt,
        bool configured,
        List<(string Path, string Content)> trimmed)
    {
        Dictionary<SquadOwnedBlock, SquadOwnedBlock> changed = [];
        if (!OwnedBlocks.TryGetValue(target, out SquadHookBlockFormat format))
            return changed;

        string token = SquadTargetCatalog.GetToken(target);
        string relative = SquadHookJsonBlock.RelativePath(format);
        if (receipt is not null && !ReceiptOwnsBlock(receipt, token, relative))
            return changed;

        string path = Path.Combine(root, relative);
        if (!_files.FileExists(path))
            return changed;

        if (receipt is null || !configured || !KeepsBlock(target, SquadDeploymentScope.Project))
        {
            RemoveHookBlocks(format, path);
            return changed;
        }

        foreach (SquadOwnedBlock block in receipt.Blocks.Where(block =>
                     string.Equals(block.Target, token, StringComparison.Ordinal)
                     && string.Equals(block.RelativePath, relative, StringComparison.Ordinal)))
        {
            (SquadOwnedBlock kept, string? content) = WithoutGuards(target, path, block);
            if (content is null)
                continue;

            trimmed.Add((path, content));
            changed[block] = kept;
        }

        return changed;
    }

    /// <inheritdoc />
    public bool AnotherTargetIsDeployed(string root, SquadTarget target)
    {
        string token = SquadTargetCatalog.GetToken(target);
        string home = _environment.HomeDirectory;
        ISquadStateStore stateStore = _stateStore;

        try
        {
            // The root is read once in the spelling the file system uses, so a caller's relative spelling finds the
            // same receipts and the same registry entry an absolute one does.
            string full = _paths.GetFullPath(root, _environment.CurrentDirectory);
            IReadOnlyList<string> globalTargets = _userConfig.ReadGlobalTargets(home);
            if (globalTargets.Any(t => !string.Equals(t, token, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            SquadReceipt? globalReceipt = stateStore.ReadReceipt(home, SquadDeploymentScope.Global);
            if (globalReceipt is not null && HasArbiterArtifacts(globalReceipt, token, UserHostConfigPath.Of(home)))
            {
                return true;
            }

            SquadReceipt? currentProjectReceipt = stateStore.ReadReceipt(full, SquadDeploymentScope.Project);
            if (currentProjectReceipt is not null && HasArbiterArtifacts(
                    currentProjectReceipt, token, ArbiterDisabledTargets.ProjectConfigPath(_files, full)))
            {
                return true;
            }

            IReadOnlyList<SquadProjectRegistryEntry> projects = stateStore.ListProjects();
            foreach (SquadProjectRegistryEntry project in projects)
            {
                SquadReceipt? projReceipt = stateStore.ReadReceipt(project.Path, SquadDeploymentScope.Project);
                if (projReceipt is null)
                {
                    continue;
                }

                // The volume's own case rule decides, so two projects that differ only in case stay two projects on a
                // case-sensitive file system and are one project where names fold.
                bool isCurrent = _paths.AreSame(
                    _paths.GetFullPath(project.Path, _environment.CurrentDirectory),
                    full);

                string projectConfig = ArbiterDisabledTargets.ProjectConfigPath(_files, project.Path);
                if (isCurrent)
                {
                    if (HasArbiterArtifacts(projReceipt, token, projectConfig))
                    {
                        return true;
                    }
                }
                else
                {
                    if (HasArbiterArtifacts(projReceipt, excludeTargetToken: null, projectConfig))
                    {
                        return true;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException
                                       or IOException
                                       or UnauthorizedAccessException
                                       or InvalidDataException
                                       or InvalidOperationException)
        {
            return false;
        }

        return false;
    }

    /// <summary>Scrubs the Arbiter's owned hook entries from a shared hook file. A missing file needs no work; an unparsable file fails and is left untouched.</summary>
    private void RemoveHookBlocks(SquadHookBlockFormat format, string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        if (!_files.FileExists(filePath))
        {
            return;
        }

        string existing = _files.ReadAllText(filePath);
        string content;
        try
        {
            content = SquadHookJsonBlock.RemoveContent(format, existing);
        }
        catch (Exception ex) when (ex is JsonException || ex is InvalidOperationException)
        {
            throw new InvalidOperationException(
                $"Squad hook removal failed: '{filePath}' does not parse as a hook file for {SquadHookJsonBlock.Harness(format)}.",
                ex);
        }

        _files.WriteAllText(filePath, content);
    }
}
