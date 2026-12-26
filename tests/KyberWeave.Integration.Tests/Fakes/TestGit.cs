using System.Diagnostics;
using KyberWeave.Core.Processes;
using Xunit;

namespace KyberWeave.Tests.Fakes;

/// <summary>Runs real git for the tests that arrange or inspect a repository, with argv and never a shell.</summary>
internal static class TestGit
{
    /// <summary>Runs git and asserts it succeeded.</summary>
    /// <param name="directory">The directory git runs in.</param>
    /// <param name="arguments">Git's arguments.</param>
    /// <returns>Git's standard output, untrimmed.</returns>
    internal static async Task<string> RunAsync(string directory, params string[] arguments) =>
        Succeeded(await TryRunAsync(directory, arguments), arguments);

    /// <summary>
    /// Runs git with neither the machine's nor the user's configuration, and asserts it succeeded, so a developer's
    /// hooks, templates or signing cannot change the repository a test arranges.
    /// </summary>
    /// <param name="directory">The directory git runs in.</param>
    /// <param name="arguments">Git's arguments.</param>
    /// <returns>Git's standard output, untrimmed.</returns>
    internal static async Task<string> RunWithoutUserConfigAsync(string directory, params string[] arguments) =>
        Succeeded(
            await StartAsync(
                directory,
                arguments,
                environment =>
                {
                    environment["GIT_CONFIG_NOSYSTEM"] = "1";
                    environment["GIT_CONFIG_GLOBAL"] = Path.Combine(directory, ".no-global-gitconfig");
                }),
            arguments);

    /// <summary>Runs git for a caller that reads the exit code itself.</summary>
    /// <param name="directory">The directory git runs in.</param>
    /// <param name="arguments">Git's arguments.</param>
    /// <returns>What git answered.</returns>
    internal static Task<ProcessResult> TryRunAsync(string directory, params string[] arguments) =>
        StartAsync(directory, arguments, configure: null);

    /// <summary>Stages everything and commits it under a fixed, unsigned identity.</summary>
    /// <param name="directory">The repository.</param>
    /// <param name="message">The commit message.</param>
    /// <returns>A task that completes once the commit exists.</returns>
    internal static async Task CommitAllAsync(string directory, string message)
    {
        await RunAsync(directory, "add", "-A");
        await RunAsync(
            directory,
            "-c", "user.name=cycle", "-c", "user.email=cycle@example.invalid", "-c", "commit.gpgsign=false",
            "commit", "--quiet", "-m", message);
    }

    private static async Task<ProcessResult> StartAsync(
        string directory,
        string[] arguments,
        Action<IDictionary<string, string?>>? configure)
    {
        ProcessStartInfo startInfo = new("git")
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        configure?.Invoke(startInfo.Environment);
        foreach (string argument in arguments)
            startInfo.ArgumentList.Add(argument);

        return await ProcessRunner.RunAsync(startInfo, string.Empty, TimeSpan.FromSeconds(60));
    }

    private static string Succeeded(ProcessResult result, string[] arguments)
    {
        Assert.True(
            result.ExitCode == 0,
            $"git {string.Join(' ', arguments)} exited with {result.ExitCode}: {result.StandardError}{result.StandardOutput}");
        return result.StandardOutput;
    }
}
