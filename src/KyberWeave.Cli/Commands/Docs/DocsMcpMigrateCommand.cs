using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.Docs.Mcp;
using KyberWeave.Domain.Host;
using Spectre.Console;
using Spectre.Console.Cli;

namespace KyberWeave.Cli.Commands.Docs;

/// <summary>
/// Renames the MCP server keys existing installs were written under to the names this version
/// ships, in place, and refuses every entry it cannot prove is Kyber-Weave's.
/// </summary>
/// <remarks>
/// <para>
/// This is the migration half of the rename, and it is a separate verb from <c>docs mcp-wire</c> on
/// purpose: wiring adds what a declaration asks for, while migrating changes the name an existing
/// entry already has. Doing the second by adding the new name and removing the old one is what this
/// verb exists to avoid — that leaves a window in which one file holds one server under two names,
/// and it loses the entry's other properties.
/// </para>
/// <para>
/// With no <c>--target</c> it is a preview that writes nothing at all, not even the receipt. A named
/// target is the consent to write that file, exactly as it is for the wire verb.
/// </para>
/// <para>
/// A user-scope file — under the operator's home directory — is never read or written. The report
/// names those files so the operator can rename a key there by hand.
/// </para>
/// <para>
/// The catalog holds <em>repository-relative</em> paths, so every bound in this verb is containment
/// under the root the operator named. Point that root at a home directory and the same relative path
/// — <c>.cursor/mcp.json</c> — is the user-scope file ADR 0052 decision 2 says is never read or
/// written. Containment alone is therefore not the guarantee this paragraph states, and a root that
/// <em>is</em> the operator's home directory is refused before the first read, with no byte written
/// and no receipt. Both sides of that comparison come from seams — the home directory from
/// <see cref="IProcessEnvironment" /> and the canonical spelling from <see cref="IPathResolver" /> —
/// so the refusal is testable without touching the developer's own home, and a root the path seam
/// cannot resolve is refused rather than assumed safe.
/// </para>
/// </remarks>
public sealed class DocsMcpMigrateCommand : Command<DocsMcpMigrateSettings>
{
    /// <summary>The removable, writable targets, spelled once for the usage message.</summary>
    private static string TargetList =>
        string.Join(
            ", ",
            HarnessMcpCatalog.Rows
                .Where(row => row.Fixability == McpWiringFixability.Fixable && row.Shape == McpConfigurationShape.Json)
                .Select(row => row.Harness)
                .Append(McpServerRenamer.DeclarationTarget));

    private readonly IMcpWiringService _wiring;
    private readonly IPathResolver _paths;
    private readonly IProcessEnvironment _environment;
    private readonly IAnsiConsole _console;

    /// <summary>
    /// Creates the command over the MCP wiring service the container resolves, and the path and environment seams
    /// the home-directory refusal compares through, so the refusal is exercised against a fake rather than the
    /// developer's own profile.
    /// </summary>
    /// <param name="wiring">Inspects, repairs and renames the harness MCP configuration.</param>
    /// <param name="paths">Canonicalizes the root and the operator's home before they are compared.</param>
    /// <param name="environment">Names the operator's home directory and the platform's case rule.</param>
    /// <param name="console">Receives everything the operator reads.</param>
    public DocsMcpMigrateCommand(
        IMcpWiringService wiring,
        IPathResolver paths,
        IProcessEnvironment environment,
        IAnsiConsole console)
    {
        _wiring = wiring ?? throw new ArgumentNullException(nameof(wiring));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _console = console ?? throw new ArgumentNullException(nameof(console));
    }

    /// <inheritdoc />
    public override int Execute(
        CommandContext context,
        DocsMcpMigrateSettings settings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);

        DiagnosticReport report = new();
        if (!DocsMcpWireCommand.TryRoot(_paths, _environment, settings.Path, report, out string root))
        {
            DocsMcpWireCommand.PrintDiagnostics(_console, report);
            return 1;
        }

        // Before the first read: a root that is the operator's home directory would make every
        // catalog path a user-scope file, which is the thing this verb promises never to touch.
        if (IsOperatorHome(root))
        {
            CommandHelpers.WriteUnfolded(_console, () => PrintHomeRefusal(_console, root));
            return 1;
        }

