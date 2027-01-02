using System.Text.Json;
using KyberWeave.Domain.Host;
using KyberWeave.Domain.StatusLine;

namespace KyberWeave.Application.StatusLine;

/// <summary>Builds the per-harness activation snippet a deploy or doctor run prints.</summary>
/// <remarks>
///     The snippet names the deployed artifact by its <em>absolute</em> path — never a home-relative one,
///     because <c>agy</c> does not expand <c>~</c> and a snippet that leans on shell expansion is wrong
///     for a settings file. It names the staging path, never a harness settings path: the settings file
///     the snippet is applied to is one Kyber Utilities never writes or reads (A4, C2, D5), so printing
///     its location would invite the operator to hand it to the tool.
/// </remarks>
public static class UtilitiesStatusLineActivationGuidance
{
    /// <summary>The one line every snippet ends with: activation is the operator's own edit.</summary>
    public const string ApplyYourselfLine =
        "Kyber Utilities never edits your settings. Apply this snippet yourself.";

    /// <summary>
    ///     The snippet lines for <paramref name="target" />, with <paramref name="commandAbsolutePath" />
    ///     already resolved for a POSIX host.
    /// </summary>
    public static IReadOnlyList<string> Build(StatusLineTarget target, string commandAbsolutePath) =>
        Build(target, commandAbsolutePath, OperatingSystemKind.Linux);

    /// <summary>
    ///     The snippet lines for <paramref name="target" /> on <paramref name="operatingSystem" />, with
    ///     <paramref name="commandAbsolutePath" /> already resolved and JSON strings escaped.
    /// </summary>
    /// <param name="target">The harness the snippet activates.</param>
    /// <param name="commandAbsolutePath">The absolute path of the deployed artifact.</param>
    /// <param name="operatingSystem">The host operating system family.</param>
    /// <param name="autoLoadDirectory">
    ///     Optional absolute auto-load directory (used on Windows for Pi and Command Code so snippets
    ///     never emit <c>~</c>).
    /// </param>
    public static IReadOnlyList<string> Build(
        StatusLineTarget target,
        string commandAbsolutePath,
        OperatingSystemKind operatingSystem,
        string? autoLoadDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandAbsolutePath);

        bool isWindows = operatingSystem == OperatingSystemKind.Windows;
        string claudeCommand = isWindows
            ? $"pwsh -File \"{commandAbsolutePath}\""
            : commandAbsolutePath;
        string agyCommand = isWindows
            ? $"python \"{commandAbsolutePath}\""
            : commandAbsolutePath;

        return target switch
        {
            StatusLineTarget.Claude =>
            [
                "Claude Code: add this to your Claude settings under 'statusLine':",
                "{",
                "  \"statusLine\": {",
                "    \"type\": \"command\",",
                $"    \"command\": {JsonSerializer.Serialize(claudeCommand)}",
                "  }",
                "}"
            ],
            StatusLineTarget.Agy =>
            [
                "Antigravity CLI (agy): add this to your agy settings under 'statusLine'.",
                "agy does not expand '~', so the command is an absolute path:",
                "{",
                "  \"statusLine\": {",
                "    \"type\": \"command\",",
                $"    \"command\": {JsonSerializer.Serialize(agyCommand)}",
                "  }",
                "}"
            ],
            StatusLineTarget.Pi => BuildPi(commandAbsolutePath, isWindows, autoLoadDirectory),
            StatusLineTarget.CommandCode => BuildCommandCode(commandAbsolutePath, isWindows, autoLoadDirectory),
            _ => throw new ArgumentOutOfRangeException(
                nameof(target),
                target,
                "No activation guidance exists for this target.")
        };
    }

    private static IReadOnlyList<string> BuildPi(
        string commandAbsolutePath,
        bool isWindows,
        string? autoLoadDirectory)
    {
        string extensionsLocation = isWindows
            ? autoLoadDirectory ?? "%USERPROFILE%\\.pi\\agent\\extensions"
            : "~/.pi/agent/extensions/";

        return
        [
            "Pi: add this absolute path to the 'extensions' array in your settings.json:",
            "{",
            $"  \"extensions\": [{JsonSerializer.Serialize(commandAbsolutePath)}]",
            "}",
            $"Pi auto-loads extensions from '{extensionsLocation}', which Kyber Utilities never",
            "writes to. If a collector package still registers its own footer, you may see two."
        ];
    }

    private static IReadOnlyList<string> BuildCommandCode(
        string commandAbsolutePath,
        bool isWindows,
        string? autoLoadDirectory)
    {
        if (isWindows)
        {
            string modsDirectory = autoLoadDirectory ?? @"$env:USERPROFILE\.commandcode\mods";
            string destination = $"{modsDirectory.TrimEnd('\\', '/')}\\kyber-statusline.ts";
            return
            [
                "Command Code: copy this staged mod into your mods directory, then reload:",
                $"  Copy-Item \"{commandAbsolutePath}\" \"{destination}\"",
                "  /reload",
                "(or trial-run it first with: cmd --mod \"" + commandAbsolutePath + "\")",
                $"Command Code auto-loads mods from '{modsDirectory}', which Kyber Utilities never",
                "writes to. Pick the row's items with /statusline; this mod's segment renders after the built-ins."
            ];
        }

        return
        [
            "Command Code: copy this staged mod into your mods directory, then reload:",
            $"  cp \"{commandAbsolutePath}\" ~/.commandcode/mods/kyber-statusline.ts",
            "  /reload",
            "(or trial-run it first with: cmd --mod \"" + commandAbsolutePath + "\")",
            "Command Code auto-loads mods from '~/.commandcode/mods/', which Kyber Utilities never",
            "writes to. Pick the row's items with /statusline; this mod's segment renders after the built-ins."
        ];
    }
}
