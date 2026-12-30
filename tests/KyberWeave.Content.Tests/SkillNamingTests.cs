using KyberWeave.Core.Docs.KwSkills;
using KyberWeave.Core.Skills.Model;
using KyberWeave.Core.Skills.Parsing;
using KyberWeave.Tests.Corpus;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// Holds the skill naming rule (ADR 0097) over every skill folder this repository ships or uses: the name starts
/// with <c>kw-</c>, equals the folder, matches no agent or MCP server, and has a description short enough to list.
/// </summary>
/// <remarks>
/// The two lists hold what predates the rule. They only shrink: a new skill never goes on them, and a pull request
/// that renames, trims or deletes a listed skill deletes its line, because a line that is no longer needed fails.
/// </remarks>
public sealed class SkillNamingTests
{
    private const string Prefix = "kw-";
    private const int DescriptionLimit = 350;

    private static readonly ICorpusSource Corpus = CheckoutCorpusSource.Checkout;

    private static readonly string[] SkillRoots =
    [
        "products/kyber-squad/skills",
        ".apm/skills",
        "products/kyber-squad/standards/skills",
        "docs/standards/skills",
        ".claude/skills"
    ];

    private static readonly string[] McpServers = ["kw-docs", "kw-dash", "kw-arbiter"];

    /// <summary>Skills still under their old names; they are exempt from the prefix, clash and length checks.</summary>
    private static readonly string[] OldNames =
    [
        "products/kyber-squad/skills/app-docs-standard",
        "products/kyber-squad/skills/architecture-decision-record",
        "products/kyber-squad/skills/azure-cli",
        "products/kyber-squad/skills/azure-naming",
        "products/kyber-squad/skills/bug-crusher",
        "products/kyber-squad/skills/change-scope",
        "products/kyber-squad/skills/code-review-loop",
        "products/kyber-squad/skills/code-review",
        "products/kyber-squad/skills/create-pull-request",
        "products/kyber-squad/skills/delivery-execution",
        "products/kyber-squad/skills/dp-code-reviewer",
        "products/kyber-squad/skills/github-cli",
        "products/kyber-squad/skills/kilo-review-loop",
        "products/kyber-squad/skills/lm-studio-cli",
        "products/kyber-squad/skills/pr-review-fix-comments",
        "products/kyber-squad/skills/product-owner",
        "products/kyber-squad/skills/review-council",
        "products/kyber-squad/skills/security-review",
        "products/kyber-squad/skills/setup-dev-environment",
        "products/kyber-squad/skills/task-gate",
        ".apm/skills/codegraph",
        ".apm/skills/kyber-docs-authoring",
        ".apm/skills/kyber-docs-integrity-review",
        ".apm/skills/kyber-docs-onboarding-and-assessment",
        ".apm/skills/kyber-weave-cli",
        ".apm/skills/kyber-weave-model-profile",
        ".apm/skills/spec-conductor",
        "products/kyber-squad/standards/skills/aws-cli-queries",
        "products/kyber-squad/standards/skills/azure-resource-inspection",
        "products/kyber-squad/standards/skills/dotnet-build-diagnostics",
        "products/kyber-squad/standards/skills/go-gates",
        "products/kyber-squad/standards/skills/maui-environment-doctor",
        "products/kyber-squad/standards/skills/pylance-tooling",
        "products/kyber-squad/standards/skills/rust-cross-build",
        "products/kyber-squad/standards/skills/sql-server-reference",
        "products/kyber-squad/standards/skills/tauri-v2-reference",
        "docs/standards/skills/dotnet-build-diagnostics",
        "docs/standards/skills/rust-cross-build",
        "docs/standards/skills/tauri-v2-reference",
        ".claude/skills/conductor-hill-climb",
        ".claude/skills/product-owner"
    ];

    /// <summary>
    /// The shipped on-demand skills that had a name without the prefix, in ordinal order. Unlike
    /// <see cref="OldNames"/> it does not shrink as they are renamed: a line leaves only with its
    /// <see cref="KwSkillNames.Renamed"/> entry, two minor releases after the rename ships (ADR 0097 point 6).
    /// </summary>
    private static readonly string[] ShippedOnDemandBeforeThePrefix =
    [
        "aws-cli-queries",
        "azure-resource-inspection",
        "dotnet-build-diagnostics",
        "go-gates",
        "maui-environment-doctor",
        "pylance-tooling",
        "rust-cross-build",
        "sql-server-reference",
        "tauri-v2-reference"
    ];

    /// <summary>Skills that have the prefix but still carry a description over the limit.</summary>
    private static readonly string[] LongDescriptions = [".apm/skills/kw-onboarding"];

