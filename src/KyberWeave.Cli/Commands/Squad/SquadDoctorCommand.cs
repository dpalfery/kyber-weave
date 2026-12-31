using System.Text.Json;
using KyberWeave.Application.Arbiter;
using KyberWeave.Cli.Commands.Docs;
using KyberWeave.Cli.Commands.Squad.Infrastructure;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Docs.Mcp;
using KyberWeave.Core.FileSystem;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Model;
using KyberWeave.Core.Squad.Release;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Core.Squad.Validation;
using Spectre.Console;
using Spectre.Console.Cli;

namespace KyberWeave.Cli.Commands.Squad;

/// <summary>
///     Diagnoses prerequisites, toolchain availability, and deployment health for Kyber-Squad.
/// </summary>
internal sealed class SquadDoctorCommand : AsyncCommand<SquadDoctorSettings>
{
    private const string ArbiterServer = McpServerNames.Arbiter;

    private readonly ISquadStateStore _stateStore;
    private readonly ISquadStateMigration _migration;
    private readonly ISquadGlobalRootResolver _globalRoots;
    private readonly ISquadRenderer _renderer;
    private readonly IProcessEnvironment _environment;
    private readonly ISquadSourceLocator _sourceLocator;
    private readonly ISquadSourceLoader _sourceLoader;
    private readonly ISquadSkillShadowing _skillShadowing;
    private readonly IDevinImportOverlapInspector _devinOverlap;
    private readonly IZCodeMcpInspector _zcodeMcp;
    private readonly SquadDoctorOptions _options;
    private readonly IFileSystemPathSemantics _pathSemantics;
    private readonly IKyberWeaveConfigRepository _configs;
    private readonly SquadConsole _console;
    private readonly IWritableFileSystem _files;
    private readonly IMcpWiringService _wiring;
    private readonly SquadCommandRoots _roots;
    private readonly SquadDoctorDiagnostics _diagnostics;

    /// <summary>Creates the doctor command over the Squad services the host registers.</summary>
    /// <param name="stateStore">Reads the deployment state.</param>
    /// <param name="migration">Moves legacy state into the home layout.</param>
    /// <param name="globalRoots">Resolves each target's global root.</param>
    /// <param name="renderer">Renders the canonical source to find unmanaged collisions.</param>
    /// <param name="presetStore">Loads the presets the lock names.</param>
    /// <param name="planner">Finds the unmanaged collisions a deployment would cause.</param>
    /// <param name="guidance">Reads the response guidance in effect.</param>
    /// <param name="environment">Reads the environment the render sees.</param>
    /// <param name="sourceLocator">Finds the canonical Squad source in the working directory.</param>
    /// <param name="sourceLoader">Loads and validates the Squad source.</param>
    /// <param name="skillShadowing">Finds project skills that hide an installed squad skill.</param>
    /// <param name="devinOverlap">Finds identities Devin would load twice.</param>
    /// <param name="zcodeMcp">Reads the MCP servers a ZCode installation declares.</param>
    /// <param name="options">The process executor and working directory; the defaults use the real ones.</param>
    /// <param name="pathSemantics">The filesystem's containment and canonical spelling rules.</param>
    /// <param name="configs">Reads the repository configuration the Arbiter probe follows.</param>
    /// <param name="output">Where every line is written.</param>
    /// <param name="files">Reads the deployment state files the checks probe.</param>
    /// <param name="roots">Resolves the target root, migrates legacy state and anchors a global run.</param>
    /// <param name="wiring">Scans for retired MCP server keys.</param>
    public SquadDoctorCommand(
        ISquadStateStore stateStore,
        ISquadStateMigration migration,
        ISquadGlobalRootResolver globalRoots,
        ISquadRenderer renderer,
        ISquadModelPresetStore presetStore,
        ISquadDeploymentPlanner planner,
        ISquadResponseGuidanceStore guidance,
        IProcessEnvironment environment,
        ISquadSourceLocator sourceLocator,
        ISquadSourceLoader sourceLoader,
        ISquadSkillShadowing skillShadowing,
        IDevinImportOverlapInspector devinOverlap,
        IZCodeMcpInspector zcodeMcp,
        SquadDoctorOptions options,
        IFileSystemPathSemantics pathSemantics,
        IKyberWeaveConfigRepository configs,
        SquadConsole output,
        IWritableFileSystem files,
        SquadCommandRoots roots,
        IMcpWiringService wiring,
        IProcessRunner? processRunner = null)
    {
        ArgumentNullException.ThrowIfNull(stateStore);
        ArgumentNullException.ThrowIfNull(migration);
        ArgumentNullException.ThrowIfNull(globalRoots);
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(presetStore);
        ArgumentNullException.ThrowIfNull(planner);
        ArgumentNullException.ThrowIfNull(guidance);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(sourceLocator);
        ArgumentNullException.ThrowIfNull(sourceLoader);
        ArgumentNullException.ThrowIfNull(skillShadowing);
        ArgumentNullException.ThrowIfNull(devinOverlap);
        ArgumentNullException.ThrowIfNull(zcodeMcp);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(pathSemantics);
        ArgumentNullException.ThrowIfNull(configs);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(wiring);
        _stateStore = stateStore;
        _migration = migration;
        _globalRoots = globalRoots;
        _renderer = renderer;
        _environment = environment;
        _sourceLocator = sourceLocator;
        _sourceLoader = sourceLoader;
        _skillShadowing = skillShadowing;
        _devinOverlap = devinOverlap;
        _zcodeMcp = zcodeMcp;
        _options = options;
        _pathSemantics = pathSemantics;
        _configs = configs;
        _console = output;
        _files = files;
        _wiring = wiring;
        _roots = roots;
        _diagnostics = new SquadDoctorDiagnostics(
            stateStore,
            renderer,
            globalRoots,
            presetStore,
            planner,
            guidance,
            environment,
            sourceLoader,
            skillShadowing,
            devinOverlap,
            output,
            files,
            pathSemantics,
            processRunner is null ? null : name => processRunner.FindOnPath(name));
    }

    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(CommandContext context, SquadDoctorSettings settings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);

        // Coalesce the positional path with --path; invalid client input returns exit
        // code 2 before any output or work — the same rule every other squad command
        // applies, because two names for one deployment root are an operator error, not
        // a preference to resolve silently.
        string? effectivePath;
        try
        {
            effectivePath = SquadCommandComposition.CoalesceTargetPath(settings.Path, settings.PathOption);
        }
        catch (ArgumentException ex)
        {
            _console.WriteClientInputError(ex.Message);
            return 2;
        }

