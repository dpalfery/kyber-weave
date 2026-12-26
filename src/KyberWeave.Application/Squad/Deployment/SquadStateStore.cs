using KyberWeave.Core.FileSystem;
using KyberWeave.Contracts.Host;
using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

using static KyberWeave.Core.Squad.Deployment.SquadStateSchemas;

namespace KyberWeave.Core.Squad.Deployment;

/// <summary>Reads and writes the portable lock and ownership receipt for Squad deployments.</summary>
public sealed class SquadStateStore : ISquadStateStore
{
    private const string LockFileName = "squad.lock.yml";
    private const string ReceiptFileName = "squad.receipt.json";
    private const string TransactionDirectoryName = ".squad-transaction";

    /// <summary>
    ///     The registry schema. Its entries are keyed by root key, so a registry rebuilt from
    ///     per-project state and one written by this code agree on identity.
    /// </summary>
    public const string RegistrySchema = "kyber-squad.registry/v1";

    private const string RegistryFileName = "registry.json";
    private const string RegistryProjectsProperty = "projects";

    private static readonly JsonWriterOptions ReceiptWriterOptions = new()
    {
        Indented = true,
        NewLine = "\n"
    };

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();



    private readonly IWritableFileSystem _files;
    private readonly IFileSystemPathSemantics _semantics;
    private readonly IPathResolver _paths;
    private readonly IProcessEnvironment _environment;
    private readonly ILease _lease;
    private readonly TimeSpan _registryLeaseTimeout;
    private static readonly TimeSpan DefaultRegistryLeaseTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Creates a store over the user paths, the file-system and path seams, and the process environment.</summary>
    /// <param name="userPaths">The home and application-data directories the state is anchored to.</param>
    /// <param name="files">The file system every state read and write goes through.</param>
    /// <param name="semantics">The canonical spelling and alias rules the state locations are resolved with.</param>
    /// <param name="paths">Turns a configured spelling into a full path.</param>
    /// <param name="environment">The process environment; its working directory resolves a relative spelling.</param>
    /// <param name="lease">Serializes writers of the home-level project registry, across processes.</param>
    /// <param name="registryLeaseTimeout">How long a registry write waits for another writer; ten seconds when null.</param>
    public SquadStateStore(
        ISquadUserPaths userPaths,
        IWritableFileSystem files,
        IFileSystemPathSemantics semantics,
        IPathResolver paths,
        IProcessEnvironment environment,
        ILease lease,
        TimeSpan? registryLeaseTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(userPaths);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(semantics);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(lease);
        _lease = lease;
        _registryLeaseTimeout = registryLeaseTimeout ?? DefaultRegistryLeaseTimeout;
        UserPaths = userPaths;
        _files = files;
        _semantics = semantics;
        _paths = paths;
        _environment = environment;
    }

    /// <summary>
    ///     The user paths this store was built over. Every Squad state read and migration takes its locations
    ///     from here, so a store built over a fake home never reaches the real profile.
    /// </summary>
    public ISquadUserPaths UserPaths { get; }

    /// <summary>Returns the state directory for the requested deployment scope.</summary>
    public string ResolveStateDirectory(string targetRoot, SquadDeploymentScope scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetRoot);