    [Fact]
    public void EverySkillNameEqualsItsFolder()
    {
        foreach ((string folder, Skill skill) in Skills())
            Assert.True(
                NameOf(folder) == skill.Frontmatter.Name,
                $"{folder}/SKILL.md is named '{skill.Frontmatter.Name}'. Make the name and the folder equal.");
    }

    [Fact]
    public void EverySkillNameHasThePrefixUnlessItIsAKnownOldName()
    {
        string[] unprefixed = [.. Skills().Select(skill => skill.Folder).Where(folder => !HasPrefix(folder))];

        AssertExactly(OldNames, unprefixed, $"Name a skill '{Prefix}<what it does>' (ADR 0097)");
    }

    [Theory]
    [InlineData("kw-go-gates", true)]
    [InlineData("go-gates", false)]
    [InlineData("kw-", false)]
    [InlineData("kw-Bad_Name", false)]
    [InlineData("kw-two--hyphens", false)]
    public void ANameNeedsThePrefixAndTheFullForm(string name, bool fits) =>
        Assert.Equal(fits, HasPrefix($".apm/skills/{name}"));

    /// <summary>Users' own skill lists hold these names, so each must go on working after its skill is renamed.</summary>
    [Fact]
    public void ExactlyTheShippedOnDemandSkillsThatWereRenamedAnswerToTheirOldName()
    {
        Assert.Equal(
            ShippedOnDemandBeforeThePrefix,
            KwSkillNames.Renamed.Keys.Order(StringComparer.Ordinal));
        Assert.All(KwSkillNames.Renamed, rename => Assert.Equal(Prefix + rename.Key, rename.Value));
    }

    [Fact]
    public void NoPrefixedSkillSharesANameWithAnAgentOrMcpServer()
    {
        string[] taken =
        [
            .. Corpus.EnumerateFiles("products/kyber-squad/agents", "*.md", recursive: false)
                .Select(file => Path.GetFileNameWithoutExtension(file)),
            .. McpServers
        ];
        Assert.Contains("conductor", taken);

        foreach (string folder in Skills().Select(skill => skill.Folder).Where(HasPrefix))
            Assert.False(
                taken.Contains(NameOf(folder), StringComparer.OrdinalIgnoreCase),
                $"{folder} has the name of an agent or MCP server. Choose another name.");
    }

    [Fact]
    public void EveryPrefixedSkillDescriptionFitsTheLimitUnlessItIsAKnownLongOne()
    {
        string[] undescribed =
        [
            .. Skills()
                .Where(skill => HasPrefix(skill.Folder) && string.IsNullOrWhiteSpace(skill.Skill.Frontmatter.Description))
                .Select(skill => skill.Folder)
        ];
        Assert.True(undescribed.Length == 0, $"Write a description (ADR 0097): {string.Join(", ", undescribed)}.");

        string[] tooLong =
        [
            .. Skills()
                .Where(skill => HasPrefix(skill.Folder) && skill.Skill.Frontmatter.Description!.Trim().Length > DescriptionLimit)
                .Select(skill => skill.Folder)
        ];

        AssertExactly(LongDescriptions, tooLong, $"Cut the description to {DescriptionLimit} characters (ADR 0097)");
    }

    private static void AssertExactly(string[] known, string[] found, string fix)
    {
        string[] added = [.. found.Except(known, StringComparer.Ordinal)];
        string[] stale = [.. known.Except(found, StringComparer.Ordinal)];
        Assert.True(added.Length == 0, $"{fix}: {string.Join(", ", added)}.");
        Assert.True(stale.Length == 0, $"Delete these lines from the list in SkillNamingTests: {string.Join(", ", stale)}.");
    }

    private static List<(string Folder, Skill Skill)> Skills()
    {
        List<(string, Skill)> skills = [];
        foreach (string root in SkillRoots)
        {
            foreach (string folder in Corpus.EnumerateDirectories(root))
            {
                string file = $"{folder}/SKILL.md";
                if (Corpus.Exists(file))
                    skills.Add((folder, SkillParser.Parse(Corpus.ReadText(file), file, folder, [], [])));
            }
        }

        Assert.NotEmpty(skills);
        return skills;
    }

    /// <summary>
    /// Whether the name is the prefix plus lowercase letters and digits in hyphen-separated groups. A name with only
    /// part of that form, such as <c>kw-Bad_Name</c>, counts as unprefixed, because skill loaders reject it.
    /// </summary>
    private static bool HasPrefix(string folder) =>
        NameOf(folder).StartsWith(Prefix, StringComparison.Ordinal) && KwSkillNames.IsValid(NameOf(folder));

    private static string NameOf(string folder) => folder[(folder.LastIndexOf('/') + 1)..];
}
