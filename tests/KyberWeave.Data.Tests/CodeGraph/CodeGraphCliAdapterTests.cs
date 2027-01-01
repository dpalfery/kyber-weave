using KyberWeave.Core.Processes;
using KyberWeave.Data.CodeGraph;
using KyberWeave.Domain.Docs;
using KyberWeave.Domain.Processes;
using KyberWeave.Tests.Fakes;
using Xunit;

namespace KyberWeave.Data.Tests.CodeGraph;

/// <summary>
/// Pins the shapes the narrow code lookups depend on: an argv list (never a shell string), the
/// project root as both working directory and <c>--path</c>, and the time and output bounds.
/// </summary>
public sealed class CodeGraphCliAdapterTests
{
    /// <summary>
    /// <c>--path</c> goes before an end-of-options <c>--</c>: after it, CodeGraph reads <c>--path</c> and the root as
    /// extra symbol names and refuses the call ("too many arguments for 'query'").
    /// </summary>
    [Fact]
    public async Task ThePathOptionGoesBeforeTheEndOfOptionsMarker()
    {
        ScriptedProcessRunner runner = new();
        ProcessRunRequest? captured = null;
        runner.Script(CodeGraphCliAdapter.Program, request =>
        {
            captured = request;
            return new ProcessRunResult(0, "[]", TimedOut: false);
        });
        CodeGraphCliAdapter adapter = new(runner);

        _ = await adapter.RunAsync("/repo", ["query", "-j", "-l", "5", "--", "X"]);

        Assert.Equal(["query", "-j", "-l", "5", "--path", "/repo", "--", "X"], captured!.Arguments);
    }

    [Fact]
    public async Task OneQueryRunsCodegraphWithArgvTheProjectRootAndBothBounds()
    {
        ScriptedProcessRunner runner = new();
        ProcessRunRequest? captured = null;
        runner.Script(CodeGraphCliAdapter.Program, request =>
        {
            captured = request;
            return new ProcessRunResult(1, "[]", TimedOut: false) { StandardError = "index is locked" };
        });
        CodeGraphCliAdapter adapter = new(runner);

        CodeGraphCliResult result = await adapter.RunAsync("/repo", ["query", "X", "-j", "-l", "5"]);

        Assert.Equal(["query", "X", "-j", "-l", "5", "--path", "/repo"], captured!.Arguments);
        Assert.Equal("/repo", captured.WorkingDirectory);
        Assert.Equal(CodeGraphCliAdapter.Timeout, captured.Timeout);
        Assert.Equal(CodeGraphCliAdapter.MaxOutputBytes, captured.MaxOutputBytes);
        Assert.Null(captured.StandardInput);
        Assert.Equal(new CodeGraphCliResult(1, "[]", "index is locked", TimedOut: false), result);
    }

    /// <summary>The fake throws a different exception for each, as the real process runner does.</summary>
    [Theory]
    [InlineData(false, "command not found: codegraph")]
    [InlineData(true, "/repo")]
    public async Task AMissingProgramOrProjectRootIsReportedAsTheSameShapeAsAFailedQuery(bool rootIsMissing, string cause)
    {
        ScriptedProcessRunner runner = new();
        runner = rootIsMissing ? runner.WithMissingDirectory("/repo") : runner.WithMissingProgram(CodeGraphCliAdapter.Program);
        CodeGraphCliAdapter adapter = new(runner);

        CodeGraphCliResult result = await adapter.RunAsync("/repo", ["callers", "X", "-j"]);

        Assert.Equal(new CodeGraphCliResult(127, string.Empty, result.StandardError, TimedOut: false), result);
        Assert.Contains(cause, result.StandardError, StringComparison.Ordinal);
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

    [Fact]
    public async Task AnAnswerOverTheOutputLimitIsReportedAsAResult()
    {
        ScriptedProcessRunner runner = new();
        runner.Script(CodeGraphCliAdapter.Program, _ => throw new OutputLimitExceededException("too much"));
        CodeGraphCliAdapter adapter = new(runner);

        CodeGraphCliResult result = await adapter.RunAsync("/repo", ["callers", "X", "-j"]);

        Assert.Equal(new CodeGraphCliResult(-1, string.Empty, "too much", TimedOut: false) { OutputLimitExceeded = true }, result);
    }
}
