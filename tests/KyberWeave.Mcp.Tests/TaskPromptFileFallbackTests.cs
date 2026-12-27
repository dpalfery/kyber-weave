using KyberWeave.Contracts.Services;
using KyberWeave.Core;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Docs.Validation;
using KyberWeave.Tests;
using KyberWeave.Tests.Corpus;
using Xunit;

namespace KyberWeave.Mcp.Tests;

/// <summary>
/// Where a harness's dispatch hook cannot rewrite the call, the prompt is written to one untracked file under the
/// run's scratch folder and the dispatch names it. A harness whose hook does rewrite the call writes no file: the
/// prompt travels inside the dispatch instead.
/// </summary>
/// <remarks>
/// The file is the whole delivery on a fallback harness, so it holds exactly the text the service built, one file
/// per task, under the folder the repository already ignores.
/// </remarks>
public sealed class TaskPromptFileFallbackTests : IAsyncLifetime
{
    private static readonly ICorpusSource Corpus = CheckoutCorpusSource.Checkout;

    private DocFixture _fixture = null!;

    public async ValueTask InitializeAsync() => _fixture = await DocsTaskPromptFixture.ReadyAsync();

    public ValueTask DisposeAsync()
    {
        _fixture.Dispose();
        return ValueTask.CompletedTask;
    }

    private KyberWeaveConfig Config => DocsTaskPromptFixture.Config(_fixture);

    private TaskPromptResult Build(string? harness) => DocsTaskPromptFixture.Service(_fixture).Build(
        new TaskPromptRequest(_fixture.Root, TaskId: "T1", Harness: harness),
        Config);

    [Fact]
    public async Task AFallbackHarnessWritesThePromptItBuiltToTheRunsScratchFolder()
    {
        TaskPromptResult result = Build("warp");

        Assert.True(result.Built, result.Refusal);
        Assert.Equal(".agent_scratchpad/t1/prompt.md", result.PromptFile);
        string written = _fixture.ReadText(Path.Combine(ScratchLayout.Root, "t1", "prompt.md"));
        Assert.Equal(result.Prompt, written);
        Assert.StartsWith("<task>", written, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("claude")]
    [InlineData("copilot-cli")]
    [InlineData("codex")]
    [InlineData("cursor")]
    [InlineData("opencode")]
    public async Task ARewriteHarnessWritesNoFile(string harness)
    {
        TaskPromptResult result = Build(harness);

        Assert.True(result.Built, result.Refusal);
        Assert.Null(result.PromptFile);
        Assert.False(_fixture.Exists(Path.Combine(ScratchLayout.Root, "t1", "prompt.md")), $"'{harness}' rewrites the dispatch, so it must not get a prompt file.");
    }

    /// <summary>
    /// A dispatch that names only a technology has no task folder, so its fallback file is keyed by the technology.
    /// Without it the dispatch would claim the hook inserts a prompt that no harness rewrites.
    /// </summary>
    [Fact]
    public async Task ATechnologyOnlyDispatchOnAFallbackHarnessWritesItsPromptFile()
    {
        TaskPromptResult result = await DocsTaskPromptFixture.Service(_fixture).BuildAsync(
            new TaskPromptRequest(_fixture.Root, TaskId: null, Technology: "csharp", Harness: "warp"),
            Config);

        Assert.True(result.Built, result.Refusal);
        string expected = $"{ScratchLayout.Root}/csharp-dev-medium/{TaskPromptService.PromptFileName}";
        Assert.Equal(expected, result.PromptFile);
        Assert.Equal(result.Prompt, _fixture.ReadText(expected));
    }

    [Fact]
    public async Task TheToolNamesTheFileForATechnologyOnlyDispatchOnAFallbackHarness()
    {
        string reply = await DocsTaskPromptFixture.Tools(_fixture)
            .BuildTaskPromptForClientAsync("warp", taskId: null, technology: "csharp");

        Assert.Contains(
            $"prompt file: {ScratchLayout.Root}/csharp-dev-medium/{TaskPromptService.PromptFileName}",
            reply,
            StringComparison.Ordinal);
        Assert.Contains("read it first", reply, StringComparison.Ordinal);
        Assert.Contains("The file holds no task: write your own <task> part", reply, StringComparison.Ordinal);
        Assert.DoesNotContain("docs packet", reply, StringComparison.Ordinal);
        Assert.DoesNotContain("the dispatch hook inserts it", reply, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACallerThatNamesNoHarnessWritesNoFile()
    {
        // docs packet and the dispatch hook build the same prompt and have no file to name.
        TaskPromptResult result = Build(harness: null);

        Assert.True(result.Built, result.Refusal);
        Assert.Null(result.PromptFile);
        Assert.False(_fixture.Exists(Path.Combine(ScratchLayout.Root, "t1", "prompt.md")));
    }

    [Fact]
    public async Task TheToolGivesThePathOnAFallbackHarnessAndHoldsNoPromptText()
    {
        string reply = await DocsTaskPromptFixture.Tools(_fixture).BuildTaskPromptForClientAsync("warp", taskId: "T1");

        Assert.Contains("prompt file: .agent_scratchpad/t1/prompt.md", reply, StringComparison.Ordinal);
        Assert.Contains("read it first", reply, StringComparison.Ordinal);
        Assert.DoesNotContain("<task>", reply, StringComparison.Ordinal);
        Assert.DoesNotContain("SHARED-RULES-MARKER", reply, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheToolGivesNoPathOnARewriteHarness()
    {
        string reply = await DocsTaskPromptFixture.Tools(_fixture).BuildTaskPromptForClientAsync("copilot-cli", taskId: "T1");

        Assert.Contains("prompt file: none", reply, StringComparison.Ordinal);
        Assert.Contains("harness: copilot-cli (from MCP client 'copilot-cli')", reply, StringComparison.Ordinal);
        Assert.DoesNotContain("read it first", reply, StringComparison.Ordinal);
        Assert.False(_fixture.Exists(Path.Combine(ScratchLayout.Root, "t1", "prompt.md")));
    }

    [Fact]
    public async Task AFileThatCannotBeWrittenIsARefusalNotAPromptTheConductorDispatches()
    {
        // A file where the task folder must be created makes the write fail on every platform.
        _fixture.Write(ScratchLayout.Root, "not a folder");

        TaskPromptResult result = Build("warp");

        Assert.False(result.Built);
        Assert.Null(result.PromptFile);
        Assert.Contains(".agent_scratchpad", result.Refusal!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheFileIsWrittenUnderTheFolderTheRepositoryIgnores()
    {
        TaskPromptResult result = Build("warp");

        Assert.True(result.Built, result.Refusal);
        Assert.StartsWith($"{ScratchLayout.Root}/", result.PromptFile!, StringComparison.Ordinal);

        string gitignore = Corpus.ReadText(".gitignore");
        Assert.Contains($"{ScratchLayout.Root}/", gitignore, StringComparison.Ordinal);
    }
}
