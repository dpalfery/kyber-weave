using KyberWeave.Core.Squad.Deployment;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// A receipt path is retained retired state only when the folder directly under
/// <c>skills</c> has exactly a retired skill's name. Each retired skill also
/// carries the place its content moved to, which doctor reports with the warning.
/// </summary>
public sealed class SquadRetiredSkillsTests
{
    /// <summary>
    /// A lookalike directory (<c>my-second-brainstorm</c>) shares the retired
    /// name's characters but is a different skill, so it is not retained state.
    /// </summary>
    [Fact]
    public void LookalikeSegmentIsNotARetiredSkillPath()
    {
        Assert.False(SquadRetiredSkills.IsRetiredSkillPath("skills/my-second-brainstorm/notes.md"));
    }

    /// <summary>An exact retired skill segment still reports as a retired skill path.</summary>
    [Fact]
    public void ExactSegmentIsARetiredSkillPath()
    {
        Assert.True(SquadRetiredSkills.IsRetiredSkillPath("skills/second-brain/SKILL.md"));
    }

    /// <summary>
    /// A receipt holding only a lookalike path retains no retired files, so doctor
    /// would not warn about it.
    /// </summary>
    [Fact]
    public void LookalikeReceiptPathIsNotRetained()
    {
        SquadReceipt receipt = new(
            Schema: "kyber-squad.receipt/v1",
            Scope: SquadDeploymentScope.Project,
            TargetRoot: ".",
            InstalledAtUtc: new DateTimeOffset(2026, 11, 18, 9, 0, 0, TimeSpan.Zero),
            Degradations: [],
            Files: [new SquadOwnedFile("skills/my-second-brainstorm/notes.md", "0".PadRight(64, '0'), "claude", Adopted: false)]);

        Assert.Empty(SquadRetiredSkills.FindRetainedReceiptPaths(receipt));
    }

    /// <summary>
    /// A retired technology skill resolves to exactly the standards templates its rules moved
    /// into, and the sentence names the command that adopts them. Asserting the whole ordered
    /// list, not a substring, means a swapped, dropped or extra template fails.
    /// </summary>
    /// <param name="name">The retired skill directory name.</param>
    /// <param name="technologies">The standards templates that now hold its rules, in order, space-separated.</param>
    [Theory]
    [InlineData("csharp-dev", "csharp")]
    [InlineData("dal-dev", "data-access-layer sql-server")]
    [InlineData("maui-dev", "maui")]
    [InlineData("typescript-dev", "typescript")]
    [InlineData("rust-dev", "rust")]
    [InlineData("python-dev", "python")]
    [InlineData("go-dev", "go")]
    [InlineData("csp-security", "csharp")]
    public void TechnologySkillNamesItsStandardsTemplate(string name, string technologies)
    {
        SquadRetiredSkill skill = Assert.IsType<SquadRetiredSkill>(SquadRetiredSkills.Find(name));
        string[] expected = technologies.Split(' ');

        Assert.Equal(expected, StandardsTemplatesNamedBy(skill.NewHome));
        string standards = expected.Length == 1 ? expected[0] : $"\"{technologies}\"";
        Assert.Contains(
            $"kyber-weave docs init . --standards {standards}",
            skill.NewHome,
            StringComparison.Ordinal);
    }

    /// <summary>The ordered technology names in the sentence's "rules moved to ... standards templates" clause.</summary>
    private static string[] StandardsTemplatesNamedBy(string newHome)
    {
        const string lead = "The rules moved to ";
        Assert.StartsWith(lead, newHome, StringComparison.Ordinal);
        int end = newHome.IndexOf(" standards template", StringComparison.Ordinal);
        Assert.True(end > lead.Length, $"'{newHome}' names no standards template.");
        // Each name sits between a pair of backticks in "`a`" or "`a` and `b`", so the odd pieces are the names.
        return [.. newHome[lead.Length..end].Split('`').Where((_, index) => index % 2 == 1)];
    }

