namespace KyberWeave.Core.Squad.Deployment;

/// <summary>
/// Retired Squad skills that <c>squad doctor</c> still warns about.
/// </summary>
/// <remarks>
/// A retired skill's directory can still hold a copy <c>squad update</c> left behind: one the
/// operator edited, or one the deployment never managed. Both keep feeding workers rules that
/// moved elsewhere, so doctor names every one it finds. <c>second-brain</c> moved to the
/// Kyber-Docs skills deployed by <c>docs init</c>. The technology skills' rules moved into the
/// standards templates a worker receives through
/// <c>docs_get_coding_standard_for_technology</c>. The three comment-fixing skills merged into
/// <c>kw-review-loop</c>. The rest were renamed to <c>kw-</c> names (ADR 0097). The remedy is the same every time: delete the
/// stale directory, then run <c>squad update</c> to reconcile the receipt.
/// </remarks>
public static class SquadRetiredSkills
{
    /// <summary>The retired Squad skill that moved to Kyber-Docs.</summary>
    public const string SecondBrain = "second-brain";

    /// <summary>The Kyber-Docs skill prefix that replaces <see cref="SecondBrain"/>.</summary>
    public const string NewHomeSkillPrefix = "kw-docs-";

    /// <summary>The Kyber-Docs skill that now owns the retired skill's workflow.</summary>
    public const string NewHomeSkill = "kw-docs-onboarding";

    private const string SecondBrainNewHome =
        "The workflow moved to the Kyber-Docs skills (`" + NewHomeSkillPrefix + "*`, see `" +
        NewHomeSkill + "`); run `docs init` to deploy them.";

    private const string ReviewLoopNewHome =
        "The `kw-review-loop` skill replaces it; `squad update` deploys that skill.";

    /// <summary>Every retired skill doctor reports, each with where its content went.</summary>
    public static IReadOnlyList<SquadRetiredSkill> RetiredSkills { get; } =
    [
        new SquadRetiredSkill(SecondBrain, SecondBrainNewHome),
        TechnologySkill("csharp-dev", "csharp"),
        TechnologySkill("dal-dev", "data-access-layer", "sql-server"),
        TechnologySkill("maui-dev", "maui"),
        TechnologySkill("typescript-dev", "typescript"),
        TechnologySkill("rust-dev", "rust"),
        TechnologySkill("python-dev", "python"),
        TechnologySkill("go-dev", "go"),
        TechnologySkill("github-devops", "github-actions", "csharp"),
        TechnologySkill("csp-security", "csharp"),
        new SquadRetiredSkill("code-review-loop", ReviewLoopNewHome),
        new SquadRetiredSkill("kilo-review-loop", ReviewLoopNewHome),
        new SquadRetiredSkill("pr-review-fix-comments", ReviewLoopNewHome),
        Renamed("app-docs-standard", "kw-app-docs-standard"),
        RenamedDocsSkill("kyber-docs-authoring", "kw-docs-authoring"),
        RenamedDocsSkill("kyber-docs-integrity-review", "kw-docs-integrity-review"),
        RenamedDocsSkill("kyber-docs-onboarding-and-assessment", "kw-docs-onboarding"),
        Renamed("kyber-weave-cli", "kw-cli"),
        Renamed("kyber-weave-model-profile", "kw-model-profile"),
        Renamed("review-council", "kw-review-council"),
        Renamed("spec-conductor", "kw-spec-conductor"),
        RenamedCommonName("architecture-decision-record", "kw-architecture-decision-record"),
        RenamedCommonName("codegraph", "kw-codegraph"),
        RenamedCommonName("create-pull-request", "kw-create-pull-request"),
        RenamedCommonName("security-review", "kw-security-review"),
        RenamedCommonName("setup-dev-environment", "kw-setup-dev-environment")
    ];

    /// <summary>Every retired skill name doctor reports.</summary>
    public static IReadOnlyList<string> RetiredSkillNames { get; } =
        [.. RetiredSkills.Select(skill => skill.Name)];

