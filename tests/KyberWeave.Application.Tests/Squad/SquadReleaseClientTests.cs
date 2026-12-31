using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using KyberWeave.Cli.Commands.Squad.Infrastructure;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Processes;
using KyberWeave.Core.Squad.Release;
using KyberWeave.Domain.Processes;
using KyberWeave.Testing.Squad;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using Xunit;
using Xunit.Sdk;

namespace KyberWeave.Tests;

/// <summary>
/// K5 -- release inputs are untrusted until HTTPS transport, the exact published digest,
/// and every archive path have been verified. Prerequisite probes execute only the named
/// PATH tools and expose parsed versions without reflecting process secrets.
/// </summary>
public sealed class SquadReleaseClientTests
{
    private const string Version = "1.2.3";
    private const string AssetName = "kyber-squad-1.2.3.zip";
    private const string Repository = "dpalfery/kyber-weave";
    private const string Secret = "squad-secret-must-not-be-disclosed";
    private static readonly Uri ApiRoot = new("https://api.github.test/");
    private readonly InMemoryFileSystem _files = new(caseSensitive: true);
    private readonly string _work;

    public SquadReleaseClientTests()
    {
        _work = Path.Combine(_files.Root, "work");
        _files.CreateDirectory(_work);
    }

    [Fact]
    public async Task DownloadAndExtractAsyncWithExactPublishedChecksumUsesTheReleasePortAndReturnsArchiveIdentity()
    {
        byte[] archiveBytes = CreateArchive(("payload/manifest.json", "canonical"));
        string checksum = Sha256(archiveBytes);
        using RoutingHandler handler = ReleaseHandler(archiveBytes, $"{checksum}  {AssetName}\n");
        using ISquadReleaseSource source = CreateSource(handler, ApiRoot);
        string destination = Path.Combine(_work, "squad");
        SquadReleaseRequest request = new SquadReleaseRequest(Repository, Version, destination);

        SquadReleaseResult result = await source.DownloadAndExtractAsync(request, CancellationToken.None);

        Assert.Equal(Version, result.Version);
        Assert.Equal(AssetName, result.Asset.Name);
        Assert.Equal(new Uri("https://downloads.github.test/" + AssetName), result.Asset.DownloadUri);
        Assert.Equal(AssetName, result.Checksum.AssetName);
        Assert.Equal(checksum, result.Checksum.Sha256);
        Assert.Equal(Path.GetFullPath(destination), result.ExtractionRoot);
        Assert.Equal(["payload/manifest.json"], result.ExtractedFiles);
        Assert.Equal(
            "canonical",
            _files.ReadAllText(Path.Combine(destination, "payload", "manifest.json")));
    }

    [Fact]
    public async Task DownloadAndExtractAsyncWithHttpApiOriginRejectsBeforeRequestOrFilesystemChange()
    {
        using RoutingHandler handler = new RoutingHandler();
        SeedDestinationAndState();
        IReadOnlyDictionary<string, SquadTreeEntry> before = Snapshot();
        using ISquadReleaseSource source = CreateSource(
            handler,
            new Uri("http://api.github.test/"));

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            source.DownloadAndExtractAsync(Request(), CancellationToken.None));

        Assert.Contains("HTTPS", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(handler.Requests);
        AssertTreeUnchanged(before);
    }

    [Fact]
    public void ConstructorWithRedirectFollowingHandlerRejectsTheUnsafeTransportContract()
    {
        using HttpClientHandler handler = new HttpClientHandler();
        handler.AllowAutoRedirect = true;

        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            CreateSource(handler, ApiRoot));

