using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using KyberWeave.Contracts.Host;
using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Domain.Files;
using KyberWeave.Domain.Host;

namespace KyberWeave.Core.Squad.Deployment;

/// <summary>
///     Synchronizes directory and file links from a main harness home directory into an instance root directory,
///     preventing drift, preserving unmanaged files, and detecting broken or split links.
/// </summary>
/// <remarks>
///     <para>
///         Instances running in <see cref="SquadInstanceKind.HomeReplace" /> mode share settings, history,
///         and credentials from the main home directory through filesystem links without copying.
///     </para>
///     <para>
///         When a harness performs an atomic rewrite of a linked file (breaking the link via rename),
///         the split detection identifies whether the split file's bytes still match the main home copy.
///         If they match, the link is re-established; if they differ, both copies are preserved and a warning is raised.
///     </para>
/// </remarks>
/// <param name="files">Reads, writes and lists the instance, main-home and state files.</param>
/// <param name="paths">Canonicalizes and resolves the instance root.</param>
/// <param name="lease">Serializes concurrent syncs of one instance root.</param>
/// <param name="environment">Supplies the base for a relative root and the operating system's case rule.</param>
public sealed class SquadInstanceLinkSync(
    IWritableFileSystem files,
    IPathResolver paths,
    ILease lease,
    IProcessEnvironment environment) : ISquadInstanceLinkSync
{
    private const string PlannedLinksFileName = "links.pending.json";

    private static readonly TimeSpan LeaseTimeout = TimeSpan.FromMinutes(5);

    // The lease refuses a second request from the process that holds the name, so every concurrent caller in this
    // process, through any sync object, queues here first and one at a time reaches the cross-process lease.
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.Ordinal);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        NewLine = "\n",
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, true) }
    };

    /// <summary>
    ///     Computes the unique named mutex name for the specified instance root.
    /// </summary>
    /// <param name="instanceRoot">The filesystem root of the instance.</param>
    /// <returns>A mutex name starting with <c>kyber-weave-squad-</c> followed by the canonical root key.</returns>
    public string GetMutexName(string instanceRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceRoot);
        string canonical = paths.Canonicalize(instanceRoot);
        return SquadLeaseNames.ForRoot(SquadPhysicalRootIdentities.KeyOf(canonical));
    }

    /// <summary>
    ///     Synchronizes filesystem links from <paramref name="mainHome" /> into <paramref name="instanceRoot" />.
    /// </summary>
    /// <param name="instanceRoot">The root directory of the harness instance.</param>
    /// <param name="mainHome">The canonical main home directory of the harness.</param>
    /// <param name="row">The catalog row defining instance kind, rules, and exclusions.</param>
    /// <param name="renderedPaths">Paths directly rendered by Squad that must never be linked.</param>
    /// <param name="fileSystem">Filesystem abstraction for creating and inspecting links.</param>
    /// <param name="instanceStateDirectory">Directory where instance state, including <c>links.json</c>, is recorded.</param>
    /// <returns>Result containing active links and any generated warnings.</returns>
    public SquadInstanceLinkSyncResult Sync(
        string instanceRoot,
        string mainHome,
        SquadInstanceRow row,
        IReadOnlySet<string> renderedPaths,
        ISquadLinkFileSystem fileSystem,
        string instanceStateDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(mainHome);
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(renderedPaths);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceStateDirectory);

        if (row.Kind != SquadInstanceKind.HomeReplace) return new SquadInstanceLinkSyncResult([], []);

        string leaseName = GetMutexName(instanceRoot);
        SemaphoreSlim gate = Gates.GetOrAdd(leaseName, static _ => new SemaphoreSlim(1, 1));
        gate.Wait();
        try
        {
            using IDisposable held = lease.Acquire(leaseName, LeaseTimeout);
            return SynchronizeCore(
                instanceRoot,
                mainHome,
                row,
                renderedPaths,
                fileSystem,
                instanceStateDirectory);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    private SquadInstanceLinkSyncResult SynchronizeCore(
        string instanceRoot,
        string mainHome,
        SquadInstanceRow row,
        IReadOnlySet<string> renderedPaths,
        ISquadLinkFileSystem fileSystem,
        string instanceStateDirectory)
    {
        List<SquadLinkRecord> recordedLinks = ReadRecordedLinks(instanceStateDirectory);
        ValidateRecordedLinks(instanceRoot, recordedLinks);
        AdoptPlannedLinks(instanceRoot, instanceStateDirectory, fileSystem, recordedLinks);

        List<SquadLinkRecord> mainListing = EnumerateMainHome(mainHome, renderedPaths, row.ExtraLinks);
        List<string> instanceListing = EnumerateInstanceRoot(instanceRoot);

        IReadOnlyList<SquadLinkAction> actions = SquadInstanceLinkPlanner.Plan(
            mainListing,
            renderedPaths,
            row,
            recordedLinks,
            instanceListing);

        // 1. Apply Remove actions for stale recorded links whose target in main home no longer exists
        List<string> warnings = [];
        List<SquadLinkRecord> retainedStaleLinks = RemoveStaleLinks(
            instanceRoot,
            actions,
            fileSystem,
            warnings);

        // 2. Record warnings for unmanaged instance copies kept by planner
        HashSet<string> keptPaths = new(StringComparer.Ordinal);

        foreach (SquadLinkAction.Keep keep in actions.OfType<SquadLinkAction.Keep>())
        {
            keptPaths.Add(NormalizeRelativePath(keep.RelativePath));
            warnings.Add($"Instance copy kept for '{keep.RelativePath}': {keep.Warning}");
        }

        // 3. Split link check for recorded file links
        HashSet<string> differingSplitPaths = new(StringComparer.Ordinal);

        foreach (SquadLinkRecord recorded in recordedLinks)
        {
            if (recorded.Kind != SquadLinkKind.File) continue;

            string linkPath = Path.Combine(instanceRoot, recorded.RelativePath);
            string targetPath = recorded.TargetPath;

            if (!fileSystem.IsLinkTo(linkPath, targetPath))
                if (files.FileExists(linkPath) && files.FileExists(targetPath))
                {
                    if (FilesAreEqual(linkPath, targetPath))
                    {
                        try
                        {
                            files.DeleteFile(linkPath);
                            fileSystem.CreateFileLink(linkPath, targetPath);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                                       or SquadLinkException)
                        {
                            warnings.Add($"Failed to re-link split file '{recorded.RelativePath}': {ex.Message}");
                        }
                    }
                    else
                    {
                        differingSplitPaths.Add(NormalizeRelativePath(recorded.RelativePath));
                        warnings.Add($"Split link differing for '{recorded.RelativePath}'. Both copies kept.");
                    }
                }
        }

        // 4. Apply Add actions
        List<SquadLinkRecord> activeLinks = [];
        WritePlannedLinks(
            instanceStateDirectory,
            [.. actions.OfType<SquadLinkAction.Add>()
                .Select(add => add.Record)
                .Where(record =>
                    !differingSplitPaths.Contains(NormalizeRelativePath(record.RelativePath)) &&
                    !keptPaths.Contains(NormalizeRelativePath(record.RelativePath)) &&
                    !fileSystem.IsLinkTo(Path.Combine(instanceRoot, record.RelativePath), record.TargetPath) &&
                    (fileSystem.IsLink(Path.Combine(instanceRoot, record.RelativePath)) ||
                     !PathHoldsRealCopy(Path.Combine(instanceRoot, record.RelativePath), fileSystem)))]);

        foreach (SquadLinkAction.Add add in actions.OfType<SquadLinkAction.Add>())
        {
            SquadLinkRecord record = add.Record;
            string normRelative = NormalizeRelativePath(record.RelativePath);

            if (differingSplitPaths.Contains(normRelative)) continue;

            if (keptPaths.Contains(normRelative)) continue;

            string linkPath = Path.Combine(instanceRoot, record.RelativePath);
            string targetPath = record.TargetPath;

            if (fileSystem.IsLinkTo(linkPath, targetPath))
            {
                activeLinks.Add(record);
                continue;
            }

            if (record.Kind == SquadLinkKind.Directory)
                try
                {
                    if (KeepRealCopy(linkPath, fileSystem, record, warnings)) continue;

                    if (fileSystem.IsLink(linkPath)) fileSystem.DeleteTreeNoFollow(linkPath);

                    EnsureDirectoryExists(Path.GetDirectoryName(linkPath));
                    fileSystem.CreateFolderLink(linkPath, targetPath);
                    activeLinks.Add(record);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SquadLinkException)
                {
                    warnings.Add($"Failed to create directory link for '{record.RelativePath}': {ex.Message}");
                }
            else
                try
                {
                    if (KeepRealCopy(linkPath, fileSystem, record, warnings)) continue;

                    if (fileSystem.IsLink(linkPath)) files.DeleteFile(linkPath);

                    EnsureDirectoryExists(Path.GetDirectoryName(linkPath));
                    fileSystem.CreateFileLink(linkPath, targetPath);
                    activeLinks.Add(record);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SquadLinkException)
                {
                    warnings.Add($"Failed to create file link for '{record.RelativePath}': {ex.Message}");
                }
        }

        activeLinks.AddRange(retainedStaleLinks);

        List<SquadLinkRecord> sortedLinks = activeLinks
            .OrderBy(l => l.RelativePath, StringComparer.Ordinal)
            .ToList();

        WriteLinksJson(instanceStateDirectory, sortedLinks);
        DeletePlannedLinks(instanceStateDirectory);

        return new SquadInstanceLinkSyncResult(sortedLinks, warnings);
    }

    private List<SquadLinkRecord> RemoveStaleLinks(
        string instanceRoot,
        IReadOnlyList<SquadLinkAction> actions,
        ISquadLinkFileSystem fileSystem,
        List<string> warnings)
    {
        List<SquadLinkRecord> retainedStaleLinks = [];

        foreach (SquadLinkAction.Remove remove in actions.OfType<SquadLinkAction.Remove>())
        {
            string linkPath = Path.Combine(instanceRoot, remove.Record.RelativePath);
            try
            {
                if (fileSystem.IsLink(linkPath))
                {
                    if (remove.Record.Kind == SquadLinkKind.Directory)
                        fileSystem.DeleteTreeNoFollow(linkPath);
                    else
                        files.DeleteFile(linkPath);
                }
                else if (files.FileExists(linkPath) || files.DirectoryExists(linkPath))
                {
                    // The harness or the person replaced the link with a real copy; it may be the only one.
                    warnings.Add($"Recorded link '{remove.Record.RelativePath}' is now the instance's own copy and was kept.");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warnings.Add($"Failed to remove stale link '{remove.Record.RelativePath}': {ex.Message}");
                retainedStaleLinks.Add(remove.Record);
            }
        }

        return retainedStaleLinks;
    }

    private bool PathHoldsRealCopy(string path, ISquadLinkFileSystem fileSystem) =>
        !fileSystem.IsLink(path) && (files.FileExists(path) || files.DirectoryExists(path));

    /// <summary>
    /// A path that is still a link may be replaced; anything else there is a real copy the sync did not make, so it is kept,
    /// reported, and left out of the recorded links.
    /// </summary>
    private bool KeepRealCopy(string linkPath, ISquadLinkFileSystem fileSystem, SquadLinkRecord record, List<string> warnings)
    {
        if (!PathHoldsRealCopy(linkPath, fileSystem)) return false;

        warnings.Add($"Instance copy kept for '{record.RelativePath}': a real copy replaced the recorded link.");
        return true;
    }

    private string PlannedLinksPath(string instanceStateDirectory) =>
        Path.Combine(instanceStateDirectory, PlannedLinksFileName);

    /// <summary>
    /// Writes the links about to be created, before the first one is. A stop after some links exist and before
    /// <c>links.json</c> names them leaves this file as the proof they are the sync's own.
    /// </summary>
    private void WritePlannedLinks(string instanceStateDirectory, IReadOnlyList<SquadLinkRecord> planned)
    {
        if (planned.Count == 0) return;

        EnsureDirectoryExists(instanceStateDirectory);
        string text = JsonSerializer.Serialize(planned, JsonOptions) + "\n";
        files.WriteAllBytesAtomic(
            PlannedLinksPath(instanceStateDirectory),
            new UTF8Encoding(false).GetBytes(text),
            SquadTransaction.SyncToDisk);
    }

    private void DeletePlannedLinks(string instanceStateDirectory)
    {
        string path = PlannedLinksPath(instanceStateDirectory);
        try
        {
            if (files.FileExists(path)) files.DeleteFile(path);
        }
        // slopwatch-ignore: SW003 leftover planned-links record is rechecked by the next sync before adoption
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover record only lists links the next sync checks again before adopting any.
        }
    }

    /// <summary>
    /// Treats a planned link that exists on disk as recorded, so a stop before <c>links.json</c> was written does not turn
    /// the sync's own links into copies it keeps forever. Only a link that points at the planned target is adopted: a
    /// regular file or a link elsewhere at the same path is still the person's own and is kept with a warning.
    /// </summary>
    private void AdoptPlannedLinks(
        string instanceRoot,
        string instanceStateDirectory,
        ISquadLinkFileSystem fileSystem,
        List<SquadLinkRecord> recordedLinks)
    {
        string path = PlannedLinksPath(instanceStateDirectory);
        if (!files.FileExists(path)) return;

        List<SquadLinkRecord>? planned;
        try
        {
            planned = JsonSerializer.Deserialize<List<SquadLinkRecord>>(files.ReadAllText(path), JsonOptions);
        }
        catch (JsonException)
        {
            return;
        }

        if (planned is null || planned.Any(r => r is null || r.RelativePath is null || r.TargetPath is null)) return;

        HashSet<string> known = new(recordedLinks.Select(r => NormalizeRelativePath(r.RelativePath)), StringComparer.Ordinal);
        List<SquadLinkRecord> candidates = [.. planned.Where(r => !string.IsNullOrWhiteSpace(r.RelativePath))];
        try
        {
            ValidateRecordedLinks(instanceRoot, candidates);
        }
        catch (InvalidDataException)
        {
            return;
        }

        foreach (SquadLinkRecord record in candidates)
        {
            if (known.Contains(NormalizeRelativePath(record.RelativePath))) continue;

            if (fileSystem.IsLinkTo(Path.Combine(instanceRoot, record.RelativePath), record.TargetPath))
            {
                recordedLinks.Add(record);
                known.Add(NormalizeRelativePath(record.RelativePath));
            }
        }
    }

    private void ValidateRecordedLinks(string instanceRoot, IReadOnlyList<SquadLinkRecord> recordedLinks)
    {
        string canonicalRoot = FullPath(instanceRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        StringComparison comparison = environment.OperatingSystem == OperatingSystemKind.Windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        foreach (SquadLinkRecord record in recordedLinks)
        {
            if (string.IsNullOrWhiteSpace(record.RelativePath))
                throw new InvalidDataException("Recorded link relative path is empty or whitespace.");

            if (Path.IsPathRooted(record.RelativePath))
                throw new InvalidDataException($"Recorded link relative path '{record.RelativePath}' is rooted and escapes instance root.");

            string normalized = record.RelativePath.Replace('\\', '/');
            string[] segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Any(s => s == ".."))
                throw new InvalidDataException($"Recorded link relative path '{record.RelativePath}' contains directory traversal segments.");

            string fullPath = FullPath(Path.Combine(instanceRoot, record.RelativePath));
            if (!fullPath.StartsWith(canonicalRoot, comparison))
                throw new InvalidDataException($"Recorded link relative path '{record.RelativePath}' escapes instance root '{instanceRoot}'.");
        }
    }

    private List<SquadLinkRecord> ReadRecordedLinks(string instanceStateDirectory)
    {
        string linksJsonPath = Path.Combine(instanceStateDirectory, "links.json");
        if (!files.FileExists(linksJsonPath)) return [];

        try
        {
            string json = files.ReadAllText(linksJsonPath);
            List<SquadLinkRecord>? deserialized = JsonSerializer.Deserialize<List<SquadLinkRecord>>(json, JsonOptions);
            return deserialized ?? throw new InvalidDataException($"Corrupt instance link state file '{linksJsonPath}'.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Corrupt instance link state file '{linksJsonPath}'.", ex);
        }
    }

    private void WriteLinksJson(string instanceStateDirectory, IReadOnlyList<SquadLinkRecord> links)
    {
        EnsureDirectoryExists(instanceStateDirectory);
        string text = JsonSerializer.Serialize(links, JsonOptions) + "\n";
        string targetPath = Path.Combine(instanceStateDirectory, "links.json");
        files.WriteAllBytesAtomic(targetPath, new UTF8Encoding(false).GetBytes(text), SquadTransaction.SyncToDisk);
    }

    private List<SquadLinkRecord> EnumerateMainHome(
        string mainHome,
        IReadOnlySet<string> renderedPaths,
        IReadOnlyList<string> extraLinks)
    {
        List<SquadLinkRecord> records = [];
        if (!files.DirectoryExists(mainHome)) return records;

        HashSet<string> interestingPrefixes = new(StringComparer.Ordinal);
        foreach (string path in renderedPaths)
        {
            string norm = path.Replace('\\', '/').Trim('/');
            int slash = norm.LastIndexOf('/');
            while (slash > 0)
            {
                interestingPrefixes.Add(norm[..slash]);
                slash = norm.LastIndexOf('/', slash - 1);
            }
        }

        foreach (string extra in extraLinks)
        {
            string norm = extra.Replace('\\', '/').Trim('/');
            int slash = norm.LastIndexOf('/');
            while (slash > 0)
            {
                interestingPrefixes.Add(norm[..slash]);
                slash = norm.LastIndexOf('/', slash - 1);
            }
        }

        Queue<(string Dir, int Depth)> queue = new();
        queue.Enqueue((mainHome, 0));

        while (queue.Count > 0)
        {
            (string current, int depth) = queue.Dequeue();
            IReadOnlyList<FileSystemEntry> entries;
            try
            {
                entries = [.. files.EnumerateEntries(current)];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (FileSystemEntry entry in entries)
            {
                string relativePath = Path.GetRelativePath(mainHome, entry.Path).Replace('\\', '/');
                string normRel = relativePath.Trim('/');

                if (entry.IsDirectory)
                {
                    records.Add(new SquadLinkRecord(relativePath, SquadLinkKind.Directory, entry.Path));
                    if (depth < 10 &&
                        !entry.IsLink &&
                        interestingPrefixes.Contains(normRel))
                    {
                        queue.Enqueue((entry.Path, depth + 1));
                    }
                }
                else
                {
                    records.Add(new SquadLinkRecord(relativePath, SquadLinkKind.File, entry.Path));
                }
            }
        }

        return records;
    }

    private List<string> EnumerateInstanceRoot(string instanceRoot)
    {
        List<string> results = [];
        if (!files.DirectoryExists(instanceRoot)) return results;

        Queue<(string Dir, int Depth)> queue = new();
        queue.Enqueue((instanceRoot, 0));

        while (queue.Count > 0)
        {
            (string current, int depth) = queue.Dequeue();
            IReadOnlyList<FileSystemEntry> entries;
            try
            {
                entries = [.. files.EnumerateEntries(current)];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (FileSystemEntry entry in entries)
            {
                string relativePath = Path.GetRelativePath(instanceRoot, entry.Path).Replace('\\', '/');
                results.Add(relativePath);
                if (entry.IsDirectory && depth < 10 && !entry.IsLink)
                {
                    queue.Enqueue((entry.Path, depth + 1));
                }
            }
        }

        return results;
    }

    private bool FilesAreEqual(string path1, string path2)
    {
        try
        {
            long length = files.GetLength(path1);
            if (length != files.GetLength(path2)) return false;

            if (length == 0) return true;

            using Stream stream1 = files.OpenRead(path1);
            using Stream stream2 = files.OpenRead(path2);

            Span<byte> buffer1 = stackalloc byte[8192];
            Span<byte> buffer2 = stackalloc byte[8192];

            while (true)
            {
                int bytesRead1 = stream1.Read(buffer1);
                int bytesRead2 = stream2.Read(buffer2);

                if (bytesRead1 != bytesRead2) return false;

                if (bytesRead1 == 0) return true;

                if (!buffer1[..bytesRead1].SequenceEqual(buffer2[..bytesRead2])) return false;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void EnsureDirectoryExists(string? directoryPath)
    {
        if (!string.IsNullOrEmpty(directoryPath) && !files.DirectoryExists(directoryPath))
            try
            {
                files.CreateDirectory(directoryPath);
            }
            // slopwatch-ignore: SW003 pre-create failure surfaces in the following link creation or atomic write
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                           or NotSupportedException)
            {
            }
    }

    private string FullPath(string path) => paths.GetFullPath(path, environment.CurrentDirectory);

    private static string NormalizeRelativePath(string path)
    {
        return path.Replace('\\', '/').Trim('/');
    }
}
