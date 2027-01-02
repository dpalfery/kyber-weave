using System.IO.Compression;
using System.Text;
using KyberWeave.Core.Squad.Packaging;
using KyberWeave.Testing.Fakes;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Application.Tests.Squad.Packaging;

/// <summary>
/// The packer over the in-memory file system: the archive it composes from a source tree, its determinism and the
/// archive it leaves behind when a write is refused are all proven without a disk.
/// </summary>
public sealed class SquadPackerTests
{
    private static readonly string Source = Path.GetFullPath("/repo/products/kyber-squad");
    private static readonly string Out = Path.GetFullPath("/repo/artifacts");

    private readonly InMemoryFileSystem _files = new(caseSensitive: true);

    private readonly FakeSquadCompanionSkills _companions = new();

    private SquadPacker Packer() => new(_files, _companions);

    private void WriteSourceFile(string relativePath, string content)
    {
        string path = Path.Combine(Source, relativePath.Replace('/', Path.DirectorySeparatorChar));
        _files.CreateDirectory(Path.GetDirectoryName(path)!);
        _files.WriteAllText(path, content);
    }

    private string ArchivePath(string version) => Path.Combine(Out, $"kyber-squad-{version}.zip");

    private Dictionary<string, string> ReadTextEntries(string archivePath)
    {
        using MemoryStream buffer = new(_files.ReadAllBytes(archivePath));
        using ZipArchive archive = new(buffer, ZipArchiveMode.Read);
        return archive.Entries.ToDictionary(
            entry => entry.FullName,
            entry =>
            {
                using Stream stream = entry.Open();
                using MemoryStream content = new();
                stream.CopyTo(content);
                return Encoding.UTF8.GetString(content.ToArray());
            },
            StringComparer.Ordinal);
    }

