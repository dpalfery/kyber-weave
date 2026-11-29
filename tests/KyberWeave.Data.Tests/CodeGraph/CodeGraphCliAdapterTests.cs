using KyberWeave.Contracts.Docs;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Data.CodeGraph;
using KyberWeave.Tests.Fakes;
using Xunit;

namespace KyberWeave.Data.Tests.CodeGraph;

/// <summary>
/// Pins the shapes the narrow code lookups depend on: an argv list (never a shell string), the
/// project root as both working directory and <c>--path</c>, and the time and output bounds.
/// </summary>
public sealed class CodeGraphCliAdapterTests
{
    [Fact]
    public async Task OneQueryRunsCodegraphWithArgvTheProjectRootAndBothBounds()
    {
        ScriptedProcessRunner runner = new();
        ProcessRunRequest? captured = null;
        runner.Script(CodeGraphCliAdapter.Program, request =>
        {
            captured = request;
            return new ProcessRunResult(0, "[]", TimedOut: false);
        });
        CodeGraphCliAdapter adapter = new(runner);

        CodeGraphCliResult result = await adapter.RunAsync("/repo", ["query", "X", "-j", "-l", "5"]);

        Assert.Equal(["query", "X", "-j", "-l", "5", "--path", "/repo"], captured!.Arguments);
        Assert.Equal("/repo", captured.WorkingDirectory);
        Assert.Equal(CodeGraphCliAdapter.Timeout, captured.Timeout);
        Assert.Equal(CodeGraphCliAdapter.MaxOutputBytes, captured.MaxOutputBytes);
        Assert.Null(captured.StandardInput);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("[]", result.StandardOutput);
    }

    [Fact]
    public async Task AMissingProgramIsReportedAsTheSameShapeAsAFailedQuery()
    {
        ScriptedProcessRunner runner = new();
        runner.WithMissingProgram(CodeGraphCliAdapter.Program);
        CodeGraphCliAdapter adapter = new(runner);

        CodeGraphCliResult result = await adapter.RunAsync("/repo", ["callers", "X", "-j"]);

        Assert.Equal(127, result.ExitCode);
        Assert.Contains("command not found: codegraph", result.StandardError, StringComparison.Ordinal);
        Assert.False(result.TimedOut);
    }

    [Fact]
    public async Task ATimeoutKeepsItsFlagSoTheServiceCanNameTheCause()
    {
        ScriptedProcessRunner runner = new();
        runner.ScriptTimeout(CodeGraphCliAdapter.Program);
        CodeGraphCliAdapter adapter = new(runner);

        CodeGraphCliResult result = await adapter.RunAsync("/repo", ["node", "X"]);

        Assert.True(result.TimedOut);
    }
}