        return scope switch
        {
            SquadDeploymentScope.Project => ResolveProjectStateDirectory(targetRoot),
            SquadDeploymentScope.Global => ResolveGlobalStateDirectory(targetRoot),
            SquadDeploymentScope.Instance => ResolveInstanceStateDirectory(targetRoot),
            _ => throw new ArgumentOutOfRangeException(nameof(scope), scope, "Unknown Squad scope.")
        };
    }

    /// <summary>
    ///     Returns the home-level Squad state directory, <c>&lt;HomeDirectory&gt;/.kyber-weave/squad</c>,
    ///     which holds <c>global/</c>, <c>projects/&lt;root-key&gt;/</c> and <c>registry.json</c>.
    /// </summary>
    public string ResolveHomeStateDirectory()
    {
        return ResolveDirectoryUnder(ResolveHomeRoot(), UserStatePaths.SquadRelativeDirectory);
    }

    /// <summary>
    ///     The root a global receipt's home-owned files are relative to,
    ///     <c>&lt;HomeDirectory&gt;/.kyber-weave</c>: the parent of the <c>squad/</c> state
    ///     directory, and the directory an operator opens to read or edit one of those files.
    /// </summary>
    /// <remarks>
    ///     Derived from <see cref="ResolveHomeStateDirectory" /> rather than spelled out again, so a
    ///     move of the state directory takes the home-owned files with it. Internal because it is a
    ///     layout detail behind <see cref="SquadReceipt.HomeFiles" />: a host asks the receipt what
    ///     Squad owns, not where the home happens to put it.
    /// </remarks>
    public string ResolveHomeOwnedFilesRoot()
    {
        return Path.GetDirectoryName(ResolveHomeStateDirectory())
               ?? throw new InvalidOperationException(
                   "The Squad home state directory has no parent to anchor home-owned files on.");
    }

    /// <summary>
    ///     Lists every project in the home-level registry, with a stale flag and reason for each entry
    ///     that no longer matches the state on disk. A project whose receipt sits under
    ///     <c>projects/&lt;key&gt;</c> but has no registry entry is rebuilt from that receipt, and the
    ///     rebuilt registry is written back. A failed write surfaces to the caller rather than being hidden. A receipt
    ///     that does not parse is left out of the listing, and the other projects are still listed.
    /// </summary>
    /// <remarks>
    ///     The registry is an index, never the authority for ownership. A stale entry is reported rather
    ///     than dropped, so an operator can see what was registered before choosing to unregister it.
    /// </remarks>
    /// <exception cref="InvalidDataException">The registry file exists but is not a valid registry.</exception>
    public IReadOnlyList<SquadProjectRegistryEntry> ListProjects()
    {
        return ListProjects(true);
    }

    /// <summary>
    ///     Returns the registry entry for one project root, matched by the root's canonical identity, so an
    ///     alias, a symbolic link, or a path whose directory has since been removed still finds its entry.
    /// </summary>
    /// <param name="root">The project root to look up. It may no longer exist.</param>
    /// <returns>The entry, or <see langword="null" /> when the root is not registered.</returns>
    /// <remarks>
    ///     A lookup is a read. A registry that has lost this entry is answered from per-project state in memory, and the
    ///     rebuilt registry is left for an explicit write path to persist.
    /// </remarks>
    /// <exception cref="InvalidDataException">The registry file exists but is not a valid registry.</exception>
    public SquadProjectRegistryEntry? FindProject(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        string key = SquadPhysicalRootIdentities.KeyOf(SquadPhysicalRootIdentities.CanonicalizeAllowingMissing(root, _semantics));
        return ListProjectsWithoutRebuild()
            .FirstOrDefault(entry => string.Equals(entry.RootKey, key, StringComparison.Ordinal));
    }

    /// <inheritdoc />
    public bool IsRegistered(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        string key = SquadPhysicalRootIdentities.KeyOf(SquadPhysicalRootIdentities.CanonicalizeAllowingMissing(root, _semantics));
        return ReadRegistry().ContainsKey(key);
    }

    /// <summary>
    ///     Lists the registry exactly as <see cref="ListProjects()" /> does, but never writes the rebuilt registry
    ///     back. A read-only caller, such as a migration dry run, must not change the home to answer a question.
    /// </summary>
    public IReadOnlyList<SquadProjectRegistryEntry> ListProjectsWithoutRebuild()
    {
        return ListProjects(false);
    }

    private IReadOnlyList<SquadProjectRegistryEntry> ListProjects(bool persistRebuild)
    {
        Dictionary<string, RegistryRecord> registry = ReadRegistry();
        Dictionary<string, RegistryRecord> rebuiltRecords = new(StringComparer.Ordinal);
        foreach (string projectDirectory in EnumerateProjectStateDirectories())
        {
            string key = Path.GetFileName(projectDirectory);
            if (registry.ContainsKey(key))
                continue;

            string receiptPath = Path.Combine(projectDirectory, ReceiptFileName);
            if (!_files.FileExists(receiptPath))
                continue;

            SquadReceipt receipt;
            try
            {
                receipt = DeserializeReceipt(_files.ReadAllText(receiptPath));
            }
            catch (InvalidDataException)
            {
                // One corrupt receipt must not hide every other project. It has no readable path or target list
                // to describe it by, so it is left out of the index and the rebuild carries on with the rest.
                continue;
            }

            RegistryRecord record = new(
                receipt.TargetRoot,
                receipt.InstalledAtUtc,
                DistinctTargets(receipt.Files));
            registry[key] = record;
            rebuiltRecords[key] = record;
        }

        if (rebuiltRecords.Count > 0 && persistRebuild)
        {
            // Another writer may have registered a project since the registry was read, so the write-back re-reads it
            // under the lease and adds only the entries it rebuilt.
            using (_lease.Acquire(RegistryLeaseName(), _registryLeaseTimeout))
            {
                Dictionary<string, RegistryRecord> current = ReadRegistry();
                foreach (KeyValuePair<string, RegistryRecord> rebuilt in rebuiltRecords)
                    current.TryAdd(rebuilt.Key, rebuilt.Value);

                WriteRegistry(current);
            }
        }

        return registry
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => DescribeEntry(pair.Key, pair.Value))
            .ToArray();
    }

    /// <summary>Registers, or refreshes, a project root in the home-level Squad registry.</summary>
    /// <param name="root">The project root to register.</param>
    /// <param name="targets">The harness targets deployed beneath that root.</param>
    /// <param name="now">The instant recorded as the entry's last update.</param>
    /// <exception cref="IOException">The registry could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The registry could not be written.</exception>
    public void RegisterProject(string root, IReadOnlyList<string> targets, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(targets);

        SquadPhysicalRootIdentity identity = SquadPhysicalRootIdentities.Resolve(root, _semantics);

        // The registry is shared by every project of this user, so two writers reading it before either writes would
        // drop one entry. The lease makes the read-modify-write one step, across processes.
        using (_lease.Acquire(RegistryLeaseName(), _registryLeaseTimeout))
        {
            Dictionary<string, RegistryRecord> registry = ReadRegistry();
            registry[identity.Key] = new RegistryRecord(
                identity.PhysicalPath,
                now.ToUniversalTime(),
                targets.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());
            WriteRegistry(registry);
        }
    }

    /// <summary>Removes a project root from the home-level Squad registry.</summary>
    /// <param name="root">The project root to remove. It may no longer exist, so a stale entry can still be removed.</param>
    /// <returns><see langword="true" /> when an entry was removed; <see langword="false" /> when none existed.</returns>
    public bool UnregisterProject(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        string key = SquadPhysicalRootIdentities.KeyOf(
            SquadPhysicalRootIdentities.CanonicalizeAllowingMissing(root, _semantics));
        using (_lease.Acquire(RegistryLeaseName(), _registryLeaseTimeout))
        {
            Dictionary<string, RegistryRecord> registry = ReadRegistry();
            if (!registry.Remove(key))
                return false;

            WriteRegistry(registry);
            return true;
        }
    }

    private string RegistryLeaseName() => SquadLeaseNames.ForRegistry(ResolveHomeStateDirectory());

    /// <summary>Serializes a lock using stable, portable YAML field ordering.</summary>
    public string SerializeLock(SquadLock squadLock)
    {
        ArgumentNullException.ThrowIfNull(squadLock);
        ValidateLock(squadLock);

        StringBuilder yaml = new();
        AppendScalar(yaml, "schema", squadLock.Schema);
        AppendScalar(yaml, "squad-version", squadLock.SquadVersion);
        AppendScalar(yaml, "cli-version", squadLock.CliVersion);
        AppendScalar(yaml, "mcp-version", squadLock.McpVersion);
        AppendScalar(yaml, "bundle", squadLock.Bundle);
        AppendSequence(yaml, "targets", squadLock.Targets);
        AppendSequence(yaml, "exclusions", squadLock.Exclusions);
        AppendScalar(yaml, "translation", squadLock.Translation);
        AppendScalar(yaml, "bundle-digest", squadLock.BundleDigest);
        AppendScalar(yaml, "asset-digest", squadLock.AssetDigest);
        yaml.Append("apm:\n");
        AppendScalar(yaml, "version", squadLock.Apm.Version, 2);
        AppendScalar(yaml, "tag-commit", squadLock.Apm.TagCommit, 2);
        AppendScalar(yaml, "asset-sha256", squadLock.Apm.AssetSha256, 2);

        if (squadLock.ModelPresets is { Count: > 0 })
        {
            yaml.Append("model-presets:\n");
            foreach (KeyValuePair<SquadTarget, SquadAppliedPreset> entry in squadLock.ModelPresets
                         .OrderBy(kvp => SquadTargetCatalog.GetToken(kvp.Key), StringComparer.Ordinal))
            {
                string targetToken = SquadTargetCatalog.GetToken(entry.Key);
                yaml.Append("  ");
                yaml.Append(targetToken);
                yaml.Append(":\n");
                AppendScalar(yaml, "name", entry.Value.Name, 4);
                AppendScalar(yaml, "digest", entry.Value.Digest, 4);
            }
        }

        return yaml.ToString();
    }

    /// <summary>Deserializes a Squad lock from YAML.</summary>
    public SquadLock DeserializeLock(string yaml)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(yaml);
        SquadLock squadLock = SquadStateValidation.DeserializeLock(yaml);
        ValidateLock(squadLock);
        return squadLock;
    }

    /// <summary>
    /// Serializes a receipt as stable, indented JSON with portable relative paths. A Global
    /// receipt without blocks stays on <see cref="ReceiptSchemaV2"/> — the v1 field set unchanged,
    /// plus its required <c>layout</c> — while every receipt that owns at least one hook block is
    /// serialized on <see cref="ReceiptSchemaV3"/>; a project block receipt stays byte-identical to
    /// the project contract, and a global block receipt uses the same schema while preserving the
    /// home-root layout. The write schema is derived from <see cref="SquadReceipt.Scope"/>
    /// and <see cref="SquadReceipt.Blocks"/> alone, never from the schema string already on
    /// <paramref name="receipt"/> — so a receipt built directly through the record's
    /// constructor upgrades to v2 or v3 the moment it is written for the scope and content
    /// that requires it.
    /// </summary>
    public string SerializeReceipt(SquadReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        SquadStateValidation.ValidateReceipt(receipt);

        bool isGlobal = receipt.Scope == SquadDeploymentScope.Global;
        bool isV3 = receipt.Blocks.Count > 0 && receipt.Scope != SquadDeploymentScope.Instance;

        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, ReceiptWriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteString("schema", isV3 ? ReceiptSchemaV3 : isGlobal ? ReceiptSchemaV2 : ReceiptSchemaV1);
            writer.WriteString("scope", receipt.Scope switch
            {
                SquadDeploymentScope.Project => "project",
                SquadDeploymentScope.Global => "global",
                SquadDeploymentScope.Instance => "instance",
                _ => throw new ArgumentOutOfRangeException(nameof(receipt), receipt.Scope, "Unknown Squad scope.")
            });
            if (isGlobal)
                writer.WriteString(
                    "layout",
                    receipt.Layout == SquadReceiptLayout.SingleRoot ? "single-root" : "per-target-roots");

            writer.WriteString("targetRoot", receipt.TargetRoot);
            writer.WriteString(
                "installedAtUtc",
                receipt.InstalledAtUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
            writer.WritePropertyName("degradations");
            JsonSerializer.Serialize(writer, receipt.Degradations, JsonOptions);
            writer.WritePropertyName("files");
            JsonSerializer.Serialize(writer, receipt.Files, JsonOptions);
            if (isV3)
            {
                writer.WritePropertyName("blocks");
                writer.WriteStartArray();
                foreach (SquadOwnedBlock block in receipt.Blocks)
                {
                    writer.WriteStartObject();
                    writer.WriteString("relativePath", block.RelativePath);
                    writer.WriteString("target", block.Target);
                    writer.WriteBoolean("createdFile", block.CreatedFile);
                    writer.WritePropertyName("entries");
                    JsonSerializer.Serialize(writer, block.Entries, JsonOptions);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            if (isGlobal && receipt.HomeFiles.Count > 0)
            {
                writer.WritePropertyName("homeFiles");
                JsonSerializer.Serialize(writer, receipt.HomeFiles, JsonOptions);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    /// <summary>Deserializes a Squad ownership receipt.</summary>
    public SquadReceipt DeserializeReceipt(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            SquadStateValidation.ValidateReceiptJsonShape(document.RootElement);
            SquadReceipt receipt = BuildReceiptFromJson(document.RootElement);
            SquadStateValidation.ValidateReceipt(receipt);
            return receipt;
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception exception) when (
            exception is JsonException or FormatException or OverflowException)
        {
            throw new InvalidDataException(
                $"Squad receipt JSON is invalid: {exception.Message}",
                exception);
        }
    }

    /// <summary>
    ///     Builds the in-memory receipt from an already shape-validated JSON document. A v1 Global
    ///     receipt carries no <c>layout</c> field, so its layout is classified from its own owned
    ///     files' paths (<see cref="SquadDeploymentPlanRules.ClassifyGlobalLayout" />) — the only signal
    ///     #91 left behind. A v2 receipt is always Global (A3) regardless of whether its optional
    ///     <c>scope</c> field was present, and its explicit <c>layout</c> field is trusted as-is.
    /// </summary>
    private static SquadReceipt BuildReceiptFromJson(JsonElement root)
    {
        string schema = root.GetProperty("schema").GetString()
                        ?? throw new InvalidDataException("Squad receipt schema must be a string.");
        bool isV2 = string.Equals(schema, ReceiptSchemaV2, StringComparison.Ordinal);
        bool isV3 = string.Equals(schema, ReceiptSchemaV3, StringComparison.Ordinal);

        string? scopeText = isV2 ? null : root.GetProperty("scope").GetString();
        SquadDeploymentScope scope = (isV2, isV3, scopeText) switch
        {
            (true, _, _) => SquadDeploymentScope.Global,
            (_, true, "project") => SquadDeploymentScope.Project,
            (_, true, "global") => SquadDeploymentScope.Global,
            (_, true, _) => throw new InvalidDataException(
                $"Squad receipt schema '{ReceiptSchemaV3}' is for project or global scope only, but found " +
                $"scope '{scopeText ?? "null"}'."),
            (_, _, "project") => SquadDeploymentScope.Project,
            (_, _, "global") => SquadDeploymentScope.Global,
            (_, _, "instance") => SquadDeploymentScope.Instance,
            _ => throw new InvalidDataException(
                $"Squad receipt scope '{scopeText}' is not a recognized canonical scope.")
        };

        string targetRoot = root.GetProperty("targetRoot").GetString()
                            ?? throw new InvalidDataException("Squad receipt targetRoot must be a string.");
        DateTimeOffset installedAtUtc = DateTimeOffset.Parse(
            root.GetProperty("installedAtUtc").GetString()
            ?? throw new InvalidDataException("Squad receipt installedAtUtc must be a string."),
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind);
        IReadOnlyList<SquadDegradation> degradations =
            root.GetProperty("degradations").Deserialize<IReadOnlyList<SquadDegradation>>(JsonOptions)
            ?? [];
        IReadOnlyList<SquadOwnedFile> files =
            root.GetProperty("files").Deserialize<IReadOnlyList<SquadOwnedFile>>(JsonOptions)
            ?? [];

        // Absent on every receipt written before the user-home response guidance existed, which is
        // why it is read defensively rather than required by the shape check.
        IReadOnlyList<SquadHomeFile> homeFiles =
            root.TryGetProperty("homeFiles", out JsonElement homeFilesElement)
                ? homeFilesElement.Deserialize<IReadOnlyList<SquadHomeFile>>(JsonOptions) ?? []
                : [];

        SquadReceiptLayout layout;
        if (isV2 || (isV3 && scope == SquadDeploymentScope.Global))
        {
            string? layoutText = root.GetProperty("layout").GetString();
            layout = layoutText switch
            {
                "single-root" => SquadReceiptLayout.SingleRoot,
                "per-target-roots" => SquadReceiptLayout.PerTargetRoots,
                _ => throw new InvalidDataException(
                    $"Squad receipt layout '{layoutText}' is not a recognized canonical layout.")
            };

            // An empty file list is consistent with either declared layout — there is nothing
            // to classify against. A non-empty list must agree with what its own paths
            // classify as; a persisted receipt that lies about its layout is exactly the state
            // a corrupted or hand-edited write could leave behind, and trusting it silently is
            // what let a mismatched label reach a later, resolver-supplied run (#91).
            if (files.Count > 0)
            {
                SquadReceiptLayout classified = SquadDeploymentPlanRules.ClassifyGlobalLayout(files);
                if (classified != layout)
                {
                    string classifiedText = classified == SquadReceiptLayout.SingleRoot
                        ? "single-root"
                        : "per-target-roots";
                    throw new InvalidDataException(
                        $"Squad receipt declares layout '{layoutText}' but its files classify as " +
                        $"'{classifiedText}'. Recover it by hand: verify or remove each file, then " +
                        "delete the receipt and lock so a fresh install can recreate them.");
                }
            }
        }
        else if (scope == SquadDeploymentScope.Global)
        {
            layout = SquadDeploymentPlanRules.ClassifyGlobalLayout(files);
        }
        else
        {
            layout = SquadReceiptLayout.PerTargetRoots;
        }

        IReadOnlyList<SquadOwnedBlock> blocks = isV3
            ? root.GetProperty("blocks").Deserialize<IReadOnlyList<SquadOwnedBlock>>(JsonOptions) ?? []
            : [];

        return new SquadReceipt(schema, scope, targetRoot, installedAtUtc, degradations, files)
        {
            Layout = layout,
            Blocks = blocks,
            HomeFiles = homeFiles
        };
    }

    /// <summary>Reads the receipt for a deployment, or returns <see langword="null" /> when absent.</summary>
    public SquadReceipt? ReadReceipt(string targetRoot, SquadDeploymentScope scope)
    {
        string path = ResolveStateFile(targetRoot, scope, ReceiptFileName);
        return _files.FileExists(path)
            ? DeserializeReceipt(_files.ReadAllText(path))
            : null;
    }

    /// <summary>Reads the lock for a deployment, or returns <see langword="null" /> when absent.</summary>
    public SquadLock? ReadLock(string targetRoot, SquadDeploymentScope scope)
    {
        string path = ResolveStateFile(targetRoot, scope, LockFileName);
        return _files.FileExists(path)
            ? DeserializeLock(_files.ReadAllText(path))
            : null;
    }

    public string ResolveLockPath(string targetRoot, SquadDeploymentScope scope)
    {
        return ResolveStateFile(targetRoot, scope, LockFileName);
    }

    public string ResolveReceiptPath(string targetRoot, SquadDeploymentScope scope)
    {
        return ResolveStateFile(targetRoot, scope, ReceiptFileName);
    }

    /// <summary>
    ///     The project journal lives beside its root and the global journal beside the home, so
    ///     <paramref name="targetRoot" /> is ignored for global scope. Recovery and the lease both
    ///     address the transaction through this directory, which is why it is independent of the
    ///     state files' own location.
    /// </summary>
    public string ResolveTransactionDirectory(string targetRoot, SquadDeploymentScope scope)
    {
        return scope switch
        {
            SquadDeploymentScope.Project => SquadPathPolicy.ResolveFile(
                SquadPhysicalRootIdentities.Resolve(targetRoot, _semantics).PhysicalPath,
                UserStatePaths.SquadTransactionRelativePath, _semantics),
            SquadDeploymentScope.Global => SquadPathPolicy.ResolveFile(ResolveHomeStateRoot(), UserStatePaths.SquadTransactionRelativePath, _semantics),
            SquadDeploymentScope.Instance => SquadPathPolicy.ResolveFile(
                ResolveInstanceStateDirectory(targetRoot),
                TransactionDirectoryName, _semantics),
            _ => throw new ArgumentOutOfRangeException(nameof(scope), scope, "Unknown Squad scope.")
        };
    }

    /// <summary>
    ///     The directory a transaction keeps its own lease-scoped work in. For both scopes it is the
    ///     journal directory, which holds the intent, the staged bytes and the backups.
    /// </summary>
    /// <remarks>
    ///     A global transaction keeps its staging and backups in the home journal rather than beside the
    ///     target root, so one home has one transaction directory and the portable global state directory
    ///     stays free of transaction evidence. The home journal may sit on another volume from the target
    ///     root; a staged file is then moved across that boundary rather than renamed within it.
    /// </remarks>
    public string ResolveTransactionWorkDirectory(
        string targetRoot,
        SquadDeploymentScope scope)
    {
        return ResolveTransactionDirectory(targetRoot, scope);
    }

    /// <summary>
    ///     The directory that holds a transaction's staged and backed-up target files. Both scopes keep it in
    ///     the journal, see <see cref="ResolveTransactionWorkDirectory" />.
    /// </summary>
    public string ResolveFileWorkDirectory(
        string targetRoot,
        SquadDeploymentScope scope)
    {
        return ResolveTransactionDirectory(targetRoot, scope);
    }

    /// <summary>
    ///     The state root against which a transaction's created directories are recorded and removed.
    ///     A project's journal is beside its root, so the root is the authority. A global journal is
    ///     beside the home, so the home is the authority.
    /// </summary>
    public string ResolveStateAuthorityRoot(
        string targetRoot,
        SquadDeploymentScope scope)
    {
        return scope switch
        {
            SquadDeploymentScope.Project =>
                SquadPhysicalRootIdentities.Resolve(targetRoot, _semantics).PhysicalPath,
            SquadDeploymentScope.Global => ResolveHomeCreationBoundary(),
            SquadDeploymentScope.Instance =>
                ResolveInstanceAuthorityRoot(targetRoot),
            _ => throw new ArgumentOutOfRangeException(nameof(scope), scope, "Unknown Squad scope.")
        };
    }

    /// <summary>
    ///     The identity a transaction's lease is keyed by: the physical key of the root a project is
    ///     installed at, or of the home for global state. Both use the same key space on purpose. A project
    ///     is leased per physical root, so projects at distinct roots proceed independently and aliases of one
    ///     root contend. A global transaction is leased on the home, which is also the global journal's
    ///     anchor, so a project installed at the home root contends with global state and any other root does not.
    /// </summary>
    public string ResolveLeaseIdentity(string targetRoot, SquadDeploymentScope scope)
    {
        return scope switch
        {
            SquadDeploymentScope.Project => SquadPhysicalRootIdentities.Resolve(targetRoot, _semantics).Key,
            SquadDeploymentScope.Global => SquadPhysicalRootIdentities.KeyOf(ResolveHomeRoot()),
            SquadDeploymentScope.Instance => ResolveInstanceLeaseIdentity(targetRoot),
            _ => throw new ArgumentOutOfRangeException(nameof(scope), scope, "Unknown Squad scope.")
        };
    }

    /// <summary>
    ///     The canonical physical home directory, which may not exist yet. It keys the global lease and is
    ///     the value a global receipt records, so two spellings of one home never diverge on identity.
    /// </summary>
    public string ResolveHomeRoot()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(UserPaths.HomeDirectory);
        return SquadPhysicalRootIdentities.CanonicalizeAllowingMissing(UserPaths.HomeDirectory, _semantics);
    }

    /// <summary>
    ///     The home as the operator configured it, made absolute but not resolved through symlinks. Global
    ///     state and its journal are placed beneath this spelling, so they read back as they were given.
    ///     Project state is addressed by its root's physical identity and so stays canonical; the two
    ///     spellings name the same directories, and every relative path is taken between canonical forms.
    /// </summary>
    private string ResolveHomeStateRoot()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(UserPaths.HomeDirectory);
        return Path.TrimEndingDirectorySeparator(FullPath(UserPaths.HomeDirectory));
    }

    /// <summary>
    ///     The directory beneath which a transaction records the home directories it creates. It is the
    ///     home's parent rather than the home, so a home that did not exist before the transaction is
    ///     created and then removed on rollback. Nothing above the home is ever recorded or removed.
    /// </summary>
    public string ResolveHomeCreationBoundary()
    {
        return Path.GetDirectoryName(ResolveHomeRoot())
               ?? throw new InvalidOperationException("The Squad home directory has no parent to anchor state on.");
    }

    private string ResolveProjectStateDirectory(string targetRoot)
    {
        string key = SquadPhysicalRootIdentities.Resolve(targetRoot, _semantics).Key;
        return ResolveDirectoryUnder(ResolveHomeRoot(), $"{UserStatePaths.SquadProjectsRelativeDirectory}/{key}");
    }

    private string ResolveGlobalStateDirectory(string? targetRoot = null)
    {
        if (!string.IsNullOrWhiteSpace(targetRoot))
        {
            string candidateRoot = Path.TrimEndingDirectorySeparator(FullPath(targetRoot));
            string candidateDir = Path.Combine(candidateRoot, UserStatePaths.SquadGlobalRelativeDirectory);
            if (_files.FileExists(Path.Combine(candidateDir, ReceiptFileName)) ||
                _files.FileExists(Path.Combine(candidateDir, LockFileName)))
            {
                return ResolveDirectoryUnder(candidateRoot, UserStatePaths.SquadGlobalRelativeDirectory);
            }
        }

        return ResolveDirectoryUnder(ResolveHomeStateRoot(), UserStatePaths.SquadGlobalRelativeDirectory);
    }

    private string ResolveInstanceStateDirectory(string targetRoot)
    {
        (string target, string preset) = ValidateInstanceRoot(targetRoot);
        return Path.Combine(UserStatePaths.SquadInstanceStateDirectory(ResolveHomeStateRoot()), target, preset);
    }

    private (string Target, string Preset) ValidateInstanceRoot(string targetRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetRoot);

        if (!Path.IsPathFullyQualified(targetRoot))
            throw new ArgumentException(
                $"Instance root '{targetRoot}' must be a fully qualified path.",
                nameof(targetRoot));

        string normalizedTargetRoot = Path.TrimEndingDirectorySeparator(FullPath(targetRoot));
        string instancesBase = Path.TrimEndingDirectorySeparator(
            FullPath(UserStatePaths.SquadInstancesDirectory(ResolveHomeStateRoot())));

        string relative = Path.GetRelativePath(instancesBase, normalizedTargetRoot);
        if (relative.StartsWith("..", StringComparison.Ordinal) ||
            string.Equals(relative, ".", StringComparison.Ordinal) ||
            Path.IsPathFullyQualified(relative))
        {
            string canonicalInstancesBase = Path.TrimEndingDirectorySeparator(
                FullPath(UserStatePaths.SquadInstancesDirectory(ResolveHomeRoot())));
            if (!string.Equals(canonicalInstancesBase, instancesBase, StringComparison.Ordinal))
                relative = Path.GetRelativePath(canonicalInstancesBase, normalizedTargetRoot);
        }

        if (relative.StartsWith("..", StringComparison.Ordinal) ||
            string.Equals(relative, ".", StringComparison.Ordinal) ||
            Path.IsPathFullyQualified(relative))
            throw new ArgumentException(
                $"Instance root '{targetRoot}' must be beneath '{instancesBase}'.",
                nameof(targetRoot));

        string[] segments = relative.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length != 2)
            throw new ArgumentException(
                $"Instance root '{targetRoot}' must have exactly target and preset segments beneath instances directory (found '{relative}').",
                nameof(targetRoot));

        return (segments[0], segments[1]);
    }

    private string ResolveInstanceAuthorityRoot(string targetRoot)
    {
        ValidateInstanceRoot(targetRoot);
        return _files.DirectoryExists(targetRoot)
            ? SquadPhysicalRootIdentities.Resolve(targetRoot, _semantics).PhysicalPath
            : SquadPhysicalRootIdentities.CanonicalizeAllowingMissing(targetRoot, _semantics);
    }

    private string ResolveInstanceLeaseIdentity(string targetRoot)
    {
        ValidateInstanceRoot(targetRoot);
        string canonical = _files.DirectoryExists(targetRoot)
            ? SquadPhysicalRootIdentities.Resolve(targetRoot, _semantics).PhysicalPath
            : SquadPhysicalRootIdentities.CanonicalizeAllowingMissing(targetRoot, _semantics);
        return SquadPhysicalRootIdentities.KeyOf(canonical);
    }

    private string ResolveDirectoryUnder(string root, string relativeDirectory)
    {
        string sentinel = SquadPathPolicy.ResolveFile(root, $"{relativeDirectory}/.state-sentinel", _semantics);
        return Path.GetDirectoryName(sentinel)
               ?? throw new InvalidOperationException("Could not resolve a Squad state directory.");
    }

    /// <summary>
    ///     Turns a spelling into a full path. A relative one is resolved against the process working
    ///     directory, which is read only then, so an absolute spelling never depends on it.
    /// </summary>
    private string FullPath(string path) =>
        _paths.GetFullPath(
            path,
            Path.IsPathFullyQualified(path) ? Path.GetPathRoot(path)! : _environment.CurrentDirectory);

    private string ResolveStateFile(
        string targetRoot,
        SquadDeploymentScope scope,
        string fileName)
    {
        return scope switch
        {
            SquadDeploymentScope.Project => SquadPathPolicy.ResolveFile(
                ResolveProjectStateDirectory(targetRoot),
                fileName, _semantics),
            SquadDeploymentScope.Global => SquadPathPolicy.ResolveFile(
                ResolveGlobalStateDirectory(targetRoot),
                fileName, _semantics),
            SquadDeploymentScope.Instance => SquadPathPolicy.ResolveFile(
                ResolveInstanceStateDirectory(targetRoot),
                fileName, _semantics),
            _ => throw new ArgumentOutOfRangeException(nameof(scope), scope, "Unknown Squad scope.")
        };
    }

    private static IReadOnlyList<string> DistinctTargets(IEnumerable<SquadOwnedFile> files)
    {
        return files.Select(file => file.Target).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    ///     Enumerates the per-project state directories one level deep. Symbolic links are skipped and
    ///     never followed, because the walk runs over a directory a user can influence.
    /// </summary>
    private IEnumerable<string> EnumerateProjectStateDirectories()
    {
        string projectsDirectory = ResolveDirectoryUnder(ResolveHomeRoot(), UserStatePaths.SquadProjectsRelativeDirectory);
        if (!_files.DirectoryExists(projectsDirectory))
            return [];

        try
        {
            return _files.EnumerateEntries(projectsDirectory)
                .Where(entry => entry.IsDirectory && !entry.IsLink && IsRootKey(Path.GetFileName(entry.Path)))
                .Select(entry => entry.Path)
                .ToArray();
        }
        catch (UnauthorizedAccessException)
        {
            // The walk once skipped what it could not read, so a projects directory the process may not list is an empty one.
            return [];
        }
    }

    private static bool IsRootKey(string value)
    {
        return value.Length == 64 && value.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');
    }

    private SquadProjectRegistryEntry DescribeEntry(string key, RegistryRecord record)
    {
        List<string> reasons = [];
        if (!IsRootKey(key))
            reasons.Add("registered root key is malformed");
        else if (string.IsNullOrEmpty(record.Path) || !Path.IsPathFullyQualified(record.Path))
            reasons.Add("registered project path is not recorded");
        else if (!_files.DirectoryExists(record.Path))
            reasons.Add("registered project path no longer exists");
        else if (!RegisteredKeyMatchesPath(key, record.Path))
            reasons.Add("registered root key no longer matches the physical key of its path");

        if (IsRootKey(key) &&
            !_files.FileExists(Path.Combine(ResolveDirectoryUnder(ResolveHomeRoot(), $"{UserStatePaths.SquadProjectsRelativeDirectory}/{key}"),
                ReceiptFileName)))
            reasons.Add("project receipt is missing");

        return new SquadProjectRegistryEntry(
            key,
            record.Path,
            record.LastUpdatedUtc,
            record.Targets,
            reasons.Count > 0,
            reasons.Count > 0 ? string.Join("; ", reasons) : null);
    }

    private bool RegisteredKeyMatchesPath(string key, string path)
    {
        try
        {
            return string.Equals(SquadPhysicalRootIdentities.Resolve(path, _semantics).Key, key, StringComparison.Ordinal);
        }
        catch (SquadDeploymentConflictException)
        {
            return false;
        }
    }

    private string RegistryPath()
    {
        return Path.Combine(ResolveHomeStateDirectory(), RegistryFileName);
    }

    /// <summary>
    ///     Reads the registry. A missing file is an empty registry, because the registry is rebuildable
    ///     from per-project state. A file that exists but does not parse is an error the operator must see.
    /// </summary>
    private Dictionary<string, RegistryRecord> ReadRegistry()
    {
        Dictionary<string, RegistryRecord> registry = new(StringComparer.Ordinal);
        string path = RegistryPath();
        if (!_files.FileExists(path))
            return registry;

        try
        {
            JsonNode document = JsonNode.Parse(_files.ReadAllText(path))
                                ?? throw new InvalidDataException("Squad registry is empty.");
            if (document is not JsonObject root ||
                !string.Equals(root["schema"]?.GetValue<string>(), RegistrySchema, StringComparison.Ordinal) ||
                root[RegistryProjectsProperty] is not JsonObject projects)
                throw new InvalidDataException(
                    $"Squad registry must be an object on schema '{RegistrySchema}' with a projects map.");

            foreach (KeyValuePair<string, JsonNode?> entry in projects)
            {
                if (entry.Value is not JsonObject project)
                    throw new InvalidDataException($"Squad registry entry '{entry.Key}' must be an object.");

                string registeredPath = project["path"]?.GetValue<string>()
                                        ?? throw new InvalidDataException(
                                            $"Squad registry entry '{entry.Key}' has no path.");
                DateTimeOffset lastUpdated = ParseRegistryTimestamp(
                    entry.Key,
                    project["lastUpdatedUtc"]?.GetValue<string>()
                    ?? throw new InvalidDataException($"Squad registry entry '{entry.Key}' has no lastUpdatedUtc."));
                IReadOnlyList<string> targets = project["targets"] is JsonArray targetArray
                    ? targetArray.Select(node => node?.GetValue<string>() ?? throw new InvalidDataException(
                        $"Squad registry entry '{entry.Key}' has a null target.")).ToArray()
                    : throw new InvalidDataException($"Squad registry entry '{entry.Key}' has no targets array.");
                registry[entry.Key] = new RegistryRecord(registeredPath, lastUpdated, targets);
            }
        }
        catch (Exception exception) when (
            exception is JsonException or FormatException or InvalidOperationException or ArgumentException)
        {
            throw new InvalidDataException($"Squad registry is not valid JSON: {exception.Message}", exception);
        }

        return registry;
    }

    /// <summary>
    ///     Parses a registry timestamp as <see cref="WriteRegistry" /> writes it: an ISO 8601 round-trip string. Invariant
    ///     culture keeps the reading independent of the machine's locale, and round-trip kind keeps the UTC offset. A value
    ///     that is not a timestamp is reported against its entry, rather than leaking a parser message.
    /// </summary>
    private static DateTimeOffset ParseRegistryTimestamp(string key, string text)
    {
        if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind,
                out DateTimeOffset value))
            throw new InvalidDataException($"Squad registry entry '{key}' has an invalid lastUpdatedUtc '{text}'.");

        return value;
    }

    /// <summary>
    ///     Writes the registry to a temporary file beside it and renames that file into place, so a
    ///     reader sees either the prior registry or the new one, never a partial file.
    /// </summary>
    private void WriteRegistry(IReadOnlyDictionary<string, RegistryRecord> registry)
    {
        string squadDirectory = ResolveHomeStateDirectory();

        JsonObject projects = new();
        foreach (KeyValuePair<string, RegistryRecord> entry in registry.OrderBy(pair => pair.Key,
                     StringComparer.Ordinal))
            projects[entry.Key] = new JsonObject
            {
                ["path"] = entry.Value.Path,
                ["lastUpdatedUtc"] = entry.Value.LastUpdatedUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                ["targets"] = new JsonArray(entry.Value.Targets.Select(target => (JsonNode)JsonValue.Create(target))
                    .ToArray())
            };

        JsonObject document = new()
        {
            ["schema"] = RegistrySchema,
            [RegistryProjectsProperty] = projects
        };
        string text = document.ToJsonString(JsonOptions) + "\n";

        _files.WriteAllTextAtomic(Path.Combine(squadDirectory, RegistryFileName), text, SquadTransaction.SyncToDisk);
    }

    private static void AppendScalar(
        StringBuilder yaml,
        string name,
        string value,
        int indentation = 0)
    {
        yaml.Append(' ', indentation);
        yaml.Append(name);
        yaml.Append(": ");
        yaml.Append(ToYamlScalar(value));
        yaml.Append('\n');
    }

    private static void AppendSequence(
        StringBuilder yaml,
        string name,
        IReadOnlyList<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        yaml.Append(name);
        if (values.Count == 0)
        {
            yaml.Append(": []\n");
            return;
        }

        yaml.Append(":\n");
        foreach (string value in values)
        {
            yaml.Append("  - ");
            yaml.Append(ToYamlScalar(value));
            yaml.Append('\n');
        }
    }

    private static string ToYamlScalar(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length > 0 &&
            value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' or '/') &&
            value is not "null" and not "Null" and not "NULL" and
                not "true" and not "True" and not "TRUE" and
                not "false" and not "False" and not "FALSE" and not "~")
            return value;

        return JsonSerializer.Serialize(value);
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        JsonSerializerOptions options = new(JsonSerializerDefaults.Web)
        {
            WriteIndented = true,
            NewLine = "\n",
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
        options.Converters.Add(new UtcDateTimeOffsetConverter());
        options.Converters.Add(new JsonStringEnumConverter(
            JsonNamingPolicy.CamelCase,
            false));
        return options;
    }

    private static void ValidateLock(SquadLock squadLock)
    {
        bool isV1 = string.Equals(squadLock.Schema, LockSchemaV1, StringComparison.Ordinal);
        bool isV2 = string.Equals(squadLock.Schema, LockSchemaV2, StringComparison.Ordinal);
        if (!isV1 && !isV2)
            throw new InvalidDataException(
                $"Squad lock schema must be '{LockSchemaV1}' or '{LockSchemaV2}'.");

        if (isV1 && squadLock.ModelPresets is { Count: > 0 })
            throw new InvalidDataException(
                $"Squad lock schema '{LockSchemaV1}' cannot contain model presets.");

        if (isV2 && (squadLock.ModelPresets is null || squadLock.ModelPresets.Count == 0))
            throw new InvalidDataException(
                $"Squad lock schema '{LockSchemaV2}' must contain at least one model preset.");

        if (squadLock.Targets is null || squadLock.Exclusions is null)
            throw new InvalidDataException("Squad lock target and exclusion lists are required.");

        ValidateRequiredLockValue(squadLock.SquadVersion, "squad version");
        ValidateRequiredLockValue(squadLock.CliVersion, "CLI version");
        ValidateRequiredLockValue(squadLock.McpVersion, "MCP version");
        ValidateRequiredLockValue(squadLock.Bundle, "bundle");
        ValidateRequiredLockValue(squadLock.Translation, "translation");
        foreach (string target in squadLock.Targets)
            ValidateRequiredLockValue(target, "target");
        foreach (string exclusion in squadLock.Exclusions)
            ValidateRequiredLockValue(exclusion, "exclusion");

        SquadStateValidation.ValidateDigest(squadLock.BundleDigest, "bundle digest");
        SquadStateValidation.ValidateDigest(squadLock.AssetDigest, "asset digest");
        if (squadLock.Apm is null)
            throw new InvalidDataException("Squad lock is missing the apm identity.");

        ValidateRequiredLockValue(squadLock.Apm.Version, "APM version");
        ValidateRequiredLockValue(squadLock.Apm.TagCommit, "APM tag commit");

        // Unlike the bundle and asset digests, this one is optional at the source: canonical
        // toolchain.yml pins no upstream build, so SquadApmIdentity.None is what a real
        // install produces. Requiring 64 hex here rejected every such install outright.
        // Unlike the bundle and asset digests, this one is optional at the source: canonical
        // toolchain.yml pins no upstream build, so SquadApmIdentity.None is what a real
        // install produces. Requiring 64 hex here rejected every such install outright.
        if (!string.Equals(squadLock.Apm.AssetSha256, SquadApmIdentity.Unverified, StringComparison.Ordinal))
            SquadStateValidation.ValidateDigest(squadLock.Apm.AssetSha256, "apm digest");

        if (squadLock.ModelPresets is not null)
            foreach (KeyValuePair<SquadTarget, SquadAppliedPreset> entry in squadLock.ModelPresets)
            {
                if (entry.Value is null)
                    throw new InvalidDataException(
                        $"Squad lock model preset for target '{SquadTargetCatalog.GetToken(entry.Key)}' cannot be null.");

                ValidateRequiredLockValue(entry.Value.Name, "model preset name");
                SquadStateValidation.ValidateDigest(entry.Value.Digest, "model preset digest");
            }
    }

    private static void ValidateRequiredLockValue(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidDataException(
                $"Squad lock {fieldName} must be a non-blank value.");
    }

    /// <summary>
    /// Validates the receipt's raw JSON field shape, before any object binding: schema v1 keeps
    /// today's exact field set; schema v2 is that same set with <c>scope</c> made optional
    /// (present only if the receipt was hand-authored to include it — always Global, per A3)
    /// and a required <c>layout</c> added, restricted to its two canonical tokens; schema v3
    /// is the v1 field set plus a required <c>blocks</c>, with <c>scope</c> allowed to be
    /// <c>project</c> or <c>global</c>, <c>layout</c> and <c>homeFiles</c> permitted beside it,
    /// and a canonical <c>layout</c> required once the scope is <c>global</c> — the shape rc.20
    /// writes for a global install that owns hook blocks. A reader that predates v3 falls into
    /// the v1 branch and refuses the unknown <c>blocks</c> field outright rather than misreading
    /// it.
    /// </summary>
    /// <summary>One registry entry as stored on disk, before stale checks are applied.</summary>
    private sealed record RegistryRecord(
        string Path,
        DateTimeOffset LastUpdatedUtc,
        IReadOnlyList<string> Targets);

    private sealed class UtcDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options)
        {
            string value = reader.GetString()
                           ?? throw new JsonException("Expected a UTC timestamp string.");
            return DateTimeOffset.Parse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind);
        }

        public override void Write(
            Utf8JsonWriter writer,
            DateTimeOffset value,
            JsonSerializerOptions options)
        {
            writer.WriteStringValue(value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        }
    }
}
/// <summary>Validates the portable receipt a deployment writes and later reads.</summary>
internal static class SquadStateValidation
{
    private static readonly IReadOnlySet<string> CanonicalTargetTokens =
        SquadTargetCatalog.All
            .Select(SquadTargetCatalog.GetToken)
            .ToHashSet(StringComparer.Ordinal);