    [Fact]
    public void PackApmArchivesEveryFileUnderTheSourceWithPortablePathsAndNormalizedNewlines()
    {
        WriteSourceFile("squad.yml", "schema: kyber-squad.squad/v1\r\nname: demo\r\n");
        WriteSourceFile("agents/dev.md", "---\nname: dev\n---\nbody\n");
        WriteSourceFile("out/generated.txt", "generated\n");

        string archivePath = Packer().PackApm(Source, Out, "1.2.3");

        Assert.Equal(ArchivePath("1.2.3"), archivePath);
        Dictionary<string, string> entries = ReadTextEntries(archivePath);
        Assert.Equal(
            ["agents/dev.md", "out/generated.txt", "squad.yml"],
            entries.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("schema: kyber-squad.squad/v1\nname: demo\n", entries["squad.yml"]);
        Assert.Equal("generated\n", entries["out/generated.txt"]);
    }

    [Fact]
    public void PackApmReadsTheCompanionSkillsThroughTheirSeamAndPacksThemBesideTheSquadSkills()
    {
        WriteSourceFile("squad.yml", "name: demo\n");
        string companionRoot = Path.GetFullPath("/repo/.apm/skills");
        string companionFile = Path.Combine(companionRoot, "kyber-docs", "SKILL.md");
        _files.CreateDirectory(Path.GetDirectoryName(companionFile)!);
        _files.WriteAllText(companionFile, "---\nname: kyber-docs\n---\nbody\n");
        FakeSquadCompanionSkills companions = new(("skills/kyber-docs/SKILL.md", companionFile));

        string archivePath = new SquadPacker(_files, companions).PackApm(Source, Out, "1.2.3", companionRoot);

        Assert.Equal([(Source, companionRoot)], companions.Calls);
        Assert.Equal(
            "---\nname: kyber-docs\n---\nbody\n",
            ReadTextEntries(archivePath)["skills/kyber-docs/SKILL.md"]);
    }

    [Fact]
    public void PackApmOfAMissingSourceThrowsInsteadOfWritingAnEmptyArchive()
    {
        string missing = Path.GetFullPath("/repo/products/no-such-squad");

        Assert.Throws<DirectoryNotFoundException>(() => Packer().PackApm(missing, Out, "1.2.3"));
        Assert.False(_files.FileExists(ArchivePath("1.2.3")));
    }

    [Fact]
    public void PackApmDoesNotDescendIntoADirectoryLinkSoALoopCannotRecurseForever()
    {
        WriteSourceFile("squad.yml", "name: demo\n");
        WriteSourceFile("skills/demo/SKILL.md", "---\nname: demo\n---\nbody\n");
        _files.CreateDirectoryLink(Path.Combine(Source, "loop"), Source);

        string archivePath = Packer().PackApm(Source, Out, "1.2.3");

        Assert.Equal(
            ["skills/demo/SKILL.md", "squad.yml"],
            ReadTextEntries(archivePath).Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void PackApmOfTheSameTreeTwiceWritesTheSameBytes()
    {
        WriteSourceFile("squad.yml", "name: demo\n");
        WriteSourceFile("skills/demo/SKILL.md", "---\nname: demo\n---\nbody\n");

        Packer().PackApm(Source, Out, "1.2.3");
        byte[] first = _files.ReadAllBytes(ArchivePath("1.2.3"));
        Packer().PackApm(Source, Path.GetFullPath("/repo/artifacts-again"), "1.2.3");

        Assert.Equal(first, _files.ReadAllBytes(Path.GetFullPath("/repo/artifacts-again/kyber-squad-1.2.3.zip")));
    }

    [Theory]
    [InlineData(".env")]
    [InlineData(".ENV")]
    [InlineData(".env.local")]
    [InlineData("nested/server.pem")]
    [InlineData("nested/SERVER.PEM")]
    [InlineData("nested/private.key")]
    [InlineData("nested/Private.KEY")]
    [InlineData("id_rsa")]
    [InlineData("ID_RSA")]
    [InlineData("id_rsa.pub")]
    [InlineData("credentials.json")]
    [InlineData("Credentials.JSON")]
    [InlineData("nested/credentials")]
    public void PackApmRefusesStraySecretFilesAndWritesNoArchive(string secretRelativePath)
    {
        WriteSourceFile("squad.yml", "name: demo\n");
        WriteSourceFile(secretRelativePath, "SECRET=do-not-pack\n");

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => Packer().PackApm(Source, Out, "1.2.3"));

        Assert.Contains(secretRelativePath, ex.Message, StringComparison.Ordinal);
        Assert.False(_files.FileExists(ArchivePath("1.2.3")));
    }

    [Fact]
    public void PackApmRefusesSecretFilesFromCompanionSkillsAndWritesNoArchive()
    {
        WriteSourceFile("squad.yml", "name: demo\n");
        string companionRoot = Path.GetFullPath("/repo/.apm/skills");
        string secretFile = Path.Combine(companionRoot, "kyber-docs", ".env.production");
        _files.CreateDirectory(Path.GetDirectoryName(secretFile)!);
        _files.WriteAllText(secretFile, "SECRET=do-not-pack\n");
        FakeSquadCompanionSkills companions = new(("skills/kyber-docs/.env.production", secretFile));

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => new SquadPacker(_files, companions).PackApm(Source, Out, "1.2.3", companionRoot));

        Assert.Contains(".env.production", ex.Message, StringComparison.Ordinal);
        Assert.False(_files.FileExists(ArchivePath("1.2.3")));
    }

    [Theory]
    [InlineData("skills/demo/.env")]
    [InlineData("skills/demo/cert.pem")]
    [InlineData("skills/demo/private.key")]
    [InlineData("skills/demo/id_rsa")]
    [InlineData("skills/demo/credentials.json")]
    public void PackPluginsRefusesStraySecretFilesUnderSkillsAndWritesNoArchive(string secretRelativePath)
    {
        WriteSourceFile("squad.yml", "name: demo\n");
        WriteSourceFile("skills/demo/SKILL.md", "---\nname: demo\n---\nbody\n");
        WriteSourceFile(secretRelativePath, "SECRET=do-not-pack\n");

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => Packer().PackPlugins(Source, Out, "1.2.3"));

        Assert.Contains(secretRelativePath, ex.Message, StringComparison.Ordinal);
        Assert.False(_files.FileExists(Path.Combine(Out, "kyber-squad-plugin-1.2.3.zip")));
    }

