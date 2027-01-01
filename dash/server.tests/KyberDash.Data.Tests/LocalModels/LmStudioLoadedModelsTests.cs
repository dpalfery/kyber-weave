using System.Net;
using System.Text;
using KyberDash.Data.Collector;
using KyberDash.Data.LocalModels;
using Xunit;

namespace KyberDash.Data.Tests.LocalModels;

/// <summary>Verifies the size read from LM Studio is the loaded one, and that every failure is "no size".</summary>
public class LmStudioLoadedModelsTests
{
    private const string NewerPath = "/api/v1/models";
    private const string OlderPath = "/api/v0/models";
    private const string NewerSource = "lm-studio:loaded_instances.config.context_length";
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private const string NewerList = """
        {"models":[
          {"key":"qwen-27b","max_context_length":1048576,"loaded_instances":[{"id":"qwen-27b","config":{"context_length":75000}}]},
          {"key":"gemma-12b","max_context_length":131072,"loaded_instances":[]},
          {"key":"twin","max_context_length":9000,"loaded_instances":[{"id":"twin:1","config":{"context_length":4096}},{"id":"twin:2","config":{"context_length":8192}}]},
          {"key":"pair","max_context_length":9000,"loaded_instances":[{"id":"pair:1","config":{"context_length":4096}},{"id":"pair:2","config":{"context_length":4096}}]},
          {"key":"odd","max_context_length":9000,"loaded_instances":[{"id":"odd"},{"config":{"context_length":5}}, 7]}
        ]}
        """;

    [Theory]
    [InlineData("qwen-27b", 75_000L)]
    [InlineData("twin:2", 8_192L)]
    [InlineData("pair", 4_096L)]
    [InlineData("gemma-12b", null)]
    [InlineData("twin", null)]
    [InlineData("odd", null)]
    [InlineData("QWEN-27B", null)]
    [InlineData("not-there", null)]
    public void Find_GivesTheLoadedSizeOfTheNamedModel(string modelId, long? expected)
    {
        using ScriptedHandler handler = new((NewerPath, HttpStatusCode.OK, NewerList));
        using LmStudioLoadedModels models = Create(handler);

        Assert.Equal(CollectedContextWindow.From(expected, NewerSource), models.Find(modelId, Now));
        Assert.Equal(["http://localhost:1234/api/v1/models"], handler.Requests);
    }

    [Fact]
    public void Find_OlderServer_ReadsTheOlderList()
    {
        using ScriptedHandler handler = new(
            (NewerPath, HttpStatusCode.NotFound, "{}"),
            (OlderPath, HttpStatusCode.OK, """
                {"data":[
                  {"id":"qwen-27b","state":"loaded","max_context_length":1048576,"loaded_context_length":75000},
                  {"id":"gemma-12b","state":"not-loaded","max_context_length":131072}
                ]}
                """));
        using LmStudioLoadedModels models = Create(handler);

        Assert.Equal(new CollectedContextWindow(75_000, "lm-studio:loaded_context_length"), models.Find("qwen-27b", Now));
        Assert.Null(models.Find("gemma-12b", Now));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "not json")]
    [InlineData(HttpStatusCode.OK, "[]")]
    [InlineData(HttpStatusCode.OK, """{"models":{}}""")]
    [InlineData(HttpStatusCode.Unauthorized, NewerList)]
    [InlineData(HttpStatusCode.InternalServerError, NewerList)]
    public void Find_UnusableAnswer_GivesNoSize(HttpStatusCode status, string body)
    {
        using ScriptedHandler handler = new((NewerPath, status, body));
        using LmStudioLoadedModels models = Create(handler);

        Assert.Null(models.Find("qwen-27b", Now));
    }

    [Fact]
    public void Find_AnswerOverTheSizeLimit_GivesNoSize()
    {
        string padding = new(' ', LmStudioLoadedModels.MaxAnswerBytes);
        using ScriptedHandler handler = new((NewerPath, HttpStatusCode.OK, NewerList + padding));
        using LmStudioLoadedModels models = Create(handler);

        Assert.Null(models.Find("qwen-27b", Now));
    }

    [Fact]
    public void Find_ServerOff_GivesNoSize_AndIsNotAskedAgainAtOnce()
    {
        using ScriptedHandler handler = new() { Failure = static () => new HttpRequestException("connection refused") };
        ManualClock clock = new(Now);
        using LmStudioLoadedModels models = new(LmStudioAddress, clock, handler);

        Assert.Null(models.Find("qwen-27b", Now));
        Assert.Null(models.Find("qwen-27b", Now));
        Assert.Single(handler.Requests);

        clock.Current = Now + LmStudioLoadedModels.AnswerLifetime;
        Assert.Null(models.Find("qwen-27b", clock.Current));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public void Find_SlowServer_GivesNoSize()
    {
        using ScriptedHandler handler = new() { Failure = static () => new TaskCanceledException("timed out") };
        using LmStudioLoadedModels models = Create(handler);

        Assert.Null(models.Find("qwen-27b", Now));
    }

    /// <summary>The size a model has now says nothing about a turn that ended long ago, so the server is not asked.</summary>
    [Fact]
    public void Find_TurnThatEndedLongAgo_IsNotAskedAbout()
    {
        using ScriptedHandler handler = new((NewerPath, HttpStatusCode.OK, NewerList));
        using LmStudioLoadedModels models = Create(handler);

        Assert.Null(models.Find("qwen-27b", Now - LmStudioLoadedModels.LiveTurnAge - TimeSpan.FromSeconds(1)));
        Assert.Empty(handler.Requests);
        Assert.NotNull(models.Find("qwen-27b", Now - LmStudioLoadedModels.LiveTurnAge));
    }

    private static readonly Uri LmStudioAddress = new("http://localhost:1234");

    private static LmStudioLoadedModels Create(HttpMessageHandler handler) => new(LmStudioAddress, new ManualClock(Now), handler);

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Current { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Current;
    }

    private sealed class ScriptedHandler(params (string Path, HttpStatusCode Status, string Body)[] answers) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        public Func<Exception>? Failure { get; init; }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.AbsoluteUri);
            if (Failure is not null)
            {
                throw Failure();
            }

            (string _, HttpStatusCode status, string body) = Assert.Single(
                answers,
                answer => string.Equals(answer.Path, request.RequestUri.AbsolutePath, StringComparison.Ordinal));
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(Send(request, cancellationToken));
    }
}