    /// <summary>
    /// <c>github-devops</c> split across two templates, so its sentence names both and
    /// adopts both at once.
    /// </summary>
    [Fact]
    public void GitHubDevopsNamesBothOfItsStandardsTemplates()
    {
        SquadRetiredSkill skill = Assert.IsType<SquadRetiredSkill>(SquadRetiredSkills.Find("github-devops"));

        Assert.Contains("`github-actions` and `csharp` standards templates", skill.NewHome, StringComparison.Ordinal);
        Assert.Contains("--standards \"github-actions csharp\"", skill.NewHome, StringComparison.Ordinal);
    }

    /// <summary>
    /// A lookalike technology skill name (<c>csharp-dev-extra</c>) is a different skill, so doctor
    /// does not treat it as retired state. The malformed spellings below are the paths the parser
    /// must still read correctly: it drops empty segments, splits either separator, and requires
    /// the skill segment to match exactly, including case, while a trailing carriage return on the
    /// file name leaves the skill's own segment untouched.
    /// </summary>
    /// <param name="path">The receipt-relative path being judged.</param>
    /// <param name="retired">Whether the path names the <c>csharp-dev</c> directory.</param>
    [Theory]
    [InlineData("skills/csharp-dev-extra/SKILL.md", false)]
    [InlineData("", false)]
    [InlineData("skills//csharp-dev/SKILL.md", true)]
    [InlineData("skills/CSharp-Dev/SKILL.md", false)]
    [InlineData("skills\\csharp-dev\\SKILL.md", true)]
    [InlineData("skills/csharp-dev/SKILL.md\r", true)]
    [InlineData(".claude/skills/csharp-dev/SKILL.md", true)]
    [InlineData(".claude/agents/csharp-dev/references/x.md", false)]
    [InlineData(".claude/skills/kw-setup/references/csharp-dev/x.md", false)]
    [InlineData(".agents/agents/architect/references/skills/csharp-dev/x.md", false)]
    [InlineData("agents/architect/references/skills/csharp-dev/x.md", false)]
    [InlineData("agents/skills/csharp-dev/x.md", false)]
    [InlineData("csharp-dev/SKILL.md", false)]
    public void MalformedTechnologyPathMatchesOnlyWhenItStillNamesTheSkill(string path, bool retired)
    {
        Assert.Equal(retired, SquadRetiredSkills.IsRetiredSkillPath(path));
    }

    /// <summary>
    /// A leftover comment-fixing skill would still match "fix the comments on this pull request",
    /// so doctor names its one replacement.
    /// </summary>
    /// <param name="name">The retired skill directory name.</param>
    [Theory]
    [InlineData("code-review-loop")]
    [InlineData("kilo-review-loop")]
    [InlineData("pr-review-fix-comments")]
    public void CommentFixingSkillNamesTheReviewLoopSkill(string name)
    {
        SquadRetiredSkill skill = Assert.IsType<SquadRetiredSkill>(SquadRetiredSkills.Find(name));

        Assert.Equal(
            "The `kw-review-loop` skill replaces it; `squad update` deploys that skill.",
            skill.NewHome);
    }

    /// <summary>A retained receipt path reports the skill whose directory it names.</summary>
    [Fact]
    public void RetainedTechnologyPathNamesItsRetiredSkill()
    {
        SquadReceipt receipt = new(
            Schema: SquadStateSchemas.ReceiptSchemaV3,
            Scope: SquadDeploymentScope.Global,
            TargetRoot: "/home",
            InstalledAtUtc: new DateTimeOffset(2026, 11, 18, 9, 0, 0, TimeSpan.Zero),
            Degradations: [],
            Files: [new SquadOwnedFile("skills/dal-dev/SKILL.md", "0".PadRight(64, '0'), "claude", Adopted: false)]);

        SquadRetiredSkillClaim claim = Assert.Single(SquadRetiredSkills.FindRetainedReceiptPaths(receipt));

        Assert.Equal("dal-dev", claim.Skill.Name);
        Assert.Equal("skills/dal-dev/SKILL.md", claim.RelativePath);
        Assert.Contains(
            "`data-access-layer` and `sql-server` standards templates",
            claim.Skill.NewHome,
            StringComparison.Ordinal);
    }
}
