using System.ComponentModel;
using System.Diagnostics;
using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Processes;
using KyberWeave.Data.Processes;
using KyberWeave.Domain.CodeGraph;
using KyberWeave.Domain.Doctor;
using KyberWeave.Kernel.FileSystem;

namespace KyberWeave.Application.Doctor;

/// <summary>
///     Checks and, when the mode allows, prepares the repository's CodeGraph index.
/// </summary>
/// <remarks>
///     <para>
///         Preparation runs <c>codegraph init .</c> when <c>.codegraph/</c> is absent and <c>codegraph sync .</c>
///         otherwise, with the repository root as the working directory. <c>sync</c> is the verb for a live index:
///         <c>init</c> over one throws away work that every later run then pays to rebuild. <c>index</c> is the repair
///         verb, and only the mode that repairs runs it. The root authorises a repository-local init. Nothing is
///         installed, and nothing is ever deleted: a damaged index is reported with a remedy a human runs, because
///         deleting a large index silently would throw that work away.
///     </para>
///     <para>
///         A cross-process lock file, keyed by a hash of the root, serialises concurrent preparation runs. A second
///         run waits for as long as its caller asked and then reports the index busy, rather than racing the first
///         run's writes.
///     </para>
/// </remarks>
public sealed class CodeGraphIndexProvisioner(
    IDoctorFileSystem files,
    ICodeGraphIndexWorkspace workspace,
    IPathResolver paths,
    IProcessEnvironment environment,
    TimeProvider timeProvider) : ICodeGraphProvisioner
{
    /// <summary>The directory name CodeGraph keeps its index in, at the repository root.</summary>
    private const string IndexDirectoryName = CodeGraphIndexRules.IndexDirectoryName;

    /// <summary>The check id the index preparation reports under. Agents branch on it.</summary>
    private const string IndexCheckId = "codegraph.index";

    /// <summary>The check id the restore of the index's own tracked writes reports under.</summary>
    private const string RestoreCheckId = "codegraph.restore";

    /// <summary>The check id the explore proof reports under.</summary>
    private const string ExploreCheckId = "codegraph.explore";

    /// <summary>The check id the minimum-version check reports under.</summary>
    private const string VersionCheckId = "codegraph.version";

    /// <summary>The oldest <c>codegraph</c> the narrow code tools are written against.</summary>
    private static readonly Version MinimumCodeGraphVersion = new(1, 6, 0);

    /// <summary>The fix shared by the binary and version checks: install the CLI on PATH.</summary>
    private const string InstallFix =
        "install the codegraph CLI so that 'codegraph' is on PATH, then run: kyber-weave doctor --check";

    /// <summary>Creates the index. The right verb only when there is none.</summary>
    private const string InitVerb = "init";

    /// <summary>Brings an existing index up to date. The right verb whenever <c>.codegraph/</c> exists.</summary>
    private const string SyncVerb = "sync";

    /// <summary>Rebuilds the index from scratch. The repair step, never the routine one.</summary>
    private const string IndexVerb = "index";

    /// <summary>Answers a structural question, which is how the ensure run proves the index is readable.</summary>
    private const string ExploreVerb = "explore";

    /// <summary>
    ///     The query the ensure run explores.
    /// </summary>
    /// <remarks>
    ///     Any question proves the same thing — that the index answers at all — and this one is also what the docs
    ///     probe asks, so both halves of the tool test exercise the same shape of call.
    /// </remarks>
    private const string ExploreQuery = "README";

    /// <summary>The <c>doctor</c> option a provision remedy names.</summary>
    private const string ProvisionFlag = "provision";

    /// <summary>The <c>doctor</c> option an ensure remedy names.</summary>
    private const string EnsureFlag = "ensure";

    /// <summary>Runs the CodeGraph checks without blocking a thread, preparing the index in every mode except <see cref="DoctorMode.Check"/>.</summary>
    /// <param name="root">The resolved repository root.</param>
    /// <param name="mode">The run's mode.</param>
    /// <param name="options">The budgets and the CodeGraph executable name.</param>
    /// <param name="executor">Runs the CodeGraph child. Production passes an executor bounded by the index timeout.</param>
    /// <param name="lockDirectory">Where the lock file lives.</param>
    /// <param name="restore">Which tracked files an ensure run restores after writing them.</param>
    /// <param name="cancellationToken">Cancels the index and git children.</param>
    public async Task<CodeGraphOutcome> RunAsync(
        string root,
        DoctorMode mode,
        DoctorOptions options,
        IProcessRunner executor,
        string lockDirectory,
        CodeGraphRestore restore = CodeGraphRestore.AllWrittenFiles,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(executor);

        List<DoctorCheck> checks = [];

        (bool found, bool missing, string? binaryReason, string? version) =
            await DetectBinaryAsync(options, executor, cancellationToken).ConfigureAwait(false);
        if (!found)
        {
            checks.Add(new DoctorCheck("codegraph.binary", false, binaryReason, InstallFix));
            return new CodeGraphOutcome(checks, BinaryMissing: missing);
        }

        checks.Add(new DoctorCheck("codegraph.binary", true, "found on PATH", null));
        checks.Add(VersionCheck(version));

        string indexDirectory = Path.Combine(root, IndexDirectoryName);

        if (mode == DoctorMode.Check)
        {
            checks.Add(CheckIndex(indexDirectory, files.DirectoryExists(indexDirectory)));
            return new CodeGraphOutcome(checks, BinaryMissing: false);
        }

        if (mode == DoctorMode.Ensure)
        {
            (List<DoctorCheck> ensured, bool initialised) = await EnsureAsync(
                root,
                indexDirectory,
                options,
                executor,
                lockDirectory,
                restore,
                cancellationToken).ConfigureAwait(false);
            checks.AddRange(ensured);
            return new CodeGraphOutcome(checks, BinaryMissing: false, initialised);
        }

        checks.Add(await ProvisionAsync(root, options, executor, lockDirectory, options.IndexTimeout, cancellationToken).ConfigureAwait(false));
        return new CodeGraphOutcome(checks, BinaryMissing: false);
    }

    /// <summary>
    ///     Brings the index up to date under the cross-process lock without blocking a thread: <c>codegraph init</c> when
    ///     <c>.codegraph/</c> is absent and <c>codegraph sync</c> otherwise.
    /// </summary>
    /// <param name="root">The repository root, which is also the child's working directory.</param>
    /// <param name="options">The CodeGraph executable and index budget.</param>
    /// <param name="executor">Runs the CodeGraph child.</param>
    /// <param name="lockDirectory">Where the lock file lives.</param>
    /// <param name="lockWait">How long to wait for a lock another run holds. Zero tries once and reports the index busy.</param>
    /// <param name="cancellationToken">Cancels the lock wait and the child.</param>
    /// <returns>The <c>codegraph.index</c> check.</returns>
    public async Task<DoctorCheck> ProvisionAsync(
        string root,
        DoctorOptions options,
        IProcessRunner executor,
        string lockDirectory,
        TimeSpan lockWait,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(executor);
        ArgumentException.ThrowIfNullOrWhiteSpace(lockDirectory);

        CodeGraphIndexLockAttempt attempt = await workspace.TryAcquireLockAsync(
            CodeGraphIndexRules.LockPathFor(paths.GetFullPath(root, environment.CurrentDirectory), lockDirectory),
            lockWait,
            cancellationToken).ConfigureAwait(false);
        using IDisposable? lockFile = attempt.Lock;
        if (lockFile is null)
            return LockRefused(attempt.Failure, ProvisionFlag);

        string indexDirectory = Path.Combine(root, IndexDirectoryName);
        if (files.DirectoryExists(indexDirectory) && !workspace.IsWritable(indexDirectory))
            return Unwritable();

        // Verb choice follows the directory's presence as it stands now, not as it stood before the lock:
        // a concurrent run may have created the index while this one waited, and re-running init over an
        // existing directory would be the wrong verb. Both run from the root so the index lands there.
        string verb = files.DirectoryExists(indexDirectory) ? SyncVerb : InitVerb;
        ChildRun prepared = await PrepareIndexAsync(root, verb, options, executor, cancellationToken).ConfigureAwait(false);
        return VerbCheck(prepared, options, IndexCheckId, ProvisionFlag);
    }

    /// <summary>
    ///     Runs the chosen verb, then <c>codegraph init</c> if CodeGraph says this folder was never set up.
    /// </summary>
    /// <remarks>
    ///     The folder's presence does not prove an index exists: a repository can commit
    ///     <c>.codegraph/.gitignore</c>, so a new worktree has the folder and no index. <c>sync</c> and
    ///     <c>index</c> both refuse that, and only <c>init</c> can fix it.
    /// </remarks>
    private static async Task<ChildRun> PrepareIndexAsync(
        string root,
        string verb,
        DoctorOptions options,
        IProcessRunner executor,
        CancellationToken cancellationToken)
    {
        ChildRun run = await RunChildAsync(root, verb, options, executor, ".", cancellationToken).ConfigureAwait(false);
        return run.NotInitialised && verb != InitVerb
            ? await RunChildAsync(root, InitVerb, options, executor, ".", cancellationToken).ConfigureAwait(false)
            : run;
    }

    /// <summary>
    ///     Leaves the index usable, which is the index half of <c>doctor --ensure</c>: refresh or create it, undo any
    ///     tracked edit the preparation wrote, then prove it answers with one <c>codegraph explore</c>.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A failed step is repaired once with <c>codegraph index</c> and retried once. One repair is enough for the
    ///         transient index damage this exists for; a loop would turn a genuinely broken CodeGraph into a slow hang
    ///         instead of a stop, and no retry at all would give up on an index left stale by an interrupted run.
    ///     </para>
    ///     <para>
    ///         A sync that fails only because CodeGraph's own lock is held is not a failed step. The index is healthy
    ///         and another process is writing it, so the sync is retried after each of
    ///         <see cref="DoctorOptions.HeldLockRetryPauses"/> and, if the lock is still held, the check passes with a
    ///         warning and the index on disk is proved as it stands. It is never repaired: <c>codegraph index</c> run
    ///         against a held lock exits 1 and leaves the database empty (measured on CodeGraph 1.6.2). For the same
    ///         reason no repair runs while the lock is held, whatever failed.
    ///     </para>
    /// </remarks>
    private async Task<(List<DoctorCheck> Checks, bool Initialised)> EnsureAsync(
        string root,
        string indexDirectory,
        DoctorOptions options,
        IProcessRunner executor,
        string lockDirectory,
        CodeGraphRestore restore,
        CancellationToken cancellationToken)
    {
        List<DoctorCheck> checks = [];
        bool initialised = false;

        CodeGraphIndexLockAttempt attempt = await workspace.TryAcquireLockAsync(
            CodeGraphIndexRules.LockPathFor(paths.GetFullPath(root, environment.CurrentDirectory), lockDirectory),
            options.IndexTimeout,
            cancellationToken).ConfigureAwait(false);
        using IDisposable? lockFile = attempt.Lock;
        if (lockFile is null)
        {
            checks.Add(LockRefused(attempt.Failure, EnsureFlag));
            return (checks, initialised);
        }

        // The tracked files already modified before this run, sampled after acquiring the lock so
        // that operator edits made while waiting on another run are never rewound.
        HashSet<string>? dirtyBefore = await TrackedChangesAsync(root, executor, options.IndexTimeout, cancellationToken).ConfigureAwait(false);

        if (files.DirectoryExists(indexDirectory) && !workspace.IsWritable(indexDirectory))
        {
            checks.Add(Unwritable());
            return (checks, initialised);
        }

        // Verb choice follows the directory as it stands inside the lock, for the same reason Provision re-derives it.
        string verb = files.DirectoryExists(indexDirectory) ? SyncVerb : InitVerb;
        ChildRun prepared = await PrepareIndexAsync(root, verb, options, executor, cancellationToken).ConfigureAwait(false);
        foreach (TimeSpan pause in options.HeldLockRetryPauses)
        {
            if (!FoundIndexLockHeld(prepared, options))
                break;

            await Task.Delay(pause, timeProvider, cancellationToken).ConfigureAwait(false);
            prepared = await PrepareIndexAsync(root, verb, options, executor, cancellationToken).ConfigureAwait(false);
        }

        bool initRan = prepared.Verb == InitVerb;
        ChildRun? repair = null;
        if (!prepared.Ok && !prepared.NotInitialised && !FoundIndexLockHeld(prepared, options))
            repair = await RepairAsync(root, indexDirectory, options, executor, cancellationToken).ConfigureAwait(false);
        if (repair is { } repaired)
        {
            prepared = repaired.Ok
                ? await PrepareIndexAsync(root, files.DirectoryExists(indexDirectory) ? SyncVerb : InitVerb, options, executor, cancellationToken).ConfigureAwait(false)
                : repaired;
            initRan |= prepared.Verb == InitVerb;
        }

        bool lockHeld = FoundIndexLockHeld(prepared, options);
        initialised = prepared.Ok && prepared.Verb == InitVerb;
        checks.Add(lockHeld ? IndexLockHeldWarning() : VerbCheck(prepared, options, IndexCheckId, EnsureFlag));

        // Only init rewrites tracked files, so only an init leaves something of this run's own to undo. After a sync
        // or a repair, passed or failed, a newly dirty file is someone else's edit in this tree, and restoring it
        // would revert their work: a review syncs a tree others may be in.
        if (initRan && await RestoreWrittenAsync(root, dirtyBefore, executor, restore, options.IndexTimeout, cancellationToken).ConfigureAwait(false) is { } restoreCheck)
            checks.Add(restoreCheck);

        // A repair already ran, and one is the whole budget. Proving an index that could not be prepared would report
        // the same breakage twice and pay a second child run for it. A held lock is not breakage: the index on disk
        // is the one to prove.
        if (!prepared.Ok && !lockHeld)
            return (checks, initialised);

        // D22: one explore call, not a retrieval loop. It proves the index answers; a second query would make every
        // worker start pay for another index read, which is the cost this command exists to reduce.
        ChildRun proof = await RunChildAsync(root, ExploreVerb, options, executor, ExploreQuery, cancellationToken).ConfigureAwait(false);
        if (!proof.Ok)
        {
            ChildRun? proofRepair = await RepairAsync(root, indexDirectory, options, executor, cancellationToken).ConfigureAwait(false);
            if (proofRepair is { } repairedProof)
            {
                proof = repairedProof.Ok
                    ? await RunChildAsync(root, ExploreVerb, options, executor, ExploreQuery, cancellationToken).ConfigureAwait(false)
                    : repairedProof;
            }
        }

        checks.Add(VerbCheck(proof, options, ExploreCheckId, EnsureFlag));
        return (checks, initialised);
    }

    /// <summary>
    ///     Rebuilds the index with <c>codegraph index</c>, unless CodeGraph's own lock is held.
    /// </summary>
    /// <returns>The rebuild's run, or null when it was not started because another live process holds the lock.</returns>
    private async Task<ChildRun?> RepairAsync(
        string root,
        string indexDirectory,
        DoctorOptions options,
        IProcessRunner executor,
        CancellationToken cancellationToken) =>
        workspace.IsCodeGraphLockHeld(indexDirectory)
            ? null
            : await RunChildAsync(root, IndexVerb, options, executor, ".", cancellationToken).ConfigureAwait(false);

    /// <summary>Whether a run is a sync that failed only because CodeGraph's own index lock is held.</summary>
    private static bool FoundIndexLockHeld(ChildRun run, DoctorOptions options) =>
        !run.Ok && CodeGraphIndexRules.IsIndexLockHeld(VerbCheck(run, options, IndexCheckId, EnsureFlag));

    /// <summary>The passing <c>codegraph.index</c> check an ensure run reports when every sync found the lock held.</summary>
    private static DoctorCheck IndexLockHeldWarning() => new(
        IndexCheckId,
        true,
        "warning: codegraph sync found CodeGraph's own index lock held by another process (its server, its file "
        + "watcher, or another sync); the index on disk is used as it stands and was not rebuilt",
        null);

    /// <summary>
    ///     Detects the binary by running its version probe. A start failure means the file is not on PATH, which is
    ///     the case that needs the user's approval; any other failure is a broken binary, not a missing one.
    /// </summary>
    /// <returns>Whether the binary was found, whether it is the missing-on-PATH case, the failure reason, and the
    /// version text the probe printed.</returns>
    private static async Task<(bool Found, bool Missing, string? Reason, string? Version)> DetectBinaryAsync(
        DoctorOptions options,
        IProcessRunner executor,
        CancellationToken cancellationToken)
    {
        try
        {
            ProcessResult result = await executor.RunAsync(
                StartInfo(options.CodeGraphExecutable, null, "--version"),
                string.Empty,
                options.IndexTimeout,
                cancellationToken).ConfigureAwait(false);
            if (result.ExitCode == 0)
                return (true, false, null, FirstLine(result.StandardOutput));

            // The file exists and runs, but cannot report its version. That is a broken binary, not an absent one:
            // installing it is not the remedy, so this is an ordinary failure and not the exit-3 approval path.
            string detail = FirstLine(result.StandardError) ?? FirstLine(result.StandardOutput) ?? "no output";
            return (false, false, $"'{options.CodeGraphExecutable} --version' exited {result.ExitCode}: {detail}", null);
        }
        catch (Win32Exception)
        {
            return (false, true, $"'{options.CodeGraphExecutable}' is not on PATH", null);
        }
        catch (TimeoutException)
        {
            return (false, false, $"'{options.CodeGraphExecutable} --version' did not finish", null);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            // Starting a process can fail for reasons other than "not found", and the doctor reports rather than
            // throws. Only the Win32Exception above means the user has to decide whether to install it.
            return (false, false, $"'{options.CodeGraphExecutable}' could not be run to report its version", null);
        }
    }

    /// <summary>
    ///     The <c>codegraph.version</c> check. A version at or above <see cref="MinimumCodeGraphVersion"/> passes.
    ///     An older one, or output with no version in it, passes with a warning that names the upgrade: only the
    ///     kw-docs code tools need that version, so it never blocks the index, a run start or the docs gates.
    /// </summary>
    private static DoctorCheck VersionCheck(string? reported)
    {
        if (TryParseVersion(reported, out Version? version) && version >= MinimumCodeGraphVersion)
            return new DoctorCheck(VersionCheckId, true, $"codegraph {version}", null);

        string reason = version is null
            ? $"could not read a version from 'codegraph --version': {reported ?? "no output"}"
            : $"codegraph {version} is older than the required {MinimumCodeGraphVersion}";
        return new DoctorCheck(
            VersionCheckId,
            true,
            $"warning: {reason}; the kw-docs code tools need {MinimumCodeGraphVersion} or newer: {InstallFix}",
            null);
    }

    /// <summary>Reads the first three-component version in the probe's output; <c>1.6.2</c> and <c>codegraph 1.6.2</c> both parse.</summary>
    private static bool TryParseVersion(string? text, out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        foreach (string token in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = token.TrimStart('v', 'V');
            if (candidate.Count(character => character == '.') < 2)
                continue;

            if (Version.TryParse(candidate, out Version? parsed))
            {
                version = parsed;
                return true;
            }
        }

        return false;
    }

    private DoctorCheck CheckIndex(string indexDirectory, bool present)
    {
        if (!present)
            return new DoctorCheck(
                IndexCheckId,
                false,
                "no CodeGraph index at .codegraph/",
                "kyber-weave doctor --provision");

        if (!workspace.IsWritable(indexDirectory))
            return Unwritable();

        return new DoctorCheck(IndexCheckId, true, "index present at .codegraph/", null);
    }

    private static async Task<DoctorCheck?> RestoreWrittenAsync(
        string root,
        HashSet<string>? dirtyBefore,
        IProcessRunner executor,
        CodeGraphRestore restore,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        if (dirtyBefore is null)
            return null;

        HashSet<string>? dirtyAfter = await TrackedChangesAsync(root, executor, timeout, cancellationToken).ConfigureAwait(false);
        if (dirtyAfter is null)
            return null;

        List<string> written = [];
        foreach (string path in dirtyAfter)
        {
            if (!dirtyBefore.Contains(path))
                written.Add(path);
        }

        if (written.Count == 0)
            return null;

        written.Sort(StringComparer.Ordinal);

        if (restore == CodeGraphRestore.InitConfigFilesOnly)
            return await RestoreInitConfigFilesAsync(root, written, executor, timeout, cancellationToken).ConfigureAwait(false);

        List<string> failed = [];
        foreach (string path in written)
        {
            if (!await RestoreOneAsync(root, path, executor, timeout, cancellationToken).ConfigureAwait(false))
                failed.Add(path);
        }

        return failed.Count == 0
            ? new DoctorCheck(
                RestoreCheckId,
                true,
                $"restored the tracked files the index wrote: {string.Join(", ", written)}",
                null)
            : RestoreFailure(failed);
    }

    private static async Task<DoctorCheck> RestoreInitConfigFilesAsync(
        string root,
        List<string> written,
        IProcessRunner executor,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        List<string> toRestore = written.Where(path => CodeGraphIndexRules.InitConfigFiles.Contains(path, StringComparer.Ordinal)).ToList();
        List<string> leftAlone = written.Where(path => !toRestore.Contains(path, StringComparer.Ordinal)).ToList();

        List<string> failed = [];
        foreach (string path in toRestore)
        {
            if (!await RestoreOneAsync(root, path, executor, timeout, cancellationToken).ConfigureAwait(false))
                failed.Add(path);
        }
        if (failed.Count > 0)
            return RestoreFailure(failed);

        List<string> parts = [];
        if (toRestore.Count > 0)
            parts.Add($"restored the tracked files the index wrote: {string.Join(", ", toRestore)}");
        if (leftAlone.Count > 0)
            parts.Add($"left alone, not written by codegraph init: {string.Join(", ", leftAlone)}");

        return new DoctorCheck(RestoreCheckId, true, string.Join("; ", parts), null);
    }

    /// <summary>The failing <c>codegraph.restore</c> check for files that could not be restored, with the command that restores them by hand.</summary>
    private static string QuoteShellPath(string path) =>
        CodeGraphIndexRules.QuoteShellPath(path, OperatingSystem.IsWindows());

    private static DoctorCheck RestoreFailure(List<string> failed) =>
        new(
            RestoreCheckId,
            false,
            $"the index wrote tracked files that could not be restored: {string.Join(", ", failed)}",
            $"git restore --source=HEAD --staged --worktree -- {string.Join(' ', failed.Select(QuoteShellPath))}");

    private static async Task<bool> RestoreOneAsync(
        string root,
        string path,
        IProcessRunner executor,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        try
        {
            ProcessResult result = await executor.RunAsync(
                StartInfo("git", root, "-c", "core.fsmonitor=false", "restore", "--source=HEAD", "--staged", "--worktree", "--", path),
                string.Empty,
                timeout,
                cancellationToken).ConfigureAwait(false);
            return result.ExitCode == 0;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static async Task<HashSet<string>?> TrackedChangesAsync(
        string root,
        IProcessRunner executor,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        try
        {
            ProcessResult result = await executor.RunAsync(
                StartInfo("git", root, "-c", "core.fsmonitor=false", "status", "--porcelain", "-uno"),
                string.Empty,
                timeout,
                cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
                return null;

            HashSet<string> paths = new(StringComparer.Ordinal);
            foreach (string line in result.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                // Porcelain v1 is two status columns, a space, then the path. Anything shorter than that is not an
                // entry this code can name, and naming a fragment would restore a path that does not exist.
                if (line.Length <= 3)
                    continue;

                string path = line[3..].Trim().Trim('"');

                // A rename reports both paths; the one to restore is the one that exists now.
                int arrow = path.IndexOf(" -> ", StringComparison.Ordinal);
                if (arrow >= 0)
                    path = path[(arrow + 4)..].Trim().Trim('"');

                if (path.Length > 0)
                    paths.Add(path);
            }

            return paths;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or TimeoutException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Runs one CodeGraph verb from the root and records what the check line needs to know about it.</summary>
    private static async Task<ChildRun> RunChildAsync(
        string root,
        string verb,
        DoctorOptions options,
        IProcessRunner executor,
        string subject,
        CancellationToken cancellationToken)
    {
        try
        {
            ProcessResult result = await executor.RunAsync(
                StartInfo(options.CodeGraphExecutable, root, verb, subject),
                string.Empty,
                options.IndexTimeout,
                cancellationToken).ConfigureAwait(false);
            if (result.ExitCode == 0)
                return new ChildRun(verb, subject, ChildRunFailure.None, 0, null, Corrupt: false);

            string detail = FirstLine(result.StandardError) ?? FirstLine(result.StandardOutput) ?? "no output";
            return new ChildRun(verb, subject, ChildRunFailure.Exited, result.ExitCode, detail, IsCorrupt(result))
            {
                NotInitialised = (result.StandardError + "\n" + result.StandardOutput)
                    .Contains("CodeGraph not initialized", StringComparison.OrdinalIgnoreCase)
            };
        }
        catch (TimeoutException)
        {
            return new ChildRun(verb, subject, ChildRunFailure.TimedOut, 0, null, Corrupt: false);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            // The binary resolved a moment ago in DetectBinary, so a start failure here is a race with the
            // environment rather than a missing prerequisite. Report it as a failed check.
            return new ChildRun(verb, subject, ChildRunFailure.CouldNotStart, 0, null, Corrupt: false);
        }
    }

    /// <summary>
    ///     The fix for an index doctor cannot use. <c>git clean</c> removes only untracked and ignored files, so a
    ///     tracked file such as a committed <c>.codegraph/.gitignore</c> survives, which deleting the folder would not.
    /// </summary>
    private const string ClearIndexFix = "git clean -fdx -- .codegraph and run kyber-weave doctor";

    /// <summary>Turns one child run into the check line for <paramref name="checkId"/>, with a remedy that runs.</summary>
    private static DoctorCheck VerbCheck(ChildRun run, DoctorOptions options, string checkId, string flag)
    {
        if (run.Ok)
            return new DoctorCheck(checkId, true, $"codegraph {run.Verb} completed", null);

        // The exact argv the remedy prints is the argv that just failed, so a human can re-run it, and the
        // timeout remedy names the doubled budget as a whole second rather than the caller's raw value.
        string command = $"codegraph {run.Verb} {run.Subject}";

        return run.Failure switch
        {
            ChildRunFailure.TimedOut => new DoctorCheck(
                checkId,
                false,
                $"codegraph {run.Verb} exceeded its {options.IndexTimeout.TotalSeconds:0} second limit and was stopped",
                $"kyber-weave doctor --{flag} --index-timeout {RaisedTimeout(options)}"),
            ChildRunFailure.CouldNotStart => new DoctorCheck(checkId, false, $"{command} could not be run", command),
            _ when run.NotInitialised && run.Verb != InitVerb => new DoctorCheck(
                checkId,
                false,
                $"CodeGraph is not set up in this folder, so codegraph {run.Verb} cannot run: {run.Detail}",
                $"codegraph {InitVerb} ."),
            // init itself said the folder is not set up, so re-running init cannot be the fix.
            _ when run.NotInitialised => new DoctorCheck(
                checkId,
                false,
                $"codegraph {InitVerb} ran but CodeGraph still reports this folder is not set up: {run.Detail}",
                $"{ClearIndexFix} --{flag}"),
            _ => run.Corrupt
                ? new DoctorCheck(
                    checkId,
                    false,
                    $"codegraph {run.Verb} reports a damaged index: {run.Detail}",
                    ClearIndexFix)
                : new DoctorCheck(
                    checkId,
                    false,
                    $"codegraph {run.Verb} exited {run.ExitCode}: {run.Detail}",
                    command)
        };
    }

    /// <summary>The timeout the remedy suggests: doubled, in <see cref="long"/> so a large budget cannot wrap.</summary>
    private static long RaisedTimeout(DoctorOptions options)
    {
        long seconds = Math.Max(1L, (long)Math.Ceiling(options.IndexTimeout.TotalSeconds));
        return Math.Min(seconds * 2L, int.MaxValue);
    }

    /// <summary>The check a run reports when another doctor holds the lock, or when the lock path is unusable.</summary>
    private static DoctorCheck LockRefused(string? failure, string flag) =>
        failure is { } reason
            ? new DoctorCheck(IndexCheckId, false, reason, $"kyber-weave doctor --{flag}")
            : new DoctorCheck(
                IndexCheckId,
                false,
                "codegraph.index busy: another doctor is provisioning this repository",
                $"wait for the other kyber-weave doctor run to finish, then re-run: kyber-weave doctor --{flag}");

    private static DoctorCheck Unwritable() => new(
        IndexCheckId,
        false,
        ".codegraph/ is not writable or is owned by another user",
        ClearIndexFix);

    private static bool IsCorrupt(ProcessResult result)
    {
        // Only a recognised index-corruption diagnostic prescribes removing .codegraph/. A bare "corrupt"
        // or "malformed" anywhere in the output is not enough: a healthy index must never be deleted on the
        // strength of a substring in an unrelated error message.
        string text = result.StandardError + "\n" + result.StandardOutput;
        return text.Contains("database disk image is malformed", StringComparison.OrdinalIgnoreCase)
               || text.Contains("file is not a database", StringComparison.OrdinalIgnoreCase)
               || text.Contains("malformed database", StringComparison.OrdinalIgnoreCase)
               || (text.Contains("corrupt", StringComparison.OrdinalIgnoreCase)
                   && text.Contains("index", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The first non-empty line, trimmed and truncated, so a child's output cannot flood a failure line.</summary>
    private static string? FirstLine(string text)
    {
        string? line = text.Split('\n').Select(part => part.Trim()).FirstOrDefault(part => part.Length > 0);
        return line is null ? null : line.Length > 160 ? line[..160] + "..." : line;
    }

    private static ProcessStartInfo StartInfo(string fileName, string? workingDirectory, params string[] arguments)
    {
        ProcessStartInfo startInfo = new(fileName)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = workingDirectory ?? string.Empty
        };
        foreach (string argument in arguments)
            startInfo.ArgumentList.Add(argument);
        return startInfo;
    }

    /// <summary>What one CodeGraph child run leaves behind, so a check line can be built from it.</summary>
    /// <param name="Verb">The verb that ran.</param>
    /// <param name="Subject">The verb's argument, which the remedy reuses verbatim.</param>
    /// <param name="Failure">Why the run did not succeed.</param>
    /// <param name="ExitCode">The child's exit code, meaningful only when <paramref name="Failure"/> is <see cref="ChildRunFailure.Exited"/>.</param>
    /// <param name="Detail">The child's first output line, truncated.</param>
    /// <param name="Corrupt">Whether the output is a recognised index-corruption diagnostic.</param>
    private readonly record struct ChildRun(
        string Verb,
        string Subject,
        ChildRunFailure Failure,
        int ExitCode,
        string? Detail,
        bool Corrupt)
    {
        /// <summary>Whether the child exited zero.</summary>
        public bool Ok => Failure is ChildRunFailure.None;

        /// <summary>Whether the child said CodeGraph was never initialised in this folder.</summary>
        public bool NotInitialised { get; init; }
    }

    /// <summary>Why a CodeGraph child run did not succeed.</summary>
    private enum ChildRunFailure
    {
        /// <summary>The child exited zero.</summary>
        None,

        /// <summary>The child ran and exited non-zero.</summary>
        Exited,

        /// <summary>The child exceeded the index budget and was stopped.</summary>
        TimedOut,

        /// <summary>The child could not be started.</summary>
        CouldNotStart
    }
}
