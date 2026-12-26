using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Spectre.Console.Cli;

namespace KyberWeave.Cli.Commands.Squad;

/// <summary>Settings for the <c>squad install</c> command.</summary>
public sealed class SquadInstallSettings : CommandSettings
{
    /// <summary>The deployment root directory. Defaults to the current directory.</summary>
    [CommandArgument(0, "[path]")]
    [Description("The deployment root directory. Defaults to the current directory.")]
    public string Path { get; set; } = ".";

    /// <summary>The deployment root directory, overriding the positional path when supplied.</summary>
    [CommandOption("--path <PATH>")]
    [Description("The deployment root directory, overriding the positional path when supplied.")]
    public string? PathOption { get; set; }

    /// <summary>
    ///     Harness target(s) to deploy: codex, cursor, claude, copilot, opencode, kilo, antigravity, warp, factory, pi,
    ///     zcode, devin, commandcode, all.
    /// </summary>
    [CommandOption("-t|--target <TARGETS>")]
    [Description(
        "Harness target(s) to deploy: codex, cursor, claude, copilot, opencode, kilo, antigravity, warp, factory, pi, zcode, devin, commandcode, all.")]
    // slopwatch-ignore: SW002 CA1819: Spectre.Console.Cli binds the repeated -t|--target option for squad install only to string[].
    [SuppressMessage(
        "Performance", "CA1819:Properties should not return arrays",
        Justification = "Spectre.Console.Cli binds repeated options to arrays.")]
    public string[] Targets { get; set; } = [];

    /// <summary>Target(s) to exclude from deployment.</summary>
    [CommandOption("-x|--exclude <TARGETS>")]
    [Description("Target(s) to exclude from deployment.")]
    // slopwatch-ignore: SW002 CA1819: Spectre.Console.Cli binds the repeated -x|--exclude option for squad install only to string[].
    [SuppressMessage(
        "Performance", "CA1819:Properties should not return arrays",
        Justification = "Spectre.Console.Cli binds repeated options to arrays.")]
    public string[] Exclusions { get; set; } = [];

    /// <summary>Target the per-user global deployment directory rather than the local project.</summary>
    [CommandOption("-g|--global")]
    [Description("Target the per-user global deployment directory rather than the local project.")]
    public bool Global { get; set; }

    /// <summary>Preview the planned mutations without making filesystem changes.</summary>
    [CommandOption("--dry-run")]
    [Description("Preview the planned mutations without making filesystem changes.")]
    public bool DryRun { get; set; }

    /// <summary>Adopt pre-existing unmanaged files whose SHA-256 matches generated content exactly.</summary>
    [CommandOption("--adopt")]
    [Description("Adopt pre-existing unmanaged files whose SHA-256 matches generated content exactly.")]
    public bool Adopt { get; set; }

    /// <summary>
    ///     Skip the interactive confirmation prompt before the mutation. Has no effect when the console is
    ///     non-interactive, which never prompts.
    /// </summary>
    [CommandOption("--yes")]
    [Description(
        "Skip the interactive confirmation prompt before the mutation. Has no effect when the console is non-interactive, which never prompts.")]
    public bool Yes { get; set; }

    /// <summary>
    ///     Pin the Kyber-Squad release version to deploy (X.Y.Z or X.Y.Z-prerelease; a leading 'v' and '+build' metadata
    ///     are accepted and stripped). Defaults to the running CLI's own version.
    /// </summary>
    [CommandOption("-v|--version <VERSION>")]
    [Description(
        "Pin the Kyber-Squad release version to deploy (X.Y.Z or X.Y.Z-prerelease; a leading 'v' and '+build' metadata are accepted and stripped). Defaults to the running CLI's own version.")]
    public string? Version { get; set; }

    /// <summary>Skip the OpenCode capture-plugin step that a global install runs after it succeeds.</summary>
    [CommandOption("--no-capture-plugin")]
    [Description("Skip installing the KyberDash OpenCode capture plugin after a global install.")]
    public bool NoCapturePlugin { get; set; }
}

