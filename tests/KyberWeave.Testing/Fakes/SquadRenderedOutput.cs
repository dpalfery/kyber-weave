using System.Text;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Model;
using KyberWeave.Core.Squad.Rendering;
using Xunit;
using YamlDotNet.RepresentationModel;

namespace KyberWeave.Tests.Fakes;

/// <summary>
/// Reads rendered Squad output back for assertions. Shared by the harness contract suites, which
/// each used to carry an identical private copy.
/// </summary>
internal static class SquadRenderedOutput
{
    /// <summary>Every identity a fallback profile declares as shared between an agent and a skill.</summary>
    internal static HashSet<string> SharedIdentities(SquadSource source) =>
        source.FallbackProfiles.Profiles.Values
            .SelectMany(profile => profile.SharedIdentities)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The shared identities whose canonical skill a native renderer suppresses because the agent
    /// file already carries the same body.
    /// </summary>
    internal static HashSet<string> SuppressedSkillIdentities(SquadSource source) =>
        SquadSharedIdentityProjection.SuppressedSkillIdentities(source, SharedIdentities(source));

    /// <summary>Splits an LF-normalized <c>---</c>-fenced YAML frontmatter block from its body.</summary>
    internal static (YamlMappingNode Frontmatter, string Body) SplitFrontmatter(string text, string identity)
    {
        const string delimiter = "---\n";
        Assert.True(
            text.StartsWith(delimiter, StringComparison.Ordinal),
            $"'{identity}' is missing the opening frontmatter delimiter.");
        int end = text.IndexOf("\n---\n", delimiter.Length, StringComparison.Ordinal);
        Assert.True(end > 0, $"'{identity}' is missing a closing '---' frontmatter delimiter.");

        string yaml = text[delimiter.Length..(end + 1)];
        string body = text[(end + 5)..];

        YamlStream stream = new();
        stream.Load(new StringReader(yaml));
        Assert.True(
            stream.Documents.Count == 1,
            $"'{identity}' frontmatter holds {stream.Documents.Count} YAML documents; expected exactly one.");
        YamlMappingNode root = Assert.IsType<YamlMappingNode>(stream.Documents[0].RootNode);
        return (root, body);
    }

    /// <summary>Reads a required scalar, naming the keys that are present when it is missing.</summary>
    internal static string RequireScalar(YamlMappingNode node, string key, string identity) =>
        Assert.IsType<YamlScalarNode>(RequireNode(node, key, identity)).Value
            ?? throw new InvalidOperationException($"'{identity}' key '{key}' has a null scalar value.");

    /// <summary>Reads a required scalar of a node that belongs to no named agent or skill.</summary>
    internal static string RequireScalar(YamlMappingNode node, string key) => RequireScalar(node, key, "rendered output");

    /// <summary>Reads a required nested mapping, naming the keys that are present when it is missing.</summary>
    internal static YamlMappingNode RequireMapping(YamlMappingNode node, string key, string identity) =>
        Assert.IsType<YamlMappingNode>(RequireNode(node, key, identity));

    /// <summary>Reads a required sequence, naming the keys that are present when it is missing.</summary>
    internal static YamlSequenceNode RequireSequence(YamlMappingNode node, string key, string identity) =>
        Assert.IsType<YamlSequenceNode>(RequireNode(node, key, identity));

    /// <summary>The frontmatter of a rendered file, named by its path in a failure.</summary>
    internal static YamlMappingNode ReadFrontmatter(SquadDeploymentFile file) =>
        SplitFrontmatter(Encoding.UTF8.GetString(file.Content.Span), file.RelativePath).Frontmatter;

    /// <summary>The body below a rendered file's frontmatter.</summary>
    internal static string ReadBody(SquadDeploymentFile file) =>
        SplitFrontmatter(Encoding.UTF8.GetString(file.Content.Span), file.RelativePath).Body;

    /// <summary>
    /// The identities the role-skill fallback profile shares, read from the loaded source, which the renderer also uses,
    /// rather than a literal roster that could drift from profiles/fallbacks.yml.
    /// </summary>
    internal static HashSet<string> RoleSkillSharedIdentities(SquadSource source) =>
        source.FallbackProfiles.Profiles.TryGetValue("role-skill", out SquadFallbackProfile? profile)
            ? profile.SharedIdentities.ToHashSet(StringComparer.Ordinal)
            : [];

    /// <summary>
    /// The agents whose name is also a canonical skill's, less the shared identities, which reuse the skill rather than
    /// emitting a role-prefixed one. Derived from the source, so a suite tracks the corpus.
    /// </summary>
    internal static HashSet<string> RoleSkillCollisions(SquadSource source)
    {
        HashSet<string> skillNames = source.Skills.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        HashSet<string> shared = RoleSkillSharedIdentities(source);
        return source.Agents
            .Where(a => skillNames.Contains(a.Name) && !shared.Contains(a.Name))
            .Select(a => a.Name)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static YamlNode RequireNode(YamlMappingNode node, string key, string identity)
    {
        if (node.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value))
        {
            return value;
        }

        string presentKeys = string.Join(", ", node.Children.Keys
            .OfType<YamlScalarNode>()
            .Select(existing => existing.Value ?? "<null>"));
        throw new InvalidOperationException(
            $"'{identity}' frontmatter is missing required key '{key}'. Present keys: {presentKeys}.");
    }

    /// <summary>A canonical description as a single-line YAML scalar holds it: its lines trimmed and joined by one space.</summary>
    internal static string CollapseToSingleLine(string value)
    {
        return string.Join(
            ' ',
            value.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }
}