        // The named root is the diagnosed root. The unresolved default — "." positional,
        // no --path — is the environment seam's current directory, the process's in
        // production, exactly as before the option existed.
        string targetRoot = effectivePath is null or "."
            ? _options.WorkingDirectory ?? _environment.CurrentDirectory
            : effectivePath;
        string workingDirectory = _roots.ResolveTargetRoot(targetRoot);

        // Doctor reads home-level state, so it resolves the store once. A --global doctor is anchored at the
        // home directory whatever the working directory is, and a path given with it is named and ignored.
        // The anchor resolves as a dry run, so doctor never creates the home directory. Doctor is not read-only:
        // the migration below runs with dryRun: false and may move legacy state into the home.
        ISquadStateStore homeStateStore = _stateStore;
        if (settings.Global) _ = _roots.ResolveGlobalAnchorRoot(homeStateStore, effectivePath, true);

        _console.Ansi.MarkupLine("[bold]Kyber-Squad Doctor[/]");
        _console.Ansi.WriteLine();

        bool hasIssues = false;

        // 1. CLI Version
        string cliVersion = CliAssemblyVersion.Informational(typeof(SquadDoctorCommand).Assembly);
        _console.Ansi.MarkupLine($"  [green]ok[/] CLI Version: [bold]{Markup.Escape(cliVersion)}[/]");

        // 2. Renderer coverage — which of the declared targets can actually install today.
        ReportRendererCoverage();

        // 3. MCP Probe
        if (await ReportMcpProbeAsync(cancellationToken).ConfigureAwait(false))
        {
            hasIssues = true;
        }

        // 3b. Arbiter Probe — when the host enabled the Arbiter or an installed hook runs it. A
        // missing binary or a version that differs from the CLI's is KW-ARB-BIN-001.
        if (await ReportArbiterBinaryAsync(workingDirectory, cancellationToken).ConfigureAwait(false))
        {
            hasIssues = true;
        }

        // 3c. Retired MCP server keys. Read only, and it deliberately does not move the exit code: a
        // leftover is a rename this install has not been asked to make, not a broken prerequisite.
        ReportRetiredMcpKeys(workingDirectory);

        // 4. Canonical Source (Maintainer check - only when inside repository root)
        string? canonicalSourcePath = _sourceLocator.Resolve(workingDirectory);
        bool canonicalSourceValid = false;
        if (canonicalSourcePath is not null)
            try
            {
                SquadSource source = _sourceLoader.Load(canonicalSourcePath);
                _console.Ansi.MarkupLine(
                    $"  [green]ok[/] Canonical source: valid ([grey]{Markup.Escape(source.Manifest.Name)}[/], {source.Agents.Count} agents, {source.Skills.Count} skills)");
                canonicalSourceValid = true;

                if (ReportZCodeMcpConfiguration(source, workingDirectory, settings.Global))
                {
                    hasIssues = true;
                }
            }
            catch (SquadSourceValidationException ex)
            {
                _console.Ansi.MarkupLine(
                    $"  [red]fail[/] Canonical source validation failed: {Markup.Escape(ex.Message)}");
                hasIssues = true;
            }
            // Documented boundary: a failing maintainer check records a red line; the remaining checks still run.
            catch (Exception ex) when (ex is not OutOfMemoryException && ex is not OperationCanceledException)
            {
                _console.Ansi.MarkupLine($"  [red]fail[/] Canonical source loading failed: {Markup.Escape(ex.Message)}");
                hasIssues = true;
            }

        // 5. Devin duplicate imports. Runs without canonical source, because the duplicates it
        // looks for are what an installed workspace holds, not what the source would render.
        _diagnostics.ReportDevinImportOverlap(workingDirectory);

        // 5b. Retired skills. A stale directory at project or user level, or a receipt that
        // still claims one, is a warning, not a failure: the stale copy works.
        _diagnostics.ReportRetiredSkills(workingDirectory, homeStateStore);

        // 5c. Project skills that hide an installed squad skill. A warning: the shadowing copy works,
        // it is just not the one the squad installed.
        _diagnostics.ReportShadowedSkills(workingDirectory, homeStateStore);

        // 6. Home state: the migration the other verbs run, then the registry and any retained in-repo state.
        SquadMigrationReport migration = _roots.EnsureStateMigrated(
            _migration,
            _environment.CurrentDirectory,
            settings.Global ? null : workingDirectory,
            false);
        _console.WriteMigrationNotes(migration, true);
        try
        {
            ReportHomeState(homeStateStore);
        }
        catch (InvalidDataException ex)
        {
            _console.WriteLine(
                $"  [red]fail[/] Squad project registry is unreadable: {Markup.Escape(ex.Message)}");
            hasIssues = true;
        }

        if (_diagnostics.ReportOwnedBlockDrift(workingDirectory, settings.Global))
        {
            hasIssues = true;
        }

        if (settings.Global &&
            await _diagnostics.ReportGlobalCollisionsAsync(workingDirectory, canonicalSourcePath, canonicalSourceValid, cancellationToken)
                .ConfigureAwait(false))
            hasIssues = true;

        _console.Ansi.WriteLine();
        if (hasIssues)
        {
            _console.Ansi.MarkupLine("[red]Doctor found issues with prerequisites or environment.[/]");
            return 1;
        }