/// <summary>Settings for the <c>squad update</c> command.</summary>
public sealed class SquadUpdateSettings : CommandSettings
{
    /// <summary>The deployment root directory. Defaults to the current directory.</summary>
    [CommandArgument(0, "[path]")]
    [Description("The deployment root directory. Defaults to the current directory.")]
    public string Path { get; set; } = ".";

    /// <summary>The deployment root directory, overriding the positional path when supplied.</summary>
    [CommandOption("--path <PATH>")]
    [Description("The deployment root directory, overriding the positional path when supplied.")]
    public string? PathOption { get; set; }

    /// <summary>Target the per-user global deployment directory rather than the local project.</summary>
    [CommandOption("-g|--global")]
    [Description("Target the per-user global deployment directory rather than the local project.")]
    public bool Global { get; set; }

    /// <summary>The complete desired harness target set for update.</summary>
    [CommandOption("-t|--target <TARGETS>")]
    [Description(
        "The complete desired update target set: codex, cursor, claude, copilot, opencode, kilo, antigravity, warp, factory, pi, zcode, devin, commandcode, all.")]
    // slopwatch-ignore: SW002 CA1819: Spectre.Console.Cli binds the repeated -t|--target option for squad update only to string[].
    [SuppressMessage(
        "Performance", "CA1819:Properties should not return arrays",
        Justification = "Spectre.Console.Cli binds repeated options to arrays.")]
    public string[] Targets { get; set; } = [];

    /// <summary>Target(s) to exclude from update.</summary>
    [CommandOption("-x|--exclude <TARGETS>")]
    [Description("Target(s) to exclude from update.")]
    // slopwatch-ignore: SW002 CA1819: Spectre.Console.Cli binds the repeated -x|--exclude option for squad update only to string[].
    [SuppressMessage(
        "Performance", "CA1819:Properties should not return arrays",
        Justification = "Spectre.Console.Cli binds repeated options to arrays.")]
    public string[] Exclusions { get; set; } = [];

    /// <summary>Preview the planned mutations without making filesystem changes.</summary>
    [CommandOption("--dry-run")]
    [Description("Preview the planned mutations without making filesystem changes.")]
    public bool DryRun { get; set; }

    /// <summary>Overwrite locally edited receipt-owned files with canonical updates.</summary>
    [CommandOption("--replace-managed")]
    [Description("Overwrite locally edited receipt-owned files with canonical updates.")]
    public bool ReplaceManaged { get; set; }

    /// <summary>
    ///     Skip the interactive confirmation prompt before the mutation. Has no effect when the console is
    ///     non-interactive, which never prompts.
    /// </summary>
    [CommandOption("--yes")]
    [Description(
        "Skip the interactive confirmation prompt before the mutation. Has no effect when the console is non-interactive, which never prompts.")]
    public bool Yes { get; set; }

    /// <summary>
    ///     Pin the Kyber-Squad release version to update to (X.Y.Z or X.Y.Z-prerelease; a leading 'v' and '+build'
    ///     metadata are accepted and stripped). Defaults to the running CLI's own version.
    /// </summary>
    [CommandOption("-v|--version <VERSION>")]
    [Description(
        "Pin the Kyber-Squad release version to update to (X.Y.Z or X.Y.Z-prerelease; a leading 'v' and '+build' metadata are accepted and stripped). Defaults to the running CLI's own version.")]
    public string? Version { get; set; }

    /// <summary>Skip the OpenCode capture-plugin step that a global update runs after it succeeds.</summary>
    [CommandOption("--no-capture-plugin")]
    [Description("Skip upgrading the KyberDash OpenCode capture plugin after a global update.")]
    public bool NoCapturePlugin { get; set; }

