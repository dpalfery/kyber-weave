using KyberWeave.Tests.Corpus;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// Pins that the CI skill gate covers every skill folder under <c>.apm/skills</c>.
/// </summary>
/// <remarks>
/// The gate step reads its skill list from the folder, so validate, lint and scan cover a new skill
/// without an edit. Code scanning needs one upload step per skill, because each upload carries its own
/// category; this suite fails when a skill folder has no such step, or when the loop goes back to a
/// hand-kept list. The review gates in <c>.kyber-weave/kyber-weave.yml</c> are listed per skill, so it also
/// fails when a skill folder lacks its validate, lint or scan gate. It reads files only.
/// </remarks>
public sealed class CiSkillGateCoverageTests
{
    private static readonly ICorpusSource Corpus = CheckoutCorpusSource.Checkout;

    /// <summary>The gate step enumerates <c>.apm/skills/*/</c> instead of listing skills by hand.</summary>
    [Fact]
    public void SkillGateEnumeratesTheSkillsFolder()
    {
        string ci = ReadCi();

        Assert.Contains("for dir in .apm/skills/*/", ci, StringComparison.Ordinal);
        Assert.DoesNotContain("skills_dirs=(.apm/skills/", ci, StringComparison.Ordinal);
    }

    /// <summary>Skills outside <c>.apm/skills</c> are validated too, from git's list rather than a hand-kept one.</summary>
    [Fact]
    public void SkillGateValidatesTheSkillsKeptElsewhere()
    {
        string ci = ReadCi();

        int start = ci.IndexOf("other_dirs=\"$(git ls-files '*/SKILL.md'", StringComparison.Ordinal);
        int end = ci.IndexOf("done <<<\"${other_dirs}\"", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "ci.yml no longer lists the other skill folders from git and loops over them.");
        string block = ci[start..end];

        Assert.Contains("grep -v -e '^\\.apm/skills/' -e '^samples/bad-skills/'", block, StringComparison.Ordinal);
        Assert.Contains("$CLI skill validate \"${skills_dir}\" --format table </dev/null || EXIT_CODE=1", block, StringComparison.Ordinal);
    }

    /// <summary>Every skill folder has a SARIF upload step for the file the gate writes for it.</summary>
    [Fact]
    public void EverySkillFolderHasASarifUploadStep()
    {
        string ci = ReadCi();
        string[] skills = SkillFolders();
        Assert.NotEmpty(skills);

        List<string> missing = skills
            .Where(skill => !ci.Contains($"sarif_file: kyber-weave-sarif/skills-_apm_skills_{skill}.sarif", StringComparison.Ordinal))
            .ToList();

        Assert.True(
            missing.Count == 0,
            $"ci.yml has no SARIF upload step for: {string.Join(", ", missing)}. Add one per skill to the skill-docs-gate job.");
    }

    /// <summary>Every skill folder has its validate, lint and scan review gates in the repository configuration.</summary>
    [Fact]
    public void EverySkillFolderHasAValidateLintAndScanGate()
    {
        string config = Corpus.ReadText(".kyber-weave/kyber-weave.yml");
        string[] skills = SkillFolders();
        Assert.NotEmpty(skills);

        List<string> missing = [];
        foreach (string skill in skills)
        {
            foreach (string verb in new[] { "validate", "lint", "scan" })
            {
                string argv = $"skill, {verb}, .apm/skills/{skill}";
                if (!config.Contains(argv + "]", StringComparison.Ordinal) && !config.Contains(argv + ",", StringComparison.Ordinal))
                    missing.Add($"{verb} {skill}");
            }
        }

        Assert.True(
            missing.Count == 0,
            $"kyber-weave.yml has no review gate for: {string.Join("; ", missing)}. Add the validate, lint and scan triplet under review.gates.");
    }

    private static string[] SkillFolders() =>
        [.. Corpus.EnumerateDirectories(".apm/skills").Select(directory => Path.GetFileName(directory)!).Order(StringComparer.Ordinal)];

    private static string ReadCi() => Corpus.ReadText(".github/workflows/ci.yml");
}
