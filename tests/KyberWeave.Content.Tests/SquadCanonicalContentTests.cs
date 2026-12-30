using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Model;
using KyberWeave.Core.Squad.Parsing;
using KyberWeave.Testing.Squad;
using KyberWeave.Tests.Corpus;
using KyberWeave.Tests.Fakes;
using Xunit;
using YamlDotNet.RepresentationModel;

namespace KyberWeave.Tests;

public sealed class SquadCanonicalContentTests
{
    private static readonly ICorpusSource Corpus = CheckoutCorpusSource.Checkout;

    /// <summary>
    /// The shared worker execution contract, relative to the canonical product root. It is a canonical
    /// skill rather than a conductor reference so a fallback target receives it, and so bug-crusher can
    /// load it without linking out of its own directory.
    /// </summary>
    private const string DeliveryExecutionSkillRelativePath = "skills/delivery-execution/SKILL.md";

    /// <summary>
    ///     The failure-loop rules a developer agent used to carry in its own body. T52 moved them to the
    ///     one reference the task gate loads after a failed fix (D43), so the pins below read that
    ///     reference rather than each agent's body, and <c>WorkerRuleSingleHomeTests</c> asserts the
    ///     bodies no longer carry them.
    /// </summary>
    private const string ReworkReferenceRelativePath = "skills/task-gate/references/rework.md";

    /// <summary>
    /// Closed <c>CIRCUIT_BREAKER_TRIGGER</c> vocabulary. Presence checks cannot
    /// reject a fifth token, so harvested trigger lines must equal this set.
    /// </summary>
    private static readonly string[] CircuitBreakerTriggerTokens =
    [
        "BLAST_RADIUS_EXCEEDED",
        "INVARIANT_CONTRADICTION",
        "ITERATION_CAP_EXCEEDED",
        "THRASH_OSCILLATION_DETECTED"
    ];

    private static readonly Regex CircuitBreakerTriggerEnumeration = new(
        @"CIRCUIT_BREAKER_TRIGGER:\s*<(?<list>[^>]+)>",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex CircuitBreakerTriggerSingleton = new(
        @"CIRCUIT_BREAKER_TRIGGER:\s*`?(?<token>[A-Z][A-Z0-9_]*)`?(?!\s*[|<])",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex CircuitBreakerTriggerToken = new(
        @"[A-Z][A-Z0-9_]*",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>The surfaces that own the review run: the council's standing instructions and the skill's procedure.</summary>
    private static readonly string[] ReviewerSurfacePaths =
    [
        "agents/code-reviewer.md",
        "skills/code-review/SKILL.md"
    ];

    /// <summary>
    /// The surfaces a plan is authored from. A plan is written before the run, so it must not carry a review command
    /// that goes stale as the gate list and its flags move.
    /// </summary>
    private static readonly string[] PlanSurfacePaths =
    [
        "agents/architect/references/plan-authoring.md",
        "agents/conductor/references/plan-path.md"
    ];

    /// <summary>
    /// The <c>--gate</c> option as a whole token. A plain substring search also matches <c>--gates</c>, which is a
    /// different option on <c>review verdict</c>.
    /// </summary>
    private static readonly Regex GateOptionMention = new(
        @"(?<![\w-])--gate(?![\w-])",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// Developer agents that run the deterministic <c>task-gate</c> exit gate and report its
    /// <c>TASK_GATE:</c> digest. Every other canonical agent is non-developer and must never emit one.
    /// </summary>
    private static readonly string[] DeveloperGateAgents =
    [
        "dev-easy",
        "dev-hard",
        "dev-medium",
        "devops"
    ];

    /// <summary>The approved canonical agent roster, in ordinal order: the fifteen agents left after removal.</summary>
    private static readonly string[] ExpectedAgents =
    [
        "architect",
        "bug-crusher",
        "bug-crusher-investigator",
        "code-reviewer",
        "conductor",
        "dev-easy",
        "dev-hard",
        "dev-medium",
        "devops",
        "docs-dev",
        "kw-conductor",
        "kw-conductor-v4",
        "plan-reviewer",
        "platform-researcher",
        "product-owner",
        "research-agent",
        "review-lens",
        "review-triage"
    ];

    /// <summary>
    ///     Agent files whose code discovery runs through the kw-docs <c>code_*</c> tools and the
    ///     CodeGraph MCP tool by that name, not the shell command. <c>kw-conductor</c> is a single
    ///     agent entry point that names <c>codegraph_explore</c>; the pin below checks that name
    ///     instead of adding the shell literal to a body that deliberately does not use it.
    /// </summary>
    private static readonly string[] CodeGraphMcpDiscoveryAgents = ["kw-conductor", "kw-conductor-v4"];

    private static readonly string[] ExpectedSkills =
    [
        "azure-cli",
        "azure-naming",
        "bug-crusher",
        "change-scope",
        "code-review",
        "delivery-execution",
        "dp-code-reviewer",
        "github-cli",
        "kw-app-docs-standard",
        "kw-architecture-decision-record",
        "kw-bug-crusher",
        "kw-create-pull-request",
        "kw-plan-and-execute",
        "kw-review-council",
        "kw-review-loop",
        "kw-security-review",
        "kw-setup-dev-environment",
        "kw-spec",
        "lm-studio-cli",
        "task-gate"
    ];

    /// <summary>
    /// Every identity carried by both an agent and a canonical skill. Only the primary shared
    /// identity is left: a thin wrapper reusing the canonical skill as its entry point.
    /// </summary>
    private static readonly string[] ExpectedAgentSkillIntersections =
    [
        "bug-crusher"
    ];

    /// <summary>
    /// The intersections whose agent and skill bodies differ AND are not declared shared
    /// identities, so a fallback target must project the agent to <c>role-&lt;name&gt;</c>.
    /// The primary shared identity is excluded: its canonical skill is the entry point,
    /// so no role-prefixed duplicate is generated. The removal left no others.
    /// </summary>
    private static readonly string[] DistinctBodyAgentSkillCollisions = [];

    /// <summary>The primary shared identities declared by the <c>role-skill</c> profile.</summary>
    private static readonly string[] ExpectedSharedIdentities = ["bug-crusher"];

    [Fact]
    public void LoadFullProductTreeContainsExactlyApprovedAgentIdentities()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;

        Assert.Equal(ExpectedAgents, source.Agents.Select(agent => agent.Name));
        Assert.Equal(ExpectedAgents, source.Bundle.AgentNames.Order(StringComparer.Ordinal));
        Assert.All(
            source.Agents,
            agent => Assert.Equal($"agents/{agent.Name}.md", agent.SourcePath));
    }

    [Fact]
    public void LoadFullProductTreeContainsExactlyApprovedSkillIdentities()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;

        Assert.Equal(ExpectedSkills, source.Skills.Select(skill => skill.Name));
        Assert.Equal(ExpectedSkills, source.Bundle.SkillNames.Order(StringComparer.Ordinal));
        Assert.All(
            source.Skills,
            skill => Assert.Equal($"skills/{skill.Name}/SKILL.md", skill.SourcePath));
    }

    [Fact]
    public void LoadFullProductTreeExcludesKyberWeaveDocsSkill()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;

        Assert.DoesNotContain(source.Skills, skill => skill.Name == "kyber-weave-docs");
        Assert.False(
            CorpusTree.DirectoryExists(Corpus, $"{ProductRoot}/skills/kyber-weave-docs"),
            "The retired kyber-weave-docs skill folder still exists.");
    }

    /// <summary>
    /// One copy of the worker execution contract, in a canonical skill both entry points load: the corpus
    /// holds it, the bundle selects it so every target receives it, and the conductor's body and
    /// bug-crusher's workflow both name it.
    /// </summary>
    /// <remarks>
    /// Bug-crusher used to keep a partial second copy of these rules inside its own workflow, and the two
    /// drifted the first time one moved. The bodies are read from the loaded corpus rather than the files,
    /// because the loader's normalized instruction body is what a harness receives: a name that survives
    /// only in a frontmatter comment never reaches a reader.
    /// </remarks>
    [Fact]
    public void LoadFullProductTreeCarriesTheSharedExecutionSkillBothEntryPointsLoad()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;
        bool loaded = source.Skills.Any(skill => skill.Name == "delivery-execution");
        bool selected = source.Bundle.SkillNames.Contains("delivery-execution", StringComparer.Ordinal);

        Assert.True(
            loaded && selected,
            $"The corpus must hold '{DeliveryExecutionSkillRelativePath}' and the bundle must select it, or no " +
            $"target receives it and no entry point can load it. Loaded: {loaded}. Selected: {selected}. " +
            $"Roster: {string.Join(", ", source.Skills.Select(skill => skill.Name))}.");

        (string Surface, string Body)[] entryPoints =
        [
            ("agents/conductor.md", source.Agents.Single(agent => agent.Name == "conductor").InstructionBody),
            ("skills/bug-crusher/SKILL.md", source.Skills.Single(skill => skill.Name == "bug-crusher").InstructionBody)
        ];
        string[] silent =
        [
            .. entryPoints
                .Where(entryPoint => !entryPoint.Body.Contains("delivery-execution", StringComparison.Ordinal))
                .Select(entryPoint => entryPoint.Surface)
        ];

        Assert.True(
            silent.Length == 0,
            $"Both entry points must name the '{DeliveryExecutionSkillRelativePath}' skill they load. " +
            $"Silent: {string.Join(", ", silent)}.");
    }

