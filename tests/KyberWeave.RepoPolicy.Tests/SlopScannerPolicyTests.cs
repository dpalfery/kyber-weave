using System.Text.Json;
using KyberWeave.Core.Configuration;
using KyberWeave.Tests.Configuration;
using KyberWeave.Tests.Corpus;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// Pins how this repository runs the AI-slop scanners: slopwatch blocks, slop-scan advises, both are pinned in the
/// repository, and neither can be quieted by growing a baseline unnoticed.
/// </summary>
public sealed class SlopScannerPolicyTests
{
    private const string Slopwatch = "slopwatch";
    private const string SlopScan = "slop-scan";

    private static readonly ICorpusSource Corpus = CheckoutCorpusSource.Checkout;

    /// <summary>The gates that mark a list as one that checks C#, and one that checks the dash TypeScript.</summary>
    private static readonly string[] CSharpMarkers = ["dotnet-build", "dash-build"];

    /// <summary>slopwatch's baseline stays empty: an accepted finding is an ignore with a reason beside the code.</summary>
    [Fact]
    public void TheSlopwatchBaselineHasNoEntries()
    {
        using JsonDocument baseline = JsonDocument.Parse(Corpus.ReadText(".slopwatch/baseline.json"));

        Assert.True(
            baseline.RootElement.GetProperty("entries").GetArrayLength() == 0,
            ".slopwatch/baseline.json has entries. Fix the finding, or put a '// slopwatch-ignore: <rule> reason: <why>' " +
            "comment on the line, where a reviewer sees it.");
    }

    /// <summary>Both scanners run at one exact version, so a finding never appears because a tool moved.</summary>
    [Fact]
    public void BothScannersArePinnedToOneExactVersion()
    {
        using JsonDocument tools = JsonDocument.Parse(Corpus.ReadText(".config/dotnet-tools.json"));
        JsonElement slopwatch = tools.RootElement.GetProperty("tools").GetProperty("slopwatch.cmd");
        Assert.Matches(@"^\d+\.\d+\.\d+$", slopwatch.GetProperty("version").GetString());
        Assert.False(slopwatch.GetProperty("rollForward").GetBoolean());

        using JsonDocument package = JsonDocument.Parse(Corpus.ReadText("dash/package.json"));
        string? slopScan = package.RootElement.GetProperty("devDependencies").GetProperty(SlopScan).GetString();
        Assert.Matches(@"^\d+\.\d+\.\d+$", slopScan);

        // A baseline another version wrote may fingerprint findings differently and report every old one as new.
        using JsonDocument baseline = JsonDocument.Parse(Corpus.ReadText("dash/slop-scan.baseline.json"));
        Assert.Equal(
            slopScan,
            baseline.RootElement.GetProperty("metadata").GetProperty("tool").GetProperty("version").GetString());
        Assert.Equal(".", baseline.RootElement.GetProperty("rootDir").GetString());
    }

    /// <summary>The review list runs both scanners: slopwatch over the whole tree and blocking, slop-scan advisory.</summary>
    [Fact]
    public void TheReviewListRunsBothScanners()
    {
        IReadOnlyList<ReviewGate> gates = Load().Review.Gates;

        ReviewGate slopwatch = Assert.Single(gates, gate => gate.Id == Slopwatch);
        Assert.True(slopwatch.Blocking);
        Assert.Equal(["dotnet", "slopwatch", "analyze", "--fail-on", "warning", "--exclude"], slopwatch.Run.Take(6));

        // slopwatch matches a leading wildcard against the absolute path, so "**/.claude/worktrees/**" would make a
        // checkout in that folder exclude itself: it would scan nothing and pass.
        Assert.All(slopwatch.Run.Skip(6), pattern => Assert.False(pattern.StartsWith('*'), $"'{pattern}' is not anchored to the repository root."));

        ReviewGate slopScan = Assert.Single(gates, gate => gate.Id == SlopScan);
        Assert.False(slopScan.Blocking);
    }

    /// <summary>Every task list that builds C# runs slopwatch, and every one that lints the dash runs slop-scan.</summary>
    [Fact]
    public void EveryTaskListThatChecksTheLanguageRunsItsScanner()
    {
        KyberWeaveConfig config = Load();
        List<string> problems = [];
        int inspected = 0;

        foreach ((string key, IReadOnlyList<ReviewTaskGate> gates) in config.Review.TechnologyGates.Concat(config.Review.TaskGates))
        {
            if (gates.Any(gate => CSharpMarkers.Contains(gate.Id, StringComparer.Ordinal)))
            {
                inspected++;
                ReviewTaskGate? scanner = gates.SingleOrDefault(gate => gate.Id == Slopwatch);
                if (scanner is not { Blocking: true })
                    problems.Add($"'{key}' builds C# without a blocking '{Slopwatch}' gate.");
                else if (!scanner.Run.SequenceEqual(
                             ["dotnet", "slopwatch", "analyze", "--fail-on", "warning", "-p", "{changed}"],
                             StringComparer.Ordinal))
                    problems.Add($"'{key}' runs '{string.Join(' ', scanner.Run)}'.");
            }

            if (gates.Any(gate => gate.Id == "dash-lint"))
            {
                inspected++;
                if (gates.SingleOrDefault(gate => gate.Id == SlopScan) is not { Blocking: false })
                    problems.Add($"'{key}' lints the dash without an advisory '{SlopScan}' gate.");
            }
        }

        Assert.True(inspected > 0, "No task list builds C# or lints the dash, so this test checked nothing.");
        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    /// <summary>CI scans the tree too, and its one required check waits for that job.</summary>
    [Fact]
    public void CiSummaryWaitsForSlopwatch()
    {
        const string ci = ".github/workflows/ci.yml";

        Assert.Contains(Slopwatch, WorkflowFile.NeedsOf(WorkflowFile.Job(ci, "ci-summary")));
        Assert.Contains(
            WorkflowFile.Steps(WorkflowFile.Job(ci, Slopwatch)),
            step => step.Run == "dotnet slopwatch analyze --fail-on warning");
        Assert.Contains(
            WorkflowFile.Steps(WorkflowFile.Job(ci, "ci-summary")),
            step => step.Run?.Contains("\"${{ needs.slopwatch.result }}\" \\", StringComparison.Ordinal) == true);
    }

    private static KyberWeaveConfig Load() => ConfigFileReader.Load(Corpus.Root);
}
