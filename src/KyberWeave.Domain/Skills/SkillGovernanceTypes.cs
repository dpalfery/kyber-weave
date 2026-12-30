using KyberWeave.Core.Diagnostics;
using KyberWeave.Core.Skills.Model;

namespace KyberWeave.Domain.Skills;

/// <summary>How a <c>skill pack</c> run ended.</summary>
public enum SkillPackStatus
{
    /// <summary>The archive was written.</summary>
    Packed,

    /// <summary>The directory holds no SKILL.md.</summary>
    NoSkillFile,

    /// <summary>Spec validation failed and the pack was refused.</summary>
    ValidationFailed
}

/// <summary>The outcome of packing one skill.</summary>
/// <param name="Status">How the run ended.</param>
/// <param name="Name">The skill's name, when it was parsed.</param>
/// <param name="Output">The archive path, when it was written.</param>
/// <param name="BundledFiles">How many resource files the archive carries besides SKILL.md.</param>
/// <param name="Report">The validation findings; empty unless validation ran.</param>
public sealed record SkillPackResult(SkillPackStatus Status, string Name, string Output, int BundledFiles, DiagnosticReport Report);

/// <summary>How a <c>skill new</c> run ended.</summary>
public enum SkillScaffoldStatus
{
    /// <summary>The skill folder was created.</summary>
    Created,

    /// <summary>The name is not lowercase letters, digits and single hyphens.</summary>
    InvalidName,

    /// <summary>A folder of that name already exists.</summary>
    AlreadyExists
}

/// <summary>The outcome of scaffolding one skill.</summary>
/// <param name="Status">How the run ended.</param>
/// <param name="Directory">The skill folder, resolved against the output directory.</param>
public sealed record SkillScaffoldResult(SkillScaffoldStatus Status, string Directory);

/// <summary>The findings of a lint run together with the skills it read.</summary>
/// <param name="Report">Every lint finding.</param>
/// <param name="Skills">The skills that parsed.</param>
public sealed record SkillLintResult(DiagnosticReport Report, SkillSet Skills);
