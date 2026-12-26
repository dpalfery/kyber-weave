using System.Security.Cryptography;
using System.Text;
using KyberWeave.Core.Squad.Deployment;

namespace KyberWeave.Testing.Squad;

/// <summary>The complete lock documents the deployment tests install, one per set of targets.</summary>
internal static class SquadLockSamples
{
    /// <summary>A lock that deploys Cursor alone.</summary>
    /// <param name="version">The version every version field records.</param>
    /// <returns>The lock.</returns>
    internal static SquadLock CursorLock(string version = "1.2.3") => Create(version, ["cursor"], []);

    /// <summary>A lock that deploys Codex alone.</summary>
    /// <param name="version">The version every version field records.</param>
    /// <returns>The lock.</returns>
    internal static SquadLock CodexLock(string version) => Create(version, ["codex"], []);

    /// <summary>A lock that deploys Codex and Warp and excludes Cursor.</summary>
    /// <param name="version">The version every version field records.</param>
    /// <returns>The lock.</returns>
    internal static SquadLock CodexAndWarpLock(string version = "1.2.3") => Create(version, ["codex", "warp"], ["cursor"]);

    private static SquadLock Create(string version, IReadOnlyList<string> targets, IReadOnlyList<string> exclusions) =>
        new(
            "kyber-squad.lock/v1",
            version,
            version,
            version,
            "full",
            targets,
            exclusions,
            "best-effort",
            Digest("bundle"),
            Digest("asset"),
            new SquadApmIdentity(version, "0123456789abcdef", Digest("apm")));

    private static string Digest(string content) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
}
