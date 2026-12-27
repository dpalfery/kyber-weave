using System.Net;
using System.Text;
using KyberWeave.Application.Update;
using KyberWeave.Domain.Update;
using KyberWeave.Tests.Fakes;
using Xunit;

namespace KyberWeave.Application.Tests.Update;

/// <summary>The release client over a stub HTTP handler: no network, no disk.</summary>
public sealed class GitHubReleaseClientTests
{
    // slopwatch-ignore: SW002 CA2000 suppressed because the client is constructed with disposeHandler: false and disposes only its HttpClient, so the handler remains owned by its creator
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The client uses disposeHandler: false and disposes only its HttpClient; the handler is owned by its creator and the fake holds no unmanaged resource.")]
    private static GitHubReleaseClient Client(Func<Uri, HttpResponseMessage> respond, Func<string, string?>? environment = null) =>
        Client(new FakeHttpMessageHandler(request => respond(request.Uri!)), environment);

    private static GitHubReleaseClient Client(FakeHttpMessageHandler handler, Func<string, string?>? environment = null) =>
        new(handler, "1.2.3", environment ?? (_ => null));

    [Fact]
    public async Task TheLatestStableTagIsReadFromTheLatestEndpoint()
    {
        using GitHubReleaseClient client = Client(uri =>
            uri == GitHubReleaseClient.LatestApi
                ? Json("{\"tag_name\":\"v9.9.9\",\"draft\":false}")
                : new HttpResponseMessage(HttpStatusCode.NotFound));

        Assert.Equal("9.9.9", await client.ResolveLatestStableAsync());
    }

    [Fact]
    public async Task AnAssetIsCopiedIntoTheStreamTheCallerSupplies()
    {
        using GitHubReleaseClient client = Client(uri =>
            uri == GitHubReleaseClient.AssetUri("v1.0.0", "kw.tar.gz")
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        using MemoryStream destination = new();

        await client.DownloadAssetAsync("v1.0.0", "kw.tar.gz", destination);

        Assert.Equal([1, 2, 3], destination.ToArray());
    }

    [Fact]
    public async Task AMissingAssetNamesTheReleaseAndWritesNothing()
    {
        using GitHubReleaseClient client = Client(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using MemoryStream destination = new();

        SelfUpdateException failure = await Assert.ThrowsAsync<SelfUpdateException>(() => client.DownloadAssetAsync("v1.0.0", "kw.tar.gz", destination));

        Assert.Contains("v1.0.0", failure.Message, StringComparison.Ordinal);
        Assert.Equal(0, destination.Length);
    }

    [Fact]
    public void AnAssetNameThatEscapesTheReleaseIsRefused() =>
        Assert.Throws<SelfUpdateException>(() => GitHubReleaseClient.AssetUri("v1.0.0", "../../etc/passwd"));

    [Fact]
    public async Task EveryRequestIsAGetThatNamesTheProductAndAsksForTheGitHubMediaType()
    {
        using FakeHttpMessageHandler handler = new(Json("{\"tag_name\":\"v2.0.0\"}"));
        using GitHubReleaseClient client = Client(handler);

        _ = await client.ResolveLatestStableAsync();

        RecordedHttpRequest request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(GitHubReleaseClient.LatestApi, request.Uri);
        Assert.Equal("kyber-weave/1.2.3", request.UserAgent);
        Assert.Equal("application/vnd.github+json", request.Accept);
        Assert.Null(request.Authorization);
    }

    [Fact]
    public async Task ATokenInTheEnvironmentIsSentAsABearerCredential()
    {
        using FakeHttpMessageHandler handler = new(Json("{\"tag_name\":\"v2.0.0\"}"));
        using GitHubReleaseClient client = Client(handler, name => name == "GH_TOKEN" ? " token-1 " : null);

        _ = await client.ResolveLatestStableAsync();

        RecordedHttpRequest request = Assert.Single(handler.Requests);
        Assert.Equal("Bearer", request.Authorization?.Scheme);
        Assert.Equal("token-1", request.Authorization?.Parameter);
    }

    [Fact]
    public async Task AServerErrorOtherThanNotFoundFailsTheLookupAndNamesTheStatus()
    {
        using GitHubReleaseClient client = Client(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));

        SelfUpdateException failure = await Assert.ThrowsAsync<SelfUpdateException>(() => client.ResolveLatestStableAsync());

        Assert.Contains("HTTP 502", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnreachableServerSurfacesTheTransportFailureAndTheDownloadWritesNothing()
    {
        using FakeHttpMessageHandler handler = FakeHttpMessageHandler.Failing(new HttpRequestException("connection refused"));
        using GitHubReleaseClient client = Client(handler);
        using MemoryStream destination = new();

        _ = await Assert.ThrowsAsync<HttpRequestException>(() => client.DownloadAssetAsync("v1.0.0", "kw.tar.gz", destination));

        Assert.Equal(0, destination.Length);
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}
