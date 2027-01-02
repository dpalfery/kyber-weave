using KyberWeave.Domain.Host;
using KyberWeave.Domain.StatusLine;

namespace KyberWeave.Application.StatusLine;

/// <summary>The per-target facts the deploy and doctor commands need about an artifact set.</summary>
public static class UtilitiesStatusLineArtifacts
{
    /// <summary>
    ///     The file a harness's activation snippet names, relative to the target's artifact directory.
    /// </summary>
    /// <remarks>
    ///     Claude and <c>agy</c> run a command, so the snippet names the script; Pi loads an extension
    ///     and Command Code loads a mod, so each names the module. The plan and the artifact contract
    ///     suite pin these names, so a change here moves together with
    ///     <c>products/kyber-utilities/statusline/</c>.
    /// </remarks>
    public static string PrimaryFileName(StatusLineTarget target) =>
        PrimaryFileName(target, OperatingSystemKind.Linux);

    /// <summary>
    ///     The file a harness's activation snippet names for <paramref name="operatingSystem" />,
    ///     relative to the target's artifact directory.
    /// </summary>
    public static string PrimaryFileName(StatusLineTarget target, OperatingSystemKind operatingSystem)
    {
        return target switch
        {
            StatusLineTarget.Claude => operatingSystem == OperatingSystemKind.Windows
                ? "statusline.ps1"
                : "statusline.sh",
            StatusLineTarget.Agy => "statusline.py",
            StatusLineTarget.Pi => "statusbar.ts",
            StatusLineTarget.CommandCode => "statusbar.ts",
            _ => throw new ArgumentOutOfRangeException(
                nameof(target),
                target,
                "No primary status-line artifact name exists for this target.")
        };
    }

    /// <summary>
    ///     Whether an artifact at <paramref name="relativePath" /> belongs in the deployment for
    ///     <paramref name="target" /> on <paramref name="operatingSystem" />.
    /// </summary>
    public static bool IsIncludedForOperatingSystem(
        StatusLineTarget target,
        string relativePath,
        OperatingSystemKind operatingSystem)
    {
        if (target != StatusLineTarget.Claude)
            return true;

        string fileName = Path.GetFileName(relativePath);
        return operatingSystem == OperatingSystemKind.Windows
            ? !string.Equals(fileName, "statusline.sh", StringComparison.OrdinalIgnoreCase)
            : !string.Equals(fileName, "statusline.ps1", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Whether a deployed file must carry the executable bit.
    /// </summary>
    /// <remarks>
    ///     The two command variants are run directly by their harness and must be executable; Pi's
    ///     extension is loaded by Node and must not be. Doctor checks the same predicate a deploy
    ///     applies, so the two cannot disagree about which files the bit is owed to.
    /// </remarks>
    public static bool RequiresExecutableBit(string relativePath) =>
        RequiresExecutableBit(relativePath, OperatingSystemKind.Linux);

    /// <summary>
    ///     Whether a deployed file must carry the executable bit on <paramref name="operatingSystem" />.
    /// </summary>
    public static bool RequiresExecutableBit(string relativePath, OperatingSystemKind operatingSystem)
    {
        if (operatingSystem == OperatingSystemKind.Windows)
            return false;

        string extension = Path.GetExtension(relativePath);
        return extension is ".sh" or ".py";
    }
}