        _console.Ansi.MarkupLine("[green]All checked prerequisites and components are healthy.[/]");
        return 0;
    }

    /// <summary>Reports which declared targets have a renderer that can install today.</summary>
    private void ReportRendererCoverage()
    {
        ISquadRenderer renderer = _renderer;
        string[] supported = renderer.SupportedTargets
            .Select(SquadTargetCatalog.GetToken)
            .OrderBy(token => token, StringComparer.Ordinal)
            .ToArray();
        string[] pending = SquadTargetCatalog.All
            .Select(SquadTargetCatalog.GetToken)
            .Except(supported, StringComparer.Ordinal)
            .OrderBy(token => token, StringComparer.Ordinal)
            .ToArray();
        _console.Ansi.MarkupLine(
            $"  [green]ok[/] Renderers available: [bold]{Markup.Escape(string.Join(", ", supported))}[/]");
        if (pending.Length > 0)
            _console.Ansi.MarkupLine(
                $"  [grey]info[/] Not yet implemented: [bold]{Markup.Escape(string.Join(", ", pending))}[/] (see docs/todo/<target>.md)");
    }

    /// <summary>Probes the kyber-weave-mcp executable and reports its version or why it is unavailable.</summary>
    /// <returns><see langword="true"/> when doctor should exit non-zero.</returns>
    private async Task<bool> ReportMcpProbeAsync(CancellationToken cancellationToken)
    {
        McpProcessProbe mcpProbe = SquadCommandComposition.ResolveProbe(_options.Executor, _environment);
        ToolProbeResult mcpResult = await mcpProbe.ProbeAsync(cancellationToken).ConfigureAwait(false);
        if (mcpResult is { IsAvailable: true, Version: not null })
        {
            _console.Ansi.MarkupLine(
                $"  [green]ok[/] Kyber-Weave MCP: [bold]kyber-weave-mcp {Markup.Escape(mcpResult.Version)}[/]");
            return false;
        }

        string reason = mcpResult.FailureReason ?? "The 'kyber-weave-mcp' executable is not available on PATH.";
        _console.Ansi.MarkupLine($"  [red]fail[/] Kyber-Weave MCP: {Markup.Escape(reason)}");
        return true;
    }

    /// <summary>
    /// Reports every harness in this project whose configuration still holds a retired MCP server key,
    /// or could not be checked for one, and the remedy for each: the migrate command for a proven
    /// leftover, the hand edit for an unproven one.
    /// </summary>
    /// <remarks>
    /// Doctor is where an operator looks when something is off, so a leftover has to be named here.
    /// It is a warning about configuration rather than a failed prerequisite, and the exit code does
    /// not move on it: a healthy install that has not yet been asked to rename its keys is still
    /// healthy. Nothing is written; the rename belongs to <c>docs mcp-migrate</c>.
    /// </remarks>
    private void ReportRetiredMcpKeys(string workingDirectory)
    {
        IReadOnlyList<McpRenameChange> leftovers =
        [
            .. _wiring.Scan(workingDirectory, null)
                .Where(change => change.Code is McpServerRenamer.RenameCode
                    or McpServerRenamer.LeftAloneCode
                    or McpServerRenamer.RefusedCode)
        ];

        if (leftovers.Count == 0)
            return;

        _console.WriteUnfolded(() =>
        {
            foreach (McpRenameChange leftover in leftovers)
            {
                string file = Markup.Escape(TerminalText.Line(leftover.Path ?? leftover.Harness));

                _console.Ansi.MarkupLine(
                    $"  [yellow]warn[/] {Markup.Escape(leftover.Code ?? McpServerRenamer.RenameCode)} {file}: "
                    + Markup.Escape(TerminalText.Line(leftover.Message)));

                string? remedy = string.Equals(leftover.Code, McpServerRenamer.RenameCode, StringComparison.Ordinal)
                    ? "Run: " + McpServerRenamer.MigrateCommand + " --target " + leftover.Harness
                    : leftover.Hint;

                if (!string.IsNullOrWhiteSpace(remedy))
                {
                    _console.Ansi.MarkupLine($"         [grey]{Markup.Escape(TerminalText.Line(remedy))}[/]");
                }
            }
        });
    }

    /// <summary>
    /// Probes the <c>kyber-weave-arbiter</c> binary when the host enabled the Arbiter or an installed hook runs it.
    /// </summary>
    /// <remarks>
    /// <c>KW-ARB-BIN-001</c> is a warning that the binary is missing from <c>PATH</c> or its
    /// version differs from the CLI's. A dispatch hook runs the binary to give a worker its task
    /// prompt even with the Arbiter off, and Copilot denies the dispatch when that command fails.
    /// With the Arbiter off and no such hook, the probe is reported as skipped. An unreadable
    /// configuration reads as the product-default disabled Arbiter.
    /// </remarks>
    /// <returns><see langword="true"/> when doctor should exit non-zero.</returns>
    private async Task<bool> ReportArbiterBinaryAsync(string workingDirectory, CancellationToken cancellationToken)
    {
        if (!IsArbiterEnabled(workingDirectory) && !HasInstalledPromptHook(workingDirectory))
        {
            _console.Ansi.MarkupLine(
                "  [grey]info[/] Kyber-Weave Arbiter: not checked (Arbiter is not enabled and no installed hook runs it)");
            return false;
        }

        ArbiterProcessProbe arbiterProbe = SquadCommandComposition.ResolveArbiterProbe(_options.Executor, _environment);
        ToolProbeResult arbiterResult = await arbiterProbe.ProbeAsync(cancellationToken).ConfigureAwait(false);
        string cliVersion = CliAssemblyVersion.ForProbe(typeof(SquadDoctorCommand).Assembly);

        if (arbiterResult is { IsAvailable: true, Version: not null }
            && string.Equals(arbiterResult.Version, cliVersion, StringComparison.Ordinal))
        {
            _console.Ansi.MarkupLine($"  [green]ok[/] Kyber-Weave Arbiter: [bold]kyber-weave-arbiter {Markup.Escape(arbiterResult.Version)}[/]");
            return false;
        }

        string reason = arbiterResult.FailureReason
            ?? (arbiterResult.Version is null
                ? "The 'kyber-weave-arbiter' executable is not available on PATH."
                : $"The 'kyber-weave-arbiter' version '{arbiterResult.Version}' differs from the CLI version '{cliVersion}'.");
        _console.Ansi.MarkupLine($"  [red]fail[/] Kyber-Weave Arbiter [bold]KW-ARB-BIN-001[/]: {Markup.Escape(reason)}");
        return true;
    }

    /// <summary>Whether this project's dispatch hooks or the user-level Copilot hook run the Arbiter program.</summary>
    private bool HasInstalledPromptHook(string workingDirectory)
    {
        if (ArbiterPromptHooks.ProjectDispatchHookInstalled(_stateStore, _files, workingDirectory))
        {
            return true;
        }

        string? userHook = ArbiterGlobalHookPaths.Resolve(SquadTarget.Copilot, _environment.HomeDirectory, _globalRoots);
        return userHook is not null
            && ArbiterPromptHooks.UserCopilotHookInsertsPrompt(_files, _environment, userHook);
    }

    /// <summary>Whether the repository configuration enables the Arbiter. An unreadable
    /// configuration reads as disabled, the product default.</summary>
    private bool IsArbiterEnabled(string workingDirectory)
    {
        KyberWeaveConfigLoadResult configResult = _configs.TryLoad(workingDirectory);
        return configResult.Success && configResult.Config?.Arbiter.Enabled == true;
    }

    /// <summary>
    /// Reports whether the ZCode installation declares the MCP servers the canonical toolchain
    /// requires.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         This is a hard failure rather than a warning because ZCode makes it one.
    ///         <c>ZCodeRenderer</c> grants MCP by fully qualified tool name — the only form ZCode's
    ///         exact-match allow-list registers — and <c>validateSubagentMcpRequirements</c> then
    ///         treats each name as a requirement, so an agent whose server is not connected raises a
    ///         configuration error mid-run. Failing here moves that breakage to diagnosis time.
    ///     </para>
    ///     <para>
    ///         It fails only where ZCode is actually in play, keyed on the same <c>.zcode/</c> marker
    ///         <see cref="SquadTargetResolver" /> detects targets with. A repository that has never
    ///         deployed to ZCode is reported as skipped rather than failed, because requiring three MCP
    ///         servers of someone who does not use the harness would make doctor useless to them.
    ///     </para>
    /// </remarks>
    /// <returns><see langword="true"/> when doctor should exit non-zero.</returns>
    private bool ReportZCodeMcpConfiguration(SquadSource source, string workingDirectory, bool isGlobal)
    {
        // The render grants the Arbiter server only to an enabled project-scope wiring
        // (ZCodeRenderer.ArbiterEnforced), so doctor requires it only for a project deployment
        // with the Arbiter enabled. The scope is the one the deployment is inspected at: the same
        // scope ReportOwnedBlockDrift reads the receipt for, so it is never unknowable here.
        bool arbiterGranted = SquadCommandComposition.ResolveScope(isGlobal) == SquadDeploymentScope.Project
            && IsArbiterEnabled(workingDirectory);
        IReadOnlyCollection<string> required = source.Toolchain.RequiredMcpTools.Keys
            .Where(server => arbiterGranted || !string.Equals(server, ArbiterServer, StringComparison.Ordinal))
            .ToArray();
        if (required.Count == 0)
        {
            return false;
        }

        string marker = Path.Combine(workingDirectory, ".zcode");
        if (!_files.DirectoryExists(marker))
        {
            _console.Ansi.MarkupLine(
                "  [grey]info[/] ZCode MCP servers: not checked (no '.zcode/' in this directory)");
            return false;
        }

        string zcodeRoot;
        try
        {
            zcodeRoot = _globalRoots
                .ResolveGlobalRoot(SquadTarget.ZCode);
        }
        catch (ArgumentException ex)
        {
            _console.Ansi.MarkupLine(
                $"  [red]fail[/] ZCode MCP servers: cannot resolve the ZCode storage root: {Markup.Escape(ex.Message)}");
            return true;
        }

        ZCodeMcpConfigurationReport report = _zcodeMcp.Inspect(
            required,
            zcodeRoot,
            workingDirectory);

        if (report.MissingServers.Count == 0)
        {
            _console.Ansi.MarkupLine(
                $"  [green]ok[/] ZCode MCP servers: [bold]{Markup.Escape(string.Join(", ", required.Order(StringComparer.Ordinal)))}[/] configured");
            return false;
        }

        _console.Ansi.MarkupLine(
            $"  [red]fail[/] ZCode MCP servers not configured: [bold]{Markup.Escape(string.Join(", ", report.MissingServers))}[/]");
        _console.Ansi.MarkupLine(
            "         Squad agents on ZCode are granted these servers' tools by exact name, so " +
            "ZCode fails an agent whose server is not connected.");
        _console.Ansi.MarkupLine(
            $"         Declare them under 'mcp.servers' in {Markup.Escape(Path.Combine(zcodeRoot, "cli", "config.json"))}, " +
            "or in a project 'zcode.json' / '.zcode/config.json'.");
        if (report.InspectedPaths.Count == 0)
            _console.Ansi.MarkupLine("         No ZCode configuration file was found to read.");

        return true;
    }

    /// <summary>
    ///     Reports the home-level registry: each stale entry, and each project whose in-repo Squad state was
    ///     imported but is still present in its repository.
    /// </summary>
    /// <remarks>
    ///     Warnings rather than failures. A stale entry is harmless to the rest of the home, and retained in-repo
    ///     state is kept on purpose by the migration; both need the operator's decision, not a failing exit code.
    ///     The retained-state warning is only raised for a project still registered as live, because a stale
    ///     project's home state is already gone and there is nothing to be authoritative over.
    /// </remarks>
    private void ReportHomeState(ISquadStateStore stateStore)
    {
        IReadOnlyList<SquadProjectRegistryEntry> projects = stateStore.ListProjects();
        if (projects.Count == 0)
        {
            _console.WriteLine("  [grey]info[/] Registered Squad projects: none");
            return;
        }

        foreach (SquadProjectRegistryEntry project in projects)
        {
            if (project.Stale)
            {
                _console.WriteLine(
                    $"  [yellow]warn[/] registered project '{Markup.Escape(project.Path)}' is stale " +
                    $"({Markup.Escape(project.StaleReason ?? "unknown")}); " +
                    "global updates skip it until its path is restored or its receipt is reinstalled.");
                continue;
            }

            string inRepoState = Path.Combine(project.Path, UserStatePaths.DirectoryName);
            if (_files.FileExists(Path.Combine(inRepoState, "squad.receipt.json")) ||
                _files.FileExists(Path.Combine(inRepoState, "squad.lock.yml")))
                _console.WriteLine(
                    $"  [yellow]warn[/] in-repo Squad state at '{Markup.Escape(inRepoState)}' is retained after its import. " +
                    "The home record is now authoritative, so remove that directory from version control.");
        }
    }

}

