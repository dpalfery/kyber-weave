using System.Diagnostics;
using KyberWeave.Application.StatusLine;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Processes;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Domain.StatusLine;
using Spectre.Console;
using Spectre.Console.Cli;

namespace KyberWeave.Cli.Commands.Utilities;

/// <summary>
///     Checks the status-line deployment and its runtime prerequisites, and prints the activation
///     snippet for a harness that is deployed. It never reads a harness settings file (D5).
/// </summary>
/// <remarks>
///     Doctor checks only what Kyber Utilities can see without touching the operator's settings: the
///     receipt checksums and the executable bit of every owned file, the declared runtime prerequisites,
///     each harness binary and its version, and — for <c>agy</c> — whether the optional KyberDash
///     recorder is present. A harness that is not installed is skipped rather than failed, because
///     requiring one harness of someone who runs another would make doctor useless to them.
/// </remarks>
public sealed class UtilitiesStatusLineDoctorCommand : AsyncCommand<UtilitiesStatusLineSettings>
{
    private readonly IProcessEnvironment _environment;
    private readonly IStatusLineDeploymentService _plans;
    private readonly IStatusLineHostService _host;
    private readonly Func<ProcessStartInfo, string, CancellationToken, Task<ProcessResult>> _processRunner;
    private readonly IFileSystemPathSemantics _semantics;
    private readonly IAnsiConsole _console;

