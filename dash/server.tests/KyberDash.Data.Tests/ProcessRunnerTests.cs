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

    [Fact]
    public async Task RunInteractiveAsync_CancellationDoesNotHangWhenChildResistsTermination()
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
            CreateNoWindow = true,
            WorkingDirectory = directory.Path,
        };
        startInfo.ArgumentList.Add("-c");
        // Resist polite termination and record the pid before sleeping, so the
        // kill must escalate and the still-running child is identifiable.
        startInfo.ArgumentList.Add("trap '' TERM INT; printf '%s' \"$$\" > child.pid; sleep 30");

        using CancellationTokenSource cancellation = new();
        Task<int> run = ProcessRunner.RunInteractiveAsync(startInfo, TextWriter.Null, TextWriter.Null, forwardStandardInput: false, cancellation.Token);

        string? pidText = null;
        for (int attempt = 0; attempt < 100 && pidText is null; attempt++)
        {
            if (File.Exists(pidFile))
            {
                string text = await File.ReadAllTextAsync(pidFile);
                if (!string.IsNullOrWhiteSpace(text))
                    pidText = text;
            }

            if (pidText is null)
                // slopwatch-ignore: SW004 50 ms poll waits for the child process to write its pid file within the bounded loop
                await Task.Delay(50);
        }

        int pid = pidText is null
            ? -1
            : int.Parse(pidText, System.Globalization.CultureInfo.InvariantCulture);
        await cancellation.CancelAsync();

        // The exit wait must race cancellation and enter bounded kill/reap
        // cleanup instead of hanging on CancellationToken.None: a refused or
        // escalated kill either reaps the child and returns 0 or times out.
        // slopwatch-ignore: SW004 15 second WhenAny guard bounds the cancellation wait so a hung run fails instead of hanging the suite
        Task finished = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(15)));
        bool finishedInTime = finished == run;
        Assert.True(finishedInTime, "RunInteractiveAsync did not finish within 15 seconds of cancellation.");
        int exitCode = await run;

        Assert.NotNull(pidText);
        Assert.Equal(0, exitCode);
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(pid));
    }

    [Fact]
    public async Task KillAndReapAsync_RefusedKillEscalatesAndReportsStillRunning()
    {
        int killCount = 0;
        int waitCount = 0;
        // A fake child whose kill is refused: it never exits, so each grace
        // wait expires on its own token, like a real refused Kill(true).
        bool stillRunning = await ProcessRunner.KillAndReapAsync(
            hasExited: () => false,
            killTree: () => killCount++,
            waitForExitAsync: token =>
            {
                waitCount++;
                TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
                token.Register(() => completion.TrySetCanceled(token));
                return completion.Task;
            },
            grace: TimeSpan.FromMilliseconds(25));

        Assert.True(stillRunning);
        Assert.Equal(2, killCount);
        Assert.Equal(2, waitCount);
    }

    [Fact]
    public async Task KillAndReapAsync_ExitAfterFirstKillNeedsNoSecondKill()
    {
        int killCount = 0;
        int waitCount = 0;
        bool exited = false;
        bool stillRunning = await ProcessRunner.KillAndReapAsync(
            hasExited: () => exited,
            killTree: () => killCount++,
            waitForExitAsync: token =>
            {
                waitCount++;
                exited = true;
                return Task.CompletedTask;
            },
            grace: TimeSpan.FromMilliseconds(25));

        Assert.False(stillRunning);
        Assert.Equal(1, killCount);
        Assert.Equal(1, waitCount);
    }
}
