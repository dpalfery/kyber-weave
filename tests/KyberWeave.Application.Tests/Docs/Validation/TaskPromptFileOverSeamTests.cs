using KyberWeave.Contracts.Services;
using KyberWeave.Core;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Docs.Validation;
using KyberWeave.Domain.Docs;
using KyberWeave.Tests;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Application.Tests.Docs.Validation;

/// <summary>
/// The fallback harness's prompt file is written through the writable file-system seam, so a build runs over a
/// checkout held in memory and a failed write is a refusal rather than a prompt dispatched without its file.
/// </summary>
public sealed class TaskPromptFileOverSeamTests
{
    private const string Root = "/repo";

    private readonly InMemoryFileSystem _disk = new();

    [Fact]
    public void AFallbackHarnessGetsItsPromptFileInTheInMemoryCheckout()
    {
        TaskPromptResult result = Build("warp");

        Assert.True(result.Built, result.Refusal);
        string expected = $"{ScratchLayout.Root}/csharp-dev-medium/{TaskPromptService.PromptFileName}";
        Assert.Equal(expected, result.PromptFile);
        Assert.Equal(result.Prompt, _disk.ReadAllText(Root + "/" + expected));
    }

    /// <summary>Two helpers in one technology but of different tiers get different gates, so neither may overwrite the other's file.</summary>
    [Fact]
    public void HelpersOfDifferentTiersInOneTechnologyGetTheirOwnFiles()
    {
        TaskPromptResult easy = Build("warp", "easy");
        TaskPromptResult hard = Build("warp", "hard");

        Assert.NotEqual(easy.PromptFile, hard.PromptFile);
        Assert.Contains("gates of dev-easy", _disk.ReadAllText(Root + "/" + easy.PromptFile), StringComparison.Ordinal);
        Assert.Contains("gates of dev-hard", _disk.ReadAllText(Root + "/" + hard.PromptFile), StringComparison.Ordinal);
    }

    [Fact]
    public void AHarnessThatTheDispatchHookRewritesWritesNoFile()
    {
        TaskPromptResult result = Build("claude");

        Assert.True(result.Built, result.Refusal);
        Assert.Null(result.PromptFile);
        Assert.False(_disk.PathExists(Root + "/" + ScratchLayout.Root));
    }

    [Fact]
    public void AFileThatCannotBeWrittenIsARefusalNamingTheFile()
    {
        _disk.FailWhen(operation => operation.Name == nameof(InMemoryFileSystem.WriteAllText));

        TaskPromptResult result = Build("warp");

        Assert.False(result.Built);
        Assert.Equal(TaskPromptRefusalKind.Finding, result.RefusalKind);
        Assert.Contains("could not be written", result.Refusal, StringComparison.Ordinal);
        Assert.Contains($"{ScratchLayout.Root}/csharp-dev-medium/{TaskPromptService.PromptFileName}", result.Refusal, StringComparison.Ordinal);
        Assert.Null(result.PromptFile);
    }

    private TaskPromptResult Build(string harness, string? difficulty = null) =>
        new TaskPromptService(
            new UnusedTasks(),
            new FixedHostFacts(),
            _disk,
            _ => null,
            new FakeProcessEnvironment(currentDirectory: Root),
            FixedKwSkillCatalog.Empty)
        .Build(new TaskPromptRequest(Root, Technology: "csharp", Harness: harness, Difficulty: difficulty), KyberWeaveConfigAssembler.FromYaml("ontology:\n  docs-root: docs\n"));

    private sealed class UnusedTasks : IPlanTaskService
    {
        public IReadOnlyList<string> ActivePlans(string repoRoot, KyberWeaveConfig config) => throw new NotSupportedException();

        public IReadOnlyList<string> ReviewPlans(string repoRoot, KyberWeaveConfig config) => throw new NotSupportedException();

        public PlanTaskFileOutcome Run(
            string repoRoot,
            KyberWeaveConfig config,
            string artifactPath,
            PlanTaskFileMode mode,
            IPlanTaskAgentPicker? picker = null) =>
            throw new NotSupportedException();

        public Task<PlanTaskFileOutcome> RunAsync(
            string repoRoot,
            KyberWeaveConfig config,
            string artifactPath,
            PlanTaskFileMode mode,
            IPlanTaskAgentPicker? picker = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FixedHostFacts : IPacketHostFacts
    {
        public string Render(string repoRoot, KyberWeaveConfig config, string? role, string? taskId, IList<string>? diagnostics = null, string? technology = null) =>
            $"gates of {role}";
    }
}