    /// <summary>The name of a link can be harmless while the file it leads to is a secret.</summary>
    [Theory]
    [InlineData("skills/demo/notes.md")]
    [InlineData("mcp.json")]
    public void BothArchivesRefuseALinkedFile(string link)
    {
        WriteSourceFile("squad.yml", "name: demo\n");
        WriteSourceFile("skills/demo/SKILL.md", "---\nname: demo\n---\nbody\n");
        string secret = Path.GetFullPath("/repo/.env");
        _files.WriteAllText(secret, "SECRET=do-not-pack\n");
        _files.CreateFileLink(Path.Combine(Source, link), secret);

        InvalidOperationException apm = Assert.Throws<InvalidOperationException>(() => Packer().PackApm(Source, Out, "1.2.3"));
        InvalidOperationException plugins = Assert.Throws<InvalidOperationException>(() => Packer().PackPlugins(Source, Out, "1.2.3"));

        Assert.Contains(link, apm.Message, StringComparison.Ordinal);
        Assert.Contains(link, plugins.Message, StringComparison.Ordinal);
        Assert.False(_files.DirectoryExists(Out));
    }

    /// <summary>A file that never reaches the archive is skipped, whatever its name is.</summary>
    [Fact]
    public void ASecretFileInAFolderThatIsNotPackedIsLeftOut()
    {
        WriteSourceFile("squad.yml", "name: demo\n");
        WriteSourceFile(".claude/.env", "SECRET=do-not-pack\n");

        string archive = Packer().PackApm(Source, Out, "1.2.3");

        using ZipArchive zip = new(new MemoryStream(_files.ReadAllBytes(archive)));
        Assert.Equal(["squad.yml"], zip.Entries.Select(entry => entry.FullName));
    }

    [Fact]
    public void ARefusedAtomicWriteKeepsThePreviousArchiveAndLeavesNoTemporaryFile()
    {
        byte[] previous = Encoding.UTF8.GetBytes("previous archive bytes");
        _files.CreateDirectory(Out);
        _files.WriteAllBytes(ArchivePath("9.9.9"), previous);
        List<(string RelativePath, byte[] Content)> entries = [("first.md", Encoding.UTF8.GetBytes("first\n"))];
        _files.FailWhen(operation => string.Equals(operation.Name, "WriteAllBytesAtomic", StringComparison.Ordinal));

        Assert.ThrowsAny<IOException>(() => Packer().WriteArchive(ArchivePath("9.9.9"), entries));

        Assert.Equal(previous, _files.ReadAllBytes(ArchivePath("9.9.9")));
        Assert.Equal([ArchivePath("9.9.9")], _files.EnumerateFiles(Out, "*", recursive: false));
    }

    /// <summary>
    /// An entry that throws fails the pack while the archive is still being composed, so nothing has reached the output
    /// folder. The archive replacement itself is one atomic write, and
    /// <see cref="ARefusedAtomicWriteKeepsThePreviousArchiveAndLeavesNoTemporaryFile"/> covers a refusal there.
    /// </summary>
    [Fact]
    public void AnEntryFailureDuringCompositionKeepsThePreviousArchiveAndWritesNoPartialArchive()
    {
        byte[] previous = Encoding.UTF8.GetBytes("previous archive bytes");
        _files.CreateDirectory(Out);
        _files.WriteAllBytes(ArchivePath("9.9.9"), previous);
        List<(string RelativePath, byte[] Content)> entries =
        [
            ("first.md", Encoding.UTF8.GetBytes("first\n")),
            ("second.md", Encoding.UTF8.GetBytes("second\n"))
        ];

        IOException failure = Assert.Throws<IOException>(() =>
            Packer().WriteArchive(ArchivePath("9.9.9"), entries, beforeEntry: name =>
            {
                if (string.Equals(name, "second.md", StringComparison.Ordinal))
                {
                    throw new IOException("Simulated disk-full write.");
                }
            }));

        Assert.Equal("Simulated disk-full write.", failure.Message);
        Assert.Equal(previous, _files.ReadAllBytes(ArchivePath("9.9.9")));
    }
}
