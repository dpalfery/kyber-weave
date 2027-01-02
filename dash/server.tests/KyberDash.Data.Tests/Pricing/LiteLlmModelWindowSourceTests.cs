using System.Net;
using System.Text;
using KyberDash.Contracts.Repositories;
using KyberDash.Data.Pricing;
using KyberDash.Domain;
using Xunit;

namespace KyberDash.Data.Tests.Pricing;

/// <summary>The download asks one address, and every failure is a fixed reason without remote text.</summary>
public class LiteLlmModelWindowSourceTests
{
    [Fact]
    public async Task FetchAsync_ReadsTheListFromTheFixedAddress()
    {
        using AnswerHandler handler = new((_, _) => Answer(HttpStatusCode.OK, List(ModelWindowList.MinimumEntries)));
        using LiteLlmModelWindowSource source = new(TimeProvider.System, handler);

        ModelWindowDownload download = await source.FetchAsync(TestContext.Current.CancellationToken);

        Assert.Null(download.Failure);
        Assert.Equal(ModelWindowList.MinimumEntries, download.Entries.Count);
        Assert.Equal(["https://raw.githubusercontent.com/BerriAI/litellm/main/model_prices_and_context_window.json"], handler.Requests);
    }

    /// <summary>Outside tests no transport is given, and the one the source then uses follows no redirect.</summary>
    [Fact]
    public void Source_GivenNoTransport_FollowsNoRedirect()
    {
        using LiteLlmModelWindowSource source = new(TimeProvider.System);

        Assert.False(source.Transport?.AllowAutoRedirect);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "<html>login</html>", ModelWindowFetchFailure.Unusable)]
    [InlineData(HttpStatusCode.OK, "{}", ModelWindowFetchFailure.Unusable)]
    [InlineData(HttpStatusCode.NotFound, "remote text", ModelWindowFetchFailure.Unreachable)]
    [InlineData(HttpStatusCode.Redirect, "", ModelWindowFetchFailure.Unreachable)]
    public async Task FetchAsync_UnusableAnswer_GivesItsReason(HttpStatusCode status, string body, ModelWindowFetchFailure expected)
    {
        using AnswerHandler handler = new((_, _) => Answer(status, body));
        using LiteLlmModelWindowSource source = new(TimeProvider.System, handler);

        ModelWindowDownload download = await source.FetchAsync(TestContext.Current.CancellationToken);

        Assert.Equal(expected, download.Failure);
        Assert.Empty(download.Entries);
        _ = Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FetchAsync_DocumentOverTheCap_IsTooLarge(bool saysItsLength)
    {
        byte[] body = new byte[LiteLlmModelWindowSource.MaxDocumentBytes + 1];
        using AnswerHandler handler = new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = saysItsLength ? new ByteArrayContent(body) : new UnknownLengthContent(body),
        }));
        using LiteLlmModelWindowSource source = new(TimeProvider.System, handler);

        Assert.Equal(
            ModelWindowFetchFailure.TooLarge,
            (await source.FetchAsync(TestContext.Current.CancellationToken)).Failure);
    }

    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(ObjectDisposedException))]
    [InlineData(typeof(OperationCanceledException))]
    public async Task FetchAsync_BrokenConnection_IsUnreachable(Type failure)
    {
        Exception broken = failure == typeof(ObjectDisposedException)
            ? new ObjectDisposedException("connection")
            : Assert.IsType<Exception>(Activator.CreateInstance(failure), exactMatch: false);
        using AnswerHandler handler = new((_, _) => throw broken);
        using LiteLlmModelWindowSource source = new(TimeProvider.System, handler);

        Assert.Equal(
            ModelWindowFetchFailure.Unreachable,
            (await source.FetchAsync(TestContext.Current.CancellationToken)).Failure);
    }

    [Fact]
    public async Task FetchAsync_CancelledByTheCaller_IsNotAFailedDownload()
    {
        using CancellationTokenSource caller = new();
        await caller.CancelAsync();
        using AnswerHandler handler = new((_, token) => Task.FromCanceled<HttpResponseMessage>(token));
        using LiteLlmModelWindowSource source = new(TimeProvider.System, handler);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.FetchAsync(caller.Token));
    }

    [Fact]
    public async Task FetchAsync_StopsAtTheTimeLimit()
    {
        TaskCompletionSource<HttpResponseMessage> neverAnswered = new();
        using AnswerHandler handler = new((_, token) => neverAnswered.Task.WaitAsync(token));
        using LiteLlmModelWindowSource source = new(new ImmediateTime(), handler);

        Assert.Equal(
            ModelWindowFetchFailure.TimedOut,
            (await source.FetchAsync(TestContext.Current.CancellationToken)).Failure);
    }

    private static Task<HttpResponseMessage> Answer(HttpStatusCode status, string body) =>
        Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });

    private static string List(int rows) =>
        "{" + string.Join(',', Enumerable.Range(0, rows).Select(static row =>
            $$"""
            "model-{{row}}":{"litellm_provider":"anthropic","max_input_tokens":200000}
            """)) + "}";

    private sealed class AnswerHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri?.ToString() ?? string.Empty);
            return answer(request, cancellationToken);
        }
    }

    /// <summary>A clock on which every timer is due at once.</summary>
    private sealed class ImmediateTime : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            System.CreateTimer(callback, state, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }
}
