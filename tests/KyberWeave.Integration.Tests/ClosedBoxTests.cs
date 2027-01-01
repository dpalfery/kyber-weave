using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Data.Hooks;
using KyberWeave.Data.Host;
using KyberWeave.Domain.Review.Skeptic;
using Xunit;

namespace KyberWeave.Integration.Tests;

/// <summary>The system's own sandbox keeps a script that a model wrote away from the network, the home folder and every file but its own.</summary>
public sealed class ClosedBoxTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("kw-closed-box-").FullName;
    private readonly ProcessEnvironment _environment = new();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("open('../copy/src/a.txt').read()", "SHOWN: the code")]
    [InlineData("open('../copy/src/a.txt', 'w').write('changed') and open('../copy/src/a.txt').read()", "SHOWN: changed")]
    [InlineData("__import__('os').listdir('HOME')", "NOT SHOWN: PermissionError|NOT SHOWN: FileNotFoundError|SHOWN: []")]
    [InlineData("open('ROOT/src/a.txt', 'w').write('x')", "NOT SHOWN: PermissionError|NOT SHOWN: OSError")]
    [InlineData("__import__('socket').create_connection(('1.1.1.1', 53), 3)", "NOT SHOWN: PermissionError|NOT SHOWN: OSError")]
    [InlineData("[name for name in __import__('os').environ if 'KEY' in name or 'TOKEN' in name]", "SHOWN: []")]
    public async Task AScriptReachesOnlyItsOwnCopy(string expression, string expected)
    {
        ClosedBox box = new(new PhysicalFileSystem(), new KernelProcessRunner(), _environment);
        string? problem = await box.FindProblemAsync(TestContext.Current.CancellationToken);
        Assert.SkipWhen(problem is not null, $"No sandbox here: {problem}");
        Directory.CreateDirectory(Path.Combine(_root, "src"));
        await File.WriteAllTextAsync(Path.Combine(_root, "src", "a.txt"), "the code", TestContext.Current.CancellationToken);
        string code = expression.Replace("HOME", _environment.HomeDirectory, StringComparison.Ordinal).Replace("ROOT", _root, StringComparison.Ordinal);

        IReadOnlyList<ScriptRun> runs = await box.RunAsync(
            _root,
            ["src/a.txt"],
            [("F001.py", $"try:\n    print('SHOWN:', {code})\nexcept Exception as problem:\n    print('NOT SHOWN:', type(problem).__name__, problem)\n")],
            TestContext.Current.CancellationToken);

        ScriptRun run = Assert.Single(runs);
        Assert.True(run.HasRun, run.Output);
        Assert.Contains(expected.Split('|'), start => run.Output.StartsWith(start, StringComparison.Ordinal));
        Assert.Equal("the code", await File.ReadAllTextAsync(Path.Combine(_root, "src", "a.txt"), TestContext.Current.CancellationToken));
    }
}
