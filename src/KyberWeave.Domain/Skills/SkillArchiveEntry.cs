namespace KyberWeave.Domain.Skills;

/// <summary>One file bundled into a skill archive.</summary>
/// <param name="SourcePath">The file on disk.</param>
/// <param name="EntryName">The entry's path inside the archive.</param>
public readonly record struct SkillArchiveEntry(string SourcePath, string EntryName);