    /// <summary>Returns the retired skill named <paramref name="name"/>, or null.</summary>
    public static SquadRetiredSkill? Find(string name) =>
        RetiredSkills.FirstOrDefault(skill => string.Equals(skill.Name, name, StringComparison.Ordinal));

    /// <summary>Returns the retired skill a receipt-relative path belongs to, or null.</summary>
    /// <remarks>
    /// Only the segment directly under the <c>skills</c> folder counts, and it must equal a retired name:
    /// an agent's reference folder may share a retired skill's name, and <c>csharp-dev-extra</c> is another skill.
    /// </remarks>
    public static SquadRetiredSkill? FindByPath(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        string[] segments = relativePath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        return SquadSkillPaths.SkillFolderDepth(segments) is { } depth ? Find(segments[depth - 1]) : null;
    }

    /// <summary>Returns the receipt files that still claim a retired skill, each with that skill.</summary>
    public static IReadOnlyList<SquadRetiredSkillClaim> FindRetainedReceiptPaths(SquadReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        List<SquadRetiredSkillClaim> retained = [];
        foreach (SquadOwnedFile file in receipt.Files)
        {
            if (FindByPath(file.RelativePath) is { } skill)
            {
                retained.Add(new SquadRetiredSkillClaim(skill, file.RelativePath));
            }
        }

        return retained;
    }

    /// <summary>Returns whether a receipt-relative path belongs to a retired skill.</summary>
    public static bool IsRetiredSkillPath(string relativePath) => FindByPath(relativePath) is not null;

    /// <summary>Builds the entry for a skill that was renamed and whose old name is Squad's own.</summary>
    private static SquadRetiredSkill Renamed(string name, string newName) =>
        new(name, $"It was renamed `{newName}`; `squad update` deploys that skill.");

    /// <summary>Builds the entry for a renamed Kyber-Docs skill, which <c>docs init</c> deploys too.</summary>
    private static SquadRetiredSkill RenamedDocsSkill(string name, string newName) =>
        new(name, $"It was renamed `{newName}`; `squad update` or `docs init` deploys that skill.");

    /// <summary>
    /// Builds the entry for a renamed skill whose old name another tool or the user may well use, so
    /// doctor reports it only where a deployment receipt shows Squad installed it.
    /// </summary>
    private static SquadRetiredSkill RenamedCommonName(string name, string newName) =>
        Renamed(name, newName) with { OnlyWhenInstalled = true };

    /// <summary>
    /// Builds a technology skill's retirement entry. Its rules live in one or more standards
    /// templates, so the sentence names every template and the command that adopts them.
    /// </summary>
    private static SquadRetiredSkill TechnologySkill(string name, params string[] technologies)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(technologies);
        if (technologies.Length == 0)
        {
            throw new ArgumentException("A technology skill must name at least one standards template.", nameof(technologies));
        }

        foreach (string technology in technologies)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(technology);
        }

        string templates = technologies.Length == 1
            ? $"the `{technologies[0]}` standards template"
            : $"the {JoinWithAnd(technologies.Select(technology => $"`{technology}`"))} standards templates";
        string adoptBe = technologies.Length == 1 ? "it" : "them";
        string standards = technologies.Length == 1
            ? technologies[0]
            : $"\"{string.Join(' ', technologies)}\"";
        return new SquadRetiredSkill(
            name,
            $"The rules moved to {templates}, which a worker receives through " +
            $"`docs_get_coding_standard_for_technology`; adopt {adoptBe} with " +
            $"`kyber-weave docs init . --standards {standards}`.");
    }

    private static string JoinWithAnd(IEnumerable<string> values)
    {
        string[] items = [.. values];
        return items.Length switch
        {
            0 => string.Empty,
            1 => items[0],
            2 => $"{items[0]} and {items[1]}",
            _ => $"{string.Join(", ", items[..^1])}, and {items[^1]}"
        };
    }
}