    /// <summary>
    ///     Which registered projects a <c>--global</c> update reaches: <c>all</c>, <c>none</c>, or one
    ///     or more project paths. Repeatable. Requires <c>--global</c>. When omitted on an interactive
    ///     console the update prompts for the projects; when omitted otherwise, no project is updated.
    /// </summary>
    [CommandOption("--projects <PROJECTS>")]
    [Description(
        "With --global, which registered projects to update: all, none, or project path(s). Repeatable. " +
        "Omit it on an interactive console to be asked; without it, no project is updated.")]
    // slopwatch-ignore: SW002 CA1819: Spectre.Console.Cli binds the repeatable --projects option for a global squad update only to string[].
    [SuppressMessage(
        "Performance", "CA1819:Properties should not return arrays",
        Justification = "Spectre.Console.Cli binds repeated options to arrays.")]
    public string[]? Projects { get; set; }
}

/// <summary>Settings for the <c>squad uninstall</c> command.</summary>
public sealed class SquadUninstallSettings : CommandSettings
{
    /// <summary>
    ///     The harness to uninstall (for example claude or cursor). When omitted, every harness in the
    ///     deployment receipt is removed.
    /// </summary>
    [CommandArgument(0, "[harness]")]
    [Description(
        "The harness to uninstall (for example claude or cursor). Omit to remove every harness in the deployment receipt. With a harness, the scope is global unless --project is given.")]
    public string? Harness { get; set; }

    /// <summary>The project root to uninstall from; valid only for a project-scoped uninstall.</summary>
    [CommandOption("--path <PATH>")]
    [Description("The project root to uninstall from. Not valid for a global uninstall.")]
    public string? PathOption { get; set; }

    /// <summary>Uninstall from the local project rather than the per-user global scope.</summary>
    [CommandOption("--project")]
    [Description(
        "Uninstall from the local project instead of the global scope. With a harness the default is global; without one the default is the project. Cannot be combined with --global.")]
    public bool Project { get; set; }

    /// <summary>Target the per-user global deployment directory rather than the local project.</summary>
    [CommandOption("-g|--global")]
    [Description("Target the per-user global deployment directory rather than the local project.")]
    public bool Global { get; set; }

    /// <summary>Preview the files to be removed without making filesystem changes.</summary>
    [CommandOption("--dry-run")]
    [Description("Preview the files to be removed without making filesystem changes.")]
    public bool DryRun { get; set; }

    /// <summary>
    ///     Skip the interactive confirmation prompt before the mutation. Has no effect when the console is
    ///     non-interactive, which never prompts.
    /// </summary>
    [CommandOption("--yes")]
    [Description(
        "Skip the interactive confirmation prompt before the mutation. Has no effect when the console is non-interactive, which never prompts.")]
    public bool Yes { get; set; }
}

/// <summary>Settings for the <c>squad status</c> command.</summary>
public sealed class SquadStatusSettings : CommandSettings
{
    /// <summary>The deployment root directory. Defaults to the current directory.</summary>
    [CommandArgument(0, "[path]")]
    [Description("The deployment root directory. Defaults to the current directory.")]
    public string Path { get; set; } = ".";

    /// <summary>The deployment root directory, overriding the positional path when supplied.</summary>
    [CommandOption("--path <PATH>")]
    [Description("The deployment root directory, overriding the positional path when supplied.")]
    public string? PathOption { get; set; }

    /// <summary>Inspect the per-user global deployment state rather than the local project.</summary>
    [CommandOption("-g|--global")]
    [Description("Inspect the per-user global deployment state rather than the local project.")]
    public bool Global { get; set; }
}

/// <summary>Settings for the <c>squad doctor</c> command.</summary>
public sealed class SquadDoctorSettings : CommandSettings
{
    /// <summary>The deployment root directory to inspect. Defaults to the current directory.</summary>
    [CommandArgument(0, "[path]")]
    [Description("The deployment root directory to inspect. Defaults to the current directory.")]
    public string Path { get; set; } = ".";

    /// <summary>The deployment root directory, overriding the positional path when supplied.</summary>
    [CommandOption("--path <PATH>")]
    [Description("The deployment root directory, overriding the positional path when supplied.")]
    public string? PathOption { get; set; }

