using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Skills;

namespace KyberWeave.Contracts.Services;

/// <summary>
/// Answers which KW skills a technology and a role agent get, and loads one by name. The repository's
/// pool wins a name over the shipped one.
/// </summary>
/// <remarks>
/// A name arrives from a caller, so the catalog checks its spelling and that it is a known skill before
/// it builds any path from it.
/// </remarks>
public interface IKwSkillCatalog
{
    /// <summary>Lists the skills for a technology and a role agent.</summary>
    /// <param name="technology">The technology, or null for none. Its parent (<c>builds-on</c>) is listed first.</param>
    /// <param name="roleAgent">The agent name, or null for none; mapped to a role folder.</param>
    KwSkillList SkillsFor(string? technology, string? roleAgent);

    /// <summary>Loads one skill. A renamed shipped skill also answers to its old name.</summary>
    /// <param name="name">The skill name; trimmed before use. The result carries the current name.</param>
    KwSkillLoadResult Load(string name);

    /// <summary>Gets the name a skill goes by now: the name itself when a skill has it, the <c>kw-</c> name
    /// when it is a shipped skill's old name, or null when no skill answers to it.</summary>
    /// <param name="name">The name asked for.</param>
    /// <param name="known">What <see cref="Names"/> answered. The caller passes it so that asking about many
    /// names reads the pools once.</param>
    string? CurrentName(string name, IReadOnlyList<string> known);

    /// <summary>Gets every skill name in either pool, in ordinal order.</summary>
    IReadOnlyList<string> Names();
}

/// <summary>Builds the catalog for one checkout, like the task prompt service's factory.</summary>
public interface IKwSkillCatalogFactory
{
    /// <summary>Builds the catalog over <paramref name="repositoryRoot"/>'s documentation roots.</summary>
    /// <param name="repositoryRoot">The checkout whose skills the catalog reads.</param>
    /// <param name="config">The effective host configuration, which places the docs roots and declares the roles.</param>
    IKwSkillCatalog ForRepository(string repositoryRoot, KyberWeaveConfig config);
}