/// <summary>
///     The deployment-state half of <c>squad doctor</c>: the checks that read receipts, locks and installed
///     trees to report collisions, drift and stale state. Kept beside the command so one file holds a check's
///     whole surface; the command owns only the prerequisite probes and their ordering.
/// </summary>
internal sealed class SquadDoctorDiagnostics
{
    /// <summary>
    /// Path identity for the skills roots a retired-skill copy can sit under: the same rules
    /// <see cref="KyberWeave.Domain.Hooks.PathContainment"/> applies, because Windows and macOS
    /// volumes usually ignore case and other hosts do not.
    /// </summary>
    private static readonly StringComparer SkillRootComparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

    private readonly ISquadStateStore _stateStore;
    private readonly ISquadRenderer _renderer;
    private readonly ISquadGlobalRootResolver _globalRoots;
    private readonly ISquadModelPresetStore _presetStore;
    private readonly ISquadDeploymentPlanner _planner;
    private readonly ISquadResponseGuidanceStore _guidance;
    private readonly IProcessEnvironment _environment;
    private readonly ISquadSourceLoader _sourceLoader;
    private readonly ISquadSkillShadowing _skillShadowing;
    private readonly IDevinImportOverlapInspector _devinOverlap;
    private readonly SquadConsole _console;
    private readonly IWritableFileSystem _files;
    private readonly IFileSystemPathSemantics _pathSemantics;
    private readonly Func<string, string?>? _findExecutable;