    internal static void ValidateReceipt(SquadReceipt receipt)
    {
        ValidateReceiptSchema(receipt);
        ValidateReceiptDegradations(receipt);
        ValidateReceiptFiles(receipt);
        ValidateReceiptHomeFiles(receipt);
        ValidateReceiptBlocks(receipt);
    }

    private static void ValidateReceiptSchema(SquadReceipt receipt)
    {
        bool isKnownSchema =
            string.Equals(receipt.Schema, ReceiptSchemaV1, StringComparison.Ordinal) ||
            string.Equals(receipt.Schema, ReceiptSchemaV2, StringComparison.Ordinal) ||
            string.Equals(receipt.Schema, ReceiptSchemaV3, StringComparison.Ordinal);
        if (!isKnownSchema)
            throw new InvalidDataException(
                $"Squad receipt schema must be '{ReceiptSchemaV1}', '{ReceiptSchemaV2}' or '{ReceiptSchemaV3}'.");

        bool isV3 = string.Equals(receipt.Schema, ReceiptSchemaV3, StringComparison.Ordinal);
        if (isV3 && receipt.Scope is not (SquadDeploymentScope.Project or SquadDeploymentScope.Global))
        {
            throw new InvalidDataException(
                $"Squad receipt schema '{ReceiptSchemaV3}' is for project or global scope only.");
        }

        if (isV3 && receipt.Blocks.Count == 0)
        {
            throw new InvalidDataException(
                $"Squad receipt schema '{ReceiptSchemaV3}' requires at least one owned block.");
        }

        if (!isV3 && receipt.Blocks.Count > 0)
        {
            throw new InvalidDataException(
                "Squad receipt blocks are written on schema " +
                $"'{ReceiptSchemaV3}' only; a '{receipt.Schema}' receipt must carry no blocks.");
        }

        // A receipt records the canonical absolute physical root it was written against. The
        // relative "." marker is still accepted: every receipt written before the home-level state
        // carries it, and rejecting it would strand those projects on upgrade.
        if (!string.Equals(receipt.TargetRoot, UnanchoredTargetRoot, StringComparison.Ordinal) &&
            !Path.IsPathFullyQualified(receipt.TargetRoot))
            throw new InvalidDataException(
                "Squad receipt target root must be the canonical absolute physical root, " +
                "or the legacy relative marker '.'.");

        if (receipt.Files is null)
            throw new InvalidDataException("Squad receipt files are required.");
        if (receipt.Degradations is null)
            throw new InvalidDataException("Squad receipt degradations are required.");
    }

