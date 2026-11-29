using KyberWeave.Testing.Squad;
using System.Text;
using System.Text.RegularExpressions;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Model;
using KyberWeave.Core.Squad.Parsing;
using KyberWeave.Core.Squad.Rendering;
using KyberWeave.Tests.Fakes;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// <c>dev-hard</c> is a separate model profile with a row for every harness, and each primary agent
/// without a pin (<c>conductor</c>, <c>kw-conductor</c>) has no model profile at all: it renders no model
/// on any harness and runs on the model its session started with.
/// </summary>
public sealed class ModelProfileOptionalTests
{
    private static SquadSource Source => CanonicalSquadTree.SharedSource;

    private static readonly Regex ModelKey = new(
        @"^\s*""?model""?\s*[:=]", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    [Fact]
    public void DevHardExistsAndOrchestrationIsGone()
    {
        IReadOnlyDictionary<string, SquadModelProfile> profiles = Source.ModelProfiles.Profiles;

        Assert.True(profiles.ContainsKey("dev-hard"));
        Assert.False(profiles.ContainsKey("orchestration"));
    }

    [Fact]
    public void DevHardHasARowForEveryHarnessAndRunsAStrongerModelThanTheTierBelowIt()
    {
        IReadOnlyDictionary<string, SquadModelProfile> profiles = Source.ModelProfiles.Profiles;
        SquadModelProfile devHard = profiles["dev-hard"];
        SquadModelProfile architect = profiles["architect"];
        SquadModelProfile general = profiles["general"];

        Assert.Equal(architect.HarnessModels.Keys.Order(StringComparer.Ordinal), devHard.HarnessModels.Keys.Order(StringComparer.Ordinal));
        foreach ((string harness, string value) in devHard.HarnessModels)
        {
            // The step up from dev-medium must change the model, so no row may match `general`'s.
            // A harness `general` does not name would make the step-up uncheckable there, so say
            // that in the failure instead of letting the dictionary indexer throw.
            Assert.True(
                general.HarnessModels.TryGetValue(harness, out string? generalValue),
                $"general has no '{harness}' row to compare with dev-hard's '{value}'.");
            Assert.NotEqual(generalValue, value);
        }
    }

    [Fact]
    public void EveryAgentWithoutAModelProfileIsAPrimaryAgentAndTheRestKeepTheirs()
    {
        SquadSource source = Source;

        string[] withoutProfile = [.. source.Agents
            .Where(agent => string.IsNullOrWhiteSpace(agent.ModelProfile))
            .Select(agent => agent.Name)
            .Order(StringComparer.Ordinal)];
        Assert.Equal(["conductor", "kw-conductor"], withoutProfile);
        Assert.All(
            source.Agents.Where(agent => withoutProfile.Contains(agent.Name)),
            agent => Assert.Equal(SquadInvocation.Primary, agent.Invocation));

        foreach (SquadAgent agent in source.Agents.Where(agent => !withoutProfile.Contains(agent.Name)))
        {
            Assert.True(
                source.ModelProfiles.Profiles.ContainsKey(agent.ModelProfile),
                $"Agent '{agent.Name}' names unknown profile '{agent.ModelProfile}'.");
        }
    }

    [Fact]
    public void EveryAgentWithoutAModelProfileResolvesNoModelOnAnyHarness()
    {
        SquadSource source = Source;
        SquadAgent[] unpinned = [.. source.Agents.Where(agent => string.IsNullOrWhiteSpace(agent.ModelProfile))];

        Assert.NotEmpty(unpinned);
        Assert.All(unpinned, agent => Assert.Equal(SquadInvocation.Primary, agent.Invocation));

        foreach (SquadAgent agent in unpinned)
        {
            // Every harness the shipped profiles name, so a harness added there is checked here too.
            foreach (string harness in source.ModelProfiles.Profiles.Values
                         .SelectMany(profile => profile.HarnessModels.Keys)
                         .Distinct(StringComparer.Ordinal))
            {
                Assert.Null(SquadHarnessLowering.ResolveModel(
                    agent, source.ModelProfiles.Profiles, harness, SquadModelPolicy.InheritOmitted));
            }
        }
    }

    [Fact]
    public async Task TheRenderedUnpinnedAgentsNameNoModelOnAnyHarness()
    {
        foreach (SquadTarget target in Enum.GetValues<SquadTarget>())
        {
            SquadRenderResult render = await TestSquadCorpus.GetProjectRenderAsync(target);
            SquadDeploymentFile[] unpinned = [.. render.Files.Where(file =>
                file.RelativePath.Contains("conductor", StringComparison.OrdinalIgnoreCase))];
            if (unpinned.Length == 0)
            {
                continue;
            }

            foreach (SquadDeploymentFile file in unpinned)
            {
                string text = Encoding.UTF8.GetString(file.Content.Span);
                Assert.DoesNotMatch(ModelKey, text);
            }
        }
    }
}