    /// <summary>Creates the deployment-state checks over the same Squad services the command holds.</summary>
    public SquadDoctorDiagnostics(
        ISquadStateStore stateStore,
        ISquadRenderer renderer,
        ISquadGlobalRootResolver globalRoots,
        ISquadModelPresetStore presetStore,
        ISquadDeploymentPlanner planner,
        ISquadResponseGuidanceStore guidance,
        IProcessEnvironment environment,
        ISquadSourceLoader sourceLoader,
        ISquadSkillShadowing skillShadowing,
        IDevinImportOverlapInspector devinOverlap,
        SquadConsole console,
        IWritableFileSystem files,
        IFileSystemPathSemantics pathSemantics,
        Func<string, string?>? findExecutable)
    {
        ArgumentNullException.ThrowIfNull(stateStore);
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(globalRoots);
        ArgumentNullException.ThrowIfNull(presetStore);
        ArgumentNullException.ThrowIfNull(planner);
        ArgumentNullException.ThrowIfNull(guidance);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(sourceLoader);
        ArgumentNullException.ThrowIfNull(skillShadowing);
        ArgumentNullException.ThrowIfNull(devinOverlap);
        ArgumentNullException.ThrowIfNull(console);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(pathSemantics);
        _stateStore = stateStore;
        _renderer = renderer;
        _globalRoots = globalRoots;
        _presetStore = presetStore;
        _planner = planner;
        _guidance = guidance;
        _environment = environment;
        _sourceLoader = sourceLoader;
        _skillShadowing = skillShadowing;
        _devinOverlap = devinOverlap;
        _console = console;
        _files = files;
        _pathSemantics = pathSemantics;
        _findExecutable = findExecutable;
    }

    /// <returns>
    ///     <see langword="true" /> when the scan itself failed and doctor should exit non-zero.
    ///     Warnings and skipped scans return <see langword="false" />.
    /// </returns>
    public async Task<bool> ReportGlobalCollisionsAsync(
        string workingDirectory,
        string? canonicalSourcePath,
        bool canonicalSourceValid,
        CancellationToken cancellationToken)
    {
        if (canonicalSourcePath is null)
        {
            _console.Ansi.MarkupLine(
                "  [grey]info[/] Global unmanaged-collision scan skipped: canonical source is not available from this working directory.");
            return false;
        }

        if (!canonicalSourceValid)
        {
            _console.Ansi.MarkupLine(
                "  [grey]info[/] Global unmanaged-collision scan skipped: canonical source validation failed.");
            return false;
        }

        ISquadRenderer renderer = _renderer;
        ISquadGlobalRootResolver globalRoots = _globalRoots;
        ISquadStateStore stateStore = _stateStore;

        List<SquadUnmanagedPathCollision> collisions = [];
        bool invalidGlobalRoot = false;
        try
        {
            SquadReceipt? receipt = stateStore.ReadReceipt(workingDirectory, SquadDeploymentScope.Global);
            // Global state is one home-anchored receipt, so there is no sibling receipt to collide with.
            IReadOnlyList<SquadReceipt> siblingReceipts = [];

            SquadLock? squadLock = null;
            try
            {
                squadLock = stateStore.ReadLock(workingDirectory, SquadDeploymentScope.Global);
            }
            // slopwatch-ignore: SW003 lock read failure falls back to comparison render without presets
            catch (Exception ex) when (FileFailure.Is(ex) || ex is InvalidDataException)
            {
                // Lock read failure falls back to comparison render without presets.
            }

            Dictionary<SquadTarget, SquadModelPreset>? loadedPresets = LoadPresets(squadLock);

            SquadSource sharedSource = _sourceLoader.Load(canonicalSourcePath);

            // The same lookup install and update make, so the expected Antigravity files match what was written.
            string? docsServerCommand = SquadDocsServerCommand.Resolve(SquadDeploymentScope.Global, _findExecutable, _files.FileExists);
            foreach (SquadTarget target in renderer.SupportedTargets)
            {
                // A future native renderer whose per-user directory is not yet verified
                // still registers in SupportedTargets. Probing the resolver first keeps
                // doctor --global from crashing the whole scan. Relative override values
                // throw ArgumentException from SquadGlobalRoots; catch that per target so
                // the remaining harnesses still scan.
                string targetGlobalRoot;
                try
                {
                    targetGlobalRoot = globalRoots.ResolveGlobalRoot(target);
                }
                catch (ArgumentOutOfRangeException)
                {
                    _console.Ansi.MarkupLine(
                        $"  [grey]info[/] Global unmanaged-collision scan skipped for '{Markup.Escape(SquadTargetCatalog.GetToken(target))}': no verified global root.");
                    continue;
                }
                catch (ArgumentException ex)
                {
                    _console.Ansi.MarkupLine(
                        $"  [red]fail[/] Invalid global root for '{Markup.Escape(SquadTargetCatalog.GetToken(target))}': {Markup.Escape(ex.Message)}");
                    invalidGlobalRoot = true;
                    continue;
                }

                SquadRenderResult render = await RenderAndInjectAsync(
                    target,
                    canonicalSourcePath,
                    sharedSource,
                    docsServerCommand,
                    loadedPresets,
                    cancellationToken).ConfigureAwait(false);

                collisions.AddRange(_planner.CollectUnmanagedCollisions(
                    workingDirectory,
                    SquadDeploymentScope.Global,
                    render.Files,
                    globalRoots,
                    receipt,
                    siblingReceipts));
            }
        }
        catch (Exception ex) when (
            FileFailure.Is(ex) || ex is SquadRenderValidationException or InvalidDataException)
        {
            _console.Ansi.MarkupLine(
                $"  [red]fail[/] Global unmanaged-collision scan failed: {Markup.Escape(ex.Message)}");
            return true;
        }

        if (collisions.Count == 0)
            _console.Ansi.MarkupLine("  [green]ok[/] Global unmanaged collisions: none");
        else
            foreach (SquadUnmanagedPathCollision collision in collisions)
                _console.Ansi.MarkupLine(
                    $"  [yellow]warn[/] Unmanaged global file '{Markup.Escape(collision.RelativePath)}' collides with canonical identity '{Markup.Escape(collision.Identity)}'.");

        return invalidGlobalRoot;
    }

    /// <summary>Loads the presets the lock names for the comparison render, omitting any that are invalid or unreadable.</summary>
    private Dictionary<SquadTarget, SquadModelPreset>? LoadPresets(SquadLock? squadLock)
    {
        if (squadLock?.ModelPresets is not { Count: > 0 })
            return null;

        ISquadModelPresetStore presetStore = _presetStore;
        Dictionary<SquadTarget, SquadModelPreset>? loadedPresets = null;
        foreach (KeyValuePair<SquadTarget, SquadAppliedPreset> entry in squadLock.ModelPresets)
        {
            try
            {
                SquadModelPreset? preset = presetStore.TryLoad(entry.Value.Name);
                if (preset is not null)
                {
                    loadedPresets ??= new Dictionary<SquadTarget, SquadModelPreset>();
                    loadedPresets[entry.Key] = preset;
                }
            }
            // slopwatch-ignore: SW003 unreadable preset is omitted from the comparison render
            catch (Exception ex) when (FileFailure.Is(ex) || ex is SquadSourceValidationException)
            {
                // Omit invalid or unreadable preset from comparison render.
            }
        }

        return loadedPresets;
    }

