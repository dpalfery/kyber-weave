using KyberWeave.Core.Configuration;
using KyberWeave.Core.Review;
using Xunit;
using YamlDotNet.Core;

namespace KyberWeave.Tests;

/// <summary>
/// The <c>review:</c> section decides what a reviewer is allowed to execute and what it may
/// never approve, so every constraint is enforced where the operator wrote it rather than
/// where something later acts on it.
/// </summary>
public class ReviewConfigTests
{
    private static ReviewConfig Load(string yaml) =>
        KyberWeaveConfigAssembler.FromYaml(yaml).Review;

    private static YamlException Invalid(string yaml) =>
        Assert.ThrowsAny<YamlException>(() => Load(yaml));

    [Fact]
    public void AnUnconfiguredHostDeclaresNoGatesAndDefaultPolicyThresholds()
    {
        ReviewConfig config = Load("ontology:\n  docs-root: docs\n");

        Assert.Empty(config.Gates);
        Assert.Equal(7, config.Policy.MinConfidence);
        Assert.Equal(3, config.Policy.MajorCountBlocks);
        Assert.False(config.Coverage.IsDeclared);
        Assert.False(config.CouncilEnabled);
        Assert.Null(typeof(ReviewPolicy).GetProperty("AlwaysHuman"));
        Assert.Null(typeof(ReviewPolicy).GetProperty("MaxReviewableLines"));
    }

    /// <summary>
    /// The review council is experimental, so a host that says nothing gets it off. Only an explicit
    /// <c>enabled: true</c> turns it on.
    /// </summary>
    [Theory]
    [InlineData("review:\n  council: {}\n", false)]
    [InlineData("review:\n  council:\n    enabled: false\n", false)]
    [InlineData("review:\n  council:\n    enabled: true\n", true)]
    public void TheReviewCouncilIsOffUnlessTheHostEnablesIt(string yaml, bool expected) =>
        Assert.Equal(expected, Load(yaml).CouncilEnabled);

    [Fact]
    public void AnUnknownKeyUnderTheCouncilIsReported()
    {
        ReviewConfig config = Load("review:\n  council:\n    enabled: true\n    seats: 3\n");

        Assert.Contains(
            config.Warnings,
            warning => warning.Contains("review.council", StringComparison.Ordinal) &&
                       warning.Contains("seats", StringComparison.Ordinal));
    }

    /// <summary>
    /// The retired policy keys must not disappear silently: a host that still carries them is told
    /// they are ignored rather than believing the old escalation is in force.
    /// </summary>
    [Fact]
    public void LegacyReviewPolicyKeysAreReportedAsUnknown()
    {
        ReviewConfig config = Load("""
            review:
              policy:
                always-human: true
                max-reviewable-lines: 1000
            """);

        Assert.Contains(
            config.Warnings,
            warning => warning.Contains("review.policy", StringComparison.Ordinal) &&
                       warning.Contains("always-human", StringComparison.Ordinal));
        Assert.Contains(
            config.Warnings,
            warning => warning.Contains("review.policy", StringComparison.Ordinal) &&
                       warning.Contains("max-reviewable-lines", StringComparison.Ordinal));
    }

    [Fact]
    public void GatesAreReadAsArgvInDeclarationOrder()
    {
        ReviewConfig config = Load("""
            review:
              gates:
                - id: build
                  run: [dotnet, build, -c, Release]
                - id: test
                  run: [dotnet, test]
                  blocking: false
            """);

        Assert.Equal(["build", "test"], config.Gates.Select(g => g.Id));
        Assert.Equal(["dotnet", "build", "-c", "Release"], config.Gates[0].Run);
        Assert.True(config.Gates[0].Blocking);
        Assert.False(config.Gates[1].Blocking);
    }

    /// <summary>
    /// A gate id is cited in reports and suppressions, so a duplicate makes every downstream
    /// reference ambiguous rather than merely untidy.
    /// </summary>
    [Fact]
    public void ADuplicateGateIdIsRejected() =>
        Assert.Contains(
            "more than once",
            Invalid("review:\n  gates:\n    - id: build\n      run: [a]\n    - id: build\n      run: [b]\n").Message,
            StringComparison.Ordinal);

    [Theory]
    [InlineData("Build")]
    [InlineData("build_gate")]
    [InlineData("-build")]
    public void AGateIdThatIsNotALookupNameIsRejected(string id) =>
        Assert.Contains(
            "lookup name",
            Invalid($"review:\n  gates:\n    - id: {id}\n      run: [a]\n").Message,
            StringComparison.Ordinal);