    private static void ValidateReceiptDegradations(SquadReceipt receipt)
    {
        foreach (SquadDegradation? degradation in receipt.Degradations)
        {
            if (degradation is null)
                throw new InvalidDataException(
                    "Squad receipt contains an empty degradation entry.");

            ValidateCanonicalTarget(degradation.Target, "degradation target");
            ValidateRequiredReceiptValue(degradation.Subject, "degradation subject");
            ValidateRequiredReceiptValue(degradation.Code, "degradation code");
        }
    }

    private static void ValidateReceiptFiles(SquadReceipt receipt)
    {
        // Uniqueness is scoped the way the deployment engine scopes physical files. Project and
        // instance scope write every target beneath the one deployment root, so two targets
        // claiming one path would claim one physical file and the path alone must be unique.
        // Global scope writes beneath each target's own root, so the same relative path
        // legitimately appears once per target and only (target, path) must be unique. Both this
        // loop and the block loop derive that identity from StoredDeploymentIdentity, so a stored
        // file and a stored block can never disagree about which physical file they claim.
        HashSet<string> deployedIdentities = new(StringComparer.OrdinalIgnoreCase);
        foreach (SquadOwnedFile? file in receipt.Files)
        {
            if (file is null)
                throw new InvalidDataException("Squad receipt contains an empty file entry.");

            string normalizedPath;
            string portableIdentity;
            try
            {
                normalizedPath = SquadPathPolicy.NormalizeRelativePath(file.RelativePath);
                portableIdentity = SquadPathPolicy.GetPortableIdentity(normalizedPath);
            }
            catch (Exception exception) when (
                exception is SquadPathContainmentException or SquadDeploymentConflictException)
            {
                throw new InvalidDataException(
                    $"Squad receipt file path '{file.RelativePath}' is not portable.",
                    exception);
            }

            if (!string.Equals(normalizedPath, file.RelativePath, StringComparison.Ordinal) ||
                !string.Equals(portableIdentity, normalizedPath, StringComparison.Ordinal))
                throw new InvalidDataException(
                    $"Squad receipt file path '{file.RelativePath}' is not a portable canonical path.");

            ValidateDigest(file.Sha256, "file digest");
            ValidateCanonicalTarget(file.Target, "file target");

            string deploymentIdentity =
                StoredDeploymentIdentity(receipt.Scope, file.Target, portableIdentity);
            if (!deployedIdentities.Add(deploymentIdentity))
                throw new InvalidDataException(
                    $"Squad receipt file path '{file.RelativePath}' for target '{file.Target}' " +
                    "is not a unique portable deployment path.");
        }
    }

