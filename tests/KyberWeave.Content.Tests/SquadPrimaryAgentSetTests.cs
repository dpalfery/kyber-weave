using KyberWeave.Core.Squad.Model;
using KyberWeave.Testing.Squad;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
///     Pins the shipped roster's primary agents: the receipt assertions elsewhere select one primary by
///     name, which only says that primary exists, so this class says the whole primary set is the five
///     declared agents and that only the bug-crusher is a shared identity.
/// </summary>
public sealed class SquadPrimaryAgentSetTests
{
    private static SquadSource Source => CanonicalSquadTree.SharedSource;

    [Fact]
    public void ThePrimarySetIsExactlyTheFiveDeclaredPrimaryAgents()
    {
        SquadSource source = Source;

        string[] primaries =
        [
            .. source.Agents
                .Where(agent => agent.Invocation == SquadInvocation.Primary)
                .Select(agent => agent.Name)
                .Order(StringComparer.Ordinal)
        ];

        Assert.Equal(["bug-crusher", "conductor", "kw-conductor", "kw-conductor-v4", "product-owner"], primaries);

        // The bug-crusher is the one declared shared identity: it reuses its canonical skill as
        // the entry point. Every other primary is lowered from its own agent body, which includes
        // product-owner since its skill became kw-spec.
        HashSet<string> sharedIdentities = source.FallbackProfiles.Profiles.Values
            .SelectMany(profile => profile.SharedIdentities)
            .ToHashSet(StringComparer.Ordinal);
        string[] nonSharedPrimaries =
        [
            .. source.Agents
                .Where(agent => agent.Invocation == SquadInvocation.Primary
                                && !sharedIdentities.Contains(agent.Name))
                .Select(agent => agent.Name)
                .Order(StringComparer.Ordinal)
        ];

        Assert.Equal(["conductor", "kw-conductor", "kw-conductor-v4", "product-owner"], nonSharedPrimaries);
    }
}
