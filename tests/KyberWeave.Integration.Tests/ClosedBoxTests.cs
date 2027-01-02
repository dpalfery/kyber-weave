using System.ComponentModel;
using System.Net.Sockets;
using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Data.Hooks;
using KyberWeave.Data.Host;
using KyberWeave.Domain.Processes;
using KyberWeave.Domain.Review.Skeptic;
using Xunit;

namespace KyberWeave.Integration.Tests;

/// <summary>The system's own sandbox keeps a script that a model wrote away from the network, the home folder and every file but its own.</summary>
/// <remarks>
/// The package folder is the one part of the home folder that a script may read: building needs it. On Linux its name shows.
/// Without a sandbox these tests skip, unless <c>KW_REQUIRE_SANDBOX</c> is 1: CI sets it, so that it cannot report a green run that tried nothing.
/// </remarks>
public sealed class ClosedBoxTests : IDisposable
{
    private const string RequiredVariable = "KW_REQUIRE_SANDBOX";

    private readonly string _root = Directory.CreateTempSubdirectory("kw-closed-box-").FullName;
    private readonly ProcessEnvironment _environment = new();

    // macOS takes at most 104 characters for the path of a socket, and the folder for temporary files can be longer than that.
    private string SocketPath => $"/tmp/{Path.GetFileName(_root)}";

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
        File.Delete(SocketPath);
    }

    [Theory]
    [InlineData("open('../copy/src/a.txt').read()", "SHOWN: the code")]
    [InlineData("open('../copy/src/a.txt', 'w').write('changed') and open('../copy/src/a.txt').read()", "SHOWN: changed")]
    [InlineData("[name for name in __import__('os').listdir('HOME') if name != '.nuget']", "NOT SHOWN: PermissionError|NOT SHOWN: FileNotFoundError|SHOWN: []")]
    [InlineData("[name for name in __import__('os').listdir('HOME/.nuget') if name != 'packages']", "NOT SHOWN: PermissionError|NOT SHOWN: FileNotFoundError|SHOWN: []")]
    [InlineData("open('ROOT/src/a.txt', 'w').write('x')", "NOT SHOWN: PermissionError|NOT SHOWN: FileNotFoundError")]
    [InlineData("open('ROOT/src/a.txt').read()", "NOT SHOWN: PermissionError|NOT SHOWN: FileNotFoundError")]
    [InlineData("__import__('socket').socket(__import__('socket').AF_UNIX).connect('SOCKET')", "NOT SHOWN: PermissionError|NOT SHOWN: FileNotFoundError")]
    [InlineData("__import__('socket').create_connection(('1.1.1.1', 53), 3)", "NOT SHOWN: PermissionError|NOT SHOWN: OSError")]
    [InlineData("[name for name in __import__('os').environ if 'KEY' in name or 'TOKEN' in name]", "SHOWN: []")]
    public async Task AScriptReachesOnlyItsOwnCopy(string expression, string expected)
    {
        ClosedBox box = await BoxAsync();
        Directory.CreateDirectory(Path.Combine(_root, "src"));
        await File.WriteAllTextAsync(Path.Combine(_root, "src", "a.txt"), "the code", TestContext.Current.CancellationToken);
        using Socket listener = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(SocketPath));
        listener.Listen();
        string code = expression
            .Replace("HOME", _environment.HomeDirectory, StringComparison.Ordinal)
            .Replace("ROOT", _root, StringComparison.Ordinal)
            .Replace("SOCKET", SocketPath, StringComparison.Ordinal);

        IReadOnlyList<ScriptRun> runs = await box.RunAsync(
            _root,
            ["src/a.txt"],
            [("F001.py", $"try:\n    print('SHOWN:', {code})\nexcept Exception as problem:\n    print('NOT SHOWN:', type(problem).__name__, problem)\n")],
            [],
            TestContext.Current.CancellationToken);

        ScriptRun run = Assert.Single(runs);
        Assert.True(run.HasRun, run.Output);
        Assert.True(expected.Split('|').Any(start => run.Output.StartsWith(start, StringComparison.Ordinal)), $"Expected {expected}, got: {run.Output}");
        Assert.Equal("the code", await File.ReadAllTextAsync(Path.Combine(_root, "src", "a.txt"), TestContext.Current.CancellationToken));
    }

    /// <summary>The parts of the system that a script may read are enough to build a project of the copy and to call it.</summary>
    [Fact]
    public async Task ADotnetScriptBuildsAndCallsTheCode()
    {
        ClosedBox box = await BoxAsync();
        Directory.CreateDirectory(Path.Combine(_root, "src"));
        string framework = $"net{Environment.Version.Major}.0";
        await File.WriteAllTextAsync(
            Path.Combine(_root, "src", "Lib.csproj"),
            $"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>{framework}</TargetFramework></PropertyGroup></Project>""",
            TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(_root, "src", "Sum.cs"), "namespace Lib; public static class Sum { public static int Of(int a, int b) => a + b; }", TestContext.Current.CancellationToken);

        IReadOnlyList<ScriptRun> runs = await box.RunAsync(
            _root,
            ["src/Lib.csproj", "src/Sum.cs"],
            [("F001.cs", "#:project ../copy/src/Lib.csproj\nSystem.Console.WriteLine($\"SHOWN: {Lib.Sum.Of(2, 3)}\");\n")],
            [],
            TestContext.Current.CancellationToken);

        ScriptRun run = Assert.Single(runs);
        Assert.Equal(("SHOWN: 5", true), (run.Output, run.HasRun));
    }

    /// <summary>A model can write a script that never ends, so stopping the review must stop it too.</summary>
    [Fact]
    public async Task ACancelledScriptDoesNotGoOn()
    {
        ClosedBox box = await BoxAsync();
        string name = $"{Path.GetFileName(_root)}.py";
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        Task run = box.RunAsync(_root, [], [(name, "import time\nwhile True: time.sleep(0.1)\n")], [], stop.Token);
        bool hasStarted;
        try
        {
            hasStarted = await BecomesAsync(isRunning: true);
        }
        finally
        {
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        }

        Assert.True(hasStarted, "The script never started.");
        Assert.True(await BecomesAsync(isRunning: false), "The script still runs.");

        async Task<bool> BecomesAsync(bool isRunning)
        {
            for (int attempt = 0; attempt < 100; attempt++)
            {
                try
                {
                    ProcessRunResult all = await new KernelProcessRunner().RunAsync(
                        new ProcessRunRequest { Program = "ps", Arguments = ["-axww", "-o", "args"] }, TestContext.Current.CancellationToken);
                    if (all.ExitCode == 0 && all.Output.Contains(name, StringComparison.Ordinal) == isRunning)
                        return true;
                }
                // slopwatch-ignore: SW003 a loaded machine can fail to start one program, and the next poll tries again; a missing ps is another exception
                catch (Win32Exception)
                {
                }

                // slopwatch-ignore: SW004 short poll of the system's process list, which has no event for a program that starts or ends
                await Task.Delay(100, TestContext.Current.CancellationToken);
            }

            return false;
        }
    }

    private async Task<ClosedBox> BoxAsync()
    {
        ClosedBox box = new(new PhysicalFileSystem(), new KernelProcessRunner(), _environment);
        string? problem = await box.FindProblemAsync(TestContext.Current.CancellationToken);
        if (problem is not null && Environment.GetEnvironmentVariable(RequiredVariable) == "1")
            Assert.Fail($"{RequiredVariable}=1 requires a real sandbox here, and there is none: {problem}");
        Assert.SkipWhen(problem is not null, $"No sandbox here: {problem}");
        return box;
    }
}