    private static void ValidateReceiptHomeFiles(SquadReceipt receipt)
    {
        // Home-owned files live under one root for every harness, so their paths are unique on the
        // path alone — there is no target to scope the identity by, and only a global receipt has a
        // home to own anything in.
        if (receipt.HomeFiles is null)
            throw new InvalidDataException("Squad receipt home files are required.");
        if (receipt.HomeFiles.Count > 0 && receipt.Scope != SquadDeploymentScope.Global)
            throw new InvalidDataException(
                "Squad receipt home files are recorded only on a global receipt, because only global " +
                "state lives in the user's home.");

        HashSet<string> homeIdentities = new(StringComparer.OrdinalIgnoreCase);
        foreach (SquadHomeFile? homeFile in receipt.HomeFiles)
        {
            if (homeFile is null)
                throw new InvalidDataException("Squad receipt contains an empty home file entry.");

            string normalizedPath;
            string portableIdentity;
            try
            {
                normalizedPath = SquadPathPolicy.NormalizeRelativePath(homeFile.RelativePath);
                portableIdentity = SquadPathPolicy.GetPortableIdentity(normalizedPath);
            }
            catch (Exception exception) when (
                exception is SquadPathContainmentException or SquadDeploymentConflictException)
            {
                throw new InvalidDataException(
                    $"Squad receipt home file path '{homeFile.RelativePath}' is not portable.",
                    exception);
            }

            if (!string.Equals(normalizedPath, homeFile.RelativePath, StringComparison.Ordinal) ||
                !string.Equals(portableIdentity, normalizedPath, StringComparison.Ordinal))
                throw new InvalidDataException(
                    $"Squad receipt home file path '{homeFile.RelativePath}' is not a portable canonical path.");

            ValidateDigest(homeFile.Sha256, "home file digest");

            if (!homeIdentities.Add(portableIdentity))
                throw new InvalidDataException(
                    $"Squad receipt home file path '{homeFile.RelativePath}' is not a unique portable path.");
        }
    }

