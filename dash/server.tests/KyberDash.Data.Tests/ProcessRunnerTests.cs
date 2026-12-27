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
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("This test uses /bin/sh, which Windows does not provide.");
            return;
        }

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
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("This test uses /bin/sh, which Windows does not provide.");
            return;
        }

        string pidFile = directory.Combine("child.pid");
        ProcessStartInfo startInfo = new("/bin/sh")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            // Write the pid file by relative name in this directory, so no
            // filesystem path (which could contain a quote) is interpolated
            // into the shell command.
            WorkingDirectory = directory.Path,
        };
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("exec >&- 2>&-; printf '%s' \"$$\" > child.pid; sleep 30");

        // The child lingers after its output completes, so RunAsync kills it
        // after the grace period; once it has exited, its result is returned
        // instead of throwing, and the killed pid must be gone.
        ProcessResult result = await ProcessRunner.RunAsync(startInfo, standardInput: string.Empty);

        Assert.Equal(string.Empty, result.StandardOutput);
        int pid = int.Parse(await File.ReadAllTextAsync(pidFile), System.Globalization.CultureInfo.InvariantCulture);
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(pid));
    }

    [Fact]
    public async Task RunInteractiveAsync_ReturnsTheExitCodeOfAFinishedChild()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("This test uses /bin/sh, which Windows does not provide.");
            return;
        }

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
