using System.Net;
using System.Text;
using System.Text.Json;
using KyberDash.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Moq;
using Xunit;

namespace KyberDash.Presentation.Tests;

/// <summary>
/// Every route that changes something, except the three that receive telemetry, follows one rule: this machine may
/// call it, and a browser page may call it only at the address the page was loaded from.
/// </summary>
public class MutationGuardTests
{
    private const string OwnHost = "127.0.0.1:4747";

    private const string OwnPage = "http://127.0.0.1:4747";

    public static TheoryData<string, string> ChangingRoutes => new()
    {
        { "POST", "/api/kyber/predictions" },
        { "POST", "/api/kyber/review" },
        { "POST", "/api/kyber/capture" },
        { "PUT", "/api/kyber/settings" },
        { "POST", "/api/kyber/refresh" },
        { "POST", "/api/kyber/import-history" },
        { "POST", "/api/kyber/clean" },
        { "POST", "/api/kyber/model-catalog/refresh" },
        { "POST", "/v1/admin/pause" },
        { "POST", "/v1/admin/resume" },
    };

    [Theory]
    [InlineData(OwnHost, OwnPage)]
    [InlineData("localhost:4747", "http://localhost:4747")]
    [InlineData("[::1]:4747", "http://[::1]:4747")]
    [InlineData(OwnHost, null)]
    [InlineData("LOCALHOST:4747", null)]
    public async Task ThisMachine_FromTheOwnPageOrALocalProgram_ChangesTheSettings(string host, string? origin)
    {
        await using StartedTestHost server = await StartedTestHost.StartAsync();

        int status = await SendAsync(server, "PUT", "/api/kyber/settings", host, origin, IPAddress.Loopback);

        Assert.Equal(StatusCodes.Status200OK, status);
        server.Builder.Settings.Verify(static service => service.UpdateSettings(It.IsAny<JsonElement>()), Times.Once);
    }