    /// <summary>
    /// Validates the owned blocks the way owned files are validated: every block names a
    /// portable canonical path for an exact canonical target, every entry carries a JSON-pointer
    /// container and a digest, and one block cannot claim the same container twice. A block's
    /// deployment identity follows the same scope-aware rule a stored file's does — the portable
    /// path alone under project and instance scope, the target beside the path under global
    /// scope — because global deployment writes each target beneath its own root, where four of
    /// the six formats legitimately name the same bare <c>hooks.json</c>.
    /// </summary>
    private static void ValidateReceiptBlocks(SquadReceipt receipt)
    {
        if (receipt.Blocks is null)
            throw new InvalidDataException("Squad receipt blocks are required.");

        HashSet<string> blockIdentities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (SquadOwnedBlock? block in receipt.Blocks)
        {
            if (block is null)
                throw new InvalidDataException("Squad receipt contains an empty block entry.");

            string normalizedPath;
            string portableIdentity;
            try
            {
                normalizedPath = SquadPathPolicy.NormalizeRelativePath(block.RelativePath);
                portableIdentity = SquadPathPolicy.GetPortableIdentity(normalizedPath);
            }
            catch (Exception exception) when (
                exception is SquadPathContainmentException or SquadDeploymentConflictException)
            {
                throw new InvalidDataException(
                    $"Squad receipt block path '{block.RelativePath}' is not portable.",
                    exception);
            }

            if (!string.Equals(normalizedPath, block.RelativePath, StringComparison.Ordinal) ||
                !string.Equals(portableIdentity, normalizedPath, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Squad receipt block path '{block.RelativePath}' is not a portable canonical path.");
            }

            ValidateCanonicalTarget(block.Target, "block target");

            if (!blockIdentities.Add(
                    StoredDeploymentIdentity(receipt.Scope, block.Target, portableIdentity)))
            {
                throw new InvalidDataException(
                    $"Squad receipt block path '{block.RelativePath}' for target '{block.Target}' " +
                    "is not a unique portable deployment path.");
            }

            if (block.Entries is null)
                throw new InvalidDataException("Squad receipt block entries are required.");

            HashSet<string> containers = new HashSet<string>(StringComparer.Ordinal);
            foreach (SquadOwnedBlockEntry? entry in block.Entries)
            {
                if (entry is null)
                    throw new InvalidDataException("Squad receipt contains an empty block entry.");

                ValidateRequiredReceiptValue(entry.Container, "block entry container");
                ValidateDigest(entry.Sha256, "block entry digest");
                if (!containers.Add(entry.Container))
                {
                    throw new InvalidDataException(
                        $"Squad receipt block '{block.RelativePath}' contains duplicate entry '{entry.Container}'.");
                }
            }
        }
    }

    /// <summary>
    /// Derives the deployment identity of one stored path — a deployed file's or an owned
    /// block's — from the scope it was written in. Project and instance scope deploy every target
    /// beneath the one root, so the portable path alone identifies the physical file. Global
    /// scope deploys each target beneath its own root, so the same portable path names a
    /// different physical file per target and the target is part of the identity. Both receipt
    /// loops call this one rule so they cannot disagree, and it mirrors
    /// <see cref="SquadDeploymentPlanRules.DeployedFileIdentity" />, the identity the deployment engine
    /// itself uses.
    /// </summary>
    private static string StoredDeploymentIdentity(
        SquadDeploymentScope scope,
        string target,
        string portablePath)
    {
        return scope is SquadDeploymentScope.Project or SquadDeploymentScope.Instance
            ? portablePath
            : SquadDeploymentPlanRules.DeployedFileIdentity(target, portablePath);
    }

    private static void ValidateCanonicalTarget(string? value, string fieldName)
    {
        if (value is null || !CanonicalTargetTokens.Contains(value))
            throw new InvalidDataException(
                $"Squad receipt {fieldName} must be an exact canonical Squad target token.");
    }

    private static void ValidateRequiredReceiptValue(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidDataException(
                $"Squad receipt {fieldName} must be a non-blank value.");
    }

    internal static void ValidateDigest(string? digest, string fieldName)
    {
        if (digest is null ||
            digest.Length != 64 ||
            digest.Any(character =>
                character is not (>= '0' and <= '9') and not (>= 'a' and <= 'f')))
            throw new InvalidDataException(
                $"Squad {fieldName} must be a lowercase SHA-256 digest.");
    }
    private static void RejectYamlIndirection(string yaml)
    {
        if (yaml.Contains('&', StringComparison.Ordinal) ||
            yaml.Contains('*', StringComparison.Ordinal) ||
            yaml.Contains("<<:", StringComparison.Ordinal) ||
            yaml.Contains("!!", StringComparison.Ordinal))
            throw new InvalidDataException(
                "Squad lock YAML does not allow anchors, aliases, merge keys, or custom tags.");
    }

    private static void RequireExactYamlFields(
        YamlMappingNode mapping,
        IReadOnlyCollection<string> expected,
        string subject)
    {
        HashSet<string> actual = new(StringComparer.Ordinal);
        foreach (YamlNode keyNode in mapping.Children.Keys)
            if (keyNode is not YamlScalarNode { Value: not null } key ||
                !actual.Add(key.Value))
                throw new InvalidDataException(
                    $"Squad {subject} contains a duplicate or non-scalar field.");

        string[] missing = expected.Where(field => !actual.Contains(field)).ToArray();
        string[] unknown = actual.Where(field => !expected.Contains(field)).ToArray();
        if (missing.Length > 0 || unknown.Length > 0)
            throw new InvalidDataException(
                $"Squad {subject} has missing or unknown fields. " +
                $"Missing: {string.Join(", ", missing)}; unknown: {string.Join(", ", unknown)}.");
    }

    private static YamlNode RequireYamlNode(
        YamlMappingNode mapping,
        string field,
        string subject)
    {
        if (!mapping.Children.TryGetValue(new YamlScalarNode(field), out YamlNode? node))
            throw new InvalidDataException($"Squad {subject} is missing field '{field}'.");
        return node;
    }

    private static string RequireYamlScalar(
        YamlMappingNode mapping,
        string field,
        string subject)
    {
        YamlNode node = RequireYamlNode(mapping, field, subject);
        if (node is not YamlScalarNode { Value: not null } scalar ||
            string.IsNullOrWhiteSpace(scalar.Value) ||
            scalar.Value is "null" or "Null" or "NULL" or "~")
            throw new InvalidDataException(
                $"Squad {subject} field '{field}' must be a non-null string.");

        return scalar.Value;
    }

    private static YamlMappingNode RequireYamlMapping(
        YamlMappingNode mapping,
        string field,
        string subject)
    {
        return RequireYamlNode(mapping, field, subject) as YamlMappingNode ??
               throw new InvalidDataException(
                   $"Squad {subject} field '{field}' must be a mapping.");
    }

    private static IReadOnlyList<string> RequireYamlSequence(
        YamlMappingNode mapping,
        string field,
        string subject)
    {
        if (RequireYamlNode(mapping, field, subject) is not YamlSequenceNode sequence)
            throw new InvalidDataException(
                $"Squad {subject} field '{field}' must be a sequence.");

        return sequence.Children.Select(node =>
        {
            if (node is not YamlScalarNode { Value: not null } scalar ||
                string.IsNullOrWhiteSpace(scalar.Value))
                throw new InvalidDataException(
                    $"Squad {subject} field '{field}' must contain only non-null strings.");

            return scalar.Value;
        }).ToArray();
    }

    internal static void ValidateReceiptJsonShape(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Squad receipt must be an object.");

        string? schema = root.TryGetProperty("schema", out JsonElement schemaElement) &&
                         schemaElement.ValueKind == JsonValueKind.String
            ? schemaElement.GetString()
            : null;

        if (string.Equals(schema, ReceiptSchemaV2, StringComparison.Ordinal))
            ValidateReceiptJsonShapeV2(root);
        else if (string.Equals(schema, ReceiptSchemaV3, StringComparison.Ordinal))
            ValidateReceiptJsonShapeV3(root);
        else
            ValidateReceiptJsonShapeV1(root);

        JsonElement degradations = root.GetProperty("degradations");
        if (degradations.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Squad receipt degradations must be an array.");
        foreach (JsonElement degradation in degradations.EnumerateArray())
            RequireExactJsonFields(
                degradation,
                ["target", "subject", "code"],
                "receipt degradation");

        JsonElement files = root.GetProperty("files");
        if (files.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Squad receipt files must be an array.");
        foreach (JsonElement file in files.EnumerateArray())
            RequireExactJsonFields(
                file,
                ["relativePath", "sha256", "target", "adopted"],
                "receipt file");

        // Only a v2 (global) receipt carries home-owned files; a v1 receipt with the field is a
        // hand-edit of state this schema never wrote, so the shape check refuses it outright
        // rather than silently ignoring an ownership claim.
        if (root.TryGetProperty("homeFiles", out JsonElement homeFiles))
        {
            if (homeFiles.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("Squad receipt homeFiles must be an array.");
            foreach (JsonElement homeFile in homeFiles.EnumerateArray())
                RequireExactJsonFields(
                    homeFile,
                    ["relativePath", "sha256"],
                    "receipt home file");
        }

        if (string.Equals(schema, ReceiptSchemaV3, StringComparison.Ordinal))
        {
            JsonElement blocks = root.GetProperty("blocks");
            if (blocks.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("Squad receipt blocks must be an array.");
            foreach (JsonElement block in blocks.EnumerateArray())
            {
                RequireExactJsonFields(
                    block,
                    ["relativePath", "target", "createdFile", "entries"],
                    "receipt block");

                JsonElement entries = block.GetProperty("entries");
                if (entries.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException("Squad receipt block entries must be an array.");
                foreach (JsonElement entry in entries.EnumerateArray())
                {
                    RequireExactJsonFields(
                        entry,
                        ["container", "sha256"],
                        "receipt block entry");
                }
            }
        }
    }

    private static void ValidateReceiptJsonShapeV1(JsonElement root)
    {
        RequireExactJsonFields(
            root,
            ["schema", "scope", "targetRoot", "installedAtUtc", "degradations", "files"],
            "receipt");
        RequireCanonicalJsonEnum(root, "scope", ["project", "global", "instance"], "receipt");
    }

    private static void ValidateReceiptJsonShapeV3(JsonElement root)
    {
        RequireExactJsonFields(
            root,
            ["schema", "scope", "targetRoot", "installedAtUtc", "degradations", "files", "blocks"],
            "receipt",
            ["layout", "homeFiles"]);

        string? scopeToken = root.GetProperty("scope").GetString();
        if (scopeToken is not ("project" or "global"))
            throw new InvalidDataException(
                $"Squad receipt schema '{ReceiptSchemaV3}' accepts scopes 'project' or 'global' only, but found " +
                $"'{scopeToken ?? "null"}'.");

        if (string.Equals(scopeToken, "global", StringComparison.Ordinal))
        {
            JsonElement layout = root.GetProperty("layout");
            string? layoutToken = layout.ValueKind == JsonValueKind.String ? layout.GetString() : null;
            if (layoutToken is not ("single-root" or "per-target-roots"))
                throw new InvalidDataException(
                    "Squad receipt field 'layout' must be 'single-root' or 'per-target-roots' for a global v3 receipt.");
        }
    }

    private static void ValidateReceiptJsonShapeV2(JsonElement root)
    {
        RequireExactJsonFields(
            root,
            ["schema", "layout", "targetRoot", "installedAtUtc", "degradations", "files"],
            "receipt",
            ["scope", "homeFiles"]);

        JsonElement layout = root.GetProperty("layout");
        string? layoutToken = layout.ValueKind == JsonValueKind.String ? layout.GetString() : null;
        if (layoutToken is not ("single-root" or "per-target-roots"))
            throw new InvalidDataException(
                "Squad receipt field 'layout' must be 'single-root' or 'per-target-roots', " +
                $"but found '{layoutToken ?? "null"}'.");

        if (root.TryGetProperty("scope", out JsonElement scopeElement))
        {
            string? scopeToken = scopeElement.ValueKind == JsonValueKind.String ? scopeElement.GetString() : null;
            if (!string.Equals(scopeToken, "global", StringComparison.Ordinal))
                throw new InvalidDataException(
                    $"Squad receipt schema '{ReceiptSchemaV2}' is for global scope only, but found " +
                    $"scope '{scopeToken ?? "null"}'. Write a project receipt on schema " +
                    $"'{ReceiptSchemaV1}' instead.");
        }
    }

    private static void RequireExactJsonFields(
        JsonElement element,
        IReadOnlyCollection<string> expected,
        string subject,
        IReadOnlyCollection<string>? optional = null)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Squad {subject} must be an object.");

        HashSet<string> actual = new(StringComparer.Ordinal);
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!actual.Add(property.Name))
                throw new InvalidDataException($"Squad {subject} contains duplicate field '{property.Name}'.");
            if (property.Value.ValueKind == JsonValueKind.Null)
                throw new InvalidDataException($"Squad {subject} field '{property.Name}' cannot be null.");
        }

        HashSet<string> allowed = new(expected, StringComparer.Ordinal);
        if (optional is not null)
            allowed.UnionWith(optional);

        string[] missing = expected.Where(field => !actual.Contains(field)).ToArray();
        string[] unknown = actual.Where(field => !allowed.Contains(field)).ToArray();
        if (missing.Length > 0 || unknown.Length > 0)
            throw new InvalidDataException(
                $"Squad {subject} has missing or unknown fields. " +
                $"Missing: {string.Join(", ", missing)}; unknown: {string.Join(", ", unknown)}.");
    }

    private static void RequireCanonicalJsonEnum(
        JsonElement element,
        string propertyName,
        IReadOnlyCollection<string> allowedValues,
        string subject)
    {
        JsonElement value = element.GetProperty(propertyName);
        if (value.ValueKind != JsonValueKind.String ||
            value.GetString() is not { } token ||
            !allowedValues.Contains(token))
            throw new InvalidDataException(
                $"Squad {subject} field '{propertyName}' must use its canonical enum token.");
    }


    private static readonly IReadOnlyDictionary<string, SquadTarget> TargetsByCanonicalToken =
        SquadTargetCatalog.All.ToDictionary(SquadTargetCatalog.GetToken, t => t, StringComparer.Ordinal);

    private static bool TryGetTarget(string token, out SquadTarget target)
    {
        if (TargetsByCanonicalToken.TryGetValue(token, out target))
            return true;

        try
        {
            IReadOnlyList<SquadTarget> parsed = SquadTargetCatalog.Parse([token]);
            if (parsed.Count == 1)
            {
                target = parsed[0];
                return true;
            }
        }
        // slopwatch-ignore: SW003 unparsable target token returns false so caller treats it as unknown
        catch (ArgumentException)
        {
        }

        target = default;
        return false;
    }

    /// <summary>Deserializes a Squad lock from YAML.</summary>
    internal static SquadLock DeserializeLock(string yaml)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(yaml);
        try
        {
            RejectYamlIndirection(yaml);
            YamlStream stream = new();
            stream.Load(new StringReader(yaml));
            if (stream.Documents.Count != 1 ||
                stream.Documents[0].RootNode is not YamlMappingNode root)
                throw new InvalidDataException(
                    "Squad lock YAML must contain exactly one mapping document.");

            string schema = RequireYamlScalar(root, "schema", "lock");
            bool isV1 = string.Equals(schema, LockSchemaV1, StringComparison.Ordinal);
            bool isV2 = string.Equals(schema, LockSchemaV2, StringComparison.Ordinal);
            if (!isV1 && !isV2)
                throw new InvalidDataException(
                    $"Squad lock schema must be '{LockSchemaV1}' or '{LockSchemaV2}'.");

            if (isV1)
                RequireExactYamlFields(
                    root,
                    [
                        "schema", "squad-version", "cli-version", "mcp-version", "bundle",
                        "targets", "exclusions", "translation", "bundle-digest",
                        "asset-digest", "apm"
                    ],
                    "lock");
            else
                RequireExactYamlFields(
                    root,
                    [
                        "schema", "squad-version", "cli-version", "mcp-version", "bundle",
                        "targets", "exclusions", "translation", "bundle-digest",
                        "asset-digest", "apm", "model-presets"
                    ],
                    "lock");

            YamlMappingNode apm = RequireYamlMapping(root, "apm", "lock");
            RequireExactYamlFields(
                apm,
                ["version", "tag-commit", "asset-sha256"],
                "lock apm identity");

            Dictionary<SquadTarget, SquadAppliedPreset>? modelPresets = null;
            if (isV2)
            {
                YamlMappingNode presetsNode = RequireYamlMapping(root, "model-presets", "lock");
                modelPresets = new Dictionary<SquadTarget, SquadAppliedPreset>();
                foreach (KeyValuePair<YamlNode, YamlNode> entry in presetsNode.Children)
                {
                    if (entry.Key is not YamlScalarNode { Value: not null } targetKey ||
                        string.IsNullOrWhiteSpace(targetKey.Value))
                        throw new InvalidDataException(
                            "Squad lock model-presets contains a non-scalar or blank target key.");

                    if (!TryGetTarget(targetKey.Value, out SquadTarget target))
                        throw new InvalidDataException(
                            $"Squad lock model-presets contains unknown target '{targetKey.Value}'.");

                    if (entry.Value is not YamlMappingNode presetNode)
                        throw new InvalidDataException(
                            $"Squad lock model-presets for target '{targetKey.Value}' must be a mapping.");

                    RequireExactYamlFields(
                        presetNode,
                        ["name", "digest"],
                        $"lock model preset '{targetKey.Value}'");

                    string presetName = RequireYamlScalar(presetNode, "name", "lock model preset");
                    string presetDigest = RequireYamlScalar(presetNode, "digest", "lock model preset");

                    if (!modelPresets.TryAdd(target, new SquadAppliedPreset(presetName, presetDigest)))
                        throw new InvalidDataException(
                            $"Squad lock model-presets contains duplicate target '{targetKey.Value}'.");
                }
            }

            SquadLock squadLock = new(
                schema,
                RequireYamlScalar(root, "squad-version", "lock"),
                RequireYamlScalar(root, "cli-version", "lock"),
                RequireYamlScalar(root, "mcp-version", "lock"),
                RequireYamlScalar(root, "bundle", "lock"),
                RequireYamlSequence(root, "targets", "lock"),
                RequireYamlSequence(root, "exclusions", "lock"),
                RequireYamlScalar(root, "translation", "lock"),
                RequireYamlScalar(root, "bundle-digest", "lock"),
                RequireYamlScalar(root, "asset-digest", "lock"),
                new SquadApmIdentity(
                    RequireYamlScalar(apm, "version", "lock apm identity"),
                    RequireYamlScalar(apm, "tag-commit", "lock apm identity"),
                    RequireYamlScalar(apm, "asset-sha256", "lock apm identity")),
                modelPresets);
            return squadLock;
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception exception) when (
            exception is YamlException or ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException(
                $"Squad lock YAML is invalid: {exception.Message}",
                exception);
        }
    }


}