    /// <summary>Inspect the per-user global deployment state rather than the local project.</summary>
    [CommandOption("-g|--global")]
    [Description("Inspect the per-user global deployment state rather than the local project.")]
    public bool Global { get; set; }
}

/// <summary>Settings for the <c>squad pack</c> command.</summary>
public sealed class SquadPackSettings : CommandSettings
{
    /// <summary>Output package format: apm, plugins, or all.</summary>
    [CommandOption("-f|--format <FORMAT>")]
    [Description("Output package format: apm, plugins, or all.")]
    [DefaultValue("all")]
    public string Format { get; set; } = "all";

    /// <summary>Destination directory for the packed archives.</summary>
    [CommandOption("-o|--out <DIRECTORY>")]
    [Description("Destination directory for the packed archives.")]
    public string Out { get; set; } = string.Empty;

    /// <summary>Explicit version for the package archives.</summary>
    [CommandOption("-v|--version <VERSION>")]
    [Description(
        "Explicit version string for package manifests and archives. Defaults to the binary assembly version.")]
    public string? Version { get; set; }
}

/// <summary>Settings for the <c>squad preset use</c> command.</summary>
public sealed class SquadPresetUseSettings : CommandSettings
{
    /// <summary>The preset profile name to apply.</summary>
    [CommandArgument(0, "<NAME>")]
    [Description("The preset profile name to apply.")]
    public string Name { get; set; } = string.Empty;

    /// <summary>The deployment root directory. Defaults to the current directory.</summary>
    [CommandArgument(1, "[path]")]
    [Description("The deployment root directory. Defaults to the current directory.")]
    public string Path { get; set; } = ".";

    /// <summary>The deployment root directory, overriding the positional path when supplied.</summary>
    [CommandOption("--path <PATH>")]
    [Description("The deployment root directory, overriding the positional path when supplied.")]
    public string? PathOption { get; set; }

    /// <summary>
    ///     Harness target(s) to apply the preset to: codex, cursor, claude, copilot, opencode, kilo, antigravity, warp,
    ///     factory, pi, zcode, devin, commandcode, all.
    /// </summary>
    [CommandOption("-t|--target <TARGETS>")]
    [Description(
        "Harness target(s) to apply the preset to: codex, cursor, claude, copilot, opencode, kilo, antigravity, warp, factory, pi, zcode, devin, commandcode, all.")]
    // slopwatch-ignore: SW002 CA1819: Spectre.Console.Cli binds the repeated -t|--target option for squad preset use only to string[].
    [SuppressMessage(
        "Performance", "CA1819:Properties should not return arrays",
        Justification = "Spectre.Console.Cli binds repeated options to arrays.")]
    public string[] Targets { get; set; } = [];

    /// <summary>Target the per-user global deployment directory rather than the local project.</summary>
    [CommandOption("-g|--global")]
    [Description("Target the per-user global deployment directory rather than the local project.")]
    public bool Global { get; set; }

    /// <summary>Preview the planned model mutations without making filesystem changes.</summary>
    [CommandOption("--dry-run")]
    [Description("Preview the planned model mutations without making filesystem changes.")]
    public bool DryRun { get; set; }
}

/// <summary>Settings for the <c>squad preset clear</c> command.</summary>
public sealed class SquadPresetClearSettings : CommandSettings
{
    /// <summary>The deployment root directory. Defaults to the current directory.</summary>
    [CommandArgument(0, "[path]")]
    [Description("The deployment root directory. Defaults to the current directory.")]
    public string Path { get; set; } = ".";

    /// <summary>The deployment root directory, overriding the positional path when supplied.</summary>
    [CommandOption("--path <PATH>")]
    [Description("The deployment root directory, overriding the positional path when supplied.")]
    public string? PathOption { get; set; }