        Assert.Contains("redirect", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ConstructorWithDefaultRedirectFollowingSocketsHandlerRejectsTheUnsafeTransportContract()
    {
        using SocketsHttpHandler handler = new SocketsHttpHandler();
        Assert.True(handler.AllowAutoRedirect);

        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            CreateSource(handler, ApiRoot));

        Assert.Contains("redirect", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("1.2.3+build.1")]
    [InlineData("not-a-version")]
    [InlineData("01.2.3")]
    [InlineData("1.02.3")]
    [InlineData("1.2.03")]
    [InlineData("1.2.3-01")]
    public async Task DownloadAndExtractAsyncWithInvalidReleaseVersionRejectsBeforeHttpRequest(
        string version)
    {
        using RoutingHandler handler = new RoutingHandler();
        SeedDestinationAndState();
        IReadOnlyDictionary<string, SquadTreeEntry> before = Snapshot();
        using ISquadReleaseSource source = CreateSource(handler, ApiRoot);
        SquadReleaseRequest request = new SquadReleaseRequest(
            Repository,
            version,
            Path.Combine(_work, "destination"));

        ArgumentException exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            source.DownloadAndExtractAsync(request, CancellationToken.None));

        Assert.Contains("release version", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(handler.Requests);
        AssertTreeUnchanged(before);
    }

    [Theory]
    [InlineData("1.2.3")]
    [InlineData("1.2.3-beta.1")]
    [InlineData("0.1.6-rc.4")]
    public async Task DownloadAndExtractAsyncWithValidSemanticReleaseVersionProcessesRequest(
        string version)
    {
        string assetName = $"kyber-squad-{version}.zip";
        byte[] archiveBytes = CreateArchive(("payload/manifest.json", "canonical"));
        string checksum = Sha256(archiveBytes);
        using RoutingHandler handler = ReleaseHandler(
            archiveBytes,
            $"{checksum}  {assetName}\n",
            version: version,
            assetName: assetName);
        using ISquadReleaseSource source = CreateSource(handler, ApiRoot);
        string destination = Path.Combine(_work, "squad-" + version.Replace('.', '-'));
        SquadReleaseRequest request = new SquadReleaseRequest(Repository, version, destination);

        SquadReleaseResult result = await source.DownloadAndExtractAsync(request, CancellationToken.None);

        Assert.Equal(version, result.Version);
        Assert.Equal(assetName, result.Asset.Name);
        Assert.Equal(checksum, result.Checksum.Sha256);
    }

    [Fact]
    public async Task DownloadAndExtractAsyncWithHttpsRedirectFollowsRedirectAndVerifiesFinalAsset()
    {
        byte[] archiveBytes = CreateArchive(("payload/manifest.json", "canonical"));
        string checksum = Sha256(archiveBytes);
        using RoutingHandler handler = ReleaseHandler(
            archiveBytes,
            $"{checksum}  {AssetName}\n",
            redirectArchiveTo: new Uri("https://objects.github.test/squad.zip"));
        using ISquadReleaseSource source = CreateSource(handler, ApiRoot);

        SquadReleaseResult result = await source.DownloadAndExtractAsync(Request(), CancellationToken.None);

        Assert.Equal(checksum, result.Checksum.Sha256);
        Assert.Contains(new Uri("https://objects.github.test/squad.zip"), handler.Requests);
    }

    [Fact]
    public async Task DownloadAndExtractAsyncWithRedirectDowngradeToHttpRejectsBeforeFollowingOrChangingState()
    {
        byte[] archiveBytes = CreateArchive(("payload/manifest.json", "canonical"));
        string checksum = Sha256(archiveBytes);
        Uri insecureLocation = new Uri("http://objects.github.test/squad.zip");
        using RoutingHandler handler = ReleaseHandler(
            archiveBytes,
            $"{checksum}  {AssetName}\n",
            redirectArchiveTo: insecureLocation);
        SeedDestinationAndState();
        IReadOnlyDictionary<string, SquadTreeEntry> before = Snapshot();
        using ISquadReleaseSource source = CreateSource(handler, ApiRoot);

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            source.DownloadAndExtractAsync(Request(), CancellationToken.None));

        Assert.Contains("HTTPS", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(insecureLocation, handler.Requests);
        AssertTreeUnchanged(before);
    }

    [Fact]
    public async Task DownloadAndExtractAsyncWhenReleaseOmitsChecksumAssetRejectsBeforeArchiveRequestOrFilesystemChange()
    {
        Uri archiveUri = new Uri("https://downloads.github.test/" + AssetName);
        Uri releaseUri = new Uri(ApiRoot, $"repos/{Repository}/releases/tags/v{Version}");
        using RoutingHandler handler = new RoutingHandler();
        handler.Enqueue(releaseUri, () => JsonResponse($$"""
            {
              "tag_name": "v{{Version}}",
              "assets": [
                {
                  "name": "{{AssetName}}",
                  "browser_download_url": "{{archiveUri}}",
                  "size": 8192
                }
              ]
            }
            """));
        SeedDestinationAndState();
        IReadOnlyDictionary<string, SquadTreeEntry> before = Snapshot();
        using ISquadReleaseSource source = CreateSource(handler, ApiRoot);

        InvalidDataException exception = await Assert.ThrowsAsync<InvalidDataException>(() =>
            source.DownloadAndExtractAsync(Request(), CancellationToken.None));

        Assert.Contains("SHA256SUMS.txt", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(archiveUri, handler.Requests);
        AssertTreeUnchanged(before);
    }

    [Fact]
    public async Task DownloadAndExtractAsyncWhenNoReleaseExistsAtTheRequestedVersionThrowsTheTargetedMissingReleaseDiagnostic()
    {
        // T1c of docs/plans/2026-09-25-squad-install-update-version-flag.md: a well-formed
        // pinned version with no matching GitHub release must surface as a targeted "no
        // release exists at version X" diagnostic — not the raw 404 — and the failure must
        // leave the destination untouched after exactly one release-tag request.
        using RoutingHandler handler = new RoutingHandler();
        Uri releaseUri = new Uri(ApiRoot, $"repos/{Repository}/releases/tags/v9.9.9");
        handler.Enqueue(releaseUri, () => new HttpResponseMessage(HttpStatusCode.NotFound));
        SeedDestinationAndState();
        IReadOnlyDictionary<string, SquadTreeEntry> before = Snapshot();
        using ISquadReleaseSource source = CreateSource(handler, ApiRoot);
        SquadReleaseRequest request = new SquadReleaseRequest(
            Repository,
            "9.9.9",
            Path.Combine(_work, "destination"));

        InvalidDataException exception = await Assert.ThrowsAsync<InvalidDataException>(() =>
            source.DownloadAndExtractAsync(request, CancellationToken.None));

        Assert.Contains("9.9.9", exception.Message, StringComparison.Ordinal);
        Assert.Contains(Repository, exception.Message, StringComparison.Ordinal);
        Assert.Contains("releases", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal([releaseUri], handler.Requests);
        AssertTreeUnchanged(before);
    }

    [Fact]
    public async Task DownloadAndExtractAsyncWhenReleaseLookupFailsWithoutNotFoundSurfacesTheRawTransportFailure()
    {
        // The targeted missing-release diagnostic keys on 404 alone; a genuine server error
        // keeps the raw transport failure so it is not misread as "that version does not exist".
        using RoutingHandler handler = new RoutingHandler();
        Uri releaseUri = new Uri(ApiRoot, $"repos/{Repository}/releases/tags/v{Version}");
        handler.Enqueue(releaseUri, () => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        SeedDestinationAndState();
        IReadOnlyDictionary<string, SquadTreeEntry> before = Snapshot();
        using ISquadReleaseSource source = CreateSource(handler, ApiRoot);

        HttpRequestException exception = await Assert.ThrowsAsync<HttpRequestException>(() =>
            source.DownloadAndExtractAsync(Request(), CancellationToken.None));

        Assert.DoesNotContain(Repository, exception.Message, StringComparison.Ordinal);
        Assert.Equal([releaseUri], handler.Requests);
        AssertTreeUnchanged(before);
    }

    [Fact]
    public async Task DownloadAndExtractAsyncWhenChecksumHasOnlyLookalikeNamesRejectsMissingExactAssetRow()
    {
        byte[] archiveBytes = CreateArchive(("payload/manifest.json", "canonical"));
        string checksum = Sha256(archiveBytes);
        string manifest = $"{checksum}  nested/{AssetName}\n{checksum}  {AssetName}.sig\n";

        Exception exception = await DownloadFailure(archiveBytes, manifest);

        Assert.Contains("checksum", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(AssetName, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("\t")]
    [InlineData(" *")]
    public async Task DownloadAndExtractAsyncWhenChecksumRowDoesNotUseExactSha256sumTextFormatRejectsIt(
        string separator)
    {
        byte[] archiveBytes = CreateArchive(("payload/manifest.json", "canonical"));
        string checksum = Sha256(archiveBytes);

        Exception exception = await DownloadFailure(
            archiveBytes,
            $"{checksum}{separator}{AssetName}\n");

        Assert.Contains("checksum", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(AssetName, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DownloadAndExtractAsyncWhenChecksumRowIsDuplicatedRejectsAmbiguousDigest()
    {
        byte[] archiveBytes = CreateArchive(("payload/manifest.json", "canonical"));
        string checksum = Sha256(archiveBytes);
        string manifest = $"{checksum}  {AssetName}\n{checksum}  {AssetName}\n";

        Exception exception = await DownloadFailure(archiveBytes, manifest);

        Assert.Contains("duplicate", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(AssetName, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(AmbiguousChecksumManifests))]
    public async Task DownloadAndExtractAsyncWhenExactFilenameHasValidAndInvalidRowsRejectsAmbiguity(
        string manifest)
    {
        byte[] archiveBytes = CreateArchive(("payload/manifest.json", "canonical"));
        manifest = manifest.Replace("{digest}", Sha256(archiveBytes), StringComparison.Ordinal);

        Exception exception = await DownloadFailure(archiveBytes, manifest);

        Assert.Contains("duplicate", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(AssetName, exception.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string> AmbiguousChecksumManifests => new()
    {
        $"{{digest}}  {AssetName}\n{new string('g', 64)}  {AssetName}\n",
        $"{{digest}}  {AssetName}\n{{digest}} *{AssetName}\n"
    };

    [Fact]
    public async Task DownloadAndExtractAsyncWhenAssetDigestDiffersRejectsBeforeExtraction()
    {
        byte[] archiveBytes = CreateArchive(("payload/manifest.json", "canonical"));
        string wrongChecksum = new string('0', 64);

        Exception exception = await DownloadFailure(archiveBytes, $"{wrongChecksum}  {AssetName}\n");

        Assert.Contains("checksum", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(AssetName, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../escape.txt")]
    [InlineData("nested/../../escape.txt")]
    [InlineData("/absolute.txt")]
    [InlineData("C:/absolute.txt")]
    [InlineData("C:\\absolute.txt")]
    [InlineData("\\\\server\\share\\absolute.txt")]
    public async Task DownloadAndExtractAsyncWhenArchivePathEscapesOrIsRootedRejectsWholeArchive(
        string entryName)
    {
        byte[] archiveBytes = CreateArchive(("payload/manifest.json", "canonical"), (entryName, "escape"));

        Exception exception = await DownloadFailure(
            archiveBytes,
            $"{Sha256(archiveBytes)}  {AssetName}\n");

        Assert.Contains("archive", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("payload/real.txt")]
    [InlineData("../../outside.txt")]
    public async Task DownloadAndExtractAsyncWhenArchiveContainsSymlinkEntryRejectsWholeArchive(
        string linkTarget)
    {
        byte[] archiveBytes = CreateArchiveWithSymlink("payload/link", linkTarget);

        Exception exception = await DownloadFailure(
            archiveBytes,
            $"{Sha256(archiveBytes)}  {AssetName}\n");

        Assert.Contains("symbolic link", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DownloadAndExtractAsyncWhenExistingDestinationDirectoryIsSymlinkRejectsEscapeWithoutFollowingIt()
    {
        string destination = Path.Combine(_work, "destination");
        string outside = Path.Combine(_work, "outside");
        string state = Path.Combine(_work, "home", ".kyber-weave", "squad", "global");
        _files.CreateDirectory(destination);
        _files.CreateDirectory(outside);
        _files.CreateDirectory(state);
        string outsideFile = Path.Combine(outside, "manifest.json");
        _files.WriteAllText(outsideFile, "outside must stay unchanged");
        string linkedDirectory = Path.Combine(destination, "payload");
        _files.CreateDirectoryLink(linkedDirectory, outside);
        _files.WriteAllText(Path.Combine(state, "squad.lock.yml"), "preserve lock");
        _files.WriteAllText(Path.Combine(state, "squad.receipt.json"), "preserve receipt");
        IReadOnlyDictionary<string, SquadTreeEntry> before = Snapshot();
        byte[] archiveBytes = CreateArchive(("payload/manifest.json", "canonical"));
        using RoutingHandler handler = ReleaseHandler(archiveBytes, $"{Sha256(archiveBytes)}  {AssetName}\n");
        using ISquadReleaseSource source = CreateSource(handler, ApiRoot);

        Exception exception = await Assert.ThrowsAnyAsync<Exception>(() =>
            source.DownloadAndExtractAsync(Request(), CancellationToken.None));

        Assert.Contains("symbolic link", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            "outside must stay unchanged",
            _files.ReadAllText(outsideFile));
        Assert.Equal(outside, _files.GetLinkTarget(linkedDirectory));
        AssertTreeUnchanged(before);
    }

    [Fact]
    public async Task DownloadAndExtractAsyncWhenArchiveIsInvalidRejectsWithoutDestinationOrStateChanges()
    {
        byte[] invalidArchive = "not a zip archive"u8.ToArray();

        Exception exception = await DownloadFailure(
            invalidArchive,
            $"{Sha256(invalidArchive)}  {AssetName}\n");

        Assert.Contains("archive", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DownloadAndExtractAsyncWhenCancellationArrivesBeforeArchiveValidationCancelsWithoutPublishing()
    {
        byte[] archiveBytes = CreateArchive(("payload/manifest.json", "canonical"));
        using CancellationTokenSource cancellation = new CancellationTokenSource();
        using RoutingHandler handler = ReleaseHandler(
            archiveBytes,
            $"{Sha256(archiveBytes)}  {AssetName}\n",
            cancelAfterArchiveRead: cancellation);
        SeedStateOnly();
        IReadOnlyDictionary<string, SquadTreeEntry> before = Snapshot();
        using ISquadReleaseSource source = CreateSource(handler, ApiRoot);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            source.DownloadAndExtractAsync(Request(), cancellation.Token));

        AssertTreeUnchanged(before);
    }

    [Fact]
    public async Task DownloadAndExtractAsyncWhenCancellationArrivesAfterStagingStartsCancelsBeforePublish()
    {
        byte[] archiveBytes = CreateArchive(("payload/manifest.json", "canonical"));
        using CancellationTokenSource cancellation = new CancellationTokenSource();
        bool stagingCreated = false;
        using RoutingHandler handler = ReleaseHandler(
            archiveBytes,
            $"{Sha256(archiveBytes)}  {AssetName}\n");
        SeedStateOnly();
        IReadOnlyDictionary<string, SquadTreeEntry> before = Snapshot();
        // ReSharper disable once AccessToDisposedClosure
        using ISquadReleaseSource source = CreateSource(
            handler,
            ApiRoot,
            onStagingCreated: () =>
            {
                stagingCreated = true;
                // ReSharper disable once AccessToDisposedClosure
                cancellation.Cancel();
            });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            source.DownloadAndExtractAsync(Request(), cancellation.Token));

        Assert.True(stagingCreated);
        AssertTreeUnchanged(before);
        Assert.DoesNotContain(
            _files.EnumerateDirectories(_work),
            path => Path.GetFileName(path).StartsWith(".destination.kyber-squad-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task McpProcessProbeWithExactSemanticVersionUsesBarePathExecutableAndReturnsExactVersion()
    {
        RecordingProcessExecutor executor = new RecordingProcessExecutor(
            new ProcessResult(0, "kyber-weave-mcp 1.2.3\n", string.Empty));
        McpProcessProbe probe = new McpProcessProbe(executor, new FakeProcessEnvironment());

        ToolProbeResult result = await probe.ProbeAsync();

        Assert.True(result.IsAvailable);
        Assert.Equal(Version, result.Version);
        Assert.Null(result.FailureReason);
        AssertPathOnlyVersionInvocation(executor, "kyber-weave-mcp");
    }

    [Theory]
    [InlineData("kyber-weave-mcp 1.2")]
    [InlineData("kyber-weave-mcp v1.2.3")]
    [InlineData("kyber-weave-mcp 1.2.3 extra")]
    [InlineData("kyber-weave 1.2.3")]
    public async Task McpProcessProbeWhenOutputIsNotTheExactToolEnvelopeAndSemanticVersionRejectsIt(
        string standardOutput)
    {
        RecordingProcessExecutor executor = new RecordingProcessExecutor(new ProcessResult(0, standardOutput, string.Empty));
        McpProcessProbe probe = new McpProcessProbe(executor, new FakeProcessEnvironment());

        ToolProbeResult result = await probe.ProbeAsync();

        Assert.True(result.IsAvailable);
        Assert.Null(result.Version);
        Assert.NotNull(result.FailureReason);
        AssertPathOnlyVersionInvocation(executor, "kyber-weave-mcp");
    }

    [Fact]
    public async Task ProcessProbesWhenToolIsMissingReportUnavailableWithoutDisclosingStartupDetails()
    {
        RecordingProcessExecutor executor = new RecordingProcessExecutor(
            new Win32Exception($"PATH={Secret}; Authorization=Bearer {Secret}"));
        McpProcessProbe probe = new McpProcessProbe(executor, new FakeProcessEnvironment());

        ToolProbeResult result = await probe.ProbeAsync();

        Assert.False(result.IsAvailable);
        Assert.Null(result.Version);
        Assert.NotNull(result.FailureReason);
        Assert.DoesNotContain(Secret, result.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessProbesWhenToolFailsDoNotExposeStandardStreamsEnvironmentOrAuthorization()
    {
        RecordingProcessExecutor executor = new RecordingProcessExecutor(
            new ProcessResult(
                17,
                $"GH_TOKEN={Secret}",
                $"Authorization: Bearer {Secret}"));
        McpProcessProbe probe = new McpProcessProbe(executor, new FakeProcessEnvironment());

        ToolProbeResult result = await probe.ProbeAsync();

        Assert.True(result.IsAvailable);
        Assert.Null(result.Version);
        Assert.NotNull(result.FailureReason);
        Assert.DoesNotContain(Secret, result.ToString(), StringComparison.Ordinal);
        AssertPathOnlyVersionInvocation(executor, "kyber-weave-mcp");
    }

    private ISquadReleaseSource CreateSource(
        HttpMessageHandler handler,
        Uri apiRoot,
        Action? onStagingCreated = null) =>
        InMemorySquadReleaseSource.Create(_files, handler, apiRoot, _work, onStagingCreated);

    private IReadOnlyDictionary<string, SquadTreeEntry> Snapshot() =>
        SquadStateTreeCapture.Capture(_files, _files.Root);

    private void AssertTreeUnchanged(IReadOnlyDictionary<string, SquadTreeEntry> before) =>
        Assert.Null(SquadTreeComparison.Difference(before, Snapshot()));

    private SquadReleaseRequest Request() =>
        new(Repository, Version, Path.Combine(_work, "destination"));

    private async Task<Exception> DownloadFailure(byte[] archiveBytes, string checksumManifest)
    {
        SeedDestinationAndState();
        IReadOnlyDictionary<string, SquadTreeEntry> before = Snapshot();
        using RoutingHandler handler = ReleaseHandler(archiveBytes, checksumManifest);
        using ISquadReleaseSource source = CreateSource(handler, ApiRoot);

        Exception exception = await Assert.ThrowsAnyAsync<Exception>(() =>
            source.DownloadAndExtractAsync(Request(), CancellationToken.None));

        AssertTreeUnchanged(before);
        return exception;
    }

    private void SeedDestinationAndState()
    {
        string destination = Path.Combine(_work, "destination");
        _files.CreateDirectory(destination);
        SeedStateOnly();
        _files.WriteAllText(Path.Combine(destination, "unmanaged.txt"), "preserve destination");
    }

    private void SeedStateOnly()
    {
        string state = Path.Combine(_work, "home", ".kyber-weave", "squad", "global");
        _files.CreateDirectory(state);
        _files.WriteAllText(Path.Combine(state, "squad.lock.yml"), "preserve lock");
        _files.WriteAllText(Path.Combine(state, "squad.receipt.json"), "preserve receipt");
    }

    private static void AssertPathOnlyVersionInvocation(
        RecordingProcessExecutor executor,
        string expectedExecutable)
    {
        ProcessStartInfo startInfo = Assert.IsType<ProcessStartInfo>(executor.StartInfo);
        Assert.Equal(expectedExecutable, startInfo.FileName);
        Assert.False(Path.IsPathFullyQualified(startInfo.FileName));
        Assert.DoesNotContain(Path.DirectorySeparatorChar, startInfo.FileName);
        Assert.DoesNotContain(Path.AltDirectorySeparatorChar, startInfo.FileName);
        Assert.Equal(["--version"], startInfo.ArgumentList);
        Assert.Equal(string.Empty, executor.StandardInput);
        Assert.False(startInfo.UseShellExecute);
        Assert.True(startInfo.RedirectStandardInput);
        Assert.True(startInfo.RedirectStandardOutput);
        Assert.True(startInfo.RedirectStandardError);
        Assert.True(startInfo.CreateNoWindow);
        Assert.True(string.IsNullOrEmpty(startInfo.WorkingDirectory));
        Assert.False(startInfo.Environment.ContainsKey("KYBER_SQUAD_TEST_AUTHORIZATION"));
    }

    private static RoutingHandler ReleaseHandler(
        byte[] archiveBytes,
        string checksumManifest,
        Uri? redirectArchiveTo = null,
        CancellationTokenSource? cancelAfterArchiveRead = null,
        string version = Version,
        string assetName = AssetName)
    {
        Uri releaseUri = new Uri(ApiRoot, $"repos/{Repository}/releases/tags/v{version}");
        Uri checksumUri = new Uri("https://downloads.github.test/SHA256SUMS.txt");
        Uri archiveUri = new Uri("https://downloads.github.test/" + assetName);
        RoutingHandler handler = new RoutingHandler();
        handler.Enqueue(
            releaseUri,
            () => JsonResponse(ReleaseJson(checksumUri, archiveUri, version, assetName)));
        handler.Enqueue(
            checksumUri,
            () => BytesResponse(Encoding.UTF8.GetBytes(checksumManifest), "text/plain"));

        if (redirectArchiveTo is null)
        {
            handler.Enqueue(
                archiveUri,
                () => cancelAfterArchiveRead is null
                    ? BytesResponse(archiveBytes, "application/zip")
                    : CancellationResponse(archiveBytes, cancelAfterArchiveRead));
        }
        else
        {
            handler.Enqueue(archiveUri, () => RedirectResponse(redirectArchiveTo));
            if (redirectArchiveTo.Scheme == Uri.UriSchemeHttps)
            {
                handler.Enqueue(
                    redirectArchiveTo,
                    () => BytesResponse(archiveBytes, "application/zip"));
            }
        }

        return handler;
    }

    private static string ReleaseJson(
        Uri checksumUri,
        Uri archiveUri,
        string version = Version,
        string assetName = AssetName) => $$"""
        {
          "tag_name": "v{{version}}",
          "assets": [
            {
              "name": "SHA256SUMS.txt",
              "browser_download_url": "{{checksumUri}}",
              "size": 4096
            },
            {
              "name": "{{assetName}}",
              "browser_download_url": "{{archiveUri}}",
              "size": 8192
            }
          ]
        }
        """;

    private static HttpResponseMessage JsonResponse(string json) =>
        BytesResponse(Encoding.UTF8.GetBytes(json), "application/json");

    private static HttpResponseMessage BytesResponse(byte[] bytes, string mediaType) => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(bytes)
        {
            Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(mediaType) }
        }
    };

    private static HttpResponseMessage RedirectResponse(Uri location) => new(HttpStatusCode.Redirect)
    {
        Headers = { Location = location }
    };

    private static HttpResponseMessage CancellationResponse(
        byte[] bytes,
        CancellationTokenSource cancellation) => new(HttpStatusCode.OK)
        {
            Content = new CancelAfterSerializationContent(bytes, cancellation)
            {
                Headers =
            {
                ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/zip")
            }
            }
        };

    private static byte[] CreateArchive(params (string Name, string Content)[] entries)
    {
        using MemoryStream stream = new MemoryStream();
        using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string? name, string? content) in entries)
            {
                ZipArchiveEntry entry = archive.CreateEntry(name);
                using StreamWriter writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                writer.Write(content);
            }
        }

        return stream.ToArray();
    }

    private static byte[] CreateArchiveWithSymlink(string name, string target)
    {
        using MemoryStream stream = new MemoryStream();
        using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry entry = archive.CreateEntry(name);
            entry.ExternalAttributes = (0xA000 | 0x1FF) << 16;
            using StreamWriter writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            writer.Write(target);
        }

        return stream.ToArray();
    }

    private static string Sha256(byte[] bytes) =>
        Convert.ToHexStringLower(SHA256.HashData(bytes));

    private sealed class RoutingHandler : HttpMessageHandler
    {
        private readonly Dictionary<Uri, Queue<Func<HttpResponseMessage>>> _responses = [];

        public List<Uri> Requests { get; } = [];

        public void Enqueue(Uri uri, Func<HttpResponseMessage> responseFactory)
        {
            if (!_responses.TryGetValue(uri, out Queue<Func<HttpResponseMessage>>? queue))
            {
                queue = new Queue<Func<HttpResponseMessage>>();
                _responses.Add(uri, queue);
            }

            queue.Enqueue(responseFactory);
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Assert.NotNull(request.RequestUri);
            Requests.Add(request.RequestUri);
            if (!_responses.TryGetValue(request.RequestUri, out Queue<Func<HttpResponseMessage>>? queue) || queue.Count == 0)
                throw new XunitException($"Unexpected HTTP request: {request.RequestUri}");

            return Task.FromResult(queue.Dequeue()());
        }
    }

    private sealed class CancelAfterSerializationContent(
        byte[] bytes,
        CancellationTokenSource cancellation) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context)
        {
            await stream.WriteAsync(bytes, CancellationToken.None);
            await cancellation.CancelAsync();
        }

        protected override bool TryComputeLength(out long length)
        {
            length = bytes.Length;
            return true;
        }
    }

    private sealed class RecordingProcessExecutor : IProcessRunner
    {
        private readonly ProcessResult _result;
        private readonly Exception? _exception;

        public RecordingProcessExecutor(ProcessResult result) => _result = result;

        public RecordingProcessExecutor(Exception exception) => _exception = exception;

        public ProcessStartInfo? StartInfo { get; private set; }

        public string? StandardInput { get; private set; }

        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken = default)
        {
            ProcessStartInfo startInfo = new(request.Program)
            {
                WorkingDirectory = request.WorkingDirectory ?? string.Empty,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (string argument in request.Arguments)
                startInfo.ArgumentList.Add(argument);

            StartInfo = startInfo;
            StandardInput = request.StandardInput;
            if (_exception is not null)
                throw _exception;

            return Task.FromResult(new ProcessRunResult(_result.ExitCode, _result.StandardOutput, TimedOut: false)
            {
                StandardOutput = _result.StandardOutput,
                StandardError = _result.StandardError
            });
        }

        public bool IsAlive(int processId) => false;

        public string? FindOnPath(string program) => null;
    }
}
