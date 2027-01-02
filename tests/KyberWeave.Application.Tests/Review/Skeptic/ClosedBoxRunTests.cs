using System.ComponentModel;
using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Processes;
using KyberWeave.Domain.Host;
using KyberWeave.Domain.Processes;
using KyberWeave.Domain.Review.Skeptic;
using KyberWeave.Tests;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Skeptic;

/// <summary>A script gets a copy and nothing else, and only one that ends normally decides anything.</summary>
public sealed class ClosedBoxRunTests : IDisposable
{
    private readonly InMemoryReviewServices _services = new(system: OperatingSystemKind.Linux);

    public ClosedBoxRunTests()
    {
        _services.Write("src/a.txt", "the code");
        _services.Processes.WithProgramOnPath("python3", "/usr/bin/python3");
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task OnLinuxOnlyNamedPartsOfTheSystemCanBeRead()
    {
        Script(_ => "SHOWN: it");

        _ = await RunAsync(["src/a.txt"], "F001.py");

        string[] arguments = [.. Assert.Single(_services.Processes.Calls).Arguments];
        string[] shown = [.. arguments.Zip(arguments.Skip(1)).Where(pair => pair.First.Contains("bind", StringComparison.Ordinal)).Select(pair => pair.Second)];
        Assert.Contains("/usr", shown);
        Assert.DoesNotContain("/", shown);
        Assert.DoesNotContain("/etc", shown);
        Assert.DoesNotContain("/home", shown);
        Assert.Equal(["--symlink", "/dev/null", "/etc/passwd"], arguments.SkipWhile(argument => argument != "--symlink").Take(3));
        Assert.Contains("--unshare-net", arguments);
        Assert.Contains("--unshare-pid", arguments);
        Assert.Contains("--die-with-parent", arguments);
    }

    /// <summary>Linux ends the box with the thread that started it, so that thread may not end, or go back to the pool, before the script does.</summary>
    [Fact]
    public async Task TheThreadThatStartsAScriptStaysUntilItIsDone()
    {
        TaskCompletionSource<Thread> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<ProcessRunResult> ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        HeldRunner runner = new(_services.Processes, started, ended);
        ClosedBox box = new(_services.Files, runner, _services.Environment);

        Task<IReadOnlyList<ScriptRun>> run = box.RunAsync(_services.Root, ["src/a.txt"], [("F001.py", "code")], [], TestContext.Current.CancellationToken);
        bool isPooled;
        bool hasEnded;
        try
        {
            Thread starter = await started.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            isPooled = starter.IsThreadPoolThread;
            hasEnded = starter.Join(TimeSpan.FromMilliseconds(200));
        }
        finally
        {
            // Lets the starter thread go, whatever happened above.
            ended.SetResult(new ProcessRunResult(0, "SHOWN: it", TimedOut: false));
        }

        Assert.Equal("SHOWN: it", Assert.Single(await run).Output);
        Assert.False(isPooled);
        Assert.False(hasEnded);
    }

    [Fact]
    public async Task AScriptCannotMakeTheNextOneBeWrittenSomewhereElse()
    {
        string outside = Path.Combine(_services.Root, "src", "a.txt");
        Script(request =>
        {
            string next = Path.Combine(request.WorkingDirectory!, "F002.py");
            if (request.Arguments[^1] == "F001.py")
            {
                _services.Files.DeleteFile(next);
                _services.Files.CreateFileLink(next, outside);
            }

            return "SHOWN: it";
        });

        Assert.Equal(2, (await RunAsync(["src/a.txt"], "F001.py", "F002.py")).Count);

        Assert.Equal("the code", _services.Files.ReadAllText(outside));
    }

    [Fact]
    public async Task AFileThatALinkLeadsToIsNotCopied()
    {
        string secrets = Path.Combine(_services.Files.Root, "secrets");
        _services.Files.CreateDirectory(secrets);
        _services.Files.WriteAllText(Path.Combine(secrets, "key.txt"), "secret");
        _services.Files.CreateDirectoryLink(Path.Combine(_services.Root, "linked"), secrets);
        _services.Files.CreateFileLink(Path.Combine(_services.Root, "link.txt"), Path.Combine(secrets, "key.txt"));
        string[] copied = [];
        Script(request =>
        {
            string copy = Path.Combine(Path.GetDirectoryName(request.WorkingDirectory!)!, "copy");
            copied = [.. _services.Files.EnumerateFiles(copy, "*", recursive: true).Select(path => Path.GetRelativePath(copy, path).Replace('\\', '/'))];
            return "SHOWN: it";
        });

        _ = await RunAsync(["src/a.txt", "linked/key.txt", "link.txt"], "F001.py");

        Assert.Equal(["src/a.txt"], copied);
    }

    [Theory]
    [InlineData("../secrets/key.txt")]
    [InlineData("src/../../key.txt")]
    public async Task APathThatLeavesTheRepositoryIsRefused(string path) =>
        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync([path], "F001.py"));