    /// <summary>
    /// Renders the canonical source for one target at global scope and applies the effective response guidance,
    /// mirroring install and update so the collision scan compares against what a deployment would write. A failed
    /// render throws <see cref="SquadRenderValidationException"/> rather than reading as an empty corpus.
    /// </summary>
    private async Task<SquadRenderResult> RenderAndInjectAsync(
        SquadTarget target,
        string canonicalSourcePath,
        SquadSource sharedSource,
        string? docsServerCommand,
        Dictionary<SquadTarget, SquadModelPreset>? loadedPresets,
        CancellationToken cancellationToken)
    {
        SquadRenderResult render = await _renderer.RenderAsync(
                new SquadRenderRequest(
                    canonicalSourcePath,
                    [target],
                    SquadDeploymentScope.Global,
                    ModelPresets: loadedPresets,
                    PreloadedSource: sharedSource,
                    OperatorChannelEnvironment: SquadOperatorChannel.ReadEnvironment(_environment.GetVariable),
                    DocsServerCommand: docsServerCommand),
                _globalRoots,
                cancellationToken).ConfigureAwait(false);

        if (!render.Success || render.Errors.Count > 0)
        {
            // Mirror install and update: a failed render is a collision-scan failure, not an empty corpus,
            // so it must not reach the no-block check below.
            string error = render.Errors.Count > 0
                ? string.Join(Environment.NewLine, render.Errors)
                : "Squad render failed.";
            throw new SquadRenderValidationException(error);
        }

        List<string> warnings = [];
        string effectiveGuidance = _guidance.ReadEffective(
            UserStatePaths.StateDirectory(_stateStore.UserPaths.HomeDirectory),
            warnings);
        if (!SquadResponsePreferencesInjector.HasAnyBlock(render))
            warnings.Add(SquadResponsePreferencesInjector.NoBlockWarning);
        _console.WriteTransactionWarnings(warnings);
        return SquadResponsePreferencesInjector.Inject(render, effectiveGuidance);
    }

    /// <summary>
    /// Reports receipt-owned hook blocks whose entries no longer match the file on disk:
    /// a hand-edited or missing owned entry is drift (Req 8.4), naming the file and the
    /// container.
    /// </summary>
    /// <remarks>
    /// Blocks own entries, never files, so a missing or unparsable file drifts every entry
    /// it should carry rather than reading as a whole-file miss. A deployment without a
    /// receipt, or a receipt without blocks, is reported as skipped rather than failed:
    /// there is nothing owned to drift. Both the file's path and its shape are read from the
    /// receipt, so diagnosis never depends on a render that may no longer exist and never
    /// needs a scope of its own to say where a global block lives.
    /// </remarks>
    /// <returns><see langword="true"/> when doctor should exit non-zero.</returns>
    public bool ReportOwnedBlockDrift(string workingDirectory, bool isGlobal)
    {
        SquadDeploymentScope scope = SquadCommandComposition.ResolveScope(isGlobal);
        ISquadStateStore stateStore = _stateStore;
        ISquadGlobalRootResolver globalRoots = _globalRoots;

        SquadReceipt? receipt;
        try
        {
            receipt = stateStore.ReadReceipt(workingDirectory, scope);
        }
        catch (Exception ex) when (FileFailure.Is(ex) || ex is InvalidDataException or System.Text.Json.JsonException)
        {
            _console.Ansi.MarkupLine($"  [yellow]warn[/] Owned blocks: cannot read the ownership receipt: {Markup.Escape(ex.Message)}");
            return false;
        }

        if (receipt is null)
        {
            _console.Ansi.MarkupLine(
                "  [grey]info[/] Owned blocks: not checked (no Kyber-Squad deployment found)");
            return false;
        }

        if (receipt.Blocks.Count == 0)
        {
            _console.Ansi.MarkupLine("  [green]ok[/] Owned blocks: none");
            return false;
        }

        bool hasDrift = false;
        foreach (SquadOwnedBlock block in receipt.Blocks)
        {
            string suffix = scope == SquadDeploymentScope.Global ? $" ({block.Target})" : string.Empty;
            string fileLabel = $"{Markup.Escape(block.RelativePath)}{suffix}";

            string fullPath;
            try
            {
                fullPath = SquadDeploymentPlanRules.ResolveOwnedFilePath(
                    receipt,
                    workingDirectory,
                    globalRoots,
                    new SquadOwnedFile(block.RelativePath, new string('0', 64), block.Target, false), _pathSemantics);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                _console.Ansi.MarkupLine(
                    $"  [red]fail[/] Owned block drift: {fileLabel} ({Markup.Escape(ex.Message)})");
                hasDrift = true;
                continue;
            }

            if (!SquadHookJsonBlock.TryResolveFormat(block, out SquadHookBlockFormat format))
            {
                _console.Ansi.MarkupLine($"  [red]fail[/] Owned block drift: {fileLabel} (unknown shared hook file)");
                hasDrift = true;
                continue;
            }

            if (!_files.FileExists(fullPath))
            {
                foreach (SquadOwnedBlockEntry entry in block.Entries)
                {
                    _console.Ansi.MarkupLine($"  [red]fail[/] Owned block drift: {fileLabel} {Markup.Escape(entry.Container)} (missing)");
                }

                if (block.Entries.Count == 0)
                {
                    _console.Ansi.MarkupLine($"  [red]fail[/] Owned block drift: {fileLabel} (missing)");
                }

                hasDrift = true;
                continue;
            }

            string currentJson;
            try
            {
                currentJson = _files.ReadAllText(fullPath);
            }
            catch (Exception ex) when (FileFailure.Is(ex))
            {
                _console.Ansi.MarkupLine(
                    $"  [red]fail[/] Owned block drift: {fileLabel} (unreadable: {Markup.Escape(ex.Message)})");
                hasDrift = true;
                continue;
            }

            Dictionary<string, string> expected = new(StringComparer.Ordinal);
            foreach (SquadOwnedBlockEntry entry in block.Entries)
            {
                expected[entry.Container] = entry.Sha256;
            }

            IReadOnlyList<SquadHookDrift> drifts;
            try
            {
                drifts = SquadHookJsonBlock.FindDrift(format, currentJson, expected);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                foreach (SquadOwnedBlockEntry entry in block.Entries)
                {
                    _console.Ansi.MarkupLine($"  [red]fail[/] Owned block drift: {fileLabel} {Markup.Escape(entry.Container)} (unparsable)");
                }

                hasDrift = true;
                continue;
            }

            foreach (SquadHookDrift drift in drifts)
            {
                _console.Ansi.MarkupLine($"  [red]fail[/] Owned block drift: {fileLabel} {Markup.Escape(drift.Location)} ({Markup.Escape(drift.Reason)})");
                hasDrift = true;
            }
        }

        if (!hasDrift)
        {
            int entryCount = receipt.Blocks.Sum(block => block.Entries.Count);
            string entryWord = entryCount == 1 ? "entry" : "entries";
            _console.Ansi.MarkupLine($"  [green]ok[/] Owned blocks: {receipt.Blocks.Count} blocks, {entryCount} {entryWord} healthy");
        }

        return hasDrift;
    }

