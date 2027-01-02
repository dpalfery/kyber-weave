using System.Net;
using System.Text.Json;
using KyberDash.Contracts.Services;
using KyberDash.Domain;
using Moq;
using Xunit;

namespace KyberDash.Presentation.Tests;

/// <summary>The model list routes answer what the page reads, and only this machine may start a refresh.</summary>
public class ModelWindowEndpointTests
{
    private static readonly Uri RefreshPath = new("/api/kyber/model-catalog/refresh", UriKind.Relative);

    [Fact]
    public async Task Status_NamesTheModelsWithoutASize()
    {
        await using StartedTestHost host = await StartedTestHost.StartAsync(static builder => builder.ModelWindows
            .Setup(static service => service.GetStatus())
            .Returns(new ModelWindowStatus(7, null, [new UnknownModelWindow("droid", "some-model")])));

        HttpResponseMessage response = await host.Client.GetAsync(
            new Uri("/api/kyber/model-catalog", UriKind.Relative),
            TestContext.Current.CancellationToken);
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(7, body.RootElement.GetProperty("rowCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("lastRefreshAt").ValueKind);
        Assert.Equal("some-model", body.RootElement.GetProperty("unknownModels")[0].GetProperty("model").GetString());
    }

    [Fact]
    public async Task Refresh_AnswersTheReport()
    {
        await using StartedTestHost host = await StartedTestHost.StartAsync(static builder => Answer(
            builder,
            new ModelWindowRefreshReport(7, DateTimeOffset.UnixEpoch, [], [new ModelWindowRefreshFailure("litellm", "unreachable")], 3, 1, []),
            new JobOutcome("failed")));

        HttpResponseMessage response = await host.Client.PostAsync(RefreshPath, content: null, TestContext.Current.CancellationToken);
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(3, body.RootElement.GetProperty("derivedRebuildCount").GetInt32());
        Assert.Equal(1, body.RootElement.GetProperty("notRebuiltCount").GetInt32());
        Assert.Equal(0, body.RootElement.GetProperty("vendorsUpdated").GetArrayLength());
        Assert.Equal("unreachable", body.RootElement.GetProperty("vendorsFailed")[0].GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Refresh_WhileAnotherJobRuns_IsAConflict()
    {
        await using StartedTestHost host = await StartedTestHost.StartAsync(static builder => Answer(builder, null, new JobOutcome("busy")));

        HttpResponseMessage response = await host.Client.PostAsync(RefreshPath, content: null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Refresh_FromABrowserOrigin_IsForbidden()
    {
        await using StartedTestHost host = await StartedTestHost.StartAsync();
        using HttpRequestMessage request = new(HttpMethod.Post, RefreshPath);
        request.Headers.Add("Origin", "https://example.com");

        HttpResponseMessage response = await host.Client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        host.Builder.ModelWindows.Verify(static service => service.RefreshAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    private static void Answer(PresentationBuilder builder, ModelWindowRefreshReport? report, JobOutcome job) =>
        builder.ModelWindows.Setup(static service => service.RefreshAsync(It.IsAny<CancellationToken>())).ReturnsAsync((report, job));
}
