using System.Diagnostics;
using KyberDash.Core.Processes;
using Xunit;

namespace KyberDash.Data.Tests;

/// <summary>Child-process lifetime handling in <see cref="ProcessRunner"/>.</summary>
public sealed class ProcessRunnerTests : IDisposable
{
    private readonly TempDirectory directory = new();

    /// <inheritdoc />
    public void Dispose()
    {
        directory.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task RunAsync_ReturnsTheExitCodeAndOutputOfAFinishedChild()
    {
        ProcessStartInfo startInfo = new("/bin/sh")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("printf ok");

        ProcessResult result = await ProcessRunner.RunAsync(startInfo, standardInput: string.Empty);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("ok", result.StandardOutput);
    }

    [Fact]
    public async Task RunAsync_KillsAStillRunningChildWhoseOutputCompleted()
    {
        string pidFile = directory.Combine("child.pid");
        ProcessStartInfo startInfo = new("/bin/sh")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add($"exec >&- 2>&-; printf '%s' \"$$\" > '{pidFile}'; sleep 30");

        await Assert.ThrowsAsync<TimeoutException>(() => ProcessRunner.RunAsync(startInfo, standardInput: string.Empty));

        int pid = int.Parse(await File.ReadAllTextAsync(pidFile), System.Globalization.CultureInfo.InvariantCulture);
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(pid));
    }

    [Fact]
    public async Task RunInteractiveAsync_ReturnsTheExitCodeOfAFinishedChild()
    {
        using StringWriter output = new();
        using StringWriter standardError = new();
        ProcessStartInfo startInfo = new("/bin/sh")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("printf hi");

        int exitCode = await ProcessRunner.RunInteractiveAsync(startInfo, output, standardError, forwardStandardInput: false);

        Assert.Equal(0, exitCode);
        Assert.Equal("hi", output.ToString());
    }
}