    /// <summary>
    ///     Harness target(s) to clear preset overrides for: codex, cursor, claude, copilot, opencode, kilo, antigravity,
    ///     warp, factory, pi, zcode, devin, commandcode, all.
    /// </summary>
    [CommandOption("-t|--target <TARGETS>")]
    [Description(
        "Harness target(s) to clear preset overrides for: codex, cursor, claude, copilot, opencode, kilo, antigravity, warp, factory, pi, zcode, devin, commandcode, all.")]
    // slopwatch-ignore: SW002 CA1819: Spectre.Console.Cli binds the repeated -t|--target option for squad preset clear only to string[].
    [SuppressMessage(
        "Performance", "CA1819:Properties should not return arrays",
        Justification = "Spectre.Console.Cli binds repeated options to arrays.")]
    public string[] Targets { get; set; } = [];

    /// <summary>Target the per-user global deployment directory rather than the local project.</summary>
    [CommandOption("-g|--global")]
    [Description("Target the per-user global deployment directory rather than the local project.")]
    public bool Global { get; set; }

    /// <summary>Preview the planned mutations without making filesystem changes.</summary>
    [CommandOption("--dry-run")]
    [Description("Preview the planned mutations without making filesystem changes.")]
    public bool DryRun { get; set; }
}

/// <summary>Settings for the <c>squad preset list</c> command.</summary>
public sealed class SquadPresetListSettings : CommandSettings
{
    /// <summary>The deployment root directory. Defaults to the current directory.</summary>
    [CommandArgument(0, "[path]")]
    [Description("The deployment root directory. Defaults to the current directory.")]
    public string Path { get; set; } = ".";

    /// <summary>The deployment root directory, overriding the positional path when supplied.</summary>
    [CommandOption("--path <PATH>")]
    [Description("The deployment root directory, overriding the positional path when supplied.")]
    public string? PathOption { get; set; }
}

/// <summary>Settings for the <c>squad preset show</c> command.</summary>
public sealed class SquadPresetShowSettings : CommandSettings
{
    /// <summary>The preset profile name to inspect.</summary>
    [CommandArgument(0, "<NAME>")]
    [Description("The preset profile name to inspect.")]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    ///     Harness target to show resolved models for: codex, cursor, claude, copilot, opencode, kilo, antigravity, warp,
    ///     factory, pi, zcode, devin, commandcode.
    /// </summary>
    [CommandOption("-t|--target <TARGET>")]
    [Description(
        "Harness target to show resolved models for: codex, cursor, claude, copilot, opencode, kilo, antigravity, warp, factory, pi, zcode, devin, commandcode.")]
    public string Target { get; set; } = string.Empty;
}

/// <summary>Settings for the <c>squad run</c> command.</summary>
public sealed class SquadRunSettings : CommandSettings
{
    /// <summary>The target harness to run: claude, codex, copilot, pi, etc.</summary>
    [CommandArgument(0, "<HARNESS>")]
    [Description("The target harness to run: claude, codex, copilot, pi, etc.")]
    public string Harness { get; set; } = string.Empty;

    /// <summary>Arguments passed through to the target harness.</summary>
    [CommandArgument(1, "[ARGS]")]
    [Description("Arguments passed through to the target harness.")]
    // slopwatch-ignore: SW002 CA1819: Spectre.Console.Cli binds the remaining [ARGS] argument for squad run only to string[].
    [SuppressMessage(
        "Performance", "CA1819:Properties should not return arrays",
        Justification = "Spectre.Console.Cli binds remaining arguments to arrays.")]
    public string[] Args { get; set; } = [];
}

/// <summary>Settings for the <c>squad instance remove</c> command.</summary>
public sealed class SquadInstanceRemoveSettings : CommandSettings
{
    /// <summary>The target harness: claude, codex, copilot, pi, etc.</summary>
    [CommandOption("-t|--target <TARGET>")]
    [Description("The target harness: claude, codex, copilot, pi, etc.")]
    public string? Target { get; set; }

    /// <summary>The model preset name.</summary>
    [CommandOption("-p|--preset <PRESET>")]
    [Description("The model preset name.")]
    public string? Preset { get; set; }

    /// <summary>Skip confirmation prompt.</summary>
    [CommandOption("--yes")]
    [Description("Skip confirmation prompt.")]
    public bool Yes { get; set; }
}
