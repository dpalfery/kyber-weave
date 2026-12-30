namespace KyberWeave.Core.Squad.Deployment;

/// <summary>Finds the skill a deployed path belongs to.</summary>
internal static class SquadSkillPaths
{
    private const string SkillsFolder = "skills";

    /// <summary>
    /// Returns how many leading segments name the skill's own folder (<c>.claude/skills/&lt;name&gt;</c> is three),
    /// or null when the path is not inside a skill folder. The skills folder is at the top of the deployment root, or
    /// directly inside the harness's dot folder; one further down belongs to an agent or a skill.
    /// </summary>
    /// <param name="segments">The path's segments, without empty ones.</param>
    public static int? SkillFolderDepth(IReadOnlyList<string> segments)
    {
        int index = segments.Count > 0 && segments[0].StartsWith('.') ? 1 : 0;
        return segments.Count > index + 1 && string.Equals(segments[index], SkillsFolder, StringComparison.Ordinal)
            ? index + 2
            : null;
    }
}
