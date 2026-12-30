using System.Diagnostics;
using KyberWeave.Core.Processes;
using KyberWeave.Tests.Corpus;
using Xunit;
using Xunit.Sdk;

namespace KyberWeave.Integration.Tests;

/// <summary>
///     <c>scripts/git-hooks/Install.targets</c>, imported by a project in a throwaway repository: what it
///     installs has to stop a real <c>git push</c>.
/// </summary>
public sealed class PrePushHookInstallTests
{
    private const string Targets = "scripts/git-hooks/Install.targets";

    /// <summary>
    ///     Deeper than the targets file, so a path the targets take from the importing project instead of
    ///     from themselves finds nothing.
    /// </summary>
    private const string Project = "src/deeper/App/App.proj";

    private static readonly ICorpusSource Corpus = CheckoutCorpusSource.Checkout;

    [Fact]
    public async Task TheInstalledHookRefusesABadlyNamedBranchAndLetsAGoodOneThrough()
    {
        using TempDirectory temp = new();
        string repo = await CreateRepository(temp.Path);

        await Install(repo);
        ProcessResult bad = await Run("git", repo, "push", "origin", "HEAD:refs/heads/claude/stoic-goodall-d8d33d");
        ProcessResult good = await Run("git", repo, "push", "origin", "HEAD:refs/heads/claude/fix/good-name");

        Assert.NotEqual(0, bad.ExitCode);
        Assert.Contains("pre-push: nothing was pushed", bad.StandardError, StringComparison.Ordinal);
        Assert.True(good.ExitCode == 0, good.StandardError);
    }

    [Fact]
    public async Task AnExistingPrePushHookIsLeftAlone()
    {
        using TempDirectory temp = new();
        string repo = await CreateRepository(temp.Path);
        string hook = Path.Combine(repo, ".git", "hooks", "pre-push");
        Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
        await File.WriteAllTextAsync(hook, "#!/bin/sh\nexit 0\n");

        await Install(repo);

        Assert.Equal("#!/bin/sh\nexit 0\n", await File.ReadAllTextAsync(hook));
    }

    /// <summary>A repository holding the hook's files as the checkout has them, one commit and a bare remote.</summary>
    private static async Task<string> CreateRepository(string root)
    {
        // git runs the installed hook, which finds bash on PATH.
        if (OperatingSystem.IsWindows()
            || !(Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(':')
                .Any(folder => File.Exists(Path.Combine(folder, "bash"))))
            throw SkipException.ForSkip("Git hook tests require bash on PATH on a POSIX environment.");

        string repo = Path.Combine(root, "repo");
        string remote = Path.Combine(root, "remote.git");
        Directory.CreateDirectory(Path.Combine(repo, "scripts", "git-hooks"));

        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(repo, Project))!);
        await File.WriteAllTextAsync(
            Path.Combine(repo, Project),
            $"<Project><Import Project=\"../../../{Targets}\" /></Project>\n");

        // Copied, not rewritten, so a shim tracked without its executable bit fails here.
        foreach (string file in new[]
                 {
                     Targets, "scripts/git-hooks/pre-push", "scripts/git-hooks/pre-push.shim",
                     "scripts/check-pr-name.sh"
                 })
            File.Copy(Path.Combine(Corpus.Root, file), Path.Combine(repo, file));

        await Succeed("git", root, "init", "--quiet", "--bare", remote);
        await Succeed("git", repo, "init", "--quiet");
        await Succeed("git", repo, "remote", "add", "origin", remote);
        await Succeed(
            "git", repo, "-c", "user.name=Test", "-c", "user.email=test@example.com", "-c", "commit.gpgsign=false",
            "commit", "--quiet", "--allow-empty", "-m", "initial");

        return repo;
    }

    private static Task Install(string repo)
    {
        return Succeed("dotnet", repo, "msbuild", Project, "-t:InstallRepositoryPrePushHook", "-p:CI=false", "-nologo", "-nodeReuse:false");
    }

    private static async Task Succeed(string program, string directory, params string[] arguments)
    {
        ProcessResult result = await Run(program, directory, arguments);

        Assert.True(result.ExitCode == 0, result.StandardOutput + result.StandardError);
    }

    private static async Task<ProcessResult> Run(string program, string directory, params string[] arguments)
    {
        ProcessStartInfo startInfo = new(program)
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (string argument in arguments)
            startInfo.ArgumentList.Add(argument);

        // A developer's own global core.hooksPath would make the installer stand aside.
        startInfo.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
        startInfo.Environment["GIT_CONFIG_NOSYSTEM"] = "1";

        return await ProcessRunner.RunAsync(startInfo, string.Empty, TimeSpan.FromSeconds(60));
    }
}