    [Fact]
    public async Task AScriptThatEndsWithAnErrorDecidesNothing()
    {
        _services.Processes.Script("bwrap", new ProcessRunResult(1, "SHOWN: it\nTraceback", false));

        ScriptRun run = Assert.Single(await RunAsync(["src/a.txt"], "F001.py"));

        Assert.False(run.HasRun);
        Assert.StartsWith("it ended with exit code 1: SHOWN: it", run.Output, StringComparison.Ordinal);
    }

    /// <summary>What a script showed stays shown, whatever happens to the one after it.</summary>
    [Fact]
    public async Task AScriptThatCannotStartCostsNoEarlierResult()
    {
        Exception[] failures = [new FileNotFoundException("gone"), new DirectoryNotFoundException("gone"), new Win32Exception(13, "gone")];
        Exception failure = failures[0];
        Script(request => request.Arguments[^1] == "F002.py" ? throw failure : "SHOWN: it");

        foreach (Exception one in failures)
        {
            failure = one;

            IReadOnlyList<ScriptRun> runs = await RunAsync(["src/a.txt"], "F001.py", "F002.py", "F003.py");

            Assert.Equal([("F001.py", true), ("F002.py", false), ("F003.py", false)], runs.Select(run => (run.Script, run.HasRun)));
            Assert.Equal("SHOWN: it", runs[0].Output);
            Assert.EndsWith("(gone)", runs[1].Output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AScriptThatPrintsTooMuchDoesNotEndTheReview()
    {
        _services.Processes.Throws("bwrap", new OutputLimitExceededException("too much"));

        ScriptRun run = Assert.Single(await RunAsync(["src/a.txt"], "F001.py"));

        Assert.Equal(("it printed more than 256 KB and was stopped", false), (run.Output, run.HasRun));
        Assert.Equal(256 * 1024, Assert.Single(_services.Processes.Calls).MaxOutputBytes);
    }

    private void Script(Func<ProcessRunRequest, string> run) => _services.Processes.Script("bwrap", request => new ProcessRunResult(0, run(request), false));

    private Task<IReadOnlyList<ScriptRun>> RunAsync(string[] files, params string[] scripts) => _services.Get<ClosedBox>().RunAsync(
        _services.Root, files, [.. scripts.Select(name => (name, "code"))], [], TestContext.Current.CancellationToken);

    /// <summary>A program that ends when the test says so.</summary>
    private sealed class HeldRunner(IProcessRunner path, TaskCompletionSource<Thread> started, TaskCompletionSource<ProcessRunResult> ended) : IProcessRunner
    {
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken = default)
        {
            started.SetResult(Thread.CurrentThread);
            return ended.Task;
        }

        public bool IsAlive(int processId) => path.IsAlive(processId);

        public string? FindOnPath(string program) => path.FindOnPath(program);
    }
}
