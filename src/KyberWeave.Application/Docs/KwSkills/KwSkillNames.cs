namespace KyberWeave.Core.Docs.KwSkills;

/// <summary>The spelling every skill name must have, and the on-demand skills that no longer ship.</summary>
internal static class KwSkillNames
{
    /// <summary>The on-demand skills Kyber-Weave shipped and no longer does.</summary>
    /// <remarks>
    /// The standard templates state their guidance. A host's skills list may still name one, copied from a
    /// template, so such a name is a warning rather than an unknown one. A repository skill with the name wins.
    /// </remarks>
    public static IReadOnlySet<string> Withdrawn { get; } =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "aws-cli-queries",
            "azure-resource-inspection",
            "dotnet-build-diagnostics",
            "go-gates",
            "maui-environment-doctor",
            "pylance-tooling",
            "rust-cross-build",
            "sql-server-reference",
            "tauri-v2-reference"
        };

    /// <summary>True for lowercase letters and digits in hyphen-separated, non-empty groups: <c>^[a-z0-9]+(-[a-z0-9]+)*$</c>.</summary>
    public static bool IsValid(string? name) =>
        !string.IsNullOrEmpty(name)
        && name.Split('-').All(part => part.Length > 0 && part.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9')));
}
