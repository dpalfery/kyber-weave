using KyberWeave.Domain.Host;
using KyberWeave.Domain.StatusLine;

namespace KyberWeave.Application.StatusLine;

/// <summary>One runtime prerequisite a status-line variant declares, and how to remedy its absence.</summary>
/// <param name="Executable">The executable name doctor looks for on <c>PATH</c>.</param>
/// <param name="Hint">An actionable remediation, printed only when the executable is missing.</param>
public sealed record UtilitiesStatusLinePrerequisite(string Executable, string Hint);

/// <summary>The prerequisites and harness binary each status-line variant declares (T0 inventory).</summary>
public static class UtilitiesStatusLinePrerequisites
{
    /// <summary>The optional KyberDash recorder the <c>agy</c> variant hands its payload to (C8, D10).</summary>
    public const string KyberDashExecutable = "kyberdash";

    /// <summary>
    ///     The runtime prerequisites for <paramref name="target" /> on POSIX hosts.
    /// </summary>
    public static IReadOnlyList<UtilitiesStatusLinePrerequisite> For(StatusLineTarget target) =>
        For(target, OperatingSystemKind.Linux);

    /// <summary>
    ///     The runtime prerequisites for <paramref name="target" /> on <paramref name="operatingSystem" />.
    /// </summary>
    /// <remarks>
    ///     On POSIX, Claude's bash script needs <c>bash</c>, <c>jq</c>, <c>git</c>, and <c>awk</c>, and
    ///     <c>agy</c> needs <c>python3</c> and <c>git</c>. On Windows, Claude's PowerShell script needs
    ///     <c>pwsh</c> and <c>git</c>, and <c>agy</c> needs <c>python</c> and <c>git</c>.
    /// </remarks>
    public static IReadOnlyList<UtilitiesStatusLinePrerequisite> For(
        StatusLineTarget target,
        OperatingSystemKind operatingSystem)
    {
        if (operatingSystem == OperatingSystemKind.Windows)
        {
            return target switch
            {
                StatusLineTarget.Claude =>
                [
                    new UtilitiesStatusLinePrerequisite("pwsh",
                        "Install PowerShell 7+, for example 'winget install Microsoft.PowerShell'."),
                    new UtilitiesStatusLinePrerequisite("git",
                        "Install Git for Windows, for example 'winget install Git.Git'.")
                ],
                StatusLineTarget.Agy =>
                [
                    new UtilitiesStatusLinePrerequisite("python",
                        "Install Python 3, for example 'winget install Python.Python.3.12'."),
                    new UtilitiesStatusLinePrerequisite("git",
                        "Install Git for Windows, for example 'winget install Git.Git'.")
                ],
                StatusLineTarget.Pi =>
                [
                    new UtilitiesStatusLinePrerequisite("node",
                        "Install Node.js, the Pi extension runtime, for example 'winget install OpenJS.NodeJS.LTS'.")
                ],
                StatusLineTarget.CommandCode =>
                [
                    new UtilitiesStatusLinePrerequisite("node",
                        "Install Node.js, the CommandCode mod runtime, for example 'winget install OpenJS.NodeJS.LTS'."),
                    new UtilitiesStatusLinePrerequisite("git",
                        "Install Git for Windows, for example 'winget install Git.Git'.")
                ],
                _ => throw new ArgumentOutOfRangeException(
                    nameof(target),
                    target,
                    "No prerequisite list exists for this target.")
            };
        }

        return target switch
        {
            StatusLineTarget.Claude =>
            [
                new UtilitiesStatusLinePrerequisite("bash",
                    "Install bash, for example 'brew install bash' on macOS or 'apt-get install bash' on Debian/Ubuntu."),
                new UtilitiesStatusLinePrerequisite("jq",
                    "Install jq, for example 'brew install jq' on macOS or 'apt-get install jq' on Debian/Ubuntu."),
                new UtilitiesStatusLinePrerequisite("git",
                    "Install git, for example 'brew install git' on macOS or 'apt-get install git' on Debian/Ubuntu."),
                new UtilitiesStatusLinePrerequisite("awk",
                    "Install awk; it ships with the base system on macOS and most Linux distributions.")
            ],
            StatusLineTarget.Agy =>
            [
                new UtilitiesStatusLinePrerequisite("python3",
                    "Install Python 3, for example 'brew install python' on macOS or 'apt-get install python3' on Debian/Ubuntu."),
                new UtilitiesStatusLinePrerequisite("git",
                    "Install git, for example 'brew install git' on macOS or 'apt-get install git' on Debian/Ubuntu.")
            ],
            StatusLineTarget.Pi =>
            [
                new UtilitiesStatusLinePrerequisite("node",
                    "Install Node.js, the Pi extension runtime, for example 'brew install node' on macOS or 'apt-get install nodejs' on Debian/Ubuntu.")
            ],
            StatusLineTarget.CommandCode =>
            [
                new UtilitiesStatusLinePrerequisite("node",
                    "Install Node.js, the CommandCode mod runtime, for example 'brew install node' on macOS or 'apt-get install nodejs' on Debian/Ubuntu."),
                new UtilitiesStatusLinePrerequisite("git",
                    "Install git, for example 'brew install git' on macOS or 'apt-get install git' on Debian/Ubuntu.")
            ],
            _ => throw new ArgumentOutOfRangeException(
                nameof(target),
                target,
                "No prerequisite list exists for this target.")
        };
    }

    /// <summary>The harness binary doctor probes to decide whether a harness is installed.</summary>
    public static string HarnessExecutable(StatusLineTarget target)
    {
        return target switch
        {
            StatusLineTarget.Claude => "claude",
            StatusLineTarget.Agy => "agy",
            StatusLineTarget.Pi => "pi",
            StatusLineTarget.CommandCode => "cmd",
            _ => throw new ArgumentOutOfRangeException(
                nameof(target),
                target,
                "No harness executable exists for this target.")
        };
    }
}