    [Fact]
    public void AGateWithNoCommandIsRejected() =>
        Assert.Contains(
            "no run command",
            Invalid("review:\n  gates:\n    - id: build\n      run: []\n").Message,
            StringComparison.Ordinal);

    /// <summary>
    /// A suppression nobody can evaluate later is a permanent one, and a permanent
    /// suppression is how a review system quietly stops reviewing.
    /// </summary>
    [Fact]
    public void ASuppressionWithoutAReasonIsRejected() =>
        Assert.Contains(
            "no reason",
            Invalid("review:\n  policy:\n    suppressions:\n      - id: a/b\n        expires: 2026-11-18\n").Message,
            StringComparison.Ordinal);

    [Fact]
    public void ASuppressionWithoutAnExpiryIsRejected() =>
        Assert.Contains(
            "do not last forever",
            Invalid("review:\n  policy:\n    suppressions:\n      - id: a/b\n        reason: Generated code.\n").Message,
            StringComparison.Ordinal);

    [Fact]
    public void PolicyValuesAreReadAndBoundsChecked()
    {
        ReviewConfig config = Load("""
            review:
              coverage:
                file-line-percent: 85
                class-line-percent: 80
              policy:
                major-count-blocks: 2
                min-confidence: 8
                suppressions:
                  - id: correctness/generated
                    reason: Regenerated client.
                    expires: 2026-11-18
            """);

        Assert.Equal(2, config.Policy.MajorCountBlocks);
        Assert.Equal(8, config.Policy.MinConfidence);
        Assert.True(config.Coverage.IsDeclared);
        Assert.Equal(new DateOnly(2026, 11, 18), Assert.Single(config.Policy.Suppressions).Expires);
    }

    [Fact]
    public void StrictnessDefaultsToBalancedWithTheProductThresholds()
    {
        ReviewPolicy policy = Load("review:\n  policy: {}\n").Policy;

        Assert.Equal(ReviewStrictness.Balanced, policy.Strictness);
        Assert.Equal(7, policy.MinConfidence);
        Assert.Equal(3, policy.MajorCountBlocks);
    }

    [Theory]
    [InlineData("lenient", ReviewStrictness.Lenient, 8, 5)]
    [InlineData("balanced", ReviewStrictness.Balanced, 7, 3)]
    [InlineData("strict", ReviewStrictness.Strict, 5, 1)]
    [InlineData("Strict", ReviewStrictness.Strict, 5, 1)]
    public void StrictnessSelectsTheConfidenceFloorAndMajorThreshold(
        string value, ReviewStrictness expected, int floor, int majors)
    {
        ReviewPolicy policy = Load($"review:\n  policy:\n    strictness: {value}\n").Policy;

        Assert.Equal(expected, policy.Strictness);
        Assert.Equal(floor, policy.MinConfidence);
        Assert.Equal(majors, policy.MajorCountBlocks);
    }

    [Fact]
    public void AnExplicitThresholdOverridesTheStrictnessPreset()
    {
        ReviewPolicy policy = Load(
            "review:\n  policy:\n    strictness: strict\n    min-confidence: 8\n").Policy;

        Assert.Equal(ReviewStrictness.Strict, policy.Strictness);
        Assert.Equal(8, policy.MinConfidence);
        Assert.Equal(1, policy.MajorCountBlocks);
    }

    [Fact]
    public void AnExplicitMajorThresholdOverridesTheStrictnessPreset()
    {
        ReviewPolicy policy = Load(
            "review:\n  policy:\n    strictness: strict\n    major-count-blocks: 2\n").Policy;

        Assert.Equal(ReviewStrictness.Strict, policy.Strictness);
        Assert.Equal(2, policy.MajorCountBlocks);
        Assert.Equal(5, policy.MinConfidence);
    }

    [Fact]
    public void ThePaddedStrictnessValueIsAcceptedAndAppliesItsPreset()
    {
        ReviewPolicy policy = Load("review:\n  policy:\n    strictness: \" strict \"\n").Policy;

        Assert.Equal(ReviewStrictness.Strict, policy.Strictness);
        Assert.Equal(5, policy.MinConfidence);
        Assert.Equal(1, policy.MajorCountBlocks);
    }

    [Fact]
    public void TheBalancedPresetMatchesTheProductDefaults()
    {
        ReviewPolicy balanced = ReviewPolicy.ForStrictness(ReviewStrictness.Balanced);

        Assert.Equal(ReviewPolicy.ProductDefaults.MinConfidence, balanced.MinConfidence);
        Assert.Equal(ReviewPolicy.ProductDefaults.MajorCountBlocks, balanced.MajorCountBlocks);
    }