    [Theory]
    [InlineData(OwnHost, "https://example.com")]
    [InlineData(OwnHost, "http://127.0.0.1:5173")]
    [InlineData(OwnHost, "http://127.0.0.1")]
    [InlineData(OwnHost, "http://localhost:4747")]
    [InlineData(OwnHost, "https://127.0.0.1:4747")]
    [InlineData(OwnHost, "http://127.0.0.1:4747.example.com")]
    [InlineData(OwnHost, "null")]
    [InlineData(OwnHost, "")]
    [InlineData("rebound.example.com:4747", "http://rebound.example.com:4747")]
    [InlineData("rebound.example.com:4747", OwnPage)]
    [InlineData("rebound.example.com:4747", null)]
    [InlineData("localhost.example.com:4747", null)]
    [InlineData("", null)]
    public async Task AnotherWebsite_ChangesNothing(string host, string? origin)
    {
        await using StartedTestHost server = await StartedTestHost.StartAsync();

        int status = await SendAsync(server, "PUT", "/api/kyber/settings", host, origin, IPAddress.Loopback);

        Assert.Equal(StatusCodes.Status403Forbidden, status);
        server.Builder.Settings.Verify(static service => service.UpdateSettings(It.IsAny<JsonElement>()), Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(OwnPage)]
    public async Task AnotherMachine_ChangesNothing(string? origin)
    {
        await using StartedTestHost server = await StartedTestHost.StartAsync();

        int status = await SendAsync(server, "PUT", "/api/kyber/settings", OwnHost, origin, IPAddress.Parse("192.0.2.10"));

        Assert.Equal(StatusCodes.Status403Forbidden, status);
        server.Builder.Settings.Verify(static service => service.UpdateSettings(It.IsAny<JsonElement>()), Times.Never);
    }

    [Theory]
    [MemberData(nameof(ChangingRoutes))]
    public async Task EveryChangingRoute_AcceptsTheOwnPageAndRefusesAnyOther(string method, string path)
    {
        await using StartedTestHost server = await StartedTestHost.StartAsync(static builder => builder.ModelWindows
            .Setup(static service => service.RefreshAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((null, new Domain.JobOutcome("busy"))));

        Assert.NotEqual(StatusCodes.Status403Forbidden, await SendAsync(server, method, path, OwnHost, OwnPage, IPAddress.Loopback));
        Assert.Equal(StatusCodes.Status403Forbidden, await SendAsync(server, method, path, OwnHost, "https://example.com", IPAddress.Loopback));
        Assert.Equal(StatusCodes.Status403Forbidden, await SendAsync(server, method, path, "rebound.example.com", null, IPAddress.Loopback));
    }

    [Fact]
    public async Task Pause_FromTheDashboardPageToTheCollectorsOwnPort_IsForbidden()
    {
        await using StartedTestHost server = await StartedTestHost.StartAsync();

        int status = await SendAsync(server, "POST", "/v1/admin/pause", "127.0.0.1:4318", OwnPage, IPAddress.Loopback);

        Assert.Equal(StatusCodes.Status403Forbidden, status);
        server.Builder.Otlp.Verify(static service => service.PauseIngestion(), Times.Never);
    }

    [Theory]
    [InlineData("/v1/traces")]
    [InlineData("/v1/logs")]
    [InlineData("/v1/metrics")]
    public async Task Telemetry_FromAContainerThatNamesThisMachineDifferently_IsAccepted(string path)
    {
        IngestAdmissionResult admitted = new(true, StatusCodes.Status200OK);
        await using StartedTestHost server = await StartedTestHost.StartAsync(builder =>
        {
            builder.Otlp.Setup(static service => service.AdmitTraces(It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<string>())).Returns(admitted);
            builder.Otlp.Setup(static service => service.AdmitLogs(It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<string>())).Returns(admitted);
            builder.Otlp.Setup(static service => service.AdmitMetrics(It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<string>())).Returns(admitted);
        });

        int status = await SendAsync(server, "POST", path, "host.docker.internal:4318", null, IPAddress.Loopback);

        Assert.Equal(StatusCodes.Status200OK, status);
    }

    /// <summary>A website can point its own name at this machine. The browser then sends that name in both headers.</summary>
    [Theory]
    [InlineData("/v1/traces", OwnHost, "https://example.com", "127.0.0.1")]
    [InlineData("/v1/logs", OwnHost, "https://example.com", "127.0.0.1")]
    [InlineData("/v1/metrics", OwnHost, "https://example.com", "127.0.0.1")]
    [InlineData("/v1/traces", "rebound.example.com", "http://rebound.example.com", "127.0.0.1")]
    [InlineData("/v1/traces", OwnHost, "null", "127.0.0.1")]
    [InlineData("/v1/traces", OwnHost, null, "192.0.2.1")]
    public async Task Telemetry_FromABrowserPageOrAnotherMachine_IsForbidden(string path, string host, string? origin, string peer)
    {
        await using StartedTestHost server = await StartedTestHost.StartAsync();

        Assert.Equal(StatusCodes.Status403Forbidden, await SendAsync(server, "POST", path, host, origin, IPAddress.Parse(peer)));

        server.Builder.Otlp.Verify(static service => service.AdmitTraces(It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<string>()), Times.Never);
        server.Builder.Otlp.Verify(static service => service.AdmitLogs(It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<string>()), Times.Never);
        server.Builder.Otlp.Verify(static service => service.AdmitMetrics(It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<string>()), Times.Never);
    }

    /// <summary>Sends one request with headers and a peer address that <see cref="HttpClient"/> would not let a test choose.</summary>
    private static async Task<int> SendAsync(StartedTestHost server, string method, string path, string host, string? origin, IPAddress peer)
    {
        using MemoryStream body = new(Encoding.UTF8.GetBytes("{}"));
        HttpContext context = await server.App.GetTestServer().SendAsync(
            request =>
            {
                request.Connection.RemoteIpAddress = peer;
                request.Request.Method = method;
                request.Request.Scheme = "http";
                request.Request.Path = path;
                request.Request.Host = new HostString(host);
                request.Request.ContentType = "application/json";
                request.Request.Body = body;
                if (origin is not null)
                    request.Request.Headers.Origin = origin;
            },
            TestContext.Current.CancellationToken);
        return context.Response.StatusCode;
    }
}
