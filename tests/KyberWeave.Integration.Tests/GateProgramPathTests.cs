using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Review;
using KyberWeave.Data.Hooks;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Integration.Tests;

/// <summary>
/// A review gate may name its program by path. <c>kyber-weave doctor</c> looks that file up and the gate run starts it,
/// so the two must agree: a program the doctor finds is one a gate can start.
/// </summary>
/// <remarks>CI runs this class on Linux, macOS and Windows. The filter of the macOS and Windows job names it.</remarks>
public sealed class GateProgramPathTests : IDisposable
{
    private readonly TempDirectory _root = new();
    private readonly IProcessRunner _programs = new KernelProcessRunner();

    /// <summary>Deletes the temporary repository.</summary>
    public void Dispose() => _root.Dispose();

    /// <summary>
    /// Microsoft's CreateProcessW page says both that <c>.exe</c> is not added to a name that contains a path and, in an
    /// example, that it is. Only a real start answers it. The first row writes the extension: it proves that the copied
    /// program itself runs, so a failure in another row is about the name alone.
    /// </summary>
    [Theory]
    [InlineData("check.exe", "./check.exe")]
    [InlineData("check.exe", "./check")]
    [InlineData("check.v2.exe", "./check.v2")]
    public async Task OnWindowsAGateStartsTheProgramTheDoctorFinds(string file, string written)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows adds .exe to a program's name.");
        string tools = Directory.CreateDirectory(Path.Combine(_root.Path, "tools")).FullName;
        string program = Path.Combine(tools, file);
        File.Copy(Path.Combine(Environment.SystemDirectory, "hostname.exe"), program);

        TaskGateRun run = await ReviewTestServices.Gates.RunTaskGatesAsync(
            [new PlannedTaskGate("check", true, 30, [], [written], "tools")], _root.Path, fix: false);

        GateResult result = Assert.Single(run.Report.Gates);
        Assert.True(result.Outcome == GateOutcome.Completed, $"'{written}' with only {file} on disk: {result.Outcome}, {result.Summary}");
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(Path.GetFullPath(program), _programs.FindOnPath(Path.GetFullPath(written, tools)), ignoreCase: true);
    }

    [Fact]
    public void AProgramWrittenAsAPathIsFoundThereByItsFullPath()
    {
        string program = Write("check.exe");
        ExecutableFile.Mark(program);

        string indirect = Path.Combine(_root.Path, "missing", "..", "check.exe");

        Assert.Equal(program, _programs.FindOnPath(indirect));
    }

    /// <summary>A path names one file, so a program of that name on the path is not a substitute for it.</summary>
    [Fact]
    public void AProgramWrittenAsAPathIsNotLookedUpOnThePath()
    {
        Assert.NotNull(_programs.FindOnPath("dotnet"));

        Assert.Null(_programs.FindOnPath(Path.Combine(_root.Path, "dotnet")));
    }

    [Fact]
    public void ADirectoryIsNotAProgram()
    {
        string directory = Directory.CreateDirectory(Path.Combine(_root.Path, "check")).FullName;

        Assert.Null(_programs.FindOnPath(directory));
    }

    [Fact]
    public void AFileWithoutExecutePermissionIsNotFound()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no execute permission bits.");

        string script = Write("check.sh");
        Assert.Null(_programs.FindOnPath(script));

        ExecutableFile.Mark(script);
        Assert.Equal(script, _programs.FindOnPath(script));
    }

    private string Write(string name)
    {
        string path = Path.Combine(_root.Path, name);
        File.WriteAllText(path, string.Empty);

        // On Windows this also expands a short folder name such as RUNNER~1, as the lookup does.
        return Path.GetFullPath(path);
    }
}