    [Fact]
    public void AnUnknownStrictnessIsRejectedAndNamesTheValidValues()
    {
        string message = Invalid("review:\n  policy:\n    strictness: paranoid\n").Message;

        Assert.Contains("strictness", message, StringComparison.Ordinal);
        Assert.Contains("lenient", message, StringComparison.Ordinal);
        Assert.Contains("strict", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("min-confidence: 0", "min-confidence")]
    [InlineData("min-confidence: 11", "min-confidence")]
    [InlineData("major-count-blocks: 0", "major-count-blocks")]
    public void OutOfRangePolicyValuesAreRejected(string line, string expected) =>
        Assert.Contains(expected, Invalid($"review:\n  policy:\n    {line}\n").Message, StringComparison.Ordinal);

    /// <summary>
    /// <c>review.policy.fix-level</c> decides which severities a fix round takes: each level includes the ones before it,
    /// the default is <c>minor</c>, and the retired <c>minor-findings</c> key reads as <c>major</c> (<c>follow-up</c>) or
    /// <c>minor</c> (<c>fix</c>).
    /// </summary>
    [Theory]
    [InlineData("review:\n  policy: {}\n", "minor", true, true, true, false)]
    [InlineData("review:\n  policy:\n    fix-level: critical\n", "critical", true, false, false, false)]
    [InlineData("review:\n  policy:\n    fix-level: major\n", "major", true, true, false, false)]
    [InlineData("review:\n  policy:\n    fix-level: minor\n", "minor", true, true, true, false)]
    [InlineData("review:\n  policy:\n    fix-level: nitpick\n", "nitpick", true, true, true, true)]
    [InlineData("review:\n  policy:\n    minor-findings: follow-up\n", "major", true, true, false, false)]
    [InlineData("review:\n  policy:\n    minor-findings: fix\n", "minor", true, true, true, false)]
    [InlineData("review:\n  policy:\n    fix-level: major\n    minor-findings: fix\n", "major", true, true, false, false)]
    public void TheFixLevelDecidesWhichSeveritiesAFixRoundTakes(
        string yaml, string name, bool critical, bool major, bool minor, bool nitpick)
    {
        ReviewPolicy policy = Load(yaml).Policy;
        ReviewFinding finding = new("security/name", "security", ReviewSeverity.Minor, 9, "src/A.cs", 1);

        Assert.Equal(name, policy.FixLevelName);
        Assert.Equal(critical, policy.FixRoundTakes(finding with { Severity = ReviewSeverity.Critical }));
        Assert.Equal(major, policy.FixRoundTakes(finding with { Severity = ReviewSeverity.Major }));
        Assert.Equal(minor, policy.FixRoundTakes(finding with { Severity = ReviewSeverity.Minor }));
        Assert.Equal(nitpick, policy.FixRoundTakes(finding with { Severity = ReviewSeverity.Nitpick }));
    }

    [Fact]
    public void AnUnknownFixLevelIsRejectedNamingTheChoices() =>
        Assert.Contains(
            "use critical, major, minor or nitpick",
            Invalid("review:\n  policy:\n    fix-level: ignore\n").Message,
            StringComparison.Ordinal);

    [Fact]
    public void AnUnknownRetiredMinorFindingsValueIsRejectedPointingAtTheNewKey() =>
        Assert.Contains(
            "review.policy.fix-level",
            Invalid("review:\n  policy:\n    minor-findings: ignore\n").Message,
            StringComparison.Ordinal);

    [Fact]
    public void CoverageOutsideZeroToOneHundredIsRejected() =>
        Assert.Contains(
            "between 0 and 100",
            Invalid("review:\n  coverage:\n    file-line-percent: 101\n").Message,
            StringComparison.Ordinal);

    /// <summary>
    /// The ready-queue dispatcher caps concurrent workers from this value, so an operator who
    /// writes nothing still gets the product default rather than unbounded parallelism.
    /// </summary>
    [Fact]
    public void AbsentMaxConcurrentWorkersDefaultsToFour()
    {
        ReviewConfig config = Load("ontology:\n  docs-root: docs\n");

        object? workers = MaxConcurrentWorkersOrNull(config);

        Assert.True(
            workers is not null,
            "T5 RED (issue #386 item E): ReviewConfig.MaxConcurrentWorkers does not exist yet; " +
            "T5 GREEN adds review.max-concurrent-workers with default 4.");
        Assert.Equal((object)4, workers);
    }

    /// <summary>
    /// A host that names a cap gets that cap: the value is read where the operator wrote it,
    /// not replaced by the default.
    /// </summary>
    [Fact]
    public void SetMaxConcurrentWorkersIsHonored()
    {
        ReviewConfig config = Load("review:\n  max-concurrent-workers: 8\n");

        object? workers = MaxConcurrentWorkersOrNull(config);

        Assert.True(
            workers is not null,
            "T5 RED (issue #386 item E): review.max-concurrent-workers is not read yet; " +
            "T5 GREEN binds it to ReviewConfig.MaxConcurrentWorkers.");
        Assert.Equal((object)8, workers);
    }

    /// <summary>
    /// Zero workers would run nothing and a negative count is meaningless, so either is refused
    /// where the operator wrote it rather than stalling the ready queue at runtime.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NonPositiveMaxConcurrentWorkersIsRejected(int workers) =>
        Assert.Contains(
            "max-concurrent-workers",
            Invalid($"review:\n  max-concurrent-workers: {workers}\n").Message,
            StringComparison.Ordinal);

    /// <summary>
    /// A council deadline of zero would stop every gate before it started, and a negative one means nothing, so either
    /// is refused where the operator wrote it, under the key's own name.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-30)]
    public void NonPositiveCouncilDeadlineIsRejectedNamingTheKey(int seconds) =>
        Assert.Contains(
            "council-deadline-seconds",
            Invalid($"review:\n  council-deadline-seconds: {seconds}\n").Message,
            StringComparison.Ordinal);

    /// <summary>
    /// ASSUMED API (T5 RED, issue #386 item E): <c>review.max-concurrent-workers</c> reads as
    /// <c>ReviewConfig.MaxConcurrentWorkers</c> (default 4). T5 GREEN provides the member; until
    /// then the value is observed through reflection so the suite still builds and the RED is a
    /// failing assertion rather than a broken assembly.
    /// </summary>
    private static object? MaxConcurrentWorkersOrNull(ReviewConfig config) =>
        typeof(ReviewConfig).GetProperty("MaxConcurrentWorkers")?.GetValue(config);

    [Fact]
    public void TheSkepticSettingsAreReadAndKeepTheirDefaults()
    {
        ReviewSkeptic read = KyberWeaveConfigAssembler.FromYaml(
            "review:\n  skeptic:\n    minimum-severity: major\n    test-command: [make, test]\n    max-tokens: 2500000\n    rule-sources: [docs/a, \"!docs/a/b\"]\n").Review.Skeptic;

        Assert.Equal(ReviewFixLevel.Major, read.MinimumSeverity);
        Assert.Equal(["make", "test"], read.TestCommand);
        Assert.Equal(2_500_000, read.MaxTokens);
        Assert.Equal(["docs/a", "!docs/a/b"], read.RuleSources);
        Assert.True(read.RequireTestProof);
        Assert.False(read.Coverage);
        Assert.False(read.DeliberateMistakes);
        Assert.Empty(read.Tools);
    }

    [Fact]
    public void AnAnalysisToolIsReadWithItsDefaults()
    {
        IReadOnlyList<ReviewTool> read = KyberWeaveConfigAssembler.FromYaml(
            "review:\n  skeptic:\n    tools:\n      - id: lint\n        run: [lint, \"--out={report}\"]\n" +
            "      - id: more\n        run: [more, \"{report-folder}\"]\n        include: [\"**/*.cs\"]\n        timeout-seconds: 5\n" +
            "        exit-codes: [0, 1]\n        findings: [A1, B2]\n").Review.Skeptic.Tools;

        Assert.Equal(("lint", 900), (read[0].Id, read[0].TimeoutSeconds));
        Assert.Equal(["lint", "--out={report}"], read[0].Run);
        Assert.Equal([0], read[0].ExitCodes);
        Assert.Empty(read[0].Findings);
        Assert.Equal(5, read[1].TimeoutSeconds);
        Assert.Equal(["**/*.cs"], read[1].Include);
        Assert.Equal([0, 1], read[1].ExitCodes);
        Assert.Equal(["A1", "B2"], read[1].Findings);
    }

    [Fact]
    public void SpacesAroundARuleOrAPatternAreNotPartOfIt()
    {
        ReviewTool read = Assert.Single(KyberWeaveConfigAssembler.FromYaml(
            "review:\n  skeptic:\n    tools: [{ id: a, run: [a, \"{report}\"], findings: [\" A1 \"], include: [\" **/*.cs\"] }]\n").Review.Skeptic.Tools);

        Assert.Equal(("A1", "**/*.cs"), (Assert.Single(read.Findings), Assert.Single(read.Include)));
    }

    /// <summary>A script has braces of its own, and only a word in braces looks like a token.</summary>
    [Fact]
    public void AScriptMayUseBraces()
    {
        const string script = "a \"${name}\" | awk '{ print $1 }' > \"$0\"";

        ReviewTool read = Assert.Single(KyberWeaveConfigAssembler.FromYaml(
            $"review:\n  skeptic:\n    tools:\n      - id: a\n        run:\n          - bash\n          - -c\n          - |-\n            {script}\n          - \"{{report}}\"\n").Review.Skeptic.Tools);

        Assert.Equal(script, read.Run[2]);
    }

    [Fact]
    public void AMisspelledKeyOfAnAnalysisToolIsReported() =>
        Assert.Equal(
            ["review.skeptic.tools 'a' has unknown key 'exit-code'; it is ignored."],
            ReviewConfigParser.UnknownKeyWarnings("review:\n  skeptic:\n    tools: [{ id: a, run: [a], exit-code: [1], timeout-seconds: 5, exit-codes: [0], include: [b], findings: [c] }]\n"));

    [Theory]
    [InlineData("max-tokens: 0", "max-tokens")]
    [InlineData("test-command: []", "test-command")]
    [InlineData("test-command: [make, \"\"]", "test-command")]
    [InlineData("mistake-test-projects: [\"\"]", "mistake-test-projects")]
    [InlineData("minimum-severity: huge", "review.skeptic.minimum-severity")]
    [InlineData("rule-sources: [docs/a, \"!\"]", "review.skeptic.rule-sources")]
    [InlineData("tools: [{ run: [a, \"{report}\"] }]", "review.skeptic.tools id ''")]
    [InlineData("tools: [{ id: ../a, run: [a, \"{report}\"] }]", "review.skeptic.tools id '../a'")]
    [InlineData("tools: [{ id: a, run: [a, \"{report}\"] }, { id: a, run: [b, \"{report}\"] }]", "'a' more than once")]
    [InlineData("tools: [{ id: a }]", "review.skeptic.tools 'a' needs a run command")]
    [InlineData("tools: [{ id: a, run: [a, \"\", \"{report}\"] }]", "review.skeptic.tools 'a' needs a run command")]
    [InlineData("tools: [{ id: a, run: [a, b] }]", "where its report goes")]
    [InlineData("tools: [{ id: a, run: [a, \"{report}\", \"{report-folder}\"] }]", "only one of them")]
    [InlineData("tools: [{ id: a, run: [\"{report}a\", \"{report}\"] }]", "brace in its program name")]
    [InlineData("tools: [{ id: a, run: [a, \"{report}\", \"{changed}\"] }]", "unknown token '{changed}'")]
    [InlineData("tools: [{ id: a, run: [a, \"{report}\", \"{report2}\"] }]", "unknown token '{report2}'")]
    [InlineData("tools: [{ id: a, run: [a, \"{report}\", \"{Report}\"] }]", "unknown token '{Report}'")]
    [InlineData("tools: [{ id: a, run: [a, \"{report}\", \"{report_folder}\"] }]", "unknown token '{report_folder}'")]
    [InlineData("tools: [{ id: a, run: [a, \"{{report}}\"] }]", "unknown token '{{report}}'")]
    [InlineData("tools: [{ id: a, run: [a, \"{report}\", \"${report-folder}\"] }]", "unknown token '${report-folder}'")]
    [InlineData("tools: [{ id: a, run: [a, \"{report}\"], timeout-seconds: 0 }]", "timeout-seconds")]
    [InlineData("tools: [{ id: a, run: [a, \"{report}\"], exit-codes: [] }]", "exit-codes")]
    [InlineData("tools: [{ id: a, run: [a, \"{report}\"], findings: [\"\"] }]", "findings")]
    [InlineData("tools: [{ id: a, run: [a, \"{report}\"], include: [\"\"] }]", "include")]
    public void AWrongSkepticSettingIsRefusedByName(string line, string named)
    {
        YamlException refused = Assert.Throws<YamlException>(() => KyberWeaveConfigAssembler.FromYaml($"review:\n  skeptic:\n    {line}\n"));

        Assert.Contains(named, refused.Message, StringComparison.Ordinal);
    }
}
