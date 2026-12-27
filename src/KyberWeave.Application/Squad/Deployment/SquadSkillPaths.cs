namespace KyberWeave.Core.Squad.Deployment;

/// <summary>Finds the skill a deployed path belongs to.</summary>
internal static class SquadSkillPaths
{
    private const string SkillsFolder = "skills";

    /// <summary>
    /// Returns how many leading segments name the skill's own folder (<c>.claude/skills/&lt;name&gt;</c> is three),
    /// or null when the path is not inside a skill folder.
    /// </summary>
    /// <param name="segments">The path's segments, without empty ones.</param>
    public static int? SkillFolderDepth(IReadOnlyList<string> segments)
    {
        for (int index = 0; index < segments.Count - 1; index++)
        {
            if (string.Equals(segments[index], SkillsFolder, StringComparison.Ordinal))
                return index + 2;
        }

        return null;
    }
}