    /// <summary>Creates a doctor command over the process environment.</summary>
    /// <param name="environment">The process state the per-user roots and <c>PATH</c> are read from.</param>
    /// <param name="plans">Reads the receipts.</param>
    /// <param name="host">Probes <c>PATH</c>, the owned files' digests and their executable bits.</param>
    /// <param name="processRunner">Runs the harness version probe.</param>
    /// <param name="semantics">The filesystem's containment rules.</param>
    /// <param name="console">Receives everything the operator reads.</param>
    public UtilitiesStatusLineDoctorCommand(
        IProcessEnvironment environment,
        IStatusLineDeploymentService plans,
        IStatusLineHostService host,
        Func<ProcessStartInfo, string, CancellationToken, Task<ProcessResult>> processRunner,
        IFileSystemPathSemantics semantics,
        IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(plans);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(processRunner);
        ArgumentNullException.ThrowIfNull(semantics);
        ArgumentNullException.ThrowIfNull(console);

        _environment = environment;
        _plans = plans;
        _host = host;
        _processRunner = processRunner;
        _semantics = semantics;
        _console = console;
    }

    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        UtilitiesStatusLineSettings settings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);

        StatusLineTargetRoots roots;
        try
        {
            roots = UtilitiesStatusLineCommandComposition.ResolveRoots(_environment);
            foreach (StatusLineTarget target in UtilitiesStatusLineTargetCatalog.All)
            {
                _ = roots.ResolveStagingRoot(target);
            }
        }
        catch (ArgumentException ex)
        {
            UtilitiesStatusLineCommandComposition.WriteClientInputError(_console, ex.Message);
            return 2;
        }

        _console.MarkupLine("[bold]Kyber Utilities status line — doctor[/]");
        _console.WriteLine();

        bool hasIssues = false;
        foreach (StatusLineTarget target in UtilitiesStatusLineTargetCatalog.All)
            if (!await DiagnoseAsync(target, roots, cancellationToken).ConfigureAwait(false))
                hasIssues = true;

        _console.WriteLine();
        if (hasIssues)
        {
            _console.MarkupLine(
                "[red]Doctor found issues with the status-line deployment or its prerequisites.[/]");
            return 1;
        }

        _console.MarkupLine("[green]All checked status-line prerequisites and owned files are healthy.[/]");
        return 0;
    }

    /// <summary>Diagnoses one harness. Returns <see langword="false" /> when it has an actionable issue.</summary>
    private async Task<bool> DiagnoseAsync(
        StatusLineTarget target,
        StatusLineTargetRoots roots,
        CancellationToken cancellationToken)
    {
        string token = UtilitiesStatusLineTargetCatalog.GetToken(target);
        string harnessExecutable = UtilitiesStatusLinePrerequisites.HarnessExecutable(target);
        if (!_host.IsOnPath(harnessExecutable))
        {
            _console.MarkupLine(
                $"  [grey]skip[/] {Markup.Escape(token)}: '{Markup.Escape(harnessExecutable)}' " +
                "is not on PATH, so this harness is not installed.");
            return true;
        }

        bool healthy = true;
        string? version = await UtilitiesStatusLineHarnessProbe
            .TryVersionAsync(_processRunner, harnessExecutable, cancellationToken)
            .ConfigureAwait(false);
        _console.MarkupLine(
            $"  [green]ok[/] {Markup.Escape(token)}: harness '{Markup.Escape(harnessExecutable)}' " +
            $"({Markup.Escape(version ?? "version unknown")})");

        foreach (UtilitiesStatusLinePrerequisite prerequisite in UtilitiesStatusLinePrerequisites.For(
                     target,
                     _environment.OperatingSystem))
            if (_host.IsOnPath(prerequisite.Executable))
            {
                if (string.Equals(prerequisite.Executable, "pwsh", StringComparison.OrdinalIgnoreCase))
                {
                    string? pwshVersion = await UtilitiesStatusLineHarnessProbe
                        .TryVersionAsync(_processRunner, prerequisite.Executable, cancellationToken)
                        .ConfigureAwait(false);
                    _console.MarkupLine(
                        $"  [green]ok[/] {Markup.Escape(token)}: prerequisite '{Markup.Escape(prerequisite.Executable)}' " +
                        $"({Markup.Escape(pwshVersion ?? "version unknown")})");
                }
                else
                {
                    _console.MarkupLine(
                        $"  [green]ok[/] {Markup.Escape(token)}: prerequisite '{Markup.Escape(prerequisite.Executable)}'");
                }
            }
            else
            {
                _console.MarkupLine(
                    $"  [red]fail[/] {Markup.Escape(token)}: prerequisite " +
                    $"'{Markup.Escape(prerequisite.Executable)}' is missing — " +
                    Markup.Escape(prerequisite.Hint));
                healthy = false;
            }

        if (target == StatusLineTarget.Agy) healthy &= ReportKyberDash(token);

        healthy &= ReportOwnedFiles(target, roots, token, out bool deployed);
        if (!deployed) return healthy;

        string stagingRoot = roots.ResolveStagingRoot(target);
        string commandPath;
        try
        {
            commandPath = SquadPathPolicy.ResolveFile(
                stagingRoot,
                UtilitiesStatusLineArtifacts.PrimaryFileName(target, _environment.OperatingSystem),
                _semantics);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            _console.MarkupLine(
                $"  [red]fail[/] {Markup.Escape(token)}: the activation path could not be resolved: " +
                $"{Markup.Escape(ex.Message)}");
            return false;
        }

        UtilitiesStatusLineOutput.PrintActivationGuidance(
            _console,
            target,
            commandPath,
            _environment.OperatingSystem,
            roots);

        return healthy;
    }

    /// <summary>
    ///     Reports the optional KyberDash recorder. Its absence is a warning, never a failure: the
    ///     <c>agy</c> hand-off is skipped silently when <c>kyberdash</c> is not on <c>PATH</c> (C8).
    /// </summary>
    private bool ReportKyberDash(string token)
    {
        if (_host.IsOnPath(UtilitiesStatusLinePrerequisites.KyberDashExecutable))
        {
            _console.MarkupLine(
                $"  [green]ok[/] {Markup.Escape(token)}: optional recorder " +
                $"'{UtilitiesStatusLinePrerequisites.KyberDashExecutable}' is on PATH");
            return true;
        }

        _console.MarkupLine(
            $"  [yellow]warn[/] {Markup.Escape(token)}: optional recorder " +
            $"'{UtilitiesStatusLinePrerequisites.KyberDashExecutable}' is not on PATH; the status line " +
            "still renders, but KyberDash will not receive agy status-line data (the hand-off is optional).");
        return true;
    }

    /// <summary>Checks every receipt-owned file's checksum and, where owed, its executable bit.</summary>
    /// <param name="target">The harness being diagnosed.</param>
    /// <param name="roots">The resolved per-user roots.</param>
    /// <param name="token">The harness's CLI token, for the report.</param>
    /// <param name="deployed">Whether a receipt exists, so the activation snippet has a deployed file to name.</param>
    /// <returns>Whether every owned file is healthy.</returns>
    private bool ReportOwnedFiles(
        StatusLineTarget target,
        StatusLineTargetRoots roots,
        string token,
        out bool deployed)
    {
        deployed = false;

        StatusLineReceipt? receipt;
        try
        {
            receipt = _plans.ReadReceipt(target, roots);
        }
        catch (Exception ex) when (
            ex is InvalidDataException or StatusLineDeploymentConflictException or
                IOException or UnauthorizedAccessException)
        {
            _console.MarkupLine(
                $"  [red]fail[/] {Markup.Escape(token)}: {Markup.Escape(ex.Message)}");
            return false;
        }

        if (receipt is null)
        {
            _console.MarkupLine(
                $"  [grey]info[/] {Markup.Escape(token)}: not deployed. Run " +
                "'kyber-weave utilities statusline deploy'.");
            return true;
        }

        deployed = true;
        string stagingRoot = roots.ResolveStagingRoot(target);
        bool healthy = true;
        foreach (StatusLineOwnedFile file in receipt.Files)
        {
            string physicalPath;
            try
            {
                physicalPath = UtilitiesStatusLineCommandComposition.ResolveOwnedPhysicalPath(
                    stagingRoot,
                    file.RelativePath,
                    _semantics);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                _console.MarkupLine(
                    $"  [red]fail[/] {Markup.Escape(token)}: {Markup.Escape(file.RelativePath)} " +
                    $"(outside the staging root): {Markup.Escape(ex.Message)}");
                healthy = false;
                continue;
            }

            UtilitiesStatusLineFileState state = _host.EvaluateOwnedFile(physicalPath, file.Sha256);
            if (state != UtilitiesStatusLineFileState.Ok)
            {
                _console.MarkupLine(
                    $"  [red]fail[/] {Markup.Escape(token)}: {Markup.Escape(file.RelativePath)} " +
                    $"({DescribeState(state)})");
                healthy = false;
                continue;
            }

            if (UtilitiesStatusLineArtifacts.RequiresExecutableBit(file.RelativePath, _environment.OperatingSystem) &&
                !_host.HasExecutableBit(physicalPath))
            {
                _console.MarkupLine(
                    $"  [red]fail[/] {Markup.Escape(token)}: {Markup.Escape(file.RelativePath)} " +
                    "is not executable. Run 'kyber-weave utilities statusline deploy' again to restore the bit.");
                healthy = false;
                continue;
            }

            _console.MarkupLine(
                $"  [green]ok[/] {Markup.Escape(token)}: {Markup.Escape(file.RelativePath)}");
        }

        return healthy;
    }

    private static string DescribeState(UtilitiesStatusLineFileState state)
    {
        return state switch
        {
            UtilitiesStatusLineFileState.Missing => "missing",
            UtilitiesStatusLineFileState.Unreadable => "unreadable",
            UtilitiesStatusLineFileState.Drift => "modified",
            _ => "ok"
        };
    }
}