        IReadOnlyList<string> targets = DocsMcpWireCommand.Targets(settings.Target);
        bool preview = targets.Count == 0;
        IReadOnlyList<McpRenameChange> changes = preview
            ? _wiring.Scan(root, null)
            : _wiring.Migrate(root, targets, settings.DryRun);

        CommandHelpers.WriteUnfolded(_console, () =>
        {
            PrintHeader(_console, root, preview, settings.DryRun);

            foreach (McpRenameChange change in changes)
                PrintChange(_console, change, settings.DryRun);

            if (changes.Count == 0)
                _console.MarkupLine("  [green]nothing to do[/] no retired MCP server key was found");

            _console.WriteLine();
            _console.MarkupLine(preview
                ? $"[grey]Nothing was written. Name the targets to migrate: {Markup.Escape(McpServerRenamer.MigrateCommand)} "
                    + $"<{Markup.Escape(TargetList)}>. Add --dry-run to see what a write would change.[/]"
                : "[grey]A user-scope file is still yours to edit: Kyber-Weave reads and writes repository-scope files only.[/]");
        });

        return preview || !changes.Any(change => change.Outcome == McpRenameOutcome.Refused) ? 0 : 1;
    }

    /// <summary>The two-argument overload the rest of this branch's commands carry.</summary>
    public int Execute(CommandContext context, DocsMcpMigrateSettings settings) =>
        Execute(context, settings, CancellationToken.None);

    /// <summary>
    /// Prints the rename table and the user-scope pointer every run carries, so an operator reading a
    /// preview learns both what the old keys are and which files this command will never touch.
    /// </summary>
    private static void PrintHeader(IAnsiConsole console, string root, bool preview, bool dryRun)
    {
        ArgumentNullException.ThrowIfNull(console);

        string run = preview ? "no --target named, so nothing will be written" : dryRun ? "dry run, so nothing will be written" : "writing the named targets";

        console.MarkupLine($"[bold]MCP server key migration[/] for {Markup.Escape(root)}: {Markup.Escape(run)}.");
        console.WriteLine();

        foreach (McpRenameRule rule in McpServerRenamer.Rules)
        {
            string launch = rule.NextArgument is null ? rule.Binary : $"{rule.Binary} {rule.NextArgument}";
            console.MarkupLine(
                $"  [bold]{Markup.Escape(rule.OldKey)}[/] [grey]→[/] [bold]{Markup.Escape(rule.NewKey)}[/] "
                + $"[grey](a launch of {Markup.Escape(launch)} proves the entry ours)[/]");
        }

        console.WriteLine();
        console.MarkupLine(
            "[grey]User-scope files are never read or written: ~/.claude.json, ~/.cursor/mcp.json, ~/.codex/config.toml, "
            + "~/.config/opencode/opencode.json, ~/.factory/mcp.json, ~/.copilot/mcp-config.json, and Kilo's and ZCode's "
            + "user tiers. Rename a key there by hand.[/]");
        console.WriteLine();
    }

    /// <summary>
    /// Whether <paramref name="root"/> is the operator's home directory, compared as a canonical path.
    /// </summary>
    /// <remarks>
    /// The comparison is on the resolved directory, never on the spelling: a home reached through a
    /// symbolic link, a relative path, or a <c>..</c> that lands there is the same directory, and a
    /// refusal that let one spelling through would be a refusal an operator could walk around by
    /// accident. It fails closed: a root this process cannot resolve has not been proved to be
    /// anything other than the home, so it is refused. Where only the link-resolving walk fails, the
    /// two full paths are compared lexically, which still refuses the home written verbatim. A home
    /// this process cannot resolve, or does not have, cannot equal anything.
    /// </remarks>
    private bool IsOperatorHome(string root)
    {
        string home = _environment.HomeDirectory;

        if (string.IsNullOrWhiteSpace(home))
            return false;

        string? fullRoot = FullPath(root);
        if (fullRoot is null)
            return true;

        string? fullHome = FullPath(home);
        if (fullHome is null)
            return false;

        return Same(Canonical(fullRoot) ?? fullRoot, Canonical(fullHome) ?? fullHome);
    }

    /// <summary>The full spelling of a path, resolved against the named base, or null when the seam refuses it.</summary>
    private string? FullPath(string path)
    {
        try
        {
            // The base is named rather than read from the process: the path seam resolves a relative
            // spelling against it and never falls back to the working directory.
            return _paths.GetFullPath(path, _environment.CurrentDirectory);
        }
        catch (Exception exception) when (exception is
            ArgumentException or IOException or NotSupportedException
            or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    /// <summary>The directory a full path names, with every link resolved and its trailing separator removed.</summary>
    private string? Canonical(string fullPath)
    {
        try
        {
            string trimmed = _paths.Canonicalize(fullPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            // A filesystem root trims to nothing, and "" is not a directory name this can compare.
            return trimmed.Length == 0 ? fullPath : trimmed;
        }
        catch (Exception exception) when (exception is
            ArgumentException or IOException or NotSupportedException
            or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private bool Same(string first, string second) =>
        string.Equals(
            first,
            second,
            _environment.OperatingSystem == OperatingSystemKind.Windows
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal);

    /// <summary>
    /// The whole report for a root that is the home directory: one refusal naming the reason, and no
    /// table, because there is nothing this run may look at.
    /// </summary>
    private static void PrintHomeRefusal(IAnsiConsole console, string root)
    {
        ArgumentNullException.ThrowIfNull(console);

        console.MarkupLine(
            $"  [red]{Markup.Escape(McpServerRenamer.RefusedCode)}[/] root "
            + $"[grey]({Markup.Escape(TerminalText.Line(root))})[/]: the root is the operator's home directory, "
            + "whose files this command never reads or writes, so nothing was read and nothing was written");
        console.WriteLine();
        console.MarkupLine(
            "    [grey]→ Name the repository that holds your MCP configuration: every path in this command's "
            + "catalog is repository-relative, so a home directory here means user scope. Edit a user-scope "
            + "file by hand.[/]");
    }

    /// <summary>Reports one change — or one refusal — as the operator reads it.</summary>
    /// <remarks>
    /// Every value that came out of a file goes through <see cref="TerminalText"/> before the terminal
    /// sees it, and the markup escaping is a second, separate concern: one stops a bracket being read
    /// as a tag, the other stops a control character moving the operator's cursor.
    /// </remarks>
    private static void PrintChange(IAnsiConsole console, McpRenameChange change, bool dryRun)
    {
        ArgumentNullException.ThrowIfNull(console);
        ArgumentNullException.ThrowIfNull(change);

        string target = change.Path is null
            ? Markup.Escape(TerminalText.Line(change.Harness))
            : $"{Markup.Escape(TerminalText.Line(change.Harness))} [grey]({Markup.Escape(TerminalText.Line(change.Path))})[/]";

        if (change.Outcome == McpRenameOutcome.NothingToDo)
        {
            console.MarkupLine($"  [green]nothing to do[/] {target}: no retired key was found");
            return;
        }

        string code = Markup.Escape(change.Code ?? McpServerRenamer.RenameCode);

        if (change.Outcome == McpRenameOutcome.Refused)
        {
            console.MarkupLine($"  [red]{code}[/] {target}");
            PrintDetail(console, change.Message);
            PrintHint(console, change.Hint);
            PrintSnippet(console, change.Snippet);
            return;
        }

        string style = change.Outcome == McpRenameOutcome.Reported ? "grey" : "yellow";
        string note = dryRun && change.Outcome != McpRenameOutcome.Reported
            ? " [grey](dry run; nothing written)[/]"
            : string.Empty;

        console.MarkupLine($"  [{style}]{code}[/] {target}: {Markup.Escape(TerminalText.Line(change.Message))}{note}");
        PrintHint(console, change.Hint);
        PrintSnippet(console, change.Snippet);
    }

    private static void PrintDetail(IAnsiConsole console, string? message)
    {
        if (!string.IsNullOrEmpty(message))
            console.MarkupLine($"    {Markup.Escape(TerminalText.Line(message))}");
    }

    private static void PrintHint(IAnsiConsole console, string? hint)
    {
        if (!string.IsNullOrEmpty(hint))
            console.MarkupLine($"    [grey]→ {Markup.Escape(TerminalText.Line(hint))}[/]");
    }

    private static void PrintSnippet(IAnsiConsole console, string? snippet)
    {
        if (string.IsNullOrEmpty(snippet))
            return;

        console.MarkupLine("    [grey]Paste this into that file instead:[/]");

        // Written raw: a snippet is TOML or JSON, and Spectre markup would read its brackets as tags
        // and drop them. The control characters go before the brackets are allowed through.
        console.WriteLine(TerminalText.Block(snippet));
    }
}
