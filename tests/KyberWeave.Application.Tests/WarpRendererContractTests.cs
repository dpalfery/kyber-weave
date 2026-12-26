using KyberWeave.Testing.Squad;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Tests.Fakes;
using KyberWeave.Core.Squad.Model;
using KyberWeave.Core.Squad.Parsing;
using KyberWeave.Core.Squad.Rendering;
using Xunit;
using YamlDotNet.RepresentationModel;
using static KyberWeave.Tests.Fakes.SquadRenderedOutput;

namespace KyberWeave.Tests;

/// <summary>
/// Renders the real, checked-in canonical Squad source (<c>products/kyber-squad</c>), copied into an in-memory file system, through
/// <see cref="WarpRenderer"/> and pins the fallback role-skill contract
/// (skills under <c>.warp/skills/</c>, no native agent files).
/// </summary>
/// <remarks>
/// Counts and collision sets are derived from the loaded <see cref="SquadSource"/> so the
/// suite tracks the shipped corpus rather than hardcoded literals that would silently drift.
/// </remarks>
public sealed class WarpRendererContractTests : IDisposable
{
    /// <summary>
    /// The expected permission-degradation roster is derived from the loaded capability
    /// profiles' own declared vocabulary, mirroring the renderer's source of truth.
    /// </summary>
    private static bool HasNonDenyCapability(SquadCapabilityProfiles profiles, SquadCapabilityProfile profile) =>
        profiles.Capabilities.Any(capability =>
            profile.Permissions.TryGetValue(capability, out SquadPermissionDecision decision) &&
            decision != SquadPermissionDecision.Deny);

    public void Dispose()
    {
        // No disposable state: the suite only reads the checked-in corpus. IDisposable is
        // implemented per the test-coding-standard so adding fixtures later has a home.
    }

    /// <summary>
    /// Warp's own decisions on the real corpus: with no agent primitive, every agent lowers onto a
    /// skill — a shared identity reuses its canonical skill, a distinct-body collision ships beside
    /// it as <c>role-&lt;name&gt;</c> carrying the agent body, and every other agent under its own
    /// name — each with one <c>role-skill-fallback</c> record, and every non-deny decision is
    /// recorded as inexpressible. The canonical skill documents are the shared pipeline's, checked
    /// in <see cref="Squad.SquadRendererSharedContractTests"/>.
    /// </summary>
    [Fact]
    public async Task RenderAsync_Warp_RendersTheRealCanonicalCorpus()
    {
        CanonicalSquadTree tree = CanonicalSquadTree.Create();
        SquadSource source = tree.Load();
        HashSet<string> shared = RoleSkillSharedIdentities(source);
        HashSet<string> collisions = RoleSkillCollisions(source);
        // The removal left no distinct-body collision: every agent identity a canonical skill also carries is a
        // declared shared identity, so none lowers to a role-prefixed skill. A collision added later is derived
        // here, and the loop below asserts the projection it demands.
        Assert.Empty(collisions);

        SquadRenderResult result = await tree.Registry([new WarpRenderer()]).RenderAsync(
            tree.Prepare(new SquadRenderRequest(tree.ProductRoot, [SquadTarget.Warp], SquadDeploymentScope.Project)));

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.DoesNotContain(result.Files, f => f.RelativePath.Contains("/agents/", StringComparison.OrdinalIgnoreCase));
        foreach (SquadAgent agent in source.Agents)
        {
            string outputIdentity = collisions.Contains(agent.Name) ? $"role-{agent.Name}" : agent.Name;
            SquadDegradationRecord fallback = Assert.Single(
                result.Degradations,
                d => d.CanonicalIdentity == agent.Name && d.Code == "role-skill-fallback");
            Assert.Equal(outputIdentity, fallback.OutputIdentity);

            if (shared.Contains(agent.Name))
            {
                Assert.DoesNotContain(result.Files, f => f.RelativePath == $".warp/skills/role-{agent.Name}/SKILL.md");
                continue;
            }

            SquadDeploymentFile file = Assert.Single(
                result.Files,
                f => f.RelativePath == $".warp/skills/{outputIdentity}/SKILL.md");
            Assert.Equal(outputIdentity, RequireScalar(ReadFrontmatter(file), "name"));
            Assert.Equal(
                NormalizeBody(TestSquadCorpus.ExpectedBodyText(SquadTarget.Warp, agent)),
                ReadBody(file));
        }

        Assert.Equal(
            source.Agents
                .Where(a => HasNonDenyCapability(source.CapabilityProfiles, source.CapabilityProfiles.Profiles[a.CapabilityProfile]))
                .Select(a => a.Name)
                .Order(StringComparer.Ordinal),
            result.Degradations
                .Where(d => d.Code == "permission-not-expressible")
                .Select(d => d.CanonicalIdentity)
                .Order(StringComparer.Ordinal));
    }
    private static string NormalizeBody(string body)
    {
        string normalized = body.Replace("\r\n", "\n", StringComparison.Ordinal);
        return normalized.EndsWith('\n') ? normalized : normalized + "\n";
    }
}
