using System.ComponentModel;
using System.Reflection;
using KyberWeave.Core.Skills.Model;
using KyberWeave.Core.Skills.Validation;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>Scores an MCP tool's description by the rules a skill's description is held to, because both route an agent.</summary>
internal static class ToolRoutingMetadata
{
    /// <summary>Scores the description a tool method carries.</summary>
    /// <param name="toolName">The tool's published name.</param>
    /// <param name="tool">The method that implements it.</param>
    /// <param name="instructions">The one-line body the scored skill is given.</param>
    internal static DescriptionScore Score(string toolName, MethodInfo tool, string instructions)
    {
        DescriptionAttribute? description = tool.GetCustomAttribute<DescriptionAttribute>();
        Assert.True(
            description is not null,
            $"The '{toolName}' tool must carry a [Description] written as routing metadata.");

        return DescriptionScorer.Score(new Skill
        {
            SkillFilePath = $"/tmp/{toolName}/SKILL.md",
            DirectoryPath = $"/tmp/{toolName}",
            Frontmatter = new SkillFrontmatter
            {
                Name = toolName,
                Description = description!.Description
            },
            RawFrontmatter = $"name: {toolName}\ndescription: {description!.Description}",
            InstructionsBody = "# Instructions\n" + instructions
        });
    }

    /// <summary>Asserts a description opens specifically, says when to use the tool and names its keywords.</summary>
    internal static void AssertRoutes(DescriptionScore score)
    {
        Assert.Equal(35, score.Components.Single(c => c.Name == "Trigger clause").Points);
        Assert.Equal(15, score.Components.Single(c => c.Name == "Specific opening").Points);
        Assert.Equal(15, score.Components.Single(c => c.Name == "Trigger keywords").Points);
    }
}
