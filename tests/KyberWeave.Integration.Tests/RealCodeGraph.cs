using KyberWeave.Domain.Processes;
using Xunit;

namespace KyberWeave.Integration.Tests;

/// <summary>Runs the real <c>codegraph</c> command line for the tests that prove its output and its index.</summary>
internal static class RealCodeGraph
{
    private const string RequiredVariable = "KW_REQUIRE_CODEGRAPH";

    /// <summary>
    /// Skips when the CLI is absent, unless the run requires it: then a missing CLI is a failure, so
    /// CI cannot report a green test that ran no real command.
    /// </summary>
    /// <param name="workingDirectory">A folder to run the version check in.</param>
    internal static async Task RequireAsync(string workingDirectory)
    {
        bool runs;
        try
        {
            ProcessRunResult result = await DocsPorts.Process.RunAsync(
                new ProcessRunRequest
                {
                    Program = "codegraph",
                    Arguments = ["--version"],
                    WorkingDirectory = workingDirectory,
                    Timeout = TimeSpan.FromSeconds(30)
                });
            runs = result.ExitCode == 0;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            runs = false;
        }

        if (runs) return;

        if (string.Equals(
                Environment.GetEnvironmentVariable(RequiredVariable), "1", StringComparison.Ordinal))
        {
            Assert.Fail(
                $"The codegraph CLI is not on PATH, but {RequiredVariable}=1 requires this test to run " +
                "the real command line. Install it with: npm install --global @colbymchenry/codegraph@1.6.7");
        }

        Assert.Skip("The codegraph CLI is not on PATH, so the real command line cannot be exercised.");
    }

    /// <summary>Runs one program and fails the test when it does not succeed.</summary>
    /// <param name="workingDirectory">The folder to run it in.</param>
    /// <param name="program">The program.</param>
    /// <param name="arguments">Its arguments.</param>
    internal static async Task RunAsync(string workingDirectory, string program, params string[] arguments)
    {
        ProcessRunResult result = await DocsPorts.Process.RunAsync(
            new ProcessRunRequest
            {
                Program = program,
                Arguments = arguments,
                WorkingDirectory = workingDirectory,
                Timeout = TimeSpan.FromSeconds(120)
            });
        Assert.True(
            result.ExitCode == 0,
            $"{program} {string.Join(' ', arguments)} exited with code {result.ExitCode}: " +
            $"{result.StandardError}{result.StandardOutput}");
    }
}