    /// <summary>
    /// Warns about retired skills that survive as unmanaged directories in a deployed target
    /// tree, at project or user level, or as retained entries in a project or user-level
    /// deployment receipt.
    /// </summary>
    /// <remarks>
    /// A warning rather than a failure: the stale copy works. Squad deploys at user level by
    /// default, so both scopes are scanned. Each warning names the skill, its path, and where
    /// its content went, because a stale technology skill keeps feeding workers rules that now
    /// live in a standards template. The remedy is the same for every retired skill: delete the
    /// stale directory, then run <c>squad update</c> to reconcile the receipt.
    /// </remarks>
    public void ReportRetiredSkills(string workingDirectory, ISquadStateStore stateStore)
    {
        List<(SquadRetiredSkill Skill, string Path)> staleDirs = [];
        foreach (string skillsRoot in RetiredSkillSearchRoots(workingDirectory))
        {
            foreach (SquadRetiredSkill skill in SquadRetiredSkills.RetiredSkills.Where(skill => !skill.OnlyWhenInstalled))
            {
                string staleDir = Path.Combine(skillsRoot, skill.Name);
                if (_files.DirectoryExists(staleDir))
                {
                    staleDirs.Add((skill, staleDir));
                }
            }
        }

        List<(SquadDeploymentScope Scope, SquadRetiredSkillClaim Claim)> retained = [];
        List<(SquadDeploymentScope Scope, string Message)> receiptErrors = [];
        // A global receipt is one home-level record, so it is read where the resolver anchors
        // user-level deployments rather than at the project whose copies are being diagnosed.
        string globalReceiptRoot = string.IsNullOrWhiteSpace(_globalRoots.HomeDirectory)
            ? workingDirectory
            : _globalRoots.HomeDirectory;
        foreach (SquadDeploymentScope scope in new[] { SquadDeploymentScope.Project, SquadDeploymentScope.Global })
        {
            try
            {
                string receiptRoot = scope == SquadDeploymentScope.Global ? globalReceiptRoot : workingDirectory;
                SquadReceipt? receipt = stateStore.ReadReceipt(receiptRoot, scope);
                if (receipt is not null)
                {
                    retained.AddRange(
                        SquadRetiredSkills.FindRetainedReceiptPaths(receipt)
                            .Select(claim => (scope, claim)));
                }
            }
            catch (Exception ex) when (FileFailure.Is(ex) || ex is InvalidDataException)
            {
                // An unreadable receipt is state this check could not read. Warn with the
                // reason rather than reporting healthy over unknown state; the registry
                // check below still applies, so this stays a warning, not a failure.
                receiptErrors.Add((scope, ex.Message));
            }
        }

        foreach ((SquadDeploymentScope scope, string message) in receiptErrors)
        {
            string receiptLabel = scope == SquadDeploymentScope.Project
                ? "Deployment receipt"
                : "Global deployment receipt";
            _console.WriteUnfolded(() =>
            {
                _console.Ansi.MarkupLine(
                    $"  [yellow]warn[/] {receiptLabel} is unreadable: {Markup.Escape(message)}");
                _console.Ansi.MarkupLine(
                    "         Delete the receipt and lock, then run [grey]squad update[/] to reconcile them.");
            });
        }

        if (staleDirs.Count == 0 && retained.Count == 0)
        {
            return;
        }

        _console.WriteUnfolded(() =>
        {
            foreach (SquadRetiredSkill skill in SquadRetiredSkills.RetiredSkills)
            {
                bool reported = false;
                foreach (string staleDir in staleDirs
                    .Where(entry => entry.Skill == skill)
                    .Select(entry => entry.Path))
                {
                    _console.Ansi.MarkupLine(
                        $"  [yellow]warn[/] Retired skill '{Markup.Escape(skill.Name)}' still present at [bold]{Markup.Escape(staleDir)}[/].");
                    reported = true;
                }

                foreach (SquadDeploymentScope scope in new[] { SquadDeploymentScope.Project, SquadDeploymentScope.Global })
                {
                    string[] paths =
                    [
                        .. retained
                            .Where(entry => entry.Scope == scope && entry.Claim.Skill == skill)
                            .Select(entry => entry.Claim.RelativePath)
                    ];
                    if (paths.Length == 0)
                    {
                        continue;
                    }

                    string receiptLabel = scope == SquadDeploymentScope.Project
                        ? "Deployment receipt"
                        : "Global deployment receipt";
                    _console.Ansi.MarkupLine(
                        $"  [yellow]warn[/] {receiptLabel} still claims retired '{Markup.Escape(skill.Name)}' files: [bold]{Markup.Escape(string.Join(", ", paths))}[/].");
                    reported = true;
                }

                if (reported)
                {
                    _console.Ansi.MarkupLine($"         {Markup.Escape(skill.NewHome)}");
                }
            }

            _console.Ansi.MarkupLine(
                "         Delete the stale directory, then run [grey]squad update[/] to reconcile the receipt.");
        });
    }

    /// <summary>
    /// The skills directories this check reads: the two project roots a deployment can write to,
    /// then each known target's user-level skills directory.
    /// </summary>
    /// <remarks>
    /// Squad deploys at user level by default, and a renderer installs skills under
    /// <c>&lt;global root&gt;/skills</c>. A target whose global root cannot be resolved holds no
    /// copy this check could name, so it is skipped rather than failing the warning.
    /// </remarks>
    private List<string> RetiredSkillSearchRoots(string workingDirectory)
    {
        List<string> roots = [];
        HashSet<string> seen = new(SkillRootComparer);

        AddSkillRoot(Path.Combine(workingDirectory, ".claude", "skills"), roots, seen);
        AddSkillRoot(Path.Combine(workingDirectory, ".agents", "skills"), roots, seen);

        foreach (SquadTarget target in _renderer.SupportedTargets)
        {
            string globalRoot;
            try
            {
                globalRoot = _globalRoots.ResolveGlobalRoot(target);
            }
            catch (Exception ex) when (FileFailure.Is(ex))
            {
                continue;
            }

            AddSkillRoot(Path.Combine(globalRoot, "skills"), roots, seen);
        }

        return roots;
    }