    /// <summary>
    /// The retired <c>second-brain</c> skill moves to Kyber-Docs. The Squad bundle file and
    /// the loaded bundle roster must not name it, or pack and install keep shipping it.
    /// </summary>
    [Fact]
    public void LoadFullProductTreeContainsNoSecondBrainInBundleOrRoster()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;
        string bundleText = Corpus.ReadText("products/kyber-squad/bundles/full.yml");

        Assert.DoesNotContain(source.Skills, skill => skill.Name == "second-brain");
        Assert.DoesNotContain("second-brain", source.Bundle.SkillNames);
        Assert.DoesNotContain("second-brain", bundleText, StringComparison.Ordinal);
        Assert.False(
            CorpusTree.DirectoryExists(Corpus, $"{ProductRoot}/skills/second-brain"),
            "The retired second-brain skill folder still exists.");
    }

    /// <summary>
    /// The product README is the human-readable skill roster. It must not list the retired skill in its tree.
    /// </summary>
    [Fact]
    public void ProductReadmeRosterLacksSecondBrain()
    {
        string readme = Corpus.ReadText("products/kyber-squad/README.md");

        Assert.DoesNotContain("second-brain", readme, StringComparison.Ordinal);
    }

    /// <summary>
    /// The human-facing entry files carry the response preferences the shipped default owns, and they carry
    /// them through one block the deployer replaces. Naming the skill is not the mechanism any more.
    /// </summary>
    /// <remarks>
    /// A count of exactly one, not at least one: an entry with no block receives no guidance, and an entry with
    /// two receives it twice. The injector's own tests pin the replacement; this pins the carrier in the source.
    /// </remarks>
    [Theory]
    [InlineData("agents/conductor.md")]
    [InlineData("agents/bug-crusher.md")]
    [InlineData("skills/bug-crusher/SKILL.md")]
    public void EveryHumanFacingEntryCarriesExactlyOneResponsePreferencesBlock(string relativePath)
    {
        string path = $"{ProductRoot}/{relativePath}";

        Assert.True(Corpus.Exists(path), $"Expected the canonical entry source at '{path}'.");
        int blocks = Regex.Count(
            Corpus.ReadText(path),
            "<response-preferences>.*?</response-preferences>",
            RegexOptions.Singleline);
        Assert.True(
            blocks == 1,
            $"'{relativePath}' must carry exactly one <response-preferences> block; it carries {blocks}.");
    }

    /// <summary>
    /// The retired skill must not survive anywhere in the product tree: a name left behind routes an agent to a
    /// skill that no longer deploys.
    /// </summary>
    [Fact]
    public void NoProductFileNamesTheRetiredResponseFormatSkill()
    {
        string[] offenders = Corpus
            .EnumerateFiles(ProductRoot)
            .Where(path => Corpus.ReadText(path).Contains("response-format", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(
            offenders.Length == 0,
            "These product files still name the retired 'response-format' skill: " + string.Join(", ", offenders));
    }

    /// <summary>
    /// The architecture document carries the session-title matrix paragraph. What its sentences say
    /// about Factory and the pull-request title is checked by the prose rule catalog.
    /// </summary>
    [Fact]
    public void TheArchitectureDocumentCarriesTheSessionTitleMatrix()
    {
        string matrix = ParagraphStartingWith(
            Corpus.ReadText("docs/kyber-squad/architecture.md"),
            "**Session-title matrix (reference).**");

        Assert.True(
            matrix.Length > 0,
            "docs/kyber-squad/architecture.md must carry the session-title matrix.");
    }

    /// <summary>
    /// The shipped default file exists at its product path and carries content. It is the one file
    /// the build embeds and a global install deploys, so an empty or missing default leaves every
    /// Squad answer without its shape.
    /// </summary>
    [Fact]
    public void TheShippedDefaultGuidanceFileExistsAndIsNonEmpty()
    {
        string defaultPath = ResponseGuidanceDefaultPath;

        Assert.True(
            Corpus.Exists(defaultPath),
            $"The shipped response-guidance default must live at '{defaultPath}'.");
        Assert.False(
            string.IsNullOrWhiteSpace(Corpus.ReadText(defaultPath)),
            $"The shipped response-guidance default at '{defaultPath}' must not be empty.");
    }

    /// <summary>
    /// The default file is the owner the build reads from, not a copy that can drift. The drift guard
    /// must name it as canonical, and the copy embedded as <c>Squad.response-guidance.md</c> must be
    /// byte-identical to it. Otherwise the deployed default and the documented default can disagree
    /// while both still build.
    /// </summary>
    [Fact]
    public void TheBuildEmbedsTheDefaultGuidanceAsTheCanonicalProductFile()
    {
        string defaultPath = ResponseGuidanceDefaultPath;
        string defaultFullPath = Path.Combine(Corpus.Root, defaultPath);
        Assert.True(
            Corpus.Exists(defaultPath),
            $"The shipped response-guidance default must live at '{defaultPath}' before the build can own it.");
        string corePath = Path.Combine(Corpus.Root, "src", "KyberWeave.Application");
        XDocument project = XDocument.Parse(Corpus.ReadText("src/KyberWeave.Application/Areas/Squad.props"));

        string? canonical = project
            .Descendants("CanonicalResponseGuidance")
            .Select(element => element.Attribute("Include")?.Value)
            .FirstOrDefault();
        string? embedded = project
            .Descendants("EmbeddedResource")
            .Where(element => element.Attribute("LogicalName")?.Value == "Squad.response-guidance.md")
            .Select(element => element.Attribute("Include")?.Value)
            .FirstOrDefault();

        Assert.NotNull(canonical);
        Assert.NotNull(embedded);
        Assert.Equal(
            defaultFullPath,
            Path.GetFullPath(ResolveProjectPath(corePath, canonical)));
        Assert.True(
            Corpus.ReadBytes(CorpusRelativePath(ResolveProjectPath(corePath, embedded)))
                .AsSpan()
                .SequenceEqual(Corpus.ReadBytes(defaultPath)),
            "The copy embedded as 'Squad.response-guidance.md' must be byte-identical to the shipped default " +
            $"at '{defaultPath}'.");
    }

    /// <summary>
    /// The conductor resolves the <c>&lt;intake-assessment&gt;</c> property. That the assessment is opt-in
    /// is checked by the prose rule catalog.
    /// </summary>
    [Fact]
    public void ConductorNamesTheIntakeAssessmentProperty()
    {
        string conductor = Corpus.ReadText("products/kyber-squad/agents/conductor.md");

        Assert.True(
            conductor.Contains("<intake-assessment>", StringComparison.Ordinal),
            "'agents/conductor.md' must carry an '<intake-assessment>' resolution order.");
    }

    /// <summary>
    /// The intake path names the <c>&lt;intake-assessment&gt;</c> property the plan path depends on.
    /// That the assessment is off by default is checked by the prose rule catalog.
    /// </summary>
    [Fact]
    public void IntakePathNamesTheIntakeAssessmentProperty()
    {
        string intakePath = Corpus.ReadText($"{ProductRoot}/agents/conductor/references/intake-path.md");

        Assert.True(
            intakePath.Contains("<intake-assessment>", StringComparison.Ordinal),
            "'agents/conductor/references/intake-path.md' must record the '<intake-assessment>' gate " +
            "the plan path depends on.");
    }

    /// <summary>
    /// The retired skill-copy path must not survive in source or test code. A build target or a
    /// doc comment that still names it points at a file the skill removal deletes, so the build
    /// and the tests would fail for a reason no reader can see from the code.
    /// </summary>
    [Fact]
    public void NoSourceOrTestFileNamesTheRetiredResponseGuidancePath()
    {
        Regex retired = new(
            @"skills[\\/]response-format[\\/]user-guidance\.md",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);
        string[] extensions = [".cs", ".csproj", ".props", ".targets"];
        string[] offenders =
        [
            .. Corpus.EnumerateFiles("src")
                .Concat(Corpus.EnumerateFiles("tests"))
                .Where(path => extensions.Contains(Path.GetExtension(path), StringComparer.Ordinal))
                .Where(path => !path.Split('/').Any(segment =>
                    segment is "bin" or "obj" or ".agent_scratchpad"))
                .Where(path => retired.IsMatch(Corpus.ReadText(path)))
                .Order(StringComparer.Ordinal)
        ];

        Assert.Empty(offenders);
    }

    [Fact]
    public void ReviewSurfacesEnforceBinaryApproveOrRequestChangesVerdict()
    {
        string[] reviewSurfaces =
        [
            $"{ProductRoot}/agents/code-reviewer.md",
            $"{ProductRoot}/agents/review-lens.md",
            $"{ProductRoot}/skills/code-review/SKILL.md",
            $"{ProductRoot}/skills/dp-code-reviewer/SKILL.md",
            $"{ProductRoot}/skills/bug-crusher/SKILL.md",
            $"{ProductRoot}/agents/conductor/references/autonomy.md",
            $"{ProductRoot}/skills/delivery-execution/SKILL.md"
        ];

        string[] forbiddenPhrases =
        [
            "NEEDS_HUMAN",
            "NEEDS HUMAN",
            "Needs-human",
            "needs-human",
            "always-human",
            "max-reviewable-lines"
        ];

        Assert.All(
            reviewSurfaces,
            path => Assert.True(Corpus.Exists(path), $"Expected the review surface at '{path}'."));

        foreach (string surface in reviewSurfaces)
        {
            string fileText = Corpus.ReadText(surface);
            foreach (string phrase in forbiddenPhrases)
            {
                Assert.DoesNotContain(phrase, fileText, StringComparison.OrdinalIgnoreCase);
            }
        }

        string codeReviewer = Corpus.ReadText("products/kyber-squad/agents/code-reviewer.md");
        string codeReviewSkill = Corpus.ReadText("products/kyber-squad/skills/code-review/SKILL.md");

        Assert.Contains("APPROVE", codeReviewer, StringComparison.Ordinal);
        Assert.Contains("REQUEST_CHANGES", codeReviewer, StringComparison.Ordinal);

        Assert.Contains("APPROVE", codeReviewSkill, StringComparison.Ordinal);
        Assert.Contains("REQUEST_CHANGES", codeReviewSkill, StringComparison.Ordinal);
    }

    [Fact]
    public void LoadRoleSkillFallbackProfileDeclaresGlobalBodyAndIdentityProjection()
    {
        RoleSkillProfile profile = ReadRoleSkillProfile();

        Assert.Equal("skill", profile.NoPrimaryAgent);
        Assert.Equal("skill", profile.NoAgentPrimitive);
        Assert.Equal("agent", profile.BodySource);
        Assert.Equal("agent-name", profile.UnoccupiedIdentity);
        Assert.Equal("reuse-skill", profile.SharedIdentity);
        Assert.Equal("role-prefixed-agent-name", profile.CollisionIdentity);
        Assert.Equal("role-", profile.Prefix);
        Assert.Equal(ExpectedSharedIdentities, profile.SharedIdentities.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void LoadAgentSkillIntersectionHasPinnedSharedAndPrefixedFallbackIdentities()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;
        Dictionary<string, SquadSkill> skillsByName =
            source.Skills.ToDictionary(skill => skill.Name, StringComparer.Ordinal);
        string[] intersections = source.Agents
            .Where(agent => skillsByName.ContainsKey(agent.Name))
            .Select(agent => agent.Name)
            .ToArray();
        string[] unexpectedlySharedBodies = DistinctBodyAgentSkillCollisions
            .Where(name => string.Equals(
                Assert.Single(source.Agents, agent => agent.Name == name).InstructionBody,
                skillsByName[name].InstructionBody,
                StringComparison.Ordinal))
            .ToArray();
        string[] generatedProjectionNames = DistinctBodyAgentSkillCollisions
            .Select(name => $"role-{name}")
            .ToArray();

        Assert.Equal(ExpectedAgentSkillIntersections, intersections);
        Assert.Empty(unexpectedlySharedBodies);
        Assert.DoesNotContain(source.Skills, skill => generatedProjectionNames.Contains(
            skill.Name,
            StringComparer.Ordinal));
        Assert.Equal(ExpectedSkills, source.Skills.Select(skill => skill.Name));
    }

    [Fact]
    public void LoadConductorHasOneUnoccupiedFallbackIdentity()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;

        Assert.Single(source.Agents, agent => agent.Name == "conductor");
        Assert.DoesNotContain(source.Skills, skill => skill.Name == "conductor");
        // conductor is unoccupied; the declared shared identity is the bug-crusher root
        // wrapper, a primary agent reusing its canonical skill as the entry point.
        Assert.Equal(
            ExpectedSharedIdentities,
            source.FallbackProfiles.Profiles["role-skill"].SharedIdentities.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The plan-and-execute skill saves no plan. Agents that must save one loaded it in a live run and skipped
    /// theirs, so the skill turns them away before and after loading, and kw-conductor is told not to load it.
    /// </summary>
    [Fact]
    public void ThePlanAndExecuteSkillKeepsTheOlderConductorsOut()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;

        SquadSkill skill = Assert.Single(source.Skills, candidate => candidate.Name == "kw-plan-and-execute");
        Assert.Contains("Do not use as the conductor or kw-conductor agent", skill.Description, StringComparison.Ordinal);
        Assert.Contains("**Running as `conductor` or `kw-conductor`?** Stop here", skill.InstructionBody, StringComparison.Ordinal);
        SquadAgent agent = Assert.Single(source.Agents, candidate => candidate.Name == "kw-conductor");
        Assert.Contains("never load the `kw-plan-and-execute` skill", agent.InstructionBody, StringComparison.Ordinal);
        SquadAgent conductor = Assert.Single(source.Agents, candidate => candidate.Name == "conductor");
        Assert.DoesNotContain("kw-plan-and-execute", conductor.InstructionBody, StringComparison.Ordinal);
    }

    /// <summary>
    /// The lead agent's only checks are the declared gates. Told to follow the repository's review rule, it ran the
    /// whole council in benchmark runs, so its text says not to and its roster has no review agent to start.
    /// </summary>
    [Fact]
    public void TheLeadAgentRunsGatesAndNoCodeReview()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;

        SquadAgent agent = Assert.Single(source.Agents, candidate => candidate.Name == "kw-conductor-v4");
        Assert.DoesNotContain(agent.DelegatesTo, name => name.Contains("review", StringComparison.Ordinal));
        Assert.Contains("**No code review.**", agent.InstructionBody, StringComparison.Ordinal);
        Assert.Contains("kyber-weave review gates", agent.InstructionBody, StringComparison.Ordinal);
        SquadSkill skill = Assert.Single(source.Skills, candidate => candidate.Name == "kw-plan-and-execute");
        Assert.Contains("**No code review.**", skill.InstructionBody, StringComparison.Ordinal);
        Assert.All(
            ["kw-review-council", "code-review", "review-lens", "review-triage"],
            reviewer =>
            {
                Assert.DoesNotContain(reviewer, agent.InstructionBody, StringComparison.Ordinal);
                Assert.DoesNotContain(reviewer, skill.InstructionBody, StringComparison.Ordinal);
            });
    }

    /// <summary>
    /// Each phrase closes a case where the lead agent's flow contradicted itself or a skill it hands to: a spec
    /// task sent without its id, a review or approval it must not wait on, and a second documentation pass.
    /// </summary>
    [Theory]
    [InlineData("kw-conductor-v4", "", "for a spec task, its `taskId`")]
    [InlineData("kw-conductor-v4", "", "`kw-create-pull-request` skill, as a draft, without its review")]
    [InlineData("kw-plan-and-execute", "", "with Draft set, and skip its pre-open review")]
    [InlineData("kw-plan-and-execute", "", "its closeout task replaces step 6")]
    [InlineData("kw-plan-and-execute", "", "records another development mode overrides this")]
    [InlineData("kw-plan-and-execute", "references/run-a-spec.md", "Start no review agent or skill for it.")]
    [InlineData("kw-spec", "references/single-agent.md", "Unattended: do not ask")]
    [InlineData("docs-dev", "", "every task but this closeout is checked off")]
    [InlineData("kw-conductor-v4", "", "wins over this file, except on code review")]
    [InlineData("kw-conductor-v4", "", "Run worktree: <the run's `where`>")]
    [InlineData("kw-conductor-v4", "", "add `--resume <its branch>`")]
    [InlineData("kw-plan-and-execute", "", "add `--resume <that branch>`")]
    [InlineData("kw-conductor-v4", "", "git push origin \"HEAD:$branch\"")]
    [InlineData("kw-conductor-v4", "", "`git remote get-url --push --all origin` names only its head repository")]
    [InlineData("kw-conductor-v4", "", "If it returns none, do that work yourself")]
    [InlineData("kw-plan-and-execute", "references/run-a-spec.md", "closeout would refuse without a reviewer's `APPROVE`")]
    [InlineData("kw-spec", "references/single-agent.md", "kyber-weave run start")]
    [InlineData("kw-spec", "references/single-agent.md", "your autonomy is `autonomous`, with no packet needed")]
    [InlineData("kw-plan-and-execute", "references/run-a-spec.md", "A dependency on a numbered parent means that task and all its sub-tasks")]
    [InlineData("kw-review-loop", "", "refused for that (`KW-ARB-RUN-001`), do that work yourself")]
    [InlineData("kw-conductor-v4", "", "add `failedAttempts` on a retry")]
    public void TheLeadAgentFlowsDoNotContradictEachOther(string identity, string resource, string phrase)
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;

        SquadSkill? skill = source.Skills.SingleOrDefault(candidate => candidate.Name == identity);
        string text = skill is null
            ? Assert.Single(source.Agents, candidate => candidate.Name == identity).InstructionBody
            : resource.Length == 0
                ? skill.InstructionBody
                : Assert.Single(skill.Resources, candidate => candidate.RelativePath == resource).Content;

        Assert.Contains(phrase, text, StringComparison.Ordinal);
    }

    /// <summary>
    /// VS Code gives a worker a built-in tool only when the selected agent lists it too (ADR 0066), so the
    /// lead agent lists every tool of every agent it starts.
    /// </summary>
    [Fact]
    public void TheLeadAgentListsEveryToolItsHelpersInherit()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;

        SquadAgent lead = Assert.Single(source.Agents, candidate => candidate.Name == "kw-conductor-v4");
        foreach (string name in lead.DelegatesTo)
        {
            SquadAgent helper = Assert.Single(source.Agents, candidate => candidate.Name == name);
            Assert.Empty(helper.CopilotTools.Except(lead.CopilotTools));
        }
    }

    /// <summary>The product-owner body carries no role instructions, so without this line it has none at all.</summary>
    [Fact]
    public void TheProductOwnerAgentLoadsTheSpecificationSkill()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;

        SquadAgent agent = Assert.Single(source.Agents, candidate => candidate.Name == "product-owner");
        Assert.Single(source.Skills, skill => skill.Name == "kw-spec");
        Assert.Contains("Load the `kw-spec` skill", agent.InstructionBody, StringComparison.Ordinal);
    }

    /// <summary>
    /// A retired skill is matched by its folder name, and doctor says to delete that folder. Several harnesses
    /// install an agent as a skill of the same name, so <c>product-owner</c> stays off the retired list although
    /// its skill became <c>kw-spec</c>: listing it would have doctor name a file the current release installs.
    /// </summary>
    [Fact]
    public void NoRetiredSkillSharesItsNameWithAShippedAgentOrSkill()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;

        string[] shipped = [.. source.Agents.Select(agent => agent.Name), .. source.Skills.Select(skill => skill.Name)];

        Assert.Contains("product-owner", shipped);
        Assert.Empty(shipped.Intersect(SquadRetiredSkills.RetiredSkillNames, StringComparer.Ordinal));
    }

    [Fact]
    public void LoadUnifiedOrchestrationStackContainsNoVersionedIdentityOrAlias()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;
        (string Alias, string Canonical)[] aliases = source.Agents
            .SelectMany(agent => agent.Aliases.Select(alias => (Alias: alias, Canonical: agent.Name)))
            .OrderBy(pair => pair.Alias, StringComparer.Ordinal)
            .ToArray();
        string[] versionedDelegates = source.Agents
            .SelectMany(agent => agent.DelegatesTo)
            .Where(IsVersionedIdentity)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(aliases);
        Assert.DoesNotContain(source.Agents, agent => IsVersionedIdentity(agent.Name));
        Assert.DoesNotContain(source.Bundle.AgentNames, IsVersionedIdentity);
        Assert.Empty(versionedDelegates);
        Assert.DoesNotContain("test-first-orchestration", source.ModelProfiles.Profiles.Keys);
    }

    [Fact]
    public void LoadCanonicalAgentBodiesHaveNoDuplicateDigest()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;
        string[] duplicateBodies = source.Agents
            .GroupBy(agent => agent.BodyDigest, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => $"{group.Key}: {string.Join(", ", group.Select(agent => agent.Name))}")
            .ToArray();

        Assert.True(
            duplicateBodies.Length == 0,
            $"Canonical agents must not share an instruction body digest: {string.Join("; ", duplicateBodies)}");
    }

    [Fact]
    public void LoadUnifiedOrchestrationStackDeclaresCanonicalDelegationAndModelProfiles()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;
        SquadAgent conductor = Assert.Single(source.Agents, agent => agent.Name == "conductor");
        SquadAgent architect = Assert.Single(source.Agents, agent => agent.Name == "architect");

        Assert.True(string.IsNullOrEmpty(conductor.ModelProfile));
        Assert.Contains("dev-hard", source.ModelProfiles.Profiles.Keys);
        Assert.DoesNotContain("orchestration", source.ModelProfiles.Profiles.Keys);
        Assert.Equal("architect", architect.ModelProfile);
        Assert.Contains("architect", conductor.DelegatesTo);
        Assert.Contains("product-owner", conductor.DelegatesTo);
        Assert.DoesNotContain("task-reviewer", conductor.DelegatesTo);
        Assert.Contains("code-reviewer", conductor.DelegatesTo);
        Assert.Contains("docs-dev", conductor.DelegatesTo);
    }

    /// <summary>
    /// The conductor contract names the plan's <c>development-mode</c> field and the Draft and Ready
    /// statuses. The intake paths, the mode values and the lifecycle rules are checked by the prose rule
    /// catalog.
    /// </summary>
    [Fact]
    public void LoadConductorNamesTheDevelopmentModeAndTheDraftAndReadyStatuses()
    {
        string contract = ReadAgentContract("conductor");

        Assert.Contains("development-mode", contract, StringComparison.Ordinal);
        Assert.Contains("Ready", contract, StringComparison.Ordinal);
        Assert.Contains("Draft", contract, StringComparison.Ordinal);
    }

    /// <summary>
    /// The conductor's iteration circuit-breaker tokens: the escalation marker, the recommended action,
    /// and the closed <c>CIRCUIT_BREAKER_TRIGGER</c> vocabulary. The rework limit and oscillation rules
    /// are checked by the prose rule catalog. The tokens live in the shared execution contract both entry
    /// points load, so that skill is the surface asserted here rather than the conductor's own body.
    /// </summary>
    [Fact]
    public void LoadConductorNamesTheCircuitBreakerTokens()
    {
        string contract = ReadProductFile(DeliveryExecutionSkillRelativePath);

        Assert.Contains("ITERATION_CAP_EXCEEDED", contract, StringComparison.Ordinal);
        Assert.Contains("THRASH_OSCILLATION_DETECTED", contract, StringComparison.Ordinal);
        Assert.Contains("INVARIANT_CONTRADICTION", contract, StringComparison.Ordinal);
        Assert.Contains("BLAST_RADIUS_EXCEEDED", contract, StringComparison.Ordinal);
        Assert.Contains("ESCALATION: circuit-breaker", contract, StringComparison.Ordinal);
        Assert.Contains("RECOMMENDED_ACTION", contract, StringComparison.Ordinal);
        AssertClosedCircuitBreakerTriggerSet(contract);
    }

    /// <summary>
    ///     The failure-loop tokens — JEV, the escalation status, the escalation payload fields and the
    ///     closed <c>CIRCUIT_BREAKER_TRIGGER</c> vocabulary — live in the one reference the task gate
    ///     loads after a failed fix. The iteration cap and the no-unconstrained-loop rule are checked by
    ///     the prose rule catalog.
    /// </summary>
    [Fact]
    public void TheReworkReferenceNamesTheJevAndCircuitBreakerTokens()
    {
        string contract = ReadProductFile(ReworkReferenceRelativePath);

        Assert.Contains("JEV", contract, StringComparison.Ordinal);
        Assert.Contains("STATUS: ESCALATION", contract, StringComparison.Ordinal);
        Assert.Contains("CIRCUIT_BREAKER_TRIGGER", contract, StringComparison.Ordinal);
        Assert.Contains("ITERATION_CAP_EXCEEDED", contract, StringComparison.Ordinal);
        Assert.Contains("THRASH_OSCILLATION_DETECTED", contract, StringComparison.Ordinal);
        Assert.Contains("INVARIANT_CONTRADICTION", contract, StringComparison.Ordinal);
        Assert.Contains("BLAST_RADIUS_EXCEEDED", contract, StringComparison.Ordinal);
        Assert.Contains("FAILURE_CLUSTER", contract, StringComparison.Ordinal);
        Assert.Contains("CONTRADICTORY_INVARIANTS", contract, StringComparison.Ordinal);
        Assert.Contains("BLAST_RADIUS", contract, StringComparison.Ordinal);
        Assert.Contains("RECOMMENDED_ACTION", contract, StringComparison.Ordinal);
        AssertClosedCircuitBreakerTriggerSet(contract);
    }

    [Theory]
    [InlineData("architect")]
    [InlineData("bug-crusher-investigator")]
    [InlineData("code-reviewer")]
    [InlineData("docs-dev")]
    [InlineData("review-lens")]
    [InlineData("review-triage")]
    public void LoadCodeReadingAgentsDirectIndexedDiscoveryBeforeRawReads(string agentName)
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;
        SquadAgent agent = Assert.Single(source.Agents, a => a.Name == agentName);

        AssertDiscoveryContract(agent.InstructionBody, agentName);
    }

    /// <summary>
    /// Task sessions are worker-only: the deterministic <c>task-gate</c> is not a session-bearing
    /// agent, so the conductor records and resumes exactly one session per task. The session rules
    /// live in the shared execution contract, so that skill is the surface asserted here.
    /// </summary>
    [Fact]
    public void ConductorRetainsOnlyWorkerSessionsForTaskRework()
    {
        string contract = ReadProductFile(DeliveryExecutionSkillRelativePath);

        Assert.Contains("worker-session-id", contract, StringComparison.Ordinal);
        Assert.DoesNotContain("reviewer-session-id", contract, StringComparison.Ordinal);
    }

    /// <summary>
    /// The conductor contract names the <c>TASK_GATE</c> digest and the <c>task-gate/</c> skill, and the
    /// retired per-task reviewer must not survive as a second routing path. That a
    /// failing digest goes back to the worker is checked by the prose rule catalog.
    /// </summary>
    [Fact]
    public void ConductorNamesTheTaskGateAndNotTheRetiredTaskReviewer()
    {
        string contract = ReadAgentContract("conductor");

        Assert.Contains("TASK_GATE", contract, StringComparison.Ordinal);
        Assert.Contains("task-gate/", contract, StringComparison.Ordinal);
        Assert.DoesNotContain("task-reviewer", contract, StringComparison.Ordinal);
    }

    [Fact]
    public void ConductorRoutesDefectDiagnosisThroughTheIntakePathAndItsStatuses()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;
        SquadAgent conductor = Assert.Single(source.Agents, agent => agent.Name == "conductor");
        string contract = ReadAgentContract("conductor");

        Assert.Contains("conductor/references/intake-path.md", conductor.InstructionBody, StringComparison.Ordinal);
        Assert.Contains("## Defect diagnosis", contract, StringComparison.Ordinal);
        Assert.Contains("STATUS: INTENT_STATED", contract, StringComparison.Ordinal);
        Assert.Contains("STATUS: DEFECT", contract, StringComparison.Ordinal);
        Assert.Contains("CHOICE: PLAN | SPEC | UNSTATED", contract, StringComparison.Ordinal);

        string assessment =
            Corpus.ReadText("products/kyber-squad/agents/architect/references/intake-assessment.md");
        Assert.Contains("STATUS: INTENT_STATED", assessment, StringComparison.Ordinal);
        Assert.Contains("STATUS: DEFECT", assessment, StringComparison.Ordinal);
        Assert.DoesNotContain("STATUS: BLOCKED", assessment, StringComparison.Ordinal);
        Assert.Contains("CHOICE: PLAN | SPEC", assessment, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadyTaskDefectsRequiringArchitectureHaveAnExplicitAssessmentHandoff()
    {
        string intake =
            Corpus.ReadText("products/kyber-squad/agents/conductor/references/intake-path.md");
        string assessment =
            Corpus.ReadText("products/kyber-squad/agents/architect/references/intake-assessment.md");

        Assert.Contains("NEEDS_ARCHITECT", intake, StringComparison.Ordinal);
        Assert.Contains("TASK_ASSESSED", intake, StringComparison.Ordinal);
        Assert.Contains("REVISION_REQUIRED", intake, StringComparison.Ordinal);
        Assert.Contains("STATUS: TASK_ASSESSED", assessment, StringComparison.Ordinal);
        Assert.Contains("CONTRACT: UNCHANGED | REVISION_REQUIRED", assessment, StringComparison.Ordinal);
    }

    [Fact]
    public void ProductOwnerReportsDiscoveryInItsStructuredDigest()
    {
        string skill = Corpus.ReadText("products/kyber-squad/skills/kw-spec/SKILL.md");
        AssertDiscoveryContract(skill, "kw-spec");
        Assert.Contains("\nDiscovery: codegraph N, docs N, direct reads N\n", skill, StringComparison.Ordinal);
    }

    [Fact]
    public void LoadArchitectAndConductorDefinePermanentDecisionTableContract()
    {
        string architectContract = ReadAgentContract("architect");
        string conductorContract = ReadAgentContract("conductor");

        Assert.Contains("Decisions", architectContract, StringComparison.Ordinal);
        Assert.Contains("Mitigating and supporting information", architectContract, StringComparison.Ordinal);
        Assert.Contains("Status / approval provenance", architectContract, StringComparison.Ordinal);
        Assert.Contains("NO_QUESTIONS", architectContract, StringComparison.Ordinal);

        Assert.Contains("Decisions", conductorContract, StringComparison.Ordinal);
        Assert.Contains("PLAN_READY", conductorContract, StringComparison.Ordinal);
        Assert.Contains("PLAN_FINALIZED", conductorContract, StringComparison.Ordinal);
    }

    [Fact]
    public void LoadProductOwnerIsHeadlessAndReturnsStructuredPhaseAndGapMarkers()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;
        SquadAgent productOwner = Assert.Single(source.Agents, agent => agent.Name == "product-owner");
        string skillContract = ReadSkillContract("kw-spec");

        // The root agent is a thin wrapper: the role contract lives in the canonical skill, so the
        // wrapper must not grow a second copy of the role's status markers.
        Assert.DoesNotContain("STATUS: PHASE_APPROVED", productOwner.InstructionBody, StringComparison.Ordinal);
        Assert.Empty(productOwner.Resources);
        SquadSkill productOwnerSkill = Assert.Single(source.Skills, skill => skill.Name == "kw-spec");
        Assert.Single(
            productOwnerSkill.Resources,
            resource => resource.RelativePath == "references/spec-authoring.md");
        Assert.Contains("STATUS: READY_FOR_REVIEW", skillContract, StringComparison.Ordinal);
        Assert.Contains("STATUS: REQUIREMENTS_GAP", skillContract, StringComparison.Ordinal);
        Assert.Contains("STATUS: DESIGN_GAP", skillContract, StringComparison.Ordinal);
        Assert.Contains("GAPS:", skillContract, StringComparison.Ordinal);
        Assert.Contains("OPEN_QUESTIONS:", skillContract, StringComparison.Ordinal);
    }

    /// <summary>
    /// Pins the published schema enum, the loader vocabulary, and the
    /// canonical <c>target:</c> markers to one set so a <c>const: copilot</c>
    /// schema, a fourth or typo target in capabilities.yml, or a stale
    /// schema entry fails closed. A non-string enum entry fails naming
    /// its <c>ValueKind</c> and raw text. Membership is compared as
    /// sets: enum order is not a published contract.
    /// </summary>
    [Fact]
    public void CapabilityProfilesSchemaAllowsTheTargetScopedVocabulary()
    {
        using JsonDocument document = JsonDocument.Parse(
            Corpus.ReadText($"{ProductRoot}/schemas/capability-profiles.schema.json"));
        JsonElement target = document.RootElement
            .GetProperty("properties")
            .GetProperty("profiles")
            .GetProperty("additionalProperties")
            .GetProperty("properties")
            .GetProperty("target");

        Assert.False(target.TryGetProperty("const", out _));
        JsonElement allowed = target.GetProperty("enum");
        string[] schemaTargets =
        [
            .. allowed.EnumerateArray().Select(item =>
                item.ValueKind == JsonValueKind.String
                    ? item.GetString()!
                    : throw new InvalidOperationException(
                        $"Capability-profile schema enum entry {item.ValueKind} '{item.GetRawText()}' is not a string."))
        ];
        Assert.Equal(
            SquadSourceLoader.TargetScopedProfileTargets.Order(StringComparer.Ordinal),
            schemaTargets.Order(StringComparer.Ordinal));

        string[] declaredTargets = ReadCapabilityProfileTargets();
        Assert.All(
            declaredTargets,
            name => Assert.Contains(name, SquadSourceLoader.TargetScopedProfileTargets));
        Assert.All(
            SquadSourceLoader.TargetScopedProfileTargets,
            name => Assert.Contains(name, declaredTargets));
    }

    /// <summary>
    /// Developer agents close every task by reporting the <c>task-gate</c> digest. A developer body
    /// that does not name the gate would silently skip the exit check.
    /// </summary>
    /// <summary>
    /// Developer agents close every task by reporting the <c>task-gate</c> digest. A developer body
    /// that does not name the gate would silently skip the exit check. The tiered developer bodies name
    /// the gate in prose and emit the digest; they name no skill, so the delivery agent's body is the one
    /// that also names the <c>task-gate</c> skill by path.
    /// </summary>
    [Theory]
    [InlineData("dev-easy")]
    [InlineData("dev-hard")]
    [InlineData("dev-medium")]
    public void DeveloperTierBodyRunsTheTaskGateAndEmitsItsDigest(string agentName)
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;
        SquadAgent agent = Assert.Single(source.Agents, a => a.Name == agentName);

        Assert.Contains("task gate", agent.InstructionBody, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("TASK_GATE:", agent.InstructionBody, StringComparison.Ordinal);
    }

    [Fact]
    public void DeliveryAgentBodyNamesTheTaskGateSkillAndEmitsItsDigest()
    {
        SquadSource source = CanonicalSquadTree.SharedSource;
        SquadAgent agent = Assert.Single(source.Agents, a => a.Name == "devops");

        Assert.Contains("task-gate", agent.InstructionBody, StringComparison.Ordinal);
        Assert.Contains("TASK_GATE:", agent.InstructionBody, StringComparison.Ordinal);
    }

    /// <summary>
    /// The shipped roster reaches its coding standard through the MCP tool. The developer agents
    /// are the roles that write code, so their instructions are what decide whether a standard
    /// arrives for a budget with the sections the task names — or is read whole from the file,
    /// 21,354 characters of it for the test standard alone against a 12,000-character default.
    /// </summary>
    /// <param name="agentName">The canonical developer agent identity.</param>
    [Theory]
    [InlineData("dev-easy")]
    [InlineData("dev-hard")]
    [InlineData("dev-medium")]
    public void DeveloperAgentBodyRoutesItsCodingStandardThroughTheTool(string agentName)
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;
        SquadAgent agent = Assert.Single(source.Agents, a => a.Name == agentName);

        Assert.Contains("docs_get_coding_standard_for_technology", agent.InstructionBody, StringComparison.Ordinal);
    }

    /// <summary>
    /// The <c>TASK_GATE:</c> digest is a developer exit contract. A non-developer body that emits it
    /// would claim a gate it never ran.
    /// </summary>
    [Fact]
    public void NonDeveloperAgentBodiesNeverEmitTaskGateDigest()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;
        string[] offenders = source.Agents
            .Where(agent => !DeveloperGateAgents.Contains(agent.Name, StringComparer.Ordinal))
            .Where(agent => agent.InstructionBody.Contains("TASK_GATE:", StringComparison.Ordinal))
            .Select(agent => agent.Name)
            .ToArray();

        Assert.Empty(offenders);
    }

    /// <summary>
    /// The skill is the deterministic exit gate itself: it runs review gates through the CLI, applies
    /// fixes, caps the cycle, and reports a closed <c>TASK_GATE:</c> digest.
    /// </summary>
    [Fact]
    public void TaskGateSkillDefinesTheDeterministicReviewGateContract()
    {
        string path = $"{ProductRoot}/skills/task-gate/SKILL.md";
        Assert.True(Corpus.Exists(path), $"Canonical task-gate skill is missing: {path}");
        string skill = Corpus.ReadText(path);

        Assert.Contains("review gates", skill, StringComparison.Ordinal);
        Assert.Contains("--agent", skill, StringComparison.Ordinal);
        Assert.Contains("--fix", skill, StringComparison.Ordinal);
        Assert.Contains("ITERATION_CAP_EXCEEDED", skill, StringComparison.Ordinal);
        Assert.Contains("task-gate/<gate-id>", skill, StringComparison.Ordinal);
        Assert.Contains("TASK_GATE: PASS | FAIL | NONE_DECLARED | NONE_APPLICABLE | UNAVAILABLE", skill,
            StringComparison.Ordinal);
        AssertClosedCircuitBreakerTriggerSet(skill);
    }

    /// <summary>
    /// The per-task reviewer is retired outright. Its agent and its reference folder must not survive
    /// in the squad source, or the orchestrator can still route to it.
    /// </summary>
    [Fact]
    public void TaskReviewerAgentAndReferenceFolderAreRemoved()
    {
        string agentsRoot = $"{ProductRoot}/agents";

        Assert.False(
            Corpus.Exists($"{agentsRoot}/task-reviewer.md"),
            "The retired task-reviewer agent body must be deleted.");
        Assert.False(
            CorpusTree.DirectoryExists(Corpus, $"{agentsRoot}/task-reviewer"),
            "The retired task-reviewer reference folder must be deleted.");
    }

    /// <summary>
    /// Scans every squad source entry, by name and by content, so no surface (bundle, README,
    /// sibling skill, or reviewer array) keeps routing to the retired reviewer.
    /// </summary>
    [Fact]
    public void NoSquadSourceEntryNamesOrQuotesRetiredTaskReviewer()
    {
        string[] nameOffenders = CorpusTree.Entries(Corpus, ProductRoot)
            .Where(path => Path.GetFileName(path).Contains("task-reviewer", StringComparison.Ordinal))
            .ToArray();
        string[] textOffenders = Corpus.EnumerateFiles(ProductRoot)
            .Where(path => Corpus.ReadText(path).Contains("task-reviewer", StringComparison.Ordinal))
            .ToArray();

        Assert.Empty(nameOffenders.Concat(textOffenders).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void CodeReviewerBodyAndArchitectPlanAuthoringDoNotNameRetiredTaskReviewer()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;
        SquadAgent codeReviewer = Assert.Single(source.Agents, agent => agent.Name == "code-reviewer");
        string planAuthoring =
            Corpus.ReadText("products/kyber-squad/agents/architect/references/plan-authoring.md");

        Assert.False(
            codeReviewer.InstructionBody.Contains("task-reviewer", StringComparison.Ordinal),
            "The code-reviewer body must not name the retired task-reviewer.");
        Assert.False(
            planAuthoring.Contains("task-reviewer", StringComparison.Ordinal),
            "The architect plan-authoring reference must not name the retired task-reviewer.");
    }

    /// <summary>
    /// A specification's task file lives in the specification folder
    /// (<c>&lt;spec-folder&gt;/tasks.yml</c>), removed before the folder is moved to the archive,
    /// so the closeout the owner text describes and the rule that catches a leftover file agree.
    /// </summary>
    [Fact]
    public void ProductOwnerTextFollowsTheSpecificationTaskFileForm()
    {
        string ownerBody = $"{ProductRoot}/agents/product-owner.md";
        string ownerSkill = $"{ProductRoot}/skills/kw-spec";

        Assert.True(Corpus.Exists(ownerBody), $"expected the product-owner body at '{ownerBody}'.");
        Assert.True(
            CorpusTree.DirectoryExists(Corpus, ownerSkill),
            $"expected the product-owner skill at '{ownerSkill}'.");

        string[] surfaces =
        [
            ownerBody,
            .. Corpus.EnumerateFiles(ownerSkill, "*.md").Order(StringComparer.Ordinal)
        ];

        string? carrier = surfaces.FirstOrDefault(
            surface => Corpus.ReadText(surface).Contains("<spec-folder>/tasks.yml", StringComparison.Ordinal));

        Assert.True(
            carrier is not null,
            "the product-owner text must name `<spec-folder>/tasks.yml` as the specification form of the " +
            "tracked task file. Searched: " + string.Join(", ", surfaces));
    }

    /// <summary>
    /// A harness offers a skill by its description, so that text alone must not invite a session to review its own
    /// finished work: one benchmark run started 74 review helpers that way with the review council off.
    /// </summary>
    [Fact]
    public void CodeReviewIsOfferedOnlyWhenAPersonAsks()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;
        SquadSkill skill = Assert.Single(source.Skills, candidate => candidate.Name == "code-review");
        string description = skill.Description;

        Assert.StartsWith("Use only when a person asks", description, StringComparison.Ordinal);
        Assert.Contains("Never start it on your own finished change unless a person asks", description, StringComparison.Ordinal);
        Assert.DoesNotContain("self-review", description, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("claims is finished", description, StringComparison.Ordinal);
        Assert.Contains(
            "unless a person asks for one or the host turned on the end-of-run council (`review.council.enabled`)",
            skill.InstructionBody,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>code-review</c> carries the pre-push self-review gate section.
    /// </summary>
    [Fact]
    public void CodeReviewSkillRetainsSelfReviewGateSection()
    {
        SquadSource source = TestSquadCorpus.CanonicalSource;
        SquadSkill? skill = source.Skills.FirstOrDefault(candidate => candidate.Name == "code-review");

        Assert.NotNull(skill);
        Assert.Contains("## Pre-push self-review gate", skill.InstructionBody, StringComparison.Ordinal);
    }

    /// <summary>
    /// Both run-start surfaces carry the <c>doctor --ensure</c> step, gated on the docs-enabled condition,
    /// and name the <c>stop-on-tool-failure</c> setting.
    /// </summary>
    /// <remarks>
    /// This is the owner's reversal of "never block a run" (D1, decided 2026-11-07), not a weakening of the
    /// check: a required tool that cannot be repaired now stops the run before any worker is dispatched,
    /// because every agent downstream would otherwise work from joins that are silently absent. The
    /// docs-enabled condition is unchanged, and a repository with no governed docs still skips the step.
    /// </remarks>
    [Theory]
    [InlineData("agents/conductor.md")]
    [InlineData("skills/bug-crusher/SKILL.md")]
    public void RunStartSurfacesStopTheRunWhenTheDocsToolingCannotBeEnsured(string relativePath)
    {
        string text =
            Corpus.ReadText($"{ProductRoot}/{relativePath}");

        Assert.Contains("kyber-weave doctor --ensure", text, StringComparison.Ordinal);
        Assert.Contains(".kyber-weave/kyber-weave.yml", text, StringComparison.Ordinal);
        Assert.Contains("docs-root", text, StringComparison.Ordinal);
        Assert.Contains("stop-on-tool-failure", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The conductor's run-start step sits in <c>Shared lifecycle invariants</c>, the earliest section that applies to
    /// every route (D17), so it runs before any routing decision rather than on one branch of it.
    /// </summary>
    [Fact]
    public void ConductorRunStartDoctorStepIsInSharedLifecycleInvariants()
    {
        string conductor = Corpus.ReadText("products/kyber-squad/agents/conductor.md");
        int invariants = conductor.IndexOf("## Shared lifecycle invariants", StringComparison.Ordinal);
        int handoffs = conductor.IndexOf("## Structured specialist handoffs", StringComparison.Ordinal);
        int doctor = conductor.IndexOf("kyber-weave doctor --ensure", StringComparison.Ordinal);

        Assert.True(invariants >= 0, "'agents/conductor.md' must keep its 'Shared lifecycle invariants' section.");
        Assert.True(
            doctor > invariants && doctor < handoffs,
            "'agents/conductor.md' must state the run-start doctor step inside 'Shared lifecycle invariants'.");
    }

    // -------------------------------------------------------------------------------------
    // How the review runs: who owns its command, the single-gate option, and the status a
    // reviewer returns when it cannot start its seats.
    // -------------------------------------------------------------------------------------

    /// <summary>
    /// The review command comes from the reviewer, not from a plan: every review command the skill names carries
    /// <c>--base</c>, at least one carries <c>--council</c>, and no plan-authoring surface prescribes a review command.
    /// </summary>
    /// <remarks>
    /// A plan is written before the run, so a command copied into it goes stale the moment the gate list or its flags
    /// move, and the reviewer then runs a command nobody validated. <c>--base</c> measures the gates against the change
    /// instead of the whole tree. <c>--council</c> is what admits the full-suite gates, which only the review council
    /// and CI may run.
    /// </remarks>
    [Fact]
    public void TheReviewSkillNamesItsOwnCommandWithBaseAndCouncilAndNoPlanPrescribesOne()
    {
        string[] prescribed = PlanSurfacePaths
            .SelectMany(path => ReviewCommandLines(ReadProductFile(path)).Select(line => $"{path}: {line}"))
            .ToArray();

        Assert.True(
            prescribed.Length == 0,
            "A plan must not prescribe a review command; the reviewer owns it. Found:" +
            Environment.NewLine + string.Join(Environment.NewLine, prescribed));

        string[] commands = ReviewCommandLines(ReadProductFile("skills/code-review/SKILL.md"));

        Assert.NotEmpty(commands);
        Assert.All(commands, command => Assert.Contains("--base", command, StringComparison.Ordinal));
        Assert.True(
            commands.Any(command => command.Contains("--council", StringComparison.Ordinal)),
            "'skills/code-review/SKILL.md' must name the review command with --council for the council's run. " +
            $"Commands found:{Environment.NewLine}{string.Join(Environment.NewLine, commands)}");
    }

    /// <summary>
    /// The reviewer's surfaces name the <c>--gate</c> option. That it is how the reviewer re-checks one gate
    /// instead of re-running the suite is checked by the prose rule catalog.
    /// </summary>
    [Fact]
    public void TheReviewerSurfacesNameTheSingleGateOption()
    {
        string[] mentions = ReviewerSurfacePaths
            .SelectMany(path => Paragraphs(ReadProductFile(path)).Select(block => $"{path}: {block}"))
            .Where(block => GateOptionMention.IsMatch(block))
            .ToArray();

        Assert.True(
            mentions.Length > 0,
            "The reviewer's instructions must name 'review gates --gate <id>' for a single-gate re-check. " +
            $"Read: {string.Join(", ", ReviewerSurfacePaths)}.");
    }

    /// <summary>
    /// The code reviewer names the <c>STATUS: COUNCIL_SEATS_NEEDED</c> marker. What a reviewer that cannot start
    /// its seats does is checked by the prose rule catalog.
    /// </summary>
    [Fact]
    public void TheCodeReviewerNamesTheCouncilSeatsNeededStatus()
    {
        string reviewer = ReadProductFile("agents/code-reviewer.md");

        Assert.True(
            reviewer.Contains("STATUS: COUNCIL_SEATS_NEEDED", StringComparison.Ordinal),
            "'agents/code-reviewer.md' must route a council that cannot start its seats with " +
            "'STATUS: COUNCIL_SEATS_NEEDED'.");
    }

    /// <summary>
    /// Every shipped agent file names the shell discovery command: in a worktree, or when the MCP tool is
    /// not among the tools on offer, the shell runs <c>codegraph explore</c>.
    /// </summary>
    [Fact]
    public void EveryAgentFileNamesTheShellDiscoveryCommand()
    {
        string[] agents = [.. Corpus.EnumerateFiles($"{ProductRoot}/agents", "*.md", recursive: false)];

        Assert.NotEmpty(agents);

        string[] offenders =
        [
            .. agents
                .Where(path => !CodeGraphMcpDiscoveryAgents.Contains(
                    Path.GetFileNameWithoutExtension(path),
                    StringComparer.Ordinal))
                .Select(path => (Path: path, Text: Corpus.ReadText(path)))
                .Where(file => !file.Text.Contains("codegraph explore", StringComparison.Ordinal))
                .Select(file => $"{Path.GetFileName(file.Path)}: no 'codegraph explore' discovery order")
        ];

        Assert.Empty(offenders);

        foreach (string agent in CodeGraphMcpDiscoveryAgents)
        {
            Assert.Contains(
                "codegraph_explore",
                Corpus.ReadText($"{ProductRoot}/agents/{agent}.md"),
                StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A tool failure is routed to the orchestrator and listed among the hard stops in autonomous mode.
    /// </summary>
    /// <remarks>
    /// A required tool that cannot be repaired is the one failure an autonomous run cannot resolve for
    /// itself: it needs an install the run may not perform. Listing it with the other hard stops is what
    /// stops the run from continuing to a worker that would answer from absent joins.
    /// </remarks>
    [Fact]
    public void ConductorAutonomyContractListsToolFailureAmongTheHardStops()
    {
        string autonomy = Corpus.ReadText($"{ProductRoot}/agents/conductor/references/autonomy.md");
        int hardStops = autonomy.IndexOf("## Hard stops", StringComparison.Ordinal);
        int toolFailure = autonomy.IndexOf("STATUS: TOOL_FAILURE", StringComparison.Ordinal);

        Assert.True(hardStops >= 0, "'autonomy.md' must keep its 'Hard stops' section.");
        Assert.True(
            toolFailure > hardStops,
            "'autonomy.md' must list 'STATUS: TOOL_FAILURE' as a hard stop in autonomous mode.");
    }

    /// <summary>
    /// The architect compares <c>repo=</c> rather than <c>root=</c>, so a worktree of this repository is not
    /// mistaken for a foreign one.
    /// </summary>
    /// <remarks>
    /// D25: every docs response now carries <c>repo=</c>. An architect that still compares <c>root=</c>
    /// abandons a correct corpus as "the wrong repository" whenever it plans from a worktree, which is the
    /// case the whole slice exists to make work.
    /// </remarks>
    [Theory]
    [InlineData("agents/architect.md")]
    [InlineData("agents/architect/references/plan-authoring.md")]
    public void ArchitectSurfacesCompareTheRepositoryRatherThanTheRoot(string relativePath)
    {
        string text = Corpus.ReadText($"{ProductRoot}/{relativePath}");

        Assert.Contains("repo=", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The run-start step is one command, and every surface that describes it names that command. A
    /// reference that describes the step without naming the command leaves the agent to reconstruct it
    /// from prose, which is how the two entry points drifted apart in the first place. The conductor's path
    /// references no longer describe the step: it runs before any brief exists, so it lives in the conductor body.
    /// </summary>
    /// <param name="relativePath">A run-start surface, relative to the canonical Squad source root.</param>
    [Theory]
    [InlineData("agents/conductor.md")]
    [InlineData("skills/bug-crusher/SKILL.md")]
    public void RunStartSurfacesNameTheRunStartCommand(string relativePath)
    {
        string text = Corpus.ReadText($"{ProductRoot}/{relativePath}");

        Assert.Matches(RunStartCommand, text);
    }

    /// <summary>
    /// The <c>run start</c> invocation the run-start surfaces must name, matched tolerantly because the
    /// prose around it is free to wrap or emphasise the command.
    /// </summary>
    private static readonly Regex RunStartCommand = new(
        @"kyber-weave\s+run\s+start\b",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private const string ProductRoot = "products/kyber-squad";

    /// <summary>The shipped default response guidance: the one owner of the response shape.</summary>
    private const string ResponseGuidanceDefaultPath = "products/kyber-squad/response-guidance.default.md";

    /// <summary>Turns an absolute path inside the checkout into the corpus-relative path the seam reads by.</summary>
    private static string CorpusRelativePath(string absolutePath) =>
        Path.GetRelativePath(Corpus.Root, absolutePath).Replace('\\', '/');

    /// <summary>
    /// Resolves an MSBuild item path relative to the project directory, expanding the
    /// <c>$(MSBuildThisFileDirectory)</c> and <c>$(MSBuildProjectDirectory)</c> properties and normalising Windows separators.
    /// </summary>
    private static string ResolveProjectPath(string projectDirectory, string item)
    {
        return Path.Combine(
            projectDirectory,
            item.Replace("$(MSBuildThisFileDirectory)", string.Empty, StringComparison.Ordinal)
                .Replace("$(MSBuildProjectDirectory)\\", string.Empty, StringComparison.Ordinal)
                .Replace('\\', Path.DirectorySeparatorChar));
    }

    private static bool IsVersionedIdentity(string name)
    {
        return name.EndsWith("-v2", StringComparison.Ordinal) ||
               name.EndsWith("-v3", StringComparison.Ordinal);
    }

    private static void AssertClosedCircuitBreakerTriggerSet(string contract)
    {
        string[] harvested = CircuitBreakerTriggerEnumeration.Matches(contract)
            .SelectMany(match => CircuitBreakerTriggerToken.Matches(match.Groups["list"].Value)
                .Select(token => token.Value))
            .Concat(CircuitBreakerTriggerSingleton.Matches(contract)
                .Select(match => match.Groups["token"].Value))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(CircuitBreakerTriggerTokens, harvested);
    }

    private static void AssertDiscoveryContract(string body, string agentName)
    {
        int heading = body.IndexOf("## Discovery order", StringComparison.Ordinal);
        Assert.True(heading >= 0, $"{agentName}: missing Discovery order section.");
        int nextHeading = body.IndexOf("\n#", heading + 1, StringComparison.Ordinal);
        string discovery = nextHeading < 0 ? body[heading..] : body[heading..nextHeading];

        Assert.True(
            discovery.Contains("codegraph_explore", StringComparison.Ordinal) &&
            discovery.Contains("docs_answer_question_from_repo_documentation", StringComparison.Ordinal),
            $"{agentName}: the Discovery order section must name the index tools.");
        Assert.Contains("docs_find_documents_citing_code_symbol", discovery, StringComparison.Ordinal);
        Assert.Contains("docs_look_up_glossary_term_definition", discovery, StringComparison.Ordinal);
        Assert.Contains("Discovery: codegraph N, docs N, direct reads N", discovery, StringComparison.Ordinal);
    }

    private static string ReadAgentContract(string name)
    {
        string agentRoot = $"{ProductRoot}/agents";
        string principalPath = $"{agentRoot}/{name}.md";
        string principal = Corpus.ReadText(principalPath);
        string referencesRoot = $"{agentRoot}/{name}/references";
        Assert.True(
            CorpusTree.DirectoryExists(Corpus, referencesRoot),
            $"Agent '{name}' must progressively disclose its conditional contract from '{referencesRoot}'.");

        string[] references = Corpus.EnumerateFiles(referencesRoot, "*.md")
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.NotEmpty(references);
        Assert.All(
            references,
            path => Assert.Contains(
                path[(agentRoot.Length + 1)..],
                principal,
                StringComparison.Ordinal));

        return string.Join("\n", references.Prepend(principalPath).Select(Corpus.ReadText));
    }

    private static string[] ReadCapabilityProfileTargets()
    {
        string path = $"{ProductRoot}/profiles/capabilities.yml";
        YamlStream yaml = new();
        yaml.Load(new StringReader(Corpus.ReadText(path)));
        YamlMappingNode root = RequireMapping(yaml.Documents.Single().RootNode, "root", path);
        YamlMappingNode profiles = RequireMapping(RequireNode(root, "profiles", path), "profiles", path);

        return profiles.Children
            .Select(pair => RequireMapping(pair.Value, "profile", path))
            .Select(profile =>
            {
                foreach (KeyValuePair<YamlNode, YamlNode> field in profile.Children)
                {
                    if (field.Key is YamlScalarNode { Value: "target" })
                    {
                        return RequireScalar(field.Value, "target", path);
                    }
                }

                return null;
            })
            .OfType<string>()
            .ToArray();
    }

    private static string ReadSkillContract(string name)
    {
        string skillRoot = $"{ProductRoot}/skills/{name}";
        return string.Join(
            "\n",
            Corpus.EnumerateFiles(skillRoot, "*.md")
                .Order(StringComparer.Ordinal)
                .Select(Corpus.ReadText));
    }

    /// <summary>
    /// Reads a canonical product file, asserting its presence first so a moved or missing artifact
    /// reports the absent path rather than an I/O exception.
    /// </summary>
    private static string ReadProductFile(string relativePath)
    {
        string path = $"{ProductRoot}/{relativePath}";
        Assert.True(Corpus.Exists(path), $"Expected the canonical product file at '{path}'.");
        return Corpus.ReadText(path);
    }

    /// <summary>The blank-line separated blocks of a document, so an assertion reads a whole instruction.</summary>
    private static string[] Paragraphs(string text)
    {
        return text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>The trimmed lines that name a <c>kyber-weave review gates</c> command.</summary>
    private static string[] ReviewCommandLines(string text)
    {
        return
        [
            .. text.Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.Contains("kyber-weave review gates", StringComparison.Ordinal))
        ];
    }

    /// <summary>
    /// The paragraph that opens with <paramref name="lead"/>, or empty when the document has none.
    /// </summary>
    private static string ParagraphStartingWith(string text, string lead)
    {
        string[] lines = text.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
        for (int i = 0; i < lines.Length; i++)
        {
            if (!lines[i].StartsWith(lead, StringComparison.Ordinal))
            {
                continue;
            }

            List<string> paragraph = [lines[i].Trim()];
            for (int j = i + 1; j < lines.Length; j++)
            {
                if (lines[j].Length == 0)
                {
                    break;
                }

                paragraph.Add(lines[j].Trim());
            }

            return string.Join(' ', paragraph);
        }

        return string.Empty;
    }

    private static RoleSkillProfile ReadRoleSkillProfile()
    {
        string path = $"{ProductRoot}/profiles/fallbacks.yml";
        YamlStream yaml = new();
        yaml.Load(new StringReader(Corpus.ReadText(path)));
        YamlMappingNode root = RequireMapping(yaml.Documents.Single().RootNode, "root", path);
        YamlMappingNode profiles = RequireMapping(RequireNode(root, "profiles", path), "profiles", path);
        YamlMappingNode roleSkill = RequireMapping(RequireNode(profiles, "role-skill", path), "role-skill", path);
        YamlMappingNode outputIdentity = RequireMapping(
            RequireNode(roleSkill, "output-identity", path),
            "output-identity",
            path);
        YamlSequenceNode sharedIdentities = RequireSequence(
            RequireNode(roleSkill, "shared-identities", path),
            "shared-identities",
            path);

        return new RoleSkillProfile(
            RequireScalar(roleSkill, "no-primary-agent", path),
            RequireScalar(roleSkill, "no-agent-primitive", path),
            RequireScalar(roleSkill, "body-source", path),
            RequireScalar(outputIdentity, "unoccupied", path),
            RequireScalar(outputIdentity, "shared", path),
            RequireScalar(outputIdentity, "collision", path),
            RequireScalar(outputIdentity, "prefix", path),
            sharedIdentities.Children
                .Select(node => RequireScalar(node, "shared identity", path))
                .ToArray());
    }

    private static YamlNode RequireNode(YamlMappingNode mapping, string key, string path)
    {
        foreach (KeyValuePair<YamlNode, YamlNode> pair in mapping.Children)
        {
            if (pair.Key is YamlScalarNode scalar &&
                string.Equals(scalar.Value, key, StringComparison.Ordinal))
            {
                return pair.Value;
            }
        }

        throw new InvalidDataException($"YAML document '{path}' is missing '{key}'.");
    }

    private static YamlMappingNode RequireMapping(YamlNode node, string field, string path)
    {
        return node as YamlMappingNode ??
               throw new InvalidDataException($"YAML document '{path}' field '{field}' must be a mapping.");
    }

    private static YamlSequenceNode RequireSequence(YamlNode node, string field, string path)
    {
        return node as YamlSequenceNode ??
               throw new InvalidDataException($"YAML document '{path}' field '{field}' must be a sequence.");
    }

    private static string RequireScalar(YamlMappingNode mapping, string key, string path)
    {
        return RequireScalar(RequireNode(mapping, key, path), key, path);
    }

    private static string RequireScalar(YamlNode node, string field, string path)
    {
        return node is YamlScalarNode { Value: not null } scalar
            ? scalar.Value
            : throw new InvalidDataException($"YAML document '{path}' field '{field}' must be a scalar.");
    }

    private sealed record RoleSkillProfile(
        string NoPrimaryAgent,
        string NoAgentPrimitive,
        string BodySource,
        string UnoccupiedIdentity,
        string SharedIdentity,
        string CollisionIdentity,
        string Prefix,
        IReadOnlyList<string> SharedIdentities);
}
