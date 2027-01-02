using KyberWeave.Application.Utilities;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Domain.Host;
using KyberWeave.Domain.StatusLine;
using KyberWeave.Tests.Fakes;
using Xunit;

namespace KyberWeave.Application.Tests.Utilities;

/// <summary>Looking for a program on PATH through the file and environment seams.</summary>
public sealed class StatusLineHostServiceTests
{
    private const string Dangling = "/kw/dangling";
    private const string Real = "/kw/real";

    private readonly PathFiles _files = new(dangling: "/kw/dangling/agy", executable: "/kw/real/agy");

    private StatusLineHostService Service(
        string path,
        OperatingSystemKind operatingSystem = OperatingSystemKind.Linux,
        string? pathExt = null) =>
        new(
            _files,
            new FakeProcessEnvironment(
                operatingSystem: operatingSystem,
                readVariable: name => name switch
                {
                    "PATH" => path,
                    "PATHEXT" => pathExt,
                    _ => null
                }),
            null!,
            null!,
            null!);

    [Fact]
    public void ADanglingLinkInAPathEntryIsNotFoundAndTheSearchContinues()
    {
        Assert.True(Service($"{Dangling}{Path.PathSeparator}{Real}").IsOnPath("agy"));
    }

    [Fact]
    public void ADanglingLinkAloneIsNotOnPath()
    {
        Assert.False(Service(Dangling).IsOnPath("agy"));
    }

    [Fact]
    public void OnWindowsIsOnPathResolvesPathextExtensionsWithoutPosixExecuteBit()
    {
        PathFiles files = new(
            dangling: string.Empty,
            executable: Path.Combine(Real, "pwsh.exe"));
        StatusLineHostService service = new(
            files,
            new FakeProcessEnvironment(
                operatingSystem: OperatingSystemKind.Windows,
                readVariable: name => name switch
                {
                    "PATH" => Real,
                    "PATHEXT" => ".COM;.EXE;.BAT;.CMD",
                    _ => null
                }),
            null!,
            null!,
            null!);

        Assert.True(service.IsOnPath("pwsh"));
        Assert.False(service.IsOnPath("missing"));
    }

    [Fact]
    public void OnWindowsIsOnPathDefaultsPathextWhenUnsetAndRespectsExplicitExtension()
    {
        PathFiles files = new(
            dangling: string.Empty,
            executable: Path.Combine(Real, "git.cmd"));
        StatusLineHostService service = new(
            files,
            new FakeProcessEnvironment(
                operatingSystem: OperatingSystemKind.Windows,
                readVariable: name => name == "PATH" ? Real : null),
            null!,
            null!,
            null!);

        Assert.True(service.IsOnPath("git"));
        Assert.True(service.IsOnPath("git.cmd"));
    }

    [Fact]
    public void OnWindowsIsOnPathResolvesPathextWithoutLeadingDotsAndIgnoresEmptySegments()
    {
        PathFiles files = new(
            dangling: string.Empty,
            executable: Path.Combine(Real, "pwsh.exe"));
        StatusLineHostService noDots = Service(Real, OperatingSystemKind.Windows, "EXE;CMD");
        StatusLineHostService emptySegments = Service(Real, OperatingSystemKind.Windows, ";;;");

        Assert.True(new StatusLineHostService(
            files,
            new FakeProcessEnvironment(
                operatingSystem: OperatingSystemKind.Windows,
                readVariable: name => name switch
                {
                    "PATH" => Real,
                    "PATHEXT" => "EXE;CMD",
                    _ => null
                }),
            null!,
            null!,
            null!).IsOnPath("pwsh"));
        Assert.False(emptySegments.IsOnPath("missing"));
        Assert.True(new StatusLineHostService(
            files,
            new FakeProcessEnvironment(
                operatingSystem: OperatingSystemKind.Windows,
                readVariable: name => name switch
                {
                    "PATH" => Real,
                    "PATHEXT" => ";;;",
                    _ => null
                }),
            null!,
            null!,
            null!).IsOnPath("pwsh"));
        _ = noDots;
    }

    [Fact]
    public void OnWindowsHasExecutableBitIsAlwaysTrueAndApplyExecutableBitIsANoOp()
    {
        PathFiles files = new(dangling: string.Empty, executable: string.Empty);
        StatusLineHostService service = new(
            files,
            new FakeProcessEnvironment(operatingSystem: OperatingSystemKind.Windows),
            null!,
            null!,
            null!);

        Assert.True(service.HasExecutableBit("/kw/staging/statusline.sh"));
        Assert.True(service.HasExecutableBit("/kw/staging/statusline.py"));
        service.ApplyExecutableBit(
            "/kw/staging",
            [
                new StatusLineDeploymentFile("statusline.sh", "echo"u8.ToArray()),
                new StatusLineDeploymentFile("statusline.py", "print()"u8.ToArray())
            ]);
    }

    private sealed class PathFiles(string dangling, string executable) : IStatusLineFiles
    {
        public bool FileExists(string path) => path == dangling || path == executable;

        public bool HasUserExecuteBit(string path) =>
            path == executable ? true : throw new FileNotFoundException("The link target is missing.", path);

        public bool DirectoryExists(string path) => throw new NotSupportedException();

        public byte[] ReadAllBytes(string path) => throw new NotSupportedException();

        public string? ReadTextOrNull(string path) => throw new NotSupportedException();

        public void CreateDirectory(string path) => throw new NotSupportedException();

        public void WriteAllBytes(string path, ReadOnlySpan<byte> content) => throw new NotSupportedException();

        public void WriteTextAtomically(string path, string text) => throw new NotSupportedException();

        public void DeleteFile(string path) => throw new NotSupportedException();

        public bool IsDirectoryEmpty(string path) => throw new NotSupportedException();

        public void DeleteDirectory(string path) => throw new NotSupportedException();

        public bool IsLinkOrReparsePoint(string path) => throw new NotSupportedException();

        public void MarkExecutable(string path) => throw new NotSupportedException();

        public IEnumerable<string> EnumerateRegularFiles(string directory) => throw new NotSupportedException();
    }
}