    /// <summary>
    /// Adds the canonical spelling of one skills root, once. A root the file system cannot take is
    /// skipped with a warning, so the check never reports healthy over a folder it could not read.
    /// </summary>
    private void AddSkillRoot(string root, List<string> roots, HashSet<string> seen)
    {
        try
        {
            string normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            if (seen.Add(normalized))
            {
                roots.Add(normalized);
            }
        }
        catch (Exception ex) when (FileFailure.Is(ex))
        {
            // One unusable spelling is not a reason to fail the check for every other target,
            // but the skipped folder is named so its state is not taken as healthy.
            _console.WriteUnfolded(() => _console.Ansi.MarkupLine(
                $"  [yellow]warn[/] Skills folder {Markup.Escape(root)} could not be checked for retired skills: {Markup.Escape(ex.Message)}"));
        }
    }

    /// <summary>
    /// Warns when a skill folder the repository keeps for itself repeats the name of an installed
    /// squad skill with different content, because a worker may load the repository's copy.
    /// </summary>
    /// <remarks>
    /// Rule <c>KW-SQUAD-SHADOW-001</c>. A warning that never moves the exit code: the project copy
    /// works, and deleting a tracked file is the operator's call. Installed skills come from the
    /// project and global deployment receipts; with neither there is nothing to be shadowed.
    /// </remarks>
    public void ReportShadowedSkills(string workingDirectory, ISquadStateStore stateStore)
    {
        ISquadGlobalRootResolver globalRoots = _globalRoots;
        List<SquadInstalledSkill> installed = [];
        HashSet<string> managed = new(StringComparer.Ordinal);

        foreach (SquadDeploymentScope scope in new[] { SquadDeploymentScope.Project, SquadDeploymentScope.Global })
        {
            SquadReceipt? receipt;
            try
            {
                receipt = stateStore.ReadReceipt(workingDirectory, scope);
            }
            catch (Exception ex) when (FileFailure.Is(ex) || ex is InvalidDataException or JsonException)
            {
                // The retired-skills check above already names an unreadable receipt.
                continue;
            }

            if (receipt is null) continue;

            foreach (SquadOwnedFile file in receipt.Files)
            {
                string[] parts = file.RelativePath.Replace('\\', '/').Split('/');
                if (parts.Length < 3 || parts[^1] != "SKILL.md" || parts[^3] != "skills") continue;

                string fullPath;
                try
                {
                    fullPath = SquadDeploymentPlanRules.ResolveOwnedFilePath(receipt, workingDirectory, globalRoots, file, _pathSemantics);
                }
                catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
                {
                    continue;
                }

                if (scope == SquadDeploymentScope.Project) managed.Add(fullPath);
                if (_files.FileExists(fullPath)) installed.Add(new SquadInstalledSkill(parts[^2], fullPath));
            }
        }

        if (installed.Count == 0)
        {
            _console.Ansi.MarkupLine(
                "  [grey]info[/] Project skills shadowing the squad: not checked (no installed squad skills found)");
            return;
        }

        IReadOnlyList<SquadSkillShadow> shadows = _skillShadowing.Find(workingDirectory, installed, managed);
        if (shadows.Count == 0)
        {
            _console.Ansi.MarkupLine("  [green]ok[/] Project skills shadowing the squad: none");
            return;
        }

        _console.WriteUnfolded(() =>
        {
            foreach (SquadSkillShadow shadow in shadows)
            {
                _console.Ansi.MarkupLine(
                    $"  [yellow]warn[/] [bold]KW-SQUAD-SHADOW-001[/] Project skill '{Markup.Escape(shadow.Name)}' at " +
                    $"[bold]{Markup.Escape(shadow.ProjectPath)}[/] differs from the installed squad skill at " +
                    $"[bold]{Markup.Escape(shadow.InstalledPath)}[/]; agents may read the project copy.");
                _console.Ansi.MarkupLine(
                    "         Delete the project copy, or re-run [grey]squad install[/] for this project.");
            }
        });
    }

    /// <summary>
    ///     Warns when Devin would load a Squad identity twice: once from <c>.devin/</c> and again
    ///     from a tree it reads natively or imports from another tool.
    /// </summary>
    /// <remarks>
    ///     A warning rather than a failure: both copies are Squad's own and each works, so the
    ///     cost is an ambiguous choice between two same-named profiles, not a broken install.
    ///     Each warning names the remedy, and the remedy differs by tree — an imported tree has a
    ///     <c>read_config_from</c> switch, a native one does not — so the hint is per entry. Keyed
    ///     on the same <c>.devin/</c> marker target resolution uses, so a workspace without Devin
    ///     is reported as skipped.
    /// </remarks>
    public void ReportDevinImportOverlap(string workingDirectory)
    {
        if (!_files.DirectoryExists(Path.Combine(workingDirectory, ".devin")))
        {
            _console.Ansi.MarkupLine(
                "  [grey]info[/] Devin duplicate imports: not checked (no '.devin/' in this directory)");
            return;
        }

        // An unresolvable user directory only hides the user-level import settings; the
        // project-level check still means something without it.
        string? devinUserRoot;
        try
        {
            devinUserRoot = _globalRoots
                .ResolveGlobalRoot(SquadTarget.Devin);
        }
        catch (ArgumentException)
        {
            devinUserRoot = null;
        }

        DevinImportOverlapReport report = _devinOverlap.Inspect(
            workingDirectory,
            devinUserRoot);

        if (report.Overlaps.Count == 0)
        {
            _console.Ansi.MarkupLine("  [green]ok[/] Devin duplicate imports: none");
            return;
        }

        foreach (DevinImportOverlapEntry overlap in report.Overlaps)
        {
            _console.Ansi.MarkupLine(
                $"  [yellow]warn[/] Devin also loads {overlap.Identities.Count} {overlap.Kind}(s) from " +
                $"'{Markup.Escape(overlap.SourceRoot)}/' that '.devin/' already defines: " +
                $"[bold]{Markup.Escape(string.Join(", ", overlap.Identities))}[/]");
            _console.Ansi.MarkupLine(overlap.ImportSetting is null
                ? $"         Devin reads '{Markup.Escape(overlap.SourceRoot)}/' natively and cannot be told " +
                  "not to; deploy only one of the targets that write there."
                : $"         Set \"read_config_from\": {{ \"{Markup.Escape(overlap.ImportSetting)}\": false }} " +
                  "in .devin/config.json to stop the import (it also drops everything else that " +
                  "import brings), or deploy only one of the two targets.");
        }
    }
}

/// <summary>How <c>squad doctor</c> probes tools and which directory it diagnoses.</summary>
/// <param name="Executor">Runs the tool probes; null uses the shared process executor.</param>
/// <param name="WorkingDirectory">The directory diagnosed when none is named; null is the current directory.</param>
internal sealed record SquadDoctorOptions(IProcessRunner? Executor = null, string? WorkingDirectory = null);
