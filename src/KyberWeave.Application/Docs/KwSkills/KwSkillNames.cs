namespace KyberWeave.Core.Docs.KwSkills;

/// <summary>The spelling every skill name must have.</summary>
internal static class KwSkillNames
{
    /// <summary>The new name of each shipped on-demand skill that had one without the <c>kw-</c> prefix.</summary>
    /// <remarks>
    /// An entry takes effect once the skill ships under its new name. Delete it two minor releases after that
    /// (ADR 0097). A skill that never had another name gets no entry.
    /// </remarks>
    public static IReadOnlyDictionary<string, string> Renamed { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["aws-cli-queries"] = "kw-aws-cli-queries",
            ["azure-resource-inspection"] = "kw-azure-resource-inspection",
            ["dotnet-build-diagnostics"] = "kw-dotnet-build-diagnostics",
            ["go-gates"] = "kw-go-gates",
            ["maui-environment-doctor"] = "kw-maui-environment-doctor",
            ["pylance-tooling"] = "kw-pylance-tooling",
            ["rust-cross-build"] = "kw-rust-cross-build",
            ["sql-server-reference"] = "kw-sql-server-reference",
            ["tauri-v2-reference"] = "kw-tauri-v2-reference"
        };

    /// <summary>True for lowercase letters and digits in hyphen-separated, non-empty groups: <c>^[a-z0-9]+(-[a-z0-9]+)*$</c>.</summary>
    public static bool IsValid(string? name) =>
        !string.IsNullOrEmpty(name)
        && name.Split('-').All(part => part.Length > 0 && part.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9')));
}
