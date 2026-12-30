using System.Text.Json;
using System.Text.RegularExpressions;
using KyberWeave.Core.Configuration;
using KyberWeave.Tests.Configuration;
using KyberWeave.Tests.Corpus;
using Xunit;
using YamlDotNet.RepresentationModel;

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

    /// <summary>`delta` and not `scan`, which exits 0 whatever it finds.</summary>
    private static readonly string[] SlopScanRun =
        [
            "node", "dash/node_modules/slop-scan/bin/slop-scan.js", "delta", "--base-report", "dash/slop-scan.baseline.json",
            "--head", "dash", "--fail-on", "added,worsened",
        ];

    /// <summary>slopwatch's baseline stays empty: an accepted finding is an ignore with a reason beside the code.</summary>
    [Fact]
    public void TheSlopwatchBaselineHasNoEntries()
    {
        const string file = ".slopwatch/baseline.json";
        using JsonDocument baseline = JsonDocument.Parse(Corpus.ReadText(file));

        Assert.True(
            At(baseline.RootElement, file, JsonValueKind.Array, "entries").GetArrayLength() == 0,
            ".slopwatch/baseline.json has entries. Fix the finding, or put a '// slopwatch-ignore: <rule> reason: <why>' " +
            "comment on the line, where a reviewer sees it.");
    }

    /// <summary>Both scanners run at one exact version, so a finding never appears because a tool moved.</summary>
    [Fact]
    public void BothScannersArePinnedToOneExactVersion()
    {
        const string toolsFile = ".config/dotnet-tools.json";
        using JsonDocument tools = JsonDocument.Parse(Corpus.ReadText(toolsFile));
        Assert.Matches(
            @"^\d+\.\d+\.\d+$",
            At(tools.RootElement, toolsFile, JsonValueKind.String, "tools", "slopwatch.cmd", "version").GetString()!);
        At(tools.RootElement, toolsFile, JsonValueKind.False, "tools", "slopwatch.cmd", "rollForward");

        const string packageFile = "dash/package.json";
        using JsonDocument package = JsonDocument.Parse(Corpus.ReadText(packageFile));
        string slopScan = At(package.RootElement, packageFile, JsonValueKind.String, "devDependencies", SlopScan).GetString()!;
        Assert.Matches(@"^\d+\.\d+\.\d+$", slopScan);

        // A baseline another version wrote may fingerprint findings differently and report every old one as new.
        const string baselineFile = "dash/slop-scan.baseline.json";
        using JsonDocument baseline = JsonDocument.Parse(Corpus.ReadText(baselineFile));
        Assert.Equal(
            slopScan,
            At(baseline.RootElement, baselineFile, JsonValueKind.String, "metadata", "tool", "version").GetString());
        Assert.Equal(".", At(baseline.RootElement, baselineFile, JsonValueKind.String, "rootDir").GetString());

        // The writer drops what a comparison does not need, so the file is the same on every machine.
        Assert.All(
            ["files", "directories", "fileScores", "directoryScores"],
            name => Assert.Equal(0, At(baseline.RootElement, baselineFile, JsonValueKind.Array, name).GetArrayLength()));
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
        Assert.Equal(SlopScanRun, slopScan.Run);
    }

    /// <summary>Every task list that builds C# runs slopwatch, and every one that lints the dash runs slop-scan.</summary>
    [Fact]
    public void EveryTaskListThatChecksTheLanguageRunsItsScanner()
    {
        KyberWeaveConfig config = Load();
        List<string> problems = [];
        int csharpLists = 0;
        int dashLists = 0;

        foreach ((string key, IReadOnlyList<ReviewTaskGate> gates) in config.Review.TechnologyGates.Concat(config.Review.TaskGates))
        {
            if (gates.Any(gate => CSharpMarkers.Contains(gate.Id, StringComparer.Ordinal)))
            {
                csharpLists++;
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
                dashLists++;
                if (gates.SingleOrDefault(gate => gate.Id == SlopScan) is not { Blocking: false } dashScanner
                    || !dashScanner.Run.SequenceEqual(SlopScanRun, StringComparer.Ordinal))
                    problems.Add($"'{key}' lints the dash without the advisory '{SlopScan}' gate.");
            }
        }

        Assert.True(csharpLists > 0 && dashLists > 0, "No task list builds C#, or none lints the dash, so this test checked nothing.");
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

    /// <summary>A path filter that stops matching would skip the job, and a skipped job counts as passed.</summary>
    [Fact]
    public void CiRunsSlopwatchForEveryFileItReadsOnBothSystems()
    {
        const string ci = ".github/workflows/ci.yml";
        YamlMappingNode changes = WorkflowFile.Job(ci, "changes");
        YamlMappingNode job = WorkflowFile.Job(ci, Slopwatch);

        Assert.Equal("needs.changes.outputs.slopwatch == 'true'", RepositoryYaml.Scalar(job, "if"));
        Assert.Contains("changes", WorkflowFile.NeedsOf(job));
        YamlMappingNode outputs = Assert.IsType<YamlMappingNode>(RepositoryYaml.Child(changes, "outputs"));
        Assert.Equal("${{ steps.areas.outputs.slopwatch }}", RepositoryYaml.Scalar(outputs, Slopwatch));

        YamlMappingNode strategy = Assert.IsType<YamlMappingNode>(RepositoryYaml.Child(job, "strategy"));
        YamlMappingNode matrix = Assert.IsType<YamlMappingNode>(RepositoryYaml.Child(strategy, "matrix"));
        YamlSequenceNode systems = Assert.IsType<YamlSequenceNode>(RepositoryYaml.Child(matrix, "os"));
        Assert.Equal(["ubuntu-latest", "windows-latest"], systems.Children.OfType<YamlScalarNode>().Select(node => node.Value));

        string classify = Assert.Single(WorkflowFile.Steps(changes), step => step.Name == "Classify changed files").Run!;
        Assert.Contains("echo \"slopwatch=true\"", classify, StringComparison.Ordinal);
        Assert.Contains("echo \"slopwatch=${slopwatch}\"", classify, StringComparison.Ordinal);
        Match filter = Regex.Match(classify, @"slopwatch=""\$\(has '(?<pattern>[^']+)'\)""");
        Assert.True(filter.Success, "The slopwatch path filter was not found.");
        Assert.All(
            ["src/A.cs", "dash/server/A.csproj", "Directory.Build.props", "a/b.targets", ".slopwatch/baseline.json", ".config/dotnet-tools.json"],
            path => Assert.Matches(filter.Groups["pattern"].Value, path));
    }

    /// <summary>A cloud session starts on a new machine; without the restore every C# task gate fails there.</summary>
    [Theory]
    [InlineData("scripts/cloud-session-setup.sh")]
    [InlineData("scripts/codex-cloud-setup.sh")]
    public void ACloudSessionRestoresThePinnedTool(string script)
    {
        string text = Corpus.ReadText(script);
        int root = text.IndexOf("REPO_ROOT=\"$(", StringComparison.Ordinal);
        int home = text.IndexOf("cd \"$HOME\"", StringComparison.Ordinal);

        Assert.Matches(@"(?m)^\s*\(cd ""\$REPO_ROOT"" && dotnet tool restore\)", text);
        Assert.True(root >= 0, $"{script} does not resolve the repository root.");
        Assert.True(home >= 0, $"{script} no longer leaves the repository with the 'cd \"$HOME\"' this test looks for.");
        Assert.True(root < home, $"{script} resolves the repository root after it has left the repository.");
    }

    /// <summary>The Claude setup carries on after a failed restore, so the session's status line has to say so.</summary>
    [Fact]
    public void AFailedRestoreShowsInTheClaudeSessionStatus()
    {
        Assert.Matches(
            @"(?m)^    \(cd ""\$REPO_ROOT"" && dotnet tool restore\) \|\| DOTNET_NOTE=""\$DOTNET_NOTE; dotnet tool restore FAILED",
            Corpus.ReadText("scripts/cloud-session-setup.sh"));
    }

    /// <summary>The value at <paramref name="path"/>, or a failure naming the file whose shape is wrong.</summary>
    private static JsonElement At(JsonElement root, string file, JsonValueKind kind, params string[] path)
    {
        JsonElement element = root;
        foreach (string name in path)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out element))
                Assert.Fail($"{file} has no '{string.Join(" > ", path)}'.");
        }

        if (element.ValueKind != kind)
            Assert.Fail($"{file}: '{string.Join(" > ", path)}' is {element.ValueKind}, not {kind}.");

        return element;
    }

    private static KyberWeaveConfig Load() => ConfigFileReader.Load(Corpus.Root);
}
