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

    /// <summary>Loads one skill.</summary>
    /// <param name="name">The skill name; trimmed before use.</param>
    KwSkillLoadResult Load(string name);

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
